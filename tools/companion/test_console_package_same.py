r"""An unchanged collection prepared again is the same console package, and a console that already has it is sent nothing: built offline
on this computer from the product's own catalog with stand-in game files (no ROM of anyone's, no console; the console is the disposable
folder of console_engine.ccs_install.FakeConsole). The package is built the way the app does it (native_home.package.build, then
ccs_backend.console_package_stage), installed, prepared again and installed again; what the stand-in console is asked and sent is counted.
  again      the same collection and options prepared again: the staged package stays the one before (its manifest byte for byte), the
             plan is the same plan, and the update writes nothing and reports no change after comparing every file on the console
  before     the same package built a second time on its own differs from the first only in the time in its manifest, and a plan made
             from that copy sends every file again (what happened before the staged package was kept)
  changed    one more game, a starting theme chosen (a new request each time, by design) and an earlier staged package that no longer
             checks out are each a new package: staged in place of the earlier one and installed as a whole new copy
  python test_console_package_same.py <built site folder> --sim-build <folder holding arm-musl-device> --fonts <player fonts folder>
         [--out results.json] [--backend-from <folder>]
--backend-from: a folder whose ccs_backend.py is used in place of this one (an earlier version's, to see what it did).      Exit 0 = PASS."""
from __future__ import annotations
import argparse, hashlib, json, os, shutil, sys, tempfile, time
HERE = os.path.dirname(os.path.abspath(__file__))

def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    ap = argparse.ArgumentParser(); ap.add_argument("site"); ap.add_argument("--sim-build", required=True); ap.add_argument("--fonts", required=True); ap.add_argument("--games", type=int, default=12); ap.add_argument("--out", default=""); ap.add_argument("--backend-from", default=""); a = ap.parse_args()
    work = tempfile.mkdtemp(prefix="ccs-pkg-same-"); res = []; seen = {}
    os.environ.update({"CCS_STUDIO_SITE": os.path.abspath(a.site), "CCS_STUDIO_DATA": os.path.join(work, "data"), "CCS_NATIVE_HOME_ROOT": os.path.join(work, "native-home"),
                       "CCS_SIM_BUILD_WIN": os.path.abspath(a.sim_build), "CCS_PLAYER_FONTS": os.path.abspath(a.fonts), "CCS_WORKBENCH_SETTINGS": os.path.join(work, "workbench-settings.json")})
    os.makedirs(os.environ["CCS_STUDIO_DATA"])
    for p in (HERE, os.path.join(HERE, "..", "rom-pipeline")): sys.path.insert(0, os.path.normpath(p))
    def ok(n, c, d=""): res.append((n, bool(c))); print(("PASS " if c else "FAIL ") + n + (f"  ({str(d)[:400]})" if d and not c else ""), flush=True)
    try:
        import console_test_guard   # noqa: F401  (first: no console is reached from a test)
        if a.backend_from:   # an earlier version's backend, run as if it were in this folder (the other modules import it by name)
            import types
            src = os.path.join(os.path.abspath(a.backend_from), "ccs_backend.py"); NC = types.ModuleType("ccs_backend"); NC.__file__ = os.path.join(HERE, "ccs_backend.py")
            sys.modules["ccs_backend"] = NC; exec(compile(open(src, encoding="utf-8").read(), src, "exec"), NC.__dict__)
        else: import ccs_backend as NC; src = NC.__file__
        print("     backend: " + ("an earlier version's, " + src if a.backend_from else "this version's"), flush=True); seen["backend"] = "earlier" if a.backend_from else "this"
        import test_native_home_package as NT, test_ccs_install as TI
        from native_home import package as nhp, console_package as cpk
        from console_engine import ccs_install as CI
        roms = os.path.join(work, "roms"); os.makedirs(roms)
        def resolver(vid, title, ctx):   # a stand-in game file for every game: an iNES header and bytes made from the game's ID (no ROM of anyone's)
            p = os.path.join(roms, vid + ".nes")
            if not os.path.isfile(p):
                b = bytes([0x4E, 0x45, 0x53, 0x1A, 2, 1, 0, 0]) + bytes(8) + hashlib.sha256(("stand-in game file " + vid).encode()).digest() * (40960 // 32)
                with open(p, "wb") as f: f.write(b)
            b = open(p, "rb").read()
            return {"playable": True, "rom": p, "header_hex": b[:16].hex(), "content_sha256": cpk.content_sha256(b)}
        cpk.default_rom_resolver = resolver
        ids = NT.factory_ids()[:max(2, a.games - 2)] + NT.added_ids(2); more = [i for i in NT.added_ids(6) if i not in ids][:1]
        cur = os.path.join(nhp.package_root(), "console", "current", "mod")
        def prepare(sel, **home_more):   # as the app prepares a collection for a console: the HOME package, then the console package staged from it
            man, home = NT.studio_config(sel, theme="featured-shelf", name="Stand-in collection"); home.update(home_more)
            r = nhp.build(man, home, progress=lambda *x: None)
            if not r.get("ok"): raise RuntimeError(f"HOME package: {r.get('error') or r.get('problems')}")
            c = NC.console_package_stage(man, home, r["package_dir"])
            if not c.get("ok"): raise RuntimeError(f"console package: {c.get('error')}")
            return man, home, r["package_dir"], c
        def manifest(): return open(os.path.join(cur, "MANIFEST.json"), "rb").read()

        class Counted(CI.FakeConsole):
            """the stand-in console with what it is asked counted: each request once (what a request does inside is not counted again),
            and the bytes of every file put"""
            def __init__(self, root):
                super().__init__(root); object.__setattr__(self, "_n", {"requests": 0, "depth": 0, "put_files": 0, "put_bytes": 0, "by": {}})
            def __getattribute__(self, name):
                v = object.__getattribute__(self, name)
                if name.startswith("_") or not callable(v) or name in ("p", "link", "close"): return v
                n = object.__getattribute__(self, "_n")
                def call(*x, **k):
                    if n["depth"] == 0:
                        n["requests"] += 1; n["by"][name] = n["by"].get(name, 0) + 1
                        if name == "put": n["put_files"] += 1; n["put_bytes"] += len(x[1]) if len(x) > 1 and x[1] is not None else os.path.getsize(k.get("source") or x[3])
                    n["depth"] += 1
                    try: return v(*x, **k)
                    finally: n["depth"] -= 1
                return call
        root = os.path.join(work, "console"); CI.make_stand_in(root, "hakchi-ready"); jn = [0]
        def install(plan, pkg, label):
            c = Counted(root); jn[0] += 1; t0 = time.perf_counter()
            r = CI.Installer(c, plan, pkg, os.path.join(work, f"journal-{jn[0]}.jsonl")).run(); n = object.__getattribute__(c, "_n")
            seen[label] = {"result": r.get("result"), "ok": r.get("ok"), "requests": n["requests"], "files_sent": n["put_files"], "bytes_sent": n["put_bytes"], "plan_files": len(plan["files"]),
                           "plan_bytes": plan["bytes"], "seconds_stand_in": round(time.perf_counter() - t0, 2), "requests_by_kind": dict(sorted(n["by"].items()))}
            print(f"     {label}: {r.get('result')}; {n['put_files']} of {len(plan['files'])} files sent, {n['put_bytes']:,} of {plan['bytes']:,} bytes; {n['requests']} requests", flush=True)
            return r, n, c

        # the collection, prepared and installed for the first time
        man, home, pack, c1 = prepare(ids); m1 = manifest(); plan1 = CI.build_plan(cur)
        r, n, _ = install(plan1, cur, "first installation")
        ok("first: the package is installed, every file sent once", r.get("ok") and r.get("result") == "installed" and n["put_bytes"] >= plan1["bytes"], (r, n))

        # before: the same package built again on its own differs only in its build time, and its plan sends everything again
        time.sleep(1.2); alone = os.path.join(work, "built-again")
        b = cpk.build_console(man, home, alone, layout="mod", pack_dir=pack, label="Stand-in collection")
        ja, jb = json.loads(m1), json.loads(open(os.path.join(alone, "MANIFEST.json"), "rb").read())
        differ = sorted(k for k in set(ja) | set(jb) if ja.get(k) != jb.get(k))
        ok("before: a second build of the same collection differs from the first only in the time in its manifest", b.get("ok") and differ == ["created_utc"] and ja["files"] == jb["files"], differ)
        plan_alone = CI.build_plan(alone)
        ok("before: that copy's plan is another plan (its manifest's SHA-256 and version differ)", plan_alone["manifest_sha256"] != plan1["manifest_sha256"] and plan_alone["version"] != plan1["version"])
        fork = os.path.join(work, "console-before"); shutil.copytree(root, fork); keep = root; root = fork
        r, n, _ = install(plan_alone, alone, "before: unchanged collection, package built again"); root = keep
        ok("before: a plan from that copy sends every file again", r.get("ok") and r.get("result") == "installed" and n["put_bytes"] >= plan_alone["bytes"] and n["put_files"] >= len(plan_alone["files"]), (r.get("result"), n["put_bytes"], plan_alone["bytes"]))

        # again: prepared the app's way, the staged package stays the one before, and the console is sent nothing
        man2, home2, pack2, c2 = prepare(ids); m2 = manifest(); plan2 = CI.build_plan(cur)
        ok("again: the staged package is the one before, byte for byte in its manifest", m2 == m1 and c2 == c1, (c1, c2))
        ok("again: no staging or previous folder is left beside it", sorted(os.listdir(os.path.dirname(os.path.dirname(cur)))) == ["current"], os.listdir(os.path.dirname(os.path.dirname(cur))))
        ok("again: the plan is the same plan", plan2 == plan1 and plan2["hash"] == plan1["hash"])
        before = TI.tree(root); r, n, c = install(plan2, cur, "now: unchanged collection, prepared again")
        ok("again: the update writes nothing and reports no change", r.get("result") == "no-change" and c.writes == [] and n["put_bytes"] == 0 and TI.changes(before, TI.tree(root)) == [], (r, c.writes[:3]))
        ok("again: every file of the copy on the console was read and compared first", n["by"].get("sha256", 0) >= len(plan2["files"]), n["by"])

        # changed: one more game is a new package, staged in place of the earlier one and installed as a whole new copy
        man3, home3, pack3, c3 = prepare(ids + more); m3 = manifest(); plan3 = CI.build_plan(cur)
        f1 = {f["path"]: f["sha256"] for f in plan1["files"]}; same = [f for f in plan3["files"] if f1.get(f["path"]) == f["sha256"]]; new = [f for f in plan3["files"] if f1.get(f["path"]) != f["sha256"]]
        ok("changed: one more game is another package and another plan", m3 != m1 and plan3["hash"] != plan1["hash"] and c3["games"] == c1["games"] + 1, (c1.get("games"), c3.get("games")))
        r, n, _ = install(plan3, cur, "one game added")
        ok("changed: it is installed as a whole new copy (every file sent)", r.get("ok") and r.get("result") == "installed" and n["put_bytes"] >= plan3["bytes"] and n["put_files"] >= len(plan3["files"]), (r.get("result"), n["put_bytes"], plan3["bytes"]))
        seen["one game added"].update({"files_unchanged_from_the_copy_before": len(same), "bytes_unchanged_from_the_copy_before": sum(f["size"] for f in same),
                                       "files_new_or_changed": len(new), "bytes_new_or_changed": sum(f["size"] for f in new)})
        print(f"     of that, unchanged from the copy before: {len(same)} files, {sum(f['size'] for f in same):,} bytes; new or changed: {len(new)} files, {sum(f['size'] for f in new):,} bytes", flush=True)

        # changed: a starting theme chosen asks the console once to open in it; each preparation is a new request, so a new package
        prepare(ids + more, apply_theme=True); t1 = manifest(); time.sleep(1.2); prepare(ids + more, apply_theme=True); t2 = manifest()
        ok("changed: a chosen starting theme is a new request each time it is prepared (another package, never kept)", t1 != m3 and t2 != t1 and json.loads(t1)["files"] != json.loads(t2)["files"])

        # changed: an earlier staged package that no longer checks out is never kept
        prepare(ids + more); k1 = manifest(); victim = os.path.join(cur, "config", "controller-map.txt")
        with open(victim, "ab") as f: f.write(b"# changed on this computer\n")
        ok("damaged: the earlier staged package no longer checks out", not cpk.verify(cur, notices=True)["ok"])
        time.sleep(1.2); prepare(ids + more); k2 = manifest()
        ok("damaged: it is replaced by the new package, which checks out", k2 != k1 and cpk.verify(cur, notices=True)["ok"] and json.loads(k2)["files"] == json.loads(k1)["files"])
    except Exception as e:   # noqa: BLE001
        import traceback; traceback.print_exc(); ok(f"the run completed ({type(e).__name__})", False, e)
    finally:
        if a.out: open(a.out, "w", encoding="utf-8").write(json.dumps({"checks": res, "observed": seen}, indent=1, default=str))
        shutil.rmtree(work, ignore_errors=True)
    bad = [n for n, c in res if not c]; print(f"{len(res) - len(bad)}/{len(res)} checks passed" + (f"; FAILED: {bad}" if bad else "")); return 1 if bad or not res else 0

if __name__ == "__main__": sys.exit(main())
