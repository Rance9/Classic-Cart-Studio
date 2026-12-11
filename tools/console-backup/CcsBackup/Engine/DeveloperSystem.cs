// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Developer Mode's SYSTEM IMAGE operation: the console's system part (its root file system: the "rootfs" part, nandb) replaced by an
// owner's SquashFS image, in the files image's session (ram/ccsdev sinfo, sstage, sburn), under the SESSION RESTORE POINT and
// Gate.DeveloperWrites. The supported class is the console's own system-part format, read from the console itself:
//   image       SquashFS 4.0 whose compression is the current system part's (the one the console's startup software is known to read;
//               this version reads gzip contents only), no larger than the system part, with a start program (/sbin/init) and the
//               console's own board type (/etc/clover/boardtype, checked on the PC by SquashFsReader and against the console's board)
//   layout      the console's table names its system part "rootfs" on nandb, and its startup software starts from it (root=/dev/nandb)
//   key         an encrypted system part is written through the console's own mapping (plain dm-crypt, aes-xts-plain: hakchi 3.9.3's
//               "flash system partition" parameters) with the key its own startup software holds; the key is read on the console and
//               never leaves it. Without that key the operation is refused (nothing could be read back as the console reads it).
//   protection  the restore point must hold the system part (and the console's table must still equal its own): Console Restore puts the
//               original part back under its own strict rules. No fresh full backup per change; later changes are not protected.
//   plan        the image's facts and the console's (system, key, sizes, compression, board, free memory for staging), the system part's
//               current MD5 as the console reads it raw (ccsbr digest), a one-time confirmation for exactly these bytes
//   execute     the restore point held and checked again, the part's MD5 read again, the record saved first; sstage (the image in the
//               console's RAM, checked there: SHA-256, SquashFS 4.0, compression) then sburn (written once through the mapping, read back
//               through it, never written a second time); the first failure stops. The startup stages, the startup software, the
//               storage table, the data storage and the keys are never written by this operation.
// Code in a system image controls the console once it starts, like any startup code: the plan says so.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CcsBackup.Engine
{
    public sealed class SystemPlan
    {
        public string Hwid, ConsoleTag, Session, NowMd5, WantSha256, Origin, Board, Encryption, Compression, Digest, Nonce, StartupMd5, StartupCmdline; public long Bytes, PartBytes, BytesUsed, CurrentBytesUsed; public DateTime ExpiresUtc; public bool Simulated;
        public SessionRestorePoint Point; public byte[] Image; public List<string> Notes = new List<string>();
        public JObj ToJson() => new JObj
        {
            { "console_tag", ConsoleTag }, { "origin", Origin }, { "now_md5", NowMd5 }, { "want_sha256", WantSha256 }, { "bytes", Bytes }, { "part_bytes", PartBytes }, { "bytes_used", BytesUsed },
            { "current_bytes_used", CurrentBytesUsed }, { "board", Board }, { "encryption", Encryption }, { "compression", Compression }, { "restore_point", Point?.ToJson() },
            { "notice", SessionRestorePoint.NoticeText }, { "code_notice", DeveloperSystem.CodeNotice }, { "notes", Notes }, { "digest", Digest }, { "nonce", Nonce }, { "expires_utc", ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) },
        };
    }

    public static class DeveloperSystem
    {
        public static string CodeNotice => global::CcsBackup.L10n.Msg.T("workbench.developer_system.code_in_this_system_controls_the");
        public const long Reserve = 32000000;   // free RAM kept beyond the staged image (the console's recovery session runs from RAM)
        public const long MaxImageBytes = 64000000;   // the PC reads at most this much of a chosen file (the system part itself is far smaller)
        static string Sha(byte[] b) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(b)); }

        /// <summary>the image file as a system root for this console, checked on the PC (null with the reason otherwise): SquashFS 4.0, its
        /// contents readable, a start program, the board type</summary>
        public static (SquashFsReader fs, string board, string why) CheckImage(byte[] image)
        {
            SquashFsReader fs;
            try { fs = new SquashFsReader(new MemoryStream(image, false)); }
            catch (InvalidDataException ex) { return (null, null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.it_is", "error", ex.Message)); }
            if (!fs.CanRead) return (fs, null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.its_compression_cannot_be_read_by", "compression_name", fs.CompressionName));
            try
            {
                if (fs.Find("/sbin/init") == null) return (fs, null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.it_has_no_start_program_sbin"));
                var b = fs.ReadFile("/etc/clover/boardtype", 4096);
                if (b == null) return (fs, null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.it_does_not_record_a_board"));
                return (fs, Encoding.ASCII.GetString(b).Trim(), null);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException) { return (fs, null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.its_contents_could_not_be_read", "error", ex.Message)); }
        }

        public static (SystemPlan plan, string why) Plan(RecoveryConsole con, SessionRestorePoint point, byte[] image, string origin, Func<bool> cancelled)
        {
            if (con.Profile != SessionProfile.Files) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_file"));
            var rp = RestorePoints.Require(point, con, RestorePoints.SystemPart, cancelled); if (rp != null) return (null, rp);
            if (image == null || image.Length < 96) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.this_file_cannot_be_the_console"));
            var id = con.Identify(); var mw = ConsoleModels.RefusalFor(id, "developer"); if (mw != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", mw));
            var sys = id.Table.FirstOrDefault(t => t.Label == "rootfs");
            if (sys == null || sys.Device != "nandb") return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.this_console_s_storage_table_does"));
            var (fs, board, bad) = CheckImage(image); if (bad != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.this_file_cannot_be_the_console_s_system", "bad", bad));
            if (image.Length % 4096 != 0) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.this_file_cannot_be_the_console_s_system_its_size"));
            Dictionary<string, string> info;
            try { info = con.DevSystemInfo(); } catch (ConsoleRefusedException ex) { return (null, ex.Message); }
            string I(string k) => info.TryGetValue(k, out var v) ? v : null;
            long L(string k) => long.TryParse(I(k), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : -1;
            if (I("system") == "crypt" && I("key") != "yes") return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.console_s_key_for_its_system"));
            if (I("system") == "none" || I("comp") == null || I("comp") == "none") return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.console_s_current_system_part_could"));
            if (I("comp") != fs.Compression.ToString(CultureInfo.InvariantCulture)) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.this_image_s_compression_is_not", "compression_name", fs.CompressionName));
            if (string.IsNullOrEmpty(board) || board != (I("board") ?? id.Board)) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.this_image_is_for_another_console", "board", board, "i", I("board") ?? id.Board));
            long part = L("part_bytes");
            if (part <= 0 || image.LongLength > part) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.this_image_is_larger_than_the", "size", Units.Gb(image.LongLength), "size_2", Units.Gb(Math.Max(0, part))));
            if (L("mem_free") >= 0 && L("mem_free") < image.LongLength + Reserve) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.console_does_not_have_enough_free", "size", Units.Gb(L("mem_free"))));
            // required evidence, not a remark: the startup software read whole, its header valid and its command line starting the console from
            // the system part. A read, size or header failure refuses the plan (it is never written past as a note); the startup read here is
            // bound in the plan and read again at the confirmation
            var su = con.ReadStartup();
            if (!su.Ok) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.console_s_startup_software_so_whether", "text", su.Text));
            var words = su.Cmdline.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (!words.Contains("root=/dev/nandb")) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.console_s_startup_software_does_not"));
            var (now, _, ok) = con.Digest("nandb"); if (!ok || now == null) return (null, global::CcsBackup.L10n.Msg.T("workbench.developer_system.console_s_system_part_could_not"));
            var p = new SystemPlan { Hwid = point.Hwid, ConsoleTag = point.ConsoleTag, Session = con.SessionId, Simulated = con.Simulated, Point = point, Image = image, Origin = origin, NowMd5 = now, WantSha256 = Sha(image), Bytes = image.LongLength,
                PartBytes = part, BytesUsed = (long)fs.BytesUsed, CurrentBytesUsed = L("bytes_used"), Board = board, Encryption = I("system"), Compression = fs.CompressionName,
                StartupMd5 = su.Md5, StartupCmdline = su.Cmdline };
            p.Notes.Add(p.Encryption == "crypt" ? global::CcsBackup.L10n.Msg.T("workbench.developer_system.only_the_system_part_is_written") : global::CcsBackup.L10n.Msg.T("workbench.developer_system.only_the_system_part_is_written_2"));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.developer_system.rest_of_the_system_part_after"));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.developer_system.if_this_console_does_not_start", "date_text", point.DateText));
            p.Notes.Add(point.Banner);
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow; p.Digest = DigestOf(p);
            return (p, null);
        }

        static string DigestOf(SystemPlan p)
        {
            var s = global::CcsBackup.L10n.Msg.T("workbench.developer_system.ccs_dev_system_plan_2", "normalize_hwid", ConsoleIdentity.NormalizeHwid(p.Hwid), "session", p.Session, "digest_line", p.Point?.Archive?.DigestLine(), "now_md5", p.NowMd5, "want_sha256", p.WantSha256, "bytes", p.Bytes.ToString(CultureInfo.InvariantCulture), "board", p.Board, "compression", p.Compression, "encryption", p.Encryption, "startup_md5", p.StartupMd5, "startup_cmdline", p.StartupCmdline, "nonce", p.Nonce);
            using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes(s)));
        }

        public static FileOutcome Flash(RecoveryConsole con, SystemPlan plan, string digest, string nonce, EngineContext ctx)
        {
            var o = new FileOutcome();
            FileOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_does_not_match_the_reviewed"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_is_more_than_10_minutes"));
            if (con.SessionId != plan.Session) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_was_connected_again_after_the_review_nothing"));
            var id = con.Identify(); if (!ConsoleIdentity.SameConsole(id.Hwid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.different_console_is_connected_now_nothing"));
            if (plan.Image == null || Sha(plan.Image) != plan.WantSha256 || plan.Image.LongLength != plan.Bytes) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.image_changed_since_the_review_nothing"));
            // the startup software the plan was checked against, read again: a changed, unreadable or invalid startup voids the plan before anything is written
            var su = con.ReadStartup();
            if (!su.Ok) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.developer_system.console_s_startup_software_so_the", "text", su.Text));
            if (su.Md5 != plan.StartupMd5 || su.Cmdline != plan.StartupCmdline) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.developer_system.console_s_startup_software_changed_since"));
            var (now, _, ok) = con.Digest("nandb"); if (!ok || now != plan.NowMd5) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.developer_system.system_part_changed_since_the_review"));
            using (var hold = Evidence.Hold.Open(plan.Point?.Archive?.Path))
            {
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.restore_point_cannot_be_used_nothing", "problem", hold.Problem));
                var rp = RestorePoints.Require(plan.Point, con, RestorePoints.SystemPart, ctx.Cancelled); if (rp != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", rp));
                Record rec;
                try { rec = Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), "developer-system", new JObj { { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", con.Simulated } }); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.change_record_could_not_be_saved", "error", ex.Message)); }
                plan.Nonce = null; o.RecordFile = rec.File;
                var auth = new WriteAuthority(plan.Digest, plan.Hwid, new[] { "sstage", "sburn" }, () => con.Simulated || Gate.DeveloperWrites, Gate.DeveloperText);
                rec.State("writing"); con.Card("writing"); ctx.Say("system", global::CcsBackup.L10n.Msg.T("workbench.developer_system.sending_the_system_image_to_the"), 0, plan.Bytes);
                WriteResult st;
                try { st = con.DevSystemStep("sstage", auth, new[] { plan.Bytes.ToString(CultureInfo.InvariantCulture), plan.WantSha256 }, new MemoryStream(plan.Image, false), plan.Bytes); }
                catch (GateClosedException ex) { rec.State("refused", ex.Message); o.State = "refused"; o.Problem = ex.Message; return o; }
                if (!st.Ok) { rec.State("stopped", st.Problem); con.Card("stopped"); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_did_not_accept_the_image", "problem", global::CcsBackup.L10n.Msg.Reason(st.Problem)); return o; }
                ctx.Say("system", global::CcsBackup.L10n.Msg.T("workbench.developer_system.writing_the_system_part"));
                var r = con.DevSystemStep("sburn", auth, new[] { plan.NowMd5, plan.WantSha256 }, null, 0);
                rec.Set("result", r.Line ?? r.Problem).Save();
                if (!r.Ok) { rec.State("stopped", r.Problem); con.Card("stopped"); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.developer_system.console_refused_the_write_nothing_was", "form", (r.Began ? "yes" : "no") + "_" + (r.Began ? "yes" : "no"), "problem", global::CcsBackup.L10n.Msg.Reason(r.Problem), "date_text", plan.Point.DateText); return o; }
                o.Done.Add(global::CcsBackup.L10n.Msg.T("workbench.developer_system.system_part")); rec.State("changed"); con.Card("done"); o.State = "changed"; return o;
            }
        }
    }
}
