//! Pictures of a converted car.
//!
//! The game loads the textures an archive entry names in the archive's own list; a loose file has no such
//! list, so a texture only it names would never be read. Each `.ctex` file in `mods\carloader` says which
//! of the game's textures a converted car draws with and holds the bytes to show in their place:
//!
//! ```text
//! "CZTX"  u32 version (1)  u32 textures
//! a texture:  u64 name  u32 pieces  u32 bytes
//!             pieces x { u64 file offset, u32 compressed, u32 size, u32 place, u32 0 }
//!             the texture's bytes, laid out as the game keeps them
//! ```
//!
//! The names are asked of the game's texture streamer once, the way the game asks for an entry's own (the
//! first time it does so for any entry), and kept for good. Before that, the storage queue's request method
//! is taken over (as ManualVI does for its stickers; either mod may come first), so a read of one of those
//! textures' pieces becomes a copy of the file's bytes.

use std::path::Path;
use std::sync::Mutex;
use std::sync::atomic::{AtomicU8, AtomicU64, AtomicUsize, Ordering::Relaxed};

use windows_sys::Win32::System::Memory::{PAGE_READWRITE, VirtualProtect};

use crate::hook::{self, Regs};
use crate::log;

/// The game's "ask for this entry's textures" routine (1.0.2.1) and its first instructions.
const ENTRY_TEXTURES: usize = 0x528_F2E0;
const ENTRY_TEXTURES_HEAD: [u8; 7] = [0x55, 0x41, 0x57, 0x41, 0x56, 0x41, 0x55];
/// Makes a request for a list of texture names: (the request's handle out, the list, priority, kind, flag).
const REQUEST: usize = 0x2E_AEB0;
const REQUEST_HEAD: [u8; 8] = [0x41, 0x56, 0x56, 0x57, 0x55, 0x53, 0x48, 0x83];
/// Says how much of a request's textures is wanted: (handle, 0.0 to 8.0).
const WANTED: usize = 0x528_F760;
const WANTED_HEAD: [u8; 8] = [0x81, 0xe1, 0xff, 0xff, 0xff, 0x1f, 0x74, 0x1c];
/// The kind the game gives the requests of car models, the priority it gives those of the car nearest the
/// player (0 to 3), and "all of it".
const KIND: u32 = 0;
const PRIORITY: u8 = 3;
const WHOLE: f32 = 8.0;

/// A piece of a texture as the game reads it from its database file.
struct Piece {
    offset: u64,
    compressed: u32,
    bytes: &'static [u8],
}

static BASE: AtomicU64 = AtomicU64::new(0);
/// 0: not asked yet, 1: asked, 2: given up.
static STATE: AtomicU8 = AtomicU8::new(0);
static TRIES: AtomicUsize = AtomicUsize::new(0);
static NAMES: Mutex<Vec<u64>> = Mutex::new(Vec::new());
static PIECES: Mutex<Vec<Piece>> = Mutex::new(Vec::new());

fn u32_at(d: &[u8], at: usize) -> Option<u32> {
    Some(u32::from_le_bytes(d.get(at..at + 4)?.try_into().ok()?))
}

fn u64_at(d: &[u8], at: usize) -> Option<u64> {
    Some(u64::from_le_bytes(d.get(at..at + 8)?.try_into().ok()?))
}

/// Reads one `.ctex` file: its textures' names and pieces are kept. `None`: not such a file, or cut short.
fn read(data: &'static [u8], names: &mut Vec<u64>, pieces: &mut Vec<Piece>) -> Option<usize> {
    if data.get(..4)? != b"CZTX" || u32_at(data, 4)? != 1 {
        return None;
    }
    let count = u32_at(data, 8)? as usize;
    let mut at = 12;
    for _ in 0..count {
        let name = u64_at(data, at)?;
        let (n, len) = (u32_at(data, at + 8)? as usize, u32_at(data, at + 12)? as usize);
        let list = at + 16;
        let bytes = data.get(list + n * 24..list + n * 24 + len)?;
        for i in 0..n {
            let p = list + i * 24;
            let (size, place) = (u32_at(data, p + 12)? as usize, u32_at(data, p + 16)? as usize);
            pieces.push(Piece { offset: u64_at(data, p)?, compressed: u32_at(data, p + 8)?, bytes: bytes.get(place..place + size)? });
        }
        if !names.contains(&name) {
            names.push(name);
        }
        at = list + n * 24 + len;
    }
    Some(count)
}

/// Reads every `.ctex` file of `dir` (and the folders in it). Whether any texture was found.
pub fn load(dir: &Path) -> bool {
    let mut names = Vec::new();
    let mut pieces = Vec::new();
    walk(dir, 0, &mut names, &mut pieces);
    let any = !names.is_empty();
    if any {
        log(&format!("pictures: {} textures in {} pieces", names.len(), pieces.len()));
    }
    *NAMES.lock().unwrap_or_else(|e| e.into_inner()) = names;
    *PIECES.lock().unwrap_or_else(|e| e.into_inner()) = pieces;
    any
}

fn walk(dir: &Path, depth: u32, names: &mut Vec<u64>, pieces: &mut Vec<Piece>) {
    let Ok(list) = std::fs::read_dir(dir) else { return };
    for entry in list.flatten() {
        let path = entry.path();
        if path.is_dir() {
            if depth < 4 {
                walk(&path, depth + 1, names, pieces);
            }
            continue;
        }
        if !path.extension().and_then(|e| e.to_str()).is_some_and(|e| e.eq_ignore_ascii_case("ctex")) {
            continue;
        }
        let Ok(data) = std::fs::read(&path) else { continue };
        // Kept for good: the game copies from it whenever it reads the texture again.
        let data: &'static [u8] = Box::leak(data.into_boxed_slice());
        match read(data, names, pieces) {
            Some(n) => log(&format!("pictures: {} ({n} textures)", path.display())),
            None => log(&format!("pictures: {} is not a picture file of this loader's, left out", path.display())),
        }
    }
}

/// Hooks the game's routine; call once the game image is known and before its code runs.
///
/// # Safety
/// `base` is the game's mapped image (1.0.2.1) and no thread runs its code yet.
pub unsafe fn install(base: usize) {
    if NAMES.lock().map_or(true, |n| n.is_empty()) {
        return;
    }
    BASE.store(base as u64, Relaxed);
    // The two routines called later are checked here: in another build of the game they are somewhere else, and
    // the cars then draw without their pictures instead of the game stopping.
    // SAFETY: the caller's promise: the image is mapped, and both addresses lie in its code.
    let same = unsafe {
        std::slice::from_raw_parts((base + REQUEST) as *const u8, REQUEST_HEAD.len()) == REQUEST_HEAD
            && std::slice::from_raw_parts((base + WANTED) as *const u8, WANTED_HEAD.len()) == WANTED_HEAD
    };
    if !same {
        log("pictures: off, this is another build of the game");
        return;
    }
    // SAFETY: the caller's promise; the hook checks the bytes.
    match unsafe { hook::hook_entry(base + ENTRY_TEXTURES, &ENTRY_TEXTURES_HEAD, on_entry_textures) } {
        Ok(()) => log("pictures: the game will be asked for them"),
        Err(e) => log(&format!("pictures: off, the hook failed: {e}")),
    }
}

/// Before the game asks for an entry's textures (so its texture streamer and storage queues are up): once
/// the storage queue's requests come through here, ours are asked for the same way.
unsafe extern "C" fn on_entry_textures(_regs: *mut Regs) {
    if STATE.load(Relaxed) != 0 {
        return;
    }
    let base = BASE.load(Relaxed) as usize;
    // SAFETY: the game's mapped image; the storage objects are the runner's, used as the game uses them.
    let ready = unsafe {
        if ENQUEUE.load(Relaxed) != 0 {
            Ok(true)
        } else {
            match hook_queue(base) {
                Ok(true) => own_queue().map(|()| true),
                other => other,
            }
        }
    };
    match ready {
        Ok(true) => {}
        // (The game's storage import is not bound yet: the next call asks again, for a while.)
        Ok(false) => {
            if TRIES.fetch_add(1, Relaxed) > 100_000 && STATE.swap(2, Relaxed) == 0 {
                log("pictures: off, the game's storage was not found");
            }
            return;
        }
        Err(e) => {
            if STATE.swap(2, Relaxed) == 0 {
                log(&format!("pictures: off, {e}"));
            }
            return;
        }
    }
    if STATE.swap(1, Relaxed) != 0 {
        return;
    }
    let names: &'static [u64] = Box::leak(NAMES.lock().unwrap_or_else(|e| e.into_inner()).clone().into_boxed_slice());
    #[repr(C)]
    struct List {
        names: *const u64,
        count: u32,
    }
    let list = List { names: names.as_ptr(), count: names.len() as u32 };
    let mut handle: u32 = 0x8000_0000;
    // SAFETY: the game's own two routines, called as its routine hooked here calls them, on its thread.
    unsafe {
        let request: unsafe extern "C" fn(*mut u32, *const List, u8, u32, u8) = std::mem::transmute(base + REQUEST);
        request(&mut handle, &list, PRIORITY, KIND, 0);
        let wanted: unsafe extern "C" fn(u32, f32) = std::mem::transmute(base + WANTED);
        wanted(handle, WHOLE);
    }
    // The handle is never given back: the textures stay. What the game wants of a request fades unless whoever
    // made it says so again (its own objects do on every update), so a thread of ours keeps saying it; the
    // routine only raises a number in the request, with an interlocked write.
    log(&format!("pictures: asked for {} textures (request {handle:#x})", names.len()));
    if handle & 0x1fff_ffff != 0 {
        std::thread::spawn(move || {
            // SAFETY: the game's routine, as above; the request is never released.
            let wanted: unsafe extern "C" fn(u32, f32) = unsafe { std::mem::transmute(base + WANTED) };
            loop {
                std::thread::sleep(std::time::Duration::from_millis(50));
                unsafe { wanted(handle, WHOLE) };
            }
        });
    }
}

// ---- The storage queue ------------------------------------------------------------------------------------

/// DirectStorage request options.
const ZLIB: u64 = 1;
const BCPACK: u64 = 0xf << 1;
const MEMORY_SOURCE: u64 = 1 << 22;

type GetFactory = unsafe extern "system" fn(*const u8, *mut *mut usize) -> i32;
type CreateQueue = unsafe extern "system" fn(usize, *const u8, *const u8, *mut *mut usize) -> i32;
type Release = unsafe extern "system" fn(usize) -> u32;
type Enqueue = unsafe extern "system" fn(usize, *const u8);

/// IDStorageFactory and IDStorageQueue.
const FACTORY_IID: [u8; 16] = guid(0x6295_9d11, 0xd45f, 0x4884, [0xa0, 0xa3, 0xf7, 0x86, 0x2e, 0xa2, 0x43, 0xae]);
const QUEUE_IID: [u8; 16] = guid(0xcfdb_d83f, 0x9e06, 0x4fda, [0x8e, 0xa5, 0x69, 0x04, 0x21, 0x23, 0xf0, 0x92]);

const fn guid(a: u32, b: u16, c: u16, d: [u8; 8]) -> [u8; 16] {
    let a = a.to_le_bytes();
    let b = b.to_le_bytes();
    let c = c.to_le_bytes();
    [a[0], a[1], a[2], a[3], b[0], b[1], c[0], c[1], d[0], d[1], d[2], d[3], d[4], d[5], d[6], d[7]]
}

/// Where the game's import descriptors are in its file (1.0.2.1): the runner points the header's import
/// directory elsewhere once it has bound the imports, and leaves the file's table in place.
const FILE_IMPORTS: usize = 0x0679_1ab4;

/// The bound address of an import of the module at `image`, once the runner has bound it.
unsafe fn bound_import(image: usize, dll: &str, name: &[u8]) -> Option<usize> {
    let rd32 = |at: usize| unsafe { (at as *const u32).read_unaligned() } as usize;
    let rd64 = |at: usize| unsafe { (at as *const u64).read_unaligned() } as usize;
    let nt = image + rd32(image + 0x3c);
    let size = rd32(nt + 0x18 + 0x38);
    let inside = |rva: usize| rva != 0 && rva < size;
    for imports in [rd32(nt + 0x18 + 0x70 + 8), FILE_IMPORTS] {
        if !inside(imports) {
            continue;
        }
        let mut desc = image + imports;
        for _ in 0..512 {
            let (names, name_rva, thunks) = (rd32(desc), rd32(desc + 12), rd32(desc + 16));
            if !inside(name_rva) {
                break;
            }
            // SAFETY: a NUL-terminated name inside the image.
            let module = unsafe { std::ffi::CStr::from_ptr((image + name_rva) as *const _) }.to_string_lossy().to_ascii_lowercase();
            if module.starts_with(dll) && inside(names) && inside(thunks) {
                for i in 0..512 {
                    let entry = rd64(image + names + 8 * i);
                    if entry == 0 {
                        break;
                    }
                    if entry >> 63 != 0 || !inside(entry) {
                        continue;
                    }
                    // SAFETY: IMAGE_IMPORT_BY_NAME: a hint, then the name.
                    let found = unsafe { std::ffi::CStr::from_ptr((image + entry + 2) as *const _) };
                    if found.to_bytes() == name {
                        let bound = rd64(image + thunks + 8 * i);
                        // Unbound, the slot still holds the name's offset in the image.
                        return (bound != entry && (bound < image || bound >= image + size)).then_some(bound);
                    }
                }
            }
            desc += 20;
        }
    }
    None
}

/// The runner's queue-making method (the factory's slot 10), while ours stands in it.
static CREATE: AtomicUsize = AtomicUsize::new(0);
/// The storage factory, once found.
static FACTORY: AtomicUsize = AtomicUsize::new(0);
/// The queues' request method that ours stands in for (the runner's, or another mod's before ours).
static ENQUEUE: AtomicUsize = AtomicUsize::new(0);
static SERVED: AtomicUsize = AtomicUsize::new(0);

/// Writes `ours` into method `index` of the table at `table`; the method that was there, or `None`.
unsafe fn patch(table: usize, index: usize, ours: usize) -> Option<usize> {
    let slot = (table as *mut usize).wrapping_add(index);
    let mut old = 0;
    // SAFETY: a method table of the runner's (static, read-only); made writable for the one word.
    unsafe {
        if VirtualProtect(slot.cast(), 8, PAGE_READWRITE, &mut old) == 0 {
            return None;
        }
        let was = slot.read();
        if was != ours {
            slot.write(ours);
        }
        VirtualProtect(slot.cast(), 8, old, &mut old);
        Some(was)
    }
}

/// The queues' method table (shared by every queue): its request method (slot 3) becomes [`enqueue`]. Done
/// once: the method found there is the one ours hands on to.
unsafe fn hook_requests(queue: usize) -> bool {
    if ENQUEUE.load(Relaxed) != 0 {
        return true;
    }
    // SAFETY: a queue of the runner's: its method table first.
    let table = unsafe { *(queue as *const usize) };
    let ours = enqueue as *const () as usize;
    // SAFETY: as above.
    match unsafe { patch(table, 3, ours) } {
        Some(was) if was != ours => {
            ENQUEUE.store(was, Relaxed);
            log("pictures: the texture reads come through here");
            true
        }
        Some(_) => true,
        None => false,
    }
}

/// In the factory's queue-making slot: a queue the game makes later shows the queues' method table.
unsafe extern "system" fn create_queue(factory: usize, desc: *const u8, iid: *const u8, out: *mut *mut usize) -> i32 {
    // SAFETY: the method that stood there, with the caller's arguments.
    let hr = unsafe { std::mem::transmute::<usize, CreateQueue>(CREATE.load(Relaxed))(factory, desc, iid, out) };
    if hr >= 0 && ENQUEUE.load(Relaxed) == 0 {
        // SAFETY: the queue just made.
        if let Some(queue) = (unsafe { out.as_ref() }).map(|q| *q as usize).filter(|&q| q != 0) {
            unsafe { hook_requests(queue) };
        }
    }
    hr
}

/// Finds the storage factory through the game's import and takes its queue-making slot. `Ok(false)`: the
/// import is not bound yet.
unsafe fn hook_queue(image: usize) -> Result<bool, &'static str> {
    if FACTORY.load(Relaxed) != 0 {
        return Ok(true);
    }
    // SAFETY: the caller's image.
    let Some(get) = (unsafe { bound_import(image, "xcrdapi", b"DStorageGetFactory") }) else { return Ok(false) };
    let mut factory: *mut usize = std::ptr::null_mut();
    // SAFETY: the runner's DStorageGetFactory, as the game calls it (it hands out one static object).
    let hr = unsafe { std::mem::transmute::<usize, GetFactory>(get)(FACTORY_IID.as_ptr(), &mut factory) };
    if hr < 0 || factory.is_null() {
        return Err("no storage factory");
    }
    // SAFETY: the factory's method table; slot 10 makes a queue.
    let table = unsafe { *factory };
    match unsafe { patch(table, 10, create_queue as *const () as usize) } {
        Some(was) if was != create_queue as *const () as usize => CREATE.store(was, Relaxed),
        Some(_) => {}
        None => return Err("the storage factory's table cannot be written"),
    }
    FACTORY.store(factory as usize, Relaxed);
    Ok(true)
}

/// The game made its queues before ours stood in the factory: a queue of ours shows the method table.
unsafe fn own_queue() -> Result<(), &'static str> {
    if ENQUEUE.load(Relaxed) != 0 {
        return Ok(());
    }
    let factory = FACTORY.load(Relaxed);
    let create = CREATE.load(Relaxed);
    if factory == 0 || create == 0 {
        return Err("no storage factory");
    }
    // The queue's description: source type, capacity, priority, name, and the field the game sets to 1.
    #[repr(C)]
    struct Desc {
        source: u64,
        capacity: u16,
        priority: i8,
        name: *const u8,
        unknown: u64,
    }
    let desc = Desc { source: 0, capacity: 8, priority: 0, name: c"carloader pictures".as_ptr().cast(), unknown: 1 };
    let mut queue: *mut usize = std::ptr::null_mut();
    // SAFETY: the queue-making method, as the game calls it.
    let hr = unsafe { std::mem::transmute::<usize, CreateQueue>(create)(factory, (&raw const desc).cast(), QUEUE_IID.as_ptr(), &mut queue) };
    if hr < 0 || queue.is_null() {
        return Err("no storage queue");
    }
    // SAFETY: our queue; slot 2 releases it once its table is known.
    unsafe {
        let hooked = hook_requests(queue as usize);
        std::mem::transmute::<usize, Release>(*((*queue as *const usize).add(2)))(queue as usize);
        if hooked && ENQUEUE.load(Relaxed) != 0 { Ok(()) } else { Err("the storage queue's table cannot be written") }
    }
}

/// The queue's request slot: a read of one of our pieces becomes a copy of the picture file's bytes.
unsafe extern "system" fn enqueue(queue: usize, request: *const u8) {
    let original = ENQUEUE.load(Relaxed);
    if !request.is_null() {
        // SAFETY: the game's request: options, destination, page offset, destination size, source, offset,
        // source size, intermediate size, tag, name (0x48 bytes).
        let (options, size, offset, compressed) = unsafe {
            (
                (request as *const u64).read_unaligned(),
                (request.add(0x18) as *const u32).read_unaligned(),
                (request.add(0x28) as *const u64).read_unaligned(),
                (request.add(0x30) as *const u32).read_unaligned(),
            )
        };
        if options & MEMORY_SOURCE == 0 && options & (ZLIB | BCPACK) != 0 {
            // (The read's size: the compressed bytes, exact or rounded up, at most to the next piece.)
            let found = PIECES.lock().ok().and_then(|all| {
                all.iter()
                    .find(|p| p.offset == offset && p.bytes.len() == size as usize && compressed <= p.compressed.saturating_add(0x100) && compressed + 0x1000 > p.compressed)
                    .map(|p| p.bytes)
            });
            if let Some(bytes) = found {
                let mut copy = [0u8; 0x48];
                // SAFETY: as above; the runner copies the request when it is enqueued.
                unsafe { std::ptr::copy_nonoverlapping(request, copy.as_mut_ptr(), 0x48) };
                copy[0..8].copy_from_slice(&((options & !(ZLIB | BCPACK)) | MEMORY_SOURCE).to_le_bytes());
                copy[0x20..0x28].copy_from_slice(&(bytes.as_ptr() as u64).to_le_bytes());
                copy[0x28..0x30].copy_from_slice(&0u64.to_le_bytes());
                copy[0x30..0x34].copy_from_slice(&size.to_le_bytes());
                copy[0x34..0x38].copy_from_slice(&0u32.to_le_bytes());
                if SERVED.fetch_add(1, Relaxed) < 32 {
                    log(&format!("pictures: a piece given ({size:#x} bytes for the read at {offset:#x})"));
                }
                // SAFETY: the method ours stands in for, with our copy (kept on this stack for the call).
                unsafe { std::mem::transmute::<usize, Enqueue>(original)(queue, copy.as_ptr()) };
                return;
            }
        }
    }
    // SAFETY: the method ours stands in for, with the game's arguments.
    unsafe { std::mem::transmute::<usize, Enqueue>(original)(queue, request) }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_picture_file_is_read_whole_or_not_at_all() {
        let mut file = b"CZTX".to_vec();
        file.extend_from_slice(&1u32.to_le_bytes());
        file.extend_from_slice(&1u32.to_le_bytes());
        file.extend_from_slice(&0x1122_3344_5566_7788u64.to_le_bytes());
        file.extend_from_slice(&2u32.to_le_bytes());
        file.extend_from_slice(&6u32.to_le_bytes());
        for (offset, compressed, size, place) in [(0x1000u64, 0x300u32, 2u32, 0u32), (0x2000, 0x500, 4, 2)] {
            file.extend_from_slice(&offset.to_le_bytes());
            file.extend_from_slice(&compressed.to_le_bytes());
            file.extend_from_slice(&size.to_le_bytes());
            file.extend_from_slice(&place.to_le_bytes());
            file.extend_from_slice(&0u32.to_le_bytes());
        }
        file.extend_from_slice(&[1, 2, 3, 4, 5, 6]);
        let whole: &'static [u8] = Box::leak(file.clone().into_boxed_slice());
        let (mut names, mut pieces) = (Vec::new(), Vec::new());
        assert_eq!(read(whole, &mut names, &mut pieces), Some(1));
        assert_eq!(names, [0x1122_3344_5566_7788]);
        assert_eq!(pieces.len(), 2);
        assert_eq!((pieces[1].offset, pieces[1].compressed, pieces[1].bytes), (0x2000, 0x500, &[3u8, 4, 5, 6][..]));
        let cut: &'static [u8] = Box::leak(file[..file.len() - 1].to_vec().into_boxed_slice());
        assert_eq!(read(cut, &mut Vec::new(), &mut Vec::new()), None);
        assert_eq!(read(b"RSC8....", &mut Vec::new(), &mut Vec::new()), None);
    }
}
