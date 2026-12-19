"""The console's storage as Install on Console's review chart measures it (console_engine/console_storage.py), read from the stand-in console
(ccs_install.FakeConsole, its console.json "space"): every bar's parts add up to its total, the built-in total is the whole storage device
the console lists (never the data part alone or a backup's size), the folders are divided without counting a part twice, a second view of a
drive or of the data storage never adds to a total, a drive the console lists but has not mounted is "not readable", and a read that fails
is never shown as figures. Synthetic stand-ins only; no console, no device.
    python test_console_storage.py"""
from __future__ import annotations
import json, os, shutil, sys, tempfile, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from console_engine import ccs_install as CI, console_storage as CS   # noqa: E402

KB = 1024
USB = [{"name": "sda1", "mount": "/media", "total_kb": 7_800_000, "used_kb": 1_200_000, "hakchi_kb": 900_000, "views": ["/mnt/usb"], "overhead_kb": 4_096, "reserved_kb": 0},
       {"name": "sdb1", "size_kb": 31_000_000, "unmounted": True}]


class Storage(unittest.TestCase):
    def setUp(self): self.t = tempfile.mkdtemp(prefix="ccs-storage-")
    def tearDown(self): shutil.rmtree(self.t, ignore_errors=True)

    def console(self, profile="hakchi-ready", faults=None, **space):
        root = os.path.join(self.t, profile + str(len(os.listdir(self.t)))); CI.make_stand_in(root, profile)
        p = os.path.join(root, "console.json")
        with open(p, encoding="utf-8") as f: j = json.load(f)
        if space: j["space"] = space
        with open(p, "w", encoding="utf-8") as f: json.dump(j, f)
        return CI.FakeConsole(root, faults)

    def sums(self, bar):
        self.assertEqual(sum(s["bytes"] for s in bar["segments"]), bar["total"], bar)
        self.assertTrue(all(s["bytes"] >= 0 for s in bar["segments"]), bar)

    def test_10_stock_internal_breakdown_with_a_usb_drive(self):
        c = self.console(usb=USB, use_kb={"/var/lib/ccs/home": 41_000, "/var/lib/hakchi/games/nes-usa/x": 12_000})
        r = CS.report(c); b = r["builtin"]
        self.assertEqual(r["schema"], CS.SCHEMA); self.assertTrue(r["ok"] and b["ok"] and b["breakdown"] and not b["listed"], b)
        self.sums(b)
        lay = c.storage_layout(); whole = CS.parse_partitions(lay["partitions"])["nand"]
        self.assertEqual(b["total"], whole * KB)   # the whole storage device as the console lists it
        seg = {s["key"]: s["bytes"] for s in b["segments"]}
        self.assertEqual(list(seg), ["system", "games", "addons", "ccs", "other", "overhead", "reserved", "free"])
        self.assertEqual(seg["free"], c.free_bytes("/var/lib") // KB * KB)
        self.assertEqual(seg["system"], sum(k for n, k in CI.FakeConsole.NES_PARTS if n != "nandc") * KB)   # Nintendo's parts outside the data storage
        self.assertGreaterEqual(seg["ccs"], 41_000 * KB); self.assertGreaterEqual(seg["games"], 12_000 * KB)
        self.assertEqual(len(r["drives"]), 2, r["drives"])
        d0, d1 = r["drives"]
        self.sums(d0); self.assertTrue(d0["breakdown"]); self.assertEqual(d0["total"], (7_800_000 + 4_096) * KB)   # one bar however many places it is mounted
        k0 = {s["key"]: s["bytes"] for s in d0["segments"]}
        self.assertEqual((k0["drive_hakchi"], k0["drive_other"], k0["free"]), (900_000 * KB, 300_000 * KB, 6_600_000 * KB))
        self.assertEqual((d0["kind"], d0["fs"], d0["fs_bytes"], d0["disk"]), ("usb", "vfat", d0["fs_bytes"], 1)); self.assertGreater(d0["fs_bytes"], 0)
        self.assertEqual(d1, {"unreadable": True, "total": 31_000_000 * KB, "kind": "usb", "disk": 2})   # another drive: its own number
        txt = json.dumps(r)
        self.assertNotIn(c.info["hwid"], txt); self.assertNotIn("sda1", txt); self.assertNotIn("/media", txt)   # no identifier or place names

    def test_20_another_view_of_the_data_storage_is_one_in_use_figure(self):
        b = CS.report(self.console(bind="/var/lib/hakchi/rootfs/data"))["builtin"]
        self.assertTrue(b["ok"] and not b["breakdown"], b); self.sums(b)
        self.assertEqual([s["key"] for s in b["segments"]], ["system", "inuse", "overhead", "reserved", "free"])

    def test_30_listed_parts_only_and_a_folder_that_could_not_be_measured(self):
        b = CS.report(self.console(whole=False))["builtin"]
        self.assertTrue(b["ok"] and b["listed"], b); self.sums(b)
        b = CS.report(self.console(faults={"storage_use": True}))["builtin"]
        self.assertTrue(b["ok"] and not b["breakdown"], b); self.sums(b)   # the use as one figure, never a guessed division

    def test_40_layout_unread_is_never_figures(self):
        with self.assertRaises(Exception): CS.report(self.console(faults={"storage_layout": True}))

    def test_50_super_nes_classic_stand_in(self):   # its "storage" names its hakchi layout, not these figures
        r = CS.report(self.console("snes-usa")); self.assertTrue(r["ok"], r); self.sums(r["builtin"]); self.assertEqual(r["drives"], [])

    # ---- layouts written out as the console answers them (partitions, mounts, df -k), as hakchi can arrange the storage ----
    NAND = ["major minor  #blocks  name", "", "  93 0 524288 nand", "  93 1 65536 nanda", "  93 3 458752 nandc"]
    DF_HEAD = "Filesystem           1K-blocks      Used Available Use% Mounted on"

    class Lines:
        """a console that answers with fixed lines (and counts the folder measurements it was asked for)"""
        def __init__(self, parts, mounts, df, use=None): self.lay = {"partitions": parts, "mounts": mounts, "df": df}; self.use = use or {}; self.asked = []
        def storage_layout(self): return self.lay
        def storage_use(self, roots): self.asked += list(roots); return {r: self.use.get(r, ["-"]) for r in roots}

    def test_60_a_usb_drive_holding_the_console_data_folder_is_a_drive_never_the_built_in_storage(self):
        c = self.Lines(self.NAND + ["   8 0 8388608 sda", "   8 1 8387584 sda1"],
                       ["/dev/sda1 /var/lib ext4 rw 0 0", "/dev/sda1 /media ext4 rw 0 0", "/dev/nandc /var/lib-nand ext4 rw 0 0"],
                       [self.DF_HEAD, "/dev/sda1 8380000 1000000 7000000 12% /var/lib", "/dev/sda1 8380000 1000000 7000000 12% /media",
                        "/dev/nandc 440000 50000 380000 12% /var/lib-nand"],
                       use={"/var/lib/hakchi": ["600000\t/var/lib/hakchi"]})
        r = CS.report(c); b = r["builtin"]
        self.assertTrue(r["ok"] and b["ok"] and b["measured"] and not b["breakdown"], b); self.sums(b)
        self.assertEqual(b["total"], 524288 * KB)   # the built-in NAND, measured on its own file system wherever it is mounted
        seg = {s["key"]: s["bytes"] for s in b["segments"]}
        self.assertEqual((seg["system"], seg["inuse"], seg["free"]), (65536 * KB, 50000 * KB, 380000 * KB))
        self.assertEqual(len(r["drives"]), 1, r["drives"]); d = r["drives"][0]; self.sums(d)
        self.assertEqual(d["total"], 8387584 * KB)   # one bar for the drive, though it is mounted twice
        self.assertNotIn("/var/lib/clover", c.asked)   # the data folder is not on the built-in storage: its folders are not measured as if they were

    def test_70_a_usb_drive_used_whole_without_partitions_gets_its_own_bar(self):
        c = self.Lines(self.NAND + ["   8 0 8388608 sda"], ["/dev/nandc /var/lib ext4 rw 0 0", "/dev/sda /media vfat rw 0 0"],
                       [self.DF_HEAD, "/dev/nandc 440000 50000 380000 12% /var/lib", "/dev/sda 8380000 1000000 7000000 12% /media"])
        r = CS.report(c)
        self.assertEqual(r["builtin"]["total"], 524288 * KB); self.sums(r["builtin"])
        self.assertEqual(len(r["drives"]), 1, r["drives"]); d = r["drives"][0]
        self.assertNotIn("unreadable", d); self.sums(d); self.assertEqual(d["total"], 8388608 * KB)

    def test_80_a_data_part_that_is_not_mounted_keeps_its_size_as_not_measured(self):
        c = self.Lines(self.NAND, ["/dev/sda1 /var/lib ext4 rw 0 0"], [self.DF_HEAD, "/dev/sda1 8380000 1000000 7000000 12% /var/lib"])
        b = CS.report(c)["builtin"]; self.sums(b)
        self.assertTrue(b["ok"] and b["measured"] is False and b["breakdown"] is False, b)
        self.assertEqual([s["key"] for s in b["segments"]], ["system", "unmeasured", "overhead"])
        self.assertEqual({s["key"]: s["bytes"] for s in b["segments"]}["unmeasured"], 458752 * KB)   # its size, never a guessed use

    def test_90_the_layout_alone_tells_a_drive_attached_or_removed_without_measuring_folders(self):
        base = ["/dev/nandc /var/lib ext4 rw 0 0"]; df = [self.DF_HEAD, "/dev/nandc 440000 50000 380000 12% /var/lib"]
        a = self.Lines(self.NAND, base, df)
        one = CS.report(a, layout=True)
        self.assertEqual(set(one), {"schema", "ok", "sig"}); self.assertEqual(a.asked, [])   # identity only: no folder measured
        self.assertEqual(one["sig"], CS.report(self.Lines(self.NAND, base, [self.DF_HEAD, "/dev/nandc 440000 90000 340000 21% /var/lib"]), layout=True)["sig"])   # use is not identity
        self.assertEqual(one["sig"], CS.report(a)["sig"])   # the full read names the same identity
        plus = CS.report(self.Lines(self.NAND + ["   8 0 8388608 sda", "   8 1 8387584 sda1"], base + ["/dev/sda1 /media vfat rw 0 0"],
                                    df + ["/dev/sda1 8380000 1000000 7000000 12% /media"]), layout=True)
        self.assertNotEqual(one["sig"], plus["sig"])   # attached
        listed = CS.report(self.Lines(self.NAND + ["   8 0 8388608 sda", "   8 1 8387584 sda1"], base, df), layout=True)
        self.assertNotEqual(plus["sig"], listed["sig"]); self.assertNotEqual(one["sig"], listed["sig"])   # unmounted, then removed
        self.assertNotIn("sda", json.dumps(plus))


if __name__ == "__main__":
    unittest.main(verbosity=2)
