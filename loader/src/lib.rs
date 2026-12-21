//! carloader: files in `mods\carloader` take the place of the game's own entries of the same name and
//! type (`chavosxs_hi.zft` for the car model `chavosxs_hi` of the vehicle archives). A mod of its own,
//! apart from ManualVI.
//!
//! The runners of larp's family (larp and its forks, whatever their names) load every `.dll` of their
//! `mods` folder before the game is mapped; nothing here goes by the runner's name.
//! This DLL finds the loose files, then asks Windows to tell it of each module loaded: the game image is
//! one, recognised by its bytes, and the hook goes in before any game code runs.
//!
//! The game has a streamer of its own for files outside the archives (each a 16-byte `RSC8` header and
//! then the resource's memory blocks as they are). When an archive is mounted the game registers each of
//! its entries with the streaming modules by a handle; that handle is swapped here for one of the loose
//! file's, before the registration reads anything of the entry.
//!
//! Czft can also put a car's files inside the game's own archive (its second way of installing). The game
//! checks a signature over every archive's table and refuses a changed one, so while the file
//! `mods\carloader\archives.txt` is there (Czft writes it, and takes it away when it puts the game's own
//! file back) that one check is turned off. Nothing else of the game is changed for it.
//!
//! Cars with names of their own, beside the game's, are in `mods\carloader\new` (`addon.rs`).
//!
//! A key (F4) opens a small list of the installed cars in the game, to put one before the player (`menu.rs`).
//!
//! Log: `logs\carloader.log` beside the `mods` folder. `CARLOADER=0` turns it off.

#![allow(clippy::missing_safety_doc)]

mod addon;
mod hook;
mod menu;
mod tex;

use std::collections::HashMap;
use std::ffi::{CString, c_void};
use std::io::Write;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, AtomicUsize, Ordering::Relaxed};
use std::sync::{Mutex, OnceLock};

use hook::Regs;
use windows_sys::Win32::Foundation::{HMODULE, MAX_PATH};
use windows_sys::Win32::System::LibraryLoader::{GetModuleFileNameW, GetModuleHandleW, GetProcAddress};
use windows_sys::Win32::System::SystemServices::DLL_PROCESS_ATTACH;

// ---- The game's places (GTA VI Xbox 1.0.2.1, offsets from the image's base) ------------------------------

/// Registers one entry with its streaming module: `(out index, handle)`.
const REGISTER: usize = 0x258_E220;
/// Its first instructions: `push r15; push r14; push r13`.
const REGISTER_HEAD: [u8; 6] = [0x41, 0x57, 0x41, 0x56, 0x41, 0x55];
/// A second check that the image is this build: the build stamp in its PE header (other mods may already
/// have hooked code, so the header is checked rather than more code).
const STAMP: u32 = 0x6af7_83d4;
/// A small routine that works out a yes/no from an archive's flags (`mov al, [rdx+8]; test al, 1; setz dl`)
/// and jumps on with it. Car packs that rewrite the game's archives clear it there, and with it cleared the
/// game takes a table whose signature no longer matches its bytes.
const SIGNED: usize = 0x8E_C200;
const SIGNED_HEAD: [u8; 9] = [0x8A, 0x42, 0x08, 0xA8, 0x01, 0x0F, 0x94, 0xC2, 0xE9];
/// `xor dl, dl; nop`, over the `setz dl` (5 bytes in).
const UNSIGNED: [u8; 3] = [0x30, 0xD2, 0x90];
/// The pointer to the table of collections (archives, the loose streamer) a handle's high word picks from.
const COLLECTIONS: u64 = 0x98D_4B30;
/// `(collections, handle) -> collection`.
const COLLECTION_OF: u64 = 0x4EF_C9F0;
/// The pointer to the loose streamer, and its method table.
const RAW: u64 = 0x7BC_7FC0;
const RAW_METHODS: u64 = 0x631_CDD0;
/// `(streamer, path, must exist, type) -> index`, 0xFFFF when the file cannot be had.
const RAW_ADD: u64 = 0x13D_EF30;
/// A collection's methods: the 64-bit name hash of an entry, and its type.
const NAME: usize = 0x2B8;
const TYPE: usize = 0x2C0;
/// The types' extensions, by number.
const EXTENSIONS: [&str; 19] = [
    "rpf", "zmf", "zdr", "zft", "zdd", "ztd", "zbn", "zbd", "zpd", "zbs", "zsd", "zmt", "zsc", "zcs", "zdatb", "zbdr", "zbdd",
    "zbft", "zvert",
];

static OWN: AtomicUsize = AtomicUsize::new(0);
static BASE: AtomicU64 = AtomicU64::new(0);
static INSTALLED: AtomicBool = AtomicBool::new(false);
static SWAPPED: AtomicU32 = AtomicU32::new(0);
/// Cars were put inside the game's archives (`archives.txt` is there).
static ARCHIVES: AtomicBool = AtomicBool::new(false);
/// The signature check is where this build has it, in the image that was found.
static SWITCH: AtomicBool = AtomicBool::new(false);
/// The game was seen running the found image's own code (the first registration came through the hook).
static PROVEN: AtomicBool = AtomicBool::new(false);
/// Written in `mods\carloader` once both hold: Czft writes inside the game's archive only when it is there.
/// A runner that runs the game from a rebuilt copy of its code never gets it: there the switch would do nothing
/// and the game would refuse the changed archive.
const READY: &str = "archives-ok.txt";
static ROOT: OnceLock<PathBuf> = OnceLock::new();
/// name hash -> (type, path) of the loose files found at the start.
static FILES: OnceLock<HashMap<u64, Vec<(u8, CString)>>> = OnceLock::new();
static LOG: Mutex<Option<std::fs::File>> = Mutex::new(None);

#[unsafe(no_mangle)]
pub extern "system" fn DllMain(module: HMODULE, reason: u32, _reserved: *mut c_void) -> i32 {
    if reason == DLL_PROCESS_ATTACH {
        OWN.store(module as usize, Relaxed);
        if !std::env::var("CARLOADER").is_ok_and(|v| v == "0" || v == "off") {
            start();
        }
    }
    1
}

/// The folder above `mods` (the runner's own, or its `bin`).
fn root() -> &'static Path {
    ROOT.get_or_init(|| {
        let mut buf = [0u16; MAX_PATH as usize * 4];
        // SAFETY: our own module handle and a buffer of that many characters.
        let n = unsafe { GetModuleFileNameW(OWN.load(Relaxed) as HMODULE, buf.as_mut_ptr(), buf.len() as u32) } as usize;
        let dll = PathBuf::from(String::from_utf16_lossy(&buf[..n]));
        dll.parent().and_then(Path::parent).map(Path::to_path_buf).unwrap_or_else(|| PathBuf::from("."))
    })
}

fn log(line: &str) {
    let mut file = LOG.lock().unwrap_or_else(|e| e.into_inner());
    if let Some(f) = file.as_mut() {
        let secs = std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).map_or(0, |d| d.as_secs());
        let _ = writeln!(f, "[{:02}:{:02}:{:02}] {line}", secs / 3600 % 24, secs / 60 % 60, secs % 60);
        let _ = f.flush();
    }
}

fn start() {
    let logs = root().join("logs");
    let _ = std::fs::create_dir_all(&logs);
    *LOG.lock().unwrap_or_else(|e| e.into_inner()) = std::fs::File::create(logs.join("carloader.log")).ok();
    log(&format!("carloader {} loaded", env!("CARGO_PKG_VERSION")));
    let dir = root().join("mods").join("carloader");
    let mut files = HashMap::new();
    scan(&dir, &mut files, 0);
    let count: usize = files.values().map(Vec::len).sum();
    log(&format!("files found in {}: {count}", dir.display()));
    let pictures = tex::load(&dir);
    let new_cars = addon::load(&dir.join("new"));
    menu::load(&dir);
    let archives = dir.join("archives.txt").is_file();
    if archives {
        log("cars inside the game's archives (archives.txt)");
    }
    // told anew by every start of the game: the runner may have changed
    let _ = std::fs::remove_file(dir.join(READY));
    if count == 0 && !pictures && !archives && !new_cars {
        log("nothing to load: only looking whether this runner can take a changed archive");
    }
    ARCHIVES.store(archives, Relaxed);
    let _ = FILES.set(files);
    // SAFETY: a notification callback of the right shape, kept for the life of the process.
    unsafe { watch_modules() };
    let _ = std::thread::Builder::new().name("carloader-start".into()).spawn(|| {
        // In case the game was mapped before this DLL.
        for _ in 0..600 {
            std::thread::sleep(std::time::Duration::from_millis(100));
            if INSTALLED.load(Relaxed) {
                return;
            }
            // SAFETY: modules of this process, checked before they are read.
            unsafe { scan_modules() };
        }
        if !INSTALLED.load(Relaxed) {
            log("the game image was not found (another game build?): nothing hooked");
        }
    });
}

// ---- The loose files ----------------------------------------------------------------------------------

fn fmix(mut k: u64) -> u64 {
    k ^= k >> 33;
    k = k.wrapping_mul(0xff51_afd7_ed55_8ccd);
    k ^= k >> 33;
    k = k.wrapping_mul(0xc4ce_b9fe_1a85_ec53);
    k ^ (k >> 33)
}

/// The archives' name hash: the low 64 bits of MurmurHash3 x64_128 (seed 0) of the lowercase name.
fn name64(name: &str) -> u64 {
    const C1: u64 = 0x87c3_7b91_1142_53d5;
    const C2: u64 = 0x4cf5_ad43_2745_937f;
    let data = name.to_ascii_lowercase().into_bytes();
    let (mut h1, mut h2) = (0u64, 0u64);
    let blocks = data.len() / 16;
    for i in 0..blocks {
        let k1 = u64::from_le_bytes(data[i * 16..i * 16 + 8].try_into().unwrap());
        let k2 = u64::from_le_bytes(data[i * 16 + 8..i * 16 + 16].try_into().unwrap());
        h1 ^= k1.wrapping_mul(C1).rotate_left(31).wrapping_mul(C2);
        h1 = h1.rotate_left(27).wrapping_add(h2).wrapping_mul(5).wrapping_add(0x52dc_e729);
        h2 ^= k2.wrapping_mul(C2).rotate_left(33).wrapping_mul(C1);
        h2 = h2.rotate_left(31).wrapping_add(h1).wrapping_mul(5).wrapping_add(0x3849_5ab5);
    }
    let tail = &data[blocks * 16..];
    let (mut k1, mut k2) = (0u64, 0u64);
    for (i, &b) in tail.iter().enumerate() {
        if i < 8 { k1 |= (b as u64) << (8 * i) } else { k2 |= (b as u64) << (8 * (i - 8)) }
    }
    if tail.len() > 8 {
        h2 ^= k2.wrapping_mul(C2).rotate_left(33).wrapping_mul(C1);
    }
    if !tail.is_empty() {
        h1 ^= k1.wrapping_mul(C1).rotate_left(31).wrapping_mul(C2);
    }
    let len = data.len() as u64;
    h1 ^= len;
    h2 ^= len;
    h1 = h1.wrapping_add(h2);
    h2 = h2.wrapping_add(h1);
    fmix(h1).wrapping_add(fmix(h2))
}

/// The loose files under `dir` (and its folders): those with a known extension and a path the game's
/// 256-byte buffers hold.
fn scan(dir: &Path, into: &mut HashMap<u64, Vec<(u8, CString)>>, depth: u32) {
    let Ok(list) = std::fs::read_dir(dir) else { return };
    for entry in list.flatten() {
        let path = entry.path();
        let Ok(kind) = entry.file_type() else { continue };
        if kind.is_dir() {
            // the new cars' folder has rules of its own (addon.rs)
            let new_cars = depth == 0 && path.file_name().is_some_and(|n| n.eq_ignore_ascii_case("new"));
            if depth < 4 && !new_cars {
                scan(&path, into, depth + 1);
            }
            continue;
        }
        if !kind.is_file() {
            continue;
        }
        let (Some(stem), Some(ext)) = (path.file_stem().and_then(|s| s.to_str()), path.extension().and_then(|s| s.to_str())) else {
            continue;
        };
        let Some(ty) = EXTENSIONS.iter().position(|e| e.eq_ignore_ascii_case(ext)) else { continue };
        let Some(text) = path.to_str().filter(|t| t.is_ascii() && t.len() < 250) else {
            log(&format!("left out (path too long or not plain English letters): {}", path.display()));
            continue;
        };
        let Ok(c) = CString::new(text) else { continue };
        log(&format!("file: {text}"));
        into.entry(name64(stem)).or_default().push((ty as u8, c));
    }
}

fn pointer_ok(at: u64) -> bool {
    at >= 0x1_0000 && at >> 47 == 0 && at & 7 == 0
}

// ---- The game image -----------------------------------------------------------------------------------

/// `size` bytes from `base` hold `want` at `at`.
unsafe fn bytes_are(base: usize, size: usize, at: usize, want: &[u8]) -> bool {
    if base == 0 || size < at + want.len() {
        return false;
    }
    // SAFETY: inside the mapped image.
    unsafe { std::slice::from_raw_parts((base + at) as *const u8, want.len()) == want }
}

/// The PE header's build stamp of the image at `base`.
unsafe fn stamp(base: usize, size: usize) -> Option<u32> {
    if base == 0 || size < 0x1000 {
        return None;
    }
    // SAFETY: the first page of a mapped image holds its headers.
    unsafe {
        let pe = *((base + 0x3c) as *const u32) as usize;
        if pe > 0xF00 || *((base + pe) as *const u32) != 0x4550 {
            return None;
        }
        Some(*((base + pe + 8) as *const u32))
    }
}

unsafe fn found(base: usize, size: usize) {
    // SAFETY: as the callers say: a mapped image of `size` bytes.
    let game = unsafe { stamp(base, size) == Some(STAMP) && bytes_are(base, size, REGISTER, &REGISTER_HEAD) };
    if INSTALLED.load(Relaxed) || !game || INSTALLED.swap(true, Relaxed) {
        return;
    }
    BASE.store(base as u64, Relaxed);
    // SAFETY: inside the mapped image (checked).
    let (off, on) = unsafe {
        (bytes_are(base, size, SIGNED + 5, &UNSIGNED) && bytes_are(base, size, SIGNED, &SIGNED_HEAD[..5]), bytes_are(base, size, SIGNED, &SIGNED_HEAD))
    };
    SWITCH.store(off || on, Relaxed);
    // Hooked with or without loose files: the first call through it is the proof that the game runs this
    // image's code, which is what Czft asks for before it writes inside the game's archive.
    // SAFETY: the game's mapped code, its first bytes checked by the hook; no game code has run yet.
    match unsafe { hook::hook_entry(base + REGISTER, &REGISTER_HEAD, on_register) } {
        Ok(()) => log(&format!("game found at {base:#x}: loose files take the place of the game's own")),
        Err(e) => log(&format!("game found at {base:#x}, but the hook failed: {e}")),
    }
    if ARCHIVES.load(Relaxed) {
        // SAFETY: inside the mapped image (checked), before any game code runs.
        unsafe {
            if off {
                log("the check of the archive tables' signature is already off (another mod)");
            } else if !on {
                log("the check of the archive tables' signature is not where it is in this build: left alone, the game may refuse the changed archive");
            } else {
                match hook::patch(base + SIGNED + 5, &UNSIGNED) {
                    Ok(()) => log("the check of the archive tables' signature is off: the game takes the archive Czft changed"),
                    Err(e) => log(&format!("turning the signature check off failed: {e}")),
                }
            }
        }
    }
    // SAFETY: as above.
    unsafe {
        tex::install(base);
        addon::install(base, size);
        menu::install(base, size);
    }
}

#[repr(C)]
struct UnicodeString {
    length: u16,
    maximum: u16,
    buffer: *const u16,
}

#[repr(C)]
struct LoadedData {
    flags: u32,
    full_name: *const UnicodeString,
    base_name: *const UnicodeString,
    base: *mut c_void,
    size: u32,
}

unsafe extern "system" fn notified(reason: u32, data: *const LoadedData, _ctx: *mut c_void) {
    if reason != 1 || data.is_null() {
        return;
    }
    // SAFETY: the loader's notification data, valid for this call: the module just mapped.
    unsafe { found((*data).base as usize, (*data).size as usize) };
}

type Register = unsafe extern "system" fn(
    u32,
    unsafe extern "system" fn(u32, *const LoadedData, *mut c_void),
    *mut c_void,
    *mut *mut c_void,
) -> i32;

unsafe fn watch_modules() {
    let ntdll: Vec<u16> = "ntdll.dll\0".encode_utf16().collect();
    // SAFETY: NUL-terminated names; ntdll is always loaded.
    let register = unsafe { GetProcAddress(GetModuleHandleW(ntdll.as_ptr()), c"LdrRegisterDllNotification".as_ptr().cast()) };
    let Some(register) = register else {
        log("no LdrRegisterDllNotification");
        return;
    };
    // SAFETY: the documented signature; the cookie is never used to unregister.
    let status = unsafe {
        let register: Register = std::mem::transmute(register);
        let mut cookie = std::ptr::null_mut();
        register(0, notified, std::ptr::null_mut(), &mut cookie)
    };
    if status != 0 {
        log(&format!("module notification not registered: {status:#x}"));
    }
}

unsafe fn scan_modules() {
    use windows_sys::Win32::System::ProcessStatus::{K32EnumProcessModules, K32GetModuleInformation, MODULEINFO};
    use windows_sys::Win32::System::Threading::GetCurrentProcess;
    let mut modules = vec![std::ptr::null_mut(); 1024];
    let mut needed = 0u32;
    // SAFETY: room for that many handles.
    let ok = unsafe {
        K32EnumProcessModules(GetCurrentProcess(), modules.as_mut_ptr(), (modules.len() * size_of::<HMODULE>()) as u32, &mut needed)
    };
    if ok == 0 {
        return;
    }
    let count = (needed as usize / size_of::<HMODULE>()).min(modules.len());
    for &module in &modules[..count] {
        // SAFETY: plain data, filled by the call.
        let mut info: MODULEINFO = unsafe { std::mem::zeroed() };
        // SAFETY: a module of this process; then a loaded module of `SizeOfImage` bytes.
        unsafe {
            if K32GetModuleInformation(GetCurrentProcess(), module, &mut info, size_of::<MODULEINFO>() as u32) != 0 {
                found(info.lpBaseOfDll as usize, info.SizeOfImage as usize);
            }
        }
    }
}

// ---- The swap -----------------------------------------------------------------------------------------

/// Before the registration of an entry: one we have a loose file for is registered as that file.
unsafe extern "C" fn on_register(regs: *mut Regs) {
    // SAFETY: the trampoline's saved registers, during this call.
    let r = unsafe { &mut *regs };
    if !PROVEN.swap(true, Relaxed) {
        if SWITCH.load(Relaxed) {
            let text = format!("carloader {}: this runner runs the game's own code and the archive signature check is where it is known.\r\nCzft may install inside the game's archive here. Written anew by every start of the game.\r\n", env!("CARGO_PKG_VERSION"));
            match std::fs::write(root().join("mods").join("carloader").join(READY), text) {
                Ok(()) => log("this runner can take a changed archive: archives-ok.txt written"),
                Err(e) => log(&format!("archives-ok.txt was not written: {e}")),
            }
        } else {
            log("the game runs this image, but the signature check is not where it is known: no archives-ok.txt");
        }
    }
    let Some(files) = FILES.get() else { return };
    if files.is_empty() && !addon::any() {
        return;
    }
    let b = BASE.load(Relaxed);
    let handle = r.rdx as u32;
    // SAFETY: the game's own globals; each is checked before it is used.
    let (collections, raw) = unsafe { (*((b + COLLECTIONS) as *const u64), *((b + RAW) as *const u64)) };
    if !pointer_ok(collections) || !pointer_ok(raw) {
        return;
    }
    // SAFETY: the loose streamer, a live object: its first word is its method table.
    if unsafe { *(raw as *const u64) } != b + RAW_METHODS {
        return;
    }
    // SAFETY: the game's own lookup, called as the registration itself calls it next.
    let collection = unsafe {
        let of: unsafe extern "C" fn(u64, u32) -> u64 = std::mem::transmute((b + COLLECTION_OF) as usize);
        of(collections, handle)
    };
    if !pointer_ok(collection) || collection == raw {
        return;
    }
    // SAFETY: a collection's method table and two of its methods, as the registration calls them.
    let (name, ty, name32) = unsafe {
        let methods = *(collection as *const u64);
        if !pointer_ok(methods) {
            return;
        }
        let name: unsafe extern "C" fn(u64, u32) -> u64 = std::mem::transmute(*((methods as usize + NAME) as *const usize));
        let name = name(collection, handle);
        if !files.contains_key(&name) && !addon::any() {
            return;
        }
        let ty: unsafe extern "C" fn(u64, u32) -> u32 = std::mem::transmute(*((methods as usize + TYPE) as *const usize));
        let name32: unsafe extern "C" fn(u64, u32) -> u32 = std::mem::transmute(*((methods as usize + NAME - 8) as *const usize));
        (name, ty(collection, handle) as u8, name32(collection, handle))
    };
    // a loose file of that name first; then an archive's asset map with the new cars' rows
    let own = files.get(&name).and_then(|all| all.iter().find(|f| f.0 == ty)).map(|f| &f.1);
    let Some(path) = own.or_else(|| addon::map_for(name, ty)) else { return };
    // SAFETY: the streamer's own way to add a file by its path; it takes its own lock.
    let index = unsafe {
        let add: unsafe extern "C" fn(u64, *const u8, u8, u8) -> u32 = std::mem::transmute((b + RAW_ADD) as usize);
        add(raw, path.as_ptr().cast(), 1, 0xFF) & 0xFFFF
    };
    if index == 0xFFFF {
        log(&format!("the game could not open {}: its own entry stays", path.to_string_lossy()));
        return;
    }
    // A new cars' file is not named like the entry it stands for: the game is told the entry's names.
    // SAFETY: this build's image, its loose streamer checked above.
    if own.is_none() && !unsafe { addon::name_swap(b, index, name32, name) } {
        log(&format!("the names of {} could not be set: the game's own entry stays", path.to_string_lossy()));
        return;
    }
    // The loose streamer is collection 0: its handles are the bare index.
    r.rdx = index as u64;
    let n = SWAPPED.fetch_add(1, Relaxed) + 1;
    log(&format!("in place of the game's entry {handle:#x}: {} (index {index}, {n} so far)", path.to_string_lossy()));
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn name_hashes_are_the_archives() {
        assert_eq!(name64("data/version.txt"), 0xb251_91f9_e85d_fda4);
        assert_eq!(name64("persistent_assets/busy_spinner"), 0x96dc_f0ed_eacf_2eca);
        assert_eq!(name64("picador"), 0x0bf6_0e40_7434_5147);
        assert_eq!(name64("Picador_HI"), 0xed31_631e_c36a_dea3);
    }
}
