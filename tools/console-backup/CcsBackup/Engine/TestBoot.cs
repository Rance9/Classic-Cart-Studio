// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Developer Mode's TEST BOOT: a startup image started from the console's memory, without writing it (or anything else) to the console's
// storage. Its own connection: the console in its boot ROM's USB mode (FEL), the image sent by the first-party loader
// (CcsConsole.RamBoot.TestBootSession: hakchi 3.9.3's memboot sequence), behind Gate.ConsoleSessions AND its own Gate.DeveloperTestBoot.
//   classes      own-startup  this console's own startup software, taken from the restore point (its recorded bytes, checked); its system
//                             then runs as it always does and saves games and settings as usual
//                image        a startup image file (Android boot image) in the console's own startup layout (StartupImage.Inspect: page
//                             size, load addresses, version, sizes, zImage kernel, its own checksum, command line, ramdisk format)
//                Classic Cart Studio's own read-only session is the only memory session that runs "with nothing installed on your
//                console" and writes nothing (Console Browser; ClassifyRamImage). Every other image's code controls the console once it
//                starts and can write its storage, startup stages or keys: loading it into RAM, checking its header or Workbench writing
//                nothing does not stop that. The plan says so; it never says "nothing written" for it.
//   identity     the console's hardware id (its SID, read over FEL: reads only) must be the restore point's console before anything is sent
//   protection   the SESSION RESTORE POINT policy (Developer Mode): a verified backup of this console holding everything a way back needs
//                (startup software, system part, files, startup stages); the console's storage table cannot be read in this mode, so
//                Console Restore checks it when the restore point is used. No fresh backup is forced; later changes are not protected.
//   plan         the image's facts, its command-line differences from the restore point's startup software (a key it carries never
//                shown), its dependencies (the console's key for its system part), a one-time confirmation for exactly these bytes
//   execute      the confirmation, the SID read again, the image hashed again, the restore point held and checked again, the record saved
//                first (no record, nothing sent); the image sent once, never again on this connection. Only the TV shows whether it started.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Library;
using CcsConsole.RamBoot;
using CcsConsole.Usb;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CcsBackup.Engine
{
    /// <summary>a console in its boot ROM's USB mode, as a test boot sees it: its hardware id, and one image sent to its memory</summary>
    public interface ITestBootTarget : IDisposable
    {
        bool Simulated { get; }
        /// <summary>this connection (a reconnection is a new one: a plan belongs to its connection)</summary>
        string SessionId { get; }
        /// <summary>the console's hardware id read now (reads only); null when it cannot be read</summary>
        string ReadSid();
        /// <summary>the padded image to the console's memory and started; null when sent, otherwise what stopped it</summary>
        string Send(byte[] padded, Action<string, long, long> progress);
    }

    public static class DeveloperTestBoot
    {
        /// <summary>why a real console's test boot cannot start in this version (the closed boundary's own sentence), or null: Gate.ConsoleSessions
        /// and Gate.DeveloperTestBoot. Reads nothing and touches no device; the window asks it before it starts the task.</summary>
        public static GateClosedException Refusal()
        {
            if (!Gate.ConsoleSessions) return new GateClosedException(Gate.SessionsText, "open a test-boot connection");
            if (!Gate.DeveloperTestBoot) return new GateClosedException(Gate.DeveloperTestBootText, "test boot");
            return null;
        }

        /// <summary>a real console: Gate.ConsoleSessions and Gate.DeveloperTestBoot first, as constants. Then exactly one console in FEL mode
        /// (an NES Classic or a Super NES Classic: the same chip answers there), its SID read; which model it is comes from the restore
        /// point's backup, whose model must allow Developer Mode (Point). A console whose boot ROM shows its USB update mode is asked to
        /// switch to FEL inside this task (CcsConsole.RamBoot.FelEntry); say: progress, cancelled: the person's cancel.</summary>
        public static ITestBootTarget OpenReal(Action<string> say = null, Func<bool> cancelled = null)
        {
            if (!Gate.ConsoleSessions) throw new GateClosedException(Gate.SessionsText, "open a test-boot connection");
            if (!Gate.DeveloperTestBoot) throw new GateClosedException(Gate.DeveloperTestBootText, "test boot");
            return OpenOver(new LibUsbDeviceList(), () => new LibUsbFelUsb(), new FelEntryOptions { Say = say, Cancelled = cancelled });
        }

        /// <summary>OpenReal's connection over this USB list and transport (OpenReal gives it this PC's USB; tests give it a simulated
        /// console). Throws OperationCanceledException when the person canceled before anything was sent, and ConsoleRefusedException with
        /// the reason otherwise ("update-mode" when the console was found in its USB update mode).</summary>
        internal static ITestBootTarget OpenOver(IUsbDeviceList devices, Func<IFelUsb> transport, FelEntryOptions options)
        {
            var boot = RecoveryImages.Load(ImageKind.Files);   // only its pinned fes1 and u-boot (hakchi 3.9.3's, the same in every console program)
            var s = TestBootSession.Open(devices, transport, boot.Fes1, boot.UbootSd, options, out var why, out var entry);
            if (entry != null && entry.UpdateMode) foreach (var d in entry.Details) options?.Say?.Invoke(d);   // what each step of the switch found, for Technical details
            if (s != null) return new FelTarget(s);
            if (entry != null && entry.Canceled) throw new OperationCanceledException();
            if (entry != null && entry.UpdateMode && !entry.Ok) throw new ConsoleRefusedException("update-mode", global::CcsBackup.L10n.Msg.T("workbench.updatemode.test_boot_refused", "reason", why));
            throw new ConsoleRefusedException("fel", global::CcsBackup.L10n.Msg.T("workbench.test_boot.console_could_not_be_reached_in", "why", why));
        }

        public static ITestBootTarget OpenSimulated(string folder) => new SimulatedTarget(folder);

        /// <summary>the real adapter over a FEL connection (tests construct it over a simulated FEL device)</summary>
        internal sealed class FelTarget : ITestBootTarget
        {
            readonly TestBootSession s;
            internal FelTarget(TestBootSession s) { this.s = s; }
            public bool Simulated => false;
            public string SessionId { get; } = Guid.NewGuid().ToString("N");
            public string ReadSid() => s.ReadSid();
            public string Send(byte[] padded, Action<string, long, long> progress)
            {
                var r = s.Boot(padded, p => progress?.Invoke(p.Message, p.Done, p.Total));
                return r.Error == null && r.BootCommandSent ? null : global::CcsBackup.L10n.Msg.T("workbench.test_boot.text", "transferred", (r.Transferred ? "yes" : "no"), "error", r.Error ?? global::CcsBackup.L10n.Msg.T("workbench.test_boot.start_command_was_not_sent"));
            }
            public void Dispose() => s.Dispose();
        }

        sealed class SimulatedTarget : ITestBootTarget
        {
            readonly string folder;
            public SimulatedTarget(string folder) { this.folder = Path.GetFullPath(folder); if (!File.Exists(Path.Combine(this.folder, "console.json"))) throw new ConsoleRefusedException("no-console", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.this_folder_is_not_a_simulated")); }
            public bool Simulated => true;
            public string SessionId { get; } = Guid.NewGuid().ToString("N");
            public string ReadSid() => SimulatedConsole.TestBootSid(folder);
            public string Send(byte[] padded, Action<string, long, long> progress) { progress?.Invoke(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.transferring_the_image_to_ram_at"), padded.Length, padded.Length); return SimulatedConsole.TestBoot(folder, padded); }
            public void Dispose() { }
        }
    }

    public sealed class TestBootPlan
    {
        public string Class, Hwid, ConsoleTag, Session, Origin, Sha256, Md5, Digest, Nonce, Cmdline; public long Bytes, Padded; public DateTime ExpiresUtc; public bool Simulated;
        public SessionRestorePoint Point; public byte[] Image; public StartupImage Facts;
        public List<string> Differences = new List<string>(), Dependencies = new List<string>(), Notes = new List<string>();
        public string Notice => Class == TestBootEngine.OwnStartup ? TestBootEngine.OwnNotice : TestBootEngine.ImageNotice;
        public JObj ToJson() => new JObj
        {
            { "class", Class }, { "origin", Origin }, { "console_tag", ConsoleTag }, { "sha256", Sha256 }, { "md5", Md5 }, { "bytes", Bytes }, { "sent_bytes", Padded },
            { "kernel_bytes", (long)(Facts?.KernelSize ?? 0) }, { "ramdisk_bytes", (long)(Facts?.RamdiskSize ?? 0) }, { "ramdisk_format", Facts?.RamdiskFormat }, { "cmdline", Cmdline },
            { "cmdline_differences", Differences }, { "dependencies", Dependencies }, { "notes", Notes }, { "notice", Notice }, { "nothing_written_claim", false },
            { "restore_point", Point?.ToJson() }, { "restore_point_notice", SessionRestorePoint.NoticeText },
            { "digest", Digest }, { "nonce", Nonce }, { "expires_utc", ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) },
        };
    }

    public sealed class TestBootOutcome { public string State, Problem, RecordFile; public bool Ok => State == "sent"; }

    public static class TestBootEngine
    {
        public const string OwnStartup = "own-startup", ImageFile = "image";
        public static string ImageNotice => global::CcsBackup.L10n.Msg.T("workbench.test_boot.code_in_this_image_controls_the");
        public static string OwnNotice => global::CcsBackup.L10n.Msg.T("workbench.test_boot.this_starts_your_console_s_own");
        /// <summary>what a way back for code that controls the console needs from the restore point</summary>
        public static readonly string[] Needs = { RestorePoints.Kernel, RestorePoints.SystemPart, RestorePoints.UserFiles, RestorePoints.BootStages };

        static string Sha(byte[] b) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(b)); }

        /// <summary>the restore point for this connection: a verified backup of the console whose hardware id the console reports now</summary>
        public static (SessionRestorePoint point, string why) Point(ITestBootTarget t, string backup, Func<bool> cancelled)
        {
            var sid = t.ReadSid(); if (sid == null) return (null, global::CcsBackup.L10n.Msg.T("workbench.test_boot.console_s_hardware_id_could_not"));
            return RestorePoints.EstablishFor(sid, t.Simulated, t.SessionId, null, backup, cancelled, "developer");   // the backup's own model must allow Developer Mode (the console's cannot be read here)
        }

        /// <summary>exactly n bytes of a member of a verified backup, checked against the backup's own record of it (size, SHA-256, MD5)</summary>
        internal static byte[] Member(string backup, string name, long max, out string why)
        {
            why = null;
            try
            {
                using (var z = ZipReader.Open(backup, BackupFormat.Allowed))
                {
                    var me = z.Find(BackupFormat.ManifestName); var e = z.Find(name);
                    if (me == null || e == null) { why = global::CcsBackup.L10n.Msg.T("workbench.test_boot.backup_has_no", "name", name); return null; }
                    Dictionary<string, object> m; using (var st = z.OpenMember(me)) using (var r = new StreamReader(st, Encoding.UTF8)) m = Json.Parse(r.ReadToEnd());
                    var rec = (m.A("members") ?? new List<object>()).OfType<Dictionary<string, object>>().FirstOrDefault(x => x.S("path") == name);
                    if (rec == null || rec.L("size") != e.Size || e.Size <= 0 || e.Size > max) { why = global::CcsBackup.L10n.Msg.T("workbench.test_boot.its_record_of_does_not_fit", "name", name); return null; }
                    var b = new byte[e.Size]; using (var st = z.OpenMember(e)) { int n = 0, k; while (n < b.Length && (k = st.Read(b, n, b.Length - n)) > 0) n += k; if (n != b.Length) { why = global::CcsBackup.L10n.Msg.T("workbench.test_boot.could_not_be_read_completely", "name", name); return null; } }
                    string md5; using (var h = MD5.Create()) md5 = Hex.Of(h.ComputeHash(b));
                    if (Sha(b) != rec.S("sha256") || md5 != rec.S("md5")) { why = global::CcsBackup.L10n.Msg.T("workbench.test_boot.differs_from_the_backup_s_record", "name", name); return null; }
                    return b;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ZipFormatException || ex is FormatException) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_could_not_be_read_2", "error", ex.Message); return null; }
        }

        /// <summary>the command-line words one image adds or removes compared with another (a key either carries is never shown)</summary>
        public static List<string> Differences(string now, string want)
        {
            var a = new HashSet<string>((now ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(StartupImage.Mask));
            var b = new HashSet<string>((want ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(StartupImage.Mask));
            return a.Except(b).OrderBy(x => x, StringComparer.Ordinal).Select(w => "removed: " + w).Concat(b.Except(a).OrderBy(x => x, StringComparer.Ordinal).Select(w => "added: " + w)).ToList();
        }

        /// <summary>what a startup image needs from the console that this check can or cannot confirm (the console's key for its system part)</summary>
        public static List<string> KeyDependencies(StartupImage f)
        {
            var d = new List<string>();
            if (!f.Words.Contains("decrypt")) return d;
            if (f.Words.Any(w => w.StartsWith("hakchi-key-file=", StringComparison.Ordinal))) d.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.it_opens_the_console_s_system"));
            else if (f.KeyInRamdisk == true) d.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.it_opens_the_console_s_system_part_with"));
            else if (f.HakchiKeyFallback) d.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.it_opens_the_console_s_system_part_with_the_key"));
            else if (f.KeyInRamdisk == false) d.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.it_asks_to_open_the_console"));
            else d.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.it_asks_to_open_the_console_s_system", "ramdisk_format", f.RamdiskFormat));
            return d;
        }

        public static (TestBootPlan plan, string why) Plan(ITestBootTarget t, SessionRestorePoint point, string cls, byte[] file, string origin, Func<bool> cancelled)
        {
            if (cls != OwnStartup && cls != ImageFile) return (null, global::CcsBackup.L10n.Msg.T("workbench.test_boot.choose_what_to_start_your_restore"));
            if (point == null) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.choose_a_restore_point_first_a"));
            if (point.Session != t.SessionId) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_was_connected_again_so_this"));
            var sid = t.ReadSid(); if (sid == null || !ConsoleIdentity.SameConsole(sid, point.Hwid)) return (null, global::CcsBackup.L10n.Msg.T("workbench.test_boot.console_connected_now_is_not_the"));
            foreach (var need in Needs) if (!point.Covers.Contains(need)) return (null, RestoreWhy(need));
            var own = Member(point.Archive.Path, "restore/boot2-active.img", 32L * 1024 * 1024, out var mwhy);
            if (own == null) return (null, global::CcsBackup.L10n.Msg.T("workbench.test_boot.restore_point_s_startup_software_could", "mwhy", mwhy));
            var image = cls == OwnStartup ? own : file;
            if (image == null || image.LongLength > 64L * 1024 * 1024) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.choose_a_startup_image_file_an", "size", Units.Gb(64L * 1024 * 1024)));
            var f = StartupImage.Inspect(image);
            if (!f.Ok) return (null, global::CcsBackup.L10n.Msg.T("workbench.test_boot.this_file_cannot_be_started_on", "cls", (cls == OwnStartup ? "yes" : "no"), "list", string.Join("; ", f.Problems)));
            var p = new TestBootPlan { Class = cls, Origin = cls == OwnStartup ? global::CcsBackup.L10n.Msg.T("workbench.test_boot.restore_point_s_startup_software", "date_text", point.DateText) : origin, Hwid = point.Hwid, ConsoleTag = point.ConsoleTag, Session = t.SessionId, Simulated = t.Simulated, Point = point, Facts = f, Sha256 = f.Sha256, Md5 = f.Md5, Bytes = f.Bytes, Padded = f.Padded, Cmdline = f.MaskedCmdline };
            p.Image = new byte[f.Padded]; Array.Copy(image, p.Image, f.Bytes);
            var ownFacts = StartupImage.Inspect(own);
            if (cls == ImageFile)
            {
                if (f.Sha256 == ownFacts.Sha256) p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.this_file_is_the_restore_point"));
                p.Differences.AddRange(Differences(ownFacts.Cmdline, f.Cmdline));
                p.Dependencies.AddRange(KeyDependencies(f));
                if (!f.Words.Contains("ro")) p.Dependencies.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.its_command_line_does_not_ask"));
                p.Dependencies.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.its_kernel_must_run_on_this"));
            }
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.workbench_writes_nothing_to_the_console"));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.to_end_the_test_switch_the", "cls", (cls == ImageFile ? "yes" : "no")));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.test_boot.if_the_console_s_storage_or", "date_text", point.DateText));
            p.Notes.Add(point.Banner);
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow; p.Digest = DigestOf(p);
            return (p, null);
        }

        static string RestoreWhy(string need) => need == RestorePoints.BootStages ? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.this_restore_point_does_not_hold")
            : need == RestorePoints.SystemPart ? global::CcsBackup.L10n.Msg.T("workbench.test_boot.this_restore_point_does_not_hold")
            : need == RestorePoints.Kernel ? global::CcsBackup.L10n.Msg.T("workbench.test_boot.this_restore_point_does_not_hold_the_console")
            : global::CcsBackup.L10n.Msg.T("workbench.test_boot.this_restore_point_cannot_bring_back");

        static string DigestOf(TestBootPlan p)
        {
            var s = global::CcsBackup.L10n.Msg.T("workbench.test_boot.ccs_dev_test_boot_plan_1", "class", p.Class, "normalize_hwid", ConsoleIdentity.NormalizeHwid(p.Hwid), "session", p.Session, "digest_line", p.Point?.Archive?.DigestLine(), "sha256", p.Sha256, "md5", p.Md5, "bytes", p.Bytes.ToString(CultureInfo.InvariantCulture), "padded", p.Padded.ToString(CultureInfo.InvariantCulture), "nonce", p.Nonce);
            using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes(s)));
        }

        public static TestBootOutcome Execute(ITestBootTarget t, TestBootPlan plan, string digest, string nonce, EngineContext ctx)
        {
            var o = new TestBootOutcome();
            TestBootOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.test_boot.confirmation_does_not_match_the_reviewed"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.test_boot.confirmation_is_more_than_10_minutes"));
            if (t.SessionId != plan.Session || t.Simulated != plan.Simulated) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.test_boot.console_was_connected_again_after_the"));
            var sid = t.ReadSid(); if (sid == null || !ConsoleIdentity.SameConsole(sid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.test_boot.console_connected_now_is_not_the_one_the"));
            if (plan.Image == null || plan.Image.LongLength != plan.Padded) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.test_boot.image_changed_since_the_review_nothing"));
            var trimmed = new byte[plan.Bytes]; Array.Copy(plan.Image, trimmed, plan.Bytes);
            if (Sha(trimmed) != plan.Sha256) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.test_boot.image_changed_since_the_review_nothing"));
            if (!t.Simulated && !(Gate.ConsoleSessions && Gate.DeveloperTestBoot)) return Refuse(Gate.DeveloperTestBootText);
            using (var hold = Evidence.Hold.Open(plan.Point?.Archive?.Path))
            {
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.test_boot.restore_point_cannot_be_used_nothing", "problem", hold.Problem));
                var rc = Evidence.Recheck(plan.Point.Archive, plan.Hwid, t.Simulated, null, ctx.Cancelled); if (rc != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.test_boot.nothing_was_sent", "value", rc));
                Record rec;
                try { rec = Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), "developer-test-boot", new JObj { { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", t.Simulated } }); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.test_boot.test_boot_record_could_not_be", "error", ex.Message)); }
                plan.Nonce = null; o.RecordFile = rec.File;
                rec.State("sending");
                var why = t.Send(plan.Image, (m, d, n) => ctx.Say("test-boot", m ?? global::CcsBackup.L10n.Msg.T("workbench.test_boot.sending_the_image_to_the_console"), d, n));
                if (why != null) { rec.State("stopped", why); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.test_boot.image_was_not_started_workbench_wrote", "why", why); return o; }
                rec.Set("result", global::CcsBackup.L10n.Msg.T("workbench.test_boot.sent_only_the_tv_shows_whether")).State("sent");
                o.State = "sent"; return o;
            }
        }
    }
}
