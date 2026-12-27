r"""The synced cartridge save's start protection (the session's "cart_sync": tools/player/core/gp_session.c, gp_save.c) and the
save-size probe (player_main.c, --save-size), on the headless player (host_headless.c: INJECTED logical controller events and virtual
time; no window, no sound device, nothing here is a hardware test). The game files are small NES and SNES programs written here (not
games): each adds the buttons the controller holds to its battery memory, which therefore changes only when this test presses a button
while the game runs. The cartridge saves are bytes made here. Checked, for the NES program and the SNES program:
  off       no "cart_sync", a value the player does not know, and "console" on Windows (where only the app's model keeps the record):
            no record is read or written and the start choices say and trace what they always did
  console   the Linux build in a folder of the WSL home (real file identities); the player keeps cart-sync.json and the copies itself.
            A synced save is a cart.sav that carries the sync's mark (the generation number Sync Saves gives the very file it sends,
            made from this game and exactly these bytes; here a test attribute stands in for it, CCS_PLAYER_TEST_GENERATION, because
            the WSL file system does not let it be set): it is said at the start with Start New Game highlighted (Load Last Used stays
            offered, nothing starts by itself), one A starts from the title and leaves cart.sav as it is, also in a game folder from
            before the record (a slot there is not said to be from before the sync); the exact bytes are copied to cart-kept-*.sav at
            once, and a slot is loaded over them only after that copy is there (Load Last Used, the slot list at the start and in the
            game), the slot's memory then going to cart.sav; in that session the game's newer memory is copied too before a slot is
            loaded in the game (no copy: that load is refused, in words about the game's cartridge save); the same bytes again reuse
            the copy; it lasts through Back, Game Settings, closing at the start and a stop before play. The mark is looked at first: a
            sent save with the very bytes this player wrote last (a save put back by hand, then the same bytes sent again; the player's
            own write of those bytes stopped before its record) is a synced save all the same; once it is started from, the player takes
            the mark off that file (traced; failunmark: left on, it is a synced save again at the next start, the copy reused), so
            opening it again is the ordinary start. A cart.sav whose generation number cannot be read (the test attribute not a number)
            is kept safe in the usual words (Start New Game highlighted, copied apart, a load without the copy refused, and the game's
            write held, also after a reopen; then the copy made once and reused), where the storage gave them before and also where
            nothing shows yet that it keeps them (a first start without a cart.sav reads the folder's own; here not even that could be
            read); only where the file and its folder both say the storage keeps none (the console's memory; the attribute "none") is
            every start the ordinary one, one of them not read is kept safe. In later sessions a
            slot from before the latest sent save, loaded at the start or in the game, has the game's cartridge memory copied apart first,
            once (no copy: the load is refused); a slot saved after it, and any load after a save put there by hand, are ordinary. Not
            synced saves (the ordinary start, nothing copied): one put there by hand (a whole new file, also the first one in a new game
            folder or in a folder from before the record), one with the mark of other bytes or another game, a rewrite in place, the
            player's own interrupted write, a save from before the record. A copy that cannot be made (failcopy write, short, readback;
            every name taken) refuses each load with the synced words and changes nothing, Start New Game still plays, and the copy is
            tried again at the next load and before play continued from the synced save writes cart.sav; while it cannot be made that
            write is refused (said not written, Try Again), cart.sav keeps the synced bytes, and leaving without it keeps them as the
            save; the record is written only when it changed, and names each cartridge save before the player writes it
  store     the Windows build, real files standing in for the record the app's saved-games model presents: the pending save is said
            and consumed by Start New Game or a slot load (exactly {"consumed": ...} written back), "before" labels only the slots it
            names, "full" refuses both kinds of load, a consumed record is not pending
  probe     --save-size: an NES battery game 8192 bytes (also headerless with --header), a Mapper 30 flash game 524800, the SNES game
            its battery size (as a play session has it, also behind a copier header), a game without battery 0, a file that is not a
            game, a missing file and an unknown system ok:false; one JSON line and no file written
  python test_cart_sync.py --headless <ccs-player-headless.exe> --linux <ccs-player-headless-linux> --fonts <player fonts folder>
                           [--gui <ccs-player.exe>] [--shots <folder for the start screens>] [--keep <folder>]    Exit 0 = PASS.
  The console part runs this file again inside WSL (python3; a work folder under ~/.cache, removed afterwards)."""
from __future__ import annotations
import argparse, hashlib, json, os, re, shutil, struct, subprocess, sys, tempfile, time, zlib

ap = argparse.ArgumentParser(); ap.add_argument("--headless"); ap.add_argument("--linux"); ap.add_argument("--fonts", required=True); ap.add_argument("--gui")
ap.add_argument("--shots"); ap.add_argument("--keep"); ap.add_argument("--console-part", action="store_true"); ap.add_argument("--keep-linux", action="store_true")
A = ap.parse_args()
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{'PASS' if v else 'FAIL'} {k}" + (f"  ({str(n)[:400]})" if n and not v else ""), flush=True)

HERE = os.path.dirname(os.path.abspath(__file__)); CORE = os.path.join(HERE, "..", "core")
def sha(b: bytes) -> str: return hashlib.sha256(b).hexdigest()


def words(part="gp_session") -> dict:   # the player's English words (core/l10n_table.h, made from the text contract): the start screen and the refusal
    out = {}; src = open(os.path.join(CORE, "l10n_table.h"), encoding="utf-8").read()
    for m in re.finditer(r'\{ "player\.' + part + r'\.([a-z0-9_]+)", ((?:"(?:[^"\\]|\\.)*")+), \d+ \}', src):
        b = bytearray()
        for piece in re.findall(r'"((?:[^"\\]|\\.)*)"', m.group(2)):
            i = 0
            while i < len(piece):
                if piece[i] != "\\": b += piece[i].encode("utf-8"); i += 1; continue
                if piece[i + 1] == "x":
                    j = i + 2
                    while j < len(piece) and j < i + 4 and piece[j] in "0123456789abcdefABCDEF": j += 1
                    b.append(int(piece[i + 2:j], 16)); i = j; continue
                b += {"n": b"\n", "t": b"\t", '"': b'"', "\\": b"\\"}.get(piece[i + 1], piece[i + 1].encode()); i += 2
        out[m.group(1)] = bytes(b).decode("utf-8")
    return out
TX = words(); TXS = words("gp_save")
GPH = open(os.path.join(CORE, "gp.h"), encoding="utf-8").read()
def define(n): m = re.search(r'#define ' + n + r' "([^"]+)"', GPH); return m.group(1) if m else None
CORES = {"nes": (define("GP_CORE_ID"), define("GP_CORE_BUILD")), "snes": (define("GP_SNES_CORE_ID"), define("GP_SNES_CORE_BUILD"))}

# ---- the games ----
NES_CODE = bytes([0x78, 0xD8, 0xA2, 0xFF, 0x9A,                               # sei; cld; ldx #$FF; txs
                  0xA9, 0x01, 0x8D, 0x16, 0x40, 0xA9, 0x00, 0x8D, 0x16, 0x40,   # loop ($8005): the controller latched ($4016 = 1, then 0)
                  0x85, 0x00, 0xA2, 0x08,                                     # $00 = 0; x = 8
                  0xAD, 0x16, 0x40, 0x4A, 0x26, 0x00, 0xCA, 0xD0, 0xF7,       # its 8 buttons into $00 (A bit 7 .. Right bit 0)
                  0xAD, 0x00, 0x60, 0x05, 0x00, 0x8D, 0x00, 0x60,             # $6000 (battery memory) |= $00
                  0x4C, 0x05, 0x80])                                          # jmp loop


def nes_game(seed: str, flags6: int = 0x02, flags7: int = 0x00, chr_units: int = 1) -> bytes:   # 32 KB of program (NROM; flags6 bit 1: battery)
    n = 32768 + 8192 * chr_units; body = bytearray(); h = hashlib.sha256(("CCS-CART-SYNC-TEST " + seed).encode()).digest()
    while len(body) < n: h = hashlib.sha256(h).digest(); body += h
    body = bytearray(body[:n]); body[0:len(NES_CODE)] = NES_CODE; body[0x7FFA:0x8000] = b"\x00\x80\x00\x80\x00\x80"   # NMI, reset, IRQ
    return bytes([0x4E, 0x45, 0x53, 0x1A, 2, chr_units, flags6, flags7]) + bytes(8) + bytes(body)


def snes_program() -> bytes:
    """65816 code at $8000 (emulation mode): battery memory $70:0010 = $A5 marks it as set up (else $70:0000-0001 are cleared first);
    then every frame, after the automatic controller read: $70:0000 |= $4218 (A X L R), $70:0001 |= $4219 (B Y SELECT START and the
    D-pad), and the background color = the buttons held now."""
    c = bytearray()
    c += bytes([0x78])                                   # sei
    c += bytes([0xA9, 0x01, 0x8D, 0x00, 0x42])           # lda #$01 ; sta $4200   (automatic controller read, no NMI)
    c += bytes([0xA9, 0x0F, 0x8D, 0x00, 0x21])           # lda #$0F ; sta $2100   (screen on)
    c += bytes([0xAF, 0x10, 0x00, 0x70])                 # lda $700010
    c += bytes([0xC9, 0xA5])                             # cmp #$A5
    clear = bytes([0xA9, 0x00, 0x8F, 0x00, 0x00, 0x70, 0x8F, 0x01, 0x00, 0x70, 0xA9, 0xA5, 0x8F, 0x10, 0x00, 0x70])
    c += bytes([0xF0, len(clear)]) + clear               # beq +n ; (clear both bytes, write the mark)
    loop = 0x8000 + len(c)
    body = bytearray()
    body += bytes([0xAD, 0x12, 0x42, 0x29, 0x01])        # lda $4212 ; and #$01
    body += bytes([0xD0, 0x100 - 7])                     # bne loop  (the automatic read is still busy)
    body += bytes([0xAF, 0x00, 0x00, 0x70, 0x0D, 0x18, 0x42, 0x8F, 0x00, 0x00, 0x70])   # $700000 |= $4218
    body += bytes([0xAF, 0x01, 0x00, 0x70, 0x0D, 0x19, 0x42, 0x8F, 0x01, 0x00, 0x70])   # $700001 |= $4219
    body += bytes([0x9C, 0x21, 0x21, 0xAD, 0x18, 0x42, 0x8D, 0x22, 0x21, 0xAD, 0x19, 0x42, 0x29, 0x7F, 0x8D, 0x22, 0x21])   # color 0
    body += bytes([0x4C, loop & 0xFF, loop >> 8])        # jmp loop
    return bytes(c + body)


def snes_game(title: str = "CCS SYNC TEST") -> bytes:   # LoROM, ROM + RAM + battery, 2 KB of battery memory
    rom = bytearray(b"\xFF" * 0x8000); code = snes_program(); rom[0:len(code)] = code
    h = 0x7FC0; rom[h:h + 21] = title.encode().ljust(21)
    rom[0x7FBF] = 0; rom[h + 0x15] = 0x20; rom[h + 0x16] = 0x02; rom[h + 0x17] = 0x05; rom[h + 0x18] = 0x01; rom[h + 0x19] = 0x01; rom[h + 0x1A] = 0x00; rom[h + 0x1B] = 0x00
    rom[0x7FFC:0x7FFE] = b"\x00\x80"; rom[0x7FEA:0x7FEC] = b"\x00\x80"
    rom[0x7FDC:0x7FE0] = b"\xFF\xFF\x00\x00"; s = sum(rom) & 0xFFFF; rom[0x7FDC:0x7FE0] = bytes([(s ^ 0xFFFF) & 0xFF, (s ^ 0xFFFF) >> 8, s & 0xFF, s >> 8])
    return bytes(rom)


SRAM = {"nes": 8192, "snes": 2048}
def cart_bytes(system: str, label: str) -> bytes:   # a cartridge save made here (the SNES program keeps one that has its mark at $10)
    b = bytearray(); h = hashlib.sha256(("CCS-CART " + system + " " + label).encode()).digest()
    while len(b) < SRAM[system]: h = hashlib.sha256(h).digest(); b += h
    b = bytearray(b[:SRAM[system]])
    if system == "snes": b[0x10] = 0xA5
    return bytes(b)


def make_games(T: str) -> dict:
    g = {}; nes = nes_game("game"); snes = snes_game()
    for system, rom, cs, ext in (("nes", nes, sha(nes[16:]), ".nes"), ("snes", snes, sha(snes), ".sfc")):
        p = os.path.join(T, "game-" + system + ext); open(p, "wb").write(rom); g[system] = {"system": system, "rom": p, "sha": cs, "bytes": rom}
    return g


# ---- sessions ----
A_LAST, A_TITLE, A_LOADSLOTS, A_BACK = 1, 2, 3, 4
TITLE = "Sync Test"


class S:   # a script: taps and commands at rising times (ms); "0" lines are read before the game opens
    def __init__(self): self.t = 400; self.l = []
    def first(self, c): self.l.insert(0, f"0 {c}"); return self
    def tap(self, *keys):
        for k in keys: self.l += [f"{self.t} press p1 {k}", f"{self.t + 60} release p1 {k}"]; self.t += 200
        return self
    def do(self, c): self.l.append(f"{self.t} {c}"); self.t += 200; return self
    def wait(self, ms): self.t += ms; return self
    def save_slot(self, k): return self.do("esc").tap("down", "a", *(["down"] * (k - 1)), "a")   # Game Menu > Save to a Slot > slot k (empty): the saved message
    def load_in_game(self): return self.do("esc").tap("down", "down", "a", "a", "up", "a")        # Game Menu > Load a Save Slot > slot 1 > Load (Cancel is highlighted)
    def exit(self, slots=True): return self.do("esc").tap(*(["down"] * (3 if slots else 2)), "a")  # Game Menu > Exit Without Saving


def sync_mark(key: str, b: bytes) -> int:   # the sync's mark (gp_session.c cs_mark; the worker's ConsoleOps.SaveMark)
    v = int.from_bytes(hashlib.sha256(("ccs-cart-sync/1\n" + key + "\n" + sha(b) + "\n").encode()).digest()[:4], "big"); return v or 1


class Fx:   # one game's saved games in a folder of their own
    def __init__(self, T, g, name):
        self.g = g; self.root = os.path.join(T, g["system"] + "-" + name); self.saves = os.path.join(self.root, "saves"); self.dir = os.path.join(self.saves, g["sha"]); os.makedirs(self.root, exist_ok=True)
    def p(self, n): return os.path.join(self.dir, n)
    def get(self, n="cart.sav"):
        p = self.p(n)
        if not os.path.exists(p): return None
        with open(p, "rb") as f: return f.read()
    def put(self, b, how="new", n="cart.sav", mark_of=None, key=None):   # synced: a whole new file with the sync's mark (given to the staged file before
        # it takes its name, as Sync Saves commits; mark_of/key: the mark of other bytes or another game); new: a whole new file through a renamed
        # temporary one, without the mark (as one put there by hand); unreadable: the same, its generation number one that cannot be read (the
        # test attribute not a number); here: rewritten in place; plain: written
        os.makedirs(self.dir, exist_ok=True); p = self.p(n)
        if how == "synced":
            with open(p + ".incoming", "wb") as f: f.write(b); f.flush(); os.fsync(f.fileno())
            os.setxattr(p + ".incoming", "user.ccs-test-generation", str(sync_mark(key or self.g["sha"], mark_of if mark_of is not None else b)).encode())
            os.replace(p + ".incoming", p)
        elif how == "unreadable":
            with open(p + ".incoming", "wb") as f: f.write(b); f.flush(); os.fsync(f.fileno())
            os.setxattr(p + ".incoming", "user.ccs-test-generation", b"x"); os.replace(p + ".incoming", p)
        elif how == "here":
            with open(p, "r+b") as f: f.seek(0); f.write(b); f.truncate(); f.flush(); os.fsync(f.fileno())
        elif how == "new":
            with open(p + ".incoming", "wb") as f: f.write(b); f.flush(); os.fsync(f.fileno())
            os.replace(p + ".incoming", p)
        else:
            with open(p, "wb") as f: f.write(b)
    def fid(self, n="cart.sav"): st = os.stat(self.p(n)); return f"{st.st_dev}:{st.st_ino}"
    def gen(self, n="cart.sav"):   # the test attribute standing in for the file's generation number (None: none)
        try: return os.getxattr(self.p(n), "user.ccs-test-generation").decode()
        except OSError: return None
    def rec(self):
        b = self.get("cart-sync.json")
        try: return json.loads(b) if b is not None else None
        except ValueError: return {"unreadable": b[:200]}
    def files(self): return sorted(os.listdir(self.dir)) if os.path.isdir(self.dir) else []
    def kept(self): return [f for f in self.files() if f.startswith("cart-kept")]
    def snap(self): return {f: sha(self.get(f)) for f in self.files() if f not in ("game.json", "cart-sync.json", "session.lock")}


def run(exe, fx, tag, script, cart_sync="console", stop_at=None, gen="1") -> dict:
    d = os.path.join(fx.root, tag); shutil.rmtree(d, ignore_errors=True); os.makedirs(os.path.join(d, "scratch"))
    s = {"schema": "ccs-play-session/1", "mode": "direct", "saves_root": fx.saves, "fonts_dir": A.fonts, "scratch_dir": os.path.join(d, "scratch"),
         "result_path": os.path.join(d, "result.json"), "settings_path": os.path.join(d, "player-settings.json"), "display_path": os.path.join(d, "player-display.json"),
         "game_settings_dir": os.path.join(d, "game-settings"), "studio_pid": 0, "direct_id": "g1", "home": {"pack": "", "state_dir": ""},
         "games": [{"id": "g1", "title": TITLE, "version_label": "", "rom": fx.g["rom"], "header_hex": "", "content_sha256": fx.g["sha"], "system": fx.g["system"]}]}
    if cart_sync is not None: s["cart_sync"] = cart_sync
    sp = os.path.join(d, "session.json"); json.dump(s, open(sp, "w", encoding="utf-8"))
    scr = os.path.join(d, "script.txt"); open(scr, "w").write("\n".join(script.l) + "\n"); tr = os.path.join(d, "trace.jsonl")
    args = [exe, "--session", sp, "--trace", tr, "--script", scr, "--shots", d]; seen = False; env = dict(os.environ, CCS_PLAYER_TEST_GENERATION="1")
    if gen != "1": env["CCS_PLAYER_TEST_GENERATION"] = gen
    if stop_at:   # stopped from outside (SIGKILL) once the trace shows stop_at: nothing of the player's own closing runs
        pr = subprocess.Popen(args, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, env=env); t0 = time.time()
        while time.time() - t0 < 60 and pr.poll() is None:
            if os.path.exists(tr) and stop_at in open(tr, encoding="utf-8", errors="replace").read(): seen = True; break
            time.sleep(0.02)
        pr.kill(); pr.wait(); rc, err = pr.returncode, ""
    else:
        r = subprocess.run(args, capture_output=True, text=True, timeout=600, env=env); rc, err = r.returncode, r.stderr[-800:]
    ev = [json.loads(l) for l in open(tr, encoding="utf-8") if l.strip()] if os.path.exists(tr) else []
    return {"rc": rc, "err": err, "ev": ev, "dir": d, "seen": seen}


def evs(o, name): return [e for e in o["ev"] if e.get("ev") == name]
def one(o, name): l = evs(o, name); return l[0] if l else {}
def at(o, kind, **kv): return next((i for i, e in enumerate(o["ev"]) if e.get("ev") == kind and all(e.get(k) == v for k, v in kv.items())), -1)
def starts(o): return [e for e in evs(o, "menu_items") if e.get("state") == 1]
def fact(e): it = e.get("items") or []; f = e.get("focus", -1); return it[f][1] if 0 <= f < len(it) else None
def start_texts(o): return [e.get("text", "") for e in evs(o, "menu") if e.get("title") == TITLE]
def refusals(o): return [e.get("text", "") for e in evs(o, "menu") if e.get("title") == TX["slot_not_loaded_title"]]
def played(o): return any(e.get("frames", 0) > 30 for e in evs(o, "second"))
def keptname(b): return "cart-kept-" + sha(b)[:16] + ".sav"
def written(o): return [e.get("at") for e in evs(o, "cart_sync_written")]   # the console's record, each time it was written (where)
def commit_first(o):   # every cartridge save the player wrote was named in its record first ("commit" since the cartridge save before)
    last, n = -1, 0
    for i, e in enumerate(o["ev"]):
        if e.get("ev") != "cart_saved": continue
        if not any(x.get("ev") == "cart_sync_written" and x.get("at") == "commit" for x in o["ev"][last + 1:i]): return False
        last, n = i, n + 1
    return n > 0
START_KEYS = {"t", "ev", "last", "last_slot", "valid", "legacy"}


def ppm_png(src: str, dst: str) -> bool:   # a --shots picture as PNG (8-bit RGB)
    if not os.path.exists(src): return False
    data = open(src, "rb").read(); head = data.split(b"\n", 3)
    if head[0] != b"P6": return False
    w, h = map(int, head[1].split()); px = head[3]
    raw = b"".join(b"\x00" + px[y * w * 3:(y + 1) * w * 3] for y in range(h))
    def chunk(t, c): return struct.pack(">I", len(c)) + t + c + struct.pack(">I", zlib.crc32(t + c) & 0xFFFFFFFF)
    os.makedirs(os.path.dirname(os.path.abspath(dst)), exist_ok=True)
    open(dst, "wb").write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))
    return True


def off_cases(exe, T, g, values, tag):   # the feature off: nothing read or written, the start choices as always
    for v in values:
        fx = Fx(T, g, f"{tag}-{v or 'none'}"); y = cart_bytes(g["system"], "off"); fx.put(y, "plain")
        o = run(exe, fx, "off", S().do("close"), cart_sync=v)
        sm = evs(o, "start_menu"); txt = start_texts(o)
        ok(f"{g['system']}_{tag}_{v or 'absent'}_off_as_before", o["rc"] == 0 and not evs(o, "cart_sync") and sm and set(sm[0]) == START_KEYS and txt and TX["start_intro"] in txt[0]
           and TX["start_intro_synced"] not in txt[0] and fx.get("cart-sync.json") is None and not fx.kept() and fx.get() == y, (o["rc"], o["err"], sm[:1], fx.files()))


# ---- the console: the player's own record (Linux) ----
def console_cases(exe, T, g, shots):
    sy = g["system"]; Y = cart_bytes(sy, "synced-1"); Y2 = cart_bytes(sy, "synced-2")
    # 1: a synced save (the file carries the sync's mark) as the first cartridge save of a new game folder: said, one A starts from the
    # title, cart.sav untouched (also after a flush interval)
    fx = Fx(T, g, "fresh"); fx.put(Y, "synced"); ino = os.stat(fx.p("cart.sav")).st_ino
    o = run(exe, fx, "first", S().tap("a").wait(6500).exit(slots=False))
    c = one(o, "cart_sync"); st = starts(o); sm = one(o, "start_menu"); ch = evs(o, "choose"); tx = start_texts(o)
    ok(f"{sy}_fresh_folder_synced_save_is_labeled_and_copied", c.get("decision") == "synced" and c.get("marked") == 1 and c.get("copy") == "made" and c.get("pending") == 1 and c.get("guard") == 0, c)
    ok(f"{sy}_fresh_start_says_it_and_highlights_start_new_game", sm.get("synced") == 1 and sm.get("before") == 0 and st and fact(st[0]) == A_TITLE and tx and TX["start_intro_synced"] in tx[0] and TX["start_intro"] not in tx[0], (sm, st[:1], tx[:1]))
    ok(f"{sy}_one_a_starts_from_the_title", ch and ch[0].get("act") == A_TITLE and len([e for e in ch if e.get("act") == A_TITLE]) == 1 and at(o, "cart_sync_consumed", how="start") >= 0 and played(o), (ch, o["err"]))
    ok(f"{sy}_cart_untouched_by_the_start_and_a_flush_interval", fx.get() == Y and os.stat(fx.p("cart.sav")).st_ino == ino and not evs(o, "cart_saved"), evs(o, "cart_saved"))
    r = fx.rec() or {}; w1 = written(o)
    ok(f"{sy}_copy_holds_exactly_the_synced_bytes", fx.kept() == [keptname(Y)] and fx.get(keptname(Y)) == Y and fx.get("cart-kept.tmp") is None, fx.files())
    ok(f"{sy}_record_after_the_first_start", r.get("schema") == "ccs-player-sync/1" and r.get("mode") == "console" and r.get("game") == g["sha"] and r.get("committed") == {"sha256": sha(Y), "size": len(Y), "file": fx.fid()}
       and r.get("committing") is None and r.get("pending") is None and r.get("guard") is None and r.get("slots") == [] and r.get("kept") == [{"name": keptname(Y), "sha256": sha(Y)}], r)
    o = run(exe, fx, "second", S().do("close"))
    c = one(o, "cart_sync"); sm = one(o, "start_menu"); tx = start_texts(o)
    ok(f"{sy}_second_start_is_normal", c.get("decision") == "unchanged" and c.get("marked") == 0 and c.get("pending") == 0 and c.get("copy") == "none" and sm.get("synced") == 0 and tx and TX["start_intro"] in tx[0] and TX["start_intro_synced"] not in tx[0]
       and fx.kept() == [keptname(Y)] and fx.get() == Y and fx.gen() == "0", (c, sm, tx[:1], fx.files(), fx.gen()))
    ok(f"{sy}_record_written_only_when_it_changed", w1 == ["open", "consumed"] and not written(o), (w1, written(o)))
    # 1b: the same first cartridge save put there by hand (a whole new file without the mark), or with the mark of other bytes or of
    # another game: not a synced save, an ordinary start, nothing copied
    for tag, kw in (("by-hand", {}), ("other-bytes", {"mark_of": Y2}), ("other-game", {"key": "0" * 64})):
        fx = Fx(T, g, "fresh-" + tag); fx.put(Y, "synced" if kw else "new", **kw)
        o = run(exe, fx, "first", S().do("close")); c = one(o, "cart_sync"); sm = one(o, "start_menu"); tx = start_texts(o)
        ok(f"{sy}_fresh_folder_save_{tag.replace('-', '_')}_is_not_a_sync", c.get("decision") == "baseline" and c.get("marked") == 0 and c.get("pending") == 0 and c.get("copy") == "none" and sm.get("synced") == 0
           and tx and TX["start_intro"] in tx[0] and TX["start_intro_synced"] not in tx[0] and not fx.kept() and fx.get() == Y, (c, sm, tx[:1], fx.files()))

    # 2: the player's own save and a slot; then a synced save with other bytes: said, the slot from before it, loads after the copy
    fx = Fx(T, g, "replaced")
    o = run(exe, fx, "own", S().tap("a").wait(300).tap("b").wait(300).save_slot(1).tap("down", "down", "a"))
    X = fx.get() or b""; r = fx.rec() or {}; slots = r.get("slots") or []; w_own = (written(o), commit_first(o))
    ok(f"{sy}_own_save_and_slot_recorded", one(o, "cart_sync").get("decision") == "absent" and len(X) == SRAM[sy] and evs(o, "saved") and r.get("committed") == {"sha256": sha(X), "size": len(X), "file": fx.fid()}
       and r.get("committing") is None and len(slots) == 1 and slots[0].startswith("slot1:") and r.get("pending") is None, (one(o, "cart_sync"), r, o["err"]))
    fx.put(Y, "synced"); sc = S().tap("up", "up", "a").wait(300).exit()
    if shots: sc.first("shot start_console")
    o = run(exe, fx, "synced", sc)
    c = one(o, "cart_sync"); st = starts(o); sm = one(o, "start_menu"); tx = start_texts(o)
    ok(f"{sy}_synced_file_with_other_bytes_is_labeled", c.get("decision") == "synced" and c.get("before") == [1, 0, 0, 0] and c.get("copy") == "made" and c.get("pending") == 1, c)
    ok(f"{sy}_slot_shown_from_before_the_sync_and_last_used_still_offered", sm.get("synced") == 1 and sm.get("before") == 1 and sm.get("last_slot") == 1 and st and fact(st[0]) == A_TITLE and st[0]["items"][0][2] == 1 and tx and TX["start_intro_synced"] in tx[0], (sm, st[:1]))
    ok(f"{sy}_load_last_used_after_the_copy", 0 <= at(o, "cart_sync_copy", at="open", result="made") < at(o, "loaded", name="slot1") and at(o, "cart_sync_consumed", how="slot") >= 0, [e for e in o["ev"] if e.get("ev") in ("cart_sync_copy", "loaded", "cart_sync_consumed", "slot_load_refused")])
    r = fx.rec() or {}
    ok(f"{sy}_slot_memory_goes_to_cart_and_synced_bytes_stay_kept", fx.get() == X and fx.get(keptname(Y)) == Y and r.get("committed", {}).get("sha256") == sha(X) and r.get("committed", {}).get("file") == fx.fid()
       and r.get("pending") is None and r.get("guard") is None and r.get("kept") == [{"name": keptname(Y), "sha256": sha(Y)}], (r, fx.files()))
    ok(f"{sy}_record_names_each_cart_write_first", w_own == (["open", "slot", "commit", "close"], True) and written(o) == ["open", "consumed", "commit", "close"] and commit_first(o), (w_own, written(o)))
    fx.put(Y, "synced"); o = run(exe, fx, "again", S().do("close"))
    c = one(o, "cart_sync")
    ok(f"{sy}_same_bytes_again_reuse_the_copy", c.get("decision") == "synced" and c.get("copy") == "reused" and c.get("pending") == 1 and fx.kept() == [keptname(Y)], (c, fx.files()))
    o = run(exe, fx, "survives", S().tap("up", "a").tap("b").tap("down", "a").tap("b").tap("up", "up", "a", "a").wait(300).exit())
    c = one(o, "cart_sync"); sms = evs(o, "start_menu"); tx = start_texts(o)
    ok(f"{sy}_pending_survives_close_back_and_game_settings", c.get("decision") == "synced" and c.get("pending") == 1 and c.get("copy") == "none" and len(sms) >= 3 and all(e.get("synced") == 1 for e in sms)
       and len(tx) == len(sms) and all(TX["start_intro_synced"] in t for t in tx), (c, sms, len(tx)))
    ok(f"{sy}_slot_list_at_the_start_loads_after_the_copy", at(o, "loaded", name="slot1") >= 0 and at(o, "cart_sync_consumed", how="slot") >= 0 and not evs(o, "slot_load_refused") and fx.get() == X, (o["ev"][-12:], o["err"]))
    fx.put(Y2, "synced"); o = run(exe, fx, "in-game", S().tap("a").wait(300).load_in_game().wait(300).exit())
    c = one(o, "cart_sync"); r = fx.rec() or {}; mem = [(e.get("at"), e.get("result")) for e in evs(o, "cart_sync_copy") if e.get("at") == "memory"]
    ok(f"{sy}_slot_list_in_the_game_loads_after_the_copy", c.get("decision") == "synced" and c.get("copy") == "made" and at(o, "cart_sync_consumed", how="start") >= 0 and 0 <= at(o, "cart_sync_copy", at="open", result="made") < at(o, "loaded", name="slot1")
       and mem == [("memory", "reused")] and at(o, "cart_sync_copy", at="memory") < at(o, "loaded", name="slot1")
       and fx.get() == X and fx.get(keptname(Y2)) == Y2 and sorted(fx.kept()) == sorted([keptname(Y), keptname(Y2)]) and len(r.get("kept") or []) == 2, (c, mem, fx.files(), o["err"]))
    # 2b: a whole new cart.sav put there by hand where the player knew its own: not a synced save; the ordinary start, Load Last Used
    # highlighted, nothing copied
    fx.put(Y, "new"); o = run(exe, fx, "by-hand", S().do("close"))
    c = one(o, "cart_sync"); st = starts(o); sm = one(o, "start_menu"); tx = start_texts(o)
    ok(f"{sy}_whole_new_file_by_hand_is_not_a_sync", c.get("decision") == "replaced" and c.get("marked") == 0 and c.get("pending") == 0 and c.get("copy") == "none" and sm.get("synced") == 0 and st and fact(st[0]) == A_LAST
       and tx and TX["start_intro"] in tx[0] and TX["start_intro_synced"] not in tx[0] and sorted(fx.kept()) == sorted([keptname(Y), keptname(Y2)]) and fx.get() == Y, (c, sm, st[:1], fx.files()))

    # 2c: newer progress in a synced session, then a slot loaded in the game: the cartridge memory is copied apart before the load; a
    # copy that cannot be made refuses that load (the game keeps playing), and the memory is written when the game ends
    Yp = bytearray(cart_bytes(sy, "progress")); Yp[0] = Yp[1] = 0; Yp = bytes(Yp)   # the buttons this test presses change its first bytes
    fx = Fx(T, g, "progress"); run(exe, fx, "own", S().tap("a").wait(300).tap("b").wait(300).save_slot(1).tap("down", "down", "a")); X = fx.get() or b""
    fx.put(Yp, "synced"); o = run(exe, fx, "kept", S().tap("a").wait(300).tap("b").wait(300).load_in_game().wait(300).exit())
    cp = [(e.get("at"), e.get("result")) for e in evs(o, "cart_sync_copy")]; r = fx.rec() or {}; others = [k for k in fx.kept() if k != keptname(Yp)]
    ok(f"{sy}_newer_progress_copied_before_the_in_game_load", cp == [("open", "made"), ("memory", "made")] and at(o, "cart_sync_copy", at="memory") < at(o, "loaded", name="slot1") and len(others) == 1
       and fx.get(others[0]) not in (None, Yp) and len(fx.get(others[0])) == SRAM[sy] and others[0] == keptname(fx.get(others[0])) and fx.get(keptname(Yp)) == Yp and fx.get() == X
       and sorted((k.get("name"), k.get("sha256")) for k in r.get("kept") or []) == sorted([(keptname(Yp), sha(Yp)), (others[0], sha(fx.get(others[0])))]), (cp, fx.files(), r))
    fx = Fx(T, g, "progress-fail"); run(exe, fx, "own", S().tap("a").wait(300).tap("b").wait(300).save_slot(1).tap("down", "down", "a"))
    fx.put(Yp, "synced"); o = run(exe, fx, "refused", S().tap("a").wait(300).tap("b").wait(300).do("failcopy write").load_in_game().tap("a").do("failcopy off").tap("down", "down", "down", "a"))
    cp = [(e.get("at"), e.get("result")) for e in evs(o, "cart_sync_copy")]; now = fx.get() or b""
    ok(f"{sy}_newer_progress_not_copied_refuses_the_in_game_load", cp == [("open", "made"), ("memory", "failed")] and refusals(o) == [TX["slot_not_loaded_kept_playing"]] and not evs(o, "loaded")
       and now not in (b"", Yp) and len(now) == SRAM[sy] and fx.kept() == [keptname(Yp)] and fx.get(keptname(Yp)) == Yp and one(o, "game_stop").get("how") == "not_saved", (cp, refusals(o), fx.files(), one(o, "game_stop")))

    # 3: not a synced save: a rewrite in place, the player's own interrupted write, a save from before the record; one that appeared where none was
    fx = Fx(T, g, "not-labeled"); fx.put(Y, "synced")
    o = run(exe, fx, "labeled", S().do("close")); f0 = fx.fid()
    ok(f"{sy}_closed_at_the_start_still_pending", one(o, "cart_sync").get("decision") == "synced" and (fx.rec() or {}).get("pending", {}) == {"sha256": sha(Y), "before": []}, fx.rec())
    Z = cart_bytes(sy, "rewritten"); fx.put(Z, "here"); o = run(exe, fx, "in-place", S().do("close"))
    c = one(o, "cart_sync"); sm = one(o, "start_menu"); r = fx.rec() or {}
    ok(f"{sy}_rewrite_in_place_is_not_labeled", fx.fid() == f0 and c.get("decision") == "in-place" and c.get("pending") == 0 and c.get("guard") == 0 and sm.get("synced") == 0
       and r.get("pending") is None and r.get("committed") == {"sha256": sha(Z), "size": len(Z), "file": f0}, (c, sm, r))
    W = cart_bytes(sy, "own-write"); r = fx.rec() or {}; r["committing"] = sha(W); fx.put((json.dumps(r, separators=(",", ":")) + "\n").encode(), "plain", "cart-sync.json"); fx.put(W, "new")
    o = run(exe, fx, "own-write", S().do("close"))
    c = one(o, "cart_sync"); sm = one(o, "start_menu"); r = fx.rec() or {}
    ok(f"{sy}_interrupted_own_write_is_not_labeled", c.get("decision") == "own" and c.get("pending") == 0 and sm.get("synced") == 0 and r.get("committing") is None and r.get("committed") == {"sha256": sha(W), "size": len(W), "file": fx.fid()}, (c, sm, r))
    fx = Fx(T, g, "earlier"); P = cart_bytes(sy, "earlier"); fx.put(P, "plain")
    fx.put(json.dumps({"schema": "ccs-save-game/1", "rom_content_sha256": g["sha"], "last_title": TITLE, "updated": "2026-12-01T00:00:00Z"}).encode() + b"\n", "plain", "game.json")
    o = run(exe, fx, "baseline", S().do("close"))
    c = one(o, "cart_sync"); sm = one(o, "start_menu"); r = fx.rec() or {}
    ok(f"{sy}_save_from_before_the_record_is_not_labeled", c.get("decision") == "baseline" and c.get("copy") == "none" and sm.get("synced") == 0 and not fx.kept() and fx.get() == P
       and r.get("committed") == {"sha256": sha(P), "size": len(P), "file": fx.fid()}, (c, sm, r))
    fx = Fx(T, g, "appeared"); o = run(exe, fx, "none", S().do("close")); r = fx.rec() or {}
    ok(f"{sy}_no_cart_recorded_as_none", one(o, "cart_sync").get("decision") == "absent" and "committed" in r and r["committed"] is None and fx.get() is None, (one(o, "cart_sync"), r))
    fx.put(Y, "new"); o = run(exe, fx, "appears", S().do("close")); c = one(o, "cart_sync")
    ok(f"{sy}_cart_that_appeared_by_hand_is_not_labeled", c.get("decision") == "replaced" and c.get("pending") == 0 and c.get("copy") == "none" and one(o, "start_menu").get("synced") == 0 and not fx.kept(), c)
    fx.put(Y2, "synced"); o = run(exe, fx, "synced", S().do("close")); c = one(o, "cart_sync")
    ok(f"{sy}_cart_that_came_by_sync_is_labeled", c.get("decision") == "synced" and c.get("before") == [0, 0, 0, 0] and c.get("copy") == "made" and one(o, "start_menu").get("synced") == 1, c)

    # 3b: a game folder from before this record (a game player of an earlier version: game.json, a slot, its last used), then the first
    # synced save: said and protected all the same; the slot is not said to be from before the sync (that is not known); a save put
    # there by hand instead is the ordinary start
    for tag, how in (("synced", "synced"), ("by-hand", "new")):
        fx = Fx(T, g, "pre-update-" + tag)
        run(exe, fx, "earlier", S().tap("a").wait(300).tap("b").wait(300).save_slot(1).tap("down", "down", "a"), cart_sync=None); X = fx.get() or b""
        pre = fx.get("cart-sync.json") is None and fx.get("game.json") is not None and fx.get("last-used.json") is not None and fx.get("slot1.ccsstate") is not None and len(X) == SRAM[sy]
        fx.put(Y, how); o = run(exe, fx, "next", S().tap("a").wait(5400).exit())
        c = one(o, "cart_sync"); st = starts(o); sm = one(o, "start_menu"); ch = evs(o, "choose"); tx = start_texts(o)
        if how == "synced":
            ok(f"{sy}_pre_update_folder_first_synced_save_is_protected", pre and c.get("decision") == "synced" and c.get("pending") == 1 and c.get("before") == [0, 0, 0, 0] and sm.get("synced") == 1 and sm.get("before") == 0
               and sm.get("last_slot") == 1 and st and fact(st[0]) == A_TITLE and tx and TX["start_intro_synced"] in tx[0] and ch and ch[0].get("act") == A_TITLE and not evs(o, "loaded")
               and fx.get() == Y and fx.get(keptname(Y)) == Y, (pre, c, sm, st[:1], ch[:1], fx.files()))
        else:
            ok(f"{sy}_pre_update_folder_save_put_by_hand_is_the_ordinary_start", pre and c.get("decision") == "baseline" and c.get("pending") == 0 and sm.get("synced") == 0 and st and fact(st[0]) == A_LAST
               and tx and TX["start_intro"] in tx[0] and not fx.kept(), (pre, c, sm, st[:1]))

    # 4: no copy can be made: every load is refused with the synced words, nothing changes, Start New Game plays; then the copy at a load
    fx = Fx(T, g, "no-copy"); run(exe, fx, "own", S().tap("a").wait(300).tap("b").wait(300).save_slot(1).tap("down", "down", "a")); X = fx.get() or b""
    fx.put(Y, "synced"); before = fx.snap()
    sc = S().first("failcopy write").tap("up", "up")
    if shots: sc.do("shot refused")
    sc.tap("a").tap("a").tap("up", "a", "a").tap("a").tap("a").wait(1500).load_in_game().tap("a").tap("down", "down", "down", "a")
    o = run(exe, fx, "refused", sc)
    c = one(o, "cart_sync"); rf = evs(o, "slot_load_refused"); cp = evs(o, "cart_sync_copy"); r = fx.rec() or {}
    ok(f"{sy}_copy_failure_keeps_the_guard", c.get("decision") == "synced" and c.get("copy") == "failed" and c.get("guard") == 1 and cp and all(e.get("result") == "failed" and e.get("why") == "write" for e in cp) and [e.get("at") for e in cp] == ["open", "load", "load", "load"], cp)
    ok(f"{sy}_every_load_path_refused_with_the_synced_words", [e.get("from_start") for e in rf] == [1, 1, 0] and refusals(o) == [TX["slot_not_loaded_synced"], TX["slot_not_loaded_synced"], TX["slot_not_loaded_synced_playing"]] and not evs(o, "loaded"), (rf, refusals(o)))
    ok(f"{sy}_refused_loads_change_nothing_and_start_new_game_plays", fx.snap() == before and not fx.kept() and fx.get() == Y and at(o, "cart_sync_consumed", how="start") >= 0 and played(o)
       and r.get("guard") == sha(Y) and r.get("pending") is None and r.get("kept") == [], (fx.files(), r, o["err"]))
    w_ref = written(o); o = run(exe, fx, "short", S().first("failcopy short").tap("a").tap("a").do("close"))
    st = starts(o); cp = evs(o, "cart_sync_copy")
    ok(f"{sy}_short_copy_refused_and_removed", one(o, "cart_sync").get("decision") == "unchanged" and st and fact(st[0]) == A_LAST and one(o, "start_menu").get("synced") == 0 and cp and all(e.get("why") == "size" for e in cp)
       and refusals(o) == [TX["slot_not_loaded_synced"]] and not fx.kept() and fx.snap() == before, (cp, refusals(o), fx.files()))
    ok(f"{sy}_refused_loads_write_no_record", w_ref == ["open", "consumed"] and not written(o), (w_ref, written(o)))
    o = run(exe, fx, "readback", S().first("failcopy readback").do("failcopy off").tap("a").wait(300).exit())
    cp = evs(o, "cart_sync_copy"); r = fx.rec() or {}
    ok(f"{sy}_copy_tried_again_at_the_load", [(e.get("at"), e.get("result"), e.get("why")) for e in cp] == [("open", "failed", "readback"), ("load", "made", None), ("memory", "reused", None)] and at(o, "loaded", name="slot1") > at(o, "cart_sync_copy", at="memory")
       and fx.get(keptname(Y)) == Y and fx.get() == X and r.get("guard") is None and r.get("kept") == [{"name": keptname(Y), "sha256": sha(Y)}], (cp, r, fx.files()))
    ok(f"{sy}_copy_made_at_the_load_is_recorded_before_the_cart_write", written(o) == ["memory", "commit", "close"] and 0 <= at(o, "cart_sync_copy", at="load", result="made") < at(o, "cart_sync_written", at="memory") < at(o, "loaded", name="slot1")
       < at(o, "cart_sync_written", at="commit") < at(o, "cart_saved") and commit_first(o) and (fx.rec() or {}).get("older") == [], (written(o), fx.rec()))

    # 4b: play continued from the synced save writes cart.sav: the copy is tried once more first and named in the record before that write;
    # while it cannot be made, cart.sav keeps the synced bytes (the write is said not written, with Try Again); after it, the game's save
    C = bytearray(cart_bytes(sy, "continued")); C[0] = C[1] = 0; C = bytes(C)   # the buttons this test presses change its first bytes
    fx = Fx(T, g, "continued-kept"); fx.put(C, "synced")
    o = run(exe, fx, "kept", S().first("failcopy write").do("failcopy off").tap("a").wait(300).tap("b").wait(300).exit(slots=False))
    cp = evs(o, "cart_sync_copy"); r = fx.rec() or {}; now = fx.get() or b""
    ok(f"{sy}_continued_play_keeps_the_copy_before_its_write", [(e.get("at"), e.get("result")) for e in cp] == [("open", "failed"), ("commit", "made")] and fx.get(keptname(C)) == C and now != C and len(now) == SRAM[sy]
       and 0 <= at(o, "cart_sync_copy", at="commit") < at(o, "cart_sync_written", at="commit") < at(o, "cart_saved") and written(o) == ["open", "consumed", "commit", "close"] and not evs(o, "cart_sync_write_held")
       and r.get("guard") is None and r.get("kept") == [{"name": keptname(C), "sha256": sha(C)}] and r.get("committed", {}).get("sha256") == sha(now), (cp, written(o), r, fx.files()))
    fx = Fx(T, g, "continued-held"); fx.put(C, "synced")
    o = run(exe, fx, "held", S().first("failcopy write").tap("a").wait(300).tap("b").wait(300).exit(slots=False).do("failcopy off").tap("up", "a"))
    cp = evs(o, "cart_sync_copy"); r = fx.rec() or {}; now = fx.get() or b""; fails = evs(o, "cart_save_failed")
    ok(f"{sy}_continued_play_without_a_copy_keeps_the_synced_bytes_then_try_again", [(e.get("at"), e.get("result")) for e in cp] == [("open", "failed"), ("commit", "failed"), ("commit", "made")]
       and len(evs(o, "cart_sync_write_held")) == 1 and fails and fails[0].get("why") == TXS["cart_not_written"] and one(o, "cart_failed_shown").get("at_exit") == 1
       and at(o, "cart_sync_write_held") < at(o, "cart_failed_shown") < at(o, "cart_sync_copy", at="commit", result="made") < at(o, "cart_saved")
       and fx.get(keptname(C)) == C and now != C and len(now) == SRAM[sy] and r.get("guard") is None and r.get("committed", {}).get("sha256") == sha(now) and one(o, "game_stop").get("how") == "not_saved", (cp, fails, r, fx.files()))
    fx = Fx(T, g, "continued-left"); fx.put(C, "synced")
    o = run(exe, fx, "left", S().first("failcopy write").tap("a").wait(300).tap("b").wait(300).exit(slots=False).tap("down", "a"))
    r = fx.rec() or {}
    ok(f"{sy}_continued_play_left_without_it_keeps_the_synced_bytes_live", one(o, "game_stop").get("how") == "not_saved_without_cartridge_save" and not evs(o, "cart_saved") and fx.get() == C and not fx.kept()
       and r.get("guard") == sha(C) and r.get("pending") is None and r.get("committed", {}).get("sha256") == sha(C), (one(o, "game_stop"), r, fx.files()))
    o = run(exe, fx, "after", S().do("close")); c = one(o, "cart_sync")
    ok(f"{sy}_left_synced_bytes_copied_at_the_next_start", c.get("decision") == "unchanged" and c.get("pending") == 0 and c.get("copy") == "made" and fx.get(keptname(C)) == C and fx.get() == C, (c, fx.files()))

    # 5: names: a name held by other bytes (wrong size, other bytes of the same size), a leftover temporary file, a copy already there, every name taken
    fx = Fx(T, g, "names"); fx.put(Y, "synced"); k1 = keptname(Y); k2 = k1[:-4] + "-2.sav"; k3 = k1[:-4] + "-3.sav"; other = bytes([Y[0] ^ 0xFF]) + Y[1:]
    fx.put(Y[:-1], "plain", k1); fx.put(other, "plain", k2); fx.put(b"left over", "plain", "cart-kept.tmp")
    o = run(exe, fx, "taken", S().do("close")); r = fx.rec() or {}
    ok(f"{sy}_names_held_by_other_bytes_are_left_alone", one(o, "cart_sync").get("copy") == "made" and fx.get(k1) == Y[:-1] and fx.get(k2) == other and fx.get(k3) == Y and fx.get("cart-kept.tmp") is None
       and r.get("kept") == [{"name": k3, "sha256": sha(Y)}], (fx.files(), r))
    fx = Fx(T, g, "there"); fx.put(Y, "synced"); fx.put(Y, "plain", k1); o = run(exe, fx, "there", S().do("close"))
    ok(f"{sy}_copy_already_there_is_used", one(o, "cart_sync").get("copy") == "reused" and fx.kept() == [k1] and (fx.rec() or {}).get("kept") == [{"name": k1, "sha256": sha(Y)}], (one(o, "cart_sync"), fx.files()))
    fx = Fx(T, g, "full"); fx.put(Y, "synced")
    for k in range(1, 100): fx.put(b"x", "plain", k1 if k == 1 else k1[:-4] + f"-{k}.sav")
    o = run(exe, fx, "all-taken", S().do("close")); c = one(o, "cart_sync"); cp = evs(o, "cart_sync_copy")
    ok(f"{sy}_every_name_taken_refuses_the_copy", c.get("copy") == "failed" and c.get("guard") == 1 and cp and cp[0].get("why") == "names" and len(fx.kept()) == 99 and fx.get() == Y and fx.get("cart-kept.tmp") is None, (c, cp))

    # 6: stopped at the start, before play (no closing of its own), with no copy made: the next start still says it and makes the copy
    fx = Fx(T, g, "stopped"); fx.put(Y, "synced")
    sc = S().first("failcopy write"); sc.l.append("999999999 close"); o = run(exe, fx, "stopped", sc, stop_at='"ev":"start_menu"'); r = fx.rec() or {}
    ok(f"{sy}_stopped_at_the_start", o["seen"] and r.get("pending", {}).get("sha256") == sha(Y) and r.get("guard") == sha(Y) and not fx.kept(), (o["seen"], r))
    o = run(exe, fx, "after-stop", S().do("close")); c = one(o, "cart_sync")
    ok(f"{sy}_pending_and_guard_survive_a_stop", c.get("decision") == "synced" and c.get("pending") == 1 and c.get("copy") == "made" and one(o, "start_menu").get("synced") == 1 and fx.get(k1) == Y, (c, fx.files()))
    mark_cases(exe, T, g)
    return


def own_slot(exe, fx):   # the player's own cartridge save and slot 1 (Start New Game, a button, Save to a Slot, Exit)
    run(exe, fx, "own", S().tap("a").wait(300).tap("b").wait(300).save_slot(1).tap("down", "down", "a")); return fx.get() or b""


def tmpfs_dir():   # a folder on a storage that keeps no generation numbers (tmpfs, as the console's memory), or None
    try: mounts = open("/proc/mounts", encoding="utf-8").read().split("\n")
    except OSError: return None
    for m in ("/dev/shm", "/tmp"):
        if any(len(l.split()) > 2 and l.split()[1] == m and l.split()[2] == "tmpfs" for l in mounts): return tempfile.mkdtemp(prefix="ccs-cart-sync-", dir=m)
    return None


# 7: the mark first; the mark taken off once started from; a generation number that cannot be read; later sessions
def mark_cases(exe, T, g):
    sy = g["system"]; Y = cart_bytes(sy, "synced-1"); Yp = bytearray(cart_bytes(sy, "progress")); Yp[0] = Yp[1] = 0; Yp = bytes(Yp)
    # 7a: the same bytes this player wrote last, sent again after a save was put back by hand: a synced save (one A starts from it); the mark
    # comes off once it is started from (after the record says so); opened again, the ordinary start (Load Last Used highlighted)
    fx = Fx(T, g, "resent"); X = own_slot(exe, fx); run(exe, fx, "played", S().tap("a").wait(300).tap("right").wait(300).exit()); R = fx.get() or b""
    base = R not in (b"", X) and (fx.rec() or {}).get("committed", {}).get("sha256") == sha(R)
    fx.put(X, "new"); fx.put(R, "synced"); o = run(exe, fx, "sent", S().tap("a").wait(300).exit())
    c = one(o, "cart_sync"); st = starts(o); ch = evs(o, "choose"); u = one(o, "cart_sync_unmarked")
    ok(f"{sy}_same_bytes_sent_after_a_restore_by_hand_are_a_synced_save", base and c.get("decision") == "synced" and c.get("marked") == 1 and c.get("pending") == 1 and c.get("copy") == "made" and st and fact(st[0]) == A_TITLE
       and ch and ch[0].get("act") == A_TITLE and not evs(o, "loaded") and fx.get() == R and fx.get(keptname(R)) == R, (base, c, st[:1], ch[:1], fx.files()))
    ok(f"{sy}_mark_taken_off_once_started_from", u.get("result") == "done" and 0 <= at(o, "cart_sync_written", at="consumed") < at(o, "cart_sync_unmarked") and fx.gen() == "0", (u, written(o), fx.gen()))
    o = run(exe, fx, "reopened", S().do("close")); c = one(o, "cart_sync"); st = starts(o); tx = start_texts(o)
    ok(f"{sy}_reopened_after_the_start_is_the_ordinary_start", c.get("decision") == "unchanged" and c.get("marked") == 0 and c.get("pending") == 0 and c.get("copy") == "none" and c.get("unsure") == 0
       and st and fact(st[0]) == A_LAST and tx and TX["start_intro"] in tx[0] and fx.kept() == [keptname(R)], (c, st[:1], fx.files()))
    # 7b: the player's own write of exactly these bytes stopped before its record, while the file there is a sent save with them: a synced save
    fx = Fx(T, g, "own-write-sent"); own_slot(exe, fx); W = cart_bytes(sy, "own-write-sent"); r = fx.rec() or {}; r["committing"] = sha(W)
    fx.put((json.dumps(r, separators=(",", ":")) + "\n").encode(), "plain", "cart-sync.json"); fx.put(W, "synced")
    o = run(exe, fx, "open", S().do("close")); c = one(o, "cart_sync"); st = starts(o)
    ok(f"{sy}_sent_save_with_the_bytes_of_an_interrupted_own_write_is_a_synced_save", c.get("decision") == "synced" and c.get("marked") == 1 and c.get("pending") == 1 and c.get("copy") == "made" and st and fact(st[0]) == A_TITLE
       and fx.get(keptname(W)) == W and (fx.rec() or {}).get("committing") is None, (c, st[:1], fx.rec()))
    # 7c: the mark cannot be taken off: traced, the file keeps it; the next start is a synced save again (the copy reused, nothing more)
    fx = Fx(T, g, "unmark-failed"); fx.put(Y, "synced"); o = run(exe, fx, "failed", S().first("failunmark on").tap("a").wait(300).exit(slots=False)); u = one(o, "cart_sync_unmarked")
    ok(f"{sy}_mark_not_taken_off_is_traced_and_kept", u.get("result") == "failed" and u.get("why") == "set" and at(o, "cart_sync_consumed", how="start") >= 0 and fx.gen() == str(sync_mark(g["sha"], Y)), (u, fx.gen()))
    o = run(exe, fx, "again", S().do("close")); c = one(o, "cart_sync"); st = starts(o)
    ok(f"{sy}_mark_left_on_is_a_synced_save_again", c.get("decision") == "synced" and c.get("pending") == 1 and c.get("copy") == "reused" and st and fact(st[0]) == A_TITLE and fx.kept() == [keptname(Y)], (c, st[:1], fx.files()))
    o = run(exe, fx, "taken-off", S().tap("a").wait(300).exit(slots=False)); o2 = run(exe, fx, "after", S().do("close")); c = one(o2, "cart_sync"); tx = start_texts(o2)
    ok(f"{sy}_mark_taken_off_at_the_next_start_then_ordinary", one(o, "cart_sync_unmarked").get("result") == "done" and c.get("decision") == "unchanged" and c.get("pending") == 0 and one(o2, "start_menu").get("synced") == 0
       and tx and TX["start_intro"] in tx[0] and fx.kept() == [keptname(Y)] and fx.gen() == "0", (one(o, "cart_sync_unmarked"), c, fx.files()))
    # 7d: a cart.sav whose generation number cannot be read, where the storage gave one before: kept safe in the usual words; without a
    # copy, a load is refused in words about the game's cartridge save; once the number reads again, the copy is made and the start is ordinary
    U = cart_bytes(sy, "unreadable")
    fx = Fx(T, g, "unreadable"); X = own_slot(exe, fx); fx.put(U, "unreadable"); o = run(exe, fx, "open", S().tap("a").wait(300).exit())
    c = one(o, "cart_sync"); st = starts(o); sm = one(o, "start_menu"); tx = start_texts(o); ch = evs(o, "choose")
    ok(f"{sy}_unreadable_generation_kept_safe_in_the_usual_words", c.get("decision") == "uncertain" and c.get("marked") == 0 and c.get("pending") == 0 and c.get("copy") == "made" and c.get("unsure") == 1
       and sm.get("synced") == 0 and sm.get("unsure") == 1 and st and fact(st[0]) == A_TITLE and tx and TX["start_intro"] in tx[0] and TX["start_intro_synced"] not in tx[0]
       and ch and ch[0].get("act") == A_TITLE and not evs(o, "loaded") and fx.get() == U and fx.get(keptname(U)) == U and (fx.rec() or {}).get("generations") is True, (c, sm, st[:1], fx.files()))
    fx = Fx(T, g, "unreadable-no-copy"); X = own_slot(exe, fx); fx.put(U, "unreadable"); before = fx.snap()
    o = run(exe, fx, "refused", S().first("failcopy write").tap("up", "up", "a").tap("a").do("close")); r = fx.rec() or {}
    ok(f"{sy}_unreadable_generation_without_a_copy_refuses_the_load", refusals(o) == [TX["slot_not_loaded_kept"]] and not evs(o, "loaded") and fx.get() == U and fx.snap() == before
       and r.get("guard") == sha(U) and r.get("unsure") is True and r.get("pending") is None, (refusals(o), fx.files(), r))
    os.removexattr(fx.p("cart.sav"), "user.ccs-test-generation"); o = run(exe, fx, "readable", S().do("close")); c = one(o, "cart_sync"); st = starts(o); r = fx.rec() or {}
    ok(f"{sy}_generation_readable_again_copies_and_starts_as_usual", c.get("decision") == "unchanged" and c.get("copy") == "made" and c.get("unsure") == 0 and st and fact(st[0]) == A_LAST
       and fx.get(keptname(U)) == U and r.get("guard") is None and "unsure" not in r, (c, st[:1], r))
    # 7e: a storage that keeps no generation numbers (tmpfs, as the console's memory, where Sync Saves sends nothing): the ordinary start
    TM = tmpfs_dir(); fx = Fx(TM or T, g, "no-generations"); own_slot_run = run(exe, fx, "own", S().tap("a").wait(300).tap("b").wait(300).save_slot(1).tap("down", "down", "a"), gen="0")
    o = run(exe, fx, "reopened", S().do("close"), gen="0"); c = one(o, "cart_sync"); st = starts(o)
    ok(f"{sy}_storage_without_generation_numbers_starts_as_usual", TM and one(own_slot_run, "cart_sync").get("decision") == "absent" and c.get("decision") == "unchanged" and c.get("unsure") == 0 and c.get("copy") == "none"
       and st and fact(st[0]) == A_LAST and not fx.kept() and (fx.rec() or {}).get("generations") is False, (TM, c, st[:1], fx.rec()))
    if TM: shutil.rmtree(TM, ignore_errors=True)
    # 7j: a first sent save whose generation number cannot be read: kept safe as perhaps a sent save, never an ordinary replacement, also
    # where the first start (no cart.sav yet) could not read the folder's own either; a first start that read it knows the storage keeps
    # them. Without a copy every load is refused and the game's write held, also after a reopen; then the copy is made once and reused.
    # Only a file and folder that both say the storage keeps none are the ordinary start; one of them not read is kept safe
    att = "user.ccs-test-generation"; Q = cart_bytes(sy, "by-hand-first")
    def first_gen(name, folder=None):   # the first start (no cart.sav), the game folder's own generation number as given (b"x": not read; b"none")
        fx = Fx(T, g, name); os.makedirs(fx.dir, exist_ok=True)
        if folder: os.setxattr(fx.dir, att, folder)
        X = own_slot(exe, fx); return fx, X, fx.rec() or {}
    def sent(fx, file=None, folder=None):   # Yp sent (with its mark); then the file's and the folder's generation numbers as given
        fx.put(Yp, "synced")
        if file: os.setxattr(fx.p("cart.sav"), att, file)
        if folder: os.setxattr(fx.dir, att, folder)
    fx, X, r0 = first_gen("first-readable"); sent(fx); o = run(exe, fx, "first", S().tap("a").wait(5400).exit()); c = one(o, "cart_sync"); ch = evs(o, "choose")
    ok(f"{sy}_first_delivery_read_as_usual_control", r0.get("generations") is True and c.get("decision") == "synced" and c.get("copy") == "made" and fact(starts(o)[0]) == A_TITLE
       and ch and ch[0].get("act") == A_TITLE and not evs(o, "loaded") and fx.get(keptname(Yp)) == Yp, (r0.get("generations"), c, ch[:1], fx.files()))
    fx, X, r0 = first_gen("first-nothing-read", b"x"); sent(fx, b"x"); o = run(exe, fx, "first", S().tap("a").wait(5400).exit())
    c = one(o, "cart_sync"); ch = evs(o, "choose"); sm = one(o, "start_menu"); tx = start_texts(o)
    ok(f"{sy}_first_delivery_with_nothing_read_is_kept_safe", r0.get("generations") is False and c.get("decision") == "uncertain" and c.get("marked") == 0 and c.get("unsure") == 1 and c.get("copy") == "made"
       and sm.get("synced") == 0 and fact(starts(o)[0]) == A_TITLE and tx and TX["start_intro"] in tx[0] and TX["start_intro_synced"] not in tx[0] and ch and ch[0].get("act") == A_TITLE
       and not evs(o, "loaded") and fx.get(keptname(Yp)) == Yp and (fx.rec() or {}).get("generations") is False, (r0.get("generations"), c, sm, ch[:1], fx.files()))
    fx, X, r0 = first_gen("first-read-then-not"); sent(fx, b"x", b"x"); o = run(exe, fx, "first", S().tap("a").wait(5400).exit()); c = one(o, "cart_sync")
    ok(f"{sy}_first_delivery_unread_after_a_first_start_that_read_the_folder_is_kept_safe", r0.get("generations") is True and c.get("decision") == "uncertain" and c.get("copy") == "made"
       and fact(starts(o)[0]) == A_TITLE and not evs(o, "loaded") and fx.get(keptname(Yp)) == Yp, (c, fx.files()))
    fx, X, r0 = first_gen("first-no-copy", b"x"); sent(fx, b"x"); before = fx.snap()
    o = run(exe, fx, "refused", S().first("failcopy write").tap("up", "up", "a").tap("a").do("close")); r = fx.rec() or {}
    ok(f"{sy}_first_delivery_without_a_copy_refuses_the_load", one(o, "cart_sync").get("decision") == "uncertain" and refusals(o) == [TX["slot_not_loaded_kept"]] and not evs(o, "loaded")
       and fx.get() == Yp and fx.snap() == before and r.get("guard") == sha(Yp) and r.get("unsure") is True and r.get("pending") is None, (refusals(o), fx.files(), r))
    o = run(exe, fx, "held", S().first("failcopy write").tap("a").wait(300).tap("b").wait(300).exit().tap("down", "a")); r = fx.rec() or {}
    cp = [(e.get("at"), e.get("result")) for e in evs(o, "cart_sync_copy")]
    ok(f"{sy}_first_delivery_without_a_copy_holds_the_write_after_a_reopen", one(o, "cart_sync").get("decision") == "uncertain" and cp == [("open", "failed"), ("commit", "failed")]
       and len(evs(o, "cart_sync_write_held")) == 1 and not evs(o, "cart_saved") and one(o, "game_stop").get("how") == "not_saved_without_cartridge_save" and fx.get() == Yp and not fx.kept()
       and r.get("guard") == sha(Yp) and r.get("unsure") is True, (cp, one(o, "game_stop"), fx.files(), r))
    o = run(exe, fx, "copied", S().do("close")); c = one(o, "cart_sync"); r = fx.rec() or {}
    ok(f"{sy}_first_delivery_copy_made_at_the_next_start", c.get("decision") == "uncertain" and c.get("copy") == "made" and fx.kept() == [keptname(Yp)] and fx.get() == Yp and r.get("guard") is None, (c, fx.files(), r))
    o = run(exe, fx, "again", S().do("close")); c = one(o, "cart_sync")
    ok(f"{sy}_first_delivery_copy_reused_not_made_again", c.get("decision") == "uncertain" and c.get("copy") == "reused" and fx.kept() == [keptname(Yp)], (c, fx.files()))
    fx, X, r0 = first_gen("keeps-none", b"none"); fx.put(Q, "new"); os.setxattr(fx.p("cart.sav"), att, b"none"); o = run(exe, fx, "open", S().do("close")); c = one(o, "cart_sync")
    ok(f"{sy}_file_and_folder_that_keep_none_are_the_ordinary_start", r0.get("generations") is False and c.get("decision") == "replaced" and c.get("unsure") == 0 and c.get("copy") == "none"
       and fact(starts(o)[0]) == A_LAST and not fx.kept() and (fx.rec() or {}).get("generations") is False, (c, fx.files(), fx.rec()))
    for name, folder, file in (("folder-not-read", b"x", b"none"), ("file-not-read", b"none", b"x")):
        fx, X, r0 = first_gen("keeps-none-" + name, folder); fx.put(Q, "new"); os.setxattr(fx.p("cart.sav"), att, file); o = run(exe, fx, "open", S().do("close")); c = one(o, "cart_sync")
        ok(f"{sy}_keeps_none_with_the_{name.replace('-', '_')}_is_kept_safe", c.get("decision") == "uncertain" and c.get("unsure") == 1 and c.get("copy") == "made" and fact(starts(o)[0]) == A_TITLE
           and fx.get(keptname(Q)) == Q, (c, fx.files()))
    # 7f: later sessions: a slot from before the latest sent save loaded after play went on from it (Load Last Used; the slot list in the game):
    # the game's cartridge memory is copied apart first, once; the next such load is ordinary
    for mode in ("last", "in-game"):
        def reopen(): return S().tap("a") if mode == "last" else S().tap("down", "down", "a").wait(300).load_in_game()
        fx = Fx(T, g, "later-" + mode); X = own_slot(exe, fx); fx.put(Yp, "synced"); run(exe, fx, "synced", S().tap("a").wait(300).tap("right").wait(300).exit()); N = fx.get() or b""
        o = run(exe, fx, "reopened", reopen().wait(300).exit()); c = one(o, "cart_sync"); cp = [(e.get("at"), e.get("result")) for e in evs(o, "cart_sync_copy")]
        ok(f"{sy}_later_session_{mode.replace('-', '_')}_keeps_the_newer_progress_before_an_older_slot", N not in (b"", X, Yp) and c.get("decision") == "unchanged" and fact(starts(o)[0]) == A_LAST and cp == [("memory", "made")]
           and 0 <= at(o, "cart_sync_copy", at="memory") < at(o, "loaded", name="slot1") and fx.get(keptname(N)) == N and fx.get(keptname(Yp)) == Yp and fx.get() == X
           and (fx.rec() or {}).get("older") == [], (c, cp, fx.files(), fx.rec()))
        o = run(exe, fx, "again", reopen().wait(300).exit())
        ok(f"{sy}_later_session_{mode.replace('-', '_')}_watch_ends_after_one_load", at(o, "loaded", name="slot1") >= 0 and not evs(o, "cart_sync_copy") and sorted(fx.kept()) == sorted([keptname(Yp), keptname(N)]) and fx.get() == X,
           (evs(o, "cart_sync_copy"), fx.files()))
    # 7g: a slot saved after the sent save is not watched
    fx = Fx(T, g, "later-new-slot"); own_slot(exe, fx); fx.put(Yp, "synced"); run(exe, fx, "synced", S().tap("a").wait(300).tap("right").wait(300).save_slot(2).tap("down", "down", "a"))
    o = run(exe, fx, "reopened", S().tap("a").wait(300).exit())
    ok(f"{sy}_slot_saved_after_the_sync_is_not_watched", at(o, "loaded", name="slot2") >= 0 and not evs(o, "cart_sync_copy") and fx.kept() == [keptname(Yp)], (evs(o, "loaded"), evs(o, "cart_sync_copy"), fx.files()))
    # 7h: the cartridge memory cannot be copied before such a load: refused in words about the game's cartridge save, nothing changes, the game plays
    fx = Fx(T, g, "later-no-copy"); X = own_slot(exe, fx); fx.put(Yp, "synced"); run(exe, fx, "synced", S().tap("a").wait(300).tap("right").wait(300).exit()); N = fx.get() or b""; before = fx.snap()
    o = run(exe, fx, "refused", S().first("failcopy write").tap("a").tap("a").do("failcopy off").tap("down", "down", "a").wait(1500).exit(slots=True))
    ok(f"{sy}_later_session_copy_failure_refuses_the_older_slot", refusals(o) == [TX["slot_not_loaded_kept"]] and [e.get("from_start") for e in evs(o, "slot_load_refused")] == [1] and not evs(o, "loaded")
       and fx.get() == N and fx.snap() == before and played(o) and (fx.rec() or {}).get("older"), (refusals(o), fx.files(), o["err"]))
    # 7i: a save put there by hand after it: the ordinary start, a load of the older slot copies nothing (the watch is over)
    fx = Fx(T, g, "later-by-hand"); X = own_slot(exe, fx); fx.put(Yp, "synced"); run(exe, fx, "synced", S().tap("a").wait(300).tap("right").wait(300).exit())
    Q = cart_bytes(sy, "by-hand-later"); fx.put(Q, "new"); o = run(exe, fx, "reopened", S().tap("a").wait(300).exit()); c = one(o, "cart_sync")
    ok(f"{sy}_save_put_by_hand_ends_the_watch", c.get("decision") == "replaced" and fact(starts(o)[0]) == A_LAST and at(o, "loaded", name="slot1") >= 0 and not evs(o, "cart_sync_copy") and fx.kept() == [keptname(Yp)],
       (c, evs(o, "cart_sync_copy"), fx.files()))


def console_part():
    base = os.path.join(os.path.expanduser("~"), ".cache", "ccs-cart-sync-test"); os.makedirs(base, exist_ok=True)
    T = tempfile.mkdtemp(prefix="run-", dir=base); exe = os.path.join(T, "ccs-player-headless-linux"); shutil.copyfile(A.linux, exe); os.chmod(exe, 0o755)
    ok("console_folder_is_a_linux_folder", not os.path.realpath(T).startswith("/mnt/"), T)
    G = make_games(T)
    for system in ("nes", "snes"):
        off_cases(exe, T, G[system], (None, "bogus"), "linux")
        console_cases(exe, T, G[system], bool(A.shots) and system == "nes")
    if A.shots:
        ok("console_start_screen_saved", ppm_png(os.path.join(T, "nes-replaced", "synced", "start_console.ppm"), os.path.join(A.shots, "start-synced-console.png")))
        ok("console_refusal_saved", ppm_png(os.path.join(T, "nes-no-copy", "refused", "refused.ppm"), os.path.join(A.shots, "slot-not-loaded-synced.png")))
    if A.keep_linux: print(f"kept: {T}")
    else: shutil.rmtree(T, ignore_errors=True)


# ---- the store: the app's saved-games model presents the record (Windows) ----
def store_rec(fx, pending=True, before=(), guard="room"):
    fx.put(json.dumps({"schema": "ccs-player-sync/1", "mode": "store", "pending": pending, "before": list(before), "guard": guard}).encode(), "plain", "cart-sync.json")
def consumed(how): return ('{"schema":"ccs-player-sync/1","mode":"store","consumed":"%s"}' % how).encode()


def store_cases(exe, T, g, shots) -> int:
    sy = g["system"]; fx = Fx(T, g, "store"); Y = cart_bytes(sy, "store-synced")
    o = run(exe, fx, "slots", S().tap("a").wait(300).tap("b").wait(300).save_slot(1).tap("a").wait(300).save_slot(2).tap("down", "down", "a"), cart_sync="store")
    c = one(o, "cart_sync")
    ok(f"{sy}_store_without_record_nothing_pending", c == {**c, "mode": "store", "pending": 0, "full": 0} and len(evs(o, "saved")) == 2 and fx.get("cart-sync.json") is None and one(o, "start_menu").get("synced") == 0, (c, evs(o, "saved"), o["err"]))
    sram = one(o, "game_start").get("sram")
    fx.put(Y, "new"); store_rec(fx, before=["slot1"]); before = fx.snap()
    sc = S().tap("a").wait(1500).exit()
    if shots: sc.first("shot start_store")
    o = run(exe, fx, "pending", sc, cart_sync="store")
    c = one(o, "cart_sync"); st = starts(o); sm = one(o, "start_menu"); tx = start_texts(o)
    ok(f"{sy}_store_pending_said_with_start_new_game_highlighted", c.get("pending") == 1 and c.get("before") == [1, 0, 0, 0] and sm.get("synced") == 1 and sm.get("last_slot") == 2 and st and fact(st[0]) == A_TITLE and st[0]["items"][0][2] == 1
       and tx and TX["start_intro_synced"] in tx[0], (c, sm, st[:1]))
    ok(f"{sy}_store_before_labels_only_listed_slots", sm.get("before") == 0, sm)
    ok(f"{sy}_store_start_consumes_and_writes_it_back", at(o, "cart_sync_consumed", how="start") >= 0 and fx.get("cart-sync.json") == consumed("start") and played(o) and fx.snap() == before, (fx.get("cart-sync.json"), o["err"]))
    o = run(exe, fx, "consumed", S().do("close"), cart_sync="store"); st = starts(o); tx = start_texts(o)
    ok(f"{sy}_store_consumed_record_is_not_pending", one(o, "cart_sync").get("pending") == 0 and one(o, "start_menu").get("synced") == 0 and st and fact(st[0]) == A_LAST and tx and TX["start_intro"] in tx[0]
       and fx.get("cart-sync.json") == consumed("start"), (one(o, "cart_sync"), st[:1]))
    store_rec(fx, before=["slot2"]); o = run(exe, fx, "slot-load", S().tap("up", "up", "a").wait(300).exit(), cart_sync="store")
    ok(f"{sy}_store_listed_last_used_slot_from_before", one(o, "start_menu").get("before") == 1, one(o, "start_menu"))
    ok(f"{sy}_store_slot_load_consumes_and_writes_it_back", at(o, "loaded", name="slot2") >= 0 and at(o, "cart_sync_consumed", how="slot") >= 0 and fx.get("cart-sync.json") == consumed("slot"), (fx.get("cart-sync.json"), o["ev"][-10:]))
    fx.put(Y, "new"); store_rec(fx, before=["slot1", "slot2"], guard="full"); before = fx.snap()
    o = run(exe, fx, "full", S().tap("up", "up", "a").tap("a").tap("up", "a", "a").tap("a").tap("a").wait(1500).load_in_game().tap("a").tap("down", "down", "down", "a"), cart_sync="store")
    rf = evs(o, "slot_load_refused")
    ok(f"{sy}_store_full_refuses_both_load_paths", one(o, "cart_sync").get("full") == 1 and [e.get("from_start") for e in rf] == [1, 1, 0] and refusals(o) == [TX["slot_not_loaded_synced"], TX["slot_not_loaded_synced"], TX["slot_not_loaded_synced_playing"]]
       and not evs(o, "loaded"), (rf, refusals(o)))
    ok(f"{sy}_store_refused_loads_change_nothing", fx.snap() == before and at(o, "cart_sync_consumed", how="start") >= 0 and fx.get("cart-sync.json") == consumed("start") and played(o), (fx.files(), o["err"]))
    return sram


# ---- the save-size probe ----
def probe_cases(exe, T, tag, snes_sram):
    d = os.path.join(T, "probe-" + tag); shutil.rmtree(d, ignore_errors=True); os.makedirs(d); cwd = os.path.join(d, "cwd"); os.makedirs(cwd)
    def put(n, b): p = os.path.join(d, n); open(p, "wb").write(b); return p
    def probe(path, *opts):
        r = subprocess.run([exe, "--save-size", path, *opts], capture_output=True, text=True, timeout=60, cwd=cwd); lines = r.stdout.strip().splitlines()
        try: j = json.loads(lines[0]) if len(lines) == 1 else None
        except ValueError: j = None
        return r.returncode, j, r.stdout[-300:] + r.stderr[-300:]
    def good(res, system, n):
        rc, j, out = res; core, build = CORES[system]
        return rc == 0 and j == {"schema": "ccs-save-size/1", "ok": True, "system": system, "cart_bytes": n, "core": core, "core_build": build}
    def bad(res): rc, j, out = res; return rc == 1 and j and j.get("schema") == "ccs-save-size/1" and j.get("ok") is False and isinstance(j.get("why"), str) and j["why"]
    nes = nes_game("probe"); p = put("battery.nes", nes); r = probe(p)
    ok(f"{tag}_probe_nes_battery_8192", good(r, "nes", 8192), r)
    r = probe(put("headerless.nes", nes[16:]), "--header", nes[:16].hex()); ok(f"{tag}_probe_nes_headerless_with_header", good(r, "nes", 8192), r)
    r = probe(put("plain.nes", nes_game("plain", flags6=0x00))); ok(f"{tag}_probe_nes_without_battery_0", good(r, "nes", 0), r)
    r = probe(put("flash.nes", nes_game("flash", flags6=0xE2, flags7=0x10, chr_units=0))); ok(f"{tag}_probe_mapper30_flash_524800", good(r, "nes", 524800), r)
    snes = snes_game(); r = probe(put("battery.sfc", snes), "--system", "snes")
    ok(f"{tag}_probe_snes_battery_as_played", good(r, "snes", 2048) and snes_sram == 2048, (r, snes_sram))
    r = probe(put("copier.smc", bytes(512) + snes), "--system", "snes"); ok(f"{tag}_probe_snes_behind_copier_header", good(r, "snes", 2048), r)
    r = probe(put("not-a-game.nes", hashlib.sha256(b"not a game").digest() * 64)); ok(f"{tag}_probe_not_a_game_refused", bad(r), r)
    r = probe(os.path.join(d, "missing.nes")); ok(f"{tag}_probe_missing_file_refused", bad(r), r)
    r = probe(p, "--system", "n64"); ok(f"{tag}_probe_unknown_system_refused", bad(r), r)
    listed = sorted(os.listdir(d)); ok(f"{tag}_probe_writes_no_file", not os.listdir(cwd) and listed == sorted(["battery.nes", "headerless.nes", "plain.nes", "flash.nes", "battery.sfc", "copier.smc", "not-a-game.nes", "cwd"]), (listed, os.listdir(cwd)))


def wsl_path(p: str) -> str: p = os.path.abspath(p); dr, rest = os.path.splitdrive(p); return "/mnt/" + dr[0].lower() + rest.replace("\\", "/")


if A.console_part:
    console_part()
else:
    if not A.headless: sys.exit("--headless is needed (the Windows headless player)")
    T = A.keep or tempfile.mkdtemp(prefix="ccs-cart-sync-"); os.makedirs(T, exist_ok=True); G = make_games(T); sram = {}
    for system in ("nes", "snes"):
        off_cases(A.headless, T, G[system], (None, "bogus", "console"), "windows")
        sram[system] = store_cases(A.headless, T, G[system], bool(A.shots) and system == "nes")
    if A.shots: ok("store_start_screen_saved", ppm_png(os.path.join(T, "nes-store", "pending", "start_store.ppm"), os.path.join(A.shots, "start-synced-store.png")))
    probe_cases(A.headless, T, "headless", sram.get("snes"))
    if A.gui: probe_cases(A.gui, T, "windows", sram.get("snes"))
    if A.linux:
        cmd = ["wsl.exe", "-e", "python3", "-I", "-X", "utf8", wsl_path(__file__), "--console-part", "--linux", wsl_path(A.linux), "--fonts", wsl_path(A.fonts)]
        if A.shots: cmd += ["--shots", wsl_path(A.shots)]
        if A.keep: cmd += ["--keep-linux"]
        r = subprocess.run(cmd, capture_output=True, timeout=3600); out = r.stdout.decode("utf-8", "replace")
        for line in out.splitlines():
            if line.startswith(("PASS ", "FAIL ")): checks.append(("console " + line[5:], line.startswith("PASS"))); print(line, flush=True)
            elif line.startswith("kept: "): print(line, flush=True)
        ok("console_part_ran", "PASS console_folder_is_a_linux_folder" in out, (r.returncode, r.stderr.decode("utf-8", "replace")[-600:]))
    else:
        ok("console_part_ran", False, "--linux <ccs-player-headless-linux> is needed for the console part")
    if not A.keep: shutil.rmtree(T, ignore_errors=True)

n = sum(1 for _, v in checks if v); print(f"RESULT: {'PASS' if n == len(checks) else 'FAIL'} ({n}/{len(checks)} checks)")
sys.exit(0 if n == len(checks) else 1)
