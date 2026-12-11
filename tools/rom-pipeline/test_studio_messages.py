r"""The Studio page's messages (website and Windows app) and the shared player's, read through the generated adapters. No browser.
  keys      every message key a studio/*.js file names is in that file's own message block (tools/l10n/generate.py writes the block from
            locales/contract), so the file shows it wherever it runs on its own (the page, the player pages, the phone apps, node tests)
  page      the page script's keys (build_html.py) are in page-messages.js's block; the keys build_html.py reads at build time exist and
            name build_html.py as their source; the built page registers every block before any of its code runs (lift_messages)
  english   each sampled message gives exactly the English the page wrote before it was keyed (studio_message_samples.json: the old output
            for sample values, every plural and select form), in JavaScript through the file's own block and in Python (tools/l10n/l10n.py)
  python test_studio_messages.py      Exit 0 = PASS."""
from __future__ import annotations
import json, os, re, shutil, subprocess, sys
HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L, generate as G
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{k}={'PASS' if v else 'FAIL'}" + (f" ({str(n)[:600]})" if n and not v else ""), flush=True)
BEGIN, END = G.BEGIN, G.END
E = L.load()
def rel(p): return os.path.relpath(p, REPO).replace(os.sep, "/")
def read(p): return open(p, encoding="utf-8", newline="").read()
def block(t): a, b = t.find(BEGIN), t.find(END); return t[a + len(BEGIN):b] if 0 <= a < b else ""
def outside(t): a, b = t.find(BEGIN), t.find(END); return t[:a] + t[b:] if 0 <= a < b else t
def routes(k): return {G.adapter(c) for c in E[k]["consumers"]}
LIT = re.compile(r"""(['"`])((?:studio|player|common)\.[a-z0-9_]+(?:\.[a-z0-9_]+)+)\1""")
CALL = re.compile(r"""CCSL10N\.t\(\s*(['"`])([^'"`]+)\1""")

# ---- keys: a studio/*.js file's keys are in its own block ----
SD = os.path.join(HERE, "studio"); bad = []; n_files = n_keys = 0
for f in sorted(os.listdir(SD)):
    if not f.endswith(".js"): continue
    t = read(os.path.join(SD, f)); r = rel(os.path.join(SD, f))
    if BEGIN not in t: continue
    n_files += 1; body = outside(t)
    for m in CALL.finditer(body):
        if m.group(2) not in E: bad.append(f"{r}: CCSL10N.t('{m.group(2)}') is not a message")
    for m in LIT.finditer(body):
        k = m.group(2)
        if k in E:
            n_keys += 1
            if r not in routes(k): bad.append(f"{r}: {k} is not in this file's block")
ok("every_key_a_file_names_is_in_its_own_block", not bad and n_keys > 1000, f"{n_files} files, {n_keys} keys; " + "; ".join(bad[:8]))

# ---- page: build_html.py ----
BH = read(os.path.join(HERE, "build_html.py"))
a = BH.find('<div id="tip" role="tooltip"></div>\n<script>\n'); b = BH.find("\n__STUDIO_JS__\n", a)
script, rest = BH[a:b], BH[:a] + BH[b:]
pk = {m.group(2) for m in LIT.finditer(script) if m.group(2) in E} | {m.group(2) for m in CALL.finditer(script)}
miss = sorted(k for k in pk if k not in E or "tools/rom-pipeline/studio/page-messages.js" not in routes(k))
ok("page_script_keys_are_in_page_messages_js", a > 0 and b > a and "__PAGE_MESSAGES_JS__\n" in script[:80] and len(pk) > 200 and not miss, f"{len(pk)} keys; {miss[:8]}")
bk = set(re.findall(r"\{\{[ta]:([a-z0-9_.]+)\}\}", rest)) | {m.group(1) for m in re.finditer(r"""\b_t[ha]?\(\s*["']([a-z0-9_.]+)["']""", rest)}
miss = sorted(k for k in bk if k not in E or "tools/rom-pipeline/build_html.py" not in {c.get("source") for c in E[k]["consumers"]})
ok("build_time_keys_exist", len(bk) > 150 and not miss, f"{len(bk)} keys; {miss[:8]}")
sys.path.insert(0, HERE); import build_html
page = "<script>\n" + BEGIN + "\nA()\n" + END + "\nx()\n" + BEGIN + "\nB()\n" + END + "\ny()\n" + BEGIN + "\n" + END + "\n</script>"
lifted = build_html.lift_messages(page)
ok("blocks_are_lifted_first", lifted == "<script>\n" + BEGIN + "\nA()\n" + END + "\nB()\nx()\n" + BEGIN + "\n" + END + "\ny()\n" + BEGIN + "\n" + END + "\n</script>", lifted)

# ---- english: samples, old output vs the adapters ----
S = json.load(open(os.path.join(HERE, "studio_message_samples.json"), encoding="utf-8"))["samples"]
py_bad = [f"{s['key']} {s['args']}: {L.render(E[s['key']], None, s['args'])!r} != {s['expect']!r}" for s in S if s["key"] not in E or L.render(E[s["key"]], None, s["args"]) != s["expect"]]
ok("python_gives_the_old_english", len(S) > 1000 and not py_bad, f"{len(S)} samples; " + "; ".join(py_bad[:5]))
node = shutil.which("node")
if not node: print("SKIPPED: node is not installed (not a pass)"); sys.exit(2)
by = {}
for s in S:
    f = "tools/rom-pipeline/studio/page-messages.js" if s["file"] == "tools/rom-pipeline/build_html.py" else s["file"]
    if s["file"] == "tools/rom-pipeline/build_html.py" and "tools/rom-pipeline/studio/page-messages.js" not in routes(s["key"]): continue   # build time only: Python above
    by.setdefault(f, []).append(s)
js_bad, n_js = [], 0
for f, ss in sorted(by.items()):
    prog = block(read(os.path.join(REPO, f))) + "\nconst S=" + json.dumps([[s["key"], s["args"]] for s in ss], ensure_ascii=False) + \
        ";const out=S.map(([k,a])=>{ try{ return CCSL10N.t(k,a); }catch(e){ return 'ERROR '+e.message; } });process.stdout.write(JSON.stringify(out));"
    r = subprocess.run([node, "-"], input=prog, capture_output=True, text=True, encoding="utf-8", timeout=120)
    got = json.loads(r.stdout) if r.returncode == 0 and r.stdout else [r.stderr[-300:]] * len(ss)
    for s, g in zip(ss, got):
        n_js += 1
        if g != s["expect"]: js_bad.append(f"{f}: {s['key']} {s['args']}: {g!r} != {s['expect']!r}")
ok("javascript_gives_the_old_english", n_js > 1000 and not js_bad, f"{n_js} samples in {len(by)} files; " + "; ".join(js_bad[:5]))
failed = [k for k, v in checks if not v]
print(f"RESULT: {'PASS' if not failed else 'FAIL'} ({len(checks)} checks)"); sys.exit(1 if failed else 0)
