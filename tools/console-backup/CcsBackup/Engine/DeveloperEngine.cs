// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Developer Mode's typed operations beyond file changes (FilesEngine scope "dev"), each under the SESSION RESTORE POINT:
//   kernel flash   a developer's startup image (an Android boot image) written once as the startup software (ram/ccsdev kstage/kburn),
//                  read back; Gate.DeveloperWrites. Allowed only when the restore point holds this console's own startup software
//                  (RestorePoints.Kernel: same storage layout) so a guided return exists: Console Restore with the restore point (strict
//                  policy, its own plan). The image must fit the console's own startup layout (CcsConsole.RamBoot.StartupImage: page size,
//                  load addresses, header version, no second stage, a zImage kernel, its own checksum, a plain command line, a known ramdisk
//                  format), the slot's size, and must not be known to lack the console's key when it asks to open the system part; its
//                  command line is compared with the console's current one (a key it carries is never shown). The spare slot, bootloaders,
//                  storage table and data are never written.
//   system image   the console's system part replaced by an owner's SquashFS image of the console's own system-part class (DeveloperSystem).
//   RAM test boot  a startup image started from the console's memory without writing storage (TestBootEngine, Gate.DeveloperTestBoot):
//                  the restore point's own startup software, or a startup image file of the console's layout. Only Classic Cart Studio's
//                  own read-only session is a "nothing installed on your console" session (ClassifyRamImage); any other image's code controls
//                  the console once it starts and can write its storage, startup stages or keys, and the plan says so.
//   spare slot (68) never written by Developer Mode: it holds the original kernel that Return to Original Software depends on.
//   boot0/boot1/partition table: never Developer Mode operations (Console Rescue writes only this console's own recorded stages).
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Library;
using CcsConsole.RamBoot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsBackup.Engine
{
    public sealed class KernelPlan
    {
        public string Hwid, ConsoleTag, Session, NowMd5, WantMd5, WantSha256, Digest, Nonce, RamdiskFormat; public long Size; public DateTime ExpiresUtc; public bool Simulated;
        public SessionRestorePoint Point; public byte[] Image; public List<string> Notes = new List<string>(), CmdlineDifferences = new List<string>(), Dependencies = new List<string>();
        public JObj ToJson() => new JObj { { "console_tag", ConsoleTag }, { "now_md5", NowMd5 }, { "want_md5", WantMd5 }, { "want_sha256", WantSha256 }, { "bytes", Size }, { "ramdisk_format", RamdiskFormat }, { "restore_point", Point?.ToJson() },
            { "notice", SessionRestorePoint.NoticeText }, { "code_notice", DeveloperEngine.KernelCodeNotice }, { "cmdline_differences", CmdlineDifferences }, { "dependencies", Dependencies }, { "notes", Notes }, { "digest", Digest }, { "nonce", Nonce }, { "expires_utc", ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) } };
    }

    public static class DeveloperEngine
    {
        /// <summary>the startup software review's warning (the system part's own is DeveloperSystem.CodeNotice)</summary>
        public static string KernelCodeNotice => global::CcsBackup.L10n.Msg.T("workbench.developer_engine.code_in_this_startup_image_controls");
        public static string RamBootLimitation => global::CcsBackup.L10n.Msg.T("workbench.developer_engine.startup_image_you_test_in_memory");
        public const long SlotMax = 7340032;   // the startup slot

        /// <summary>the qualified "nothing installed on your console" class: only Classic Cart Studio's own read-only backup image; any other
        /// image (a test boot, TestBootEngine) is never described that way</summary>
        public static (bool qualified, string why) ClassifyRamImage(string manifestImageId) =>
            manifestImageId != null && manifestImageId.StartsWith("ccs-backup/", StringComparison.Ordinal) && manifestImageId == RecoveryImages.IdOf(ImageKind.Backup).id
                ? (true, global::CcsBackup.L10n.Msg.T("workbench.developer_engine.classic_cart_studio_s_read_only")) : (false, RamBootLimitation);

        static string Md5(byte[] b) { using (var h = MD5.Create()) return Hex.Of(h.ComputeHash(b)); }
        static string Sha(byte[] b) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(b)); }

        /// <summary>the image's own header (Android boot image v0): its size, and its command line; null with the reason when it is not one</summary>
        public static (long size, string cmdline, string why) BootHeader(byte[] img)
        {
            if (img == null || img.Length < 1632 || Encoding.ASCII.GetString(img, 0, 8) != "ANDROID!") return (0, null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.not_an_android_boot_image"));
            uint U(int o) => (uint)(img[o] | img[o + 1] << 8 | img[o + 2] << 16 | img[o + 3] << 24);
            long ks = U(8), rs = U(16), ss = U(24), ps = U(36);
            if (ps != 2048 || ks == 0 || ks > 16_000_000 || rs > 16_000_000 || ss > 16_000_000) return (0, null, global::CcsBackup.L10n.Msg.T("workbench.developer_engine.its_header_sizes_are_not_a"));
            long Pages(long n) => (n + ps - 1) / ps;
            long size = ps * (1 + Pages(ks) + Pages(rs) + Pages(ss));
            if (size > img.Length) return (0, null, global::CcsBackup.L10n.Msg.T("workbench.developer_engine.image_is_shorter_than_its_header"));
            if (size > SlotMax) return (0, null, global::CcsBackup.L10n.Msg.T("workbench.developer_engine.larger_than_the_startup_slot"));
            var cmd = Encoding.ASCII.GetString(img, 64, 512).TrimEnd('\0');
            return (size, cmd, null);
        }

        public static (KernelPlan plan, string why) PlanKernel(RecoveryConsole con, SessionRestorePoint point, byte[] image, Func<bool> cancelled)
        {
            if (con.Profile != SessionProfile.Files) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_file"));
            var rp = RestorePoints.Require(point, con, RestorePoints.Kernel, cancelled); if (rp != null) return (null, rp);
            var (size, cmd, bad) = BootHeader(image); if (bad != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_engine.this_file_cannot_be_the_startup", "bad", bad));
            var f = StartupImage.Inspect(image); if (!f.Ok) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_engine.this_file_cannot_be_the_startup_software", "list", string.Join("; ", f.Problems)));
            if (f.Bytes != image.LongLength) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_engine.this_file_cannot_be_the_startup_software_it"));
            var keys = TestBootEngine.KeyDependencies(f);
            if (f.Words.Contains("decrypt") && f.KeyInRamdisk == false && !f.HakchiKeyFallback && !f.Words.Any(w => w.StartsWith("hakchi-key-file=", StringComparison.Ordinal)))
                return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_engine.this_file_cannot_be_the_startup_software_2", "keys", keys[0]));
            var id = con.Identify(); var mw = ConsoleModels.RefusalFor(id, "developer"); if (mw != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", mw));
            var p = new KernelPlan { Hwid = id.Hwid, ConsoleTag = id.ShortTag, Session = con.SessionId, Simulated = con.Simulated, Point = point, Image = image, NowMd5 = id.ActiveMd5, WantMd5 = Md5(image), WantSha256 = Sha(image), Size = image.Length, RamdiskFormat = f.RamdiskFormat };
            if (p.NowMd5 == p.WantMd5) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_engine.this_image_is_already_the_console"));
            // the current startup is only compared here (the plan replaces it whole, bound by its MD5), but a failed read is a connection or
            // reader problem, never a note to write past; a current startup that reads back but is not a valid image is only described
            var su = con.ReadStartup();
            if (su.State == "read-failed") return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_engine.console_s_startup_software_nothing_was", "text", su.Text));
            var now = su.Ok ? su.Cmdline : null;
            p.CmdlineDifferences.AddRange(TestBootEngine.Differences(now, cmd));
            p.Dependencies.AddRange(keys);
            if (!f.Words.Contains("root=/dev/nandb")) p.Dependencies.Add(global::CcsBackup.L10n.Msg.T("workbench.developer_engine.its_command_line_does_not_start"));
            p.Dependencies.Add(global::CcsBackup.L10n.Msg.T("workbench.developer_engine.its_kernel_must_run_on_this"));
            if (now == null) p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.developer_engine.console_s_current_startup_software_so", "text", su.Text));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.developer_engine.only_the_startup_software_is_written", "date_text", point.DateText));
            p.Notes.Add(point.Banner);
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow; p.Digest = DigestOf(p);
            return (p, null);
        }

        static string DigestOf(KernelPlan p)
        {
            using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes("ccs-dev-kernel-plan/1\n" + ConsoleIdentity.NormalizeHwid(p.Hwid) + "\n" + p.Session + "\n" + p.Point?.Archive?.DigestLine() + "\n" + p.NowMd5 + "\n" + p.WantMd5 + " " + p.WantSha256 + " " + p.Size.ToString(CultureInfo.InvariantCulture) + "\n" + p.Nonce)));
        }

        public static FileOutcome FlashKernel(RecoveryConsole con, KernelPlan plan, string digest, string nonce, EngineContext ctx)
        {
            var o = new FileOutcome();
            FileOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_does_not_match_the_reviewed"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_is_more_than_10_minutes"));
            if (con.SessionId != plan.Session) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_was_connected_again_after_the_review_nothing"));
            var id = con.Identify(); if (!ConsoleIdentity.SameConsole(id.Hwid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.different_console_is_connected_now_nothing"));
            if (id.ActiveMd5 != plan.NowMd5) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.developer_engine.startup_software_changed_since_the_review"));
            if (Md5(plan.Image) != plan.WantMd5 || Sha(plan.Image) != plan.WantSha256) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.image_changed_since_the_review_nothing"));
            using (var hold = Evidence.Hold.Open(plan.Point?.Archive?.Path))
            {
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.restore_point_cannot_be_used_nothing", "problem", hold.Problem));
                var rp = RestorePoints.Require(plan.Point, con, RestorePoints.Kernel, ctx.Cancelled); if (rp != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", rp));
                Record rec;
                try { rec = Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), "developer-kernel", new JObj { { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", con.Simulated } }); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.change_record_could_not_be_saved", "error", ex.Message)); }
                plan.Nonce = null; o.RecordFile = rec.File;
                var auth = new WriteAuthority(plan.Digest, plan.Hwid, new[] { "kstage", "kburn" }, () => con.Simulated || Gate.DeveloperWrites, Gate.DeveloperText);
                rec.State("writing"); con.Card("writing");
                var st = con.DevStep("kstage", auth, new[] { plan.Size.ToString(CultureInfo.InvariantCulture), plan.WantMd5 }, plan.Image);
                if (!st.Ok) { rec.State("stopped", st.Problem); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_did_not_accept_the_image", "problem", global::CcsBackup.L10n.Msg.Reason(st.Problem)); return o; }
                var r = con.DevStep("kburn", auth, new[] { plan.NowMd5, plan.WantMd5 });
                rec.Set("result", r.Line ?? r.Problem).Save();
                if (!r.Ok) { rec.State("stopped", r.Problem); con.Card("stopped"); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.developer_engine.writing_the_startup_software_did_not", "problem", global::CcsBackup.L10n.Msg.Reason(r.Problem), "date_text", plan.Point.DateText); return o; }
                o.Done.Add(global::CcsBackup.L10n.Msg.T("workbench.developer_engine.startup_software")); rec.State("changed"); con.Card("done"); o.State = "changed"; return o;
            }
        }
    }
}
