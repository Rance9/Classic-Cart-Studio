"""One game's web bundle (build_game_web.py --mode web) in WebKit (Playwright's WebKit build for Windows), served from a local test server:
the real page, shared player (real emulation of the package's game), saved-games model and web-host.js, with WebKit's own IndexedDB, Web
Locks and service worker. This is the Safari ENGINE on Windows: it is not Safari, not an iPhone and not the iPhone app's WKWebView. A
check this engine cannot run here is reported as such (never counted as passed).
  python test_page_webkit.py --www <bundle> --www2 <a second build of the same game> --out <new scratch folder>
  (PLAYWRIGHT_BROWSERS_PATH names the folder holding the WebKit build when it is not Playwright's usual one)
Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import argparse, hashlib, http.server, json, os, re, sys, threading, time
from playwright.sync_api import sync_playwright

ap = argparse.ArgumentParser(); ap.add_argument("--www", required=True); ap.add_argument("--www2", required=True); ap.add_argument("--out", required=True)
A = ap.parse_args(); os.makedirs(A.out, exist_ok=True)
HERE = os.path.dirname(os.path.abspath(__file__))
checks: list = []; limits: list = []
def ok(name, v, d=None):
    checks.append([name, bool(v)]); print(("PASS " if v else "FAIL ") + name + ("" if v or d is None else "  (" + json.dumps(d, default=str)[:1500] + ")"), flush=True)
def cannot(name, why):
    limits.append([name, why]); print("NOT RUN " + name + "  (" + why + ")", flush=True)

def battery_rom() -> bytes:   # a made-up test ROM (not a game): NROM with battery memory that its few instructions keep changing
    prg = bytearray(b"\xea" * 16384); code = bytes([0x78, 0xD8, 0xA2, 0xFF, 0x9A, 0xEE, 0x00, 0x60, 0x4C, 0x05, 0xC0, 0x40]); prg[0:len(code)] = code
    prg[0x3FFA:0x3FFC] = (0xC00B).to_bytes(2, "little"); prg[0x3FFC:0x3FFE] = (0xC000).to_bytes(2, "little"); prg[0x3FFE:0x4000] = (0xC00B).to_bytes(2, "little")
    return bytes([0x4E, 0x45, 0x53, 0x1A, 1, 1, 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0]) + bytes(prg) + bytes(8192)

TYPES = {".html": "text/html", ".js": "text/javascript", ".css": "text/css", ".wasm": "application/wasm", ".json": "application/json", ".png": "image/png", ".txt": "text/plain", ".md": "text/plain", ".webmanifest": "application/manifest+json"}
STATE = {"root": os.path.abspath(A.www), "rom": None}
class H(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        u = self.path.split("?")[0]
        if u.endswith("/"): u += "index.html"
        root = STATE["root"]
        if STATE["rom"] and u == "/game/rom": return self.send(200, STATE["rom"], "application/octet-stream")
        if STATE["rom"] and u == "/game/manifest.json":
            j = json.load(open(os.path.join(root, "game", "manifest.json"), encoding="utf-8")); j["manifest"]["rom"]["content_sha256"] = hashlib.sha256(STATE["rom"][16:]).hexdigest()
            return self.send(200, json.dumps(j).encode(), "application/json")
        f = os.path.normpath(os.path.join(root, u.lstrip("/")))
        if not f.startswith(root) or not os.path.isfile(f): return self.send(404, b"", "text/plain")
        with open(f, "rb") as h: self.send(200, h.read(), TYPES.get(os.path.splitext(f)[1], "application/octet-stream"))
    def send(self, code, body, typ):
        self.send_response(code); self.send_header("content-type", typ); self.send_header("cache-control", "no-store"); self.send_header("content-length", str(len(body))); self.end_headers(); self.wfile.write(body)
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), H); threading.Thread(target=srv.serve_forever, daemon=True).start()
BASE = f"http://127.0.0.1:{srv.server_address[1]}/"
def cache_of(www): i = json.load(open(www + ".build-info.json", encoding="utf-8")); return f"ccs-game/{i['storage_key']}/{i['build_digest'][:16]}"
KEY = json.load(open(os.path.join(A.www, "game", "manifest.json"), encoding="utf-8"))["manifest"]["game"]["storage_key"]

def until(p, expr, ms=20000, what=None):
    t0 = time.time()
    while True:
        try:
            v = p.evaluate(expr)
            if v: return v
        except Exception: pass
        if (time.time() - t0) * 1000 > ms: raise TimeoutError("timed out: " + (what or expr[:80]))
        time.sleep(0.06)
def press(p, k): p.keyboard.down(k); time.sleep(0.08); p.keyboard.up(k); time.sleep(0.16)
def menu_items(p): return p.evaluate("CP_TRACE.filter(e=>e.ev==='menu_items').pop()")
def pick(p, label):
    m = menu_items(p); i = next(k for k, x in enumerate(m["items"]) if x[0].startswith(label)); f = m["focus"]
    while f != i:
        f = (f + 1) % len(m["items"])
        if m["items"][f][2]: press(p, "ArrowDown")
    press(p, "Enter")
def splash(p): until(p, "!!document.getElementById('splash')", 15000, "page"); time.sleep(0.6); press(p, "Enter")
def start_choices(p): until(p, "typeof CP_TRACE!=='undefined'&&CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)", 40000, "start choices")
def start_game(p):
    start_choices(p); time.sleep(0.3); pick(p, "Start New Game")
    try: until(p, "CCSPLAY.view()===1", 4000)
    except TimeoutError: press(p, "Enter")
    until(p, "CCSPLAY.view()===1", 20000, "playing")
def advancing(p, ms=700): f0 = p.evaluate("CCSPLAY.debug().frames"); time.sleep(ms / 1000); return p.evaluate("CCSPLAY.debug().frames") - f0
def no_holder(p): until(p, "navigator.locks.query().then(q=>!q.held.some(l=>/^ccs-game-saves:/.test(l.name)))", 15000, "earlier page let go")
LAY = """(()=>{ const r=e=>{ const b=e&&e.getBoundingClientRect(); return b?[Math.round(b.left),Math.round(b.top),Math.round(b.width),Math.round(b.height)]:null; };
  return {vw:innerWidth, vh:innerHeight, coarse:matchMedia('(pointer:coarse)').matches, touch:r(document.querySelector('.cptouch')), a:r(document.querySelector('.cpab [data-k="a"]')), b:r(document.querySelector('.cpab [data-k="b"]')),
    pad:r(document.querySelector('.cpdpad')), sel:r(document.querySelector('.cpss [data-k="select"]')), start:r(document.querySelector('.cpss [data-k="start"]')), x:r(document.querySelector('.cpx')),
    mark:r(document.querySelector('.cpbrand-on')||document.querySelector('.cpbrand')), stage:r(document.querySelector('.cpgame'))}; })()"""
def inside(b, w, h): return b and b[0] >= 0 and b[1] >= 0 and b[0] + b[2] <= w and b[1] + b[3] <= h
def apart(p, q): return (not p) or (not q) or (not p[2]) or (not q[2]) or p[0] + p[2] <= q[0] or q[0] + q[2] <= p[0] or p[1] + p[3] <= q[1] or q[1] + q[3] <= p[1]
def clear(L): return bool(L["touch"] and L["stage"] and L["stage"][2] >= 200 and all(inside(L[k], L["vw"], L["vh"]) for k in ("a", "b", "pad", "sel", "start", "x"))
                          and all(apart(L[k], L["stage"]) for k in ("a", "b", "pad", "sel", "start", "x", "mark")))

with sync_playwright() as pw:
    browser = pw.webkit.launch()
    ctx = browser.new_context(viewport={"width": 1280, "height": 800}, service_workers="allow")
    try:
        # 1. first start: this build installed by its service worker, in one cache named after the game and the build
        P = ctx.new_page(); P.goto(BASE); splash(P); start_choices(P)
        ok("WebKit: the page starts the game from its own package", P.title() == json.load(open(os.path.join(A.www, "game", "manifest.json"), encoding="utf-8"))["manifest"]["game"]["title"])
        V1 = cache_of(A.www)
        try:
            until(P, "navigator.serviceWorker&&navigator.serviceWorker.ready.then(r=>!!r.active)", 20000, "service worker")
            names = P.evaluate("caches.keys()")
            files = len(json.loads(re.search(r"FILES = (\{.*\}|\[.*\]);", open(os.path.join(A.www, "sw.js"), encoding="utf-8").read()).group(1)))
            n = P.evaluate(f"caches.open({json.dumps(V1)}).then(c=>c.keys()).then(k=>k.length)")
            ok("WebKit: the service worker keeps this build in its own cache, every file checked and kept", V1 in names and n == files, {"names": names, "n": n, "files": files})
            SW = True
        except TimeoutError: cannot("service worker, offline start and updates", "WebKit here did not activate the service worker"); SW = False
        start_game(P); ok("WebKit: the game runs (real emulation)", advancing(P) > 20)
        # a real slot save (the progress the failure cases below must leave in use)
        press(P, "Escape"); until(P, "CCSPLAY.view()===0", 5000, "menu"); pick(P, "Save to a Slot")
        until(P, "CP_TRACE.filter(e=>e.ev==='menu_items').pop().items.some(x=>x[0].startsWith('Slot 1'))", 5000, "slots"); pick(P, "Slot 1")
        for _ in range(3):
            it = [x[0] for x in menu_items(P)["items"]]; y = next((x for x in it if re.match(r"^(Save|Yes|Replace)", x)), None)
            if not y: break
            pick(P, y); time.sleep(0.3)
        until(P, "(()=>{ const m=CP_TRACE.filter(e=>e.ev==='menu').pop(); return m&&/Saved to Slot 1/.test(m.title); })()", 10000, "saved")
        pick(P, "Keep Playing"); until(P, "CCSPLAY.view()===1", 5000, "playing again")
        # 2. one writer: a second page of the same game is refused before anything is read
        P2 = ctx.new_page(); P2.goto(BASE)
        try: until(P2, "document.body.innerText.includes('in use by another copy')", 20000); ok("WebKit: a second page of the same game is refused (Web Locks), nothing read", True)
        except TimeoutError: ok("WebKit: a second page of the same game is refused (Web Locks), nothing read", False, P2.evaluate("document.body.innerText.slice(0,200)"))
        P2.close()
        # 3. the store's limits under pressure (web_store_cases.js, as in the Edge run)
        res = P.evaluate(open(os.path.join(HERE, "web_store_cases.js"), encoding="utf-8").read() + f";ccsStoreCases({json.dumps(KEY)})")
        for n_, v, d in res: ok("WebKit store: " + n_, v, d)
        P.reload(); splash(P); start_choices(P)
        ok("WebKit store: after the cases the page starts again and its saves list (reopened)", P.evaluate("ccsHost.storeList().then(l=>l.length)") > 0)
        ok("WebKit store: the progress in use before the failures is still what the start choices load (\"Last used: Slot 1\")", "Last used: Slot 1" in P.evaluate("CP_TRACE.filter(e=>e.ev==='menu').pop().text"))
        start_game(P); press(P, "Escape"); until(P, "CCSPLAY.view()===0", 5000, "menu"); pick(P, "Saved Progress")
        until(P, "[...document.querySelectorAll('.cpui .cpui-btn')].some(b=>b.textContent==='Export Saved Progress')", 10000, "saved progress")
        P.evaluate("[...document.querySelectorAll('.cpui .cpui-btn')].find(b=>b.textContent==='Export Saved Progress').click()")
        try: until(P, "document.body.innerText.includes('Saved Progress Exported')", 10000); exported = True
        except TimeoutError: exported = False
        ok("WebKit store: after the failures every save is still exported by the shared model (Export Saved Progress)", exported)
        P.reload(); splash(P); start_choices(P)
        # 4. hidden (simulated visibility change) pauses and waits for Keep Playing
        start_game(P)
        P.evaluate("Object.defineProperty(document,'visibilityState',{configurable:true,get:()=>'hidden'}); document.dispatchEvent(new Event('visibilitychange'))")
        until(P, "CP_TRACE.some(e=>e.ev==='focus_pause')", 5000, "paused")
        ok("WebKit: hidden (simulated): the game pauses (\"Game Paused\")", advancing(P, 600) <= 1 and P.evaluate("CP_TRACE.filter(e=>e.ev==='menu').pop().title") == "Game Paused")
        P.evaluate("Object.defineProperty(document,'visibilityState',{configurable:true,get:()=>'visible'}); document.dispatchEvent(new Event('visibilitychange')); window.dispatchEvent(new Event('focus'))")
        time.sleep(0.4); ran = advancing(P, 500); ok("WebKit: shown again it still waits for the person (explicit resume)", ran <= 1, {"frames": ran, "menu": P.evaluate("CP_TRACE.filter(e=>e.ev==='menu').pop()")})
        try:
            pick(P, "Keep Playing"); went = 0
            for _ in range(6):   # the choice is taken within a moment; the game then runs on
                went = advancing(P, 500)
                if went > 15: break
            ok("WebKit: Keep Playing goes on", went > 15, {"frames per half second": went})
        except Exception as e: ok("WebKit: Keep Playing goes on", False, str(e))
        # 5. offline: the installed build starts and plays from its cache
        if SW:
            ctx.set_offline(True); P.reload(); splash(P); start_game(P)
            ok("WebKit offline: the installed game starts and plays from its own cache", advancing(P) > 20); ctx.set_offline(False)
        P.close()
        # 6. a new build: waits while a page of the old one is open; then active, the old build's cache gone, other games' caches kept
        if SW:
            STATE["root"] = os.path.abspath(A.www); uctx = browser.new_context(viewport={"width": 1280, "height": 800}, service_workers="allow")   # a fresh profile: install, then update
            P = uctx.new_page(); P.goto(BASE); splash(P); start_choices(P); until(P, "navigator.serviceWorker.ready.then(r=>!!r.active)", 20000, "service worker (update context)")
            OTHERS = ["ccs-game/concentration-room/0000000000000000", "ccs-game/thwaite-other/0123456789abcdef", "ccs-game/thwaite2/0123456789abcdef", "ccs-game-thwaite-other-0123456789abcdef"]
            P.evaluate(f"Promise.all({json.dumps(OTHERS)}.map(n=>caches.open(n).then(c=>c.put('/x', new Response('another game')))))")
            STATE["root"] = os.path.abspath(A.www2); V2 = cache_of(A.www2)
            P.evaluate("navigator.serviceWorker.getRegistration().then(r=>r.update())")
            try:
                until(P, "navigator.serviceWorker.getRegistration().then(r=>!!(r.waiting||r.installing))", 20000)
                ok("WebKit: a new build waits while a page of the old one is open", V1 in P.evaluate("caches.keys()"))
            except TimeoutError: ok("WebKit: a new build waits while a page of the old one is open", False, P.evaluate("caches.keys()"))
            P.close(); time.sleep(2)
            # no page of the old build is open now: the new build activates (a page that is not the game's own, so nothing holds it)
            P = uctx.new_page(); P.goto(BASE + "licenses/player-GPL-3.0.txt")
            try: until(P, "navigator.serviceWorker.getRegistration().then(r=>r.active&&!r.waiting&&!r.installing)", 20000)
            except TimeoutError: pass
            try: until(P, f"caches.keys().then(k=>!k.includes({json.dumps(V1)}))", 15000)
            except TimeoutError: pass
            served = P.evaluate("fetch('/game/manifest.json').then(r=>r.json()).then(j=>j.manifest.package.revision)")
            keys = P.evaluate("caches.keys()"); reg = P.evaluate("navigator.serviceWorker.getRegistration().then(r=>({active:!!r.active, waiting:!!r.waiting, installing:!!r.installing}))")
            ok("WebKit: then the new build is active and the old build's cache is gone", V2 in keys and V1 not in keys, {"V1": V1, "V2": V2, "keys": keys, "registration": reg, "revision served": served})
            ok("WebKit: other games' caches are kept (also those whose key starts like this one's)", all(n_ in keys for n_ in OTHERS), keys)
            P.goto(BASE)
            uctx.set_offline(True); P.reload(); splash(P); start_game(P)
            ok("WebKit offline after the update: the new build starts and plays", advancing(P) > 20); uctx.set_offline(False); P.close(); uctx.close()
        # 7. without Web Locks the game does not start (nothing read)
        # (a context of its own without service workers: the check is about the page, and this WebKit build shares caches between its contexts)
        nctx = browser.new_context(viewport={"width": 1280, "height": 800}, service_workers="block")
        P = nctx.new_page(); P.add_init_script("Object.defineProperty(Navigator.prototype,'locks',{configurable:true,get:()=>undefined});"); P.goto(BASE)
        try: until(P, "document.body.innerText.includes('cannot keep this game to one window')", 20000); ok("WebKit without Web Locks: \"This game cannot start\" with its reason", True)
        except TimeoutError: ok("WebKit without Web Locks: \"This game cannot start\" with its reason", False, P.evaluate("document.body.innerText.slice(0,200)"))
        P.close(); nctx.close()
    finally: ctx.close()

    # 8. phone-size screens with touch: layouts (controls never over the picture), touch input, and the cartridge save when hidden
    tctx = browser.new_context(viewport={"width": 390, "height": 844}, has_touch=True, service_workers="block")
    try:
        STATE["root"] = os.path.abspath(A.www2)
        P = tctx.new_page(); P.goto(BASE); splash(P); start_game(P)
        L = P.evaluate(LAY); P.screenshot(path=os.path.join(A.out, "webkit-portrait.png"))
        if not L["coarse"]: cannot("touch-screen layouts and touch input", "this WebKit build does not report a touch (coarse) pointer here, so the touch controls are not shown")
        else:
            ok("WebKit portrait (390 x 844): touch controls inside the screen, none over the picture", clear(L), L)
            P.set_viewport_size({"width": 360, "height": 640}); time.sleep(0.5); L = P.evaluate(LAY); P.screenshot(path=os.path.join(A.out, "webkit-portrait-small.png"))
            ok("WebKit small phone upright (360 x 640): the same", clear(L), L)
            P.set_viewport_size({"width": 844, "height": 390}); time.sleep(0.5); L = P.evaluate(LAY); P.screenshot(path=os.path.join(A.out, "webkit-landscape.png"))
            ok("WebKit landscape (844 x 390): the same", clear(L), L)
            multi = P.evaluate("""(()=>{ try { const el=document.querySelector('.cpab [data-k="a"]'), pad=document.querySelector('.cpdpad'); const ra=el.getBoundingClientRect(), rp=pad.getBoundingClientRect();
                const t1=new Touch({identifier:1,target:el,clientX:ra.x+ra.width/2,clientY:ra.y+ra.height/2}), t2=new Touch({identifier:2,target:pad,clientX:rp.x+rp.width*0.85,clientY:rp.y+rp.height/2});
                el.dispatchEvent(new TouchEvent('touchstart',{bubbles:true,cancelable:true,touches:[t1],targetTouches:[t1],changedTouches:[t1]}));
                pad.dispatchEvent(new TouchEvent('touchstart',{bubbles:true,cancelable:true,touches:[t1,t2],targetTouches:[t2],changedTouches:[t2]}));
                const held=Object.keys(CPI.touch).sort().join();
                el.dispatchEvent(new TouchEvent('touchcancel',{bubbles:true,cancelable:true,touches:[],targetTouches:[],changedTouches:[t1,t2]})); pad.dispatchEvent(new TouchEvent('touchcancel',{bubbles:true,cancelable:true,touches:[],targetTouches:[],changedTouches:[t1,t2]}));
                return {held, after:Object.keys(CPI.touch).join()}; } catch(e) { return {error:String(e)}; } })()""")
            if "error" in multi: cannot("two fingers at once (synthetic touches)", "this WebKit build cannot make touch events in the page: " + multi["error"])
            else: ok("WebKit two fingers at once (synthetic touch events): A and Right held together, nothing held after a cancel", multi["held"] == "a,right" and multi["after"] == "", multi)
        P.close()
        # the cartridge save when the page is hidden (a made-up battery test ROM in place of the game's, on this page only)
        STATE["rom"] = battery_rom(); P = tctx.new_page(); P.goto(BASE + "licenses/player-GPL-3.0.txt"); no_holder(P); P.goto(BASE); splash(P); start_game(P); time.sleep(1.2)
        before = P.evaluate("CP_TRACE.filter(e=>/cart_(handed|saved)/.test(e.ev)).length")
        P.evaluate("Object.defineProperty(document,'visibilityState',{configurable:true,get:()=>'hidden'}); document.dispatchEvent(new Event('visibilitychange'))")
        until(P, "CP_TRACE.some(e=>e.ev==='focus_pause')", 5000, "paused (battery)"); time.sleep(0.5)
        tr = P.evaluate("CP_TRACE.filter(e=>/cart_(handed|saved)|focus_pause/.test(e.ev)).map(e=>e.ev)")
        ok("WebKit hidden: the cartridge save is written at once", "focus_pause" in tr and tr.index("focus_pause") > 0 and any(x.startswith("cart_") for x in tr[:tr.index("focus_pause")]) and len(tr) > before, tr)
        STATE["rom"] = None; P.close()
    finally: tctx.close()
    browser.close()
srv.shutdown()
fail = sum(1 for c in checks if not c[1])
json.dump({"checks": checks, "not_run": limits, "engine": "Playwright WebKit (Windows)"}, open(os.path.join(A.out, "result.json"), "w"), indent=1)
print(f"{'FAIL ' + str(fail) if fail else 'PASS ' + str(len(checks))} of {len(checks)}; not run here: {len(limits)}")
sys.exit(1 if fail else 0)
