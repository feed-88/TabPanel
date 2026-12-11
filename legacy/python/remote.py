"""TabPanel remote control: PIN pairing + mouse/keyboard injection (Windows, SendInput).

Secrets (PIN and paired-device tokens) live in %APPDATA%\\TabPanel\\config.json, not
next to the program, so copying the program folder to another PC never copies them.
"""
import ctypes
import hmac
import json
import os
import re
import secrets
import threading
import time

CONFIG_DIR = os.path.join(os.environ.get("APPDATA", os.path.expanduser("~")), "TabPanel")
CONFIG_FILE = os.path.join(CONFIG_DIR, "config.json")
MAX_TOKENS = 20
_lock = threading.Lock()
_fails = []  # timestamps of wrong PIN attempts


# ------------------------------------------------------------------ config
def _save(cfg):
    os.makedirs(CONFIG_DIR, exist_ok=True)
    tmp = CONFIG_FILE + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(cfg, f)
    os.replace(tmp, CONFIG_FILE)


def _load():
    try:
        with open(CONFIG_FILE, encoding="utf-8") as f:
            cfg = json.load(f)
    except (OSError, ValueError):
        cfg = {}
    changed = False
    if not re.fullmatch(r"\d{6}", str(cfg.get("pin", ""))):
        cfg["pin"] = "%06d" % secrets.randbelow(1000000)
        changed = True
    if not isinstance(cfg.get("tokens"), list):
        cfg["tokens"] = []
        changed = True
    if changed:
        _save(cfg)
    return cfg


def get_pin():
    with _lock:
        return _load()["pin"]


def paired_count():
    with _lock:
        return len(_load()["tokens"])


def pair(pin):
    """Returns ('ok', token) | ('bad', None) | ('locked', None)."""
    with _lock:
        now = time.time()
        _fails[:] = [t for t in _fails if now - t < 60]
        if len(_fails) >= 5:
            return "locked", None
        cfg = _load()
        if not hmac.compare_digest(str(pin), cfg["pin"]):
            _fails.append(now)
            return "bad", None
        token = secrets.token_hex(16)
        cfg["tokens"] = (cfg["tokens"] + [token])[-MAX_TOKENS:]
        _save(cfg)
        return "ok", token


def token_valid(token):
    if not token:
        return False
    with _lock:
        tokens = _load()["tokens"]
    ok = False
    for t in tokens:  # compare against all, no early exit
        ok |= hmac.compare_digest(str(token), t)
    return ok


# ------------------------------------------------------------------ SendInput
user32 = ctypes.windll.user32
ULONG_PTR = ctypes.c_size_t


class MOUSEINPUT(ctypes.Structure):
    _fields_ = [("dx", ctypes.c_long), ("dy", ctypes.c_long), ("mouseData", ctypes.c_uint32),
                ("dwFlags", ctypes.c_uint32), ("time", ctypes.c_uint32), ("dwExtraInfo", ULONG_PTR)]


class KEYBDINPUT(ctypes.Structure):
    _fields_ = [("wVk", ctypes.c_uint16), ("wScan", ctypes.c_uint16), ("dwFlags", ctypes.c_uint32),
                ("time", ctypes.c_uint32), ("dwExtraInfo", ULONG_PTR)]


class _UNION(ctypes.Union):
    _fields_ = [("mi", MOUSEINPUT), ("ki", KEYBDINPUT)]


class INPUT(ctypes.Structure):
    _fields_ = [("type", ctypes.c_uint32), ("u", _UNION)]


user32.SendInput.argtypes = (ctypes.c_uint, ctypes.POINTER(INPUT), ctypes.c_int)
user32.SendInput.restype = ctypes.c_uint

MOVE, LDOWN, LUP, RDOWN, RUP, MDOWN, MUP, WHEEL = 0x1, 0x2, 0x4, 0x8, 0x10, 0x20, 0x40, 0x800
KEYUP, EXTENDED, UNICODE = 0x2, 0x1, 0x4

KEYS = {
    "backspace": 0x08, "tab": 0x09, "enter": 0x0D, "esc": 0x1B, "space": 0x20,
    "pgup": 0x21, "pgdn": 0x22, "end": 0x23, "home": 0x24,
    "left": 0x25, "up": 0x26, "right": 0x27, "down": 0x28,
    "insert": 0x2D, "delete": 0x2E, "win": 0x5B, "capslock": 0x14,
}
for _i in range(1, 25):
    KEYS["f%d" % _i] = 0x6F + _i
MODS = {"ctrl": 0x11, "alt": 0x12, "shift": 0x10, "win": 0x5B}
EXT_KEYS = {0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B}


def _mouse(flags, dx=0, dy=0, data=0):
    i = INPUT()
    i.type = 0
    i.u.mi = MOUSEINPUT(dx, dy, data & 0xFFFFFFFF, flags, 0, 0)
    return i


def _key(vk=0, flags=0, scan=0):
    i = INPUT()
    i.type = 1
    if vk in EXT_KEYS:
        flags |= EXTENDED
    i.u.ki = KEYBDINPUT(vk, scan, flags, 0, 0)
    return i


def _vk(name):
    name = str(name)
    if name.lower() in KEYS:
        return KEYS[name.lower()]
    if len(name) == 1:
        r = user32.VkKeyScanW(ord(name))
        if r != -1 and r != 0xFFFF:
            return r & 0xFF
    return None


def _clamp(v, lim):
    try:
        return max(-lim, min(lim, int(v)))
    except (TypeError, ValueError):
        return 0


def run_ops(ops):
    """Execute a list of input operations in order. Returns the number of events injected."""
    ev = []
    for op in ops[:200]:
        t = op.get("t")
        if t == "move":
            ev.append(_mouse(MOVE, _clamp(op.get("dx"), 3000), _clamp(op.get("dy"), 3000)))
        elif t == "btn":
            down, up = {"l": (LDOWN, LUP), "r": (RDOWN, RUP), "m": (MDOWN, MUP)}.get(op.get("b"), (0, 0))
            a = op.get("a")
            if down and a in ("down", "click"):
                ev.append(_mouse(down))
            if up and a in ("up", "click"):
                ev.append(_mouse(up))
        elif t == "wheel":
            d = _clamp(op.get("d"), 1200)
            if d:
                ev.append(_mouse(WHEEL, 0, 0, d))
        elif t == "text":
            for ch in str(op.get("s", ""))[:200]:
                if ch in "\r\n":
                    ev += [_key(KEYS["enter"]), _key(KEYS["enter"], KEYUP)]
                elif ch == "\t":
                    ev += [_key(KEYS["tab"]), _key(KEYS["tab"], KEYUP)]
                else:
                    data = ch.encode("utf-16-le")
                    for j in range(0, len(data), 2):
                        unit = data[j] | (data[j + 1] << 8)
                        ev += [_key(0, UNICODE, unit), _key(0, UNICODE | KEYUP, unit)]
        elif t == "key":
            vk = _vk(op.get("k"))
            if vk is None:
                continue
            mods = [MODS[m] for m in op.get("mods", []) if m in MODS]
            ev += [_key(m) for m in mods]
            ev += [_key(vk), _key(vk, KEYUP)]
            ev += [_key(m, KEYUP) for m in reversed(mods)]
        # "ping" and unknown ops: nothing to inject
    if not ev:
        return 0
    arr = (INPUT * len(ev))(*ev)
    return user32.SendInput(len(ev), arr, ctypes.sizeof(INPUT))
