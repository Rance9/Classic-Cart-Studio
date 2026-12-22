// Classic Cart Studio console backup and restore engine tests: OpenReal's wait for a console it can send a console program to
// (RecoverySessions.AwaitEntry). The console's USB identity (1F3A:EFE8) is shared by recovery mode (FEL), the USB update mode and the link of a
// console program already running in the console's memory; only the endpoints tell them apart. GPL-3.0-or-later. Only the simulated FEL device
// and a simulated USB list (CcsConsole.Tests SimulatedFelDevice, SimulatedBus) and a stand-in console link: no USB device of this PC is listed
// or opened, and OpenReal is never called.
using CcsBackup.Device;
using CcsBackup.Library;
using CcsConsole.RamBoot;
using CcsConsole.Tests;
using CcsConsole.Usb;
using CcsWorker.Shell;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        /// <summary>a console program's link as the wait sees it: answers ccsbr identify with the given image and console, and ccsbr finish;
        /// every command is recorded</summary>
        sealed class EntryShell : IConsoleShell
        {
            public string Image, Hwid, Board, Region; public bool FinishWorks = true, Unreadable; public readonly List<string> Commands = new List<string>();
            public Action OnFinish;
            public string Kind => "stand-in"; public bool IsOnline => true;
            public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs)
            {
                Commands.Add(command);
                string Say(string t) { var b = Encoding.UTF8.GetBytes(t); stdout.Write(b, 0, b.Length); return t; }
                if (command == RecoveryConsole.Helper + " identify")
                {
                    if (Unreadable) return 127;
                    Say("ccsbr=1\nimage=" + Image + "\nprofile=backup\nhwid=" + Hwid + "\nboard=" + Board + "\nregion=" + Region + "\nend=1\n"); return 0;
                }
                if (command == RecoveryConsole.Helper + " finish") { if (!FinishWorks) return 1; Say("restarting\n"); OnFinish?.Invoke(); return 0; }
                return 127;
            }
            public void Disconnect() { Commands.Add("(disconnect)"); }
            public void Dispose() { }
        }

        public static void EntryWait()
        {
            string Tb(string key, params object[] a) => global::CcsBackup.L10n.Msg.T(key, a);
            var backupId = RecoveryImages.IdOf(ImageKind.Backup).id; var prepareId = RecoveryImages.IdOf(ImageKind.Prepare).id;
            const string HwA = "11111111 22222222 33333333 44444444", HwB = "55555555 66666666 77777777 88888888";
            var keyA = ConsoleNameBook.KeyOf(HwA);

            (RecoveryConsole con, Exception ex, List<(string mode, string text)> seen, SimulatedFelDevice dev, EntryShell shell, int attaches, long ms) Wait(
                Action<SimulatedFelDevice, SimulatedBus, EntryShell> setup, string expectKey = null, string expectModel = null, Func<bool> cancelled = null, int waitMs = 3000)
            {
                var dev = new SimulatedFelDevice(); var bus = new SimulatedBus { Device = dev };
                var shell = new EntryShell { Image = backupId, Hwid = HwA, Board = "dp-shvc", Region = "USA" };
                setup?.Invoke(dev, bus, shell);
                var seen = new List<(string, string)>(); int attaches = 0; var sw = Stopwatch.StartNew();
                try
                {
                    var con = RecoverySessions.AwaitEntry(ImageKind.Prepare, prepareId, expectKey, expectModel, bus, () => dev,
                        () => { attaches++; return new RecoveryConsole(shell, SessionProfile.Backup, false); }, null, (m, t, d) => seen.Add((m, t)), cancelled, waitMs, 20, 100);
                    return (con, null, seen, dev, shell, attaches, sw.ElapsedMilliseconds);
                }
                catch (Exception e) { return (null, e, seen, dev, shell, attaches, sw.ElapsedMilliseconds); }
            }
            string Modes(List<(string mode, string text)> s) => string.Join(" ", s.Select(x => x.mode));

            // the console's three modes on one USB identity, by their endpoints
            Check(LibUsbFelUsb.ModeOf(0x82, 0x01) == FelUsbMode.Fel && LibUsbFelUsb.ModeOf(0x81, 0x02) == FelUsbMode.Update && LibUsbFelUsb.ModeOf(0x81, 0x01) == FelUsbMode.Shell
                && LibUsbFelUsb.ModeOf(0x83, 0x04) == FelUsbMode.None, "entry: endpoints in 0x82/out 0x01 are FEL, in 0x81/out 0x02 the update mode, in 0x81/out 0x01 a console program's link");

            {
                var x = Wait(null);
                Check(x.con == null && x.ex == null && Modes(x.seen) == "fel" && x.attaches == 0 && x.dev.Downloads.Count == 0 && x.dev.Executed.Count == 0,
                    "entry: a console already in recovery mode goes on at once, no RESET asked again and nothing sent by the wait (" + Modes(x.seen) + ")");
                var u = Wait((d, b, s) => d.UpdateMode = true);
                Check(u.con == null && u.ex == null && Modes(u.seen) == "update" && u.dev.UpdateQuestions.Count == 0,
                    "entry: a console in its USB update mode goes on to the switch, which the loader makes (" + Modes(u.seen) + ")");
            }
            {
                // the backup program still runs on the console this request is for: after the settle time it is identified (read only), asked
                // ONCE to restart (nothing written), the console leaves the USB, then comes back in recovery mode when the person starts it so
                SimulatedBus busRef = null; SimulatedFelDevice devRef = null; int finishedAt = -1;
                var x = Wait((d, b, s) =>
                {
                    d.ShellMode = true; busRef = b; devRef = d;
                    s.OnFinish = () => { finishedAt = b.Looks; };
                    b.OnLook = n => { if (finishedAt > 0 && n == finishedAt + 2) { b.Device = null; } if (finishedAt > 0 && n == finishedAt + 6) { devRef.ShellMode = false; b.Device = devRef; } };
                }, keyA, "snes-classic-edition");
                Check(x.con == null && x.ex == null && Modes(x.seen) == "shell restarting restarted fel"
                    && x.shell.Commands.Count(c => c.EndsWith(" finish")) == 1 && x.shell.Commands.All(c => c.EndsWith(" identify") || c.EndsWith(" finish") || c == "(disconnect)")
                    && x.dev.Downloads.Count == 0,
                    "entry: this PC's backup program left running on the expected Super NES Classic is identified, asked once to restart (nothing written), and the wait goes on to recovery mode (" + Modes(x.seen) + "; " + string.Join(", ", x.shell.Commands) + ")");
                Check(x.seen.Any(s => s.mode == "restarted" && s.text == Tb("workbench.sessions.entry_seen_restarted")) && x.seen.Any(s => s.mode == "shell" && s.text == Tb("workbench.sessions.entry_seen_shell_settling")),
                    "entry: the window is told each step in plain words (still running, restarting, restarted: now start it in recovery mode)");
            }
            foreach (var (what, setup, key, model) in new (string, Action<SimulatedFelDevice, SimulatedBus, EntryShell>, string, string)[]
            {
                ("another console", (d, b, s) => { d.ShellMode = true; s.Hwid = HwB; }, keyA, "snes-classic-edition"),
                ("the same console named as another model", (d, b, s) => { d.ShellMode = true; s.Board = "dp-nes"; s.Region = "EUR_USA"; }, keyA, "snes-classic-edition"),
                ("no console named by the window", (d, b, s) => d.ShellMode = true, null, null),
                ("another program", (d, b, s) => { d.ShellMode = true; s.Image = "some-other-image"; }, keyA, "snes-classic-edition"),
                ("a link whose identity cannot be read", (d, b, s) => { d.ShellMode = true; s.Unreadable = true; }, keyA, "snes-classic-edition"),
            })
            {
                var x = Wait(setup, key, model, waitMs: 700);
                var rex = x.ex as ConsoleRefusedException;
                Check(rex != null && rex.Code == "no-entry" && rex.Message.Contains("Nothing was read or written.") && Modes(x.seen) == "shell shell-other" && x.attaches == 1
                    && !x.shell.Commands.Any(c => c.EndsWith(" finish")) && x.seen.Last().text == Tb("workbench.sessions.entry_seen_shell_other"),
                    "entry, a console program running for " + what + ": identified once, never asked to restart, and the person is told to unplug it (" + Modes(x.seen) + "; " + x.ex?.Message + ")");
            }
            {
                // the request's own console program already runs (a retry after a refused preparation): used as it is, nothing sent again
                var x = Wait((d, b, s) => { d.ShellMode = true; s.Image = prepareId; }, keyA, "snes-classic-edition");
                Check(x.con != null && x.ex == null && Modes(x.seen) == "shell running" && !x.shell.Commands.Any(c => c.EndsWith(" finish")) && !x.shell.Commands.Contains("(disconnect)") && x.dev.Downloads.Count == 0,
                    "entry: the preparation program already running is used as this attempt's session (its own operation checks the console again), nothing sent (" + Modes(x.seen) + ")");
                var f = Wait((d, b, s) => { d.ShellMode = true; s.FinishWorks = false; }, keyA, "snes-classic-edition", waitMs: 700);
                Check(f.ex is ConsoleRefusedException && Modes(f.seen) == "shell shell-other" && f.shell.Commands.Count(c => c.EndsWith(" finish")) == 1,
                    "entry: a restart request that is not confirmed is not repeated; the person is told to unplug (" + Modes(f.seen) + ")");
            }
            {
                var n = Wait((d, b, s) => b.Device = null, waitMs: 300);
                var rex = n.ex as ConsoleRefusedException;
                Check(rex != null && rex.Code == "no-entry" && Modes(n.seen) == "none" && rex.Message == Tb("workbench.sessions.entry_not_seen", "minutes", 1),
                    "entry: no console at all: the wait ends with its own reason, nothing read or written (" + n.ex?.Message + ")");
                var two = Wait((d, b, s) => b.Others.Add(new UsbDeviceEntry { Vid = 0x1F3A, Pid = 0xEFE8, Name = "second" }), waitMs: 300);
                Check(two.ex is ConsoleRefusedException && Modes(two.seen) == "several" && two.dev.Opens == 0, "entry: two devices with the console's USB identity: nothing opened (" + Modes(two.seen) + ")");
                bool stop = false;
                var c = Wait((d, b, s) => { b.Device = null; b.OnLook = k => stop = k >= 3; }, cancelled: () => stop, waitMs: 20000);
                Check(c.ex is OperationCanceledException && c.ms < 3000, "entry: canceled during the wait: the task's own cancel (" + c.ms + " ms of a 20 s wait)");
            }
        }

        // ------------------------------------------------------------------ the first backups Set Up This Console offers to go on with
        // (WorkerHost.SetupList): library entries and their manifests made up here; no backup file is read
        public static void SetupBackupsList()
        {
            const string HwA = "11111111 22222222 33333333 44444444", HwB = "55555555 66666666 77777777 88888888", HwC = "99999999 aaaaaaaa bbbbbbbb cccccccc";
            string ka = ConsoleNameBook.KeyOf(HwA), kb = ConsoleNameBook.KeyOf(HwB), kc = ConsoleNameBook.KeyOf(HwC);
            var s = SettingsIn(NewDir("setup-list"), false);
            var manifests = new Dictionary<string, JObj>
            {
                ["a-new"] = new JObj { { "console", new JObj { { "hwid", HwA }, { "board", "dp-nes" }, { "region", "EUR_USA" } } } },
                ["a-old"] = new JObj { { "console", new JObj { { "hwid", HwA }, { "board", "dp-nes" }, { "region", "EUR_USA" } } } },
                ["b-snes"] = new JObj { { "console", new JObj { { "hwid", HwB }, { "board", "dp-shvc" }, { "region", "USA" } } }, { "ccs_target", ConsoleModels.Snes.TargetJson() } },
                ["c-jpn"] = new JObj { { "console", new JObj { { "hwid", HwC }, { "board", "dp-shvc" }, { "region", "JPN" } } }, { "ccs_target", ConsoleModels.Snes.TargetJson() } },
            };
            HistoryEntry E(string id, string file, BackupStatus st, string state, bool baseline, int day) => new HistoryEntry
            {
                Id = id, PrimaryPath = file, Status = st, RecoveryBaseline = baseline, CreatedUtc = new DateTime(2026, 12, day, 12, 0, 0, DateTimeKind.Utc),
                RecordData = Json.Parse(Json.Write(new JObj { { "state", state } })), TwoCopies = state == "complete",
            };
            var entries = new List<HistoryEntry>   // newest first, as History.List gives them
            {
                E("changed", "a-new", BackupStatus.Changed, "complete", true, 20),        // its file is no longer the one recorded
                E("not-baseline", "a-new", BackupStatus.Verified, "complete", false, 19), // cannot return the console to its earlier software
                E("unfinished", "a-new", BackupStatus.Verified, "copying", true, 18),     // its second copy never finished
                E("a1", "a-new", BackupStatus.Verified, "complete-one-copy", true, 17),
                E("b1", "b-snes", BackupStatus.Verified, "complete", true, 16),
                E("a0", "a-old", BackupStatus.Verified, "complete", true, 15),            // an older backup of the same console
                E("unreadable", "missing", BackupStatus.Verified, "complete", true, 14),  // no manifest
                E("jpn", "c-jpn", BackupStatus.Verified, "complete", true, 13),           // a model that is not supported
            };
            var list = CcsBackup.Engine.WorkerHost.SetupList(s, entries, f => f != null && manifests.TryGetValue(f, out var m) ? Json.Parse(Json.Write(m)) : null).Select(x => Json.Parse(Json.Write(x))).ToList();
            Check(list.Select(x => x.S("id")).SequenceEqual(new[] { "a1", "b1" }), "setup backups: only complete, unchanged recovery baselines of supported consoles, the newest of each console (" + string.Join(",", list.Select(x => x.S("id"))) + ")");
            var a = list.FirstOrDefault(x => x.S("id") == "a1"); var b = list.FirstOrDefault(x => x.S("id") == "b1");
            Check(a?.S("key") == ka && a.S("tag") == ka.Substring(0, 8) && a.S("model") == ConsoleModels.Nes.Id && a.S("name") == ConsoleModels.Nes.ShortName && a.B("two_copies") == false
                  && b?.S("key") == kb && b.S("model") == ConsoleModels.Snes.Id && b.S("name") == ConsoleModels.Snes.ShortName && b.B("two_copies") && b.S("created_utc").StartsWith("2026-12-16"),
                "setup backups: each names its console by key, tag and model, with the model's name when the console has none of its own");
            Check(!list.Any(x => x.S("key") == kc), "setup backups: a Super NES Classic of an unsupported region is never offered");
        }
    }
}
