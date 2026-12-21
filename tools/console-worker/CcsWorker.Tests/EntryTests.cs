// Classic Cart Studio console transport worker tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The console's automatic demo told apart from a game someone started, the demo pause, and Back Up Console's automatic start.
//   ops       the launch bytes of stock NES Classic and Super NES Classic demos and games, exactly as /proc/PID/cmdline holds them (the
//             arguments hakchi's wrappers pass on, behind the stock emulator script's own options); the operations' commands and answers
//             over a scripted shell; the whole start (ConsoleOps.EntryRun) and the worker's backup-entry request over a scripted console
//   fidelity  the same shell text on the console's own BusyBox 1.24.1 (qemu-arm; FidelityTests' disposable folder standing in for /proc,
//             the screen and hakchi's memory boot)
//   handoff   the backup worker's own request (WorkerHost.RunOn, which both Classic Cart Studio and the Workbench run) with the console
//             worker in this process on a scripted console, then the backup on a simulated console; needs the recovery images built into
//             this test program (CcsRamImages) and, for the backup, CCS_BACKUP_FIXTURES (tools/console-backup/tests' fixture folder).
//             CCS_ENTRY_WORK: where its simulated consoles are made (removed after each test)
using CcsBackup;
using CcsBackup.Device;
using CcsBackup.Engine;
using CcsBackup.Library;
using CcsWorker.Ops;
using CcsWorker.Protocol;
using CcsWorker.Shell;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CcsWorker.Tests
{
    static class EntryTests
    {
        // ------------------------------------------------------------------ the launches
        // the stock emulator script's own options (/usr/bin/clover-kachikachi: exec kachikachi --fullscreen ... "$@")
        static readonly string[] KachikachiFixed = { "kachikachi", "--fullscreen", "--sync-guest-with-host", "--fds-initial-disk-insert-on-keypress", "--fds-auto-disk-side-switch", "--fds-disable-host-guest-sync-on-disk-op", "--keep-aspect-ratio" };
        const string NesCode = "CLV-P-NAARE", NesRom = "/var/squashfs/usr/share/games/nes/kachikachi/CLV-P-NAARE/CLV-P-NAARE.nes";
        const string NesReplay = "/usr/share/games/nes/kachikachi/CLV-P-NAARE/autoplay/f5e4cd9f287a8233eee35ad1881b2770d9f2c453_0.inputs";
        /// <summary>the NES Classic's demo: the menu's own launch through hakchi's wrapper (its game file made whole by readlink -f)</summary>
        static string[] NesDemo(string argv0 = "kachikachi") => new[] { argv0 }.Concat(KachikachiFixed.Skip(1)).Concat(new[] { NesRom, "--guest-overscan-dimensions", "0,0,9,3", "--initial-fadein-durations", "3,2", "--volume", "70", "--enable-armet",
            "--load-state-file", NesReplay + ".state", "--replay-inputs", NesReplay, "--graphic-filter", "gpu720" }).ToArray();
        /// <summary>a game someone started from the NES Classic's menu (a game added with hakchi)</summary>
        internal static readonly string[] NesGame = KachikachiFixed.Concat(new[] { "/var/lib/hakchi/games/nes-usa/.storage/CLV-H-ABCDE/A_Game_(USA).nes", "--guest-overscan-dimensions", "0,0,9,3", "--initial-fadein-durations", "10,2", "--volume", "75", "--enable-armet",
            "--save-on-quit", "/var/cache/clover//volatile/CLV-H-ABCDE/0.state", "--save-screenshot-on-quit", "/var/cache/clover//volatile/CLV-H-ABCDE/0.state.png", "--save-data-backing-file", "/var/lib/clover/profiles/0//CLV-H-ABCDE/save.sram",
            "--graphic-filter", "gpu720", "--dim-screen-after", "300" }).ToArray();
        /// <summary>a game resumed from its suspend point: it loads a state too, and keeps its save options</summary>
        static readonly string[] NesResumed = NesGame.Concat(new[] { "--load-state-file", "/var/cache/clover//volatile/CLV-H-ABCDE/0.state" }).ToArray();
        /// <summary>the Super NES Classic's demo</summary>
        static readonly string[] SnesDemo = { "canoe-shvc", "-rom", "/var/squashfs/usr/share/games/CLV-P-SAAXE/CLV-P-SAAXE.sfrom", "--volume", "100", "-rollback-snapshot-period", "600", "--load-state-file", "/usr/share/games/CLV-P-SAAXE/autoplay/C.inputs.state",
            "--replay-inputs", "/usr/share/games/CLV-P-SAAXE/autoplay/C.inputs", "--title-code", "CLV-P-SAAXE", "--video-mode", "crt-filter", "--wait-transition-fd", "13", "--start-transition-fd", "14", "--finish-transition-fd", "15" };
        /// <summary>a game someone started on the Super NES Classic</summary>
        static readonly string[] SnesGame = { "canoe-shvc", "-rom", "/var/lib/hakchi/games/snes-eur/.storage/CLV-U-ABCDE/CLV-U-ABCDE.sfrom", "--volume", "100", "-rollback-snapshot-period", "600",
            "--save-data-backing-file", "/var/lib/clover/profiles/0/CLV-U-ABCDE/cartridge.sram", "--title-code", "CLV-U-ABCDE", "--video-mode", "keep-aspect-ratio",
            "--save-time-path", "/var/cache/clover//volatile/CLV-U-ABCDE/suspendpoint0/state.time", "--wait-transition-fd", "28", "--start-transition-fd", "30", "--finish-transition-fd", "31",
            "--save-screenshot-on-quit", "/var/cache/clover//volatile/CLV-U-ABCDE/suspendpoint0/state.png", "--rollback-mode", "record", "--rollback-output-dir", "/var/cache/clover//volatile/CLV-U-ABCDE/suspendpoint0/rollback/" };

        /// <summary>/proc/PID/cmdline: each argument followed by its NUL</summary>
        internal static byte[] Cmd(params string[] args) => Encoding.ASCII.GetBytes(string.Join("\0", args) + "\0");
        static string[] Without(string[] a, params string[] drop) { var l = new List<string>(); for (int i = 0; i < a.Length; i++) { if (drop.Contains(a[i])) { i++; continue; } l.Add(a[i]); } return l.ToArray(); }
        static string[] With(string[] a, string flag, string value) => a.Select((x, i) => i > 0 && a[i - 1] == flag ? value : x).ToArray();
        /// <summary>DemoCheck's mode for these bytes, with the console's checksum of them (sha "": computed here; null: none came)</summary>
        static string Mode(string comm, byte[] cmd, string sha = "") => DemoCheck.Classify(comm, cmd, sha == "" ? (cmd == null ? null : ConsoleOps.Sha(cmd)) : sha).Mode;

        // one ScanScreen pair of lines for a program holding the screen: "screen NAME" and "hold PID START P SHA OCTAL"
        static string Octal(byte[] b) => string.Concat(b.Select(x => Convert.ToString(x, 8).PadLeft(3, '0')));
        internal static string Holder(string comm, int pid, long start, bool underMenu, byte[] cmd, string sha = null) =>
            "screen " + comm + "\nhold " + pid + " " + start + " " + (underMenu ? 1 : 0) + " " + (sha ?? ConsoleOps.Sha(cmd)) + " " + Octal(cmd) + "\n";
        static string IdOf(long pid, long start, byte[] cmd) => pid + " " + start + " " + ConsoleOps.Sha(cmd);
        static Tuple<int, string, string> R(int c, string o = "", string e = "") => Tuple.Create(c, o, e);
        const string Fence = "00000000000000f1", Owner = "backup-entry", Token = "0123456789abcdef";
        static int Bytes(string c) => Encoding.UTF8.GetByteCount(c);
        static void SizesOk(IEnumerable<string> commands, string what) { var m = commands.Select(Bytes).DefaultIfEmpty(0).Max(); T.True(m <= ConsoleOps.MaxCommandBytes, what + ": every command within " + ConsoleOps.MaxCommandBytes + " bytes (longest " + m + ")"); }
        static string J(object o) => Harness.Json.Serialize(o);
        static string Seq(IEnumerable<string> l) => string.Join(",", l);

        public static void Register()
        {
            T.Add("ops", "demo: the console's automatic demo told apart from a game someone started, from the exact launch bytes", () =>
            {
                // the demos: NES (kachikachi, as the stock script starts it, by its path, through the script's own name), SNES (canoe)
                T.Eq("demo", Mode("kachikachi", Cmd(NesDemo())), "the NES Classic's demo");
                T.Eq("demo", Mode("kachikachi", Cmd(NesDemo("/usr/bin/kachikachi"))), "the NES Classic's demo, its program named by its path");
                T.Eq("demo", Mode("clover-kachikac", Cmd(NesDemo("clover-kachikachi"))), "the NES Classic's demo, through the stock script's own name");
                T.Eq("demo", Mode("kachikachi", Cmd(NesDemo().Concat(new[] { "--some-extra-option", "1" }).ToArray())), "the demo with options hakchi adds to every game (its extra arguments)");
                T.Eq("demo", Mode("canoe-shvc", Cmd(SnesDemo)), "the Super NES Classic's demo");
                var d = DemoCheck.Classify("kachikachi", Cmd(NesDemo()), ConsoleOps.Sha(Cmd(NesDemo())));
                T.True(d.Readable && d.Replay && !d.SaveOptions, "the demo: read whole, a replay, no save option");
                // games someone started: never the demo, also with a replay among their options
                T.Eq("game", Mode("kachikachi", Cmd(NesGame)), "an NES game someone started");
                T.Eq("game", Mode("kachikachi", Cmd(NesResumed)), "an NES game resumed from its suspend point (a loaded state with its save options)");
                T.Eq("game", Mode("canoe-shvc", Cmd(SnesGame)), "an SNES game someone started");
                T.Eq("game", Mode("kachikachi", Cmd(NesDemo().Concat(new[] { "--save-on-quit", "/var/cache/clover/volatile/" + NesCode + "/0.state" }).ToArray())), "a replay with a played game's save option: a game, never the demo");
                T.Eq("game", Mode("canoe-shvc", Cmd(SnesDemo.Concat(new[] { "--rollback-mode", "record" }).ToArray())), "a replay with the rewind recording: a game");
                foreach (var opt in new[] { "--save-data-backing-file", "--save-screenshot-on-quit", "-save-data-backing-file", "--load-time-path", "--rollback-output-dir", "-rollback-input-dir", "--delete-after-load" })
                    T.Eq("game", Mode("kachikachi", Cmd(NesDemo().Concat(new[] { opt, "/x" }).ToArray())), "a replay with " + opt + ": a game");
                // not known: never the demo, and never called a game someone started
                var demo = Cmd(NesDemo());
                T.Eq("unknown", Mode("kachikachi", Cmd(Without(NesDemo(), "--replay-inputs", "--load-state-file"))), "an emulator without a replay or a played game's options");
                var cut = demo.Take(demo.Length - 1).ToArray();
                T.Eq("unknown", Mode("kachikachi", cut, ConsoleOps.Sha(cut)), "its last argument without its NUL (not read whole)");
                T.Eq("unknown", Mode("kachikachi", demo, ConsoleOps.Sha(Cmd(NesGame))), "bytes that are not what the console's own checksum says");
                T.Eq("unknown", Mode("kachikachi", demo, null), "no checksum from the console");
                T.Eq("unknown", Mode("kachikachi", null), "nothing read");
                T.Eq("unknown", Mode("kachikachi", new byte[0]), "empty");
                var odd = (byte[])demo.Clone(); odd[20] = 0x07; T.Eq("unknown", Mode("kachikachi", odd), "a byte that is not printable");
                T.Eq("unknown", Mode("kachikachi", Encoding.ASCII.GetBytes(string.Join("\0", NesDemo()) + "\0\0")), "an empty argument");
                T.Eq("unknown", Mode("kachikachi", Cmd(NesDemo().Concat(new[] { "--x", new string('a', 4096) }).ToArray())), "4096 bytes or more (the kernel cuts /proc cmdline there)");
                T.Eq("unknown", Mode("kachikachi", Cmd(NesDemo().Select(a => a == "--replay-inputs" ? "--replay-inputs=" + NesReplay : a).Where(a => a != NesReplay).ToArray())), "the replay given as --replay-inputs=FILE");
                T.Eq("unknown", Mode("kachikachi", Cmd(NesDemo().Concat(new[] { "--replay-inputs", NesReplay }).ToArray())), "two replays");
                T.Eq("unknown", Mode("kachikachi", Cmd(With(With(NesDemo(), "--replay-inputs", "/usr/share/games/nes/kachikachi/CLV-P-NAARE/f5e4_0.inputs"), "--load-state-file", "/usr/share/games/nes/kachikachi/CLV-P-NAARE/f5e4_0.inputs.state"))), "a replay outside the game's autoplay folder");
                T.Eq("unknown", Mode("kachikachi", Cmd(With(NesDemo(), "--load-state-file", NesReplay + ".other"))), "a state file that is not the replay's own");
                T.Eq("unknown", Mode("kachikachi", Cmd(With(With(NesDemo(), "--replay-inputs", "/usr/share/games/nes/kachikachi/CLV-P-NAARE/autoplay/../x.inputs"), "--load-state-file", "/usr/share/games/nes/kachikachi/CLV-P-NAARE/autoplay/../x.inputs.state"))), "a replay path that climbs out");
                T.Eq("unknown", Mode("kachikachi", Cmd(NesDemo().Where(a => a != NesRom).ToArray())), "no game file among the arguments");
                T.Eq("unknown", Mode("kachikachi", Cmd(NesDemo().Concat(new[] { "/var/lib/hakchi/games/CLV-P-NAARE/CLV-P-NAARE.nes" }).ToArray())), "two game files");
                T.Eq("unknown", Mode("canoe-shvc", Cmd(With(SnesDemo, "--title-code", "CLV-P-OTHER"))), "a title code that is not the replay's game");
                T.Eq("unknown", Mode("canoe-shvc", Cmd(SnesDemo.Concat(new[] { "--title-code", "CLV-P-SAAXE" }).ToArray())), "the title code given twice");
                T.Eq("unknown", Mode("canoe-shvc", Cmd(SnesDemo.Select(a => a == "--title-code" ? "--title-code=CLV-P-SAAXE" : a).Where((a, i) => i == 0 || SnesDemo[i - 1] != "--title-code").ToArray())), "the title code given as --title-code=CODE");
                T.Eq("unknown", Mode("kachikachi", Cmd(new[] { "sh" }.Concat(NesDemo().Skip(1)).ToArray())), "a program whose own name is not an emulator's");
                T.Eq("unknown", Mode("kachikachi", Cmd(With(NesDemo(), "--replay-inputs", "--x"))), "a replay option without its file");
                // the program's /proc name decides only whether it is a Nintendo emulator at all; its arguments alone never make another program the demo
                T.Eq("other", Mode("ReedPlayer-Clov", Cmd(NesDemo())), "the menu itself, whatever its arguments");
                T.Eq("other", Mode("ccs-player", Cmd(NesDemo())), "CCS HOME's player");
                T.Eq("other", Mode("retroarch", Cmd(NesDemo())), "another emulator: not Nintendo's (its kind is ScreenKind's)");
                // what a holder tells: its mode and three booleans
                var dj = d.ToJson();
                T.True(dj.Keys.OrderBy(k => k).SequenceEqual(new[] { "mode", "readable", "replay", "save_options" }) && dj.Values.All(v => v is bool || v as string == "demo"), "a holder's facts: its mode and three booleans, never its arguments");
            });

            T.Add("ops", "demo: what holds the screen, from the pause's answer: the demo alone, a game, an unclear launch, two holders, a restart waiting", () =>
            {
                var s = new ScriptedShell(); var o = new ConsoleOps(s, null);
                byte[] nd = Cmd(NesDemo()), sd = Cmd(SnesDemo), ng = Cmd(NesGame);
                Dictionary<string, object> Pause(string screen, string start = "start 0 0 1\n") { s.Answer = (c, i) => R(3, screen + start + "menu 3 0\n"); return o.MenuPause(Owner, Token, Fence); }
                var p = Pause(Holder("kachikachi", 4242, 123456, true, nd));
                T.True(!(bool)p["paused"] && (string)p["state"] == "demo" && (string)p["demo"] == IdOf(4242, 123456, nd) && p["kind"] == null, "the NES Classic's demo alone on the screen: state demo, its identity for the demo pause; nothing ended: " + J(p));
                var m = (Dictionary<string, object>)((List<object>)p["screen_modes"])[0];
                T.True((string)m["mode"] == "demo" && (bool)m["readable"] && (bool)m["replay"] && !(bool)m["save_options"] && (bool)m["started_by_menu"], "its facts: booleans and its mode");
                var text = J(p); T.True(!text.Contains("CLV-") && !text.Contains("autoplay") && !text.Contains("/usr/share"), "the answer names no game and no path: " + text);
                p = Pause(Holder("kachikachi", 4242, 123456, false, nd));
                T.True((string)p["state"] == "demo", "the demo without the menu manager as its parent: still the demo (who started it never decides)");
                p = Pause(Holder("canoe-shvc", 77, 9, true, sd)); T.True((string)p["state"] == "demo" && (string)p["demo"] == IdOf(77, 9, sd), "the Super NES Classic's demo");
                p = Pause(Holder("kachikachi", 4242, 123456, true, ng));
                T.True((string)p["state"] == "program" && (string)p["kind"] == "game" && p["demo"] == null, "a game someone started, under the menu manager like the demo: a game, never paused");
                p = Pause(Holder("kachikachi", 4242, 123456, true, nd, ConsoleOps.Sha(ng)));
                T.True((string)p["state"] == "program" && (string)p["kind"] == "unclear", "the demo's bytes with another checksum: not known, called unclear (never a game someone started)");
                p = Pause("screen kachikachi\nhold 4242 123456 1 - \n");
                T.True((string)p["state"] == "program" && (string)p["kind"] == "unclear", "an emulator whose arguments could not be read: unclear");
                p = Pause("screen kachikachi\n");
                T.True((string)p["state"] == "program" && (string)p["kind"] == "unclear", "an emulator without its hold line: unclear");
                p = Pause(Holder("kachikachi", 4242, 123456, true, nd) + Holder("ccs-player", 99, 5, false, Cmd("ccs-player")), "start 0 0 2\n");
                T.True((string)p["state"] == "program" && (string)p["kind"] == "unclear" && p["demo"] == null, "the demo and another program on the screen: never the demo");
                p = Pause(Holder("kachikachi", 4242, 123456, true, nd), "start 0 0 2\n");
                T.True((string)p["state"] == "program" && (string)p["kind"] == "unclear", "two holders, one of them not listed: never the demo");
                p = Pause(Holder("kachikachi", 4242, 123456, true, nd) + Holder("kachikachi", 4243, 123457, true, ng), "start 0 0 2\n");
                T.True((string)p["kind"] == "game", "the demo and a game: a game");
                p = Pause(Holder("kachikachi", 4242, 123456, true, nd), "start 1 0 1\n");
                T.True((string)p["state"] == "not-ready" && p["demo"] == null && (bool)p["restart_pending"], "a restart request waiting: still starting, never the demo");
                p = Pause(Holder("kachikachi", 4242, 123456, true, nd), "start 0 1 1\n");
                T.True((string)p["state"] == "not-ready" && (bool)p["menu_switch"], "a folder switch running: still changing screens");
                p = Pause("screen kachikachi\nhold 0 123456 1 " + ConsoleOps.Sha(nd) + " " + Octal(nd) + "\n");
                T.True((string)p["state"] == "program" && (string)p["kind"] == "unclear", "a process number outside its form: no identity, never the demo");
                p = Pause("screen kachikachi\nhold 4242 123456 1 " + ConsoleOps.Sha(nd) + " " + Octal(nd).Substring(1) + "\n");
                T.True((string)p["kind"] == "unclear", "octal digits cut short: not read whole");
                p = Pause(Holder("ccs-player", 99, 5, false, Cmd("ccs-player")));
                T.True((string)p["kind"] == "ccs-home" && p["demo"] == null, "CCS HOME's player: its own kind, as before");
                p = Pause(Holder("retroarch", 99, 5, true, Cmd("retroarch", "-L", "/x.so", "/y.nes")));
                T.True((string)p["kind"] == "game" && p["demo"] == null, "another emulator started from the menu: a game, as before");
                var pc = s.Commands.Last();
                T.True(pc.StartsWith("rl='/tmp/ccs/", StringComparison.Ordinal) && pc.Contains("flock -n 9") && pc.Contains("[ \"$rw\" = '" + Fence + "' ]"), "the pause asks under the operation's request guard");
                T.True(pc.Contains("od -v -b \"$d/cmdline\"") && pc.Contains("sha256sum < \"$d/cmdline\"") && pc.Contains("shift 19; st=$1") && pc.Contains("-ef '/dev/fb0'"), "the holder read whole (od -v), its checksum, its start time; only holders of the screen");
                T.True(pc.Contains("[ $m -eq 0 ] && [ $u -eq 0 ] && [ $x -eq 0 ]"), "a pause ends only when no emulator runs either");
                SizesOk(s.Commands, "the pause");
            });

            T.Add("ops", "demo: the demo pause's one command (checked, held, checked again; the mark before hakchi's uistop) and its answers", () =>
            {
                var s = new ScriptedShell(); var o = new ConsoleOps(s, null);
                var nd = Cmd(NesDemo()); var id = IdOf(4242, 123456, nd); var sha = ConsoleOps.Sha(nd);
                foreach (var bad in new[] { "", "0 1 " + sha, "4242 x " + sha, "4242 1 " + sha.ToUpperInvariant(), "4242 1 " + sha + " x", "4242 1 " + sha + "\n", "4242;reboot 1 " + sha, "12345678901 1 " + sha })
                    T.Eq("bad-args", T.Code(() => o.MenuPause(Owner, Token, Fence, bad), "demo " + bad), "a demo identity outside its form: " + bad.Replace("\n", "|"));
                T.Eq(0, s.Commands.Count, "nothing ran for them");
                s.Answer = (c, i) => R(0, "paused demo\n"); var r = o.MenuPause(Owner, Token, Fence, id);
                T.True((bool)r["paused"] && !(bool)r["already"] && (bool)r["demo"], "the demo ended for the pause");
                T.Eq(1, s.Commands.Count, "one command");
                var c0 = s.Commands[0];
                int At(string t) => c0.IndexOf(t, StringComparison.Ordinal);
                int guard = At("flock -n 9"), fence = At("[ \"$rw\" = '" + Fence + "' ]"), chk1 = At("dchk || { echo 'demo changed'; exit 7; }"), stop = At("kill -STOP 4242"), chk2 = At("dchk || { kill -CONT 4242");
                int mark = At("printf '%s' '" + Owner + "' > \"$p\""), ui = At("hakchi uistop"), cont = c0.LastIndexOf("kill -CONT 4242", StringComparison.Ordinal), tok = At("printf '\\n%s\\n' '" + Token + "' >> \"$p\""), done = At("echo 'paused demo'");
                T.True(guard > 0 && fence > guard && chk1 > fence && stop > chk1 && chk2 > stop && mark > chk2 && ui > mark && cont > ui && tok > cont && done > tok,
                       "order: the request guard, the check, the hold (SIGSTOP), the same check again, this program's mark, hakchi's uistop, the demo let go to end, the token once everything is gone");
                T.True(c0.Contains("d='/proc'/4242; ") && c0.Contains("[ \"$1\" = '123456' ]") && c0.Contains("[ \"${c%% *}\" = '" + sha + "' ]") && c0.Contains("kachikachi|clover-kachikac|canoe*|clover-canoe*) ;;"),
                       "the same process: its number, its start time, its arguments' checksum and an emulator's name");
                T.True(c0.Contains("[ $u -eq 0 ] || return 1") && c0.Contains("[ \"$q\" = chmenu ] && return 1") && c0.Contains("'/var/startmcp.flag' ] || [ -e '/var/startmpc.flag' ]; } && return 1") && c0.Contains("[ $h -eq 1 ]; }"),
                       "and nothing else: no menu, no folder switch, no restart request, the demo alone holding the screen");
                T.True(c0.Contains("[ $m -eq 0 ] && [ $u -eq 0 ] && [ $x -eq 0 ] && [ $h -eq 0 ]"), "the pause ends only when the menu manager, the menu, every emulator and every holder of the screen are gone");
                T.True(!c0.Contains("kill -9") && !c0.Contains("kill -KILL") && !c0.Contains("killall") && !c0.Contains("rm "), "nothing else is ended or removed by this program");
                s.Answer = (c, i) => R(7, "demo changed\n"); r = o.MenuPause(Owner, Token, Fence, id);
                T.True(!(bool)r["paused"] && (string)r["state"] == "not-ready" && (bool)r["demo_changed"], "a demo that changed: nothing stopped or written, checked again from the start");
                s.Answer = (c, i) => R(5, "menu 0 0\n"); T.Eq("menu-not-paused", T.Code(() => o.MenuPause(Owner, Token, Fence, id), "slow"), "not ended in time: reported");
                s.Answer = (c, i) => R(6); T.Eq("write-failed", T.Code(() => o.MenuPause(Owner, Token, Fence, id), "mark"), "the mark not written");
                s.Answer = (c, i) => R(ConsoleOps.RequestBusy); T.Eq("request-outstanding", T.Code(() => o.MenuPause(Owner, Token, Fence, id), "busy"), "an earlier request still running");
                s.Answer = (c, i) => R(ConsoleOps.RequestSuperseded); T.Eq("request-superseded", T.Code(() => o.MenuPause(Owner, Token, Fence, id), "superseded"), "a request of an operation given up");
                s.Answer = (c, i) => R(0, "paused now\n"); T.Eq("shell-error", T.Code(() => o.MenuPause(Owner, Token, Fence, id), "odd"), "another answer");
                SizesOk(s.Commands, "the demo pause");
            });

            T.Add("ops", "entry: the memory boot's facts, the image staged in the console's memory, hakchi's memboot started, each answer read exactly", () =>
            {
                var s = new ScriptedShell(); var o = new ConsoleOps(s, null);
                foreach (var (ans, ready, why) in new[] { ("facts 1 1 1 1 2 0 tmpfs 120000", true, "all there"), ("facts 0 1 1 1 2 0 tmpfs 120000", false, "no /proc/atags"), ("facts 1 0 1 1 2 0 tmpfs 120000", false, "no kexec"),
                    ("facts 1 1 0 1 2 0 tmpfs 120000", false, "no sntool"), ("facts 1 1 1 0 2 0 tmpfs 120000", false, "no hakchi functions"), ("facts 1 1 1 1 1 0 tmpfs 120000", false, "the USB port in host mode"),
                    ("facts 1 1 1 1 2 1 tmpfs 120000", false, "an image loaded already"), ("facts 1 1 1 1 2 - tmpfs 120000", false, "kexec's state unknown"), ("facts 1 1 1 1 2 0 ext4 120000", false, "/tmp not in memory"),
                    ("facts 1 1 1 1 2 0 tmpfs 15000", false, "too little room"), ("facts 1 1 1 1 2 0 tmpfs -", false, "room unknown") })
                { s.Answer = (c, i) => R(0, ans + "\n"); T.Eq(ready, (bool)o.EntryFacts()["ready"], why); }
                foreach (var bad in new[] { "facts 1 1 1 1 2 0 tmpfs", "fact 1 1 1 1 2 0 tmpfs 1", "" }) { s.Answer = (c, i) => R(0, bad + "\n"); T.Eq("shell-error", T.Code(() => o.EntryFacts(), "facts " + bad), "facts in another form: " + bad); }
                var fc = s.Commands.Last();
                T.True(fc.Contains("'/proc'/atags") && fc.Contains("'/sys/kernel/kexec_loaded'") && fc.Contains("'/sys/devices/sunxi_usb/usb_role'") && fc.Contains("df -k '/tmp'") && !fc.Contains(" > ") && !fc.Contains("rm "), "the facts: read only");
                // the image staged: its bytes on the command's input, its checksum read back in the console's memory
                var img = Encoding.ASCII.GetBytes("a stand-in backup image (tests only)"); var sha = ConsoleOps.Sha(img);
                T.Eq("source-mismatch", T.Code(() => o.EntryStage(Fence, img, ConsoleOps.Sha(Cmd("x"))), "sha"), "an image that is not its checksum: refused before anything is sent");
                int n0 = s.Commands.Count;
                s.Answer = (c, i) => c.Contains("cat > \"$i\"") ? R(0, "staged " + ConsoleOps.Sha(i) + "\n") : R(0);
                var file = o.EntryStage(Fence, img, sha);
                T.True(Regex.IsMatch(file, "^/tmp/ccs/entry-[0-9a-f]{8}/boot\\.img\\z"), "a new folder of the console's memory: " + file);
                T.True(s.Commands.Count == n0 + 1 && T.Same(s.Inputs.Last(), img) && s.Commands.Last().Contains("flock -n 9") && s.Commands.Last().Contains("mkdir \"$q\" || exit 3"), "one guarded command, the image its input, its folder made new");
                s.Answer = (c, i) => c.Contains("cat > \"$i\"") ? R(0, "staged " + ConsoleOps.Sha(Cmd("other")) + "\n") : R(0);
                n0 = s.Commands.Count;
                T.Eq("entry-stage", T.Code(() => o.EntryStage(Fence, img, sha), "read back otherwise"), "read back otherwise: refused");
                T.True(s.Commands.Count == n0 + 2 && s.Commands.Last().Contains("rm -f \"$i\" \"${i%/*}/memboot.log\"; rmdir \"${i%/*}\""), "and the staged copy and its folder removed again (only those)");
                // the memory boot
                foreach (var bad in new[] { null, "/tmp/ccs/boot.img", "/tmp/ccs/entry-0123456/boot.img", "/tmp/ccs/entry-01234567/../boot.img", "/var/lib/ccs/entry-01234567/boot.img" })
                    T.Eq("bad-args", T.Code(() => o.EntryGo(Fence, bad, sha), "file " + bad), "a staged file outside its form: " + bad);
                const string staged = "/tmp/ccs/entry-0123abcd/boot.img";
                s.Answer = (c, i) => R(0, "loaded\n"); T.Eq("loaded", o.EntryGo(Fence, staged, sha)["state"] as string, "the kernel holds the image");
                var g = s.Commands.Last();
                int gs = g.IndexOf("[ \"${c%% *}\" = '" + sha + "' ] || exit 4", StringComparison.Ordinal), gl = g.IndexOf("[ \"$l\" = 0 ] || exit 5", StringComparison.Ordinal), gm = g.IndexOf("memboot \"$i\" hakchi-clovershell", StringComparison.Ordinal);
                T.True(g.Contains("flock -n 9") && gs > 0 && gl > gs && gm > gl, "under the guard: the staged image checked again, no image loaded already, then hakchi's memboot");
                T.True(g.Contains("( trap '' HUP; . '/etc/preinit' && script_init && memboot \"$i\" hakchi-clovershell ) < /dev/null > \"${i%/*}/memboot.log\" 2>&1 & j=$!"), "hakchi's own console functions, in the background, its output kept beside the image");
                T.True(!g.Contains("nand") && !g.Contains("dd ") && !g.Contains("mtd") && !g.Contains("/var/lib"), "nothing of the console's storage is named");
                s.Answer = (c, i) => R(6, "ended memboot   boot img  refused\n"); var f = o.EntryGo(Fence, staged, sha);
                T.True((string)f["state"] == "failed" && ((string)f["detail"]).StartsWith("memboot", StringComparison.Ordinal), "memboot ended before loading it: failed, with its own first words");
                s.Answer = (c, i) => R(7, "slow\n"); T.Eq("unknown", o.EntryGo(Fence, staged, sha)["state"] as string, "not loaded in time and still running: unknown, never a refusal");
                s.Answer = (c, i) => R(4); T.Eq("entry-stage", T.Code(() => o.EntryGo(Fence, staged, sha), "changed"), "the staged image changed: nothing started");
                s.Answer = (c, i) => R(5); T.Eq("entry-loaded", T.Code(() => o.EntryGo(Fence, staged, sha), "loaded"), "an image loaded already (not this request's): nothing started");
                s.Answer = (c, i) => R(ConsoleOps.RequestBusy); T.Eq("request-outstanding", T.Code(() => o.EntryGo(Fence, staged, sha), "busy"), "an earlier request still running");
                SizesOk(s.Commands, "the entry's commands");
            });

            T.Add("ops", "entry: the automatic start on a scripted console: the menu, the demo, a menu still starting; a game or another program refused with nothing stopped", () =>
            {
                var img = Encoding.ASCII.GetBytes("a stand-in backup image (tests only)"); var sha = ConsoleOps.Sha(img);
                (Dictionary<string, object> r, EntryConsole con, List<string> stages, ScriptedShell sh) Run(EntryConsole c)
                {
                    var s = new ScriptedShell { Answer = c.Answer }; var stages = new List<string>();
                    Dictionary<string, object> r;
                    try { r = new ConsoleOps(s, null).EntryRun(Owner, Fence, img, sha, (n, f) => stages.Add(n)); } catch (ShellException) { r = null; }
                    SizesOk(s.Commands, "the start (" + c.Screen0 + ")");
                    T.True(!c.Did.Any(d => d.StartsWith("unexpected", StringComparison.Ordinal)), "only the start's own commands (" + c.Screen0 + "): " + Seq(c.Did));
                    return (r, c, stages, s);
                }
                var (r1, c1, st1, _) = Run(new EntryConsole("menu"));
                T.True((string)r1["state"] == "loaded" && (bool)r1["paused"] && Seq(c1.Did) == "begin,pause,state,stage,go" && Seq(st1) == "begin,stage,go",
                       "the menu on the TV: begun, paused, checked stopped, staged, memboot started and loaded (" + Seq(c1.Did) + " / " + Seq(st1) + ")");
                var (r2, c2, st2, s2) = Run(new EntryConsole("demo"));
                T.True((string)r2["state"] == "loaded" && Seq(c2.Did) == "begin,scan,demo-pause,state,stage,go" && Seq(st2) == "begin,demo-end,stage,go",
                       "the automatic demo: found, ended by the demo pause with its identity, then the same start (" + Seq(c2.Did) + " / " + Seq(st2) + ")");
                T.True(s2.Commands.Any(c => c.Contains("kill -STOP 4242")) && !s2.Commands.Any(c => c.Contains("shutdown.txt") || c.Contains("system-save")), "the demo's own process held and let go to end; no setting of the console is read or written for it");
                var (r3, c3, st3, _) = Run(new EntryConsole("demo") { DemoChanges = 1 });
                T.True((string)r3["state"] == "loaded" && Seq(c3.Did) == "begin,scan,demo-changed,scan,demo-pause,state,stage,go", "a demo that changed between the look and the pause (the next one began): looked at again from the start (" + Seq(c3.Did) + " / " + Seq(st3) + ")");
                var (r4, c4, st4, _) = Run(new EntryConsole("starting"));
                T.True((string)r4["state"] == "loaded" && Seq(c4.Did) == "begin,scan,scan,pause,state,stage,go" && st4.Count(x => x == "menu-wait") == 2, "a menu still starting: awaited, then paused (" + Seq(c4.Did) + ")");
                // a game or another program on the TV, started from the menu: checked EntryScreenChecks times in a row, refused, nothing stopped
                foreach (var (screen, why) in new[] { ("game", "game"), ("resumed", "game"), ("unclear", "unclear"), ("program", "program") })
                {
                    var (r, c, st, s) = Run(new EntryConsole(screen));
                    T.True((string)r["state"] == "refused" && (string)r["why"] == why && r["menu"] == null && Seq(c.Did) == "begin," + string.Join(",", Enumerable.Repeat("scan", ConsoleOps.EntryScreenChecks)) && !s.Commands.Any(x => x.Contains("kill -")),
                           screen + " on the TV: checked " + ConsoleOps.EntryScreenChecks + " times, refused as " + why + ", nothing stopped, staged or started (" + Seq(c.Did) + ")");
                }
                // what opened at power-on, without the menu (CCS HOME, CCS Nucleus's chooser): nothing to pause, and the memory boot would end it
                foreach (var (screen, why) in new[] { ("home", "home"), ("chooser", "chooser") })
                {
                    var (r, c, _, s) = Run(new EntryConsole(screen));
                    T.True((string)r["state"] == "refused" && (string)r["why"] == why && Seq(c.Did) == "begin,pause-none,state,screen" && !s.Commands.Any(x => x.Contains("kill -")), screen + " at power-on: refused, nothing stopped (" + Seq(c.Did) + ")");
                }
                var (r9, c9, _, _) = Run(new EntryConsole("held"));
                T.True((string)r9["state"] == "loaded" && !(bool)r9["paused"] && Seq(c9.Did) == "begin,pause-none,state,screen,stage,go", "a menu paused already, nothing on the screen: the start goes on (" + Seq(c9.Did) + ")");
                var (r5, c5, _, _) = Run(new EntryConsole("stuck"));
                T.True((string)r5["state"] == "refused" && (string)r5["why"] == "running" && r5["menu"] != null && Seq(c5.Did) == "begin,pause,resume", "a menu that did not stop in time: refused, the menu this request paused started again (" + Seq(c5.Did) + ")");
                var (r6, c6, _, _) = Run(new EntryConsole("menu") { Go = "failed" });
                T.True((string)r6["state"] == "failed" && r6["menu"] != null && Seq(c6.Did) == "begin,pause,state,stage,go,resume,unstage", "memboot refused the image: the menu started again, the staged copy removed (" + Seq(c6.Did) + ")");
                var (r7, c7, _, _) = Run(new EntryConsole("menu") { Stage = "otherwise" });
                T.True((string)r7["state"] == "failed" && (string)r7["code"] == "entry-stage" && Seq(c7.Did) == "begin,pause,state,stage,unstage,resume", "the image read back otherwise: nothing started, the copy removed, the menu started again (" + Seq(c7.Did) + ")");
                var (r8, c8, _, _) = Run(new EntryConsole("menu") { Go = "lost" });
                T.True(r8 == null && c8.Did.Last() == "go", "the connection ending as memboot ends hakchi's network shell: nothing more is sent (the restart is under way)");
            });

            T.Add("ops", "entry: the worker's backup-entry request (check, the image in pieces, start) through the client the backup worker uses", () =>
            {
                var img = new byte[1300 * 1000]; new Random(5).NextBytes(img); var sha = ConsoleOps.Sha(img);
                JObj Start() => new JObj { { "step", "start" }, { "owner", Owner }, { "fence", Fence }, { "sha256", sha } };
                void SendImage(EntryLink l, int piece)
                {
                    for (int off = 0; off < img.Length; off += piece)
                    {
                        var n = Math.Min(piece, img.Length - off); var b = new byte[n]; Array.Copy(img, off, b, 0, n);
                        var a = l.Call("backup-entry", new JObj { { "step", "image" }, { "offset", (long)off }, { "total", (long)img.Length }, { "sha256", sha }, { "data", Convert.ToBase64String(b) } }, null, 10000);
                        T.Eq(off + n == img.Length, (bool)a["complete"], "piece at " + off);
                    }
                }
                using (var link = InProcess(new ScriptedShell { Answer = new EntryConsole("menu").Answer }, attach: false))
                {
                    T.Eq("not-connected", T.Throws<EntryLink.Failed>(() => link.Call("backup-entry", Start(), null, 10000), "start first").Code, "nothing without a connection");
                    link.Call("shutdown", null, null, 5000);
                }
                var con = new EntryConsole("demo");
                using (var link = InProcess(new ScriptedShell { Answer = con.Answer }))
                {
                    T.True(link.Call("capabilities", null, null, 10000).A("features").OfType<string>().Contains("backup-entry"), "the feature");
                    T.Eq("bad-args", T.Throws<EntryLink.Failed>(() => link.Call("backup-entry", Start(), null, 10000), "no image").Code, "a start without the image: refused");
                    T.Eq("wrong-console", link.Call("backup-entry", new JObj { { "step", "check" }, { "expect_console", ConsoleNameBook.KeyOf(EntryConsole.HwidB) } }, null, 10000).S("state"), "another console expected: wrong-console");
                    var chk = link.Call("backup-entry", new JObj { { "step", "check" }, { "expect_console", ConsoleNameBook.KeyOf(EntryConsole.HwidA) }, { "expect_model", ConsoleModels.Nes.Id } }, null, 10000);
                    T.True(chk.S("state") == "ready" && chk.S("console_key") == ConsoleNameBook.KeyOf(EntryConsole.HwidA) && chk.S("model") == ConsoleModels.Nes.Id, "this console, ready: " + Json.Write(chk));
                    SendImage(link, 512 * 1024);
                    var stages = new List<string>();
                    var r = link.Call("backup-entry", Start(), p => { var st = p.S("stage"); if (st != null) stages.Add(st); }, 60000);
                    T.True(r.S("state") == "loaded" && Seq(stages) == "begin,demo-end,stage,go" && T.Same(con.Staged, img), "started: each step told, the whole image staged (" + Seq(stages) + ")");
                    T.Eq("bad-args", T.Throws<EntryLink.Failed>(() => link.Call("backup-entry", Start(), null, 10000), "again").Code, "the image is used once");
                    T.Eq("bad-args", T.Throws<EntryLink.Failed>(() => link.Call("backup-entry", new JObj { { "step", "image" }, { "offset", 5L }, { "total", (long)img.Length }, { "sha256", sha }, { "data", "AAAA" } }, null, 10000), "gap").Code, "a piece out of order: refused");
                    T.Eq("bad-args", T.Throws<EntryLink.Failed>(() => link.Call("backup-entry", new JObj { { "step", "image" }, { "offset", 0L }, { "total", 17L * 1000 * 1000 }, { "sha256", sha }, { "data", "AAAA" } }, null, 10000), "big").Code, "an image larger than any backup program: refused");
                    link.Call("shutdown", null, null, 5000);
                }
                // a different console between the check and the start: refused before anything is done
                var con2 = new EntryConsole("menu");
                using (var link = InProcess(new ScriptedShell { Answer = con2.Answer }))
                {
                    link.Call("backup-entry", new JObj { { "step", "check" } }, null, 10000);
                    SendImage(link, 500 * 1000);
                    con2.Hwid = EntryConsole.HwidB;
                    T.Eq("wrong-console", T.Throws<EntryLink.Failed>(() => link.Call("backup-entry", Start(), null, 10000), "swapped").Code, "another console at the start: refused");
                    T.True(Seq(con2.Did) == "identify,facts,identify", "nothing begun or staged on it: " + Seq(con2.Did));
                    link.Call("shutdown", null, null, 5000);
                }
                // a console not ready for the memory boot: never started (the check says so)
                var con4 = new EntryConsole("menu") { Facts = "facts 1 1 1 1 2 0 ext4 120000" };
                using (var link = InProcess(new ScriptedShell { Answer = con4.Answer }))
                {
                    T.Eq("not-ready", link.Call("backup-entry", new JObj { { "step", "check" } }, null, 10000).S("state"), "not ready: said so");
                    SendImage(link, 512 * 1024);
                    T.Eq("wrong-console", T.Throws<EntryLink.Failed>(() => link.Call("backup-entry", Start(), null, 10000), "not ready").Code, "a start after a check that did not find it ready: refused");
                    T.True(!con4.Did.Contains("begin") && !con4.Did.Contains("stage"), "nothing begun or staged: " + Seq(con4.Did));
                    link.Call("shutdown", null, null, 5000);
                }
                // the write tier closed: the start is refused before anything (the check and the image are reads)
                var con3 = new EntryConsole("menu");
                using (var link = InProcess(new ScriptedShell { Answer = con3.Answer }, writes: false))
                {
                    link.Call("backup-entry", new JObj { { "step", "check" } }, null, 10000);
                    T.Eq("physical-disabled", T.Throws<EntryLink.Failed>(() => link.Call("backup-entry", Start(), null, 10000), "tier").Code, "the start needs the write tier");
                    T.True(Seq(con3.Did) == "identify,facts", "nothing but the check ran: " + Seq(con3.Did));
                    link.Call("shutdown", null, null, 5000);
                }
            });

            T.Add("fidelity", "demo on the console's own BusyBox: NES and SNES demos read from /proc, the demo held, checked again and ended; a game and a changed demo left alone", () =>
            {
                var sh = FidelityTests.Sh(); int c0 = sh.Commands.Count;
                var o = new ConsoleOps(sh, null); o.RequestBegin(Fence);
                // two real processes, started inside a command that stays open until the test lets it go: WSL ends what a call started when
                // that call ends
                var holders = new List<Thread>();
                string[] Start()
                {
                    var list = "/.pids-" + holders.Count;
                    var t = new Thread(() =>
                    {
                        try { FRaw("/usr/bin/setsid /bin/sleep 300 </dev/null >/dev/null 2>&1 & echo $! > '$SIM" + list + "'; /usr/bin/setsid /bin/sleep 300 </dev/null >/dev/null 2>&1 & echo $! >> '$SIM" + list + "'; " +
                                   "i=0; while [ ! -e '$SIM/.release' ] && [ $i -lt 100 ]; do sleep 1; i=$((i+1)); done; echo released"); }
                        catch (Exception) { }
                    }) { IsBackground = true };
                    t.Start(); holders.Add(t);
                    for (int i = 0; i < 100; i++)
                    {
                        var two = FRaw("cat '$SIM" + list + "' 2>/dev/null").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                        if (two.Length == 2) return two;
                        Thread.Sleep(200);
                    }
                    throw new Exception("the stand-in processes did not start");
                }
                string State(string pid) => FRaw("s=; while read -r k v r; do [ \"$k\" = State: ] && s=$v; done 2>/dev/null < /proc/" + pid + "/status; echo ${s:-gone}");   // (the console's BusyBox has no sed)
                bool Alive(string pid) => FRaw("kill -0 " + pid + " 2>/dev/null && echo alive || echo ended") == "alive";
                bool Exists(string p) => FRaw("[ -e '$SIM" + p + "' ] && echo yes || echo no") == "yes";
                void Proc(string pid, string comm, string ppid, long start, byte[] cmd, bool screen)
                {
                    var esc = string.Concat(cmd.Select(b => "\\" + Convert.ToString(b, 8).PadLeft(3, '0')));
                    T.Eq("ok", FRaw("d='$SIM/proc/" + pid + "'; mkdir -p \"$d/fd\" '$SIM/dev' && touch '$SIM/dev/fb0' && echo " + comm + " > \"$d/comm\" && echo '" + pid + " (" + comm + ") S " + ppid + " " + pid + " " + pid + " 0 -1 4194560 100 0 0 0 10 5 0 0 20 0 3 0 " + start + " 123456 789' > \"$d/stat\" && printf '" + esc + "' > \"$d/cmdline\"" +
                                    (screen ? " && ln -s '$SIM/dev/fb0' \"$d/fd/7\"" : "") + " && ln -s /dev/null \"$d/fd/0\" && echo ok"), "the stand-in /proc entry of " + comm);
                    T.Eq(ConsoleOps.Sha(cmd), FRaw("sha256sum '$SIM/proc/" + pid + "/cmdline' | cut -d' ' -f1"), "its cmdline, byte for byte");
                }
                void Clean() => FRaw("rm -rf '$SIM/proc' '$SIM/tmp/ccs/menu-paused' '$SIM/.held-at-uistop'; echo clean");
                T.Eq("ok", FRaw("mv '$SIM/.bin/hakchi' '$SIM/.bin/hakchi.console' && cat > '$SIM/.bin/hakchi' <<'X'\n#!/bin/sh\n" +
                                "# a stand-in for hakchi's uistop (killall clover-mcp, then uikill TERM to what holds the screen): their /proc entries go, the held demo is sent TERM\n" +
                                "[ \"$1\" = uistop ] || exit 9\n" +
                                "for p in '$SIM'/proc/[0-9]*; do n=$(cat \"$p/comm\" 2>/dev/null); q=${p##*/}; case \"$n\" in clover-mcp) rm -rf \"$p\";; kachikachi|canoe*) while read -r k v r; do [ \"$k\" = State: ] && echo $v >> '$SIM/.held-at-uistop'; done < /proc/$q/status; kill -TERM $q 2>/dev/null; rm -rf \"$p\";; esac; done\n" +
                                "X\nchmod 755 '$SIM/.bin/hakchi' && echo ok"), "the stand-in for hakchi's uistop");
                var pids = new List<string>();
                try
                {
                    foreach (var (comm, cmd, what) in new[] { ("kachikachi", Cmd(NesDemo()), "NES Classic"), ("canoe-shvc", Cmd(SnesDemo), "Super NES Classic") })
                    {
                        Clean();
                        var two = Start(); var demo = two[0]; var mcp = two[1]; pids.AddRange(two);
                        Proc(mcp, "clover-mcp", "1", 500, Cmd("/usr/bin/clover-mcp"), false);
                        Proc(demo, comm, mcp, 987654, cmd, true);
                        var p = o.MenuPause(Owner, Token, Fence);
                        T.True((string)p["state"] == "demo" && (string)p["demo"] == demo + " 987654 " + ConsoleOps.Sha(cmd), what + " demo found from /proc by the console's own BusyBox: " + J(p));
                        var mode = (Dictionary<string, object>)((List<object>)p["screen_modes"])[0];
                        T.True((bool)mode["started_by_menu"] && (bool)mode["replay"] && !(bool)mode["save_options"], what + ": its facts read");
                        T.Eq("S", State(demo), what + ": nothing stopped by the look");
                        var d = o.MenuPause(Owner, Token, Fence, (string)p["demo"]);
                        T.True((bool)d["paused"] && (bool)d["demo"], what + " demo ended for the pause: " + J(d));
                        T.Eq("T", FRaw("cat '$SIM/.held-at-uistop'"), what + ": held (stopped) while the mark was written and hakchi's uistop ran");
                        for (int i = 0; i < 50 && Alive(demo); i++) Thread.Sleep(100);
                        T.True(!Alive(demo), what + ": let go, it ended on the TERM it was sent");
                        T.Eq(Owner + " " + Token, FRaw("tr '\\n' ' ' < '$SIM/tmp/ccs/menu-paused'"), what + ": the mark names the operation and the request whose stop finished");
                    }
                    // a game someone started: never stopped, nothing written
                    {
                        Clean();
                        var two = Start(); var game = two[0]; var mcp = two[1]; pids.AddRange(two);
                        Proc(mcp, "clover-mcp", "1", 500, Cmd("/usr/bin/clover-mcp"), false);
                        Proc(game, "kachikachi", mcp, 987654, Cmd(NesGame), true);
                        var p = o.MenuPause(Owner, Token, Fence);
                        T.True((string)p["state"] == "program" && (string)p["kind"] == "game", "a game someone started: a game, " + J(p));
                        T.True(State(game) == "S" && !Exists("/tmp/ccs/menu-paused") && !Exists("/.held-at-uistop"), "never stopped, no mark, hakchi's uistop never run");
                        // the demo pause asked for this process with a demo's checksum: not that demo, so the check refuses before the hold
                        var d = o.MenuPause(Owner, Token, Fence, game + " 987654 " + ConsoleOps.Sha(Cmd(NesDemo())));
                        T.True(!(bool)d["paused"] && (bool)d["demo_changed"] && State(game) == "S" && !Exists("/tmp/ccs/menu-paused"), "the demo pause on a process that is not that demo: nothing stopped or written");
                    }
                    // the demo changed between the look and the pause (the menu started the next one): left alone
                    {
                        Clean();
                        var two = Start(); var demo = two[0]; var mcp = two[1]; pids.AddRange(two);
                        Proc(mcp, "clover-mcp", "1", 500, Cmd("/usr/bin/clover-mcp"), false);
                        Proc(demo, "kachikachi", mcp, 987654, Cmd(NesDemo()), true);
                        var p = o.MenuPause(Owner, Token, Fence);
                        T.Eq("ok", FRaw("echo '" + demo + " (kachikachi) S " + mcp + " " + demo + " " + demo + " 0 -1 4194560 100 0 0 0 10 5 0 0 20 0 3 0 987999 123456 789' > '$SIM/proc/" + demo + "/stat' && echo ok"), "the next demo's start time");
                        var d = o.MenuPause(Owner, Token, Fence, (string)p["demo"]);
                        T.True(!(bool)d["paused"] && (bool)d["demo_changed"] && State(demo) == "S" && !Exists("/tmp/ccs/menu-paused"), "another start time: nothing stopped or written");
                        // another program on the screen beside it: never the demo
                        Proc("98765", "ccs-player", "1", 77, Cmd("ccs-player"), true);
                        p = o.MenuPause(Owner, Token, Fence);
                        T.True((string)p["state"] == "program" && (string)p["kind"] == "unclear", "the demo and another holder: unclear, " + J(p));
                    }
                }
                finally
                {
                    FRaw("kill " + string.Join(" ", pids) + " 2>/dev/null; touch '$SIM/.release'; mv -f '$SIM/.bin/hakchi.console' '$SIM/.bin/hakchi'; rm -rf '$SIM/proc' '$SIM/dev' '$SIM/tmp/ccs/menu-paused' '$SIM/.held-at-uistop'; echo restored");
                    foreach (var t in holders) t.Join(15000);
                    FRaw("rm -f '$SIM/.release' '$SIM'/.pids-*; echo ok");
                }
                SizesOk(sh.Commands.Skip(c0).ToList(), "the demo on BusyBox");
            });

            T.Add("fidelity", "entry on the console's own BusyBox: its facts, the image staged in memory and read back, hakchi's memboot started and awaited", () =>
            {
                var sh = FidelityTests.Sh(); int c0 = sh.Commands.Count;
                var o = new ConsoleOps(sh, null); o.RequestBegin(Fence);
                T.Eq("ok", FRaw("[ ! -e '$SIM/.bin/kexec' ] && [ ! -e '$SIM/.bin/sntool' ] && [ ! -e '$SIM/etc/preinit' ] && [ ! -e '$SIM/sys' ] && [ ! -e '$SIM/proc' ] && " +
                                "mkdir -p '$SIM/sys/kernel' '$SIM/sys/devices/sunxi_usb' '$SIM/proc' && echo 0 > '$SIM/sys/kernel/kexec_loaded' && echo 2 > '$SIM/sys/devices/sunxi_usb/usb_role' && touch '$SIM/proc/atags' && " +
                                "printf 'rootfs / rootfs rw 0 0\\ntmpfs /tmp tmpfs rw,relatime 0 0\\n' > '$SIM/proc/mounts' && " +
                                "printf '#!/bin/sh\\nexit 0\\n' > '$SIM/.bin/kexec' && printf '#!/bin/sh\\nexit 0\\n' > '$SIM/.bin/sntool' && chmod 755 '$SIM/.bin/kexec' '$SIM/.bin/sntool' && " +
                                // a stand-in for hakchi's console functions: memboot names what it was given and the lock it holds (the request's own,
                                // inherited), waits until the test lets it go, then loads the image (the kernel's flag) and keeps running, as the real one does
                                // until kexec -e; or refuses it
                                "cat > '$SIM/etc/preinit' <<'X'\nscript_init(){ :; }\nmemboot(){ echo \"memboot $1 $2\"; echo \"lock $(readlink /proc/self/fd/9)\"; [ -f \"$1\" ] || return 1; [ \"$(cat '$SIM/.memboot-mode' 2>/dev/null)\" = refuse ] && { echo 'boot image refused'; return 1; }; " +
                                "i=0; while [ ! -e '$SIM/.memboot-go' ] && [ $i -lt 60 ]; do sleep 1; i=$((i+1)); done; echo 1 > '$SIM/sys/kernel/kexec_loaded'; sleep 2; }\nX\necho ok"),
                     "the stand-ins");
                try
                {
                    var f = o.EntryFacts();
                    T.True((bool)f["ready"] && (bool)f["tmp_ram"] && (long)f["tmp_free_bytes"] > ConsoleOps.EntryMinFreeBytes, "the facts, read by the console's own shell: " + J(f));
                    var img = new byte[300 * 1000]; new Random(3).NextBytes(img); var sha = ConsoleOps.Sha(img);
                    var file = o.EntryStage(Fence, img, sha); var dir = file.Substring(0, file.LastIndexOf('/'));
                    T.Eq(sha, FRaw("sha256sum '$SIM" + file + "' | cut -d' ' -f1"), "the image staged whole in the console's memory folder");
                    // the start on its own thread; while memboot runs (WSL ends what a call started when that call ends, so it is looked at while
                    // the call is open; on a console memboot keeps running after the command has answered, holding the same lock)
                    Dictionary<string, object> g = null; Exception ge = null;
                    var go = new Thread(() => { try { g = o.EntryGo(Fence, file, sha); } catch (Exception e) { ge = e; } }) { IsBackground = true };
                    go.Start();
                    string[] log = new string[0];
                    for (int i = 0; i < 150 && log.Length < 2; i++) { log = FRaw("cat '$SIM" + dir + "/memboot.log' 2>/dev/null").Replace(FidelityTests.Sh().Sim, "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray(); if (log.Length < 2) Thread.Sleep(200); }
                    T.True(log.Length >= 2 && log[0] == "memboot " + file + " hakchi-clovershell", "memboot given the staged image and hakchi's clovershell, its output kept: " + string.Join(" | ", log));
                    T.Eq("lock " + ConsolePath.RequestLock, log[1], "memboot holds the request's own lock (the shell's descriptor 9, inherited): it keeps every later request out until the console restarts");
                    T.Eq("request-outstanding", T.Code(() => new ConsoleOps(sh, null).EntryGo(Fence, file, sha), "while"), "while memboot runs: no other request runs beside it");
                    FRaw("touch '$SIM/.memboot-go'; echo ok");
                    T.True(go.Join(70000) && ge == null && g != null, "the start answered: " + ge?.Message);
                    T.Eq("loaded", g["state"] as string, "hakchi's memboot started in the background and awaited: " + J(g));
                    FRaw("sleep 3; echo ok");
                    T.Eq("entry-loaded", T.Code(() => o.EntryGo(Fence, file, sha), "again"), "an image loaded already: memboot not started again");
                    FRaw("echo 0 > '$SIM/sys/kernel/kexec_loaded'; echo refuse > '$SIM/.memboot-mode'; echo ok");
                    var r = o.EntryGo(Fence, file, sha);
                    T.True((string)r["state"] == "failed" && ((string)r["detail"]).Contains("boot image refused"), "memboot refusing the image: failed, with its words: " + J(r));
                    FRaw("printf 'x' >> '$SIM" + file + "'; echo changed");
                    T.Eq("entry-stage", T.Code(() => o.EntryGo(Fence, file, sha), "changed"), "a staged image that changed: memboot never started");
                    o.EntryUnstage(Fence, file);
                    T.Eq("gone", FRaw("[ -e '$SIM" + dir + "' ] && echo there || echo gone"), "the staged copy and its folder removed");
                }
                finally { FRaw("touch '$SIM/.memboot-go'; rm -rf '$SIM/sys' '$SIM/etc/preinit' '$SIM/proc' '$SIM/.bin/kexec' '$SIM/.bin/sntool' '$SIM/.memboot-mode' '$SIM'/tmp/ccs/entry-*; echo ok"); FRaw("sleep 2; rm -f '$SIM/.memboot-go'; echo ok"); }
                SizesOk(sh.Commands.Skip(c0).ToList(), "the entry on BusyBox");
            });

            // ------------------------------------------------------------------ the hand-off, as both programs ask for it
            T.Add("handoff", "automatic start: a prepared console in its normal mode, its demo ended, restarted into the backup program and backed up as the same console", () =>
            {
                var (dir, s) = Work("auto");
                try
                {
                    var folder = PreparedConsole(dir);
                    var con = new EntryConsole("demo");
                    var evs = Drive(s, folder, con);
                    var res = evs.Last(); var key = ConsoleNameBook.KeyOf(EntryConsole.HwidA);
                    var stages = evs.Where(e => e.S("event") == "progress" && e.S("phase") == "entry").Select(e => e.S("stage")).ToList();
                    T.True(res.S("state") == "complete-one-copy" && res.S("console_key") == key, "the backup made after the automatic start, of the same console: " + res.S("state") + " " + res.S("problem") + " " + res.S("detail"));
                    T.True(Seq(stages) == "connect,check,begin,demo-end,stage,go", "each step told: " + Seq(stages));
                    T.True(Seq(con.Did) == "identify,facts,identify,begin,scan,demo-pause,state,stage,go", "on the console in its normal mode: checked, the demo ended for the pause, staged, memboot (" + Seq(con.Did) + ")");
                    T.True(T.Same(con.Staged, RecoveryImages.ImageFile(ImageKind.Backup).bytes), "the image staged is the embedded backup program, byte for byte");
                    T.True(Json.Parse(File.ReadAllText(Path.Combine(folder, "session.json"))).S("image") == RecoveryImages.IdOf(ImageKind.Backup).id, "the console then runs the backup program, by its own id");
                    var made = Directory.GetFiles(s.PrimaryFolder, "*", SearchOption.AllDirectories).Length;
                    T.True(made > 0 && evs.Count(e => e.S("event") == "result") == 1, "a backup made, one result (" + made + " files)");
                    // the manual start, as always: no console worker asked
                    var con2 = new EntryConsole("menu");
                    var ev2 = Drive(s, folder, con2, auto: false);
                    T.True(ev2.Last().S("state") == "complete-one-copy" && ev2.Last().S("console_key") == key && con2.Did.Count == 0 && !ev2.Any(e => e.S("phase") == "entry"), "Start Backup in recovery mode: the recovery session as always, the normal-mode console never asked (" + ev2.Last().S("state") + ")");
                }
                finally { Remove(dir); }
            });

            T.Add("handoff", "automatic start: what cannot start this way says so and changes nothing; a game is refused; a restart that does not arrive is reported", () =>
            {
                var key = ConsoleNameBook.KeyOf(EntryConsole.HwidA);
                var (dir, s) = Work("refused");
                try
                {
                    var folder = Path.Combine(dir, "console"); Directory.CreateDirectory(folder);
                    foreach (var (setup, want, why) in new (Action<EntryConsole>, string, string)[]
                    {
                        (c => c.OldHakchi = true, "entry-manual:not-prepared", "a console whose hakchi cannot be asked (no /var/version)"),
                        (c => c.Facts = "facts 0 1 1 1 2 0 tmpfs 120000", "entry-manual:not-ready", "a console without what hakchi's memory boot needs"),
                        (c => c.Unreachable = true, "entry-manual:not-reachable", "no console answering in its normal mode (a stock console, or one in recovery mode)"),
                        (c => c.Hwid = EntryConsole.HwidB, "wrong-console", "another console than the one the request names"),
                        (c => c.Screen = c.Screen0 = "game", "entry-refused:game", "a game someone started"),
                        (c => c.Screen = c.Screen0 = "unclear", "entry-refused:unclear", "an emulator whose launch could not be told"),
                        (c => c.Screen = c.Screen0 = "home", "entry-refused:home", "CCS HOME opened at power-on"),
                        (c => c.Go = "failed", "entry-manual:failed", "memboot refusing the image"),
                    })
                    {
                        var con = new EntryConsole("menu"); setup(con);
                        var evs = Drive(s, folder, con, key);
                        var res = evs.Last(); var got = res.S("state") + (res.S("reason") != null ? ":" + res.S("reason") : res.S("why") != null ? ":" + res.S("why") : "");
                        T.True(got == want && !string.IsNullOrEmpty(res.S("problem")), why + ": " + got + " (" + res.S("problem") + ")");
                        T.True(Directory.GetFileSystemEntries(folder).Length == 0 && !Directory.Exists(s.PrimaryFolder), why + ": the backup program never started here, nothing made");
                        T.True(!con.Did.Contains("stage") || want == "entry-manual:failed", why + ": nothing staged (" + Seq(con.Did) + ")");
                        if (want == "entry-refused:game") T.True(!con.Did.Contains("pause") && !con.Did.Contains("demo-pause") && res.O("menu") == null, "the game left as it is, nothing paused");
                        if (want == "entry-manual:failed") T.True(con.Did.Contains("resume") && res.O("menu") != null, "after memboot refused it: the menu started again, and the result says so");
                    }
                    // the console restarting into the program and not coming back as it: reported, never a backup
                    var lost = new EntryConsole("menu") { Go = "lost" };
                    var le = Drive(s, folder, lost, key);
                    T.True(le.Last().S("state") == "handoff-failed" && !string.IsNullOrEmpty(le.Last().S("problem")) && !Directory.Exists(s.PrimaryFolder), "the connection ending at the restart, and no backup program answering: handoff-failed (" + le.Last().S("state") + ")");
                    T.True(lost.Did.Last() == "go", "nothing sent after memboot");
                }
                finally { Remove(dir); }
            });
        }

        // ------------------------------------------------------------------ a scripted console in its normal mode (hakchi, SSH)
        sealed class EntryConsole
        {
            public const string HwidA = "0461aaaa 88180000 1e670000 6c118000", HwidB = "0461bbbb 88180000 1e670000 6c118000";
            /// <summary>menu (on the TV), none (paused by this request), held (paused before), stuck (does not stop), starting, demo, game, resumed,
            /// unclear, program (started from the menu), home, chooser (opened at power-on, no menu manager)</summary>
            public string Screen, Screen0, Go = "loaded", Stage = "ok", Facts = "facts 1 1 1 1 2 0 tmpfs 120000", Hwid = HwidA;
            public bool OldHakchi, Unreachable; public int DemoChanges, Starting = 2;
            public byte[] Staged;
            public readonly List<string> Did = new List<string>();
            static readonly byte[] Demo = Cmd(NesDemo());
            public EntryConsole(string screen) { Screen = Screen0 = screen; }

            string ScanAnswer()
            {
                switch (Screen)
                {
                    case "demo": return Holder("kachikachi", 4242, 123456 + DemoChanges, true, Demo) + "start 0 0 1\nmenu 3 0\n";
                    case "game": return Holder("kachikachi", 4242, 123456, true, Cmd(NesGame)) + "start 0 0 1\nmenu 3 0\n";
                    case "resumed": return Holder("kachikachi", 4242, 123456, true, Cmd(NesResumed)) + "start 0 0 1\nmenu 3 0\n";
                    case "unclear": return "screen kachikachi\nhold 4242 123456 1 - \nstart 0 0 1\nmenu 3 0\n";
                    case "program": return Holder("some-app", 99, 5, true, Cmd("some-app")) + "start 0 0 1\nmenu 3 0\n";
                    case "home": return Holder("ccs-player", 99, 5, false, Cmd("ccs-player")) + "start 0 0 1\nmenu 0 0\n";
                    case "chooser": return Holder("ccs-home", 99, 5, false, Cmd("ccs-home")) + "start 0 0 1\nmenu 0 0\n";
                    case "starting": return "start 0 0 0\nmenu 1 0\n";
                    default: return "start 0 0 0\nmenu 0 0\n";
                }
            }

            public Tuple<int, string, string> Answer(string c, byte[] input)
            {
                lock (Did)
                {
                    if (Unreachable) throw new ShellLostException("no console answers");
                    // hakchi.cs's identification (ConsoleOps.Identify)
                    if (c == "hakchi ismdPartitioning") { Did.Add("identify"); return R(1); }
                    if (c.StartsWith("source /hakchi/config", StringComparison.Ordinal)) return R(1);
                    if (c == "hakchi hwid") return R(0, Hwid + "\n");
                    if (c == "cat /proc/sys/kernel/osrelease") return R(0, OldHakchi ? "3.4.112\n" : "3.4.113.29-madmonkey\n");
                    if (c == "[ -f /var/version ] && echo \"yes\"") return OldHakchi ? R(1) : R(0, "yes\n");
                    if (c.StartsWith("source /var/version", StringComparison.Ordinal)) return R(0, "1.0.3 3.4.113 v1.0.4-126\n");
                    if (c.StartsWith("hakchi eval", StringComparison.Ordinal)) return R(0, "nes-usa\n");
                    if (c == "hakchi currentFirmware") return R(0, "_nand_\n");
                    if (c == "cat /etc/clover/boardtype") return R(0, "dp-nes\n");
                    if (c == "cat /etc/clover/REGION") return R(0, "EUR_USA\n");
                    if (c.EndsWith("done < /proc/mounts", StringComparison.Ordinal)) return R(0, "/dev/nandc ext4\n");
                    // the start's own commands
                    if (c.Contains("echo \"facts ")) { Did.Add("facts"); return R(0, Facts + "\n"); }
                    if (c.Contains("echo begun")) { Did.Add("begin"); return R(0, "begun\n"); }
                    if (c.Contains("kill -STOP"))
                    {
                        if (DemoChanges > 0) { DemoChanges--; Did.Add("demo-changed"); return R(7, "demo changed\n"); }
                        Did.Add("demo-pause"); Screen = "none"; return R(0, "paused demo\n");
                    }
                    if (c.Contains("hakchi uistop") && c.Contains("paused already"))
                    {
                        switch (Screen)
                        {
                            case "menu": Did.Add("pause"); Screen = "none"; return R(0, "paused now\n");
                            case "stuck": Did.Add("pause"); return R(5, "menu 1 0\n");
                            case "none": case "held": case "home": case "chooser": Did.Add("pause-none"); return R(0, ScanAnswer() + "paused already\n");
                            case "starting": { Did.Add("scan"); var a = ScanAnswer(); if (--Starting <= 0) Screen = "menu"; return R(3, a); }
                            default: Did.Add("scan"); return R(3, ScanAnswer());
                        }
                    }
                    if (c.Contains("echo free")) { Did.Add("state"); return R(0, (Screen == "none" ? "held " + Owner + "\nstop " + Token + "\n" : "free\nstop\n") + "menu 0 0\n"); }
                    if (c.Contains("echo \"start $r $k $s\"")) { Did.Add("screen"); return R(0, ScanAnswer()); }
                    if (c.Contains("cat > \"$i\"")) { Did.Add("stage"); Staged = input; return R(0, "staged " + (Stage == "ok" ? ConsoleOps.Sha(input) : ConsoleOps.Sha(Cmd("other"))) + "\n"); }
                    if (c.Contains("memboot \"$i\" hakchi-clovershell"))
                    {
                        Did.Add("go");
                        if (Go == "failed") return R(6, "ended memboot boot img refused\n");
                        if (Go == "lost") throw new ShellLostException("the console's network shell ended");
                        return R(0, "loaded\n");
                    }
                    if (c.Contains("rm -f \"$i\"")) { Did.Add("unstage"); return R(0); }
                    if (c.Contains("running already")) { Did.Add("resume"); return R(0, "running now\n"); }
                    Did.Add("unexpected " + c.Substring(0, Math.Min(60, c.Length)));
                    return R(127, "", "not scripted");
                }
            }
        }

        /// <summary>the console worker in this process (its protocol over pipes) on the given console, through the client the backup worker
        /// uses (EntryLink). attach: the console already attached (no connect, so no console lock); otherwise connect reaches it</summary>
        static EntryLink InProcess(IConsoleShell console, bool writes = true, bool unreachable = false, bool attach = true)
        {
            var inW = new AnonymousPipeServerStream(PipeDirection.Out); var inR = new AnonymousPipeClientStream(PipeDirection.In, inW.ClientSafePipeHandle);
            var outR = new AnonymousPipeServerStream(PipeDirection.In); var outW = new AnonymousPipeClientStream(PipeDirection.Out, outR.ClientSafePipeHandle);
            Func<string, IConsoleShell> opener = k => { if (unreachable) throw new ShellLostException("no console answers on " + k); return console; };
            var server = new WorkerServer(inR, outW, null, opener, attach ? console : null, () => writes);
            var t = new Thread(() => { try { server.Run(); } catch { } try { outW.Dispose(); } catch { } }) { IsBackground = true }; t.Start();
            return new EntryLink(inW, outR, () => { t.Join(5000); try { inR.Dispose(); } catch { } try { outR.Dispose(); } catch { } });
        }

        // ------------------------------------------------------------------ the hand-off's own run: WorkerHost.RunOn, as both programs start it
        static (string dir, Settings s) Work(string tag)
        {
            if (!RecoveryImages.Embedded(ImageKind.Backup)) throw new SkipException("this test program was built without the recovery images (CcsRamImages)");
            var root = Environment.GetEnvironmentVariable("CCS_ENTRY_WORK"); if (string.IsNullOrEmpty(root)) root = Path.Combine(Path.GetTempPath(), "ccs-entry-tests");
            var dir = Path.Combine(root, tag + "-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(dir);
            var s = new Settings { Path = Path.Combine(dir, "settings.json"), PrimaryFolder = Path.Combine(dir, "backups"), ArchiveFolder = null }; s.Save();
            return (dir, s);
        }
        /// <summary>only a folder this file made (a fresh name under the work root), never a link</summary>
        static void Remove(string dir)
        {
            try { if (Directory.Exists(dir) && (new DirectoryInfo(dir).Attributes & FileAttributes.ReparsePoint) == 0 && Path.GetFileName(dir).Contains("-")) Directory.Delete(dir, true); } catch { }
        }

        /// <summary>a simulated NES Classic prepared with hakchi (CcsBackup.Tests' "modified-noorig" on the smaller data layout): its data storage
        /// the modern data fixture, the modified kernel active, no original kernel kept on it</summary>
        static string PreparedConsole(string dir)
        {
            var fx = Environment.GetEnvironmentVariable("CCS_BACKUP_FIXTURES");
            if (string.IsNullOrEmpty(fx) || !File.Exists(Path.Combine(fx, "data-modern.img")) || !File.Exists(Path.Combine(fx, "kernel-modified.img"))) throw new SkipException("CCS_BACKUP_FIXTURES is not the console backup tests' fixture folder");
            var kernel = File.ReadAllBytes(Path.Combine(fx, "kernel-modified.img"));
            var files = new Dictionary<string, Action<Stream>>
            {
                ["boot2"] = st => st.Write(kernel, 0, kernel.Length),
                ["nandc"] = st => { using (var f = File.OpenRead(Path.Combine(fx, "data-modern.img"))) f.CopyTo(st); },
                ["phy"] = st => { SimulatedConsole.Pattern(st, Support.PhysicalBytes, "phy"); st.Position = 0x30L * 0x20000; st.Write(kernel, 0, kernel.Length); st.Position = st.Length; },
                ["boot0"] = st => { var b = BootImage.Synthetic(true, 24576, "boot0"); st.Write(b, 0, b.Length); },
                ["boot1"] = st => { var b = BootImage.Synthetic(false, 757760, "uboot", 4096); st.Write(b, 0, b.Length); },
            };
            var layout = new List<(string, string, long)> { ("nanda", "boot", 3072L * 1024), ("nandb", "rootfs", 19456L * 1024), ("nandc", "data", 65536L * 1024), ("nandd", "private", 1024L * 1024), ("nande", "UDISK", 13312L * 1024) };
            var folder = Path.Combine(dir, "console");
            SimulatedConsole.Create(folder, EntryConsole.HwidA, layout, files, 3);
            return folder;
        }

        /// <summary>Back Up Console's request as both programs send it ({"cmd":"backup","entry":"auto",…}; the simulated console's folder is where
        /// the console restarts into the backup program), the console worker in this process on con; every event until the result</summary>
        static List<Dictionary<string, object>> Drive(Settings s, string folder, EntryConsole con, string expect = null, bool auto = true)
        {
            var was = WorkerHost.EntryLinkFactory;
            WorkerHost.EntryLinkFactory = () => InProcess(new ScriptedShell { Answer = con.Answer }, unreachable: con.Unreachable, attach: false);
            try
            {
                var inW = new AnonymousPipeServerStream(PipeDirection.Out); var inR = new AnonymousPipeClientStream(PipeDirection.In, inW.ClientSafePipeHandle);
                var outR = new AnonymousPipeServerStream(PipeDirection.In); var outW = new AnonymousPipeClientStream(PipeDirection.Out, outR.ClientSafePipeHandle);
                var th = new Thread(() => { try { WorkerHost.RunOn(inR, outW, "tests", "CcsWorker.Tests", "test", s.Path); } catch { } finally { try { outW.Dispose(); } catch { } } }) { IsBackground = true }; th.Start();
                var req = new JObj { { "cmd", "backup" }, { "console", "simulated" }, { "folder", folder } };
                if (auto) req.Add("entry", "auto");
                if (expect != null) { req.Add("expect_console", expect); req.Add("expect_model", ConsoleModels.Nes.Id); }
                var enc = new UTF8Encoding(false);
                var line0 = enc.GetBytes(Json.Write(req).Replace("\n", " ") + "\n"); inW.Write(line0, 0, line0.Length); inW.Flush();
                var evs = new List<Dictionary<string, object>>(); var rd = new StreamReader(outR, enc); string line;
                while ((line = rd.ReadLine()) != null)
                {
                    var ev = Json.Parse(line); evs.Add(ev);
                    if (ev.S("event") == "result" || ev.S("event") == "error") break;
                }
                try { inW.Dispose(); } catch { }
                th.Join(120000);
                try { inR.Dispose(); outR.Dispose(); } catch { }
                return evs;
            }
            finally { WorkerHost.EntryLinkFactory = was; }
        }

        static string FRaw(string text) => FidelityTests.Sh().Raw(text).Item2.Trim();
    }
}
