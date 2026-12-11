r"""The Studio page's keyed texts (studio/*.js through CCSL10N), run in Node with the generated blocks:
  english     every rewritten text in studio_message_cases.json gives exactly the English the earlier code gave, for each case's values
              (or, for a reworded message, the case's approved English)
              (plural and select forms, the pieces a sentence was built from, the values written without grouping)
  alone       each keyed file's own block carries every message the file names, so a file that runs alone (a test, a Node tool) has them
  joined      the files' blocks joined (the page lifts every block ahead of its code: build_html.py lift_messages) register every message
              the files name (a part may call another part's function while the page loads)
  contract    every message the files name is in the message contract, and each contract message of these files is named by its file
  python test_studio_cases.py      Exit 0 = PASS. Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import json, os, re, subprocess, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.dirname(os.path.dirname(HERE)); S = os.path.join(HERE, "studio")
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L
checks = []
def ok(k, v, n=""): checks.append((k, bool(v))); print(f"{k}={'PASS' if v else 'FAIL'}" + (f" ({str(n)[:600]})" if n and not v else ""), flush=True)
BEGIN, END = "/* ccs-l10n:begin */", "/* ccs-l10n:end */"
entries = L.load()
mine = {k: e for k, e in entries.items() if e.get("_part") == "studiob" and any((c.get("source") or "").startswith("tools/rom-pipeline/studio/") for c in e["consumers"])}   # these cases' part (tools/l10n/test_l10n.py checks every file's wiring)
files = sorted({c["source"] for e in mine.values() for c in e["consumers"] if c["source"].endswith(".js")})
def block(rel):
    t = open(os.path.join(REPO, rel), encoding="utf-8").read(); a, b = t.find(BEGIN), t.find(END)
    return (t[a + len(BEGIN):b] if a >= 0 and b > a else ""), (t[:a] + t[b:] if a >= 0 and b > a else t)
cases = json.load(open(os.path.join(HERE, "studio_message_cases.json"), encoding="utf-8"))["cases"]
prog = r"""
const vm=require('vm'), fs=require('fs'); const [early, casesPath]=process.argv.slice(2);
const runtime=fs.readFileSync(early,'utf8'); const cases=JSON.parse(fs.readFileSync(casesPath,'utf8')); const bad=[];
for(const c of cases){ const run=src=>{ const ctx=vm.createContext({}); vm.runInContext(runtime, ctx); vm.runInContext('Object.assign(globalThis,'+c.values+')', ctx);
   const wrap=c.ctx==='tpl'?'`'+src+'`':c.ctx==='fn'?'(function(){'+src+'})()':'('+src+')';
   let v; try{ v=vm.runInContext(wrap, ctx); }catch(e){ v='THREW '+e.message; } return JSON.stringify([v, c.probe?vm.runInContext(c.probe, ctx):null]); };
 const a=c.approved!==undefined?JSON.stringify([c.approved, null]):run(c.old), b=run(c.new); if(a!==b) bad.push({file:c.file, values:c.values, old:a, new:b}); }
console.log(JSON.stringify({n:cases.length, bad}));
"""
with tempfile.TemporaryDirectory() as td:
    early = "\n".join(block(rel)[0] for rel in files)   # the page's blocks as lift_messages joins them
    ep = os.path.join(td, "early.js"); open(ep, "w", encoding="utf-8").write(early)
    cp = os.path.join(td, "cases.json"); json.dump(cases, open(cp, "w", encoding="utf-8"))
    pp = os.path.join(td, "p.js"); open(pp, "w", encoding="utf-8").write(prog)
    r = subprocess.run(["node", pp, ep, cp], capture_output=True, text=True, encoding="utf-8")
    res = json.loads(r.stdout) if r.returncode == 0 and r.stdout.strip() else {"n": 0, "bad": [r.stderr[:500]]}
    ok("english", res["n"] == len(cases) and not res["bad"] and len(cases) >= 50, f"{len(res['bad'])} of {res['n']} differ: {res['bad'][:3]}")
    # alone: each file's own block registers every key the file names
    lone = []; used_all = {}
    for rel in files:
        blk, code = block(rel)
        used = set(re.findall(r"CCSL10N\.t\('([a-z0-9_.]+)'", code)); used_all[rel] = used
        bp = os.path.join(td, "b.js"); open(bp, "w", encoding="utf-8").write(blk + "\nconsole.log(JSON.stringify(" + json.dumps(sorted(used)) + ".filter(k=>!CCSL10N.has(k))));")
        r = subprocess.run(["node", bp], capture_output=True, text=True, encoding="utf-8")
        miss = json.loads(r.stdout) if r.returncode == 0 else ["(block does not run) " + r.stderr[:200]]
        if miss: lone.append((rel, miss[:5]))
    ok("alone", not lone, lone[:4])
    bp = os.path.join(td, "e.js"); allk = sorted({k for u in used_all.values() for k in u})
    open(bp, "w", encoding="utf-8").write(early + "\nconsole.log(JSON.stringify(" + json.dumps(allk) + ".filter(k=>!CCSL10N.has(k))));")
    r = subprocess.run(["node", bp], capture_output=True, text=True, encoding="utf-8")
    miss = json.loads(r.stdout) if r.returncode == 0 else [r.stderr[:200]]
    ok("joined", not miss and len(allk) > 1500, f"{len(miss)} missing, e.g. {miss[:5]}")
unknown = sorted({k for u in used_all.values() for k in u if k not in entries})
unused = sorted(k for k, e in mine.items() if not any(k in used_all.get(c["source"], set()) for c in e["consumers"]) and not any(c["source"].endswith((".html", ".css")) for c in e["consumers"]))
ok("contract", not unknown and not unused, f"unknown {unknown[:5]}; not named by their file {unused[:5]}")
print(f"RESULT: {'PASS' if all(v for _, v in checks) else 'FAIL'} ({len(checks)} checks, {len(cases)} cases, {len(files)} files)")
sys.exit(0 if all(v for _, v in checks) else 1)
