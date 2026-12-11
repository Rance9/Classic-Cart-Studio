// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Return to Original Software: the way back from Classic Cart Studio's own first-time preparation (Preparation), for the console it
// prepared, without the Hakchi2 CE PC program. Two sessions, because the console's storage driver reads the storage table only when it
// starts:
//   A (this engine, in the preparation image, its own write boundary Gate.ReturnWrites)
//     1 find      the newest record of a preparation Classic Cart Studio completed on this console: the pre-preparation snapshot it took
//                 in its own session and the exact state it left (startup software, spare slot, bootloader, storage table)
//     2 check     the snapshot verified from scratch (this console and its model, restore-ready, the original Nintendo kernel of this console's
//                 model and region running in it; the bootloader it holds is this console's own, whichever model); the console
//                 identified afresh and EXACTLY in that recorded state; anything else (another modification since, another kernel or
//                 bootloader, a storage table changed by something else, another console, an altered or missing backup) is refused
//     3 protect   a complete, verified backup of the console as it is now, in this session (saves made since preparing are in it)
//     4 plan      Hakchi2 CE 3.9.3's uninstall as checked steps in its order (ccsprep), with ONE difference: the bootloader written is
//                 this console's own, from the snapshot (a complete u-boot image whose bytes the plan names), not the flash tool's
//                 "default" (hakchi pipes that word into sntool 5833d00, whose source is not public: what it writes cannot be known before
//                 writing). The plan binds both backups (Evidence.BoundArchive: path, SHA-256, size, completion, console, coverage, and
//                 for the protective backup this session) and the bootloader's bytes; a one-time confirmation for exactly this plan
//     5 recheck   at the confirmation, before anything is used up or written: both backups held open read-only (nothing can change,
//                 replace or delete them until the writes end) and verified again from scratch; the bootloader read from the held
//                 snapshot. Missing, changed, unreadable, incomplete, another console's or another session's: refused, nothing written,
//                 the confirmation still unused. The operation record is saved before the first step; no record, no step.
//     6 write     ret-stage (the bootloader into the console's RAM, checked there; nothing written to storage), then each step once; the
//                 console checks that what it replaces is what was reviewed; the first failure stops every later step
//     7 verify    each step's readback compared with the snapshot: the original kernel, this console's original bootloader (both of
//                 the console's readers must agree), its original storage table
//   B (RestoreEngine, unchanged, after the console restarted into recovery mode): Restore Console Backup with the snapshot. With the
//     bootloader and storage table back, its strict checks pass, and it returns every storage part (games, saves, other programs' files)
//     to the snapshot, after its own protective backup.
// Nothing is automatic: no retry, no rollback, no erase, format or repartition beyond hakchi's own shrink, no bootloader but this
// console's own from its snapshot.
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
using System.Text.RegularExpressions;

namespace CcsBackup.Engine
{
    public sealed class ReturnPlan
    {
        public string Hwid, ConsoleTag, Session, Record, SnapshotWhen, Digest, Nonce, Refusal;
        public BoundArchive SnapshotArchive, ProtectiveArchive;
        public string KernelMd5, UbootNowMd5, UbootWantMd5, UbootWantSha256, TableNow, TableWant; public long UbootWantSize; public DateTime ExpiresUtc; public bool Simulated;
        public string Snapshot => SnapshotArchive?.Path; public string SnapshotSha256 => SnapshotArchive?.Sha256; public string ProtectivePath => ProtectiveArchive?.Path;
        public List<string> Steps = new List<string>(), Notes = new List<string>();
        public JObj ToJson() => new JObj
        {
            { "console_tag", ConsoleTag }, { "record", Record }, { "snapshot", Snapshot }, { "snapshot_sha256", SnapshotSha256 }, { "snapshot_when", SnapshotWhen }, { "protective_backup", ProtectivePath },
            { "evidence", new List<object> { SnapshotArchive?.ToJson(), ProtectiveArchive?.ToJson() } },
            { "bootloader", new JObj { { "source", global::CcsBackup.L10n.Msg.T("workbench.return_engine.reference_boot1_bin_of_the_backup") }, { "md5", UbootWantMd5 }, { "sha256", UbootWantSha256 }, { "bytes", UbootWantSize } } },
            { "steps", Steps }, { "notes", Notes }, { "refusal", Refusal }, { "digest", Digest }, { "nonce", Nonce }, { "expires_utc", ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) },
        };
    }

    public sealed class ReturnOutcome { public string State, Problem, Snapshot; public List<string> Done = new List<string>(); public ReturnPlan Plan; public string RecordFile; public bool Ok => State == "returned"; }

    public static class ReturnEngine
    {
        public static readonly string[] Order = { "ret-stage", "ret-kernel", "ret-uboot", "ret-files", "ret-table" };
        public static string StepLabel(string s) => s == "ret-stage" ? global::CcsBackup.L10n.Msg.T("workbench.return_engine.this_console_s_original_bootloader_sent")
            : s == "ret-kernel" ? global::CcsBackup.L10n.Msg.T("workbench.return_engine.original_nintendo_kernel_back_as_the") : s == "ret-uboot" ? global::CcsBackup.L10n.Msg.T("workbench.return_engine.this_console_s_original_bootloader_u")
            : s == "ret-files" ? global::CcsBackup.L10n.Msg.T("workbench.return_engine.hakchi_s_files_removed_from_the") : global::CcsBackup.L10n.Msg.T("workbench.return_engine.storage_layout_back_to_its_original");
        static readonly Regex Md5Re = new Regex("^[0-9a-f]{32}$");

        /// <summary>the newest completed Classic Cart Studio preparation of this console with its before/after state (null: none)</summary>
        static (string file, Dictionary<string, object> rec) LastPreparation(Settings s, string tag, bool simulated)
        {
            if (!Directory.Exists(s.RecordsFolder)) return (null, null);
            return Directory.GetFiles(s.RecordsFolder, "prepare-*.json").Select(f => (f, Library.Record.Load(f)))
                .Where(x => x.Item2 != null && x.Item2.S("state") == "prepared" && x.Item2.S("console_tag") == tag && x.Item2.B("simulated") == simulated && x.Item2.O("before") != null && x.Item2.O("after") != null)
                .OrderByDescending(x => x.Item2.S("updated_utc"), StringComparer.Ordinal).FirstOrDefault();
        }

        /// <summary>Phases 1 to 4 (no write to the console; the protective backup on the PC).</summary>
        public static (ReturnPlan plan, ReturnOutcome refused) Prepare(RecoveryConsole con, EngineContext ctx)
        {
            var o = new ReturnOutcome();
            if (con.Profile != SessionProfile.Prepare) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_preparation"); return (null, o); }
            ConsoleIdentity id;
            try { id = con.Identify(); Support.CheckForBackup(id, ctx.RecoveryImageId, "return"); }
            catch (ConsoleRefusedException ex) { o.State = "refused"; o.Problem = ex.Message; return (null, o); }
            var model = id.Model;   // never null past CheckForBackup: the console's own board and region
            var lw = Support.HakchiLayout(id); if (lw != null) { o.State = "refused"; o.Problem = lw; return (null, o); }
            var (file, rec) = LastPreparation(ctx.Settings, id.ShortTag, con.Simulated);
            if (rec == null) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.return_engine.no_preparation_by_classic_cart_studio"); return (null, o); }
            var before = rec.O("before"); var after = rec.O("after");
            var p = new ReturnPlan { Hwid = id.Hwid, ConsoleTag = id.ShortTag, Session = con.SessionId, Record = file, Simulated = con.Simulated };
            string snapPath = before.S("snapshot"), snapSha = before.S("snapshot_sha256");
            ReturnOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            // 2 check: the snapshot, from scratch
            if (string.IsNullOrEmpty(snapPath) || !File.Exists(snapPath)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_made_before_preparing_is_not", "snap_path", snapPath ?? global::CcsBackup.L10n.Msg.T("workbench.return_engine.not_recorded"))));
            ctx.Say("validate", global::CcsBackup.L10n.Msg.T("workbench.return_engine.checking_the_backup_made_before_preparing"));
            var v = Verifier.VerifyFile(snapPath, null, ctx.Cancelled);
            if (!v.Ok || v.ArchiveSha256 != snapSha) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_made_before_preparing_no_longer")));
            if (!ConsoleIdentity.SameConsole(v.Hwid, id.Hwid)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_made_before_preparing_belongs_to")));
            if (v.Simulated != con.Simulated) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.simulated_console_s_backup_and_a")));
            if (v.Model != model) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_made_before_preparing_is_of", "name", v.Model?.Name ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_this_version_does_not_support"), "name_2", model.Name)));
            if (!v.RestoreReady || !v.Members.TryGetValue("restore/boot2-active.img", out var sk) || !v.Members.TryGetValue("reference/boot1.bin", out var sb)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_made_before_preparing_does_not")));
            p.SnapshotArchive = BoundArchive.From(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_made_before_preparing"), snapPath, v);
            p.KernelMd5 = sk.md5; p.UbootWantMd5 = sb.md5; p.UbootWantSha256 = sb.sha256; p.UbootWantSize = sb.size; p.TableWant = v.Manifest.O("layout")?.S("partition_table"); p.SnapshotWhen = v.Manifest.S("completed_utc");
            // this console's own bootloader, as the snapshot holds it: the exact bytes the way back writes, known now, before anything
            if (Boot1Of(snapPath, p, out var bWhy) == null) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_made_before_preparing_does_not_hold_a", "b_why", bWhy)));
            // the original kernel of THIS console's model and region (the Super NES Classic's North American and European kernels differ), with
            // its SHA-256 where that has been observed independently
            if (!KnownKernels.IsStockFor(model, id.Region, p.KernelMd5) || !KnownKernels.ShaAgrees(p.KernelMd5, sk.sha256) ||
                before.S("active_md5") != p.KernelMd5) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_made_before_preparing_does_not_show_the")));
            if (string.IsNullOrEmpty(p.TableWant)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_made_before_preparing_does_not_record_the")));
            // the console now: exactly as the preparation left it
            p.UbootNowMd5 = after.S("boot1_md5"); p.TableNow = after.S("parttable");
            var b1 = con.Digest("boot1");
            var diff = new List<string>();
            if (id.ActiveMd5 != after.S("active_md5") || id.ActiveHakchiEntries <= 0) diff.Add(global::CcsBackup.L10n.Msg.T("workbench.return_engine.its_startup_software"));
            if (!id.Slot68Valid || id.Slot68Md5 != after.S("slot68_md5") || id.Slot68Md5 != p.KernelMd5) diff.Add(global::CcsBackup.L10n.Msg.T("workbench.return_engine.original_kernel_s_copy_in_the"));
            if (!b1.ok || !Md5Re.IsMatch(p.UbootNowMd5 ?? "") || b1.md5 != p.UbootNowMd5) diff.Add(global::CcsBackup.L10n.Msg.T("workbench.return_engine.its_bootloader"));
            if (id.Get("parttable") != p.TableNow) diff.Add(global::CcsBackup.L10n.Msg.T("workbench.return_engine.its_storage_table"));
            if (diff.Count > 0) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.this_console_is_not_exactly_as", "list", string.Join(", ", diff))));
            // 3 protect: the console as it is now, in this session
            ctx.Say("protect", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backing_up_the_console_as_it"));
            var prot = CaptureEngine.Run(con, ctx);
            if (!prot.Ok || prot.Verification == null || !prot.Verification.Ok) { o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_of_the_console_as_it", "problem", prot.Problem ?? prot.State); return (null, o); }
            if (!ConsoleIdentity.SameConsole(prot.Verification.Hwid, id.Hwid) || prot.Verification.Simulated != con.Simulated || !prot.Verification.RestoreReady || prot.Verification.Model != model) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_made_just_now_is_not"); return (null, o); }
            p.ProtectiveArchive = BoundArchive.From(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_made_just_now_before_returning"), prot.PrimaryPath, prot.Verification, con.SessionId);
            p.Steps.AddRange(Order);
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.return_engine.this_undoes_classic_cart_studio_s", "uboot_want_size", p.UbootWantSize.ToString("N0", CultureInfo.GetCultureInfo("en-US"))));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.return_engine.then_the_console_restarts_and_restore", "when", When(p.SnapshotWhen), "stock_games", model.StockGames.ToString()));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.return_engine.saves_made_since_preparing_are_in"));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.return_engine.both_backups_are_checked_again_when"));
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow;
            p.Digest = DigestOf(p);
            return (p, null);
        }

        static string When(string utc) => DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t.ToLocalTime().ToString("MMMM d, yyyy h:mm tt", CultureInfo.GetCultureInfo("en-US")) : global::CcsBackup.L10n.Msg.T("workbench.engine_shared.date_not_recorded");

        static string DigestOf(ReturnPlan p)
        {
            using (var h = SHA256.Create())
                return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes("ccs-return-plan/2\n" + ConsoleIdentity.NormalizeHwid(p.Hwid) + "\n" + p.Session + "\n" + p.SnapshotArchive?.DigestLine() + "\n" + p.ProtectiveArchive?.DigestLine() + "\n" +
                    p.KernelMd5 + "\n" + p.UbootNowMd5 + "\n" + p.UbootWantMd5 + " " + p.UbootWantSha256 + " " + p.UbootWantSize.ToString(CultureInfo.InvariantCulture) + "\n" + p.TableNow + "\n" + p.TableWant + "\n" + string.Join(",", p.Steps) + "\n" + p.Nonce)));
        }

        /// <summary>the snapshot's reference/boot1.bin, read and checked: exactly the plan's size and hashes, and a complete u-boot image
        /// (as ccsboot checks it on the console); null with the reason otherwise</summary>
        static byte[] Boot1Of(string snapshot, ReturnPlan p, out string why)
        {
            why = null;
            try
            {
                using (var z = ZipReader.Open(snapshot, BackupFormat.Allowed))
                {
                    var e = z.Find("reference/boot1.bin"); if (e == null) { why = global::CcsBackup.L10n.Msg.T("workbench.return_engine.no_bootloader_member"); return null; }
                    if (e.Size != p.UbootWantSize || e.Size <= 0 || e.Size > BootImage.Boot1Max) { why = global::CcsBackup.L10n.Msg.T("workbench.return_engine.its_size_is_not_a_bootloader"); return null; }
                    var b = new byte[e.Size]; using (var st = z.OpenMember(e)) { int n = 0, k; while (n < b.Length && (k = st.Read(b, n, b.Length - n)) > 0) n += k; if (n != b.Length) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_could_not_be_read_completely"); return null; } }
                    using (var md5 = MD5.Create()) using (var sha = SHA256.Create())
                        if (Hex.Of(md5.ComputeHash(b)) != p.UbootWantMd5 || Hex.Of(sha.ComputeHash(b)) != p.UbootWantSha256) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.its_bytes_differ_from_the_backup"); return null; }
                    why = BootImage.Check(b, false);
                    return why == null ? b : null;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_could_not_be_read_2", "error", ex.Message); return null; }
        }

        /// <summary>Phases 5 to 7: only with the plan's own digest and nonce, in its session, before it expires, once. Every check that can
        /// refuse runs before the confirmation is used up and before the first step: the console, both backups (held open read-only from
        /// here to the last step and verified again from scratch), the bootloader's bytes and the operation record.</summary>
        public static ReturnOutcome Execute(RecoveryConsole con, ReturnPlan plan, string digest, string nonce, EngineContext ctx)
        {
            var o = new ReturnOutcome { Plan = plan, Snapshot = plan?.Snapshot };
            ReturnOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null || plan.Refusal != null) return Refuse(plan?.Refusal ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.confirmation_does_not_match_the_reviewed"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.confirmation_is_more_than_10_minutes"));
            if (con.SessionId != plan.Session || plan.ProtectiveArchive?.Session != plan.Session) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.console_was_connected_again_after_the"));
            var id = con.Identify();
            if (!ConsoleIdentity.SameConsole(id.Hwid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.different_console_is_connected_now_nothing"));
            using (var hold = Evidence.Hold.Open(plan.Snapshot, plan.ProtectivePath))
            {
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.backup_the_return_relies_on_cannot", "problem", hold.Problem));
                ctx.Say("validate", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_both_backups_again"));
                var why = Evidence.Recheck(plan.SnapshotArchive, plan.Hwid, con.Simulated, null, ctx.Cancelled) ?? Evidence.Recheck(plan.ProtectiveArchive, plan.Hwid, con.Simulated, con.SessionId, ctx.Cancelled);
                if (why != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.nothing_was_changed_review_the_return", "why", why));
                var boot1 = Boot1Of(plan.Snapshot, plan, out var bWhy);
                if (boot1 == null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.this_console_s_own_bootloader_could", "b_why", bWhy));
                Library.Record rec;
                try { rec = Library.Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), "return", new JObj { { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", con.Simulated } }); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.return_engine.return_s_record_could_not_be", "records_folder", ctx.Settings.RecordsFolder, "error", ex.Message)); }
                plan.Nonce = null;   // used up only now: everything above refuses without using it
                o.RecordFile = rec.File; var phases = new List<object>();
                var auth = new WriteAuthority(plan.Digest, plan.Hwid, plan.Steps.ToArray(), () => con.Simulated || Gate.ReturnWrites, Gate.ReturnText);
                rec.State("writing"); con.Card("writing");
                ReturnOutcome Stop(string step, string reason)
                {
                    auth.Revoke(step + ": " + reason); rec.State("stopped", reason); con.Card("stopped"); o.State = "stopped";
                    o.Problem = global::CcsBackup.L10n.Msg.T("workbench.return_engine.returning_stopped_at_nothing_more_was", "done", (o.Done.Count == 0 ? "yes" : "no"), "step_label", StepLabel(step), "reason", global::CcsBackup.L10n.Msg.Reason(reason), "list", !(o.Done.Count == 0) ? (object)(string.Join(", ", o.Done.Select(StepLabel))) : null);
                    return o;
                }
                foreach (var s in plan.Steps)
                {
                    if (ctx.Cancelled()) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.return_engine.canceled_between_steps")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.return_engine.canceled_steps_done_the_console_s", "done", (o.Done.Count == 0 ? "yes" : "no"), "list", !(o.Done.Count == 0) ? (object)(string.Join(", ", o.Done.Select(StepLabel))) : null); return o; }
                    ctx.Say("prepare", global::CcsBackup.L10n.Msg.T("workbench.return_engine.returning_do_not_unplug_the_console", "step_label", StepLabel(s)));
                    phases.Add(new JObj { { "step", s }, { "state", "began" }, { "at", Library.Record.Now() } }); rec.Set("phases", phases).Save();
                    WriteResult r;
                    try
                    {
                        r = s == "ret-stage" ? con.PrepStep(s, auth, new[] { plan.UbootWantSize.ToString(CultureInfo.InvariantCulture), plan.UbootWantMd5 }, boot1)
                          : s == "ret-kernel" ? con.PrepStep(s, auth, new[] { plan.KernelMd5 })
                          : s == "ret-uboot" ? con.PrepStep(s, auth, new[] { plan.UbootNowMd5, plan.UbootWantMd5 })
                          : con.PrepStep(s, auth);
                    }
                    catch (GateClosedException ex) { rec.State("refused", ex.Message); o.State = "refused"; o.Problem = ex.Message; return o; }
                    phases.Add(new JObj { { "step", s }, { "state", !r.Ok ? "failed" : s == "ret-stage" ? "checked-in-memory" : "done-and-read-back" }, { "detail", r.Line ?? r.Problem }, { "at", Library.Record.Now() } }); rec.Set("phases", phases).Save();
                    ctx.At("return-" + s);
                    if (!r.Ok) return Stop(s, r.Problem);
                    var got = Regex.Replace(r.Line ?? "", "^result " + Regex.Escape(s) + " ok( already)? ?", "");
                    if (s == "ret-stage" && got != plan.UbootWantMd5 + " " + plan.UbootWantSize.ToString(CultureInfo.InvariantCulture)) return Stop(s, global::CcsBackup.L10n.Msg.T("workbench.return_engine.console_received_not_the_reviewed_bootloader", "got", got));
                    if (s == "ret-kernel" && got != plan.KernelMd5) return Stop(s, global::CcsBackup.L10n.Msg.T("workbench.return_engine.startup_software_reads_back_as_not", "got", got));
                    if (s == "ret-uboot" && got != plan.UbootWantMd5) return Stop(s, global::CcsBackup.L10n.Msg.T("workbench.return_engine.bootloader_reads_back_as_not_this", "got", got, "uboot_want_md5", plan.UbootWantMd5));
                    if (s == "ret-table") { var tb = con.Identify().Get("parttable"); if (tb != plan.TableWant) return Stop(s, global::CcsBackup.L10n.Msg.T("workbench.return_engine.storage_table_reads_back_as_not", "value", tb)); }
                    if (s != "ret-stage") o.Done.Add(s);
                }
                var after = con.Identify(); var b1 = con.Digest("boot1");
                if (!ConsoleIdentity.SameConsole(after.Hwid, plan.Hwid) || after.ActiveMd5 != plan.KernelMd5 || after.Get("parttable") != plan.TableWant || !b1.ok || b1.md5 != plan.UbootWantMd5)
                { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.return_engine.console_does_not_read_back_as")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.return_engine.every_step_reported_success_but_the"); return o; }
                rec.Set("after", new JObj { { "active_md5", after.ActiveMd5 }, { "parttable", after.Get("parttable") }, { "boot1_md5", b1.md5 } });
                rec.State("returned"); con.Card("done"); o.State = "returned"; return o;
            }
        }
    }
}
