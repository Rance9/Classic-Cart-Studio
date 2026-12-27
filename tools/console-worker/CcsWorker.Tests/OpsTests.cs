// Classic Cart Studio console transport worker tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The operations over a scripted shell: the exact command text of each (a change to any template fails here first), the parse of
// recorded outputs in the console's formats, the path policy, the source policy and the module archive.
using CcsWorker.Ops;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsWorker.Tests
{
    static class OpsTests
    {
        /// <summary>a stand-in package for the scripted shell (its bytes are pinned for that ConsoleOps only; the shipped pins are the real
        /// builds: tools/companion/test_ccs_install.py keeps ConsolePath.MethodPackages equal to build_images.METHOD_SHAS)</summary>
        static readonly byte[] TestHmod = Encoding.ASCII.GetBytes("a stand-in CCS Mod package (tests only)");
        static ConsoleOps PinnedOps(CcsWorker.Shell.IConsoleShell s) => new ConsoleOps(s, null) { MethodPins = new Dictionary<string, string> { { "ccs-mod", ConsoleOps.Sha(TestHmod) }, { "ccs-nucleus", new string('9', 64) } } };
        static Tuple<int, string, string> Uninstalled(ref bool installed) { installed = false; return R(0, "uninstalling ccs-mod...\nresult remove ok keep\npackage ccs-mod uninstalled\n"); }

        static Dictionary<string, object> A(params object[] kv) { var d = new Dictionary<string, object>(); for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1]; return d; }
        static Tuple<int, string, string> R(int c, string o = "", string e = "") => Tuple.Create(c, o, e);
        const string Chain3 = "for q in '/var/lib/ccs' '/var/lib/ccs/pkg' '/var/lib/ccs/pkg/v'; do if [ -L \"$q\" ] || [ ! -d \"$q\" ]; then echo 'parent-not-folder' >&2; exit 4; fi; done; ";
        const string ChainCcs = "for q in '/var/lib/ccs'; do if [ -L \"$q\" ] || [ ! -d \"$q\" ]; then echo 'parent-not-folder' >&2; exit 4; fi; done; ";
        const string ChainVarLib = "for q in '/var/lib'; do if [ -L \"$q\" ] || [ ! -d \"$q\" ]; then echo 'parent-not-folder' >&2; exit 4; fi; done; ";
        static readonly string H1 = new string('a', 64), H2 = new string('b', 64);

        static void Golden(ScriptedShell s, int i, string want) { T.True(s.Commands.Count > i, "command " + i + " ran"); if (s.Commands[i] != want) throw new Exception("command " + i + " differs:\n  want: " + want + "\n  got:  " + s.Commands[i]); }

        public static void Register()
        {
            T.Add("ops", "path policy: plain absolute paths inside the read and write places only", () =>
            {
                foreach (var bad in new[] { null, "", "var/lib/ccs/x", "/var/lib/ccs/../x", "/var/lib/ccs/./x", "/var/lib/ccs//x", "/var/lib/ccs/x/", "/var/lib/ccs/a b", "/var/lib/ccs/a'b", "/var/lib/ccs/a;b",
                                             "/var/lib/ccs/$x", "/var/lib/ccs/a\nb", "/var/lib/ccsX/a", "/etc/passwd", "/var/saves/x", "/usr/share/games/x", "/var/lib/hakchi/rootfs/etc/x", "/var/lib/ccs/" + new string('a', 520) })
                    T.Eq("path-refused", T.Code(() => ConsolePath.Write(bad), "write " + bad), "write " + bad);
                foreach (var ok in new[] { "/var/lib/ccs", "/var/lib/ccs/pkg/0123456789abcdef.00112233/bin/x", "/tmp/ccs", "/tmp/ccs/hmod-1/a.hmod" }) T.Eq(ok, ConsolePath.Write(ok), "write " + ok);
                foreach (var ok in new[] { "/var/lib/hakchi/hmod/uninstall-ccs-home", "/var/lib/hakchi/rootfs/etc/init.d/S81clover-mcp", "/etc/init.d/S81clover-mcp", "/var/version", "/var/lib",
                                           "/var/lib/hakchi/rootfs/bin/ccs-mod", "/var/lib/hakchi/rootfs/etc/ccs/mod/FILES", "/var/lib/hakchi/rootfs/etc/preinit.d/p7060_ccsnucleus" }) T.Eq(ok, ConsolePath.Read(ok), "read " + ok);
                foreach (var bad in new[] { "/var/lib/hakchi/rootfs/bin/ccs-mod", "/var/lib/hakchi/rootfs/etc/ccs/mod/FILES" }) T.Eq("path-refused", T.Code(() => ConsolePath.Write(bad), "write " + bad), "the method's files are read, never written: " + bad);
                foreach (var bad in new[] { "/var/lib/hakchi/rootfs/etc/passwd", "/etc/shadow", "/var/lib/clover", "/var/saves", "/" }) T.Eq("path-refused", T.Code(() => ConsolePath.Read(bad), "read " + bad), "read " + bad);
                T.Eq("path-refused", T.Code(() => ConsolePath.Write("/var/lib/hakchi/hmod/uninstall-ccs-home"), "hakchi's list is read only"), "hakchi's list");
                // hakchi's game storage (the review of Original Menu's folder entries): read, never written, and nothing beside it
                foreach (var ok in new[] { "/var/lib/hakchi/games", "/var/lib/hakchi/games/nes-usa", "/var/lib/hakchi/games/nes-usa/000/CLV-S-70002/CLV-S-70002.desktop", "/media/hakchi/games",
                                           "/media/hakchi/games/nes-usa/071/CLV-G-AAAAB" }) { T.Eq(ok, ConsolePath.Read(ok), "read " + ok); T.Eq("path-refused", T.Code(() => ConsolePath.Write(ok), "write " + ok), "game storage is read only: " + ok); }
                foreach (var bad in new[] { "/var/lib/hakchi", "/var/lib/hakchi/gamesx", "/var/lib/hakchi/games/../x", "/var/lib/hakchi/games/nes-usa/000/CLV-X Y", "/media/hakchi", "/media/hakchi/x", "/media/hakchi/gamesx", "/media/hakchi/games/./x" })
                    T.Eq("path-refused", T.Code(() => ConsolePath.Read(bad), "read " + bad), "read " + bad);
            });

            T.Add("ops", "stat, list, sha256, read, df: exact command text and the parse of the console's output", () =>
            {
                var s = new ScriptedShell(); var ops = new ConsoleOps(s, null);
                s.Answer = (c, i) => R(0, "link\n../elsewhere\n"); var st = ops.Stat("/var/lib/ccs/pkg/current");
                Golden(s, 0, "p='/var/lib/ccs/pkg/current'; if [ -L \"$p\" ]; then echo link; readlink \"$p\"; elif [ -d \"$p\" ]; then echo dir; elif [ -f \"$p\" ]; then echo file; wc -c < \"$p\"; elif [ -e \"$p\" ]; then echo other; else echo none; fi");
                T.Eq("link", st["type"] as string, "type"); T.Eq("../elsewhere", st["target"] as string, "target");
                s.Answer = (c, i) => R(0, "file\n    1234\n"); st = ops.Stat("/var/lib/ccs/x"); T.Eq("file", st["type"] as string, "file"); T.Eq(1234L, (long)st["size"], "size (BusyBox pads wc)");
                s.Answer = (c, i) => R(0, "none\n"); T.Eq("none", ops.Stat("/var/lib/ccs/y")["type"] as string, "none");
                s.Answer = (c, i) => R(0, "folder\n.\n..\n0123456789abcdef.00112233\ncurrent\nsomeone-elses\n"); var ls = ops.List("/var/lib/ccs/pkg");
                Golden(s, 3, "p='/var/lib/ccs/pkg'; if [ -L \"$p\" ]; then echo not-a-folder; exit 3; elif [ -d \"$p\" ]; then echo folder; ls -1a \"$p\"; elif [ -e \"$p\" ]; then echo not-a-folder; exit 3; else echo none; fi");
                T.True(((List<object>)ls["names"]).SequenceEqual(new object[] { "0123456789abcdef.00112233", "current", "someone-elses" }), "names"); T.Eq(true, (bool)ls["exists"], "exists");
                s.Answer = (c, i) => R(0, "none\n"); ls = ops.List("/var/lib/ccs/pkg"); T.Eq(0, ((List<object>)ls["names"]).Count, "absent: no names"); T.Eq(false, (bool)ls["exists"], "absent");
                s.Answer = (c, i) => R(3, "not-a-folder\n"); T.Eq("not-a-folder", T.Code(() => ops.List("/var/lib/ccs/pkg/current"), "a link"), "not a folder");
                s.Answer = (c, i) => R(0, H1 + "  /var/lib/ccs/a\n- /var/lib/ccs/b\n"); var hs = (Dictionary<string, object>)ops.Sha256(new List<object> { "/var/lib/ccs/a", "/var/lib/ccs/b" })["hashes"];
                Golden(s, 6, "for p in '/var/lib/ccs/a' '/var/lib/ccs/b'; do if [ -f \"$p\" ] && [ ! -L \"$p\" ]; then sha256sum \"$p\" || echo \"- $p\"; else echo \"- $p\"; fi; done");
                T.Eq(H1, hs["/var/lib/ccs/a"] as string, "hash a"); T.True(hs["/var/lib/ccs/b"] == null, "b not a regular file");
                s.Answer = (c, i) => R(0, "{\"x\":1}\n"); var rd = ops.Read("/var/lib/ccs/x", 100);
                Golden(s, 7, "p='/var/lib/ccs/x'; if [ -f \"$p\" ] && [ ! -L \"$p\" ]; then n=$(wc -c < \"$p\"); if [ \"$n\" -gt 100 ]; then echo \"$n\" >&2; exit 4; fi; cat \"$p\"; else exit 3; fi");
                T.Eq("{\"x\":1}\n", Encoding.UTF8.GetString(Convert.FromBase64String((string)rd["b64"])), "content"); T.Eq(8L, (long)rd["size"], "size");
                s.Answer = (c, i) => R(4, "", "5000"); T.Eq("too-large", T.Code(() => ops.Read("/var/lib/ccs/x", 100), "too large"), "too large");
                s.Answer = (c, i) => R(0, "Filesystem           1K-blocks      Used Available Use% Mounted on\n/dev/mapper/a-very-long-device-name\n                        123456     23456    100000  19% /var/lib\n");
                var df = ops.Df("/var/lib"); Golden(s, 9, "df -k '/var/lib'");
                T.Eq(102400000L, (long)df["free_bytes"], "free bytes"); T.Eq(126418944L, (long)df["total_bytes"], "total bytes");
                s.Answer = (c, i) => R(0, "Filesystem           1K-blocks      Used Available Use% Mounted on\n/dev/nandc               98304     40000     58304  41% /var/lib\n");
                T.Eq(58304L * 1024, (long)ops.Df("/var/lib")["free_bytes"], "one-line df");
            });

            T.Add("ops", "storage: the layout read as three sections, only the console's own folders measured, each answer complete or refused", () =>
            {
                var s = new ScriptedShell(); var o = new ConsoleOps(s, null);
                foreach (var part in new[] { null, "", "all", "use;reboot" }) T.Eq("bad-args", T.Code(() => o.Storage(part, new List<object> { "/var/lib/ccs" }), "part " + part), "part " + part);
                foreach (var bad in new object[] { "/", "/var/lib", "/var/lib/ccs/", "/var/lib/ccsx", "/var/lib/hakchi/games", "/etc", "/media/hakchi/../x", "/media/../hakchi", "/mnt/./hakchi", "/media/x/../hakchi", "/media/a b/hakchi", "/media/a'b/hakchi", "/media/x/y/z/hakchi", "/tmp/hakchi", null, 5 })
                    T.Eq("bad-args", T.Code(() => o.Storage("use", new List<object> { bad }), "root " + bad), "root " + bad);
                T.Eq("bad-args", T.Code(() => o.Storage("use", new List<object>()), "no roots"), "no roots");
                T.Eq("bad-args", T.Code(() => o.Storage("use", Enumerable.Repeat((object)"/var/lib/ccs", 9).ToList()), "nine roots"), "at most eight roots");
                T.Eq(0, s.Commands.Count, "nothing ran for bad arguments");
                s.Answer = (c, i) => R(0, "#P\nmajor minor  #blocks  name\n\n  93        0     524288 nand\n  93        8     403456 nandc\n#M\n/dev/nandc /var/lib ext4 rw 0 0\n#D\nFilesystem 1K-blocks Used Available Use% Mounted on\n/dev/nandc 396000 120000 255000 32% /var/lib\n#E\n");
                var ly = o.Storage("layout", null);
                Golden(s, 0, "echo '#P'; cat /proc/partitions 2>/dev/null; echo '#M'; cat /proc/mounts 2>/dev/null; echo '#D'; df -k 2>/dev/null; echo '#E'");
                T.True(((List<object>)ly["partitions"]).Contains("  93        8     403456 nandc"), "partition lines kept as read");
                T.True(((List<object>)ly["mounts"]).SequenceEqual(new object[] { "/dev/nandc /var/lib ext4 rw 0 0" }), "mount lines");
                T.Eq(2, ((List<object>)ly["df"]).Count, "df lines");
                foreach (var cut in new[] { "#P\n#M\n#D\n", "#P\n#D\n#M\n#E\n", "", "#M\n#D\n#E\n" })
                { s.Answer = (c, i) => R(0, cut); T.Eq("shell-error", T.Code(() => o.Storage("layout", null), "cut " + cut), "an incomplete or reordered answer: " + cut.Replace("\n", "|")); }
                s.Answer = (c, i) => R(0, c.Contains("'/var/lib/clover'") ? "#U\n1200\t/var/lib/clover/profiles\n1300\t/var/lib/clover\n#E\n" : "#U\n-\n#E\n");
                var n = s.Commands.Count; var use = (Dictionary<string, object>)o.Storage("use", new List<object> { "/var/lib/clover", "/media/hakchi" })["du"];
                Golden(s, n, "p='/var/lib/clover'; echo '#U'; if [ -d \"$p\" ] && [ ! -L \"$p\" ]; then n=; command -v nice >/dev/null 2>&1 && n='nice -n 19'; $n du -x -k -d 1 \"$p\" 2>/dev/null & d=$!; ( sleep 8; kill $d ) </dev/null >/dev/null 2>&1 & w=$!; wait $d; kill $w 2>/dev/null; else echo '-'; fi; echo '#E'");
                T.True(((List<object>)use["/var/lib/clover"]).SequenceEqual(new object[] { "1200\t/var/lib/clover/profiles", "1300\t/var/lib/clover" }), "du lines per root");
                T.True(((List<object>)use["/media/hakchi"]).SequenceEqual(new object[] { "-" }), "a root that is not a folder: answered as such");
                s.Answer = (c, i) => R(0, "#U\n1300\t/var/lib/ccs\n"); T.True(((Dictionary<string, object>)o.Storage("use", new List<object> { "/var/lib/ccs" })["du"])["/var/lib/ccs"] == null, "a cut answer is unknown, not empty");
            });

            T.Add("ops", "the console's menu and its Auto-Shutdown: bad arguments refused before any command; the answers read exactly; each refusal named", () =>
            {
                var s = new ScriptedShell(); var o = new ConsoleOps(s, null);
                foreach (var v in new[] { null, "", "0\n", "01", "1234567", "-1", "1 2", "0;reboot", "3600'" })
                    T.Eq("bad-args", T.Code(() => o.AutoShutdownSet(v, "absent", "off", "none"), "value " + v), "value " + v);
                foreach (var e in new[] { null, "", "ABSENT", new string('a', 63), new string('A', 64), "absent\n" }) T.Eq("bad-args", T.Code(() => o.AutoShutdownSet("0", e, "off", "none"), "expect " + e), "expect " + e);
                foreach (var k in new[] { null, "", "On", "maybe", "off\n" }) T.Eq("bad-args", T.Code(() => o.AutoShutdownSet("0", "absent", k, "none"), "record " + k), "record " + k);
                foreach (var (k, ke) in new[] { ("off", "keep"), ("off", "maybe"), ("off", null), ("keep", "none"), ("keep", "off") }) T.Eq("bad-args", T.Code(() => o.AutoShutdownSet("0", "absent", k, ke), "record " + k + " over " + ke), "the note written only over the note read: " + k + " over " + ke);
                T.Eq("bad-args", T.Code(() => o.AutoShutdownSet("keep", "absent", "keep"), "nothing"), "a change that changes nothing");
                var mOk = new Dictionary<string, object> { ["json_sha256"] = H1, ["hash_sha256"] = H2, ["hash"] = "0123456789ABCDEF", ["json_b64"] = Convert.ToBase64String(Encoding.ASCII.GetBytes("{\"a\":1}")) };
                foreach (var (key, val) in new[] { ("json_sha256", (object)"x"), ("hash_sha256", null), ("hash", "0123456789abcdef"), ("hash", "0123456789ABCDE"), ("json_b64", "%%%"), ("json_b64", ""), ("json_b64", Convert.ToBase64String(new byte[65537])) })
                { var m = new Dictionary<string, object>(mOk) { [key] = val }; T.Eq("bad-args", T.Code(() => o.AutoShutdownSet("keep", "absent", "keep", "keep", m), "menu " + key), "the menu's save in another form: " + key); }
                foreach (var ow in new[] { "", "Studio-1", "-x", "a b", "a'b", new string('a', 41) })
                { T.Eq("bad-args", T.Code(() => o.MenuPause(ow), "owner " + ow), "a pause naming " + ow); T.Eq("bad-args", T.Code(() => o.MenuResume(ow), "owner " + ow), "a restart naming " + ow); }
                foreach (var tk in new[] { "", "0123456789ABCDEF", "0123456789abcde", "0123456789abcdef0", "0123456789abcdeg", "0123456789abcde'" })
                    T.Eq("bad-args", T.Code(() => o.MenuPause("studio-0123abcd", tk), "token " + tk), "a pause token in another form: " + tk);
                T.Eq(0, s.Commands.Count, "nothing ran for bad arguments");
                s.Answer = (c, i) => R(0, "free\nstop\nmenu 1 1\n"); var st = o.MenuState();
                T.True((bool)st["manager"] && (bool)st["menu"] && !(bool)st["paused_here"] && (int)st["manager_count"] == 1, "menu state: both run, not paused here");
                T.True(s.Commands[0].Contains("'/proc'/[0-9]*/comm") && s.Commands[0].Contains("clover-mcp) m=$((m+1));;") && s.Commands[0].Contains("ReedPlayer-Clov*) u=$((u+1));;"), "the menu found by its programs' names in /proc");
                foreach (var bad in new[] { "menu 1 1\n", "free\nmenu 1 1\n", "free\nstop\nmenu x 1\n", "free\nstop\nmenu 1 1 1\n", "maybe\nstop\nmenu 0 0\n", "free\nstop\nmenu -1 0\n", "free\nhalt\nmenu 0 0\n", "held\nmenu 0 0\nstop\n" })
                { s.Answer = (c, i) => R(0, bad); T.Eq("shell-error", T.Code(() => o.MenuState(), "state " + bad), "an answer in another form: " + bad.Replace("\n", "|")); }
                s.Answer = (c, i) => R(0, "paused now\n"); var pz = o.MenuPause(); T.True((bool)pz["paused"] && !(bool)pz["already"], "paused now");
                var pc = s.Commands.Last(); T.True(pc.Contains("hakchi uistop") && pc.IndexOf("printf '%s' '' > \"$p\"", StringComparison.Ordinal) < pc.IndexOf("hakchi uistop", StringComparison.Ordinal) && pc.Contains("'/tmp/ccs/menu-paused'"), "the mark written before hakchi's uistop");
                s.Answer = (c, i) => R(0, "paused now\n"); o.MenuPause("studio-0123abcd");
                T.True(s.Commands.Last().Contains("printf '%s' 'studio-0123abcd' > \"$p\"") && !s.Commands.Last().Contains(">> \"$p\""), "the mark names the operation that paused the menu; no token asked, none added");
                s.Answer = (c, i) => R(0, "paused now\n"); o.MenuPause("studio-0123abcd", "0123456789abcdef"); pc = s.Commands.Last();
                int ui = pc.IndexOf("hakchi uistop", StringComparison.Ordinal), ta = pc.IndexOf("printf '\\n%s\\n' '0123456789abcdef' >> \"$p\"", StringComparison.Ordinal), pn = pc.IndexOf("echo 'paused now'", StringComparison.Ordinal);
                T.True(ui > 0 && ta > ui && pn > ta && pc.IndexOf("exit 5", StringComparison.Ordinal) > pn, "the request's token added to the mark only once the menu and its manager are both gone, before its answer");
                s.Answer = (c, i) => R(0, "held studio-0123abcd\nstop\nmenu 0 0\n"); var sb = o.MenuState();
                T.True((bool)sb["paused_here"] && (string)sb["paused_by"] == "studio-0123abcd" && sb["paused_token"] == null, "menu state: paused here, by that operation; no finished stop's token");
                T.True(s.Commands.Last().Contains("{ read -r o; read -r s; } < \"$p\""), "the mark's name and token: its first two lines");
                s.Answer = (c, i) => R(0, "held studio-0123abcd\nstop 0123456789abcdef\nmenu 0 0\n"); sb = o.MenuState(); T.Eq("0123456789abcdef", sb["paused_token"] as string, "the token of the request whose stop finished");
                foreach (var odd in new[] { "held studio-0123abcd\nstop 0123456789ABCDEF\nmenu 0 0\n", "held studio-0123abcd\nstop 0123\nmenu 0 0\n", "free\nstop 0123456789abcdef\nmenu 1 1\n" })
                { s.Answer = (c, i) => R(0, odd); T.True(o.MenuState()["paused_token"] == null, "a token in another form, or none held: none (" + odd.Replace("\n", "|") + ")"); }
                s.Answer = (c, i) => R(0, "held\nstop\nmenu 0 0\n"); sb = o.MenuState(); T.True((bool)sb["paused_here"] && sb["paused_by"] == null, "a mark without a name");
                s.Answer = (c, i) => R(0, "held Not;Ours\nstop\nmenu 0 0\n"); sb = o.MenuState(); T.True((bool)sb["paused_here"] && (string)sb["paused_by"] == "unknown", "a mark in another form is unknown, never a name");
                s.Answer = (c, i) => R(3, "menu 1 0\n" + EntryTests.Holder("kachikachi", 4242, 1234, true, EntryTests.Cmd(EntryTests.NesGame)) + "start 0 0 1\n"); pz = o.MenuPause();
                T.True(!(bool)pz["paused"] && (string)pz["state"] == "program" && (string)pz["kind"] == "game" && (int)pz["screen_count"] == 1, "a game on the TV: not paused, named, nothing ended");
                s.Answer = (c, i) => R(3, "menu 1 0\nscreen clover-kachikac\nstart 0 0 1\n"); pz = o.MenuPause();
                T.True(!(bool)pz["paused"] && (string)pz["state"] == "program" && (string)pz["kind"] == "unclear" && pz["demo"] == null, "an emulator whose launch could not be read: unclear, never called a game someone started, nothing ended");
                s.Answer = (c, i) => R(3, "menu 1 0\nstart 0 0 0\n"); pz = o.MenuPause();
                T.True(!(bool)pz["paused"] && (string)pz["state"] == "not-ready" && pz["kind"] == null, "the manager without its menu and nothing on the screen: still starting, never a game");
                s.Answer = (c, i) => R(3, "menu 1 0\nscreen clover-kachikac\nstart 1 0 1\n"); pz = o.MenuPause();
                T.True((string)pz["state"] == "not-ready" && (bool)pz["restart_pending"], "hakchi's restart request waiting: still starting");
                s.Answer = (c, i) => R(3, "menu 1 0\nstart 0 1 0\n"); pz = o.MenuPause();
                T.True((string)pz["state"] == "not-ready" && (bool)pz["menu_switch"], "a folder switch running: still changing screens");
                s.Answer = (c, i) => R(3); T.Eq("shell-error", T.Code(() => o.MenuPause(), "no state"), "a refusal without its state: unknown, never a game");
                s.Answer = (c, i) => R(5, "menu 1 0\n"); T.Eq("menu-not-paused", T.Code(() => o.MenuPause(), "slow"), "not paused in time");
                s.Answer = (c, i) => R(6); T.Eq("write-failed", T.Code(() => o.MenuPause(), "mark"), "the mark not written");
                s.Answer = (c, i) => R(0, "paused sometime\n"); T.Eq("shell-error", T.Code(() => o.MenuPause(), "odd"), "another answer");
                s.Answer = (c, i) => R(9); T.Eq("not-paused-here", T.Code(() => o.MenuResume(), "not ours"), "not paused here");
                s.Answer = (c, i) => R(10); T.Eq("not-ours", T.Code(() => o.MenuResume("studio-0123abcd"), "another"), "paused by another operation: never started here");
                s.Answer = (c, i) => R(0, "running now\n"); o.MenuResume("studio-0123abcd");
                T.True(s.Commands.Last().Contains("[ \"$o\" = 'studio-0123abcd' ] || exit 10"), "started only when the mark names this operation");
                s.Answer = (c, i) => R(4); T.Eq("not-a-file", T.Code(() => o.MenuResume(), "flag"), "the restart request's place");
                s.Answer = (c, i) => R(0, "not started\n"); var rs = o.MenuResume(); T.True(!(bool)rs["started"] && !(bool)rs["already"], "not started in time");
                T.True(s.Commands.Last().Contains("'/var/startmcp.flag'"), "hakchi's own restart request");
                s.Answer = (c, i) => R(0, "folder dir\nf file " + H1 + " 060\nk file " + H2 + " 157146146012\nend\n"); var rd = o.AutoShutdownRead();
                T.True((string)rd["folder"] == "dir" && (string)rd["file"] == "file" && (string)rd["file_sha256"] == H1 && (string)rd["file_text"] == "0" && (string)rd["record_text"] == "off\n", "the setting and the note read with their bytes");
                s.Answer = (c, i) => R(0, "folder other\nk none\nend\n"); rd = o.AutoShutdownRead(); T.True((string)rd["file"] == "unknown" && (string)rd["record"] == "none", "no profile folder: unknown");
                foreach (var bad in new[] { "folder dir\nf file " + H1 + " 30\nk none\nend\n", "folder dir\nf file " + H1 + " 400\nk none\nend\n", "folder dir\nf file " + H1 + " 060 061\nk none\nend\n", "folder dir\nf none\nk none\n", "f none\nk none\nend\n", "folder dir\nf maybe\nk none\nend\n" })
                { s.Answer = (c, i) => R(0, bad); T.Eq("shell-error", T.Code(() => o.AutoShutdownRead(), "read " + bad), "an answer in another form: " + bad.Replace("\n", "|")); }
                // the menu's own save read through the worker (Studio's review cannot read it as a plain file): its folders first, then each file's bytes
                string saveJ = "{\"a\":1}", saveH = "0123456789ABCDEF";
                Func<string, Tuple<int, string, string>> menuAnswer(string folder, int oldCode, int jsonCode) => c =>
                    c.Contains("for q in") ? R(0, folder + "\n") : c.Contains(".ccs-old'") ? R(oldCode, oldCode == 0 ? saveJ : "") : c.Contains(".json.hash'") ? R(0, saveH) : R(jsonCode, jsonCode == 0 ? saveJ : "");
                int m0 = s.Commands.Count; var ma = menuAnswer("dir", 3, 0); s.Answer = (c, i) => ma(c); var mr = o.MenuSaveRead();
                T.True((string)mr["folder"] == "dir" && (string)mr["json"] == "file" && (string)mr["json_b64"] == Convert.ToBase64String(Encoding.ASCII.GetBytes(saveJ)) && (string)mr["hash"] == "file"
                       && (string)mr["hash_b64"] == Convert.ToBase64String(Encoding.ASCII.GetBytes(saveH)) && (string)mr["old"] == "none" && !mr.ContainsKey("old_b64"), "the save, its check value and no earlier save, with their bytes");
                T.True(s.Commands.Count == m0 + 4 && s.Commands[m0].Contains("'/var/lib/clover/profiles/0/home-menu/save'") && s.Commands.Skip(m0).All(c => !c.Contains(" > ") && !c.Contains("rm ") && !c.Contains("mv ")), "read only: four commands, nothing written");
                ma = menuAnswer("dir", 0, 0); mr = o.MenuSaveRead(); T.Eq("file", mr["old"] as string, "this program's earlier save, kept by its second name, read too");
                foreach (var (code, want) in new[] { (5, "link"), (6, "other"), (4, "large") }) { ma = menuAnswer("dir", 3, code); T.Eq(want, o.MenuSaveRead()["json"] as string, "the save as " + want); }
                ma = menuAnswer("none", 3, 0); m0 = s.Commands.Count; mr = o.MenuSaveRead(); T.True((string)mr["folder"] == "none" && !mr.ContainsKey("json") && s.Commands.Count == m0 + 1, "a missing folder on the way: nothing else read");
                ma = menuAnswer("other", 3, 0); T.Eq("other", o.MenuSaveRead()["folder"] as string, "a folder on the way that is not a real folder");
                ma = menuAnswer("maybe", 3, 0); T.Eq("shell-error", T.Code(() => o.MenuSaveRead(), "folder answer"), "an answer in another form");
                ma = menuAnswer("dir", 3, 9); T.Eq("shell-error", T.Code(() => o.MenuSaveRead(), "file answer"), "a file answer in another form");
                int n0 = s.Commands.Count;
                s.Answer = (c, i) => R(0, "written " + ConsoleOps.Sha(Encoding.ASCII.GetBytes("0")) + " " + ConsoleOps.Sha(Encoding.ASCII.GetBytes("off\n")) + " - -\n"); var w = o.AutoShutdownSet("0", "absent", "off", "none");
                var wc = s.Commands[n0];
                T.True((bool)w["match"] && wc.Contains("printf '%s' '0' > \"$t\"") && wc.Contains("echo 'off' > \"$s\"") && wc.Contains("if [ -e \"$f\" ] || [ -L \"$f\" ]; then exit 8; fi;")
                       && wc.Contains("if [ -e \"$k\" ] || [ -L \"$k\" ]; then exit 11; fi;") && !wc.Contains("exit 12")
                       && wc.IndexOf("exit 3", StringComparison.Ordinal) < wc.IndexOf("printf", StringComparison.Ordinal), "written beside and moved over, only where absent was read (the note too), never while the menu runs");
                s.Answer = (c, i) => R(0, "written " + H1 + " " + H2 + " - -\n"); T.Eq(false, (bool)o.AutoShutdownSet("3600", H1, "on", "off")["match"], "a readback with other bytes: not a match");
                T.True(s.Commands.Last().Contains("if [ \"$1\" != '" + H1 + "' ]; then exit 8; fi;") && s.Commands.Last().Contains("if [ \"$1\" != '" + ConsoleOps.Sha(Encoding.ASCII.GetBytes("off\n")) + "' ]; then exit 11; fi;"), "only over the file and the note read");
                // a note alone (the setting kept as it is): nothing written to the setting, which must still be what was read
                s.Answer = (c, i) => R(0, "written " + H1 + " " + ConsoleOps.Sha(Encoding.ASCII.GetBytes("on\n")) + " - -\n"); w = o.AutoShutdownSet("keep", H1, "on", "off");
                T.True((bool)w["match"] && !s.Commands.Last().Contains("> \"$t\"") && s.Commands.Last().Contains("exit 8"), "the note alone; the setting kept exactly as read");
                // the menu's save with its flag: sent on input, checked by its SHA-256 before it is moved, the earlier save kept by a second name until both moves are done
                var newSave = Encoding.ASCII.GetBytes("{\"a\":1}"); var ms = new Dictionary<string, object>(mOk);
                s.Answer = (c, i) => R(0, "written " + H1 + " - " + ConsoleOps.Sha(newSave) + " " + ConsoleOps.Sha(Encoding.ASCII.GetBytes("0123456789ABCDEF")) + "\n"); w = o.AutoShutdownSet("keep", H1, "keep", "keep", ms);
                var mc = s.Commands.Last();
                T.True((bool)w["match"] && mc.Contains("elif [ \"$js\" = '" + H1 + "' ] && [ \"$hs\" = '" + H2 + "' ]; then mw=before;") && mc.Contains("else exit 12; fi;") && mc.Contains("cat > \"$jn\"")
                       && mc.Contains("[ \"$1\" = '" + ConsoleOps.Sha(newSave) + "' ]") && mc.Contains("ln \"$j\" \"$jo\"") && mc.Contains("mv -f \"$jo\" \"$j\"") && s.Inputs.Last() != null && s.Inputs.Last().SequenceEqual(newSave),
                       "the menu's save: only over the save and check value read, the new bytes checked before the move, the earlier save put back when the check value cannot follow");
                // the pair left between its two moves by this change (the new save beside the earlier check value): only the check value this change
                // makes is moved in place; a pair already as this change makes it is left as it is; any other pair is never written
                var chk = ConsoleOps.Sha(Encoding.ASCII.GetBytes("0123456789ABCDEF"));
                T.True(mc.Contains("if [ \"$js\" = '" + ConsoleOps.Sha(newSave) + "' ] && [ \"$hs\" = '" + H2 + "' ]; then mw=half; elif") && mc.Contains("elif [ \"$js\" = '" + ConsoleOps.Sha(newSave) + "' ] && [ \"$hs\" = '" + chk + "' ]; then mw=done;"),
                       "half, before and done told apart by both SHA-256s, half first (a pair whose save is already the new one is only finished)");
                int hb = mc.IndexOf("elif [ $mw = half ]", StringComparison.Ordinal), hd = mc.IndexOf("else cat > /dev/null; rm -f \"$jo\"; fi;", StringComparison.Ordinal);
                var half = hb > 0 && hd > hb ? mc.Substring(hb, hd - hb) : "";
                T.True(half.Contains("mv -f \"$hn\" \"$h\" || { rm -f \"$hn\"; exit 14; }") && !half.Contains("\"$j\"") && half.Contains("rm -f \"$jo\""), "finishing moves only the check value, then lets the earlier save's second name go");
                T.True(mc.Contains("if mv -f \"$jo\" \"$j\"; then rm -f \"$hn\"; exit 13; fi; exit 14;"), "the earlier save put back when the check value cannot follow; when that fails too, said (both new files kept)");
                foreach (var (code, want) in new[] { (3, "menu-running"), (4, "not-a-file"), (8, "setting-changed"), (11, "setting-changed"), (12, "setting-changed"), (6, "write-failed"), (7, "write-failed"), (13, "write-failed"), (14, "menu-save-open") })
                { s.Answer = (c, i) => R(code); T.Eq(want, T.Code(() => o.AutoShutdownSet("0", H1, "off", "on", code >= 12 ? ms : null), "code " + code), "exit " + code); }
            });

            T.Add("ops", "one request at a time: the lock and the operation's word are checked on the console before a request pauses, starts or writes anything", () =>
            {
                var s = new ScriptedShell(); var o = new ConsoleOps(s, null); const string W = "0123456789abcdef";
                foreach (var bad in new[] { null, "", "0123456789ABCDEF", "0123456789abcde", "0123456789abcdef0", "0123456789abcde'" })
                {
                    T.Eq("bad-args", T.Code(() => o.RequestBegin(bad), "begin " + bad), "an operation's word in another form: " + bad);
                    T.Eq("bad-args", T.Code(() => o.MenuPause("studio-0123abcd", null, bad), "pause " + bad), "a pause naming it"); T.Eq("bad-args", T.Code(() => o.MenuResume("studio-0123abcd", bad), "resume " + bad), "a restart naming it");
                    T.Eq("bad-args", T.Code(() => o.AutoShutdownSet("0", "absent", "off", "none", null, bad), "set " + bad), "a write naming it");
                }
                T.Eq(0, s.Commands.Count, "nothing ran for bad arguments");
                // the lock: opened by the request's own shell, which takes the kernel's exclusive lock on that opening in one step and keeps
                // it (everything it starts has the opening too); refused there, an earlier request has not ended, but only where the lock
                // program is shown to work; and a lock that does not keep a second opening out establishes nothing
                const string Lock = "rl='/tmp/ccs/request.lock'; rf='/tmp/ccs/request.fence'; mkdir -p \"${rl%/*}\" 2>/dev/null; ";
                const string Held = "true >> \"$rl\" 2>/dev/null || exit 22; exec 9>>\"$rl\"; flock -n 9 2>/dev/null; rg=$?; if [ $rg -ne 0 ]; then if [ $rg -eq 1 ] && ( exec 8<\"${rl%/*}\" && flock -s -n 8 ) 2>/dev/null; then exit 20; fi; exit 22; fi; if ( exec 8>>\"$rl\" && flock -n 8 ) 2>/dev/null; then exit 22; fi; ";
                const string Named = "rw=''; { read -r rw < \"$rf\"; } 2>/dev/null; [ \"$rw\" = '" + W + "' ] || exit 21; ";
                s.Answer = (c, i) => R(0, "begun\n"); T.True((bool)o.RequestBegin(W)["begun"], "begun"); var bc = s.Commands.Last();
                T.True(bc.StartsWith(Lock) && bc.Contains(Held) && bc.EndsWith("printf '%s\\n' '" + W + "' > \"$rf.new\" && mv -f \"$rf.new\" \"$rf\" || exit 22; echo begun"), "begin: the lock taken, then the word set in one move: " + bc);
                T.True(bc.IndexOf(Held, StringComparison.Ordinal) < bc.IndexOf("printf", StringComparison.Ordinal) && bc.Contains("[ -L \"$rl\" ] || [ -L \"$rf\" ]"), "never through a link, the word only under the lock");
                foreach (var (code, want) in new[] { (20, "request-outstanding"), (22, "request-guard"), (1, "request-guard") }) { s.Answer = (c, i) => R(code); T.Eq(want, T.Code(() => o.RequestBegin(W), "begin " + code), "begin exit " + code); }
                s.Answer = (c, i) => R(0, "something else\n"); T.Eq("request-guard", T.Code(() => o.RequestBegin(W), "begin odd"), "another answer: not begun");
                var ms = new Dictionary<string, object> { ["json_sha256"] = H1, ["hash_sha256"] = H2, ["json_b64"] = Convert.ToBase64String(Encoding.ASCII.GetBytes("{}")), ["hash"] = "0123456789ABCDEF" };
                var calls = new (string name, Action call, string first)[] {
                    ("pause", () => o.MenuPause("studio-0123abcd", "0123456789abcdef", W), "hakchi uistop"), ("resume", () => o.MenuResume("studio-0123abcd", W), "touch \"$f\""),
                    ("set", () => o.AutoShutdownSet("0", H1, "off", "on", ms, W), "sha256sum") };
                foreach (var (name, call, first) in calls)
                {
                    foreach (var (code, want) in new[] { (20, "request-outstanding"), (21, "request-superseded"), (22, "request-guard") }) { s.Answer = (c, i) => R(code); T.Eq(want, T.Code(call, name + " " + code), name + " exit " + code); }
                    var c0 = s.Commands.Last(); int g = c0.IndexOf(Held + Named, StringComparison.Ordinal), scan = c0.IndexOf("'/proc'/[0-9]*/comm", StringComparison.Ordinal), act = c0.IndexOf(first, StringComparison.Ordinal);
                    T.True(c0.StartsWith(Lock) && g > 0 && scan > g && act > scan, name + ": the lock and the word come before the menu is read and before its first step: " + c0);
                    T.True(Regex.Matches(c0, "exec 9>").Count == 1 && !c0.Contains("9>&-") && !c0.Contains("9<&-") && Regex.Matches(c0, "flock -n 9").Count == 1 && !Regex.IsMatch(c0, "flock[^;|&)]* -[a-z]*u") && !c0.Contains("/fd/9") && (c0.IndexOf("/fd/", StringComparison.Ordinal) < 0 || c0.IndexOf("/fd/", StringComparison.Ordinal) > g),
                           name + ": the lock is opened and taken once, never let go before the request ends, and no list of processes decides it (a program's open files are read only once the lock is held, to name what holds the screen)");
                }
            });

            T.Add("ops", "menu-refs: the copies' names checked before any command; the walk's answer read line by line; anything not told apart is not complete", () =>
            {
                var s = new ScriptedShell(); var o = new ConsoleOps(s, null);
                const string N = "pkg/0123456789abcdef.00112233", G = "games/0123456789abcdef.44556677";
                foreach (var bad in new[] { new object[0], new object[] { "pkg/x" }, new object[] { "../pkg/0123456789abcdef.00112233" }, new object[] { N, N }, new object[] { "other/0123456789abcdef.00112233" },
                                            new object[] { N + "'" }, new object[] { "pkg/0123456789abcdef.00112233/x" }, Enumerable.Range(0, 65).Select(i => (object)("pkg/0123456789abcdef." + i.ToString("x8"))).ToArray() })
                    T.Eq("bad-args", T.Code(() => o.MenuRefs(bad.ToList()), "bad names"), "bad names: " + string.Join(",", bad));
                T.Eq(0, s.Commands.Count, "nothing ran for bad names");
                string entry = "/var/lib/hakchi/games/nes-usa/000/CLV-L-A B/CLV-L-A B.desktop", usb = "/media/hakchi/games/nes-usa/CLV-L-C/CLV-L-C.desktop";
                string good = "root\t/var/lib/hakchi\tlisted\nref\t" + N + "\t" + H1 + "\t" + entry + "\nend\t/var/lib/hakchi\nroot\t/media/hakchi\tlisted\nref\t" + G + "\t" + H2 + "\t" + usb + "\nend\t/media/hakchi\ndone\n";
                s.Answer = (c, i) => R(0, good);
                var r = o.MenuRefs(new List<object> { N, G });
                T.True((bool)r["complete"], "complete"); var refs = ((List<object>)r["refs"]).Cast<Dictionary<string, object>>().ToList();
                T.Eq(2, refs.Count, "two entries"); T.Eq(entry, refs[0]["path"] as string, "a path with a space kept whole"); T.Eq(N, refs[0]["name"] as string, "its name"); T.Eq(H2, refs[1]["sha256"] as string, "its hash");
                T.Eq("listed", ((Dictionary<string, object>)r["roots"])["/media/hakchi"] as string, "the USB drive's folder was read");
                var cmd = s.Commands[0];
                T.True(cmd.Contains("'ccs/" + N + "' 'ccs/" + G + "'") && cmd.Contains("for R in '/var/lib/hakchi' '/media/hakchi'; do"), "the names and both roots, quoted, in the command");
                T.True(!Regex.IsMatch(cmd, "\\b(find|grep|awk|sed)\\b"), "only the shell and the stock BusyBox's applets (it has no find or grep)");
                T.True(cmd.Contains("if [ -L \"$n\" ]; then case \"$n\" in *.desktop)") && cmd.Contains("*) k \"$n\";;") && cmd.Contains("elif [ -d \"$n\" ]; then w \"$n\";"), "links are read only as entries, never walked into; any other link is checked");
                T.True(cmd.Contains("done < '/proc/mounts'") && cmd.Contains("SQ='/var/squashfs'") && cmd.Contains("*,ro,*)") && cmd.Contains("realpath"), "a folder link counts as read only inside a root walked here or the system image mounted read-only");
                T.Eq(0, ((List<object>)r["linked"]).Count, "no link reported");
                var incomplete = new Dictionary<string, Tuple<int, string>>
                {
                    { "an unreadable entry", Tuple.Create(0, good.Replace("end\t/var/lib/hakchi\n", "unreadable\t/var/lib/hakchi/games/x.desktop\nend\t/var/lib/hakchi\n")) },
                    { "a folder link whose entries are not read", Tuple.Create(0, good.Replace("end\t/var/lib/hakchi\n", "linked\t/var/lib/hakchi/games/linked\nend\t/var/lib/hakchi\n")) },
                    { "no done line", Tuple.Create(0, good.Replace("done\n", "")) },
                    { "a root that is a link", Tuple.Create(0, good.Replace("root\t/media/hakchi\tlisted", "root\t/media/hakchi\tlink").Replace("end\t/media/hakchi\n", "")) },
                    { "a root that is not a folder", Tuple.Create(0, good.Replace("root\t/media/hakchi\tlisted", "root\t/media/hakchi\tother").Replace("end\t/media/hakchi\n", "")) },
                    { "a listed root that did not end", Tuple.Create(0, good.Replace("end\t/media/hakchi\n", "")) },
                    { "a root missing", Tuple.Create(0, "root\t/var/lib/hakchi\tlisted\nend\t/var/lib/hakchi\ndone\n") },
                    { "a line that cannot be told apart", Tuple.Create(0, good.Replace("done\n", "ref\tpkg/zz\t" + H1 + "\t/x\ndone\n")) },
                    { "a hash that is not one", Tuple.Create(0, good.Replace(H1, "-")) },
                    { "a line after done", Tuple.Create(0, good + "ref\t" + N + "\t" + H1 + "\t/late\n") },
                    { "a failed command", Tuple.Create(1, good) },
                };
                foreach (var kv in incomplete) { s.Answer = (c, i) => R(kv.Value.Item1, kv.Value.Item2); T.Eq(false, (bool)o.MenuRefs(new List<object> { N, G })["complete"], kv.Key); }
                s.Answer = (c, i) => R(0, good.Replace("end\t/var/lib/hakchi\n", "linked\t/var/lib/hakchi/games/linked\nend\t/var/lib/hakchi\n"));
                T.Eq("/var/lib/hakchi/games/linked", string.Join(",", ((List<object>)o.MenuRefs(new List<object> { N })["linked"]).Cast<string>()), "the link is named");
                s.Answer = (c, i) => R(0, "root\t/var/lib/hakchi\tlisted\nend\t/var/lib/hakchi\nroot\t/media/hakchi\tabsent\ndone\n");
                r = o.MenuRefs(new List<object> { N }); T.True((bool)r["complete"] && ((List<object>)r["refs"]).Count == 0, "no USB drive and no entry naming it: complete, nothing named");
            });

            T.Add("ops", "menu-list: one read-only walk; each entry's path, Code, Name and Exec, the profile's folders with saves; anything not told apart is not complete", () =>
            {
                var s = new ScriptedShell(); var o = new ConsoleOps(s, null);
                string e1 = "/var/lib/hakchi/games/nes-usa/000/CLV-P-NAAAE/CLV-P-NAAAE.desktop", e2 = "/var/lib/hakchi/games/nes-usa/001/CLV-H-AB CD/CLV-H-AB CD.desktop";
                string good = "root\t/var/lib/hakchi\tlisted\nentry\t" + e1 + "\tCLV-P-NAAAE\tSuper Mario Bros.\t/bin/clover-kachikachi-wr /usr/share/games/nes/kachikachi/CLV-P-NAAAE/CLV-P-NAAAE.nes\n"
                            + "entry\t" + e2 + "\tCLV-H-ABCDE\tMy Game: Ünïcode\t/bin/sh -c x\nend\t/var/lib/hakchi\nroot\t/media/hakchi\tabsent\nroot\tsystem\tlisted\nend\tsystem\nsave\tCLV-P-NAAAE\ndone\n";
                s.Answer = (c, i) => R(0, good);
                var r = o.MenuList();
                T.True((bool)r["complete"], "complete"); var es = ((List<object>)r["entries"]).Cast<Dictionary<string, object>>().ToList();
                T.Eq(2, es.Count, "two entries"); T.Eq(e2, es[1]["path"] as string, "a path with a space kept whole"); T.Eq("My Game: Ünïcode", es[1]["name"] as string, "its name as written");
                T.Eq("CLV-P-NAAAE", es[0]["code"] as string, "its code"); T.True((es[0]["exec"] as string).StartsWith("/bin/clover-kachikachi-wr "), "its launch line");
                T.Eq("CLV-P-NAAAE", string.Join(",", ((List<object>)r["saves"]).Cast<string>()), "the profile's folder with a save");
                T.Eq(1, s.Commands.Count, "one command"); var cmd = s.Commands[0];
                T.True(!Regex.IsMatch(cmd, "\\b(find|grep|awk|sed)\\b") && cmd.Contains("done < '/proc/mounts'") && cmd.Contains("for g in \"$R/games\" \"$R/rootfs/usr/share/games\"; do"), "the stock BusyBox's shell only; only the menus' games folders");
                T.True(!Regex.IsMatch(cmd, "\\b(rm|mv|cp|mkdir|touch|dd|chmod|ln)\\b") && !cmd.Contains(">'") && !cmd.Contains("> '"), "nothing written");
                var incomplete = new Dictionary<string, Tuple<int, string>>
                {
                    { "an unreadable entry", Tuple.Create(0, good.Replace("end\tsystem\n", "unreadable\t/var/squashfs/usr/share/games/x.desktop\nend\tsystem\n")) },
                    { "a folder link", Tuple.Create(0, good.Replace("end\t/var/lib/hakchi\n", "linked\t/var/lib/hakchi/games/linked\nend\t/var/lib/hakchi\n")) },
                    { "an entry line with a tab in its name", Tuple.Create(0, good.Replace("Super Mario Bros.", "Super\tMario")) },
                    { "no done line", Tuple.Create(0, good.Replace("done\n", "")) },
                    { "the system image missing", Tuple.Create(0, good.Replace("root\tsystem\tlisted\nend\tsystem\n", "")) },
                    { "a listed root that did not end", Tuple.Create(0, good.Replace("end\t/var/lib/hakchi\n", "")) },
                    { "a failed command", Tuple.Create(1, good) },
                };
                foreach (var kv in incomplete) { s.Answer = (c, i) => R(kv.Value.Item1, kv.Value.Item2); T.Eq(false, (bool)o.MenuList()["complete"], kv.Key); }
                var many = "root\t/var/lib/hakchi\tlisted\n" + string.Concat(Enumerable.Range(0, ConsoleOps.MenuListMax + 3).Select(i => "entry\t/var/lib/hakchi/games/g/" + i + ".desktop\tCLV-H-" + i + "\tG\t/x\n"))
                         + "end\t/var/lib/hakchi\nroot\t/media/hakchi\tabsent\nroot\tsystem\tabsent\ndone\n";
                s.Answer = (c, i) => R(0, many); r = o.MenuList();
                T.True(((List<object>)r["entries"]).Count == ConsoleOps.MenuListMax && (long)r["more"] == 3 && !(bool)r["complete"], "past the bound: counted, not listed, not complete");
            });

            T.Add("ops", "sha256: every command, counted whole in UTF-8 bytes as it is sent, stays within MaxCommandBytes (under the 9,000 bytes the console's SSH server takes); 256 of the longest paths, each answered once, in order", () =>
            {
                T.True(ConsoleOps.MaxCommandBytes <= 8192, "the bound is well under the server's 9,000 bytes");
                var s = new ScriptedShell(); s.Answer = (c, i) => R(0, HomeCopyPaths.Answer(c, null));
                const string pre = "/var/lib/ccs/pkg/0123456789abcdef.00112233/roms/";
                var paths = Enumerable.Range(0, 256).Select(i => pre + i.ToString("D3") + new string('r', 512 - pre.Length - 3)).ToList();
                T.True(paths.All(p => p.Length == 512 && ConsolePath.Read(p) == p), "the longest paths the worker takes");
                var hs = (Dictionary<string, object>)new ConsoleOps(s, null).Sha256(paths.Cast<object>().ToList())["hashes"];
                T.Eq(256, hs.Count, "every path answered"); foreach (var p in paths) T.Eq(HomeCopyPaths.HashOf(p), hs[p] as string, "its own hash");
                T.True(s.Commands.All(c => HomeCopyPaths.Bytes(c) <= ConsoleOps.MaxCommandBytes), "every command within the bound: " + string.Join(", ", s.Commands.Select(HomeCopyPaths.Bytes)));
                T.True(s.Commands.SelectMany(HomeCopyPaths.Quoted).SequenceEqual(paths), "the commands together ask for every path once, in order");
                int per = (ConsoleOps.MaxCommandBytes - HomeCopyPaths.Bytes(ConsoleOps.HashCommand(new string[0])) + 1) / 515;   // a quoted 512-character path and its space
                T.Eq((256 + per - 1) / per, s.Commands.Count, "as few commands as the bound allows (" + per + " paths each)");
                T.Eq("bad-args", T.Code(() => new ConsoleOps(s, null).Sha256(Enumerable.Range(0, 257).Select(i => (object)"/var/lib/ccs/a").ToList()), "257"), "more than 256");
                T.Eq("bad-args", T.Code(() => new ConsoleOps(s, null).Sha256(new List<object>()), "none"), "none");
            });

            T.Add("ops", "sha256: the bound is exact: a command of exactly MaxCommandBytes goes as one, one byte more makes two", () =>
            {
                int fixedBytes = HomeCopyPaths.Bytes(ConsoleOps.HashCommand(new string[0])), n = 20, room = ConsoleOps.MaxCommandBytes - fixedBytes - (n - 1);   // the quoted paths' bytes
                const string pre = "/var/lib/ccs/pkg/0123456789abcdef.00112233/";
                List<string> Paths(int extra) => Enumerable.Range(0, n).Select(i => { int len = (i < n - 1 ? room / n : room - (n - 1) * (room / n)) - 2 + (i == n - 1 ? extra : 0); return pre + i.ToString("D2") + new string('f', len - pre.Length - 2); }).ToList();
                foreach (var extra in new[] { 0, 1 })
                {
                    var s = new ScriptedShell(); s.Answer = (c, i) => R(0, HomeCopyPaths.Answer(c, null)); var paths = Paths(extra);
                    var hs = (Dictionary<string, object>)new ConsoleOps(s, null).Sha256(paths.Cast<object>().ToList())["hashes"];
                    T.Eq(n, hs.Count, "every path answered (+" + extra + ")");
                    T.Eq(extra == 0 ? 1 : 2, s.Commands.Count, "commands (+" + extra + ")");
                    if (extra == 0) T.Eq(ConsoleOps.MaxCommandBytes, HomeCopyPaths.Bytes(s.Commands[0]), "exactly the bound");
                    T.True(s.Commands.All(c => HomeCopyPaths.Bytes(c) <= ConsoleOps.MaxCommandBytes), "within the bound");
                }
            });

            T.Add("ops", "sha256: an installed CCS HOME copy's 238 files: present and missing answered exactly as the console says; an answer that leaves a path out is never taken as whole", () =>
            {
                var paths = HomeCopyPaths.Make(238); var missing = new HashSet<string>(paths.Where((p, i) => i % 7 == 3));
                T.True(HomeCopyPaths.Bytes(ConsoleOps.HashCommand(paths)) > 9000, "one command for them all would be past the console's SSH server's limit");
                var s = new ScriptedShell(); s.Answer = (c, i) => R(0, HomeCopyPaths.Answer(c, missing));
                var hs = (Dictionary<string, object>)new ConsoleOps(s, null).Sha256(paths.Cast<object>().ToList())["hashes"];
                T.Eq(238, hs.Count, "every file answered");
                foreach (var p in paths) T.Eq(missing.Contains(p) ? null : HomeCopyPaths.HashOf(p), hs[p] as string, p);
                T.True(s.Commands.Count >= 3 && s.Commands.All(c => HomeCopyPaths.Bytes(c) <= ConsoleOps.MaxCommandBytes), "split under the bound: " + string.Join(", ", s.Commands.Select(HomeCopyPaths.Bytes)));
                // the second command's answer leaves out one of its paths: no answer, whatever the others said
                int k = 0; string left = null;
                s = new ScriptedShell(); s.Answer = (c, i) => { var a = HomeCopyPaths.Answer(c, missing); if (++k == 2) { left = HomeCopyPaths.Quoted(c)[5]; a = string.Concat(a.Split('\n').Where(x => x.Length > 0 && !x.EndsWith(" " + left)).Select(x => x + "\n")); } return R(0, a); };
                var ex = T.Throws<OpException>(() => new ConsoleOps(s, null).Sha256(paths.Cast<object>().ToList()), "a path left out");
                T.Eq("shell-error", ex.Code, "code"); T.True(ex.Message.Contains(left), "names the path: " + ex.Message); T.Eq(2, s.Commands.Count, "no command after it");
            });

            T.Add("ops", "sha256: cancellation is checked before each command: once cancelled nothing more is sent and no answer is given", () =>
            {
                var paths = HomeCopyPaths.Make(238).Cast<object>().ToList(); bool stop = false;
                var s = new ScriptedShell(); s.Answer = (c, i) => { stop = true; return R(0, HomeCopyPaths.Answer(c, null)); };
                T.Throws<OperationCanceledException>(() => new ConsoleOps(s, null, () => stop).Sha256(paths), "cancelled after the first command");
                T.Eq(1, s.Commands.Count, "the first command only");
                s = new ScriptedShell(); s.Answer = (c, i) => R(0, HomeCopyPaths.Answer(c, null));
                T.Throws<OperationCanceledException>(() => new ConsoleOps(s, null, () => true).Sha256(paths), "cancelled before");
                T.Eq(0, s.Commands.Count, "nothing sent");
            });

            T.Add("ops", "sha256: a command that fails ends the request with its error: no part of the answer is kept and no later command is sent", () =>
            {
                var paths = HomeCopyPaths.Make(238).Cast<object>().ToList(); int k = 0;
                var s = new ScriptedShell(); s.Answer = (c, i) => ++k == 2 ? R(1, "", "sh: out of memory") : R(0, HomeCopyPaths.Answer(c, null));
                var ex = T.Throws<OpException>(() => new ConsoleOps(s, null).Sha256(paths), "the second command fails");
                T.Eq("shell-error", ex.Code, "code"); T.True(ex.Message.Contains("out of memory"), "the console's own error: " + ex.Message); T.Eq(2, s.Commands.Count, "no command after it");
                var lost = new ScriptedShell(); int j = 0; lost.Answer = (c, i) => { if (++j == 2) throw new CcsWorker.Shell.ShellLostException("the SSH connection ended (stand-in)"); return R(0, HomeCopyPaths.Answer(c, null)); };
                T.Throws<CcsWorker.Shell.ShellLostException>(() => new ConsoleOps(lost, null).Sha256(paths), "a lost connection stays a lost connection");
            });

            T.Add("ops", "menu-refs at its most (64 copies, each named in the one command) stays within MaxCommandBytes", () =>
            {
                var s = new ScriptedShell(); s.Answer = (c, i) => R(0, "done\n");
                var names = Enumerable.Range(0, 64).Select(i => (object)("games/" + i.ToString("x16") + ".0000002a")).ToList();   // the longer of the two forms
                try { new ConsoleOps(s, null).MenuRefs(names); } catch (OpException) { }
                T.Eq(1, s.Commands.Count, "sent as one command"); T.True(HomeCopyPaths.Bytes(s.Commands[0]) <= ConsoleOps.MaxCommandBytes, "within the bound: " + HomeCopyPaths.Bytes(s.Commands[0]) + " bytes");
                T.True(names.All(n => s.Commands[0].Contains("'ccs/" + n + "'")), "every copy named");
            });

            T.Add("ops", "every command is measured whole before it is sent: one past MaxCommandBytes is refused and never reaches the console", () =>
            {
                var exec = typeof(ConsoleOps).GetMethod("Exec", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var s = new ScriptedShell(); var o = new ConsoleOps(s, null);
                object Run(string c) { try { return exec.Invoke(o, new object[] { c, null, 4096, 2000 }); } catch (System.Reflection.TargetInvocationException e) { throw e.InnerException; } }
                Run("echo " + new string('x', ConsoleOps.MaxCommandBytes - 5)); T.Eq(1, s.Commands.Count, "exactly the bound: sent");
                var ex = T.Throws<InvalidOperationException>(() => Run("echo " + new string('x', ConsoleOps.MaxCommandBytes - 4)), "one byte more");
                T.True(ex.Message.Contains((ConsoleOps.MaxCommandBytes + 1).ToString()), "says its size: " + ex.Message); T.Eq(1, s.Commands.Count, "not sent");
                T.Throws<InvalidOperationException>(() => Run("echo " + new string('é', ConsoleOps.MaxCommandBytes / 2)), "counted in UTF-8 bytes, not characters"); T.Eq(1, s.Commands.Count, "not sent");
            });

            T.Add("ops", "put: a check, then the guarded write (noclobber, real folders on the way), the mode and the hash read back", () =>
            {
                var data = Encoding.UTF8.GetBytes("hello console\n"); var sha = ConsoleOps.Sha(data);
                var s = new ScriptedShell(); s.Answer = (c, i) => c.Contains("cat > ") ? R(0, ConsoleOps.Sha(i) + "  /var/lib/ccs/pkg/v/f\n") : R(0);
                var r = new ConsoleOps(s, null).Put(A("path", "/var/lib/ccs/pkg/v/f", "b64", Convert.ToBase64String(data), "mode", "0755", "sha256", sha));
                var guard = Chain3 + "p='/var/lib/ccs/pkg/v/f'; if [ -e \"$p\" ] || [ -L \"$p\" ]; then echo exists >&2; exit 3; fi; ";
                Golden(s, 0, guard + "exit 0");
                Golden(s, 1, "set -C; " + guard + "cat > \"$p\" || exit 5; chmod 755 \"$p\" || exit 6; sha256sum \"$p\"");
                T.True(T.Same(data, s.Inputs[1]), "the bytes on stdin"); T.Eq(0, s.Inputs[0].Length, "the check has no input");
                T.Eq(sha, r["sha256"] as string, "hash"); T.Eq(true, (bool)r["match"], "match"); T.Eq((long)data.Length, (long)r["bytes"], "bytes");
                s = new ScriptedShell(); s.Answer = (c, i) => R(3, "", "exists");
                T.Eq("exists", T.Code(() => new ConsoleOps(s, null).Put(A("path", "/var/lib/ccs/f", "b64", Convert.ToBase64String(data), "mode", "0644", "sha256", sha)), "exists"), "exists");
                T.Eq(1, s.Commands.Count, "nothing streamed after the check refused");
                s = new ScriptedShell(); s.Answer = (c, i) => R(4, "", "parent-not-folder");
                T.Eq("parent-not-folder", T.Code(() => new ConsoleOps(s, null).Put(A("path", "/var/lib/ccs/f", "b64", Convert.ToBase64String(data), "mode", "0644", "sha256", sha)), "parent"), "parent");
                s = new ScriptedShell(); s.Answer = (c, i) => c.Contains("cat > ") ? R(0, H1 + "  /var/lib/ccs/f\n") : R(0);
                var bad = new ConsoleOps(s, null).Put(A("path", "/var/lib/ccs/f", "b64", Convert.ToBase64String(data), "mode", "0644", "sha256", sha));
                T.Eq(false, (bool)bad["match"], "a damaged readback is reported, not hidden");
                s = new ScriptedShell(); s.Answer = (c, i) => c.Contains("cat > ") ? R(5, "", "No space left on device") : R(0);
                T.Eq("write-failed", T.Code(() => new ConsoleOps(s, null).Put(A("path", "/var/lib/ccs/f", "b64", Convert.ToBase64String(data), "mode", "0644", "sha256", sha)), "full"), "write-failed");
            });

            T.Add("ops", "put sources: only inside the package, the bytes must match the given SHA-256, no command before that", () =>
            {
                var pkg = Path.Combine(Path.GetTempPath(), "ccs-worker-src-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(Path.Combine(pkg, "bin"));
                try
                {
                    File.WriteAllBytes(Path.Combine(pkg, "bin", "p"), new byte[] { 1, 2, 3 }); File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(pkg), "outside-" + Path.GetFileName(pkg)), new byte[] { 9 });
                    var s = new ScriptedShell(); var ops = new ConsoleOps(s, pkg); var sha = ConsoleOps.Sha(new byte[] { 1, 2, 3 });
                    foreach (var src in new[] { "../outside-" + Path.GetFileName(pkg), "/etc/passwd", "C:\\Windows\\win.ini", "bin\\p", "bin//p", "./bin/p", "" })
                        T.Eq("path-refused", T.Code(() => ops.Put(A("path", "/var/lib/ccs/f", "source", src, "mode", "0644", "sha256", sha)), "source " + src), "source " + src);
                    T.Eq("not-found", T.Code(() => ops.Put(A("path", "/var/lib/ccs/f", "source", "bin/q", "mode", "0644", "sha256", sha)), "missing"), "missing");
                    T.Eq("source-mismatch", T.Code(() => ops.Put(A("path", "/var/lib/ccs/f", "source", "bin/p", "mode", "0644", "sha256", H1)), "mismatch"), "mismatch");
                    T.Eq("bad-args", T.Code(() => ops.Put(A("path", "/var/lib/ccs/f", "source", "bin/p", "mode", "4755", "sha256", sha)), "setuid"), "mode 4755");
                    T.Eq("bad-args", T.Code(() => ops.Put(A("path", "/var/lib/ccs/f", "source", "bin/p", "b64", "AQID", "mode", "0644", "sha256", sha)), "both"), "source and b64");
                    T.Eq("no-package", T.Code(() => new ConsoleOps(s, null).Put(A("path", "/var/lib/ccs/f", "source", "bin/p", "mode", "0644", "sha256", sha)), "no package"), "no package");
                    T.Eq(0, s.Commands.Count, "no command ran for any refusal");
                    s.Answer = (c, i) => c.Contains("cat > ") ? R(0, ConsoleOps.Sha(i) + "  x\n") : R(0);
                    T.Eq(true, (bool)ops.Put(A("path", "/var/lib/ccs/f", "source", "bin/p", "mode", "0644", "sha256", sha))["match"], "a good source");
                }
                finally { Directory.Delete(pkg, true); foreach (var f in Directory.GetFiles(Path.GetDirectoryName(pkg), "outside-ccs-worker-src-*")) File.Delete(f); }
            });

            T.Add("ops", "mkdir, rmdir, rename, remove: exact text, refusals and the remove reasons", () =>
            {
                var s = new ScriptedShell(); var ops = new ConsoleOps(s, null);
                ops.Mkdir("/var/lib/ccs");
                Golden(s, 0, ChainVarLib + "p='/var/lib/ccs'; if [ -e \"$p\" ] || [ -L \"$p\" ]; then echo exists >&2; exit 3; fi; mkdir \"$p\"");
                ops.Rmdir("/var/lib/ccs/pkg/v/x");
                Golden(s, 1, Chain3 + "p='/var/lib/ccs/pkg/v/x'; if [ -d \"$p\" ] && [ ! -L \"$p\" ]; then rmdir \"$p\" || exit 5; else echo not-a-folder >&2; exit 3; fi");
                ops.Rename("/var/lib/ccs/pkg/v/a", "/var/lib/ccs/pkg/v/b");
                Golden(s, 2, Chain3 + Chain3 + "a='/var/lib/ccs/pkg/v/a'; b='/var/lib/ccs/pkg/v/b'; if [ -L \"$a\" ] || { [ ! -f \"$a\" ] && [ ! -d \"$a\" ]; }; then echo source >&2; exit 3; fi; if [ -e \"$b\" ] || [ -L \"$b\" ]; then echo exists >&2; exit 5; fi; mv \"$a\" \"$b\" || exit 6");
                T.Eq("path-refused", T.Code(() => ops.Rename("/var/lib/ccs/a", "/tmp/ccs/a"), "across places"), "rename across places");
                s.Answer = (c, i) => R(0, "removed\n"); var rm = ops.Remove("/var/lib/ccs/f", H1);
                Golden(s, 3, ChainCcs + "p='/var/lib/ccs/f'; if [ -L \"$p\" ]; then echo link; elif [ -f \"$p\" ]; then set -- $(sha256sum \"$p\"); if [ \"$1\" = '" + H1 + "' ]; then rm -f \"$p\" && echo removed; else echo hash-differs; fi; elif [ -e \"$p\" ]; then echo not-a-file; else echo absent; fi");
                T.Eq(true, (bool)rm["removed"], "removed");
                foreach (var why in new[] { "hash-differs", "not-a-file", "link", "absent" })
                {
                    s.Answer = (c, i) => R(0, why + "\n"); var x = ops.Remove("/var/lib/ccs/f", H1);
                    T.Eq(false, (bool)x["removed"], why); T.Eq(why, x["reason"] as string, "reason " + why);
                }
                s.Answer = (c, i) => R(5, "", "Directory not empty"); T.Eq("not-empty", T.Code(() => ops.Rmdir("/var/lib/ccs/pkg"), "not empty"), "not empty");
                s.Answer = (c, i) => R(5, "", ""); T.Eq("exists", T.Code(() => ops.Rename("/var/lib/ccs/a", "/var/lib/ccs/b"), "onto existing"), "rename onto existing");
                s.Answer = (c, i) => R(3, "", ""); T.Eq("exists", T.Code(() => ops.Mkdir("/var/lib/ccs/x"), "exists"), "mkdir onto existing");
                T.Eq("bad-args", T.Code(() => ops.Remove("/var/lib/ccs/f", "abc"), "short hash"), "remove needs a hash");
            });

            T.Add("ops", "pointer: value format, a fresh temporary name, refusal when current is a link or a folder", () =>
            {
                var s = new ScriptedShell(); s.Answer = (c, i) => R(0, "0123456789abcdef.00112233\n");
                var ops = new ConsoleOps(s, null);
                T.Eq("0123456789abcdef.00112233", ops.Pointer("/var/lib/ccs/pkg/current", "0123456789abcdef.00112233")["value"] as string, "read back");
                var want = "^set -C; " + Regex.Escape("for q in '/var/lib/ccs' '/var/lib/ccs/pkg'; do if [ -L \"$q\" ] || [ ! -d \"$q\" ]; then echo 'parent-not-folder' >&2; exit 4; fi; done; p='/var/lib/ccs/pkg/current'; t='/var/lib/ccs/pkg/current.")
                    + "[0-9a-f]{8}" + Regex.Escape(".new'; if [ -L \"$p\" ] || { [ -e \"$p\" ] && [ ! -f \"$p\" ]; }; then echo not-a-pointer >&2; exit 3; fi; if [ -e \"$t\" ] || [ -L \"$t\" ]; then exit 5; fi; printf '%s\\n' '0123456789abcdef.00112233' > \"$t\" || exit 6; mv -f \"$t\" \"$p\" || { rm -f \"$t\"; exit 7; }; cat \"$p\"") + "$";
                T.True(Regex.IsMatch(s.Commands[0], want), "pointer text: " + s.Commands[0]);
                ops.Pointer("/var/lib/ccs/pkg/current", "0123456789abcdef.00112233"); T.True(s.Commands[0] != s.Commands[1], "a different temporary name each time");
                foreach (var v in new[] { "0123456789abcdef", "0123456789ABCDEF.00112233", "0123456789abcdef.0011223", "x; rm -rf /", null }) T.Eq("bad-args", T.Code(() => ops.Pointer("/var/lib/ccs/pkg/current", v), "value " + v), "value " + v);
                s.Answer = (c, i) => R(3, "", "not-a-pointer"); T.Eq("not-a-pointer", T.Code(() => ops.Pointer("/var/lib/ccs/pkg/current", "0123456789abcdef.00112233"), "link"), "refused");
            });

            T.Add("ops", "identify: hakchi.cs's commands in its order and its version rule", () =>
            {
                var s = new ScriptedShell(); s.Answer = (c, i) =>
                    c == "hakchi ismdPartitioning" ? R(1) : c.StartsWith("source /hakchi/config") ? R(1) : c == "hakchi hwid" ? R(0, "12 34 56 78 9a bc de f0 01 23 45 67 89 ab cd ef\n") :
                    c == "cat /proc/sys/kernel/osrelease" ? R(0, "3.4.113.29-madmonkey\n") : c == "[ -f /var/version ] && echo \"yes\"" ? R(0, "yes\n") :
                    c.StartsWith("source /var/version") ? R(0, "1.0.3 3.4.113 v1.0.4-126\n") : c.StartsWith("hakchi eval") ? R(0, "nes-usa\n") : c == "hakchi currentFirmware" ? R(0, "_nand_\n") :
                    c == "cat /etc/clover/boardtype" ? R(0, "dp-nes\n") : c == "cat /etc/clover/REGION" ? R(0, "EUR_USA\n") : c.EndsWith("done < /proc/mounts") ? R(0, "/dev/nandc ext4\n") : R(127, "", "?");
                var r = new ConsoleOps(s, null).Identify();
                T.True(s.Commands.SequenceEqual(new[] { "hakchi ismdPartitioning", "source /hakchi/config; [ \"$cf_memboot\" = \"y\" ]", "hakchi hwid", "cat /proc/sys/kernel/osrelease", "[ -f /var/version ] && echo \"yes\"",
                    "source /var/version && echo \"$bootVersion $kernelVersion $hakchiVersion\"", "hakchi eval 'echo \"$sftype-$sfregion\"'", "hakchi currentFirmware",
                    "cat /etc/clover/boardtype", "cat /etc/clover/REGION", "while read -r d m t o x; do [ \"$m\" = /var/lib ] && echo \"$d $t\"; done < /proc/mounts" }), "commands: " + string.Join(" | ", s.Commands));
                T.Eq("dp-nes", r["board"] as string, "board, as the console's own software names it"); T.Eq("EUR_USA", r["region"] as string, "region"); T.Eq("/dev/nandc ext4", r["data_mount"] as string, "where its data storage is mounted");
                T.Eq("nes-usa", r["system"] as string, "system"); T.Eq("3.4.113.29-madmonkey", r["kernel"] as string, "running kernel"); T.Eq("1.0.3", r["boot_version"] as string, "boot");
                T.Eq("v1.0.4-126", r["hakchi_version"] as string, "hakchi"); T.Eq("123456789abcdef00123456789abcdef", r["hwid"] as string, "hwid without spaces");
                T.Eq(false, (bool)r["custom_firmware"], "stock NAND firmware"); T.Eq(true, (bool)r["can_interact"], "can interact"); T.Eq(false, (bool)r["md_partitioning"], "md"); T.Eq(false, (bool)r["minimal_memboot"], "memboot");
                var s2 = new ScriptedShell(); s2.Answer = (c, i) => c.StartsWith("[ -f /var/version ]") ? R(1) : c == "hakchi hwid" ? R(0, "00") : R(1);
                var r2 = new ConsoleOps(s2, null).Identify();
                T.Eq(false, (bool)r2["can_interact"], "no /var/version: severely outdated"); T.True(r2["system"] == null && r2["board"] == null, "no system or board asked"); T.True(!s2.Commands.Any(c => c.StartsWith("hakchi eval") || c.Contains("/etc/clover")), "nothing more asked");
                var s3 = new ScriptedShell(); s3.Answer = (c, i) => c.StartsWith("source /hakchi/config") ? R(0) : R(0, "x");
                var r3 = new ConsoleOps(s3, null).Identify(); T.Eq(true, (bool)r3["minimal_memboot"], "memboot"); T.Eq(4, s3.Commands.Count, "a minimal memboot stops after hwid and the kernel");
                T.True(ConsoleOps.Version("v1.0.4-118") >= new Version(1, 0, 4, 118) && ConsoleOps.Version("3.4.112-00") < new Version(3, 4, 113), "ConvertVersion");
            });

            T.Add("ops", "method package install/uninstall/files: only the pinned CCS Mod / CCS Nucleus builds, sent, checked, hakchi's pack_install, its own answer and list", () =>
            {
                var hm = TestHmod; var sha = ConsoleOps.Sha(hm);
                T.True(ConsolePath.MethodPackages.Count == 3 && ConsolePath.MethodPackages.Values.All(v => Regex.IsMatch(v, "^[0-9a-f]{64}$")), "the shipped worker pins exactly three packages");
                const string list = "# CCS Mod for Hakchi: removal\nreturn 0\n\n# auto-generated\nrm -f \"$rootfs/./uninstall\" \"$rootfs/./bin/ccs-mod\"\n";
                var s = new ScriptedShell(); var installed = true;
                s.Answer = (c, i) => c.Contains("cat > \"$d/ccs-mod.hmod\"") ? R(0, ConsoleOps.Sha(i) + "  /tmp/ccs/hmod-x/ccs-mod.hmod\n") : c.StartsWith("hakchi pack_install") ? R(0, "installing ccs-mod...\nresult preinstall ok\nresult postinstall ok in-charge; entry ok /var/lib/hakchi/games/000/CLV-H-CCSMD\npackage ccs-mod installed\n")
                    : c.StartsWith("u=") ? R(0, installed ? "present\n" + list : "absent\n") : c.StartsWith("hakchi pack_uninstall") ? Uninstalled(ref installed) : R(0);
                var ops = PinnedOps(s);
                T.Eq("not-pinned", T.Code(() => new ConsoleOps(s, null).ModuleInstall(A("name", "ccs-mod", "hmod", A("b64", Convert.ToBase64String(hm), "sha256", sha))), "the shipped pins"), "with the shipped pins, only the real build is installed");
                var r = ops.ModuleInstall(A("name", "ccs-mod", "hmod", A("b64", Convert.ToBase64String(hm), "sha256", sha)));
                T.True(Regex.IsMatch(s.Commands[0], "^set -C; r='/tmp/ccs'; d='/tmp/ccs/hmod-[0-9a-f]{8}'; if \\[ -L \"\\$r\" \\]; then exit 4; fi; if \\[ ! -d \"\\$r\" \\]; then mkdir \"\\$r\" \\|\\| exit 4; fi; if \\[ -e \"\\$d\" \\] \\|\\| \\[ -L \"\\$d\" \\]; then exit 3; fi; mkdir \"\\$d\" && cat > \"\\$d/ccs-mod.hmod\" && sha256sum \"\\$d/ccs-mod.hmod\"$"), "transfer: " + s.Commands[0]);
                var dir = Regex.Match(s.Commands[0], "/tmp/ccs/hmod-[0-9a-f]{8}").Value;
                T.Eq("hakchi pack_install '" + dir + "/ccs-mod.hmod'; r=$?; rm -rf '" + dir + "'; exit $r", s.Commands[1], "hakchi's own pack_install");
                T.True(T.Same(hm, s.Inputs[0]), "the package's own bytes were streamed"); T.Eq("result postinstall ok in-charge; entry ok /var/lib/hakchi/games/000/CLV-H-CCSMD", r["postinstall"] as string, "the package's own answer");
                T.True(((string)r["uninstall_list"]).Contains("auto-generated"), "hakchi's uninstall list returned");
                ops.ModuleUninstall("ccs-mod"); T.Eq("hakchi pack_uninstall 'ccs-mod'", s.Commands[s.Commands.Count - 2], "pack_uninstall (then the list read again)");
                T.Eq("not-pinned", T.Code(() => ops.ModuleInstall(A("name", "ccs-mod", "hmod", A("b64", Convert.ToBase64String(new byte[] { 1, 2 }), "sha256", ConsoleOps.Sha(new byte[] { 1, 2 })))), "another package"), "only the pinned build");
                T.Eq("not-pinned", T.Code(() => ops.ModuleInstall(A("name", "ccs-nucleus", "hmod", A("b64", Convert.ToBase64String(hm), "sha256", sha))), "the other name"), "a package under the other method's name");
                T.Eq("bad-args", T.Code(() => ops.ModuleInstall(A("name", "ccs-home", "hmod", A("b64", "AA==", "sha256", ConsoleOps.Sha(new byte[1])))), "the earlier module"), "the earlier start-up module is never installed");
                T.Eq("bad-args", T.Code(() => ops.ModuleUninstall("clovercon"), "another package"), "only CCS's own packages are removed");
                T.Eq("source-mismatch", T.Code(() => ops.ModuleInstall(A("name", "ccs-mod", "hmod", A("b64", Convert.ToBase64String(new byte[] { 1 }), "sha256", sha))), "bytes that are not the pinned ones"), "the bytes must be the pinned ones");
                var n0 = s.Commands.Count; s.Answer = (c, i) => c.Contains("cat > ") ? R(0, H1 + "  x\n") : R(0);
                T.Eq("readback-mismatch", T.Code(() => ops.ModuleInstall(A("name", "ccs-mod", "hmod", A("b64", Convert.ToBase64String(hm), "sha256", sha))), "damaged"), "a damaged transfer is not installed");
                T.True(!s.Commands.Skip(n0).Any(c => c.StartsWith("hakchi pack_install")), "pack_install not run after a damaged transfer");
                s.Answer = (c, i) => c.Contains("cat > ") ? R(0, ConsoleOps.Sha(i) + "  x\n") : c.StartsWith("hakchi pack_install") ? R(0, "result preinstall refused nothing was copied\npackage ccs-mod installed\n") : c.StartsWith("u=") ? R(0, "absent\n") : R(0);
                T.Eq("module-failed", T.Code(() => ops.ModuleInstall(A("name", "ccs-mod", "hmod", A("b64", Convert.ToBase64String(hm), "sha256", sha))), "refused by its own script"), "the package's own refusal is a failure, not an installation");
            });

            T.Add("ops", "nucleus-start: CCS Nucleus's own start command, exact text, only while hakchi lists CCS Nucleus; anything but its success is a failure", () =>
            {
                var s = new ScriptedShell(); string answer = "result start ok default=ccs-home chooser=always home=on\n"; bool listed = true;
                s.Answer = (c, i) => c.StartsWith("u=") ? R(0, listed ? "present\n# CCS Nucleus\n" : "absent\n") : c.StartsWith("p='/var/lib/hakchi/rootfs/bin/ccs-nucleus'") ? R(answer.Contains(" ok ") ? 0 : 17, answer) : R(0);
                var ops = new ConsoleOps(s, null);
                var r = ops.NucleusStart("ccs-home", "always", "on"); T.Eq("result start ok default=ccs-home chooser=always home=on", r["result"] as string, "set");
                Golden(s, 1, "p='/var/lib/hakchi/rootfs/bin/ccs-nucleus'; if [ -L \"$p\" ] || [ ! -f \"$p\" ]; then exit 4; fi; CCS_ROOT=\"${p%/var/lib/hakchi/rootfs/bin/ccs-nucleus}\" sh \"$p\" start ccs-home always on default 10");
                answer = "result start refused CCS HOME is not offered\n";
                T.Eq("module-failed", T.Code(() => ops.NucleusStart("ccs-home", "never", "off"), "refused"), "its own refusal is a failure");
                var n = s.Commands.Count; listed = false;
                T.Eq("not-installed", T.Code(() => ops.NucleusStart("native", "never", "off"), "not listed"), "refused while hakchi does not list CCS Nucleus");
                T.True(!s.Commands.Skip(n).Any(c => c.Contains(" start ")), "and its command is never run then");
                T.Eq("bad-args", T.Code(() => ops.NucleusStart("native; reboot", "never", "off"), "text"), "only the listed words: never shell text");
            });

            T.Add("ops", "collections: the console program for Hakchi games, only the pinned program and library from the folder named by the pin; its output and result line", () =>
            {
                var s = new ScriptedShell(); string answer = "ok /var/lib/hakchi/games/nes-usa/ccs-0123456789/CLV-H-ABCDE/CLV-H-ABCDE.desktop\nresult status ok journal=valid files=1 changed=0 missing=0 index=none\n"; int code = 0;
                var dir = ConsolePath.CollectionsDir;
                s.Answer = (c, i) => c.StartsWith("p='" + dir + "/ccs-collections'") ? R(code, answer) : R(0);
                var ops = new ConsoleOps(s, null);
                var r = ops.Collections("status", null); T.Eq("result status ok journal=valid files=1 changed=0 missing=0 index=none", r["result"] as string, "its result line");
                T.True(((string)r["output"]).Contains("CLV-H-ABCDE.desktop"), "its whole output");
                T.True(dir == "/var/lib/ccs/integration/program-" + ConsolePath.CollectionsProgram["ccs-collections"].Substring(0, 16), "the folder is named by the program's pin");
                Golden(s, 0, "p='" + dir + "/ccs-collections'; l='" + dir + "/lib.sh'; for f in \"$p\" \"$l\"; do if [ -L \"$f\" ] || [ ! -f \"$f\" ]; then exit 4; fi; done; set -- $(sha256sum \"$p\"); [ \"$1\" = '"
                    + ConsolePath.CollectionsProgram["ccs-collections"] + "' ] || exit 5; set -- $(sha256sum \"$l\"); [ \"$1\" = '" + ConsolePath.CollectionsProgram["lib.sh"] + "' ] || exit 5; CCS_ROOT=\"${p%" + dir + "/ccs-collections}\" sh \"$p\" status");
                answer = "result apply ok entries=3 wrote=9 removed=0 generation=1\n";
                r = ops.Collections("apply", "/var/lib/ccs/integration/stage/0a1b2c3d"); T.True(s.Commands[s.Commands.Count - 1].EndsWith(" apply '/var/lib/ccs/integration/stage/0a1b2c3d'"), "the stage, quoted");
                answer = "result apply refused the index changed since it was read (nothing was changed)\n"; code = 17;
                r = ops.Collections("apply", "/var/lib/ccs/integration/stage/0a1b2c3d"); T.True(((string)r["result"]).StartsWith("result apply refused"), "a refusal is its result line (the caller decides)");
                code = 5; T.Eq("not-installed", T.Code(() => ops.Collections("status", null), "not the pinned files"), "a program that is not the pinned one is never run");
                code = 0; answer = "no result\n"; T.Eq("module-failed", T.Code(() => ops.Collections("where", null), "no result line"), "an answer without its result line is a failure");
                var n = s.Commands.Count;
                T.Eq("bad-args", T.Code(() => ops.Collections("apply", "/var/lib/ccs/data"), "stage"), "a stage only under integration/stage");
                T.Eq("bad-args", T.Code(() => ops.Collections("apply", "/var/lib/ccs/integration/stage/0a1b2c3d; reboot"), "text"), "never shell text");
                T.Eq("bad-args", T.Code(() => ops.Collections("status", "/var/lib/ccs/integration/stage/0a1b2c3d"), "extra"), "a stage only for check, apply, retire and unretire");
                T.Eq("bad-args", T.Code(() => ops.Collections("retire", null), "no stage"), "retire only with its stage");
                T.Eq("bad-args", T.Code(() => ops.Collections("unretire", null), "no stage"), "unretire only with its stage");
                T.Eq("bad-args", T.Code(() => ops.Collections("rm", null), "command"), "only its seven commands");
                T.Eq(n, s.Commands.Count, "nothing was run for a refused request");
                code = 0; answer = "result retire ok retired=2\n";
                r = ops.Collections("retire", "/var/lib/ccs/integration/stage/0a1b2c3d"); T.True(s.Commands[s.Commands.Count - 1].EndsWith(" retire '/var/lib/ccs/integration/stage/0a1b2c3d'") && ((string)r["result"]).StartsWith("result retire ok"), "retire: the stage, quoted; its result line");
                answer = "result unretire ok restored=2\n";
                r = ops.Collections("unretire", "/var/lib/ccs/integration/stage/0a1b2c3d"); T.True(s.Commands[s.Commands.Count - 1].EndsWith(" unretire '/var/lib/ccs/integration/stage/0a1b2c3d'") && ((string)r["result"]).StartsWith("result unretire ok"), "unretire: the stage, quoted; its result line");
            });

            T.Add("ops", "method package files: hakchi's list, the package's VERSION and FILES, every listed file's hash in hakchi's overlay; the earlier module's list", () =>
            {
                var files = "1111111111111111111111111111111111111111111111111111111111111111 0755 bin/ccs-mod\n2222222222222222222222222222222222222222222222222222222222222222 0644 etc/ccs/mod/lib.sh\n3333333333333333333333333333333333333333333333333333333333333333 0644 etc/passwd\n";
                var s = new ScriptedShell();
                s.Answer = (c, i) => c.StartsWith("u=") ? R(0, "present\n# CCS Mod\n") : c.Contains("/etc/ccs/mod/VERSION") && c.StartsWith("p=") ? R(0, "schema=ccs-method-package/1\npackage=" + new string('a', 64) + "\n")
                    : c.Contains("/etc/ccs/mod/FILES") && c.StartsWith("p=") ? R(0, files) : c.StartsWith("for p in") ? R(0, new string('1', 64) + "  /var/lib/hakchi/rootfs/bin/ccs-mod\n- /var/lib/hakchi/rootfs/etc/ccs/mod/lib.sh\n" + new string('9', 64) + "  /var/lib/hakchi/rootfs/etc/ccs/mod/FILES\n") : R(0);
                var ops = new ConsoleOps(s, null); var mf = ops.ModuleFiles("ccs-mod"); var f = (Dictionary<string, object>)mf["files"];
                T.Eq(true, (bool)mf["present"], "present"); T.Eq(new string('a', 64), mf["package"] as string, "its package id");
                T.Eq(new string('1', 64), f["/bin/ccs-mod"] as string, "its program's hash"); T.True(f.ContainsKey("/etc/ccs/mod/lib.sh") && f["/etc/ccs/mod/lib.sh"] == null, "a missing file reads null");
                T.True(f.ContainsKey("/etc/passwd") && f["/etc/passwd"] == null && ((List<object>)mf["unreadable"]).Contains("/etc/passwd"), "a listed path outside the method's places is reported, never read");
                T.True(!s.Commands.Any(c => c.Contains("'/var/lib/hakchi/rootfs/etc/passwd'")), "and no command named it");
                s.Answer = (c, i) => R(0, "absent\n"); T.Eq(false, (bool)ops.ModuleFiles("ccs-nucleus")["present"], "not listed: absent");
                // the earlier start-up module: only read (its list) and removed
                var s81 = new string('5', 64);
                s.Answer = (c, i) => c.StartsWith("u=") ? R(0, "present\n\n# auto-generated\nrm -f \"$rootfs/./uninstall\" \"$rootfs/./etc/init.d/S81clover-mcp\"\n") : c.StartsWith("for p in") ? R(0, s81 + "  /var/lib/hakchi/rootfs/etc/init.d/S81clover-mcp\n") : R(0);
                var lf = ops.ModuleFiles("ccs-home"); var lff = (Dictionary<string, object>)lf["files"];
                T.Eq(1, lff.Count, "one file"); T.Eq(s81, lff["/etc/init.d/S81clover-mcp"] as string, "its hash"); T.True(((List<object>)lf["ignored"]).SequenceEqual(new object[] { "/uninstall" }), "pack_install's own uninstall entry ignored");
            });

            T.Add("ops", "read in pieces: exact text, the size line, whole files below, above and at multiples of the old 1 MB limit, past the end", () =>
            {
                var s = new ScriptedShell(); var ops = new ConsoleOps(s, null);
                s.Answer = (c, i) => R(0, "    0\n"); ops.ReadChunk("/var/lib/ccs/data/saves/x/slot1.state", 8192, 262144);
                Golden(s, 0, "p='/var/lib/ccs/data/saves/x/slot1.state'; if [ -f \"$p\" ] && [ ! -L \"$p\" ]; then wc -c < \"$p\" && dd if=\"$p\" bs=4096 skip=2 count=64 2>/dev/null; else exit 3; fi");
                foreach (var size in new[] { 999999, 1000001, 1048576, 2600000, 4096, 1 })
                {
                    var file = new string(Enumerable.Range(0, size).Select(k => (char)('a' + (k * 7 + k / 13) % 26)).ToArray());   // ASCII: the scripted shell answers text
                    s = new ScriptedShell(); ops = new ConsoleOps(s, null);
                    s.Answer = (c, i) =>
                    {
                        var m = Regex.Match(c, "skip=(\\d+) count=(\\d+)"); long off = long.Parse(m.Groups[1].Value) * 4096, n = long.Parse(m.Groups[2].Value) * 4096;
                        return R(0, "  " + size + "\n" + (off >= size ? "" : file.Substring((int)off, (int)Math.Min(n, size - off))));
                    };
                    var got = new MemoryStream(); long offset = 0; int pieces = 0; Dictionary<string, object> r;
                    do
                    {
                        r = ops.ReadChunk("/var/lib/ccs/data/f", offset, 262144); var b = Convert.FromBase64String((string)r["b64"]);
                        T.Eq((long)size, (long)r["file_size"], "file size " + size); T.Eq(offset, (long)r["offset"], "offset"); T.Eq((long)b.Length, (long)r["size"], "size");
                        got.Write(b, 0, b.Length); offset += b.Length; pieces++;
                    } while (!(bool)r["eof"] && pieces < 100);
                    T.Eq(ConsoleOps.Sha(Encoding.ASCII.GetBytes(file)), ConsoleOps.Sha(got.ToArray()), "the whole " + size + "-byte file in " + pieces + " pieces");
                    T.Eq((size + 262143) / 262144, pieces, "pieces for " + size);
                    var past = ops.ReadChunk("/var/lib/ccs/data/f", ((size + 4095) / 4096 + 3) * 4096L, 4096);
                    T.Eq(0L, (long)past["size"], "past the end: no bytes"); T.Eq(true, (bool)past["eof"], "past the end: eof"); T.Eq((long)size, (long)past["file_size"], "past the end: the size");
                }
                s = new ScriptedShell(); ops = new ConsoleOps(s, null);
                foreach (var bad in new[] { Tuple.Create(-4096L, 4096L), Tuple.Create(100L, 4096L), Tuple.Create(0L, 0L), Tuple.Create(0L, 4095L), Tuple.Create(0L, 4097L), Tuple.Create(0L, 266240L), Tuple.Create(0L, 262145L) })
                    T.Eq("bad-args", T.Code(() => ops.ReadChunk("/var/lib/ccs/data/f", bad.Item1, bad.Item2), "offset " + bad.Item1 + " length " + bad.Item2), "offset " + bad.Item1 + " length " + bad.Item2);
                T.Eq("path-refused", T.Code(() => ops.ReadChunk("/var/saves/x", 0, 4096), "stock saves"), "only this program's places");
                T.Eq(0, s.Commands.Count, "no command ran for any refusal");
                s.Answer = (c, i) => R(3); T.Eq("not-a-file", T.Code(() => ops.ReadChunk("/var/lib/ccs/data/link", 0, 4096), "a link"), "a link or a folder is refused");
                s.Answer = (c, i) => R(0, "8192\n" + new string('x', 8192)); T.Eq("shell-error", T.Code(() => ops.ReadChunk("/var/lib/ccs/data/f", 0, 4096), "too many"), "more bytes than asked");
                s.Answer = (c, i) => R(0, "garbage without a size"); T.Eq("shell-error", T.Code(() => ops.ReadChunk("/var/lib/ccs/data/f", 0, 4096), "no size"), "no size line");
                s.Answer = (c, i) => R(1, "", "I/O error"); T.Eq("shell-error", T.Code(() => ops.ReadChunk("/var/lib/ccs/data/f", 0, 4096), "failed"), "a failed read");
            });

            T.Add("ops", "sync: exact text with and without the page cache dropped; a failed drop is reported, not hidden", () =>
            {
                var s = new ScriptedShell(); var ops = new ConsoleOps(s, null);
                var r = ops.Sync(false); Golden(s, 0, "sync || exit 5"); T.Eq(true, (bool)r["synced"], "synced"); T.Eq(false, (bool)r["dropped"], "not dropped");
                r = ops.Sync(true); Golden(s, 1, "sync || exit 5; echo 1 > /proc/sys/vm/drop_caches || exit 6"); T.Eq(true, (bool)r["dropped"], "dropped");
                s.Answer = (c, i) => R(6, "", "Permission denied"); r = ops.Sync(true);
                T.Eq(true, (bool)r["synced"], "synced although"); T.Eq(false, (bool)r["dropped"], "the drop failed"); T.True(((string)r["drop_error"]).Contains("Permission denied"), "why");
                s.Answer = (c, i) => R(5, "", "I/O error"); T.Eq("sync-failed", T.Code(() => ops.Sync(false), "sync failed"), "sync failed");
            });

            T.Add("ops", "pointer expect: absent or the current SHA-256, checked in the same command; pointer-changed changes nothing", () =>
            {
                var s = new ScriptedShell(); s.Answer = (c, i) => R(0, "0123456789abcdef.00112233\n"); var ops = new ConsoleOps(s, null);
                const string head = "^set -C; for q in '/var/lib/ccs' '/var/lib/ccs/pkg'; do if \\[ -L \"\\$q\" \\] \\|\\| \\[ ! -d \"\\$q\" \\]; then echo 'parent-not-folder' >&2; exit 4; fi; done; p='/var/lib/ccs/pkg/current'; t='/var/lib/ccs/pkg/current\\.[0-9a-f]{8}\\.new'; ";
                const string tail = "if \\[ -L \"\\$p\" \\] \\|\\| \\{ \\[ -e \"\\$p\" \\] && \\[ ! -f \"\\$p\" \\]; \\}; then echo not-a-pointer >&2; exit 3; fi; ";
                ops.Pointer("/var/lib/ccs/pkg/current", "0123456789abcdef.00112233", "absent");
                T.True(Regex.IsMatch(s.Commands[0], head + Regex.Escape("if [ -e \"$p\" ] || [ -L \"$p\" ]; then echo pointer-changed >&2; exit 8; fi; ") + tail), "absent: " + s.Commands[0]);
                ops.Pointer("/var/lib/ccs/pkg/current", "0123456789abcdef.00112233", H1);
                T.True(Regex.IsMatch(s.Commands[1], head + Regex.Escape("if [ -L \"$p\" ] || [ ! -f \"$p\" ]; then echo pointer-changed >&2; exit 8; fi; set -- $(sha256sum \"$p\"); if [ \"$1\" != '" + H1 + "' ]; then echo pointer-changed >&2; exit 8; fi; ") + tail), "sha: " + s.Commands[1]);
                ops.Pointer("/var/lib/ccs/pkg/current", "0123456789abcdef.00112233");
                T.True(Regex.IsMatch(s.Commands[2], head + tail), "no expectation: the earlier text");
                s.Answer = (c, i) => R(8, "", "pointer-changed");
                T.Eq("pointer-changed", T.Code(() => ops.Pointer("/var/lib/ccs/pkg/current", "0123456789abcdef.00112233", "absent"), "something there"), "absent expected, something there");
                T.Eq("pointer-changed", T.Code(() => ops.Pointer("/var/lib/ccs/pkg/current", "0123456789abcdef.00112233", H2), "changed"), "another content");
                int n = s.Commands.Count;
                foreach (var bad in new[] { "ABSENT", "abc", H1.ToUpperInvariant(), H1 + "'; rm -rf /; '", "" }) T.Eq("bad-args", T.Code(() => ops.Pointer("/var/lib/ccs/pkg/current", "0123456789abcdef.00112233", bad), "expect " + bad), "expect " + bad);
                T.Eq(n, s.Commands.Count, "no command for a bad expectation");
            });
            T.Add("ops", "save-write: its arguments are checked before anything is sent; each answer of the console is told apart; its text", () =>
            {
                var key = new string('1', 64); var data = Encoding.ASCII.GetBytes("a synthetic cartridge save\n");
                Dictionary<string, object> W(Action<Dictionary<string, object>> change = null)
                {
                    var a = A("key", key, "b64", Convert.ToBase64String(data), "sha256", ConsoleOps.Sha(data), "size", data.Length, "attempt", "0000000a", "fence", "0123456789abcdef",
                              "expect", A("sha256", H1, "size", 8192, "file_id", "12", "mode", "0644", "uid", 0, "gid", 0));
                    change?.Invoke(a); return a;
                }
                const string Df = "Filesystem 1K-blocks Used Available Use% Mounted on\n/dev/stand-in 100000 10 99990 1% /var/lib\n";
                Tuple<int, string, string> answer = R(0, "");
                var s = new ScriptedShell { Answer = (c, i) => c.StartsWith("df -k", StringComparison.Ordinal) ? R(0, Df) : answer };
                var ops = new ConsoleOps(s, null);
                var bad = new (string what, string code, Action<Dictionary<string, object>> change)[]
                {
                    ("a save folder that is not a content SHA-256", "bad-args", a => a["key"] = "../x"),
                    ("an attempt id that is not 8 hex", "bad-args", a => a["attempt"] = "zz"),
                    ("no bytes named", "bad-args", a => a.Remove("b64")),
                    ("a size that is not a number", "bad-args", a => a["size"] = "28"),
                    ("bytes of another size", "too-large", a => a["size"] = data.Length + 1),
                    ("bytes that are not the named ones", "source-mismatch", a => a["sha256"] = H2),
                    ("no expectation", "bad-args", a => a.Remove("expect")),
                    ("no file expected, and a file named too", "bad-args", a => a["expect"] = A("absent", true, "sha256", H1)),
                    ("an expected access that is not octal", "bad-args", a => ((Dictionary<string, object>)a["expect"])["mode"] = "rw-r--r--"),
                    ("an expected file number that is not a number", "bad-args", a => ((Dictionary<string, object>)a["expect"])["file_id"] = "1; rm"),
                    ("nine earlier attempts", "bad-args", a => a["clean"] = Enumerable.Range(1, 9).Select(i => (object)i.ToString("x8")).ToList()),
                    ("this attempt among the earlier ones", "bad-args", a => a["clean"] = new List<object> { "0000000a" }),
                    ("an earlier attempt named twice", "bad-args", a => a["clean"] = new List<object> { "0000000b", "0000000b" }),
                    ("an earlier attempt that is not 8 hex", "bad-args", a => a["clean"] = new List<object> { "../../x" }),
                    ("an owner that is not a word", "bad-args", a => a["owner"] = "A B"),
                    ("a save folder number that is not a number", "bad-args", a => ((Dictionary<string, object>)a["expect"])["dir_id"] = "12; rm"),
                    ("no save folder expected where a file is", "bad-args", a => ((Dictionary<string, object>)a["expect"])["dir_id"] = "none"),
                    ("no file expected, with a third word", "bad-args", a => a["expect"] = A("absent", true, "dir_id", "none", "size", 1)),
                };
                foreach (var b in bad) T.Eq(b.code, T.Code(() => ops.SaveWrite(W(b.change)), b.what), b.what);
                T.Eq(0, s.Commands.Count, "none of these sent anything");
                var big = Enumerable.Repeat((byte)1, ConsoleOps.SaveSendMax + 1).ToArray();
                T.Eq("too-large", T.Code(() => ops.SaveWrite(W(a => { a["b64"] = Convert.ToBase64String(big); a["size"] = big.Length; a["sha256"] = ConsoleOps.Sha(big); })), "past the largest"), "a save past the largest one sent");
                var full = new ScriptedShell { Answer = (c, i) => c.StartsWith("df -k", StringComparison.Ordinal) ? R(0, "Filesystem 1K-blocks Used Available Use% Mounted on\n/dev/stand-in 100000 99990 10 99% /var/lib\n") : R(0, "") };
                T.Eq("no-space", T.Code(() => new ConsoleOps(full, null).SaveWrite(W()), "full"), "not enough room for the new save beside the old one");
                T.Eq(1, full.Commands.Count, "only the free space was read");
                // the console's answers
                string Code(Tuple<int, string, string> r, Action<Dictionary<string, object>> change = null) { answer = r; try { ops.SaveWrite(W(change)); return "committed"; } catch (OpException x) { return x.Code + (x.Why != null ? ":" + x.Why : ""); } }
                // committed NUMBER ACCESS UID GID SIZE SHA-256 PLAYERS MADE LINKS STAGED MARK
                string Ok(string sha, long size, string links = "1", string staged = "12", string mark = null) => "committed 12 -rw-r--r-- 0 0 " + size + " " + sha + " 0 0 " + links + " " + staged + " " + (mark ?? ConsoleOps.SaveMark(key, sha)) + "\n";
                T.Eq("1499201886", ConsoleOps.SaveMark(key, ConsoleOps.Sha(data)), "the sync's mark: the first 32 bits of SHA-256(\"ccs-cart-sync/1\\n\" KEY \"\\n\" SHA \"\\n\"), as the game player computes it");
                T.Eq("126681769", ConsoleOps.SaveMark(new string('0', 64), new string('f', 64)), "the mark of another save and game");
                T.Eq("save-busy:game", Code(R(30, "busy 0 1 1 1 0 0 0\n")), "an emulator runs");
                T.Eq("save-busy:home", Code(R(30, "busy 1 1 1 0 0 0 0\n")), "a game player runs");
                T.Eq("save-busy:not-ready", Code(R(30, "busy 0 0 0 0 0 0 0\n")), "no menu");
                T.Eq("save-busy:menu-running", Code(R(30, "busy 0 1 1 0 0 0 0\n"), a => a["owner"] = "fedcba9876543210"), "the menu runs where it should be paused");
                T.Eq("save-busy:paused-other", Code(R(30, "busy paused-other\n"), a => a["owner"] = "fedcba9876543210"), "paused by another operation");
                T.Eq("save-busy:program", Code(R(30, "screen someprogram\nhold 202 - 0 - -\nstart 0 0 1\nbusy 0 1 1 0 1 0 0\n")), "another program on the screen");
                T.Eq("save-busy:home", Code(R(30, "busy lock\n")), "the game's own lock is held (its game player has it open, or starts)");
                T.Eq("save-busy:home", Code(R(30, "busy player\n")), "a game player started after the menu was read");
                T.Eq("save-unmarked", Code(R(38)), "the console could not give the file the sync's mark: nothing changed");
                T.Eq("save-unconfirmed", Code(R(39)), "after the rename, the folder or the file at its place is not the one staged, or a game may have started");
                T.Eq("save-folder", Code(R(31)), "the save folder or its chain is not plain");
                T.Eq("save-changed", Code(R(32)), "the file there changed");
                T.Eq("save-staging", Code(R(33)), "the staging name is taken");
                T.Eq("no-space", Code(R(35, "", "cat: write error: No space left on device")), "the storage filled while writing");
                T.Eq("write-failed", Code(R(37, "", "mv: can't rename")), "the rename failed");
                T.Eq("request-outstanding", Code(R(20)), "an earlier request still runs");
                T.Eq("request-superseded", Code(R(21)), "this operation was given up");
                T.Eq("save-unconfirmed", Code(R(0, "")), "no answer line");
                T.Eq("save-unconfirmed", Code(R(0, Ok(H2, data.Length))), "other bytes read back");
                T.Eq("save-unconfirmed", Code(R(0, Ok(ConsoleOps.Sha(data), data.Length + 1))), "another size read back");
                T.Eq("save-unconfirmed", Code(R(9)), "an answer the program does not know");
                T.Eq("save-unconfirmed", Code(R(0, Ok(ConsoleOps.Sha(data), data.Length, mark: "7"))), "the file read back without the sync's mark");
                T.Eq("save-unconfirmed", Code(R(0, Ok(ConsoleOps.Sha(data), data.Length, staged: "13"))), "the file read back is not the very file staged");
                T.Eq("save-unconfirmed", Code(R(0, Ok(ConsoleOps.Sha(data), data.Length, links: "2"))), "the file read back has a second name");
                T.Eq("save-unconfirmed", Code(R(0, Ok(ConsoleOps.Sha(data), data.Length).Replace("-rw-r--r--", "-rw-------"))), "the file read back with another access than it was given");
                T.Eq("save-unconfirmed", Code(R(0, Ok(ConsoleOps.Sha(data), data.Length).Replace(" 0 0 " + data.Length, " 5 0 " + data.Length))), "the file read back with another owner");
                T.Eq("committed", Code(R(0, Ok(ConsoleOps.Sha(data), data.Length))), "read back as sent");
                // the text: replaced by one rename, a first save by a second name made where nothing is; never the save truncated or removed first
                var replace = s.Commands.Last(); answer = R(0, Ok(ConsoleOps.Sha(data), data.Length));
                ops.SaveWrite(W(a => a["expect"] = A("absent", true))); var first = s.Commands.Last();
                T.True(replace.Contains("set -C; cat > \"$t\"") && replace.Contains("mv -f \"$t\" \"$f\"") && !replace.Contains("ln \"$t\""), "a replacement: written beside it (made only where nothing is), then one rename");
                T.True(first.Contains("ln \"$t\" \"$f\"") && !first.Contains("mv -f \"$t\""), "a first save: a second name made where nothing is");
                T.True(!Regex.IsMatch(replace + first, "rm -f \"\\$f\"|> \"\\$f\"|: > |truncate"), "never the save itself removed or truncated");
                T.True(!Regex.IsMatch(replace + first, "\\b(find|grep|awk|sed)\\b"), "only the shell, the stock BusyBox's applets and hakchi's chattr and lsattr");
                var mk = ConsoleOps.SaveMark(key, ConsoleOps.Sha(data));
                foreach (var (text, what) in new[] { (replace, "a replacement"), (first, "a first save") })
                {
                    T.True(text.Contains("cd \"$d\" ||") && text.Contains("exec 6< . || no 31; flock -x -n 6 ||") && text.Contains("exec 7< session.lock || no 31; flock -x -n 7 ||"),
                        what + ": in the save folder itself, held with the game player's own locks (the folder, then session.lock when there is one)");
                    T.True(!text.Contains("> session.lock") && !text.Contains(">> session.lock") && !text.Contains("rm -f session.lock") && !Regex.IsMatch(text, "\\bkill\\b"), what + ": session.lock never made or removed, no program ended");
                    T.True(text.Contains("chattr -v " + mk + " \"$t\"") && text.Contains("[ \"$1\" = '" + mk + "' ] || no 38"), what + ": the staged file given the sync's mark, read back before the rename");
                    var at = text.IndexOf(text.Contains("mv -f \"$t\" \"$f\"") ? "mv -f \"$t\" \"$f\"" : "ln \"$t\" \"$f\"", StringComparison.Ordinal);
                    var pre = text.Substring(0, at);
                    T.True(pre.LastIndexOf("own . && dp || no 31", StringComparison.Ordinal) > pre.IndexOf("chattr -v", StringComparison.Ordinal) && pre.LastIndexOf("ck || no 32", StringComparison.Ordinal) > pre.IndexOf("chattr -v", StringComparison.Ordinal)
                        && pre.LastIndexOf("echo 'busy player'", StringComparison.Ordinal) > pre.IndexOf("chattr -v", StringComparison.Ordinal), what + ": just before the rename, the folder, the game players and the file checked again");
                    T.True(pre.LastIndexOf("[ $c = ok ] || no 31", StringComparison.Ordinal) > pre.IndexOf("chattr -v", StringComparison.Ordinal) && pre.LastIndexOf("for q in ", StringComparison.Ordinal) > pre.IndexOf("chattr -v", StringComparison.Ordinal),
                        what + ": and every folder on the way, again just before the rename");
                    T.True(text.Substring(at).Contains("echo 3 > /proc/sys/vm/drop_caches") && text.Substring(at).Contains("lsattr -v \"$f\""), what + ": read back from the storage, the mark too");
                }
                T.True(first.Contains("mkdir -m 755 \"$d\"") && !replace.Contains("mkdir -m") && !replace.Contains("mkdir \"$d\""), "only a first save makes its folder, never one others can change");
                T.True(replace.Contains("[ \"$3\" = 1 ] && [ \"$4\" = '0' ]") && !first.Contains("[ \"$3\" = 1 ] && [ \"$4\" ="), "a replacement: the earlier file must still have one name (a first save expects no file)");
                answer = R(0, Ok(ConsoleOps.Sha(data), data.Length)); ops.SaveWrite(W(a => ((Dictionary<string, object>)a["expect"])["dir_id"] = "77"));
                T.True(s.Commands.Last().Contains("[ \"$di\" = '77' ] || no 32"), "the save folder save-state read, and no other");
                ops.SaveWrite(W(a => a["expect"] = A("absent", true, "dir_id", "none"))); T.True(s.Commands.Last().Contains("if [ -e \"$d\" ]; then exit 32; fi; "), "no save folder where save-state read none");
                T.True(s.Inputs.Last().SequenceEqual(data), "the bytes go to the console as its input, nothing else");
                T.True(replace.Contains("'/var/lib/ccs/data/saves'/" + key) || replace.Contains("'/var/lib/ccs/data/saves/" + key + "'") || replace.Contains("/var/lib/ccs/data/saves'/" + key), "only the save folder named");
            });
        }
    }
}
