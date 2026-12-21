//! New cars: cars with names of their own, beside the game's (nothing of the game's is replaced).
//!
//! Czft writes them under `mods\carloader\new`:
//!
//! ```text
//! new\<car>\<car>.zft, <car>_hi.zft, <car>_mid.zft     the car's three model files
//! new\<car>\hullinfo.zmt, handlinginfo.zmt, vehicleinfostr.zmt
//!                                                      its three side records (the game names them `<car>/<record>`)
//! new\<car>\car.txt                                    `group=<the vehicle archive whose asset map lists it>`
//! new\<group>.zmt                                      that archive's asset map with the new cars' rows added
//! new\vehiclehandling.zmt                              the game's handling table with the new cars' rows added
//! new\vehiclelist.zmt                                  the game's list of cars with the new cars' names added
//! new\merged.zmt                                       the game's one record of all cars with the new cars inside
//! ```
//!
//! The game makes its cars from that one record and the list, so a new car is put inside both (its own
//! `vehicleinfo` and `lights` records, which Czft keeps beside the others, are only what it is built from).
//! A car needs all of it at once: its files handed to the game's streamer under the car's own names, its
//! side records asked of the vehicle store, a row in its archive's asset map and a row in the handling table.
//! With a piece missing the game stops (a car listed in a map with no files, a car spawned with no handling
//! row), so it is all or nothing: one incomplete car or one hook that does not take, and no new car and no
//! changed map is given to the game.

use std::collections::HashMap;
use std::ffi::CString;
use std::path::Path;
use std::sync::OnceLock;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering::Relaxed};

use crate::hook::{self, Regs};
use crate::{BASE, EXTENSIONS, RAW, RAW_ADD, RAW_METHODS, REGISTER, log, name64, pointer_ok};

/// Builds a request for a record of a store: `(store, description, flag)`.
const REQUEST: usize = 0x1A6_66A0;
const REQUEST_HEAD: [u8; 6] = [0x41, 0x57, 0x41, 0x56, 0x41, 0x55];
/// The vehicle records' store: its method table.
const VEHICLES: u64 = 0x63D_F3A0;
/// Makes an empty description, and puts a text in one of its two names (record at +0x10, car at +0x30).
const DESC_INIT: u64 = 0x581_50C0;
const ASSIGN: u64 = 0x79_E350;
/// Loads the handling table from the path in `rcx` (no extension; `.zmt` is added by the game).
const TABLE: usize = 0x1DF_B0A0;
const TABLE_HEAD: [u8; 6] = [0x41, 0x57, 0x41, 0x56, 0x41, 0x55];
/// The loose streamer's methods for an entry's 32-bit and 64-bit name.
const NAME32: u64 = 0x2B0;
const NAME64: u64 = 0x2B8;

/// The records asked of the vehicle store. Not `vehicleinfo` nor `lights`: the game takes those from its one
/// record of all cars, and a car asked for apart from it costs every car its high detail.
const RECORDS: [&str; 3] = ["hullinfo", "handlinginfo", "vehicleinfostr"];
/// The game's list of cars and its one record of all cars: their entries' names in the vehicle records archive.
const LIST: u64 = 0xfbdb_cf41_2c1e_487f;
const MERGED: u64 = 0x6c51_5f36_5f7b_df08;
const MODELS: [&str; 3] = ["", "_hi", "_mid"];

struct File {
    path: CString,
    /// The names the game must see; 0 = the streamer's own (the file's name).
    name32: u32,
    name64: u64,
}

struct Found {
    cars: Vec<CString>,
    files: Vec<File>,
    /// The changed asset maps: archive name hash -> (type, path).
    maps: HashMap<u64, (u8, CString)>,
    /// The handling table's path without its extension.
    handling: CString,
}

static FOUND: OnceLock<Option<Found>> = OnceLock::new();
/// The hooks are in: the changed maps and table may be given to the game.
static ON: AtomicBool = AtomicBool::new(false);
static DONE: AtomicBool = AtomicBool::new(false);
static ORIG32: AtomicU64 = AtomicU64::new(0);
static ORIG64: AtomicU64 = AtomicU64::new(0);
/// streamer index -> the names the game must see.
static NAMES: OnceLock<HashMap<u32, (u32, u64)>> = OnceLock::new();
/// The same for a file given in place of an archive's entry: it keeps the entry's own names.
static SWAPS: std::sync::Mutex<Vec<(u32, u32, u64)>> = std::sync::Mutex::new(Vec::new());
static NAMED: AtomicBool = AtomicBool::new(false);

fn swap_names(index: u32) -> Option<(u32, u64)> {
    let swaps = SWAPS.lock().ok()?;
    swaps.iter().find(|s| s.0 == index).map(|s| (s.1, s.2))
}

/// Puts the two name answers in the loose streamer's method table (once).
///
/// # Safety
/// The game image at `b` is this build and its loose streamer's method table is there.
unsafe fn take_names(b: u64) -> Result<(), String> {
    if NAMED.swap(true, Relaxed) {
        return Ok(());
    }
    // SAFETY: the method table of this build, inside the mapped image.
    unsafe {
        ORIG32.store(*((b + RAW_METHODS + NAME32) as *const u64), Relaxed);
        ORIG64.store(*((b + RAW_METHODS + NAME64) as *const u64), Relaxed);
        hook::patch((b + RAW_METHODS + NAME32) as usize, &(name32_of as *const () as usize as u64).to_le_bytes())
            .and_then(|()| hook::patch((b + RAW_METHODS + NAME64) as usize, &(name64_of as *const () as usize as u64).to_le_bytes()))
            .map_err(|e| e.to_string())
    }
}

/// A loose file at `index` stands for an archive entry with these names: the game must see them.
///
/// # Safety
/// As [`take_names`].
pub unsafe fn name_swap(b: u64, index: u32, name32: u32, name64: u64) -> bool {
    if let Ok(mut swaps) = SWAPS.lock() {
        swaps.push((index, name32, name64));
    }
    // SAFETY: the caller's promise.
    unsafe { take_names(b) }.is_ok()
}

/// The game's 32-bit name hash (lowercase).
pub fn joaat(name: &str) -> u32 {
    let mut h = 0u32;
    for c in name.bytes() {
        h = h.wrapping_add(c.to_ascii_lowercase() as u32);
        h = h.wrapping_add(h << 10);
        h ^= h >> 6;
    }
    h = h.wrapping_add(h << 3);
    h ^= h >> 11;
    h.wrapping_add(h << 15)
}

fn c_path(path: &Path) -> Option<CString> {
    let text = path.to_str().filter(|t| t.is_ascii() && t.len() < 240)?;
    CString::new(text).ok()
}

/// Reads `mods\carloader\new`. True when there are new cars and every piece of every one is there.
pub fn load(dir: &Path) -> bool {
    FOUND.get_or_init(|| read(dir)).is_some()
}

fn read(dir: &Path) -> Option<Found> {
    let list = std::fs::read_dir(dir).ok()?;
    let mut found = Found { cars: Vec::new(), files: Vec::new(), maps: HashMap::new(), handling: CString::default() };
    let mut groups = Vec::new();
    let mut whole = true;
    for entry in list.flatten() {
        let path = entry.path();
        if !path.is_dir() {
            continue;
        }
        let Some(car) = path.file_name().and_then(|n| n.to_str()).map(str::to_ascii_lowercase) else { continue };
        if car.is_empty() || !car.bytes().all(|c| c.is_ascii_lowercase() || c.is_ascii_digit() || c == b'_') {
            log(&format!("new cars: the folder {} is not a car's name: left alone", path.display()));
            continue;
        }
        let info = std::fs::read_to_string(path.join("car.txt")).unwrap_or_default();
        let group = info.lines().find_map(|l| l.trim().strip_prefix("group=")).map(|g| g.trim().to_ascii_lowercase());
        let Some(group) = group.filter(|g| !g.is_empty()) else {
            log(&format!("new cars: {car} has no car.txt with its group"));
            whole = false;
            continue;
        };
        let mut files = Vec::new();
        for suffix in MODELS {
            let file = path.join(format!("{car}{suffix}.zft"));
            match c_path(&file).filter(|_| file.is_file()) {
                Some(c) => files.push(File { path: c, name32: 0, name64: 0 }),
                None => {
                    log(&format!("new cars: {car} lacks {} (or its path is too long or not plain English letters)", file.display()));
                    whole = false;
                }
            }
        }
        for record in RECORDS {
            let file = path.join(format!("{record}.zmt"));
            let name = format!("{car}/{record}");
            match c_path(&file).filter(|_| file.is_file()) {
                Some(c) => files.push(File { path: c, name32: joaat(&name), name64: name64(&name) }),
                None => {
                    log(&format!("new cars: {car} lacks {}", file.display()));
                    whole = false;
                }
            }
        }
        let Ok(name) = CString::new(car.clone()) else { continue };
        log(&format!("new car: {car} (in {group})"));
        found.cars.push(name);
        found.files.extend(files);
        if !groups.contains(&group) {
            groups.push(group);
        }
    }
    if found.cars.is_empty() && whole {
        return None;
    }
    let zmt = EXTENSIONS.iter().position(|e| *e == "zmt").unwrap_or(11) as u8;
    for group in &groups {
        let file = dir.join(format!("{group}.zmt"));
        match c_path(&file).filter(|_| file.is_file()) {
            Some(c) => {
                found.maps.insert(name64(group), (zmt, c));
            }
            None => {
                log(&format!("new cars: the asset map {} is not there", file.display()));
                whole = false;
            }
        }
    }
    for (file, entry) in [("vehiclelist.zmt", LIST), ("merged.zmt", MERGED)] {
        let path = dir.join(file);
        match c_path(&path).filter(|_| path.is_file()) {
            Some(c) => {
                found.maps.insert(entry, (zmt, c));
            }
            None => {
                log(&format!("new cars: {} is not there", path.display()));
                whole = false;
            }
        }
    }
    let table = dir.join("vehiclehandling.zmt");
    match c_path(&dir.join("vehiclehandling")).filter(|_| table.is_file()) {
        Some(c) => found.handling = c,
        None => {
            log(&format!("new cars: the handling table {} is not there", table.display()));
            whole = false;
        }
    }
    if !whole {
        log("new cars: something is missing, so no new car is given to the game (install the cars again from Czft)");
        return None;
    }
    log(&format!("new cars: {} ready", found.cars.len()));
    Some(found)
}

/// The changed asset map for the archive entry `name` of type `ty`, once the hooks are in.
pub fn map_for(name: u64, ty: u8) -> Option<&'static CString> {
    if !ON.load(Relaxed) {
        return None;
    }
    let found = FOUND.get()?.as_ref()?;
    found.maps.get(&name).filter(|m| m.0 == ty).map(|m| &m.1)
}

pub fn any() -> bool {
    ON.load(Relaxed)
}

/// Hooks the game for the new cars. `base`/`size`: the game image, already known to be this build.
///
/// # Safety
/// The game's mapped image, before any of its code runs.
pub unsafe fn install(base: usize, size: usize) {
    if !matches!(FOUND.get(), Some(Some(_))) {
        return;
    }
    // SAFETY: inside the mapped image.
    let known = unsafe { crate::bytes_are(base, size, REQUEST, &REQUEST_HEAD) && crate::bytes_are(base, size, TABLE, &TABLE_HEAD) };
    if !known {
        log("new cars: the game's code is not where it is known: no new car is given to the game");
        return;
    }
    // SAFETY: the game's mapped code, its first bytes checked; no game code has run yet.
    let hooked = unsafe { hook::hook_entry(base + REQUEST, &REQUEST_HEAD, on_request).and_then(|()| hook::hook_entry(base + TABLE, &TABLE_HEAD, on_table)) };
    match hooked {
        Ok(()) => {
            ON.store(true, Relaxed);
            log("new cars: hooked");
        }
        Err(e) => log(&format!("new cars: the hook failed ({e}): no new car is given to the game")),
    }
}

// Both stand in the streamer's method table, where the game may call them with more than the two
// arguments read here: all four register arguments go on to the game's own method untouched.
unsafe extern "C" fn name32_of(streamer: u64, handle: u64, a3: u64, a4: u64) -> u64 {
    if let Some(n) = NAMES.get().and_then(|n| n.get(&(handle as u32 & 0xFFFF))).filter(|n| n.0 != 0) {
        return u64::from(n.0);
    }
    if let Some(n) = swap_names(handle as u32 & 0xFFFF).filter(|n| n.0 != 0) {
        return u64::from(n.0);
    }
    // SAFETY: the game's own method this one stands in front of, with the caller's arguments.
    unsafe { std::mem::transmute::<usize, unsafe extern "C" fn(u64, u64, u64, u64) -> u64>(ORIG32.load(Relaxed) as usize)(streamer, handle, a3, a4) }
}

unsafe extern "C" fn name64_of(streamer: u64, handle: u64, a3: u64, a4: u64) -> u64 {
    if let Some(n) = NAMES.get().and_then(|n| n.get(&(handle as u32 & 0xFFFF))).filter(|n| n.1 != 0) {
        return n.1;
    }
    if let Some(n) = swap_names(handle as u32 & 0xFFFF).filter(|n| n.1 != 0) {
        return n.1;
    }
    // SAFETY: the game's own method this one stands in front of, with the caller's arguments.
    unsafe { std::mem::transmute::<usize, unsafe extern "C" fn(u64, u64, u64, u64) -> u64>(ORIG64.load(Relaxed) as usize)(streamer, handle, a3, a4) }
}

/// The first request made of the vehicle store: before it, the new cars' files are handed to the loose
/// streamer under their own names and their side records are asked of the same store.
unsafe extern "C" fn on_request(regs: *mut Regs) {
    let b = BASE.load(Relaxed);
    // SAFETY: the trampoline's saved registers, during this call.
    let store = unsafe { (*regs).rcx };
    // SAFETY: a live object's first word is its method table.
    if !pointer_ok(store) || unsafe { *(store as *const u64) } != b + VEHICLES {
        return;
    }
    if DONE.swap(true, Relaxed) {
        return;
    }
    let Some(Some(found)) = FOUND.get() else { return };
    // SAFETY: the game's own globals and routines of this build, each pointer checked before it is used;
    // called on the game's thread, as the game itself calls them here.
    unsafe {
        let raw = *((b + RAW) as *const u64);
        if !pointer_ok(raw) || *(raw as *const u64) != b + RAW_METHODS {
            log("new cars: the game's loose-file streamer is not there: nothing registered");
            return;
        }
        let add: unsafe extern "C" fn(u64, *const u8, u8, u8) -> u32 = std::mem::transmute((b + RAW_ADD) as usize);
        let register: unsafe extern "C" fn(*mut u32, u32) = std::mem::transmute(b as usize + REGISTER);
        let mut names = HashMap::new();
        let mut added = Vec::new();
        for file in &found.files {
            let index = add(raw, file.path.as_ptr().cast(), 1, 0xFF) & 0xFFFF;
            if index == 0xFFFF {
                log(&format!("new cars: the game could not open {}", file.path.to_string_lossy()));
                continue;
            }
            names.insert(index, (file.name32, file.name64));
            added.push(index);
        }
        let _ = NAMES.set(names);
        // The records are found by the names the game gives them, not by their files' names.
        if let Err(e) = take_names(b) {
            log(&format!("new cars: the streamer's names could not be set ({e}): nothing registered"));
            return;
        }
        for index in &added {
            let mut out = [0x0FFF_FFFFu32; 4];
            register(out.as_mut_ptr(), *index);
        }
        let init: unsafe extern "C" fn(*mut u64) = std::mem::transmute((b + DESC_INIT) as usize);
        let assign: unsafe extern "C" fn(*mut u64, *const u8) = std::mem::transmute((b + ASSIGN) as usize);
        let request: unsafe extern "C" fn(u64, *mut u64, u8) = std::mem::transmute(b as usize + REQUEST);
        for car in &found.cars {
            for record in RECORDS {
                let Ok(record) = CString::new(record) else { continue };
                let mut desc = [0u64; 24];
                init(desc.as_mut_ptr());
                assign(desc.as_mut_ptr().add(2), record.as_ptr().cast());
                assign(desc.as_mut_ptr().add(6), car.as_ptr().cast());
                request(store, desc.as_mut_ptr(), 0);
            }
        }
        log(&format!("new cars: {} files registered, {} cars asked of the vehicle store", added.len(), found.cars.len()));
    }
}

/// The handling table is about to be loaded: from the copy that has the new cars' rows.
unsafe extern "C" fn on_table(regs: *mut Regs) {
    let Some(Some(found)) = FOUND.get() else { return };
    // SAFETY: the trampoline's saved registers; the path is ours and lives as long as the process.
    unsafe { (*regs).rcx = found.handling.as_ptr() as u64 };
    log(&format!("new cars: the handling table is read from {}.zmt", found.handling.to_string_lossy()));
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn short_hashes_are_the_games() {
        assert_eq!(joaat("rancher"), 0x52db_01e0);
        assert_eq!(joaat("Rancher"), 0x52db_01e0);
        assert_eq!(joaat("vehiclehandling"), 0x06d3_d6cf);
    }
}
