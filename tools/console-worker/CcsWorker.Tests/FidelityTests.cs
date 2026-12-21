// Classic Cart Studio console transport worker tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The operations' real shell text run by the console's own stock BusyBox 1.24.1 (and hakchi's own pack_install/pack_uninstall with
// hakchi's BusyBox 1.29 and rsync), all under qemu-arm in one disposable WSL folder. QEMU is not a console: this shows what the
// console's tools do with the text, not the console's storage, timing or transport.
using CcsWorker.Ops;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CcsWorker.Tests
{
    static class FidelityTests
    {
        static BusyboxShell shell; static string skip;
        internal static BusyboxShell Sh()
        {
            if (skip != null) throw new SkipException(skip);
            if (shell == null) { try { shell = BusyboxShell.Create(); } catch (SkipException e) { skip = e.Message; throw; } }
            return shell;
        }
        static ConsoleOps Ops() => new ConsoleOps(Sh(), null);
        static Dictionary<string, object> A(params object[] kv) { var d = new Dictionary<string, object>(); for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1]; return d; }
        static Dictionary<string, object> PutB(ConsoleOps o, string path, byte[] data, string mode = "0644") => o.Put(A("path", path, "b64", Convert.ToBase64String(data), "mode", mode, "sha256", ConsoleOps.Sha(data)));
        static string Raw(string text) { var r = Sh().Raw(text); return r.Item2.Trim(); }
        const string Sentinel = "OWNER FILE: NEVER CHANGE\n";

        public static void Register()
        {
            T.Add("fidelity", "folders, a 300 KB put with its hash read back, stat, sha256 and read on BusyBox 1.24.1", () =>
            {
                var o = Ops(); o.Mkdir("/var/lib/ccs"); o.Mkdir("/var/lib/ccs/pkg");
                var data = new byte[300 * 1000]; new Random(7).NextBytes(data);
                var r = PutB(o, "/var/lib/ccs/pkg/blob", data, "0755");
                T.Eq(true, (bool)r["match"], "readback matches"); T.Eq(ConsoleOps.Sha(data), r["sha256"] as string, "hash");
                var st = o.Stat("/var/lib/ccs/pkg/blob"); T.Eq("file", st["type"] as string, "stat type"); T.Eq((long)data.Length, (long)st["size"], "stat size");
                T.Eq("755", Raw("stat -c %a $SIM/var/lib/ccs/pkg/blob 2>/dev/null || ls -l $SIM/var/lib/ccs/pkg/blob | cut -c1-10").Replace("-rwxr-xr-x", "755"), "mode 0755");
                var hs = (Dictionary<string, object>)o.Sha256(new List<object> { "/var/lib/ccs/pkg/blob", "/var/lib/ccs/pkg/none", "/var/lib/ccs/pkg" })["hashes"];
                T.Eq(ConsoleOps.Sha(data), hs["/var/lib/ccs/pkg/blob"] as string, "sha256"); T.True(hs["/var/lib/ccs/pkg/none"] == null && hs["/var/lib/ccs/pkg"] == null, "absent and folder: null");
                var small = Encoding.UTF8.GetBytes("{\"schema\":\"x\"}\n"); PutB(o, "/var/lib/ccs/small.json", small);
                T.Eq("{\"schema\":\"x\"}\n", Encoding.UTF8.GetString(Convert.FromBase64String((string)o.Read("/var/lib/ccs/small.json", 1000)["b64"])), "read");
                T.Eq("too-large", T.Code(() => o.Read("/var/lib/ccs/pkg/blob", 1000), "too large"), "read bound");
                var df = o.Df("/var/lib"); T.True((long)df["free_bytes"] > 0 && (long)df["total_bytes"] >= (long)df["free_bytes"], "df figures");
            });

            T.Add("fidelity", "put never writes through what is already there: a file, a link to an owner file, a dangling link, a linked folder", () =>
            {
                var o = Ops();
                Raw("mkdir -p $SIM/owner $SIM/outdir; printf '" + Sentinel.TrimEnd('\n') + "\\n' > $SIM/owner/keep.txt; printf 'existing\\n' > $SIM/var/lib/ccs/existing; ln -s $SIM/owner/keep.txt $SIM/var/lib/ccs/link; ln -s $SIM/owner/new.txt $SIM/var/lib/ccs/dangling; ln -s $SIM/outdir $SIM/var/lib/ccs/linkdir");
                var data = Encoding.UTF8.GetBytes("CCS BYTES\n");
                T.Eq("exists", T.Code(() => PutB(o, "/var/lib/ccs/existing", data), "existing"), "onto a file");
                T.Eq("existing", Raw("cat $SIM/var/lib/ccs/existing"), "the file is unchanged");
                T.Eq("exists", T.Code(() => PutB(o, "/var/lib/ccs/link", data), "link"), "onto a link");
                T.Eq(Sentinel.TrimEnd('\n'), Raw("cat $SIM/owner/keep.txt"), "the link's target is unchanged");
                T.Eq("exists", T.Code(() => PutB(o, "/var/lib/ccs/dangling", data), "dangling"), "onto a dangling link");
                T.Eq("absent", Raw("[ -e $SIM/owner/new.txt ] && echo present || echo absent"), "nothing created at the dangling link's target");
                T.Eq("parent-not-folder", T.Code(() => PutB(o, "/var/lib/ccs/linkdir/f", data), "linked folder"), "into a linked folder");
                T.Eq("", Raw("ls -A $SIM/outdir"), "the linked folder's target is still empty");
                T.Eq("exists", T.Code(() => o.Mkdir("/var/lib/ccs/link"), "mkdir onto a link"), "mkdir onto a link");
            });

            T.Add("fidelity", "pointer: created, replaced in place, refused when current is a link to a folder or a dangling link", () =>
            {
                var o = Ops(); o.Mkdir("/var/lib/ccs/pkg/0123456789abcdef.00000001"); o.Mkdir("/var/lib/ccs/pkg/fedcba9876543210.00000002");
                T.Eq("0123456789abcdef.00000001", o.Pointer("/var/lib/ccs/pkg/current", "0123456789abcdef.00000001")["value"] as string, "created");
                T.Eq("fedcba9876543210.00000002", o.Pointer("/var/lib/ccs/pkg/current", "fedcba9876543210.00000002")["value"] as string, "replaced");
                T.Eq("file", o.Stat("/var/lib/ccs/pkg/current")["type"] as string, "still a regular file");
                T.True(!Raw("ls -A $SIM/var/lib/ccs/pkg").Contains(".new"), "no temporary file left");
                Raw("mkdir -p $SIM/var/lib/ccs/pkg2/v1; ln -s v1 $SIM/var/lib/ccs/pkg2/current; ln -s $SIM/nowhere $SIM/var/lib/ccs/pkg2/dangling");
                T.Eq("not-a-pointer", T.Code(() => o.Pointer("/var/lib/ccs/pkg2/current", "0123456789abcdef.00000001"), "link to a folder"), "a link to a folder");
                T.Eq("", Raw("ls -A $SIM/var/lib/ccs/pkg2/v1"), "nothing was moved into the linked folder");
                T.Eq("v1", Raw("readlink $SIM/var/lib/ccs/pkg2/current"), "the link is unchanged");
                T.Eq("not-a-pointer", T.Code(() => o.Pointer("/var/lib/ccs/pkg2/dangling", "0123456789abcdef.00000001"), "dangling"), "a dangling link");
                T.Eq("absent", Raw("[ -e $SIM/nowhere ] && echo present || echo absent"), "the dangling link's target was not created");
                // the reason for the pointer design: this BusyBox has no "mv -T", and a plain mv onto a link to a folder moves INTO the folder
                T.True(Raw("cd $SIM/var/lib/ccs/pkg2; ln -s v1 cur; ln -s v1 cur.new; mv -T cur.new cur 2>&1; echo rc=$?").Contains("rc=1"), "BusyBox 1.24.1 mv has no -T");
                T.Eq("cur.new", Raw("cd $SIM/var/lib/ccs/pkg2; mv -f cur.new cur; ls -A v1"), "and mv -f onto a link to a folder moves into the folder");
            });

            T.Add("fidelity", "rename refuses an existing target; remove keeps a file whose hash differs and never follows a link", () =>
            {
                var o = Ops(); var a = Encoding.UTF8.GetBytes("A\n"); var b = Encoding.UTF8.GetBytes("B\n");
                PutB(o, "/var/lib/ccs/ra", a); PutB(o, "/var/lib/ccs/rb", b);
                T.Eq("exists", T.Code(() => o.Rename("/var/lib/ccs/ra", "/var/lib/ccs/rb"), "onto existing"), "rename onto an existing file");
                T.Eq("A|B", Raw("cat $SIM/var/lib/ccs/ra") + "|" + Raw("cat $SIM/var/lib/ccs/rb"), "both unchanged");
                o.Mkdir("/var/lib/ccs/pkg/0123456789abcdef.00000003.staging"); PutB(o, "/var/lib/ccs/pkg/0123456789abcdef.00000003.staging/f", a);
                o.Rename("/var/lib/ccs/pkg/0123456789abcdef.00000003.staging", "/var/lib/ccs/pkg/0123456789abcdef.00000003");
                T.Eq("dir", o.Stat("/var/lib/ccs/pkg/0123456789abcdef.00000003")["type"] as string, "a staged folder renamed into place");
                T.Eq("exists", T.Code(() => o.Rename("/var/lib/ccs/ra", "/var/lib/ccs/pkg/0123456789abcdef.00000003"), "onto a folder"), "rename onto a folder");
                T.Eq("A", Raw("cat $SIM/var/lib/ccs/ra"), "not moved into the folder");
                var x = o.Remove("/var/lib/ccs/ra", ConsoleOps.Sha(b)); T.Eq(false, (bool)x["removed"], "wrong hash"); T.Eq("hash-differs", x["reason"] as string, "reason");
                T.Eq("A", Raw("cat $SIM/var/lib/ccs/ra"), "kept");
                x = o.Remove("/var/lib/ccs/ra", ConsoleOps.Sha(a)); T.Eq(true, (bool)x["removed"], "right hash"); T.Eq("none", o.Stat("/var/lib/ccs/ra")["type"] as string, "removed");
                x = o.Remove("/var/lib/ccs/link", ConsoleOps.Sha(Encoding.UTF8.GetBytes(Sentinel))); T.Eq("link", x["reason"] as string, "a link is not removed");
                T.Eq(Sentinel.TrimEnd('\n'), Raw("cat $SIM/owner/keep.txt"), "its target is kept");
                T.Eq("absent", o.Remove("/var/lib/ccs/never", ConsoleOps.Sha(a))["reason"] as string, "absent");
                T.Eq("not-empty", T.Code(() => o.Rmdir("/var/lib/ccs/pkg/0123456789abcdef.00000003"), "not empty"), "rmdir of a folder with a file");
                o.Remove("/var/lib/ccs/pkg/0123456789abcdef.00000003/f", ConsoleOps.Sha(a)); o.Rmdir("/var/lib/ccs/pkg/0123456789abcdef.00000003");
                T.Eq("none", o.Stat("/var/lib/ccs/pkg/0123456789abcdef.00000003")["type"] as string, "empty folder removed");
                T.Eq("not-a-folder", T.Code(() => o.Rmdir("/var/lib/ccs/linkdir"), "linked folder"), "rmdir of a link");
            });

            T.Add("fidelity", "stat and list see links as links; list shows hidden names", () =>
            {
                var o = Ops(); var st = o.Stat("/var/lib/ccs/link"); T.Eq("link", st["type"] as string, "link"); T.True(((string)st["target"]).EndsWith("/owner/keep.txt"), "target");
                Raw("printf x > $SIM/var/lib/ccs/.hidden");
                var names = ((List<object>)o.List("/var/lib/ccs")["names"]).Cast<string>().ToList();
                T.True(names.Contains(".hidden") && names.Contains("link") && names.Contains("linkdir") && !names.Contains(".") && !names.Contains(".."), "names: " + string.Join(",", names));
                T.Eq("not-a-folder", T.Code(() => o.List("/var/lib/ccs/linkdir"), "linked folder"), "a linked folder is not listed");
                T.Eq(false, (bool)o.List("/var/lib/ccs/nothing-here")["exists"], "absent");
            });

            T.Add("fidelity", "hakchi's own pack_install and pack_uninstall of CCS Mod's pinned package: its own checks and records, its files in hakchi's overlay, then its own removal; the stock start script never written", () =>
            {
                // the real package (tools/console-nucleus/build_packages.py --out DIR; CCS_METHOD_PACKAGES=DIR): the shipped pin must match it
                var dir = Environment.GetEnvironmentVariable("CCS_METHOD_PACKAGES");
                if (string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, "ccs-mod.hmod"))) throw new SkipException("CCS_METHOD_PACKAGES (build_packages.py's output) is not set");
                var o = Ops(); var stock = Raw("cat $SIM/etc/init.d/S81clover-mcp"); var hm = File.ReadAllBytes(Path.Combine(dir, "ccs-mod.hmod"));
                T.Eq(ConsolePath.MethodPackages["ccs-mod"], ConsoleOps.Sha(hm), "the package built from the sources is the build the worker pins");
                T.Eq(false, (bool)o.ModuleFiles("ccs-mod")["present"], "not installed at first");
                var r = o.ModuleInstall(A("name", "ccs-mod", "hmod", A("b64", Convert.ToBase64String(hm), "sha256", ConsoleOps.Sha(hm))));
                T.True(((string)r["postinstall"]).StartsWith("result postinstall ok installed"), "the package's own install answered: " + r["output"]);
                var mf = o.ModuleFiles("ccs-mod"); var files = (Dictionary<string, object>)mf["files"];
                var listed = Raw("cat $SIM/var/lib/hakchi/rootfs/etc/ccs/mod/FILES").Split('\n').Where(l => l.Trim().Length > 0).Select(l => l.Trim().Split(' ')).ToDictionary(x => "/" + x[2], x => x[0]);
                T.Eq(true, (bool)mf["present"], "present"); T.True(System.Text.RegularExpressions.Regex.IsMatch(mf["package"] as string ?? "", "^[0-9a-f]{64}$"), "its package id");
                T.True(listed.Count >= 5 && listed.All(kv => files.ContainsKey(kv.Key) && files[kv.Key] as string == kv.Value), "every file its list names is in hakchi's overlay with that hash (" + listed.Count + ")");
                T.True(!listed.Keys.Any(k => k.StartsWith("/etc/init.d/", StringComparison.Ordinal) || k.StartsWith("/etc/preinit.d/", StringComparison.Ordinal)), "none of them runs at power-on: no start script, no preinit file");
                T.True(Raw("cat $SIM/var/lib/ccs/owned/mod.own").StartsWith("schema=ccs-ownership/1"), "its own ownership journal");
                T.True(!Raw("ls -A $SIM/tmp/ccs").Contains("hmod-"), "the transfer folder was removed");
                T.Eq(stock, Raw("cat $SIM/etc/init.d/S81clover-mcp"), "the stock start script is never written");
                T.Eq("absent", Raw("[ -e $SIM/var/lib/hakchi/rootfs/etc/init.d/S81clover-mcp ] && echo present || echo absent"), "no start file of the kind hakchi deletes at every start");
                var u = o.ModuleUninstall("ccs-mod"); T.True(((string)u["output"]).Contains("result remove ok keep"), "its own removal ran: " + u["output"]);
                T.Eq(false, (bool)o.ModuleFiles("ccs-mod")["present"], "hakchi's list is gone");
                T.Eq("absent", Raw("[ -e $SIM/var/lib/hakchi/rootfs/bin/ccs-mod ] && echo present || echo absent"), "its program is gone");
                T.Eq(stock, Raw("cat $SIM/etc/init.d/S81clover-mcp"), "stock script unchanged");
            });

            T.Add("fidelity", "what opens at power-on by CCS Nucleus's own command (nucleus-start): its registry starts the chosen system directly or shows the chooser, CCS HOME offered or not; refused while hakchi does not list CCS Nucleus", () =>
            {
                var dir = Environment.GetEnvironmentVariable("CCS_METHOD_PACKAGES");
                if (string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, "ccs-nucleus.hmod"))) throw new SkipException("CCS_METHOD_PACKAGES (build_packages.py's output) is not set");
                var o = Ops(); var hm = File.ReadAllBytes(Path.Combine(dir, "ccs-nucleus.hmod"));
                T.Eq("not-installed", T.Code(() => o.NucleusStart("native", "never", "off"), "before"), "refused while hakchi does not list CCS Nucleus");
                Raw("mkdir -p $SIM/var/lib/hakchi/rootfs/etc/init.d");   // hakchi's own overlay carries this folder (its start scripts)
                // a running hakchi console mounts hakchi's rootfs over the system (p7072_overlayfs), and hakchi's install put its BusyBox 1.29 and
                // applets in that rootfs's bin (script/install): every shell there finds them, sed among them, which the stock 1.24.1 lacks and
                // CCS Nucleus's scripts (like hakchi's own) use. Here they are added to the stock shell's place for this test, then taken away again
                Raw("for a in $(ls $SIM/.hkbin); do [ -e $SIM/.bin/$a ] || { ln -s $SIM/.hkbin/$a $SIM/.bin/$a && echo $a >> $SIM/.overlay-added; }; done");
                o.ModuleInstall(A("name", "ccs-nucleus", "hmod", A("b64", Convert.ToBase64String(hm), "sha256", ConsoleOps.Sha(hm))));
                T.True(Raw("cat $SIM/var/lib/ccs/nucleus/registry").Contains("default=native\nselection=default\nchooser=never"), "installed: the console's own menu, directly");
                var r = o.NucleusStart("ccs-home", "always", "on"); T.True((r["result"] as string ?? "").StartsWith("result start ok default=ccs-home chooser=always home=on"), "set: " + r["output"]);
                var reg = Raw("cat $SIM/var/lib/ccs/nucleus/registry");
                T.True(reg.Contains("default=ccs-home") && reg.Contains("chooser=always") && reg.Contains("options=native ccs-home") && reg.Contains("opt.ccs-home.kind=ccs-home"), "CCS HOME offered and chosen, the chooser shown at start");
                r = o.NucleusStart("native", "never", "off"); reg = Raw("cat $SIM/var/lib/ccs/nucleus/registry");
                T.True((r["result"] as string ?? "").StartsWith("result start ok") && reg.Contains("default=native") && reg.Contains("chooser=never") && !reg.Contains("ccs-home"), "back to the console's own menu directly; CCS HOME no longer offered");
                T.Eq("module-failed", T.Code(() => o.NucleusStart("ccs-home", "never", "off"), "refused"), "CCS HOME cannot be the start while it is not offered: its own refusal is a failure");
                T.Eq("bad-args", T.Code(() => o.NucleusStart("ccs-home; reboot", "never", "on"), "bad"), "only the listed words: never shell text");
                // the startup chooser, a package of its own installed after CCS Nucleus: its own install answer, its files (in CCS Nucleus's
                // chooser folder and beside it) all read back, then its own removal, which leaves CCS Nucleus and its registry
                var ch = File.ReadAllBytes(Path.Combine(dir, "ccs-nucleus-chooser.hmod"));
                T.Eq(ConsolePath.MethodPackages["ccs-nucleus-chooser"], ConsoleOps.Sha(ch), "the chooser package built from the sources is the build the worker pins");
                var ci = o.ModuleInstall(A("name", "ccs-nucleus-chooser", "hmod", A("b64", Convert.ToBase64String(ch), "sha256", ConsoleOps.Sha(ch))));
                T.True(((string)ci["postinstall"]).StartsWith("result chooser-postinstall ok installed"), "the chooser's own install answered: " + ci["output"]);
                var cf = o.ModuleFiles("ccs-nucleus-chooser"); var cfiles = (Dictionary<string, object>)cf["files"];
                var clisted = Raw("cat $SIM/var/lib/hakchi/rootfs/etc/ccs/nucleus-chooser/FILES").Split('\n').Where(l => l.Trim().Length > 0).Select(l => l.Trim().Split(' ')).ToDictionary(x => "/" + x[2], x => x[0]);
                T.True((bool)cf["present"] && ((List<object>)cf["unreadable"]).Count == 0, "every file the chooser's list names is one the worker reads: " + string.Join(", ", (List<object>)cf["unreadable"]));
                T.True(clisted.Count >= 6 && clisted.All(kv => cfiles.ContainsKey(kv.Key) && cfiles[kv.Key] as string == kv.Value), "each with the hash its list records (" + clisted.Count + ")");
                var cu = o.ModuleUninstall("ccs-nucleus-chooser");
                T.True(((string)cu["output"]).Contains("result chooser-remove ok") && !(bool)o.ModuleFiles("ccs-nucleus-chooser")["present"] && (bool)o.ModuleFiles("ccs-nucleus")["present"], "its own removal ran; CCS Nucleus stays: " + cu["output"]);
                o.ModuleUninstall("ccs-nucleus");
                Raw("for a in $(cat $SIM/.overlay-added); do rm -f $SIM/.bin/$a; done; rm -f $SIM/.overlay-added");
            });

            T.Add("fidelity", "the protocol end to end over BusyBox: a package source streamed, a pointer, readback (worker server in process)", () =>
            {
                var pkg = Path.Combine(Path.GetTempPath(), "ccs-worker-fid-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(Path.Combine(pkg, "bin"));
                try
                {
                    var data = new byte[700 * 1000]; new Random(9).NextBytes(data); File.WriteAllBytes(Path.Combine(pkg, "bin", "ccs-player-armv7"), data);
                    using (var h = new Harness(Sh(), pkg))
                    {
                        Harness.Res(h.Call("mkdir", A("path", "/var/lib/ccs/pkg/0123456789abcdef.0000000a")));
                        Harness.Res(h.Call("mkdir", A("path", "/var/lib/ccs/pkg/0123456789abcdef.0000000a/bin")));
                        var prog = new List<Dictionary<string, object>>();
                        var r = Harness.Res(h.Terminal(h.Send("put", A("path", "/var/lib/ccs/pkg/0123456789abcdef.0000000a/bin/ccs-player-armv7", "source", "bin/ccs-player-armv7", "mode", "0755", "sha256", ConsoleOps.Sha(data))), prog));
                        T.Eq(true, (bool)r["match"], "match"); T.True(prog.Count >= 2 && Convert.ToInt64(prog.Last()["bytes"]) == data.Length, "progress to the end (" + prog.Count + " events)");
                        T.Eq("0123456789abcdef.0000000a", Harness.Res(h.Call("pointer", A("path", "/var/lib/ccs/pkg/current", "value", "0123456789abcdef.0000000a")))["value"] as string, "pointer");
                        var hs = (Dictionary<string, object>)Harness.Res(h.Call("sha256", A("paths", new object[] { "/var/lib/ccs/pkg/0123456789abcdef.0000000a/bin/ccs-player-armv7" })))["hashes"];
                        T.Eq(ConsoleOps.Sha(data), hs.Values.First() as string, "readback through the protocol");
                        T.Eq("physical-disabled", Harness.Err(h.Call("connect", A("transport", "clovershell"))), "connect is still closed with a test shell attached");
                    }
                }
                finally { Directory.Delete(pkg, true); }
            });

            T.Add("fidelity", "read in pieces (above the old 1 MB limit, past the end, a link), sync, pointer expect on BusyBox 1.24.1", () =>
            {
                var o = Ops(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves $SIM/var/lib/ccs/pkg3 $SIM/owner; printf 'OWNER\\n' > $SIM/owner/state; ln -s $SIM/owner/state $SIM/var/lib/ccs/data/saves/linked.state");
                var data = new byte[1000001]; new Random(11).NextBytes(data); PutB(o, "/var/lib/ccs/data/saves/big.state", data);
                var got = new MemoryStream(); long off = 0; Dictionary<string, object> r; int pieces = 0;
                do { r = o.ReadChunk("/var/lib/ccs/data/saves/big.state", off, ConsoleOps.ChunkMax); var b = Convert.FromBase64String((string)r["b64"]); got.Write(b, 0, b.Length); off += b.Length; pieces++; }
                while (!(bool)r["eof"] && pieces < 10);
                T.Eq(ConsoleOps.Sha(data), ConsoleOps.Sha(got.ToArray()), "the 1,000,001-byte file read back whole in " + pieces + " pieces"); T.Eq(4, pieces, "four pieces");
                T.Eq(1000001L, Convert.ToInt64(r["file_size"]), "size as wc counts it");
                var past = o.ReadChunk("/var/lib/ccs/data/saves/big.state", 1003520, 4096); T.Eq(0L, (long)past["size"], "past the end: nothing"); T.Eq(true, (bool)past["eof"], "eof");
                T.Eq("not-a-file", T.Code(() => o.ReadChunk("/var/lib/ccs/data/saves/linked.state", 0, 4096), "link"), "a link is not read"); T.Eq("OWNER", Raw("cat $SIM/owner/state"), "its target unchanged");
                var s = o.Sync(false); T.Eq(true, (bool)s["synced"], "sync");
                s = o.Sync(true); T.True((bool)s["dropped"] || s.ContainsKey("drop_error"), "drop_caches: done, or its failure reported (a WSL user may not write /proc)");
                const string v1 = "0123456789abcdef.00000001", v2 = "fedcba9876543210.00000002";
                T.Eq(v1, o.Pointer("/var/lib/ccs/pkg3/current", v1, "absent")["value"] as string, "created where nothing was");
                T.Eq("pointer-changed", T.Code(() => o.Pointer("/var/lib/ccs/pkg3/current", v2, "absent"), "not absent"), "absent expected, a pointer there");
                T.Eq(v1, Raw("cat $SIM/var/lib/ccs/pkg3/current"), "unchanged");
                T.Eq("pointer-changed", T.Code(() => o.Pointer("/var/lib/ccs/pkg3/current", v2, ConsoleOps.Sha(Encoding.ASCII.GetBytes(v2 + "\n"))), "wrong"), "another content expected");
                T.Eq(v1, Raw("cat $SIM/var/lib/ccs/pkg3/current"), "still unchanged");
                T.Eq(v2, o.Pointer("/var/lib/ccs/pkg3/current", v2, ConsoleOps.Sha(Encoding.ASCII.GetBytes(v1 + "\n")))["value"] as string, "replaced when it was what was expected");
                Raw("ln -s $SIM/owner/state $SIM/var/lib/ccs/pkg3/linked");
                T.Eq("pointer-changed", T.Code(() => o.Pointer("/var/lib/ccs/pkg3/linked", v1, ConsoleOps.Sha(Encoding.ASCII.GetBytes("OWNER\n"))), "link"), "a link is never the expected pointer, even with its target's hash");
                T.Eq("OWNER", Raw("cat $SIM/owner/state"), "the link's target unchanged"); T.True(!Raw("ls -A $SIM/var/lib/ccs/pkg3").Contains(".new"), "no temporary file left");
            });

            T.Add("fidelity", "the data area's list for the backup prerequisite (ConsoleOps.Tree) on BusyBox 1.24.1, which has no find: every folder, file hash and link, links never followed", () =>
            {
                var o = Ops(); Raw("mkdir -p $SIM/var/lib/ccs"); o.Mkdir("/var/lib/ccs/tt"); o.Mkdir("/var/lib/ccs/tt/sub");   // (earlier tests made /var/lib/ccs)
                var a = Encoding.UTF8.GetBytes("save A\n"); var b = Encoding.UTF8.GetBytes("deep\n");
                PutB(o, "/var/lib/ccs/tt/save.bin", a); PutB(o, "/var/lib/ccs/tt/sub/deep.txt", b);
                Raw("printf 'hidden' > $SIM/var/lib/ccs/tt/.hidden; printf 'spaced' > \"$SIM/var/lib/ccs/tt/a b.txt\"; ln -s ../tt/sub $SIM/var/lib/ccs/tt/linked; ln -s /nowhere $SIM/var/lib/ccs/tt/dangling");
                var t = o.Tree();
                T.True(t.Problem == null, "read completely (" + t.Problem + ")");
                T.Eq("f:" + ConsoleOps.Sha(a), t.Entries["/ccs/tt/save.bin"], "a file and its SHA-256");
                T.Eq("f:" + ConsoleOps.Sha(b), t.Entries["/ccs/tt/sub/deep.txt"], "a file two folders down");
                T.Eq("f:" + ConsoleOps.Sha(Encoding.UTF8.GetBytes("hidden")), t.Entries["/ccs/tt/.hidden"], "a hidden file");
                T.Eq("f:" + ConsoleOps.Sha(Encoding.UTF8.GetBytes("spaced")), t.Entries["/ccs/tt/a b.txt"], "a name with a space");
                T.True(t.Entries["/ccs/tt/linked"] == "l:../tt/sub" && t.Entries["/ccs/tt/dangling"] == "l:/nowhere" && !t.Entries.Keys.Any(k => k.StartsWith("/ccs/tt/linked/")), "links are entries with their targets, never followed");
                T.True(t.Entries["/ccs"] == "d" && t.Entries["/ccs/tt/sub"] == "d" && t.Entries.Keys.All(k => k == "/ccs" || k.StartsWith("/ccs/")), "folders, and nothing outside the data area");
                Raw("printf 'later save' > $SIM/var/lib/ccs/tt/save.bin");
                T.Eq("f:" + ConsoleOps.Sha(Encoding.UTF8.GetBytes("later save")), o.Tree().Entries["/ccs/tt/save.bin"], "a save changed since is seen");
                Raw("rm -rf $SIM/var/lib/ccs/tt");
            });
            T.Add("fidelity", "menu-refs on BusyBox 1.24.1 (no find or grep): entries on the data storage and a USB drive's folder, a last line without its end; a folder link that hides entries, one that leads nowhere and an entry that cannot be read make it not complete; links into the roots or the read-only system image do not", () =>
            {
                var o = Ops(); const string N = "pkg/0123456789abcdef.00112233", G = "games/0123456789abcdef.44556677", Other = "pkg/fedcba9876543210.00112233";
                const string Games = "$SIM/var/lib/hakchi/games/nes-usa";
                List<string> Linked(Dictionary<string, object> x) => ((List<object>)x["linked"]).Cast<string>().ToList();
                Raw("mkdir -p '" + Games + "/000/CLV-L-A' '" + Games + "/000/CLV-L-Z' '$SIM/media/hakchi/games/nes-usa/CLV-L-B' '$SIM/elsewhere' && " +
                    "printf '[Desktop Entry]\\nName=A\\nExec=/bin/sh /var/lib/ccs/pkg/0123456789abcdef.00112233/bin/ccs-player-armv7 x\\nIcon=a.png\\n' > '" + Games + "/000/CLV-L-A/CLV-L-A.desktop' && " +
                    "printf '[Desktop Entry]\\nExec=/var/lib/ccs/games/0123456789abcdef.44556677/roms/b.nes' > '$SIM/media/hakchi/games/nes-usa/CLV-L-B/CLV-L-B.desktop' && " +
                    "printf '[Desktop Entry]\\nExec=/bin/other\\n' > '" + Games + "/000/CLV-L-Z/CLV-L-Z.desktop' && " +
                    "printf 'Exec=/var/lib/ccs/pkg/fedcba9876543210.00112233/bin/p\\n' > '$SIM/elsewhere/hidden.desktop' && ln -s '$SIM/elsewhere' '$SIM/var/lib/hakchi/games/linked' && echo made");
                var r = o.MenuRefs(new List<object> { N, G, Other });
                var refs = ((List<object>)r["refs"]).Cast<Dictionary<string, object>>().Select(x => x["name"] + " " + x["path"]).OrderBy(x => x).ToList();
                T.Eq("games/0123456789abcdef.44556677 /media/hakchi/games/nes-usa/CLV-L-B/CLV-L-B.desktop|pkg/0123456789abcdef.00112233 /var/lib/hakchi/games/nes-usa/000/CLV-L-A/CLV-L-A.desktop", string.Join("|", refs),
                     "both entries found, the second by its last line without a line end; the folder behind a link is not walked");
                T.Eq(false, (bool)r["complete"], "a link to a folder outside the roots hides entries this walk does not read: not complete");
                T.Eq("/var/lib/hakchi/games/linked", string.Join(",", Linked(r)), "and that link is named");
                var sha = ((List<object>)r["refs"]).Cast<Dictionary<string, object>>().First(x => (string)x["name"] == N)["sha256"] as string;
                T.Eq(Raw("sha256sum '" + Games + "/000/CLV-L-A/CLV-L-A.desktop' | cut -d' ' -f1"), sha, "the entry's hash");
                // links that hide nothing: a game's media folder in its .storage (inside the root), a link to a file
                Raw("rm '$SIM/var/lib/hakchi/games/linked' && mkdir -p '" + Games + "/.storage/CLV-L-S/autoplay' '" + Games + "/000/CLV-L-S' && printf 'x' > '" + Games + "/.storage/CLV-L-S/s.nes' && " +
                    "ln -s '" + Games + "/.storage/CLV-L-S/autoplay' '" + Games + "/000/CLV-L-S/autoplay' && ln -s ../../.storage/CLV-L-S/s.nes '" + Games + "/000/CLV-L-S/s.nes' && echo inside");
                r = o.MenuRefs(new List<object> { Other });
                T.True((bool)r["complete"] && Linked(r).Count == 0 && ((List<object>)r["refs"]).Count == 0, "links into the roots and to a file: complete, nothing named: " + string.Join(",", Linked(r)));
                // hakchi's own links outside the menus' folders (its usr/game/save leads to the whole data storage) are not where menus list games;
                // a link in its overlay of the console's own games folder is
                Raw("mkdir -p '$SIM/var/lib/hakchi/rootfs/usr/game' '$SIM/var/lib/hakchi/rootfs/usr/share/games' && ln -s '$SIM/elsewhere' '$SIM/var/lib/hakchi/rootfs/usr/game/save' && echo save");
                r = o.MenuRefs(new List<object> { Other }); T.True((bool)r["complete"] && Linked(r).Count == 0, "a link outside the menus' folders: complete");
                Raw("ln -s '$SIM/elsewhere' '$SIM/var/lib/hakchi/rootfs/usr/share/games/nes-linked' && echo overlay");
                r = o.MenuRefs(new List<object> { Other });
                T.True(!(bool)r["complete"] && Linked(r).SequenceEqual(new[] { "/var/lib/hakchi/rootfs/usr/share/games/nes-linked" }), "a link in the overlay's games folder: not complete");
                Raw("rm -rf '$SIM/var/lib/hakchi/rootfs' && echo removed");
                // the console's system image: accepted only while /var/squashfs is mounted read-only
                Raw("mkdir -p '$SIM/proc' '$SIM/var/squashfs/usr/share/games/nes/kachikachi/CLV-P-NAAAE/autoplay' '" + Games + "/000/CLV-P-NAAAE' && " +
                    "ln -s '$SIM/var/squashfs/usr/share/games/nes/kachikachi/CLV-P-NAAAE/autoplay' '" + Games + "/000/CLV-P-NAAAE/autoplay' && " +
                    "printf '/dev/mapper/root-crypt $SIM/var/squashfs squashfs ro,relatime 0 0\\n' > '$SIM/proc/mounts' && echo system");
                r = o.MenuRefs(new List<object> { Other }); T.True((bool)r["complete"] && Linked(r).Count == 0, "a link into the read-only system image: complete");
                Raw("printf '/dev/mapper/root-crypt $SIM/var/squashfs squashfs rw,relatime 0 0\\n' > '$SIM/proc/mounts' && echo rw");
                r = o.MenuRefs(new List<object> { Other });
                T.True(!(bool)r["complete"] && Linked(r).SequenceEqual(new[] { "/var/lib/hakchi/games/nes-usa/000/CLV-P-NAAAE/autoplay" }), "the same while it is not mounted read-only: not complete");
                Raw("rm -f '$SIM/proc/mounts' '" + Games + "/000/CLV-P-NAAAE/autoplay' && ln -s '" + Games + "/.storage/CLV-L-GONE' '" + Games + "/000/CLV-L-S/gone' && echo gone");
                r = o.MenuRefs(new List<object> { Other });
                T.True(!(bool)r["complete"] && Linked(r).SequenceEqual(new[] { "/var/lib/hakchi/games/nes-usa/000/CLV-L-S/gone" }), "a link that leads nowhere: not complete");
                Raw("rm -f '" + Games + "/000/CLV-L-S/gone' && ln -s '$SIM/elsewhere/hidden.desktop' '" + Games + "/000/CLV-L-Z/link.desktop' && echo linked");
                r = o.MenuRefs(new List<object> { Other }); T.True(((List<object>)r["refs"]).Count == 1 && (bool)r["complete"], "an entry that is a link is read through");
                Raw("printf 'Exec=/x\\n' > '" + Games + "/000/CLV-L-Z/locked.desktop' && chmod 000 '" + Games + "/000/CLV-L-Z/locked.desktop' && echo locked");
                r = o.MenuRefs(new List<object> { N });
                T.Eq(false, (bool)r["complete"], "an entry that cannot be read: not complete"); T.True(((List<object>)r["unreadable"]).Cast<string>().Any(x => x.EndsWith("/locked.desktop")), "named");
                Raw("rm -rf '$SIM/var/lib/hakchi/games' '$SIM/media' '$SIM/elsewhere' '$SIM/var/squashfs' '$SIM/proc' && echo cleaned");
                r = o.MenuRefs(new List<object> { N }); T.True((bool)r["complete"] && ((List<object>)r["refs"]).Count == 0, "no entries and no USB drive: complete, nothing named");
                T.Eq("absent", ((Dictionary<string, object>)r["roots"])["/media/hakchi"] as string, "no USB drive's folder");
            });

            T.Add("fidelity", "menu-list on BusyBox 1.24.1: the menus' entries on the data storage and a USB drive's folder, the system image's own games while it is mounted read-only, the profile's folders with saves; nothing written", () =>
            {
                var o = Ops(); const string Games = "$SIM/var/lib/hakchi/games/nes-usa", Sys = "$SIM/var/squashfs/usr/share/games/nes/kachikachi";
                Raw("rm -rf '$SIM/var/lib/hakchi/games' '$SIM/media' '$SIM/var/squashfs' '$SIM/proc' '$SIM/var/lib/clover'; " +
                    "mkdir -p '" + Games + "/000/CLV-S-00001' '" + Games + "/001/CLV-P-NAAAE' '" + Games + "/001/CLV-H-CCSMD' '$SIM/media/hakchi/games/nes-usa/000/CLV-H-ZZZZZ' '" + Sys + "/CLV-P-NAAAE' '" + Sys + "/CLV-P-NAABE' " +
                    "'$SIM/proc' '$SIM/var/lib/clover/profiles/0/CLV-P-NAAAE' '$SIM/var/lib/clover/profiles/0/CLV-H-EMPTY' && " +
                    "printf '[Desktop Entry]\\nExec=/bin/chmenu 001\\nName=Original games\\n[X-CLOVER Game]\\nCode=CLV-S-00001\\n' > '" + Games + "/000/CLV-S-00001/CLV-S-00001.desktop' && " +
                    "printf '[Desktop Entry]\\nExec=/bin/clover-kachikachi-wr /usr/share/games/nes/kachikachi/CLV-P-NAAAE/CLV-P-NAAAE.nes\\nName=Super Mario Bros.\\nCode=CLV-P-NAAAE\\nName=Later\\n' > '" + Games + "/001/CLV-P-NAAAE/CLV-P-NAAAE.desktop' && " +
                    "printf '[Desktop Entry]\\nExec=/var/lib/hakchi/rootfs/bin/ccs-mod home\\nName=CCS Home\\nCode=CLV-H-CCSMD' > '" + Games + "/001/CLV-H-CCSMD/CLV-H-CCSMD.desktop' && " +
                    "printf '[Desktop Entry]\\nExec=/bin/x\\nName=On the drive\\nCode=CLV-H-ZZZZZ\\n' > '$SIM/media/hakchi/games/nes-usa/000/CLV-H-ZZZZZ/CLV-H-ZZZZZ.desktop' && " +
                    "printf 'Name=Super Mario Bros.\\nCode=CLV-P-NAAAE\\n' > '" + Sys + "/CLV-P-NAAAE/CLV-P-NAAAE.desktop' && printf 'Name=Balloon Fight\\nCode=CLV-P-NAABE\\n' > '" + Sys + "/CLV-P-NAABE/CLV-P-NAABE.desktop' && " +
                    "printf 'x' > '$SIM/var/lib/clover/profiles/0/CLV-P-NAAAE/cartridge.sav' && echo made");
                var before = Raw("ls -lR '$SIM/var/lib/hakchi/games' '$SIM/media' '$SIM/var/squashfs' '$SIM/var/lib/clover' | sha256sum | cut -d' ' -f1");
                var r = o.MenuList(); var es = ((List<object>)r["entries"]).Cast<Dictionary<string, object>>().ToList();
                string Of(string code) => string.Join("|", es.Where(x => (string)x["code"] == code).Select(x => x["path"] + "=" + x["name"]).OrderBy(x => x));
                T.Eq("/var/lib/hakchi/games/nes-usa/001/CLV-P-NAAAE/CLV-P-NAAAE.desktop=Super Mario Bros.", Of("CLV-P-NAAAE"), "a menu entry, its first Name; the system image is not read while it is not mounted read-only");
                T.Eq("/var/lib/hakchi/games/nes-usa/001/CLV-H-CCSMD/CLV-H-CCSMD.desktop=CCS Home", Of("CLV-H-CCSMD"), "an entry whose last line has no end");
                T.Eq("/media/hakchi/games/nes-usa/000/CLV-H-ZZZZZ/CLV-H-ZZZZZ.desktop=On the drive", Of("CLV-H-ZZZZZ"), "the USB drive's folder");
                T.Eq("/bin/chmenu 001", es.First(x => (string)x["code"] == "CLV-S-00001")["exec"] as string, "a folder entry and its launch line");
                T.Eq("absent", ((Dictionary<string, object>)r["roots"])["system"] as string, "no system image named"); T.True((bool)r["complete"], "complete");
                T.Eq("CLV-P-NAAAE", string.Join(",", ((List<object>)r["saves"]).Cast<string>()), "only the profile folder that holds something");
                Raw("printf '/dev/mapper/root-crypt $SIM/var/squashfs squashfs ro,relatime 0 0\\n' > '$SIM/proc/mounts' && echo ro");
                r = o.MenuList(); es = ((List<object>)r["entries"]).Cast<Dictionary<string, object>>().ToList();
                T.Eq("/var/squashfs/usr/share/games/nes/kachikachi/CLV-P-NAABE/CLV-P-NAABE.desktop=Balloon Fight", Of("CLV-P-NAABE"), "the system image's own games while it is mounted read-only");
                T.Eq(2, es.Count(x => (string)x["code"] == "CLV-P-NAAAE"), "a game in the menu and in the system image: both entries reported (the caller counts it once)");
                T.True((bool)r["complete"] && ((Dictionary<string, object>)r["roots"])["system"] as string == "listed", "complete, the system image listed");
                T.Eq(before, Raw("ls -lR '$SIM/var/lib/hakchi/games' '$SIM/media' '$SIM/var/squashfs' '$SIM/var/lib/clover' | sha256sum | cut -d' ' -f1"), "nothing changed");
                Raw("rm -rf '$SIM/var/lib/hakchi/games' '$SIM/media' '$SIM/var/squashfs' '$SIM/proc' '$SIM/var/lib/clover' && echo cleaned");
            });

            T.Add("fidelity", "the console's menu and its Auto-Shutdown setting: read, paused, written once over what was read, resumed only when paused here", () =>
            {
                var o = Ops(); string Sha(string t) => ConsoleOps.Sha(Encoding.ASCII.GetBytes(t));
                Raw("rm -rf '$SIM/proc' '$SIM/var/lib/clover' '$SIM/var/lib/ccs/auto-shutdown' '$SIM/tmp/ccs' '$SIM/var/startmcp.flag'; echo clean");
                o.RequestBegin(Requests.Word);   // this test's operation (the requests below name its word)
                var st = o.MenuState();
                T.True(!(bool)st["manager"] && !(bool)st["menu"] && !(bool)st["paused_here"], "nothing runs (no processes in the folder's proc/): neither the menu manager nor its menu");
                var rd = o.AutoShutdownRead();
                T.Eq("other", rd["folder"] as string, "no profile folder: its folder is not a real folder"); T.Eq("unknown", rd["file"] as string, "the setting unknown"); T.Eq("none", rd["record"] as string, "no note");
                T.Eq("not-a-file", T.Code(() => o.AutoShutdownSet("0", "absent", "off", "none"), "no folder"), "written only where every folder on the way is a real folder");
                Raw("mkdir -p '$SIM/var/lib/clover/profiles/0' '$SIM/var/lib/ccs'; echo made");
                rd = o.AutoShutdownRead();
                T.Eq("dir", rd["folder"] as string, "the profile folder"); T.Eq("none", rd["file"] as string, "the file absent (the menu's own On)");
                foreach (var bad in new[] { "0\n", "01", "1234567", "-1", "0 1", "x" })
                    T.Eq("bad-args", T.Code(() => o.AutoShutdownSet(bad, "absent", "off", "none"), "value " + bad), "a value outside its form is refused before the console is asked");
                T.Eq("bad-args", T.Code(() => o.AutoShutdownSet("0", "ABSENT", "off", "none"), "expect"), "an expectation outside its form");
                T.Eq("bad-args", T.Code(() => o.AutoShutdownSet("0", "absent", "maybe", "none"), "record"), "a note outside its form");
                T.Eq("setting-changed", T.Code(() => o.AutoShutdownSet("0", Sha("3600"), "off", "none"), "expect a file that is absent"), "a file expected that is not there: refused");
                T.Eq("absent", Raw("[ -e '$SIM/var/lib/clover/profiles/0/shutdown.txt' ] && echo present || echo absent"), "nothing written");
                T.Eq("setting-changed", T.Code(() => o.AutoShutdownSet("0", "absent", "off", "on"), "a note expected that is not there"), "the note expected otherwise than it is: refused");
                T.Eq("absent", Raw("[ -e '$SIM/var/lib/clover/profiles/0/shutdown.txt' ] && echo present || echo absent"), "nothing written for it either");
                var w = o.AutoShutdownSet("0", "absent", "off", "none");
                T.True((bool)w["match"] && (string)w["sha256"] == Sha("0") && (string)w["record_sha256"] == Sha("off\n"), "written once and read back: the digits without a line end, the note with one");
                T.Eq("1 0", Raw("wc -c < '$SIM/var/lib/clover/profiles/0/shutdown.txt' | tr -d ' '; cat '$SIM/var/lib/clover/profiles/0/shutdown.txt'").Replace("\n", " ").Replace("\r", ""), "the file holds exactly 0 (one byte, no line end)");
                rd = o.AutoShutdownRead();
                T.True((string)rd["file"] == "file" && (string)rd["file_sha256"] == Sha("0") && (string)rd["file_text"] == "0" && (string)rd["record_text"] == "off\n", "read back: the setting and the note");
                T.Eq("", Raw("ls -A '$SIM/var/lib/clover/profiles/0' | grep -v '^shutdown.txt$'; ls -A '$SIM/var/lib/ccs' | grep -v '^auto-shutdown$'"), "nothing else left beside them");
                T.Eq("setting-changed", T.Code(() => o.AutoShutdownSet("3600", "absent", "on", "off"), "absent expected"), "the file there while absent was expected: refused");
                T.Eq("0", Raw("cat '$SIM/var/lib/clover/profiles/0/shutdown.txt'"), "unchanged");
                // the menu running: its state read, any write refused; a pause that does not end it within its time is reported, its mark kept
                Raw("mkdir -p '$SIM/proc/101' '$SIM/proc/102' && echo clover-mcp > '$SIM/proc/101/comm' && echo ReedPlayer-Clov > '$SIM/proc/102/comm' && echo running");
                st = o.MenuState(); T.True((bool)st["manager"] && (bool)st["menu"] && !(bool)st["paused_here"], "the menu manager and its menu run");
                T.Eq("menu-running", T.Code(() => o.AutoShutdownSet("3600", Sha("0"), "on", "off"), "menu running"), "never written while the menu runs");
                T.Eq("0", Raw("cat '$SIM/var/lib/clover/profiles/0/shutdown.txt'"), "unchanged while the menu runs");
                T.Eq("menu-not-paused", T.Code(() => o.MenuPause(), "does not stop"), "a menu that does not stop in time: reported");
                st = o.MenuState(); T.True((bool)st["paused_here"], "this program's mark kept, so a later resume may start it");
                var rs = o.MenuResume(); T.True((bool)rs["already"] && (bool)rs["started"], "resumed while the manager still runs: running already");
                T.Eq("absent", Raw("[ -e '$SIM/tmp/ccs/menu-paused' ] && echo present || echo absent"), "the mark removed");
                // a game on the TV (the manager without its menu): never paused here
                Raw("rm -rf '$SIM/proc/102' && echo game");
                var gz = o.MenuPause(); T.True(!(bool)gz["paused"] && (string)gz["state"] == "not-ready", "the menu manager without its menu, nothing on the screen: still starting, not paused, nothing ended");
                T.Eq("absent", Raw("[ -e '$SIM/tmp/ccs/menu-paused' ] && echo present || echo absent"), "no mark written");
                // paused: nothing runs; written; then the menu started again only through hakchi's own restart request
                Raw("rm -rf '$SIM/proc' && echo stopped");
                var pz = o.MenuPause(); T.True((bool)pz["already"] && !(bool)pz["paused"], "nothing runs: paused already, no mark");
                T.Eq("not-paused-here", T.Code(() => o.MenuResume(), "not ours"), "a menu this program did not pause is never started (another program's screen or CCS HOME at power-on)");
                T.Eq("absent", Raw("[ -e '$SIM/var/startmcp.flag' ] && echo present || echo absent"), "no restart request");
                T.Eq("setting-changed", T.Code(() => o.AutoShutdownSet("3600", Sha("0"), "on", "on"), "note otherwise"), "the note not what the review read: refused");
                var w2 = o.AutoShutdownSet("3600", Sha("0"), "on", "off");
                T.True((bool)w2["match"], "with nothing running: written over exactly what was read, and read back");
                Raw("mkdir -p '$SIM/tmp/ccs' && touch '$SIM/tmp/ccs/menu-paused' && mkdir '$SIM/var/startmcp.flag' && echo odd");
                T.Eq("not-a-file", T.Code(() => o.MenuResume(), "flag folder"), "a folder where hakchi's restart request goes: refused");
                Raw("rmdir '$SIM/var/startmcp.flag' && echo ok");
                rs = o.MenuResume();
                T.True(!(bool)rs["started"] && !(bool)rs["already"], "paused here: hakchi's restart request written, the menu awaited (it does not start in this folder)");
                T.Eq("present present", Raw("[ -f '$SIM/var/startmcp.flag' ] && echo present; [ -f '$SIM/tmp/ccs/menu-paused' ] && echo present").Replace("\n", " ").Replace("\r", ""), "the request stays for hakchi, and so does the mark");
                // the mark names the operation that paused the menu: only that operation starts it again
                Raw("rm -rf '$SIM/var/startmcp.flag' '$SIM/tmp/ccs' && mkdir -p '$SIM/proc/101' '$SIM/proc/102' && echo clover-mcp > '$SIM/proc/101/comm' && echo ReedPlayer-Clov > '$SIM/proc/102/comm' && echo running");
                o.RequestBegin(Requests.Word);
                T.Eq("bad-args", T.Code(() => o.MenuPause("Studio 1"), "bad owner"), "an owner outside its form: refused before the console is asked");
                T.Eq("absent", Raw("[ -e '$SIM/tmp/ccs/menu-paused' ] && echo present || echo absent"), "no mark for it");
                T.Eq("menu-not-paused", T.Code(() => o.MenuPause("studio-a1"), "named, does not stop"), "named pause that does not stop in time: reported");
                st = o.MenuState(); T.True((bool)st["paused_here"] && (string)st["paused_by"] == "studio-a1", "the mark names the operation");
                T.Eq("studio-a1", Raw("cat '$SIM/tmp/ccs/menu-paused'"), "exactly the name, nothing else");
                Raw("rm -rf '$SIM/proc' && echo stopped");
                T.Eq("not-ours", T.Code(() => o.MenuResume("studio-a2"), "another"), "another operation never starts a menu this one paused");
                T.Eq("not-ours", T.Code(() => o.MenuResume(), "unnamed"), "nor does a resume that names none");
                T.Eq("absent", Raw("[ -e '$SIM/var/startmcp.flag' ] && echo present || echo absent"), "no restart request for them");
                rs = o.MenuResume("studio-a1");
                T.True(!(bool)rs["started"] && !(bool)rs["already"], "the operation that paused it: hakchi's restart request written");
                T.Eq("present", Raw("[ -f '$SIM/var/startmcp.flag' ] && echo present"), "the request there");
                Raw("rm -f '$SIM/var/startmcp.flag' && printf 'Odd Name!' > '$SIM/tmp/ccs/menu-paused' && echo odd");
                T.Eq("unknown", o.MenuState()["paused_by"] as string, "a mark this program does not write: unknown");
                Raw("rm -rf '$SIM/tmp/ccs' && echo cleaned"); o.RequestBegin(Requests.Word);
                // the menu's own save, with its check value: swapped as one pair over exactly what was read, nothing left beside them
                var save0 = Encoding.ASCII.GetBytes("{\"setting\":{\"display\":0}}"); var save1 = Encoding.ASCII.GetBytes("{\"setting\":{\"display\":0},\"autoShutdown_initialized\":true}");
                Raw("mkdir -p '$SIM/var/lib/clover/profiles/0/home-menu/save' && printf '%s' '{\"setting\":{\"display\":0}}' > '$SIM/var/lib/clover/profiles/0/home-menu/save/system-save.json' && printf '0123456789ABCDEF' > '$SIM/var/lib/clover/profiles/0/home-menu/save/system-save.json.hash' && echo saved");
                var setting = Raw("cat '$SIM/var/lib/clover/profiles/0/shutdown.txt'");
                var menu = A("json_b64", Convert.ToBase64String(save1), "hash", "FEDCBA9876543210", "json_sha256", ConsoleOps.Sha(save0), "hash_sha256", Sha("0123456789ABCDEF"));
                var wrong = A("json_b64", Convert.ToBase64String(save1), "hash", "FEDCBA9876543210", "json_sha256", ConsoleOps.Sha(save1), "hash_sha256", Sha("0123456789ABCDEF"));
                T.Eq("setting-changed", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", wrong), "save otherwise"), "the save not what the review read: refused");
                T.Eq("bad-args", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", A("json_b64", "", "hash", "x", "json_sha256", ConsoleOps.Sha(save0), "hash_sha256", Sha("0123456789ABCDEF"))), "save form"), "a save or check value outside its form: refused");
                T.Eq("{\"setting\":{\"display\":0}} 0123456789ABCDEF", Raw("cat '$SIM/var/lib/clover/profiles/0/home-menu/save/system-save.json'; echo; cat '$SIM/var/lib/clover/profiles/0/home-menu/save/system-save.json.hash'").Replace("\r", "").Replace("\n", " "), "unchanged");
                var wm = o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu);
                T.True((bool)wm["match"] && (string)wm["menu_json_sha256"] == ConsoleOps.Sha(save1) && (string)wm["menu_hash_sha256"] == Sha("FEDCBA9876543210") && (string)wm["sha256"] == Sha(setting), "the save and its check value written and read back; the setting kept as it was");
                T.Eq(Encoding.ASCII.GetString(save1) + " FEDCBA9876543210", Raw("cat '$SIM/var/lib/clover/profiles/0/home-menu/save/system-save.json'; echo; cat '$SIM/var/lib/clover/profiles/0/home-menu/save/system-save.json.hash'").Replace("\r", "").Replace("\n", " "), "exactly the new bytes");
                T.Eq("system-save.json system-save.json.hash", Raw("ls -A '$SIM/var/lib/clover/profiles/0/home-menu/save'").Replace("\r", "").Replace("\n", " "), "nothing left beside them (no new or earlier copy)");
                // read back by the worker's own read of the menu's save (Studio's review reads it so); the same change over the pair it made: left as it is
                var sr = o.MenuSaveRead();
                T.True((string)sr["folder"] == "dir" && (string)sr["json_b64"] == Convert.ToBase64String(save1) && (string)sr["hash_b64"] == Convert.ToBase64String(Encoding.ASCII.GetBytes("FEDCBA9876543210")) && (string)sr["old"] == "none", "read back through the worker's read of the menu's save");
                T.True((bool)o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu)["match"], "the same change over the pair it made: left as it is and read back");
                // the shell stopped before the first move or between the two, and the check value's move and putting the earlier save back failing:
                // a stand-in mv in the shell's own place stops the shell (its parent killed: no answer, no further step) or fails exactly there;
                // the console's own mv does everything else. A model of a stopped process, not of a power failure
                const string SD = "$SIM/var/lib/clover/profiles/0/home-menu/save";
                string s0 = Encoding.ASCII.GetString(save0), s1 = Encoding.ASCII.GetString(save1);
                string Pair() => Raw("cat '" + SD + "/system-save.json'; echo; cat '" + SD + "/system-save.json.hash'; echo; ls -A '" + SD + "' | tr '\\n' ' '").Replace("\r", "").Replace("\n", "|");
                void Put(string json, string check) => Raw("cd '" + SD + "' && rm -f system-save.json.ccs-new system-save.json.hash.ccs-new system-save.json.ccs-old && printf '%s' '" + json + "' > system-save.json && printf '%s' '" + check + "' > system-save.json.hash && echo put");
                void Mode(string m) => Raw(m.Length == 0 ? "rm -f '$SIM/.mvmode'" : "printf '%s' '" + m + "' > '$SIM/.mvmode'");
                Raw(string.Join("\n", "mv '$SIM/.bin/mv' '$SIM/.bin/mv.console' && cat > '$SIM/.bin/mv' <<'X'", "#!/bin/sh", "m=$(cat '$SIM/.mvmode' 2>/dev/null); s=; t=", "for a in \"$@\"; do s=$t; t=$a; done",
                                     "case \"$m:$s,$t\" in", "first:*.json.ccs-new,*/system-save.json|second:*.hash.ccs-new,*/system-save.json.hash) kill -9 $PPID; exit 1;;",
                                     "restore:*.hash.ccs-new,*/system-save.json.hash|restore:*.json.ccs-old,*/system-save.json|hashonly:*.hash.ccs-new,*/system-save.json.hash) exit 1;;", "esac",
                                     "exec '$SIM/.bin/mv.console' \"$@\"", "X", "chmod 755 '$SIM/.bin/mv' && echo stubbed"));
                try
                {
                    string Staged(params string[] x) => string.Join(" ", new[] { "system-save.json", "system-save.json.hash" }.Concat(x).OrderBy(n => n, StringComparer.Ordinal));
                    Put(s0, "0123456789ABCDEF"); Mode("first");
                    T.Eq("shell-error", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu), "stopped before the first move"), "stopped before its first move: no answer of its own");
                    T.Eq(s0 + "|0123456789ABCDEF|" + Staged("system-save.json.ccs-new", "system-save.json.ccs-old", "system-save.json.hash.ccs-new"), Pair(), "the save and its check value as they were; the new files staged beside them");
                    Mode(""); T.True((bool)o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu)["match"], "the same change again: made whole");
                    T.Eq(s1 + "|FEDCBA9876543210|" + Staged(), Pair(), "made whole, nothing staged left");
                    Put(s0, "0123456789ABCDEF"); Mode("second");
                    T.Eq("shell-error", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu), "stopped between the moves"), "stopped between its two moves: no answer of its own");
                    T.Eq(s1 + "|0123456789ABCDEF|" + Staged("system-save.json.ccs-old", "system-save.json.hash.ccs-new"), Pair(), "the new save beside the earlier check value; the earlier save kept by its second name");
                    var rr = o.MenuSaveRead(); T.True((string)rr["old"] == "file" && (string)rr["old_b64"] == Convert.ToBase64String(save0), "the earlier save read by its second name");
                    Mode(""); T.True((bool)o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu)["match"], "the same change again finishes it");
                    T.Eq(s1 + "|FEDCBA9876543210|" + Staged(), Pair(), "finished: the check value moved in place, the earlier save's second name gone");
                    Put(s0, "0123456789ABCDEF"); Mode("restore");
                    T.Eq("menu-save-open", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu), "restore fails"), "the check value cannot follow and the earlier save cannot be put back: said");
                    T.Eq(s1 + "|0123456789ABCDEF|" + Staged("system-save.json.ccs-old", "system-save.json.hash.ccs-new"), Pair(), "the new save beside the earlier check value, both new files kept");
                    T.Eq("menu-save-open", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu), "finish fails"), "finishing it fails too: said again");
                    T.Eq(s1 + "|0123456789ABCDEF|" + Staged("system-save.json.ccs-old"), Pair(), "nothing else changed; the check value it staged removed");
                    Mode(""); T.True((bool)o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu)["match"], "then finished");
                    T.Eq(s1 + "|FEDCBA9876543210|" + Staged(), Pair(), "finished, nothing staged left");
                    // a later change that finishes such a pair from what its review read (its save already the new one, its check value the
                    // earlier one): only the check value is moved; stopped there too, the pair and the earlier save's second name stay as they were
                    Put(s0, "0123456789ABCDEF"); Mode("second"); T.Eq("shell-error", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu), "stopped again"), "stopped between its two moves");
                    var fin = A("json_b64", Convert.ToBase64String(save1), "hash", "FEDCBA9876543210", "json_sha256", ConsoleOps.Sha(save1), "hash_sha256", Sha("0123456789ABCDEF"));
                    T.Eq("shell-error", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", fin), "finish stopped"), "finishing it stopped as well");
                    T.Eq(s1 + "|0123456789ABCDEF|" + Staged("system-save.json.ccs-old", "system-save.json.hash.ccs-new"), Pair(), "still this change's pair; the earlier save still kept by its second name");
                    Mode(""); T.True((bool)o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", fin)["match"], "then finished");
                    T.Eq(s1 + "|FEDCBA9876543210|" + Staged(), Pair(), "only the check value moved in place, nothing staged left");
                    Put(s0, "0123456789ABCDEF"); Mode("hashonly");
                    T.Eq("write-failed", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu), "hash fails"), "the check value cannot follow: the earlier save put back");
                    T.Eq(s0 + "|0123456789ABCDEF|" + Staged(), Pair(), "exactly as before the change, nothing staged left");
                    Mode(""); Put(s1, "1111111111111111");
                    T.Eq("setting-changed", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu), "other pair"), "the new save beside a check value of neither: not this change's pair");
                    T.Eq(s1 + "|1111111111111111|" + Staged(), Pair(), "never written");
                    Put(s1, "FEDCBA9876543210");
                }
                finally { Raw("rm -f '$SIM/.mvmode'; mv -f '$SIM/.bin/mv.console' '$SIM/.bin/mv' && echo restored"); }
                // the check value's place taken by a folder: refused before anything is written
                Raw("rm -f '$SIM/var/lib/clover/profiles/0/home-menu/save/system-save.json.hash' && mkdir '$SIM/var/lib/clover/profiles/0/home-menu/save/system-save.json.hash' && echo folder");
                var menu2 = A("json_b64", Convert.ToBase64String(save0), "hash", "0123456789ABCDEF", "json_sha256", ConsoleOps.Sha(save1), "hash_sha256", Sha("FEDCBA9876543210"));
                T.Eq("not-a-file", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu2), "hash folder"), "a folder at the check value's place: refused");
                T.Eq(Encoding.ASCII.GetString(save1), Raw("cat '$SIM/var/lib/clover/profiles/0/home-menu/save/system-save.json'"), "the save unchanged");
                Raw("rm -rf '$SIM/var/lib/clover/profiles/0/home-menu' && echo cleaned");
                // the setting's place taken by a link: never written through
                Raw("rm -f '$SIM/var/lib/clover/profiles/0/shutdown.txt' && printf '" + Sentinel.TrimEnd('\n') + "' > '$SIM/owner-file' && ln -s '$SIM/owner-file' '$SIM/var/lib/clover/profiles/0/shutdown.txt' && echo linked");
                T.Eq("link", o.AutoShutdownRead()["file"] as string, "a link read as a link");
                T.Eq("not-a-file", T.Code(() => o.AutoShutdownSet("0", "absent", "off", "none"), "link"), "a link at the setting's place: refused");
                T.Eq(Sentinel.TrimEnd('\n'), Raw("cat '$SIM/owner-file'"), "the link's target unchanged");
                Raw("rm -rf '$SIM/var/lib/clover' '$SIM/owner-file' '$SIM/tmp/ccs' '$SIM/var/startmcp.flag' '$SIM/var/lib/ccs/auto-shutdown' && echo cleaned");
            });

            T.Add("fidelity", "one request at a time: a request that still runs keeps every later one out until it has ended, and a given-up operation's request does nothing", () =>
            {
                var o = Ops(); var o2 = Ops(); string Sha(string t) => ConsoleOps.Sha(Encoding.ASCII.GetBytes(t));
                const string W1 = "1111111111111111", W2 = "2222222222222222", W3 = "3333333333333333", W4 = "4444444444444444";
                const string SD = "$SIM/var/lib/clover/profiles/0/home-menu/save", LK = "$SIM/tmp/ccs/request.lock", FN = "$SIM/tmp/ccs/request.fence";
                Raw("rm -rf '$SIM/proc' '$SIM/var/lib/clover' '$SIM/var/lib/ccs/auto-shutdown' '$SIM/tmp/ccs' '$SIM/var/startmcp.flag' '$SIM/.held' '$SIM/.hold' '$SIM/.mvmode' '$SIM/.uihold'; mkdir -p '" + SD + "' '$SIM/var/lib/ccs' && printf 0 > '$SIM/var/lib/clover/profiles/0/shutdown.txt' && echo clean");
                string setting = "0", s0 = "{\"setting\":{\"display\":0}}", s1 = "{\"setting\":{\"display\":0},\"autoShutdown_initialized\":true}", c0 = "0123456789ABCDEF", c1 = "FEDCBA9876543210";
                var menu = A("json_b64", Convert.ToBase64String(Encoding.ASCII.GetBytes(s1)), "hash", c1, "json_sha256", Sha(s0), "hash_sha256", Sha(c0));
                string Pair() => Raw("cat '" + SD + "/system-save.json'; echo; cat '" + SD + "/system-save.json.hash'; echo; ls -A '" + SD + "' | tr '\\n' ' '").Replace("\r", "").Replace("\n", "|");
                string Staged(params string[] x) => string.Join(" ", new[] { "system-save.json", "system-save.json.hash" }.Concat(x).OrderBy(n => n, StringComparer.Ordinal));
                void Put(string json, string check) => Raw("cd '" + SD + "' && rm -f system-save.json.ccs-new system-save.json.hash.ccs-new system-save.json.ccs-old && printf '%s' '" + json + "' > system-save.json && printf '%s' '" + check + "' > system-save.json.hash && echo put");
                string Flag() => Raw("[ -e '$SIM/var/startmcp.flag' ] && echo present || echo absent");
                Exception bgErr = null; Dictionary<string, object> bgRes = null;
                System.Threading.Thread Start(Func<Dictionary<string, object>> f) { bgErr = null; bgRes = null; var t = new System.Threading.Thread(() => { try { bgRes = f(); } catch (Exception e) { bgErr = e; } }); t.Start(); return t; }
                string[] Held() { for (int i = 0; i < 150; i++) { var h = Raw("cat '$SIM/.held' 2>/dev/null"); if (h.Length > 0) return h.Split(' '); System.Threading.Thread.Sleep(200); } throw new Exception("the request did not reach the place it is held at"); }
                void Hold(string mode) => Raw("rm -f '$SIM/.held'; : > '$SIM/.hold'; printf '%s' '" + mode + "' > '$SIM/.mvmode'; echo held");
                void Begin(string word) { for (int i = 0; ; i++) { try { o.RequestBegin(word); return; } catch (OpException e) when (e.Code == "request-outstanding" && i < 50) { System.Threading.Thread.Sleep(200); } } }   // (a process that was just ended is gone a moment later)
                void Outstanding(string what, string word)
                {
                    var before = Pair() + "|" + Flag() + "|" + Raw("cat '$SIM/tmp/ccs/menu-paused' 2>/dev/null | tr '\\n' ' '");
                    T.Eq("request-outstanding", T.Code(() => o.RequestBegin(W4), what + ": begin"), what + ": no later operation begins while it runs");
                    T.Eq("request-outstanding", T.Code(() => o.MenuResume("studio-a1", word), what + ": resume"), what + ": the menu is never started while it runs");
                    T.Eq("request-outstanding", T.Code(() => o.MenuPause("studio-a2", "fedcba9876543210", word), what + ": pause"), what + ": a later pause is not answered while it runs");
                    T.Eq("request-outstanding", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu, word), what + ": set"), what + ": a later write does nothing while it runs");
                    T.Eq("dir", o.MenuSaveRead()["folder"] as string, what + ": reading stays possible"); o.MenuState();
                    T.Eq(before, Pair() + "|" + Flag() + "|" + Raw("cat '$SIM/tmp/ccs/menu-paused' 2>/dev/null | tr '\\n' ' '"), what + ": none of them changed anything");
                    T.Eq(word, Raw("cat '" + FN + "'"), what + ": the operation's word is as it was");
                }
                // no operation began: a request does nothing; then the word of the operation that began last is the only one acted on
                T.Eq("request-superseded", T.Code(() => o.MenuPause("studio-a1", null, W1), "no word"), "no operation began on this console: a request does nothing");
                T.True((bool)o.RequestBegin(W1)["begun"], "begun"); T.Eq(W1, Raw("cat '" + FN + "'"), "its word, in the console's memory");
                T.True((bool)o.MenuPause("studio-a1", null, W1)["already"], "its own request is answered (nothing runs: paused already)");
                o.RequestBegin(W2); T.Eq("request-superseded", T.Code(() => o.MenuPause("studio-a1", null, W1), "given up"), "a request of the operation that was given up does nothing");
                T.Eq("request-superseded", T.Code(() => o.AutoShutdownSet("3600", Sha(setting), "on", "none", null, W1), "given up: set"), "nor does its write"); T.Eq("0", Raw("cat '$SIM/var/lib/clover/profiles/0/shutdown.txt'"), "nothing written");
                // what cannot be established is refused: the lock's place taken by a link
                Raw("rm -f '" + LK + "' && printf '" + Sentinel.TrimEnd('\n') + "' > '$SIM/owner-file' && ln -s '$SIM/owner-file' '" + LK + "' && echo linked");
                T.Eq("request-guard", T.Code(() => o.RequestBegin(W3), "lock link"), "a link at the lock's place: refused"); T.Eq("request-guard", T.Code(() => o.MenuResume("studio-a1", W2), "lock link: resume"), "and every request with it");
                T.Eq(Sentinel.TrimEnd('\n'), Raw("cat '$SIM/owner-file'"), "the link's target unchanged"); Raw("rm -f '" + LK + "' '$SIM/owner-file' && echo unlinked");
                // a stand-in mv and sync in the shell's own place hold the write where it is told to wait (after its checks and staging before
                // the save is moved, between the two moves, after both before its last step); the console's own mv and sync do the rest. A
                // stand-in for hakchi's uistop ends the stand-in menu's processes and is held before it ends. Each writes the shell's and its
                // own process number, so the shell alone can be ended (as a transport ends a command) while what it started goes on (held, it
                // moves into a session of its own: WSL ends what is left of a session whose first process ended, which a console does not)
                var stubbed = Raw(string.Join("\n", "for a in sync hakchi mv; do mv \"$SIM/.bin/$a\" \"$SIM/.bin/$a.console\" || exit 9; done", "cat > '$SIM/.bin/mv' <<'X'", "#!/bin/sh", "m=$(cat '$SIM/.mvmode' 2>/dev/null); s=; t=", "for a in \"$@\"; do s=$t; t=$a; done",
                                     "case \"$m:$s,$t\" in", "hold1:*.json.ccs-new,*/system-save.json|hold2:*.hash.ccs-new,*/system-save.json.hash)",
                                     "  exec /usr/bin/setsid /bin/sh -c 'echo \"$0 $$\" > \"$1/.held\"; exec >/dev/null 2>&1 </dev/null; while [ -e \"$1/.hold\" ]; do \"$1/.bin/usleep\" 100000; done; shift; exec \"$@\"' \"$PPID\" '$SIM' '$SIM/.bin/mv.console' \"$@\";;",
                                     "esac", "exec '$SIM/.bin/mv.console' \"$@\"", "X",
                                     "cat > '$SIM/.bin/sync' <<'X'", "#!/bin/sh", "if [ \"$(cat '$SIM/.mvmode' 2>/dev/null)\" = hold3 ]; then echo \"$PPID $$\" > '$SIM/.held'; while [ -e '$SIM/.hold' ]; do '$SIM/.bin/usleep' 100000; done; fi",
                                     "exec '$SIM/.bin/sync.console' \"$@\"", "X",
                                     "cat > '$SIM/.bin/hakchi' <<'X'", "#!/bin/sh", "if [ \"$1\" = uistop ] && [ -e '$SIM/.uihold' ]; then '$SIM/.bin/rm' -rf '$SIM/proc/101' '$SIM/proc/102'",
                                     "  exec /usr/bin/setsid /bin/sh -c 'echo \"$0 $$\" > \"$1/.held\"; exec >/dev/null 2>&1 </dev/null; while [ -e \"$1/.hold\" ]; do \"$1/.bin/usleep\" 100000; done; exit 0' \"$PPID\" '$SIM'; fi",
                                     "exec '$SIM/.bin/hakchi.console' \"$@\"", "X",
                                     "chmod 755 '$SIM/.bin/mv' '$SIM/.bin/sync' '$SIM/.bin/hakchi' && echo stubbed")); T.True(stubbed.EndsWith("stubbed"), "the stand-ins are in place, the console's own programs beside them: " + stubbed);
                try
                {
                    // 1. the write of the menu's save, held at each place and then let go: nothing gets past it, and it ends whole
                    foreach (var (mode, at) in new[] { ("hold1", s0 + "|" + c0 + "|" + Staged("system-save.json.ccs-new", "system-save.json.ccs-old", "system-save.json.hash.ccs-new")),
                                                       ("hold2", s1 + "|" + c0 + "|" + Staged("system-save.json.ccs-old", "system-save.json.hash.ccs-new")), ("hold3", s1 + "|" + c1 + "|" + Staged()) })
                    {
                        Put(s0, c0); Begin(W1); Hold(mode);
                        var t = Start(() => o2.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu, W1)); Held();
                        T.Eq(at, Pair(), mode + ": held exactly there");
                        Outstanding(mode, W1);
                        Raw("rm -f '$SIM/.hold' && echo go"); t.Join();
                        T.True(bgErr == null && bgRes != null && (bool)bgRes["match"], mode + ": let go, it ends whole and answers: " + bgErr);
                        T.Eq(s1 + "|" + c1 + "|" + Staged(), Pair(), mode + ": the pair whole, nothing staged left");
                        Begin(W2); T.Eq("request-superseded", T.Code(() => o.MenuResume("studio-a1", W1), mode + ": earlier word"), mode + ": once it has ended the next operation begins, and the earlier one's requests do nothing");
                    }
                    // 2. its shell ended while what it started still runs (the answer never comes): still outstanding until that has ended too.
                    //    Let go, that last step still happens (exactly its one move); ended as well, nothing more is written. Either way the
                    //    next operation begins only then, finds exactly this change's pair or the pair as it was, and makes it whole
                    foreach (var (mode, child, left) in new[] { ("hold1", "go", s1 + "|" + c0 + "|" + Staged("system-save.json.ccs-old", "system-save.json.hash.ccs-new")), ("hold2", "go", s1 + "|" + c1 + "|" + Staged("system-save.json.ccs-old")),
                                                                ("hold1", "end", s0 + "|" + c0 + "|" + Staged("system-save.json.ccs-new", "system-save.json.ccs-old", "system-save.json.hash.ccs-new")),
                                                                ("hold2", "end", s1 + "|" + c0 + "|" + Staged("system-save.json.ccs-old", "system-save.json.hash.ccs-new")) })
                    {
                        var what = mode + ", shell ended, its step " + (child == "go" ? "let go" : "ended too");
                        Put(s0, c0); Begin(W1); Hold(mode);
                        var t = Start(() => o2.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu, W1)); var ids = Held(); var at = Pair();
                        Raw("kill -9 " + ids[0] + "; echo ended"); t.Join(); T.True(bgErr is OpException oe && oe.Code == "shell-error", what + ": no answer of its own: " + bgErr);
                        Outstanding(what, W1);
                        T.Eq(at, Pair(), what + ": as it was held");
                        Raw(child == "go" ? "rm -f '$SIM/.hold' && echo go" : "kill -9 " + ids[1] + "; rm -f '$SIM/.hold'; echo ended"); Begin(W2);
                        T.Eq(left, Pair(), what + ": what it left");
                        T.True((bool)o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu, W2)["match"], what + ": the same change again, by the operation that began after it ended");
                        T.Eq(s1 + "|" + c1 + "|" + Staged(), Pair(), what + ": made whole, nothing staged left");
                    }
                    Raw("rm -f '$SIM/.mvmode' && echo plain");
                    // 3. the pause: hakchi's uistop has ended the menu and its manager and still runs. A later pause is not answered "already",
                    //    nothing is written and the menu is never started, until that stop has ended; then its token is on the mark
                    void Running() => Raw("mkdir -p '$SIM/proc/101' '$SIM/proc/102' && echo clover-mcp > '$SIM/proc/101/comm' && echo ReedPlayer-Clov > '$SIM/proc/102/comm' && rm -f '$SIM/tmp/ccs/menu-paused' '$SIM/var/startmcp.flag' '$SIM/.held' && : > '$SIM/.hold' && : > '$SIM/.uihold' && echo running");
                    Running(); Begin(W1); var tp = Start(() => o2.MenuPause("studio-a1", "0123456789abcdef", W1)); Held();
                    var st = o.MenuState(); T.True(!(bool)st["manager"] && !(bool)st["menu"] && (bool)st["paused_here"] && (string)st["paused_by"] == "studio-a1" && st["paused_token"] == null, "the stop has ended both and still runs: the mark without its token");
                    Outstanding("the stop still runs", W1);
                    Raw("rm -f '$SIM/.hold' && echo go"); tp.Join(); T.True(bgErr == null && (bool)bgRes["paused"], "let go, the pause ends and answers: " + bgErr);
                    T.Eq("0123456789abcdef", o.MenuState()["paused_token"] as string, "its token on the mark");
                    Begin(W2); var rs = o.MenuResume("studio-a1", W2); T.Eq("present", Flag(), "once it has ended, the next operation's restart is written for hakchi"); T.True(!(bool)rs["already"], "asked to start");
                    // 4. that stop's shell ended (no answer, no token), then the stop itself: the next operation begins and starts the menu
                    Running(); Begin(W1); tp = Start(() => o2.MenuPause("studio-a1", "0123456789abcdef", W1)); var pid = Held();
                    Raw("kill -9 " + pid[0] + "; echo ended"); tp.Join(); T.True(bgErr is OpException pe && pe.Code == "shell-error", "the pause's shell ended: no answer of its own: " + bgErr);
                    Outstanding("the pause's shell ended, its stop still runs", W1);
                    Raw("kill -9 " + pid[1] + "; echo ended"); Begin(W2);
                    st = o.MenuState(); T.True(!(bool)st["manager"] && (bool)st["paused_here"] && (string)st["paused_by"] == "studio-a1" && st["paused_token"] == null, "ended before it finished: the mark stays, without a token");
                    T.Eq("not-ours", T.Code(() => o.MenuResume("studio-a2", W2), "another"), "another operation's pause is still never started");
                    rs = o.MenuResume("studio-a1", W2); T.Eq("present", Flag(), "the operation that established its end starts the menu again");
                }
                finally { Raw("rm -f '$SIM/.mvmode' '$SIM/.hold' '$SIM/.held' '$SIM/.uihold'; for a in mv sync hakchi; do mv -f \"$SIM/.bin/$a.console\" \"$SIM/.bin/$a\"; done; echo restored"); }
                Raw("rm -rf '$SIM/proc' '$SIM/var/lib/clover' '$SIM/tmp/ccs' '$SIM/var/startmcp.flag' && echo cleaned");
            });

            T.Add("fidelity", "one request at a time: the caller ends while a later request is being decided, and a step it started only then still acts: the later request does nothing until that step has ended", () =>
            {
                var o = Ops(); var o2 = Ops(); string Sha(string t) => ConsoleOps.Sha(Encoding.ASCII.GetBytes(t));
                const string W1 = "1111111111111111", W2 = "2222222222222222";
                const string SD = "$SIM/var/lib/clover/profiles/0/home-menu/save", FN = "$SIM/tmp/ccs/request.fence";
                const string Clear = "rm -f '$SIM/.hold' '$SIM/.hold2' '$SIM/.held' '$SIM/.held2' '$SIM/.fhold' '$SIM/.fheld' '$SIM/.flockprog'";
                Raw("rm -rf '$SIM/proc' '$SIM/var/lib/clover' '$SIM/var/lib/ccs/auto-shutdown' '$SIM/tmp/ccs' '$SIM/var/startmcp.flag'; " + Clear + "; mkdir -p '" + SD + "' '$SIM/var/lib/ccs' && printf 0 > '$SIM/var/lib/clover/profiles/0/shutdown.txt' && echo clean");
                string setting = "0", s0 = "{\"setting\":{\"display\":0}}", s1 = "{\"setting\":{\"display\":0},\"autoShutdown_initialized\":true}", c0 = "0123456789ABCDEF", c1 = "FEDCBA9876543210";
                var menu = A("json_b64", Convert.ToBase64String(Encoding.ASCII.GetBytes(s1)), "hash", c1, "json_sha256", Sha(s0), "hash_sha256", Sha(c0));
                string Pair() => Raw("cat '" + SD + "/system-save.json'; echo; cat '" + SD + "/system-save.json.hash'; echo; ls -A '" + SD + "' | tr '\\n' ' '").Replace("\r", "").Replace("\n", "|");
                string Staged(params string[] x) => string.Join(" ", new[] { "system-save.json", "system-save.json.hash" }.Concat(x).OrderBy(n => n, StringComparer.Ordinal));
                string Flag() => Raw("[ -e '$SIM/var/startmcp.flag' ] && echo present || echo absent");
                string[] At(string file) { for (int i = 0; i < 150; i++) { var h = Raw("cat '$SIM/" + file + "' 2>/dev/null"); if (h.Length > 0) return h.Split(' '); System.Threading.Thread.Sleep(200); } throw new Exception("nothing reached the place it is held at (" + file + ")"); }
                bool Alive(string pid) => Raw("kill -0 " + pid + " 2>/dev/null && echo alive || echo ended") == "alive";
                void Gone(string pid) { for (int i = 0; i < 150; i++) { if (!Alive(pid)) return; System.Threading.Thread.Sleep(200); } throw new Exception("process " + pid + " did not end"); }
                System.Threading.Thread Bg(Action a, Exception[] box) { box[0] = null; var t = new System.Threading.Thread(() => { try { a(); } catch (Exception e) { box[0] = e; } }); t.Start(); return t; }
                Dictionary<string, object> Told(string what, Func<Dictionary<string, object>> f) { try { return f(); } catch (OpException e) { throw new Exception(what + " (" + e.Code + ")", e); } }
                void Begin(string word, string what) { for (int i = 0; ; i++) { try { o.RequestBegin(word); return; } catch (OpException e) when (e.Code == "request-outstanding" && i < 50) { System.Threading.Thread.Sleep(200); } catch (OpException e) { throw new Exception(what + ": an operation could not begin (" + e.Code + ")", e); } } }   // (a process that was just ended is gone a moment later)
                // Stand-ins in the shell's own place. mv: the write's first move waits (.hold) and so does its second (.hold2), each in a
                // process of its own that tells the shell's and its own number and outlives the shell (as on a console; in a session of its
                // own because WSL ends what is left of a session whose first process ended). flock: the lock program named in .flockprog
                // (the console's own by default), and while .fhold is there the request's own "flock -n 9" waits before the kernel is asked:
                // the later request is then inside its guard, and nothing about the lock is decided yet
                var stubbed = Raw(string.Join("\n", "for a in flock mv; do mv \"$SIM/.bin/$a\" \"$SIM/.bin/$a.console\" || exit 9; done", "cat > '$SIM/.bin/mv' <<'X'", "#!/bin/sh", "s=; t=", "for a in \"$@\"; do s=$t; t=$a; done",
                                     "case \"$s,$t\" in", "*.json.ccs-new,*/system-save.json) n=;;", "*.hash.ccs-new,*/system-save.json.hash) n=2;;", "*) exec '$SIM/.bin/mv.console' \"$@\";;", "esac",
                                     "exec /usr/bin/setsid /bin/sh -c 'echo \"$0 $$\" > \"$1/.held$2\"; exec >/dev/null 2>&1 </dev/null; while [ -e \"$1/.hold$2\" ]; do \"$1/.bin/usleep\" 100000; done; shift 2; exec \"$@\"' \"$PPID\" '$SIM' \"$n\" '$SIM/.bin/mv.console' \"$@\"", "X",
                                     "cat > '$SIM/.bin/flock' <<'X'", "#!/bin/sh", "p=$(cat '$SIM/.flockprog' 2>/dev/null); [ -n \"$p\" ] || p='$SIM/.bin/flock.console'",
                                     "if [ \"$*\" = '-n 9' ] && [ -e '$SIM/.fhold' ]; then echo \"$PPID\" > '$SIM/.fheld'; while [ -e '$SIM/.fhold' ]; do '$SIM/.bin/usleep' 100000; done; fi",
                                     "exec \"$p\" \"$@\"", "X", "chmod 755 '$SIM/.bin/mv' '$SIM/.bin/flock' && echo stubbed")); T.True(stubbed.EndsWith("stubbed"), "the stand-ins are in place, the console's own programs beside them: " + stubbed);
                try
                {
                    foreach (var (prog, lockName) in new[] { ("", "the console's own flock (util-linux)"), ("$SIM/.hkbin/flock", "hakchi's BusyBox flock") })
                        foreach (var child in new[] { "go", "end" })
                        {
                            var what = lockName + ", the step it started " + (child == "go" ? "let go" : "ended too");
                            Raw(Clear + "; : > '$SIM/.hold'; : > '$SIM/.hold2'; printf '%s' '" + prog + "' > '$SIM/.flockprog'; cd '" + SD + "' && rm -f system-save.json.ccs-new system-save.json.hash.ccs-new system-save.json.ccs-old && printf '%s' '" + s0 + "' > system-save.json && printf '%s' '" + c0 + "' > system-save.json.hash && echo put");
                            Begin(W1, what + ", at the start");
                            // the earlier request: its checks done and the new save staged, held before its first move
                            var aErr = new Exception[1]; var ta = Bg(() => o2.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu, W1), aErr); var first = At(".held");
                            T.Eq(s0 + "|" + c0 + "|" + Staged("system-save.json.ccs-new", "system-save.json.ccs-old", "system-save.json.hash.ccs-new"), Pair(), what + ": the earlier request held before its first move");
                            // the later request is being decided
                            Raw(": > '$SIM/.fhold' && echo armed"); var bErr = new Exception[1]; var tb = Bg(() => o.RequestBegin(W2), bErr); var deciding = At(".fheld");
                            // only now the earlier request's shell goes on to its next step, a process that did not exist when the later request's
                            // check began; then the shell is ended (as a transport ends a command), and that step alone is left
                            Raw("rm -f '$SIM/.hold' && echo go"); var second = At(".held2");
                            T.True(second[0] == first[0] && second[1] != first[1] && deciding[0] != first[0], what + ": the same shell, a step that began after the later request's check did: " + string.Join(" ", first) + " / " + string.Join(" ", second) + " / " + deciding[0]);
                            Raw("kill -9 " + second[0] + "; echo ended"); ta.Join(); Gone(second[0]);
                            T.True(aErr[0] is OpException ae && ae.Code == "shell-error", what + ": the earlier request gives no answer of its own: " + aErr[0]);
                            T.True(!Alive(second[0]) && Alive(second[1]), what + ": its shell has ended, the step it started still runs");
                            var at = Pair(); T.Eq(s1 + "|" + c0 + "|" + Staged("system-save.json.ccs-old", "system-save.json.hash.ccs-new"), at, what + ": between its two moves");
                            // the later request's check goes on: it does nothing
                            Raw("rm -f '$SIM/.fhold' && echo decide"); tb.Join();
                            T.True(bErr[0] is OpException be && be.Code == "request-outstanding", what + ": the later request does not begin: " + bErr[0]);
                            T.Eq(W1, Raw("cat '" + FN + "'"), what + ": the word is as it was");
                            T.Eq("request-outstanding", T.Code(() => o.RequestBegin(W2), what + ": begin again"), what + ": asked again, still not");
                            T.Eq("request-outstanding", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu, W1), what + ": set"), what + ": no write gets past the step that still runs");
                            T.Eq("request-outstanding", T.Code(() => o.MenuResume("studio-a1", W1), what + ": resume"), what + ": the menu is never started while it runs");
                            T.Eq("request-outstanding", T.Code(() => o.MenuPause("studio-a2", "fedcba9876543210", W1), what + ": pause"), what + ": a pause is not answered while it runs");
                            T.True(Alive(second[1]), what + ": the step still runs after all of them"); T.Eq(at + "|absent", Pair() + "|" + Flag(), what + ": none of them changed anything");
                            // that step ends (its one move done, or ended before it): the lock is free at once, and only then the next operation begins
                            Raw(child == "go" ? "rm -f '$SIM/.hold2' && echo go" : "kill -9 " + second[1] + "; rm -f '$SIM/.hold2'; echo ended"); Gone(second[1]); Begin(W2, what + ", after that step ended");
                            T.Eq(child == "go" ? s1 + "|" + c1 + "|" + Staged("system-save.json.ccs-old") : at, Pair(), what + ": what it left");
                            T.Eq("request-superseded", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu, W1), what + ": earlier word"), what + ": a request naming the earlier operation's word does nothing");
                            T.Eq("request-superseded", T.Code(() => o.MenuResume("studio-a1", W1), what + ": earlier word, resume"), what + ": nor does its restart"); T.Eq("absent", Flag(), what + ": the menu was not started");
                            T.True((bool)Told(what + ": the same change again", () => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu, W2))["match"], what + ": the same change again, by the operation that began after it ended");
                            T.Eq(s1 + "|" + c1 + "|" + Staged(), Pair(), what + ": made whole, nothing staged left");
                        }
                    // what cannot be established is refused, and nothing is done: a lock program that fails where nothing is in its way, one
                    // that keeps nothing out, and none at all
                    Raw(Clear + "; printf '#!/bin/sh\\nexit 1\\n' > '$SIM/.fails' && printf '#!/bin/sh\\nexit 0\\n' > '$SIM/.nothing' && chmod 755 '$SIM/.fails' '$SIM/.nothing' && echo made"); Begin(W1, "before the lock programs that establish nothing"); var pair = Pair();
                    foreach (var (prog, name) in new[] { ("$SIM/.fails", "a lock program that always fails"), ("$SIM/.nothing", "a lock program that keeps nothing out"), ("$SIM/.none", "no lock program") })
                    {
                        Raw("printf '%s' '" + prog + "' > '$SIM/.flockprog' && echo set");
                        T.Eq("request-guard", T.Code(() => o.RequestBegin(W2), name + ": begin"), name + ": no operation begins"); T.Eq(W1, Raw("cat '" + FN + "'"), name + ": the word is as it was");
                        T.Eq("request-guard", T.Code(() => o.AutoShutdownSet("keep", Sha(setting), "keep", "keep", menu, W1), name + ": set"), name + ": no write"); T.Eq("request-guard", T.Code(() => o.MenuResume("studio-a1", W1), name + ": resume"), name + ": no restart");
                        T.Eq(pair + "|absent", Pair() + "|" + Flag(), name + ": nothing changed");
                    }
                    Raw("rm -f '$SIM/.flockprog' && echo plain"); T.True((bool)Told("with the console's own lock program again", () => o.RequestBegin(W2))["begun"], "with the console's own lock program again, the next operation begins");
                }
                finally { Raw(Clear + " '$SIM/.fails' '$SIM/.nothing'; for a in mv flock; do mv -f \"$SIM/.bin/$a.console\" \"$SIM/.bin/$a\"; done; echo restored"); }
                Raw("rm -rf '$SIM/proc' '$SIM/var/lib/clover' '$SIM/tmp/ccs' '$SIM/var/startmcp.flag' && echo cleaned");
            });

            T.Add("fidelity", "the disposable folder is removed at the end", () =>
            {
                var sh = Sh(); var sim = sh.Sim; sh.Dispose(); shell = null; skip = "the fidelity folder was removed";
                var psi = new System.Diagnostics.ProcessStartInfo("wsl.exe", "-d Ubuntu -- bash -c \"[ -e " + sim + " ] && echo present || echo absent\"") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                using (var p = System.Diagnostics.Process.Start(psi)) { var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); T.True(o.Contains("absent"), "removed: " + o); }
            });
        }
    }
}
