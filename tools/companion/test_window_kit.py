r"""Helpers (no tests of their own) for the tests that open Classic Cart Studio's --play window (test_play_close.py, test_play_on_pc.py; Windows Sandbox only, never
on a person's desktop): the window by its process and title, its close button, and a small debugging client for the page inside it.
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import base64, ctypes, ctypes.wintypes as wt, json, os, socket, struct, time, urllib.request

U = ctypes.windll.user32 if os.name == "nt" else None

def window(pid, title, timeout=90):
    """the visible window with exactly this title (of this process, or of any process when pid is None)"""
    t0 = time.time()
    while time.time() - t0 < timeout:
        out = []
        @ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
        def cb(h, l):
            p = wt.DWORD(); U.GetWindowThreadProcessId(h, ctypes.byref(p))
            if (pid is None or p.value == pid) and U.IsWindowVisible(h):
                n = U.GetWindowTextLengthW(h); b = ctypes.create_unicode_buffer(n + 1); U.GetWindowTextW(h, b, n + 1)
                if b.value == title: out.append((h, p.value))
            return True
        U.EnumWindows(cb, 0)
        if out: return out[0][0] if pid is not None else out[0]
        time.sleep(0.2)
    return None

def foreground_title() -> str:
    h = U.GetForegroundWindow(); n = U.GetWindowTextLengthW(h); b = ctypes.create_unicode_buffer(n + 1); U.GetWindowTextW(h, b, n + 1); return b.value

def close_button(h): U.PostMessageW(h, 0x0010, 0, 0)   # WM_CLOSE: what the window's X sends

def to_front(h):
    """a window another program started (Windows does not bring it forward by itself): restored and brought to the front, as a click would"""
    U.ShowWindow(h, 9)                                   # SW_RESTORE
    U.AllowSetForegroundWindow(-1)
    return bool(U.SetForegroundWindow(h))

class CDP:
    """a small debugging client (WebSocket text frames over a plain socket: the standard library has no WebSocket client)"""
    def __init__(self, url):
        hp, path = url[len("ws://"):].split("/", 1); host, port = hp.split(":"); self.s = socket.create_connection((host, int(port)), timeout=60); self.n = 0
        key = base64.b64encode(os.urandom(16)).decode()
        self.s.sendall(f"GET /{path} HTTP/1.1\r\nHost: {hp}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n".encode())
        b = b""
        while b"\r\n\r\n" not in b: b += self.s.recv(4096)
        if b" 101 " not in b.split(b"\r\n")[0]: raise RuntimeError("no debugging connection: " + b[:200].decode("latin-1"))
        self.buf = b.split(b"\r\n\r\n", 1)[1]
    def _read(self, k):
        while len(self.buf) < k:
            c = self.s.recv(65536)
            if not c: raise EOFError("the debugging connection closed")
            self.buf += c
        r, self.buf = self.buf[:k], self.buf[k:]; return r
    def _frame(self):
        h = self._read(2); op, n = h[0] & 15, h[1] & 127
        if n == 126: n = struct.unpack(">H", self._read(2))[0]
        elif n == 127: n = struct.unpack(">Q", self._read(8))[0]
        return op, self._read(n)
    def recv(self):
        data = b""
        while True:
            op, d = self._frame()
            if op == 8: raise EOFError("closed")
            if op in (1, 0, 2): data += d
            if op in (1, 0, 2): return data.decode("utf-8")
    def send(self, o):
        p = json.dumps(o).encode(); m = os.urandom(4); n = len(p)
        hdr = bytes([0x81]) + (bytes([0x80 | n]) if n < 126 else bytes([0x80 | 126]) + struct.pack(">H", n) if n < 65536 else bytes([0x80 | 127]) + struct.pack(">Q", n))
        self.s.sendall(hdr + m + bytes(b ^ m[i % 4] for i, b in enumerate(p)))
    def call(self, method, params=None, timeout=30):
        self.n += 1; i = self.n; self.send({"id": i, "method": method, "params": params or {}}); self.s.settimeout(timeout)
        while True:
            r = json.loads(self.recv())
            if r.get("id") == i:
                if "error" in r: raise RuntimeError(json.dumps(r["error"]))
                return r.get("result", {})
    def js(self, expr, timeout=30):
        r = self.call("Runtime.evaluate", {"expression": expr, "returnByValue": True, "awaitPromise": True}, timeout)
        if "exceptionDetails" in r: raise RuntimeError(json.dumps(r["exceptionDetails"])[:400])
        return r.get("result", {}).get("value")
    def key(self, key, code, vk):
        self.call("Input.dispatchKeyEvent", {"type": "keyDown", "key": key, "code": code, "windowsVirtualKeyCode": vk}); time.sleep(0.08)
        self.call("Input.dispatchKeyEvent", {"type": "keyUp", "key": key, "code": code, "windowsVirtualKeyCode": vk}); time.sleep(0.25)

def page(port, timeout=300):   # WebView2 starts after the window shows; without a GPU, on a busy computer, that can take minutes
    """the --play page over the window's debugging port"""
    t0 = time.time()
    while time.time() - t0 < timeout:
        try:
            for t in json.load(urllib.request.urlopen(f"http://127.0.0.1:{port}/json/list", timeout=5)):
                if t.get("type") == "page" and "ccs-player.local/play-file.html" in t.get("url", ""):
                    c = CDP(t["webSocketDebuggerUrl"])
                    # the page counts as in front (the player takes input only then): a test window cannot be sure to keep the focus
                    c.call("Emulation.setFocusEmulationEnabled", {"enabled": True}); return c
        except Exception: pass
        time.sleep(0.5)
    return None

def until(c, expr, secs):
    t0 = time.time()
    while time.time() - t0 < secs:
        try:
            v = c.js(expr)
            if v: return v
        except Exception: pass
        time.sleep(0.2)
    return None

def choose(c, label):
    """the game's menu: move to the item by its label (the menu's own report of its items and highlight, also a highlight it moved after
    it opened), then A (Enter)"""
    t = c.js("CP_TRACE.slice()"); m = [e for e in t if e.get("ev") == "menu_items"][-1]; im = len(t) - 1 - t[::-1].index(m)
    mf = [e for e in t[im + 1:] if e.get("ev") == "menu_focus" and e.get("state") == m["state"]]
    i = next(k for k, x in enumerate(m["items"]) if x[0].startswith(label)); f = mf[-1]["focus"] if mf else m["focus"]
    while f != i:
        f = (f + 1) % len(m["items"])
        if m["items"][f][2]: c.key("ArrowDown", "ArrowDown", 40)
    c.key("Enter", "Enter", 13)

def menu_has(c, label, secs=15):
    return until(c, "(CP_TRACE.filter(e=>e.ev==='menu_items').pop()||{items:[]}).items.some(x=>x[0].startsWith(%s))" % json.dumps(label), secs)
