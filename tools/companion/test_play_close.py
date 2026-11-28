r"""The --play window's close button (tools/desktop/ClassicCartStudio/PlayFile.cs OnClosing and the page's answer, play-file.js and
ccs-play.js requestClose), with the built launcher and a synthetic game playing (an iNES file made here, not a real game). The page is
driven over the window's own debugging port (CCS_BROWSER_ARGS, read by a development launcher only); the close button is the
window's WM_CLOSE. Windows are opened, so this runs in Windows Sandbox (never on a person's desktop).
  kept         the close button opens the game's menu (the window stays); Keep Playing goes on; 16 seconds later the close button asks
               again (the game's menu, not a forced close)
  waiting      the close button, then the person takes 17 seconds at the game's menu: the next close button is not a forced close
  exit         the game's menu after a close button: Exit Without Saving ends the command with 0
  unanswered   a page that stopped (its script paused): the close button is not answered; 15 seconds later the next close button closes
               the window, and the command ends with 1
  python test_play_close.py --launcher <ClassicCartStudio.exe> --page <player page folder>      Exit 0 = PASS."""
from __future__ import annotations
import argparse, hashlib, json, os, shutil, subprocess, sys, tempfile, time
HERE = os.path.dirname(os.path.abspath(__file__))
ap = argparse.ArgumentParser(); ap.add_argument("--launcher", required=True); ap.add_argument("--page", required=True); ap.add_argument("--port", type=int, default=9561)
A = ap.parse_args()
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{k}={'PASS' if v else 'FAIL'}" + (f" ({str(n)[:3000]})" if n and not v else ""), flush=True)
def game(seed: str) -> bytes:   # an iNES file made here (not a game; the player runs it as one)
    body = bytearray(); h = hashlib.sha256(("CCS-PLAY-CLOSE-TEST " + seed).encode()).digest()
    while len(body) < 40960: h = hashlib.sha256(h).digest(); body += h
    body = bytearray(body[:40960]); body[0x7FFC:0x7FFE] = b"\x00\x80"
    return bytes([0x4E, 0x45, 0x53, 0x1A, 2, 1, 0, 0]) + bytes(8) + bytes(body)
T = tempfile.mkdtemp(prefix="ccs-playclose-"); DATA = os.path.join(T, "data"); ROM = os.path.join(T, "Close Test.nes")
ENV = dict(os.environ, CCS_STUDIO_DATA=DATA, CCS_PLAYER_WEB=A.page, CCS_DEV="1", CCS_BACKEND_SOURCE=HERE, CCS_WORK=os.path.join(T, "work"), PYTHONDONTWRITEBYTECODE="1",
           PATH=os.path.dirname(sys.executable) + os.pathsep + os.environ.get("PATH", ""))
ENV.pop("CCS_HOST_TOKEN", None)
if os.path.isfile(os.path.join(os.path.dirname(os.path.abspath(A.launcher)), "ClassicCartStudioBackend.exe")): ENV.pop("CCS_DEV", None); ENV.pop("CCS_BACKEND_SOURCE", None); ENV.pop("CCS_PLAYER_WEB", None)
ENV["CCS_BROWSER_ARGS"] = f"--remote-debugging-port={A.port} --disable-features=CalculateNativeWinOcclusion --disable-renderer-backgrounding --disable-background-timer-throttling --disable-gpu-vsync"   # a development launcher passes it to its WebView2 (CCS_DEV)
sys.path.insert(0, HERE)
from test_window_kit import window as _window, close_button, CDP, until, choose   # noqa: E402
def window(pid, title="Close Test", timeout=90): return _window(pid, title, timeout)
def page(timeout=300):
    from test_window_kit import page as _page
    return _page(A.port, timeout)
P = None
try:
    open(ROM, "wb").write(game("one"))
    P = subprocess.Popen([A.launcher, "--play", ROM, "--quiet"], env=ENV); h = window(P.pid); c = page() if h else None
    ok("window_and_page", h is not None and c is not None, (h, c))
    c.call("Page.bringToFront"); shown = until(c, "typeof CCSPLAY!=='undefined'&&CCSPLAY.running()&&CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)", 240)
    STATE = "JSON.stringify({ticks:(()=>{try{return CCSPLAY.debug().frames}catch(e){return null}})(),visible:document.visibilityState,running:typeof CCSPLAY!=='undefined'&&CCSPLAY.running(),view:typeof CCSPLAY!=='undefined'&&CCSPLAY.view(),focus:document.hasFocus(),ui:document.querySelectorAll('.cpui').length,message:(document.getElementById('message')||{}).hidden,trace:typeof CP_TRACE!=='undefined'?CP_TRACE.slice(-25):null})"
    ok("the_start_choices_show", shown, c.js(STATE))
    raf = c.js("new Promise(r=>{let n=0;const t0=performance.now();const f=()=>{n++;if(performance.now()-t0<1000)requestAnimationFrame(f);else r(n)};requestAnimationFrame(f);setTimeout(()=>r(n),1500)})")
    print("display callbacks in 1 s: %s; state before the choice: %s" % (raf, c.js(STATE)[:400]), flush=True)
    choose(c, "Start New Game"); playing = until(c, "CCSPLAY.view()===1", 30)
    ok("the_game_plays", playing, c.js(STATE)[:3000])
    # kept: the close button opens the game's menu; Keep Playing; 16 s later the close button asks again
    close_button(h); m1 = until(c, "CCSPLAY.view()===0", 10); time.sleep(1)
    ok("kept_close_button_opens_the_games_menu_the_window_stays", m1 and P.poll() is None)
    choose(c, "Keep Playing"); back = until(c, "CCSPLAY.view()===1", 10)
    ok("kept_keep_playing_goes_on", back and P.poll() is None)
    time.sleep(16); close_button(h); m2 = until(c, "CCSPLAY.view()===0", 10); time.sleep(3)
    ok("kept_a_later_close_button_asks_again_not_forced", m2 and P.poll() is None, P.poll())
    # waiting: 17 s at the game's menu, then the close button: not forced
    time.sleep(17); close_button(h); time.sleep(4)
    ok("waiting_at_the_question_is_not_an_unanswered_page", P.poll() is None and c.js("CCSPLAY.view()") == 0, P.poll())
    # exit: Exit Without Saving from that menu ends the command with 0
    choose(c, "Exit Without Saving")
    try: rc = P.wait(60)
    except subprocess.TimeoutExpired: rc = None
    ok("exit_from_the_games_menu_ends_with_0", rc == 0, rc)
    # unanswered: a page whose script is paused does not answer the close button; 15 s later the next one closes the window (1)
    P = subprocess.Popen([A.launcher, "--play", ROM, "--quiet"], env=ENV); h = window(P.pid); c = page() if h else None
    until(c, "typeof CCSPLAY!=='undefined'&&CCSPLAY.running()&&CP_TRACE.some(e=>e.ev==='menu_items'&&e.state===1)", 120)
    choose(c, "Continue" if c.js("CP_TRACE.filter(e=>e.ev==='menu_items').pop().items.some(x=>x[0].startsWith('Continue'))") else "Start New Game"); until(c, "CCSPLAY.view()===1", 30)
    c.call("Debugger.enable"); c.send({"id": 99999, "method": "Debugger.pause", "params": {}}); time.sleep(1)
    t0 = time.time(); close_button(h); time.sleep(4); first = P.poll()
    while time.time() - t0 < 16.5: time.sleep(0.25)
    close_button(h)
    try: rc = P.wait(30)
    except subprocess.TimeoutExpired: rc = None
    ok("unanswered_the_first_close_button_waits", first is None, first)
    ok("unanswered_a_later_close_button_closes_with_1", rc == 1, rc)
    log = ""
    for r, _d, fs in os.walk(DATA):
        for f in fs:
            if f.endswith(".log"):
                try: log += open(os.path.join(r, f), encoding="utf-8", errors="replace").read()
                except OSError: pass
    ok("unanswered_logged_as_such", "the page did not answer the close" in log)
finally:
    if P and P.poll() is None: P.kill()
    shutil.rmtree(T, ignore_errors=True)
n = sum(1 for _, v in checks if v); print(f"RESULT: {'PASS' if n == len(checks) else 'FAIL'} ({n}/{len(checks)} checks)")
sys.exit(0 if n == len(checks) else 1)
