//! A small list of the installed cars, in the game: a key opens it, the arrows pick a car, Enter puts it
//! in front of the player. No code to type.
//!
//! The cars are those of `mods\carloader`: the new ones (`new\<car>`, by the title of their `car.txt`) and
//! the game cars that got another model (`<car>_hi.zft`, by the game's name).
//!
//! The car is made by the game's own routine for its vehicle cheats, which takes any model name: it loads the
//! model, puts the car before the player and remembers it, to take it away at the next one. Here the
//! remembered car is forgotten first, so every car stays. The routine must run on the game's own turn: it
//! is called from a hook on a routine the game's scripts call every frame (the one answering "who is the
//! player"), never from the list's own thread.
//!
//! A model that is not in memory yet the routine loads at once, which the game does not allow in the
//! middle of its scripts (it stops itself). So the model is asked for first, the quiet way, and the routine
//! is called only when the game says the model is there.
//!
//! The list is a window of its own over the game's (no focus, clicks go through it), drawn by Windows; it
//! reads the keys only while the game's window is the one in front.
//!
//! `mods\carloader\menu.txt`: `key=<virtual key, hex>` picks another key than F4 (F5 to F10 are the runners' and other mods' own), `off` turns the list off.

use std::ffi::c_void;
use std::path::Path;
use std::sync::atomic::{AtomicBool, AtomicU64, AtomicUsize, Ordering::Relaxed};
use std::sync::OnceLock;

use windows_sys::Win32::Foundation::{COLORREF, HWND, LPARAM, LRESULT, RECT, WPARAM};
use windows_sys::Win32::Graphics::Gdi::{
    BeginPaint, CLEARTYPE_QUALITY, CreateFontW, CreateSolidBrush, DT_END_ELLIPSIS, DT_LEFT, DT_NOPREFIX, DT_RIGHT, DT_SINGLELINE, DT_VCENTER,
    DeleteObject, DrawTextW, EndPaint, FillRect, InvalidateRect, PAINTSTRUCT, SelectObject, SetBkMode, SetTextColor, TRANSPARENT,
};
use windows_sys::Win32::System::LibraryLoader::GetModuleHandleW;
use windows_sys::Win32::System::Threading::GetCurrentProcessId;
use windows_sys::Win32::UI::Input::KeyboardAndMouse::GetAsyncKeyState;
use windows_sys::Win32::UI::WindowsAndMessaging::{
    CreateWindowExW, DefWindowProcW, DispatchMessageW, GetForegroundWindow, GetWindowRect, GetWindowThreadProcessId, HWND_TOPMOST, LWA_ALPHA,
    MSG, PM_REMOVE, PeekMessageW, RegisterClassW, SW_HIDE, SW_SHOWNOACTIVATE, SWP_NOACTIVATE, SetLayeredWindowAttributes, SetWindowPos,
    ShowWindow, TranslateMessage, WM_PAINT, WNDCLASSW, WS_EX_LAYERED, WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW, WS_EX_TOPMOST, WS_EX_TRANSPARENT,
    WS_POPUP,
};

use crate::hook::{self, Regs};
use crate::log;

/// The handler of the scripts' "who is the player" (push rsi; push rdi; push rbx; sub rsp, 0x30): called by
/// the game's scripts every frame, on the game's own turn.
const TURN: usize = 0x450_4480;
const TURN_HEAD: [u8; 7] = [0x56, 0x57, 0x53, 0x48, 0x83, 0xEC, 0x30];
/// The game's maker of a cheat's vehicle: `rcx` the model's name (64 bits).
const MAKE: usize = 0x301_1D30;
const MAKE_HEAD: [u8; 8] = [0x56, 0x48, 0x81, 0xEC, 0xE0, 0x07, 0x00, 0x00];
/// The game's lookup of a model by name: `rcx` the name, `rdx` where its number goes, `r8b` 0.
const MODEL: usize = 0xB_F810;
const MODEL_HEAD: [u8; 7] = [0x56, 0x57, 0x55, 0x53, 0x48, 0x85, 0xC9];
/// No model: all 22 bits of a model's number set.
const NO_MODEL: u32 = 0x3F_FFFF;
/// A request for a model, kept in 16 bits: made (`rcx` the request, `rdx` the model's number, `r8` the
/// asker's tag below, `r9` a zero, then 9, 1, 0 and sixteen zero bytes), asked whether it is loaded, let go.
const ASK: usize = 0x7A_0F90;
const ASK_HEAD: [u8; 8] = [0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54];
const ASK_TAG: usize = 0xAAE_B6EC;
const LOADED: usize = 0x51E_7FF0;
const LOADED_HEAD: [u8; 8] = [0x56, 0x48, 0x83, 0xEC, 0x20, 0x48, 0x89, 0xCE];
const DROP: usize = 0x52D_56F0;
const DROP_HEAD: [u8; 8] = [0x56, 0x48, 0x83, 0xEC, 0x20, 0x0F, 0xB7, 0x01];
/// How long a model may take to load.
const PATIENCE: std::time::Duration = std::time::Duration::from_secs(12);
/// The handle of the last car made so (the next one takes it away); its low 17 bits all set = none.
const LAST: usize = 0x6A9_3230;
const NONE: u32 = 0x1_FFFF;
/// The player's object, read by the maker without a check: null before the world is there.
const PLAYER: usize = 0xAB5_6E38;

/// A car's object by its handle (`ecx`), or null; and the script's own name (16 bytes at `rdx`) for an
/// object (`rcx`; `r8d` 2), which is what the scripts' routines take.
const OBJECT: usize = 0x4DD_0BD0;
const OBJECT_HEAD: [u8; 8] = [0x89, 0xC8, 0x25, 0xFF, 0xFF, 0x01, 0x00, 0x3D];
const SCRIPT_NAME: usize = 0x2A_6520;
const SCRIPT_NAME_HEAD: [u8; 8] = [0x41, 0x56, 0x56, 0x57, 0x53, 0x48, 0x83, 0xEC];
/// The scripts' "put this ped in this vehicle" (ped, vehicle, seat: -1 the driver's).
const INTO: usize = 0x4BF_8EA0;
const INTO_HEAD: [u8; 8] = [0x56, 0x48, 0x83, 0xEC, 0x40, 0x83, 0x79, 0x10];
/// How long the game may take to make the car before the player is left outside it.
const SEAT_PATIENCE: std::time::Duration = std::time::Duration::from_secs(6);

const ROWS: usize = 9;
const VK_BACK: i32 = 0x08;
const VK_RETURN: i32 = 0x0D;
const VK_UP: i32 = 0x26;
const VK_DOWN: i32 = 0x28;
const VK_F4: i32 = 0x73;

struct Car {
    title: Vec<u16>,
    name: u64,
}

static CARS: OnceLock<Vec<Car>> = OnceLock::new();
static BASE: AtomicUsize = AtomicUsize::new(0);
/// The model asked for, until the game's turn takes it.
static WANT: AtomicU64 = AtomicU64::new(0);
static OPEN: AtomicBool = AtomicBool::new(false);
static PICK: AtomicUsize = AtomicUsize::new(0);
static KEY: AtomicUsize = AtomicUsize::new(VK_F4 as usize);
/// What the last line says: 0 the keys, 1 made, 2 not now (no world yet, or the model did not load), 3 loading.
static SAID: AtomicUsize = AtomicUsize::new(0);
/// The model being loaded (its name), 0 = none; the rest of that state is the game's turn's own.
static LOADING: AtomicU64 = AtomicU64::new(0);

/// Only the game's turn touches it.
struct Turn {
    request: u16,
    since: Option<std::time::Instant>,
    looked: Option<std::time::Instant>,
    /// A car was asked of the game: the player goes in it when it is there.
    seat: Option<std::time::Instant>,
}
static mut TURN_STATE: Turn = Turn { request: 0, since: None, looked: None, seat: None };
/// A car is waited for, to seat the player in.
static SEATING: AtomicBool = AtomicBool::new(false);
/// This turn is our own call of the hooked routine.
static INSIDE: AtomicBool = AtomicBool::new(false);
/// `seat=off` in menu.txt: the car is left before the player, as the game's cheats do.
static SEAT: AtomicBool = AtomicBool::new(true);

/// The game's context of a script routine's call.
#[repr(C)]
struct Native {
    args: *mut u64,
    ret: *mut u64,
    argc: i32,
    _rest: [u8; 0x2c],
}

/// A script routine of the game called as the running script.
///
/// # Safety
/// `at` is the routine's address in the game's image, and this is a script's turn.
unsafe fn native(at: usize, args: &mut [u64]) -> [u64; 4] {
    let mut ret = [0u64; 4];
    let mut ctx = Native { args: args.as_mut_ptr(), ret: ret.as_mut_ptr(), argc: args.len() as i32, _rest: [0; 0x2c] };
    // SAFETY: the caller's promise; the context is laid out as the game's.
    unsafe {
        let f: unsafe extern "C" fn(*mut Native) = std::mem::transmute(at);
        f(&mut ctx);
    }
    ret
}

/// The player into the driver's seat of the car the game just made, once it is there. True when done with
/// it (seated, or given up).
///
/// # Safety
/// On the game's turn, the routines at their known places.
unsafe fn seat(base: usize, since: std::time::Instant) -> bool {
    // SAFETY: the caller's promise.
    unsafe {
        let last = ((base + LAST) as *const u32).read_unaligned();
        let object: unsafe extern "C" fn(u32) -> usize = std::mem::transmute(base + OBJECT);
        let car = if last & NONE == NONE { 0 } else { object(last) };
        if car == 0 {
            if since.elapsed() > SEAT_PATIENCE {
                log("car list: the car did not show up in time: the player stays outside");
                return true;
            }
            return false;
        }
        let mut name = [0u64; 2];
        let script_name: unsafe extern "C" fn(usize, *mut [u64; 2], u32) = std::mem::transmute(base + SCRIPT_NAME);
        script_name(car, &mut name, 2);
        if name[0] == 0 {
            log("car list: the car has no name for the scripts: the player stays outside");
            return true;
        }
        INSIDE.store(true, Relaxed);
        let ped = native(base + TURN, &mut [0; 2]);
        INSIDE.store(false, Relaxed);
        if ped[0] == 0 {
            return true;
        }
        native(base + INTO, &mut [ped[0], ped[1], name[0], name[1], 0xFFFF_FFFF, 0]);
        log("car list: the player was put in the driver's seat");
        true
    }
}

fn wide(text: &str) -> Vec<u16> {
    text.encode_utf16().collect()
}

/// The installed cars of `dir` (`mods\carloader`), the new ones first, each group by name.
fn cars(dir: &Path) -> Vec<Car> {
    let mut new = Vec::new();
    for entry in std::fs::read_dir(dir.join("new")).into_iter().flatten().flatten() {
        let path = entry.path();
        let Some(car) = path.file_name().and_then(|n| n.to_str()).map(str::to_ascii_lowercase) else { continue };
        if !path.join(format!("{car}_hi.zft")).is_file() {
            continue;
        }
        let info = std::fs::read_to_string(path.join("car.txt")).unwrap_or_default();
        let title = info.lines().find_map(|l| l.trim().strip_prefix("title=")).map(str::trim).filter(|t| !t.is_empty()).unwrap_or(&car).to_string();
        new.push((title, car));
    }
    let mut swapped = Vec::new();
    for entry in std::fs::read_dir(dir).into_iter().flatten().flatten() {
        let path = entry.path();
        let Some(file) = path.file_name().and_then(|n| n.to_str()).map(str::to_ascii_lowercase) else { continue };
        if let Some(car) = file.strip_suffix("_hi.zft").filter(|c| !c.is_empty() && path.is_file()) {
            swapped.push((car.to_string(), car.to_string()));
        }
    }
    new.sort();
    swapped.sort();
    new.into_iter().chain(swapped).map(|(title, car)| Car { title: wide(&title), name: crate::name64(&car) }).collect()
}

/// Reads the cars and the settings; false when there is nothing to list or the list is turned off.
pub fn load(dir: &Path) -> bool {
    let settings = std::fs::read_to_string(dir.join("menu.txt")).unwrap_or_default();
    for line in settings.lines().map(str::trim) {
        if line.eq_ignore_ascii_case("off") {
            log("car list: turned off (menu.txt)");
            return false;
        }
        if line.eq_ignore_ascii_case("seat=off") {
            SEAT.store(false, Relaxed);
        }
        if let Some(key) = line.strip_prefix("key=").and_then(|k| usize::from_str_radix(k.trim().trim_start_matches("0x"), 16).ok()) {
            if (1..0xFF).contains(&key) {
                KEY.store(key, Relaxed);
            }
        }
    }
    let found = cars(dir);
    if found.is_empty() {
        return false;
    }
    log(&format!("car list: {} cars, key {:#x}", found.len(), KEY.load(Relaxed)));
    CARS.set(found).is_ok()
}

/// Hooks the game's turn and starts the list. `base`/`size`: the game image, already known to be this build.
///
/// # Safety
/// The game's mapped image, before any of its code runs.
pub unsafe fn install(base: usize, size: usize) {
    if CARS.get().is_none() {
        return;
    }
    // SAFETY: inside the mapped image.
    let known = unsafe {
        crate::bytes_are(base, size, MAKE, &MAKE_HEAD)
            && crate::bytes_are(base, size, TURN, &TURN_HEAD)
            && crate::bytes_are(base, size, MODEL, &MODEL_HEAD)
            && crate::bytes_are(base, size, ASK, &ASK_HEAD)
            && crate::bytes_are(base, size, LOADED, &LOADED_HEAD)
            && crate::bytes_are(base, size, DROP, &DROP_HEAD)
    };
    // SAFETY: inside the mapped image.
    if !unsafe { crate::bytes_are(base, size, OBJECT, &OBJECT_HEAD) && crate::bytes_are(base, size, SCRIPT_NAME, &SCRIPT_NAME_HEAD) && crate::bytes_are(base, size, INTO, &INTO_HEAD) } {
        SEAT.store(false, Relaxed);
        log("car list: the game's seat routines are not where they are known: cars come empty");
    }
    if !known || LAST + 4 > size || PLAYER + 8 > size || ASK_TAG + 8 > size {
        log("car list: the game's code is not where it is known: no list");
        return;
    }
    // SAFETY: the game's mapped code, its first bytes checked; no game code has run yet.
    if let Err(e) = unsafe { hook::hook_entry(base + TURN, &TURN_HEAD, on_turn) } {
        log(&format!("car list: the hook failed ({e}): no list"));
        return;
    }
    BASE.store(base, Relaxed);
    if std::thread::Builder::new().name("carloader-list".into()).spawn(window).is_err() {
        log("car list: its thread did not start");
    }
}

/// On the game's turn: the model asked for is requested, and once it is loaded the car is made.
unsafe extern "C" fn on_turn(_regs: *mut Regs) {
    if INSIDE.load(Relaxed) || (WANT.load(Relaxed) == 0 && LOADING.load(Relaxed) == 0 && !SEATING.load(Relaxed)) {
        return;
    }
    let base = BASE.load(Relaxed);
    if base == 0 {
        return;
    }
    // SAFETY: the game's own data and routines at their known places (checked at the start), on its turn;
    // the state is this turn's alone (the scripts run one at a time).
    unsafe {
        let state = &mut *std::ptr::addr_of_mut!(TURN_STATE);
        let drop_request = |state: &mut Turn| {
            let drop: unsafe extern "C" fn(*mut u16) = std::mem::transmute(base + DROP);
            drop(&mut state.request);
            state.request = 0;
            state.since = None;
            LOADING.store(0, Relaxed);
        };
        let asked = WANT.swap(0, Relaxed);
        if asked != 0 {
            if LOADING.load(Relaxed) != 0 {
                drop_request(state);
            }
            if std::ptr::read_unaligned((base + PLAYER) as *const u64) == 0 {
                SAID.store(2, Relaxed);
                log("car list: the player is not in the world yet");
                return;
            }
            let mut model = NO_MODEL;
            let lookup: unsafe extern "C" fn(u64, *mut u32, u8) -> u64 = std::mem::transmute(base + MODEL);
            lookup(asked, &mut model, 0);
            if !model & NO_MODEL == 0 {
                SAID.store(2, Relaxed);
                log(&format!("car list: the game knows no model {asked:#018x}"));
                return;
            }
            let ask: unsafe extern "C" fn(*mut u16, *const u32, usize, *const u32, u8, u8, u8, *const [u64; 2]) = std::mem::transmute(base + ASK);
            let (numbers, zeros) = ([model, 0u32], [0u64; 2]);
            ask(&mut state.request, numbers.as_ptr(), base + ASK_TAG, numbers.as_ptr().add(1), 9, 1, 0, &zeros);
            state.since = Some(std::time::Instant::now());
            state.looked = None;
            LOADING.store(asked, Relaxed);
            SAID.store(3, Relaxed);
            log(&format!("car list: asked the game to load {asked:#018x} (model {model:#x})"));
        }
        if let Some(asked) = state.seat {
            if state.looked.is_some_and(|t| t.elapsed().as_millis() < 50) {
                return;
            }
            state.looked = Some(std::time::Instant::now());
            // a quarter of a second for the car to stand before the player goes in
            if asked.elapsed().as_millis() > 250 && seat(base, asked) {
                state.seat = None;
                SEATING.store(false, Relaxed);
            }
            return;
        }
        let name = LOADING.load(Relaxed);
        let Some(since) = state.since.filter(|_| name != 0) else { return };
        // the scripts ask who the player is many times a frame: one look every 50 ms is plenty
        if state.looked.is_some_and(|t| t.elapsed().as_millis() < 50) {
            return;
        }
        state.looked = Some(std::time::Instant::now());
        let loaded: unsafe extern "C" fn(*mut u16) -> u8 = std::mem::transmute(base + LOADED);
        if loaded(&mut state.request) & 1 == 0 {
            if since.elapsed() > PATIENCE {
                drop_request(state);
                SAID.store(2, Relaxed);
                log(&format!("car list: {name:#018x} did not load in time"));
            }
            return;
        }
        let last = (base + LAST) as *mut u32;
        last.write_unaligned(last.read_unaligned() | NONE);
        let make: unsafe extern "C" fn(u64) = std::mem::transmute(base + MAKE);
        make(name);
        log(&format!("car list: {name:#018x} loaded after {} ms, the game was asked to make it", since.elapsed().as_millis()));
        drop_request(state);
        if SEAT.load(Relaxed) {
            state.seat = Some(std::time::Instant::now());
            SEATING.store(true, Relaxed);
        }
        SAID.store(1, Relaxed);
    }
}

fn rgb(r: u8, g: u8, b: u8) -> COLORREF {
    u32::from(r) | u32::from(g) << 8 | u32::from(b) << 16
}

unsafe fn fill(dc: *mut c_void, r: &RECT, colour: COLORREF) {
    // SAFETY: a brush made and freed here, a device context of the caller's.
    unsafe {
        let brush = CreateSolidBrush(colour);
        FillRect(dc, r, brush);
        DeleteObject(brush);
    }
}

unsafe fn text(dc: *mut c_void, s: &[u16], r: &RECT, colour: COLORREF, flags: u32) {
    let mut r = *r;
    // SAFETY: the caller's device context; the text is not changed (no DT_MODIFYSTRING).
    unsafe {
        SetTextColor(dc, colour);
        DrawTextW(dc, s.as_ptr(), s.len() as i32, &mut r, flags | DT_SINGLELINE | DT_VCENTER | DT_NOPREFIX | DT_END_ELLIPSIS);
    }
}

unsafe extern "system" fn proc(hwnd: HWND, msg: u32, w: WPARAM, l: LPARAM) -> LRESULT {
    if msg != WM_PAINT {
        // SAFETY: the default handling of our own window's messages.
        return unsafe { DefWindowProcW(hwnd, msg, w, l) };
    }
    let cars = CARS.get().map(Vec::as_slice).unwrap_or(&[]);
    // SAFETY: painting our own window, with objects made and freed here.
    unsafe {
        let mut ps: PAINTSTRUCT = std::mem::zeroed();
        let dc = BeginPaint(hwnd, &mut ps);
        let mut all: RECT = std::mem::zeroed();
        windows_sys::Win32::UI::WindowsAndMessaging::GetClientRect(hwnd, &mut all);
        let (width, height) = (all.right, all.bottom);
        let shown = cars.len().min(ROWS);
        let row = height / (shown as i32 + 2);
        let pad = row / 3;
        fill(dc, &all, rgb(22, 20, 32));
        fill(dc, &RECT { left: 0, top: 0, right: width, bottom: 3 }, rgb(255, 122, 89));
        let face = wide("Segoe UI\0");
        let font = |size: i32, weight: i32| CreateFontW(-size, 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, CLEARTYPE_QUALITY as u32, 0, face.as_ptr());
        let (big, small) = (font(row * 46 / 100, 600), font(row * 36 / 100, 400));
        SetBkMode(dc, TRANSPARENT as i32);
        let old = SelectObject(dc, big);
        let head = RECT { left: pad, top: 3, right: width - pad, bottom: row };
        text(dc, &wide("Czft"), &head, rgb(255, 170, 120), DT_LEFT);
        let pick = PICK.load(Relaxed).min(cars.len().saturating_sub(1));
        text(dc, &wide(&format!("{} / {}", pick + 1, cars.len())), &head, rgb(150, 150, 165), DT_RIGHT);
        let first = if pick >= shown { pick + 1 - shown } else { 0 };
        for (i, car) in cars.iter().enumerate().skip(first).take(shown) {
            let top = row * (i - first + 1) as i32;
            let r = RECT { left: pad / 2, top: top + 1, right: width - pad / 2, bottom: top + row - 1 };
            if i == pick {
                fill(dc, &r, rgb(255, 122, 89));
            }
            let inner = RECT { left: pad, top, right: width - pad, bottom: top + row };
            text(dc, &car.title, &inner, if i == pick { rgb(24, 18, 26) } else { rgb(236, 236, 242) }, DT_LEFT);
        }
        SelectObject(dc, small);
        let foot = RECT { left: pad, top: row * (shown as i32 + 1), right: width - pad, bottom: height };
        let said = match SAID.load(Relaxed) {
            1 => "\u{2713}".to_string(),
            2 => "\u{2715}".to_string(),
            3 => "\u{2026}".to_string(),
            _ => "\u{2191} \u{2193}   Enter   \u{232B}".to_string(),
        };
        text(dc, &wide(&said), &foot, rgb(150, 150, 165), DT_LEFT);
        SelectObject(dc, old);
        DeleteObject(big);
        DeleteObject(small);
        EndPaint(hwnd, &ps);
    }
    0
}

/// The game's window when it is the one in front (a window of this process that is not the list).
fn game_in_front(list: HWND) -> Option<HWND> {
    // SAFETY: plain queries of the window in front.
    unsafe {
        let front = GetForegroundWindow();
        if front.is_null() || front == list {
            return None;
        }
        let mut pid = 0u32;
        GetWindowThreadProcessId(front, &mut pid);
        (pid == GetCurrentProcessId()).then_some(front)
    }
}

/// The list's own thread: the window, the keys.
fn window() {
    let cars = CARS.get().map(Vec::len).unwrap_or(0);
    let class = wide("CarloaderList\0");
    // SAFETY: a window class and a window of our own, used on this thread only.
    let hwnd = unsafe {
        let module = GetModuleHandleW(std::ptr::null());
        let mut wc: WNDCLASSW = std::mem::zeroed();
        wc.lpfnWndProc = Some(proc);
        wc.hInstance = module;
        wc.lpszClassName = class.as_ptr();
        RegisterClassW(&wc);
        let hwnd = CreateWindowExW(
            WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW,
            class.as_ptr(),
            class.as_ptr(),
            WS_POPUP,
            0,
            0,
            10,
            10,
            std::ptr::null_mut(),
            std::ptr::null_mut(),
            module,
            std::ptr::null(),
        );
        if hwnd.is_null() {
            log("car list: its window was not made");
            return;
        }
        SetLayeredWindowAttributes(hwnd, 0, 238, LWA_ALPHA);
        hwnd
    };
    log("car list: ready");
    let key = KEY.load(Relaxed) as i32;
    let keys = [key, VK_UP, VK_DOWN, VK_RETURN, VK_BACK];
    let mut held = [false; 5];
    let mut said_at = std::time::Instant::now();
    let mut close_at: Option<std::time::Instant> = None;
    loop {
        // SAFETY: this thread's own message queue.
        unsafe {
            let mut msg: MSG = std::mem::zeroed();
            while PeekMessageW(&mut msg, std::ptr::null_mut(), 0, 0, PM_REMOVE) != 0 {
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }
        }
        std::thread::sleep(std::time::Duration::from_millis(if OPEN.load(Relaxed) { 16 } else { 40 }));
        let game = game_in_front(hwnd);
        let mut pressed = [false; 5];
        for (i, k) in keys.iter().enumerate() {
            // SAFETY: a plain query of a key's state.
            let down = game.is_some() && unsafe { GetAsyncKeyState(*k) } as u16 & 0x8000 != 0;
            pressed[i] = down && !held[i];
            held[i] = down;
        }
        let was = OPEN.load(Relaxed);
        let mut open = was;
        let mut redraw = false;
        if pressed[0] {
            open = !open;
        }
        if game.is_none() && open {
            open = false; // another window came in front
        }
        if open && was {
            let pick = PICK.load(Relaxed);
            if pressed[1] {
                PICK.store(if pick == 0 { cars - 1 } else { pick - 1 }, Relaxed);
                redraw = true;
            }
            if pressed[2] {
                PICK.store((pick + 1) % cars, Relaxed);
                redraw = true;
            }
            if pressed[3] {
                if let Some(car) = CARS.get().and_then(|c| c.get(pick)) {
                    SAID.store(0, Relaxed);
                    WANT.store(car.name, Relaxed);
                    said_at = std::time::Instant::now();
                    close_at = Some(said_at + std::time::Duration::from_millis(700));
                    redraw = true;
                }
            }
            if pressed[4] {
                open = false;
            }
            if close_at.is_some_and(|t| std::time::Instant::now() >= t) {
                // made: the list goes; still loading: it waits; not now: it stays, saying so
                let said = SAID.load(Relaxed);
                if said == 3 || (said == 0 && said_at.elapsed().as_secs() < 3) {
                    close_at = Some(std::time::Instant::now() + std::time::Duration::from_millis(200));
                    // SAFETY: our own window.
                    unsafe { InvalidateRect(hwnd, std::ptr::null(), 1) };
                    continue;
                }
                close_at = None;
                WANT.store(0, Relaxed);
                if said == 1 {
                    // SAFETY: the game's own data at its known place (checked at the start).
                    let last = unsafe { std::ptr::read_unaligned((BASE.load(Relaxed) + LAST) as *const u32) };
                    log(if last & NONE == NONE { "car list: the game made no car (no room, or the model did not load)" } else { "car list: the car is there" });
                    open = false;
                } else {
                    SAID.store(2, Relaxed);
                    redraw = true;
                }
            }
            if SAID.load(Relaxed) == 2 && close_at.is_none() && said_at.elapsed().as_secs() >= 4 {
                SAID.store(0, Relaxed);
                redraw = true;
            }
        }
        if open != was {
            OPEN.store(open, Relaxed);
            close_at = None;
            SAID.store(0, Relaxed);
            // SAFETY: our own window; the game's window only read.
            unsafe {
                if let (true, Some(game)) = (open, game) {
                    let mut r: RECT = std::mem::zeroed();
                    GetWindowRect(game, &mut r);
                    let (gw, gh) = (r.right - r.left, r.bottom - r.top);
                    let row = (gh / 24).max(26);
                    let (w, h) = ((gw / 5).max(row * 8), row * (cars.min(ROWS) as i32 + 2));
                    SetWindowPos(hwnd, HWND_TOPMOST, r.left + gw / 28, r.top + gh / 5, w, h, SWP_NOACTIVATE);
                    ShowWindow(hwnd, SW_SHOWNOACTIVATE);
                    redraw = true;
                } else {
                    ShowWindow(hwnd, SW_HIDE);
                }
            }
        }
        if redraw {
            // SAFETY: our own window.
            unsafe { InvalidateRect(hwnd, std::ptr::null(), 1) };
        }
    }
}
