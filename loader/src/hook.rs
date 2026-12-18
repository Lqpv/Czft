//! Code hooks (the same helper as ManualVI's).
//!
//! Two ways in: [`hook_entry`] turns the first bytes of a function into a jump to a trampoline, and
//! [`redirect_call`] points one `call rel32` at a trampoline instead of its target. A trampoline keeps the
//! caller-saved state, hands our routine the saved registers ([`Regs`]) and the code's `rsi`, puts
//! everything back, runs the bytes the jump replaced and carries on where the code would have gone.
//!
//! [`after_stub`] gives a place a routine may put in [`Regs::ret`] to see the function's result: the
//! function returns into the stub, which calls a second routine with `rax` and the slot the real return
//! address goes in.
//!
//! Trampolines live in blocks of 64 KiB reserved near the game image (a `rel32` reaches them); each gets a
//! page of its own, committed, written and made read-execute before any code is pointed at it.

#![allow(dead_code)]

use std::sync::Mutex;

use anyhow::{Result, anyhow, bail};
use windows_sys::Win32::System::Diagnostics::Debug::FlushInstructionCache;
use windows_sys::Win32::System::Memory::{
    MEM_COMMIT, MEM_FREE, MEM_RESERVE, MEMORY_BASIC_INFORMATION, PAGE_EXECUTE_READ, PAGE_EXECUTE_READWRITE, PAGE_NOACCESS,
    PAGE_READWRITE, VirtualAlloc, VirtualProtect, VirtualQuery,
};
use windows_sys::Win32::System::Threading::GetCurrentProcess;

/// The caller-saved registers as a trampoline keeps them on the stack, lowest address first. `ret` is the
/// return address of the hooked call itself, in place: the function's stack arguments follow it, and a
/// routine may change it (see [`after_stub`]). Registers a routine changes are what the code gets back.
#[repr(C)]
#[derive(Debug, Clone, Copy)]
pub struct Regs {
    pub rax: u64,
    pub rcx: u64,
    pub rdx: u64,
    pub r8: u64,
    pub r9: u64,
    pub r10: u64,
    pub r11: u64,
    pub flags: u64,
    pub ret: u64,
}

/// A routine run before the hooked code. Trampolines also pass the code's `rsi` as a second argument, so a
/// routine declared `(regs, rsi)` may be given here through a transmute.
pub type Before = unsafe extern "C" fn(*mut Regs);
/// A routine run when a function returns into an [`after_stub`]: its `rax`, and the slot to write the real
/// return address into.
pub type After = unsafe extern "C" fn(u64, *mut u64);

// ---- The trampoline's frame -----------------------------------------------------------------------------
/// What the trampoline takes off `rsp` after its pushes: shadow space, then xmm0-5, keeping `rsp` 16-byte
/// aligned for the call (eight pushes over an entry `rsp` of 8 mod 16).
const FRAME: i32 = 0x88;
/// Where xmm0 is kept, from `rsp` after the frame is made; xmm`n` 16 bytes further on each.
const XMM_AT: u8 = 0x28;
/// xmm0's distance below [`Regs`].
const XMM_BELOW_REGS: usize = FRAME as usize - XMM_AT as usize;
const SAVED_XMM: usize = 6;

/// The low float of xmm`n` (0 to 5) as the trampoline kept it: a float argument of the hooked function
/// (the first four arrive in xmm0-3).
///
/// # Safety
/// `regs` is the pointer a [`Before`] routine was given, during that call.
pub unsafe fn saved_xmm_f32(regs: *const Regs, n: usize) -> f32 {
    assert!(n < SAVED_XMM, "the trampoline keeps xmm0-5");
    let at = regs as usize - XMM_BELOW_REGS + 16 * n;
    // SAFETY: the caller's promise: the trampoline's frame under `regs`.
    unsafe { (at as *const f32).read_unaligned() }
}

/// Changes the low float of xmm`n` (0 to 5) the hooked code gets back from the trampoline.
///
/// # Safety
/// As [`saved_xmm_f32`]; the hooked code must be able to take the new value there.
pub unsafe fn set_saved_xmm_f32(regs: *mut Regs, n: usize, value: f32) {
    assert!(n < SAVED_XMM, "the trampoline keeps xmm0-5");
    let at = regs as usize - XMM_BELOW_REGS + 16 * n;
    // SAFETY: the caller's promise: the trampoline's frame under `regs`.
    unsafe { (at as *mut f32).write_unaligned(value) }
}

// ---- A little machine code ------------------------------------------------------------------------------
/// Code with 64-bit constants placed after it and reached `rip`-relative.
#[derive(Default)]
struct Asm {
    code: Vec<u8>,
    /// (where a disp32 sits, which constant it names)
    refs: Vec<(usize, usize)>,
    consts: Vec<u64>,
}

impl Asm {
    fn put(&mut self, bytes: &[u8]) -> &mut Self {
        self.code.extend_from_slice(bytes);
        self
    }

    /// `opcode [rip + disp32]` naming constant `value`.
    fn via_const(&mut self, opcode: [u8; 2], value: u64) -> &mut Self {
        self.code.extend_from_slice(&opcode);
        let k = self.consts.len();
        self.consts.push(value);
        self.refs.push((self.code.len(), k));
        self.code.extend_from_slice(&[0; 4]);
        self
    }

    /// `call [rip + …]` through a constant.
    fn call_abs(&mut self, to: u64) -> &mut Self {
        self.via_const([0xFF, 0x15], to)
    }

    /// `jmp [rip + …]` through a constant.
    fn jmp_abs(&mut self, to: u64) -> &mut Self {
        self.via_const([0xFF, 0x25], to)
    }

    /// `movdqu [rsp + disp8], xmm<n>` or back.
    fn xmm(&mut self, n: u8, disp: u8, store: bool) -> &mut Self {
        self.put(&[0xF3, 0x0F, if store { 0x7F } else { 0x6F }, 0x44 | (n << 3), 0x24, disp])
    }

    /// `lea rsp, [rsp + disp32]`: moves `rsp` without touching the flags.
    fn move_rsp(&mut self, by: i32) -> &mut Self {
        self.put(&[0x48, 0x8D, 0xA4, 0x24]);
        self.put(&by.to_le_bytes())
    }

    /// The bytes, constants 8-aligned after the code, displacements filled in.
    fn finish(&self) -> Vec<u8> {
        let mut out = self.code.clone();
        while out.len() % 8 != 0 {
            out.push(0xCC);
        }
        let table = out.len();
        for k in &self.consts {
            out.extend_from_slice(&k.to_le_bytes());
        }
        for &(at, k) in &self.refs {
            let disp = (table + 8 * k) as i64 - (at + 4) as i64;
            out[at..at + 4].copy_from_slice(&(disp as i32).to_le_bytes());
        }
        out
    }
}

/// The trampoline: keep the state, `before(regs, rsi)`, put it back, run `replaced`, go on to `resume`.
fn trampoline(before: usize, replaced: &[u8], resume: usize) -> Vec<u8> {
    trampoline_framed(before, replaced, resume, FRAME)
}

/// [`trampoline`] with the frame given: [`FRAME`] where `rsp` is 8 mod 16 (a function's entry), `FRAME + 8`
/// where it is 16-aligned (inside a function's body), so the routine is called with `rsp` aligned.
fn trampoline_framed(before: usize, replaced: &[u8], resume: usize, frame: i32) -> Vec<u8> {
    let mut a = Asm::default();
    // pushfq; push r11, r10, r9, r8, rdx, rcx, rax: the lowest is rax, as `Regs` has it.
    a.put(&[0x9C, 0x41, 0x53, 0x41, 0x52, 0x41, 0x51, 0x41, 0x50, 0x52, 0x51, 0x50]);
    a.move_rsp(-frame);
    for n in 0..SAVED_XMM as u8 {
        a.xmm(n, XMM_AT + 16 * n, true);
    }
    a.put(&[0x48, 0x8D, 0x8C, 0x24]).put(&frame.to_le_bytes()); // lea rcx, [rsp + frame]: the Regs
    a.put(&[0x48, 0x89, 0xF2]); // mov rdx, rsi
    a.call_abs(before as u64);
    for n in 0..SAVED_XMM as u8 {
        a.xmm(n, XMM_AT + 16 * n, false);
    }
    a.move_rsp(frame);
    // pop rax, rcx, rdx, r8, r9, r10, r11; popfq
    a.put(&[0x58, 0x59, 0x5A, 0x41, 0x58, 0x41, 0x59, 0x41, 0x5A, 0x41, 0x5B, 0x9D]);
    a.put(replaced);
    a.jmp_abs(resume as u64);
    a.finish()
}

/// What a function returns into from an [`after_stub`]: a slot for the real return address, `rax` and
/// xmm0 kept, `after(rax, &slot)`, then `ret` to whatever the slot holds.
fn return_stub(after: usize) -> Vec<u8> {
    let mut a = Asm::default();
    a.put(&[0x50, 0x50]); // push rax (the slot, filled by `after`); push rax (kept)
    a.move_rsp(-0x30);
    a.xmm(0, 0x20, true);
    a.put(&[0x48, 0x89, 0xC1]); // mov rcx, rax
    a.put(&[0x48, 0x8D, 0x54, 0x24, 0x38]); // lea rdx, [rsp + 0x38]: the slot
    a.call_abs(after as u64);
    a.xmm(0, 0x20, false);
    a.move_rsp(0x30);
    a.put(&[0x58, 0xC3]); // pop rax; ret
    a.finish()
}

// ---- Memory for trampolines -----------------------------------------------------------------------------
const PAGE: usize = 0x1000;
const BLOCK: usize = 0x1_0000;
/// How far from the code a block may be (a `rel32` reaches 2 GiB; some room kept for the image itself).
const REACH: usize = 0x7000_0000;

struct Block {
    base: usize,
    used: usize,
}

static BLOCKS: Mutex<Vec<Block>> = Mutex::new(Vec::new());

fn query(at: usize) -> Option<MEMORY_BASIC_INFORMATION> {
    // SAFETY: a plain query of our own address space.
    let mut info: MEMORY_BASIC_INFORMATION = unsafe { std::mem::zeroed() };
    let got = unsafe { VirtualQuery(at as *const _, &mut info, std::mem::size_of::<MEMORY_BASIC_INFORMATION>()) };
    (got != 0).then_some(info)
}

/// Reserves a free 64 KiB block as close to `near` as the address space allows, walking the free regions
/// outwards from it (below first, then above).
fn reserve_near(near: usize) -> Result<usize> {
    let lowest = near.saturating_sub(REACH).max(BLOCK);
    let highest = near.saturating_add(REACH);
    let try_at = |at: usize| -> Option<usize> {
        // SAFETY: reserving free address space; nothing is touched.
        let p = unsafe { VirtualAlloc(at as *const _, BLOCK, MEM_RESERVE, PAGE_NOACCESS) };
        (!p.is_null()).then_some(p as usize)
    };
    // Downwards: each region below, from its top block to its bottom.
    let mut at = (near & !(BLOCK - 1)).saturating_sub(BLOCK);
    while at >= lowest {
        let Some(info) = query(at) else { break };
        let region = info.BaseAddress as usize;
        if info.State == MEM_FREE {
            if let Some(p) = try_at(at) {
                return Ok(p);
            }
            at = at.saturating_sub(BLOCK);
        } else {
            at = (info.AllocationBase as usize).min(region).saturating_sub(BLOCK) & !(BLOCK - 1);
        }
        if at == 0 {
            break;
        }
    }
    // Upwards.
    let mut at = (near + BLOCK) & !(BLOCK - 1);
    while at < highest {
        let Some(info) = query(at) else { break };
        if info.State == MEM_FREE {
            if let Some(p) = try_at(at) {
                return Ok(p);
            }
            at += BLOCK;
        } else {
            at = (info.BaseAddress as usize + info.RegionSize).next_multiple_of(BLOCK);
        }
    }
    bail!("no free memory within reach of {near:#x} for the hooks")
}

fn reaches(from: usize, to: usize) -> bool {
    from.abs_diff(to) < REACH
}

/// Puts `code` on a page of its own within reach of `near`, read-execute; its address.
fn place(near: usize, code: &[u8]) -> Result<usize> {
    if code.len() > PAGE {
        bail!("a trampoline of {} bytes", code.len());
    }
    let mut blocks = BLOCKS.lock().unwrap_or_else(|e| e.into_inner());
    let i = match blocks.iter().position(|b| b.used < BLOCK && reaches(b.base, near)) {
        Some(i) => i,
        None => {
            blocks.push(Block { base: reserve_near(near)?, used: 0 });
            blocks.len() - 1
        }
    };
    let page = blocks[i].base + blocks[i].used;
    // SAFETY: a page of our reserved block.
    if unsafe { VirtualAlloc(page as *const _, PAGE, MEM_COMMIT, PAGE_READWRITE) }.is_null() {
        bail!("committing a hook page failed: {}", std::io::Error::last_os_error());
    }
    blocks[i].used += PAGE;
    // SAFETY: our page, writable, `code` fits.
    unsafe { std::ptr::copy_nonoverlapping(code.as_ptr(), page as *mut u8, code.len()) };
    let mut was = 0;
    // SAFETY: our page.
    if unsafe { VirtualProtect(page as *const _, PAGE, PAGE_EXECUTE_READ, &mut was) } == 0 {
        bail!("making a hook page executable failed: {}", std::io::Error::last_os_error());
    }
    // SAFETY: our page.
    unsafe { FlushInstructionCache(GetCurrentProcess(), page as *const _, code.len()) };
    Ok(page)
}

// ---- Changing the game's code ---------------------------------------------------------------------------
/// The code at `at`, `len` bytes.
///
/// # Safety
/// `at..at + len` is mapped.
unsafe fn code_at<'a>(at: usize, len: usize) -> &'a [u8] {
    // SAFETY: the caller's promise.
    unsafe { std::slice::from_raw_parts(at as *const u8, len) }
}

/// Writes `bytes` over the code at `at`.
///
/// # Safety
/// `at..at + bytes.len()` is mapped code no thread is running.
unsafe fn overwrite(at: usize, bytes: &[u8]) -> Result<()> {
    let mut was = 0;
    // SAFETY: the caller's range.
    if unsafe { VirtualProtect(at as *const _, bytes.len(), PAGE_EXECUTE_READWRITE, &mut was) } == 0 {
        bail!("unprotecting the code at {at:#x} failed: {}", std::io::Error::last_os_error());
    }
    // SAFETY: writable now, and nothing runs it (the caller's promise).
    unsafe {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), at as *mut u8, bytes.len());
        let mut back = 0;
        VirtualProtect(at as *const _, bytes.len(), was, &mut back);
        FlushInstructionCache(GetCurrentProcess(), at as *const _, bytes.len());
    }
    Ok(())
}

/// Writes `bytes` over the code at `at`: a change of a few bytes that needs no trampoline.
///
/// # Safety
/// `at..at + bytes.len()` is mapped game code that no thread runs yet, and the caller has checked what
/// is there.
pub unsafe fn patch(at: usize, bytes: &[u8]) -> Result<()> {
    // SAFETY: the caller's promise.
    unsafe { overwrite(at, bytes) }
}

/// `opcode rel32` at `at`, reaching `to`.
fn rel_jump(opcode: u8, at: usize, to: usize) -> Result<[u8; 5]> {
    let disp = i32::try_from(to as i64 - (at as i64 + 5)).map_err(|_| anyhow!("{to:#x} is out of reach of {at:#x}"))?;
    let d = disp.to_le_bytes();
    Ok([opcode, d[0], d[1], d[2], d[3]])
}

/// Where the `call rel32` in `code` (found at `site`) goes, if it is one.
fn call_target(code: &[u8], site: usize) -> Option<usize> {
    let (&op, rest) = code.split_first()?;
    let disp: [u8; 4] = rest.get(..4)?.try_into().ok()?;
    (op == 0xE8).then(|| (site as i64 + 5 + i64::from(i32::from_le_bytes(disp))) as usize)
}

/// Whether the 5 bytes `code` at `site` are `call target`.
pub fn is_call_to(code: &[u8], site: usize, target: usize) -> bool {
    call_target(code, site) == Some(target)
}

/// Points the `call target` at `site` at a trampoline running `before`, then `target`. Changes nothing
/// unless the bytes there are that call.
///
/// # Safety
/// `site` is mapped game code that no thread runs yet.
pub unsafe fn redirect_call(site: usize, target: usize, before: Before) -> Result<()> {
    // SAFETY: the caller's mapped code.
    let found = unsafe { code_at(site, 5) };
    if !is_call_to(found, site, target) {
        bail!("the code at {site:#x} is {found:02x?}, not a call to {target:#x}");
    }
    let t = place(site, &trampoline(before as usize, &[], target))?;
    // SAFETY: the caller's promise.
    unsafe { overwrite(site, &rel_jump(0xE8, site, t)?) }
}

/// Makes the function at `entry`, which must begin with exactly `prologue` (whole instructions that do not
/// depend on where they run, 5 bytes or more), jump to a trampoline running `before`, then `prologue`, then
/// the rest of the function. Changes nothing if the bytes differ.
///
/// # Safety
/// `entry` is mapped game code that no thread runs yet, and nothing jumps into its first
/// `prologue.len()` bytes but the function's callers.
pub unsafe fn hook_entry(entry: usize, prologue: &[u8], before: Before) -> Result<()> {
    if prologue.len() < 5 {
        bail!("{} bytes leave no room for a jump", prologue.len());
    }
    // SAFETY: the caller's mapped code.
    let found = unsafe { code_at(entry, prologue.len()) };
    if found != prologue {
        bail!("the code at {entry:#x} is {found:02x?}, not {prologue:02x?}");
    }
    let t = place(entry, &trampoline(before as usize, prologue, entry + prologue.len()))?;
    let mut patch = rel_jump(0xE9, entry, t)?.to_vec();
    patch.resize(prologue.len(), 0xCC); // never run: the trampoline comes back past them
    // SAFETY: the caller's promise.
    unsafe { overwrite(entry, &patch) }
}

/// [`hook_entry`] for a place inside a function's body, where `rsp` is 16-aligned: `Regs::ret` is then the
/// word at the code's `rsp` (its stack, not a return address).
///
/// # Safety
/// As [`hook_entry`]; also, nothing jumps into the replaced bytes but to their first.
pub unsafe fn hook_inside(at: usize, replaced: &[u8], before: Before) -> Result<()> {
    if replaced.len() < 5 {
        bail!("{} bytes leave no room for a jump", replaced.len());
    }
    // SAFETY: the caller's mapped code.
    let found = unsafe { code_at(at, replaced.len()) };
    if found != replaced {
        bail!("the code at {at:#x} is {found:02x?}, not {replaced:02x?}");
    }
    let t = place(at, &trampoline_framed(before as usize, replaced, at + replaced.len(), FRAME + 8))?;
    let mut patch = rel_jump(0xE9, at, t)?.to_vec();
    patch.resize(replaced.len(), 0xCC);
    // SAFETY: the caller's promise.
    unsafe { overwrite(at, &patch) }
}

/// The address of a stub calling `after` (see the module); made once for each routine.
pub fn after_stub(after: After) -> Result<usize> {
    static STUBS: Mutex<Vec<(usize, usize)>> = Mutex::new(Vec::new());
    let mut stubs = STUBS.lock().unwrap_or_else(|e| e.into_inner());
    if let Some(&(_, stub)) = stubs.iter().find(|s| s.0 == after as usize) {
        return Ok(stub);
    }
    // Reached by a `ret`, so any block does: the first one if there is one.
    let near = BLOCKS.lock().unwrap_or_else(|e| e.into_inner()).first().map_or(after as usize, |b| b.base);
    let stub = place(near, &return_stub(after as usize))?;
    stubs.push((after as usize, stub));
    Ok(stub)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::atomic::{AtomicU64, AtomicUsize, Ordering::SeqCst};

    /// A function of ours written as bytes on an executable page (so the hooks may rewrite it).
    fn make_fn(bytes: &[u8]) -> usize {
        let at = place(make_fn as *const () as usize, bytes).unwrap();
        // Writable again for the hook to patch it.
        let mut was = 0;
        unsafe { VirtualProtect(at as *const _, PAGE, PAGE_EXECUTE_READWRITE, &mut was) };
        at
    }

    #[test]
    fn calls_are_read_from_their_bytes() {
        let site = 0x7ff6_0000_2000usize;
        let mut c = vec![0xE8];
        c.extend((-0x100i32).to_le_bytes());
        assert_eq!(call_target(&c, site), Some(site + 5 - 0x100));
        assert!(is_call_to(&c, site, site + 5 - 0x100));
        assert!(!is_call_to(&c[..3], site, site + 5 - 0x100));
        c[0] = 0xE9;
        assert_eq!(call_target(&c, site), None);
    }

    #[test]
    fn constants_are_reached_from_where_they_are_named() {
        let mut a = Asm::default();
        a.put(&[0x90]).jmp_abs(0x1122_3344_5566_7788);
        let out = a.finish();
        let disp = i32::from_le_bytes(out[3..7].try_into().unwrap()) as usize;
        assert_eq!(u64::from_le_bytes(out[7 + disp..15 + disp].try_into().unwrap()), 0x1122_3344_5566_7788);
    }

    static ADD_SEEN: AtomicU64 = AtomicU64::new(0);
    static DOUBLE_FIRST: AtomicU64 = AtomicU64::new(0);

    unsafe extern "C" fn see_add(regs: *mut Regs) {
        let r = unsafe { &mut *regs };
        ADD_SEEN.store(r.rcx * 100 + r.rdx, SeqCst);
        if DOUBLE_FIRST.load(SeqCst) != 0 {
            r.rcx *= 2;
        }
    }

    #[test]
    fn an_entry_hook_sees_and_changes_the_arguments() {
        // push rbx; sub rsp, 0x20 | mov rax, rcx; add rax, rdx | add rsp, 0x20; pop rbx; ret
        let prologue = [0x53, 0x48, 0x83, 0xEC, 0x20];
        let mut body = prologue.to_vec();
        body.extend([0x48, 0x89, 0xC8, 0x48, 0x01, 0xD0, 0x48, 0x83, 0xC4, 0x20, 0x5B, 0xC3]);
        let f_at = make_fn(&body);
        unsafe { assert!(hook_entry(f_at, &[0x53, 0x48, 0x83, 0xEC, 0x28], see_add).is_err()) };
        unsafe { hook_entry(f_at, &prologue, see_add) }.unwrap();
        let f: extern "C" fn(u64, u64) -> u64 = unsafe { std::mem::transmute(f_at) };
        assert_eq!(f(3, 4), 7);
        assert_eq!(ADD_SEEN.load(SeqCst), 304);
        DOUBLE_FIRST.store(1, SeqCst);
        assert_eq!(f(3, 4), 10);
        DOUBLE_FIRST.store(0, SeqCst);
    }

    static TAKEN: AtomicU64 = AtomicU64::new(0);
    static STUB_AT: AtomicUsize = AtomicUsize::new(0);
    static RESULT: AtomicU64 = AtomicU64::new(0);

    unsafe extern "C" fn take(regs: *mut Regs) {
        let r = unsafe { &mut *regs };
        TAKEN.store(r.ret, SeqCst);
        r.ret = STUB_AT.load(SeqCst) as u64;
    }

    unsafe extern "C" fn back(rax: u64, slot: *mut u64) {
        RESULT.store(rax, SeqCst);
        unsafe { *slot = TAKEN.load(SeqCst) };
    }

    #[test]
    fn a_redirected_call_can_see_the_result() {
        // target: lea rax, [rcx + rcx*2]; ret
        let target = make_fn(&[0x48, 0x8D, 0x04, 0x49, 0xC3]);
        // caller: sub rsp, 0x28; call target; add rax, 1; add rsp, 0x28; ret
        let mut caller = vec![0x48, 0x83, 0xEC, 0x28];
        let site_off = caller.len();
        caller.extend([0xE8, 0, 0, 0, 0, 0x48, 0x83, 0xC0, 0x01, 0x48, 0x83, 0xC4, 0x28, 0xC3]);
        let c_at = make_fn(&caller);
        let site = c_at + site_off;
        let call = rel_jump(0xE8, site, target).unwrap();
        unsafe { std::ptr::copy_nonoverlapping(call.as_ptr(), site as *mut u8, 5) };
        STUB_AT.store(after_stub(back).unwrap(), SeqCst);
        assert_eq!(after_stub(back).unwrap(), STUB_AT.load(SeqCst));
        unsafe { assert!(redirect_call(site, target + 1, take).is_err()) };
        unsafe { redirect_call(site, target, take) }.unwrap();
        let f: extern "C" fn(u64) -> u64 = unsafe { std::mem::transmute(c_at) };
        assert_eq!(f(5), 16);
        assert_eq!(RESULT.load(SeqCst), 15);
        assert_eq!(TAKEN.load(SeqCst) as usize, site + 5);
    }

    static XMM: Mutex<Vec<f32>> = Mutex::new(Vec::new());

    unsafe extern "C" fn see_floats(regs: *mut Regs) {
        let got: Vec<f32> = (0..4).map(|n| unsafe { saved_xmm_f32(regs, n) }).collect();
        *XMM.lock().unwrap() = got;
    }

    #[test]
    fn float_arguments_are_kept_and_readable() {
        // push rbx; sub rsp, 0x20 | mulss xmm1, xmm2; movaps xmm0, xmm1 | add rsp, 0x20; pop rbx; ret
        let prologue = [0x53, 0x48, 0x83, 0xEC, 0x20];
        let mut body = prologue.to_vec();
        body.extend([0xF3, 0x0F, 0x59, 0xCA, 0x0F, 0x28, 0xC1, 0x48, 0x83, 0xC4, 0x20, 0x5B, 0xC3]);
        let f_at = make_fn(&body);
        unsafe { hook_entry(f_at, &prologue, see_floats) }.unwrap();
        let f: extern "C" fn(u64, f32, f32) -> f32 = unsafe { std::mem::transmute(f_at) };
        assert_eq!(f(1, 2.5, -4.0), -10.0);
        assert_eq!(&XMM.lock().unwrap()[1..3], &[2.5, -4.0]);
    }
}
