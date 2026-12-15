"""Install on Console: what the verification result says, against what the person chose to start at power-on.

A successful check of the console's files says only that the console has this plan's games. It never claims which menu opens at power-on:
the HOME package is delivered whether or not the person changed the startup (Original Menu kept, CCS HOME started directly, or the startup
chooser). The cases run the page's own physOutcome (Console Tools' Check the Console) and wzTaskHtml (the Install result) from install.js,
with the generated English, for each startup choice and both deliveries, and the unsuccessful check.

  python tools/rom-pipeline/test_install_result_text.py [--source path/to/install.js]
"""
import json, os, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L10N

JS = r"""
const vm = require('vm'), src = process.argv[1], cases = JSON.parse(process.argv[2]), en = JSON.parse(process.argv[3]);
const s = require('fs').readFileSync(src, 'utf8');
const cut = (a, b) => { const i = s.indexOf(a), j = s.indexOf(b, i); if (i < 0 || j < 0) throw Error('not found: ' + a); return s.slice(i, j + b.length); };
const code = cut('const PHYS_OUT=', "return h+'</div>'+extra; }") + '\n' + cut('function wzTaskHtml(){', 'return h+follow.join(\'\'); }');
const out = [];
for (const c of cases) {
  const cx = { CCSL10N: { t: k => { if (!(k in en)) throw Error('no message ' + k); return en[k]; } },
    esc: x => String(x).replace(/[&<>"]/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[m])), hakchiNotice: x => String(x),
    GATE_TEXT: '', OUTCOME: {}, LASTRUN: null, wzBridge: () => false, wzCanCancel: () => false, stLabel: x => x, wzTaskStage: () => 'done',
    fmtB: x => String(x), WZ: {}, PHYS: {}, CONSOLE: { addons: c.addons, plan: { delivery: c.delivery, addons_cfg: c.addons } } };
  vm.createContext(cx); vm.runInContext(code + '\nthis.physOutcome=physOutcome; this.wzTaskHtml=wzTaskHtml;', cx);
  const before = JSON.stringify(cx.CONSOLE);
  let html;
  if (c.where === 'tools') { cx.PHYS.op = 'verify'; cx.PHYS.result = { event: 'result', result: { verified: c.verified, delivery: c.delivery, why: c.why } }; html = cx.physOutcome(); }
  else { cx.WZ.task = { op: 'install', plan: 'p', result: { event: 'result', result: { result: 'installed', delivery: c.delivery } },
    verify: { event: 'result', result: c.verified ? { verified: true } : { verified: false, why: c.why } } }; html = cx.wzTaskHtml(); }
  out.push({ name: c.name, html, startup_unchanged: JSON.stringify(cx.CONSOLE) === before });
}
console.log(JSON.stringify(out));
"""

STARTUPS = {   # what the person chose on the startup page (CONSOLE.addons)
    "Original Menu kept": {"mod": True, "nucleus": "none", "start": "native", "auto": "menu"},
    "CCS HOME started directly": {"mod": True, "nucleus": "direct", "start": "ccs-home", "auto": "menu"},
    "the startup chooser": {"mod": True, "nucleus": "chooser", "start": "native", "auto": "last"},
}


def main():
    src = sys.argv[sys.argv.index("--source") + 1] if "--source" in sys.argv else os.path.join(HERE, "studio", "install.js")
    games, not_planned = L10N.T("studio.studio_install.verified_games"), L10N.T("studio.studio_install.not_as_planned")
    keys = ["studio.studio_install." + k for k in ("verified_games", "not_as_planned", "task_details_button", "kept_changed")]
    keys += [k for k in L10N.load() if k.startswith("studio.studio_install.phys_") or k.startswith("studio.studio_install.wz_res_")]
    en = {k: L10N.T(k) for k in keys}
    if "studio.studio_install.verified_home" in L10N.load(): en["studio.studio_install.verified_home"] = L10N.T("studio.studio_install.verified_home")
    cases = []
    for where in ("install", "tools"):
        for sname, a in STARTUPS.items():
            for delivery in ("home", "games"):
                cases.append({"name": f"{where}: {delivery} delivered and checked, {sname}", "where": where, "delivery": delivery, "addons": a, "verified": True})
        cases.append({"name": f"{where}: HOME check failed, Original Menu kept", "where": where, "delivery": "home", "addons": STARTUPS["Original Menu kept"],
                      "verified": False, "why": "1 file differs from the plan"})
    r = subprocess.run(["node", "-e", JS, src, json.dumps(cases), json.dumps(en)], capture_output=True, text=True, encoding="utf-8")
    if r.returncode: print(r.stderr); print("RESULT: FAIL (the page's functions did not run)"); return 1
    got = {g["name"]: g for g in json.loads(r.stdout)}
    checks = []
    def ok(name, cond, detail=""): checks.append((name, cond)); print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + detail[:300]))
    for c in cases:
        g = got[c["name"]]; h = g["html"]
        ok(c["name"] + ": the startup choice is left as chosen", g["startup_unchanged"])
        if c["verified"]:
            ok(c["name"] + ": says the console has this plan's games", games in h and "msg ok" in h, h)
            ok(c["name"] + ": claims no startup change", "starts this plan" not in h and "HOME, every file" not in h, h)
        else:
            ok(c["name"] + ": shows Not as planned with the reason", not_planned in h and c["why"] in h and games not in h, h)
            ok(c["name"] + ": shown as a failure", ("msg bad" in h) if c["where"] == "install" else ("msg ok" not in h), h)
    ok("no message claims the HOME starts at power-on after a check", "studio.studio_install.verified_home" not in L10N.load())
    bad = [n for n, v in checks if not v]
    print("RESULT:", "PASS" if not bad else "FAIL", f"({len(checks) - len(bad)}/{len(checks)})"); return 0 if not bad else 1


if __name__ == "__main__": sys.exit(main())
