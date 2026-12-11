// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The Sega Mini menu pictures clean-up: the eligible pictures for the Sega Mini menu (Browse/SegaPictures.cs) removed from this console's
// data storage, and exactly those files put back, in the files image (ram/ccsfiles, scope "user": hakchi/games/), under the STRICT policy
// and its own boundary Gate.CleanupWrites. Optional: nothing happens unless the person reviews the list and confirms it.
//   remove    the console identified (its model's "files" capability); a complete backup of the console as it is now, made and verified in
//             this session (it keeps every picture, byte for byte); the eligible list worked out from THAT backup by the shared rule, each
//             file read from it (SHA-256) and found exactly so on the console now (stat); one-time confirmation of exactly that list
//   put back  from the removal's record: the backup made before the removal verified again and still the file the record names; each
//             removed file read from it and checked against the record; put back only where the console has no file at that name and the
//             game's entry is still there (anything else is left alone, with why); a backup of the console as it is now, made in this
//             session; one-time confirmation
//   execute   the console and the backups held read-only and verified again; each file checked again on the console (a change since the
//             review stops before anything is used up or written); the record saved first; then each file once (a removal: removed,
//             synced, checked absent; a put back: staged, written to a new name, renamed, synced, read back); the first failure stops
// The person's PC files (another program's picture library or its sync folder) are never read or changed here.
using CcsBackup.Archive;
using CcsBackup.Browse;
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
    public sealed class SegaCleanupPlan
    {
        public string Kind, Hwid, ConsoleTag, Session, Digest, Nonce, Refusal, RemovalRecord; public DateTime ExpiresUtc; public bool Simulated;
        public BoundArchive Protective, Source;     // Source: put back only, the backup made before the removal
        public List<PlannedFileChange> Changes = new List<PlannedFileChange>(); public List<string> Kept = new List<string>(), Notes = new List<string>();
        public JObj Account;
        public JObj ToJson() => new JObj
        {
            { "kind", Kind }, { "console_tag", ConsoleTag }, { "title", SegaPictures.Title }, { "explanation", SegaPictures.Explanation },
            { "evidence", new[] { Source, Protective }.Where(x => x != null).Select(x => (object)x.ToJson()).ToList() },
            { "changes", Changes.Select(c => (object)new JObj { { "op", c.Op }, { "path", c.Path }, { "sha256", c.Op == "del" ? c.OldState : c.NewSha256 }, { "bytes", c.Op == "del" ? c.OldBytes : c.Bytes } }).ToList() },
            { "bytes", Changes.Sum(c => c.Op == "del" ? c.OldBytes : c.Bytes) }, { "kept", Kept }, { "notes", Notes }, { "account", Account },
            { "removal_record", RemovalRecord }, { "refusal", Refusal }, { "digest", Digest }, { "nonce", Nonce }, { "expires_utc", ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) },
        };
    }

    public static class SegaCleanup
    {
        public const string RemoveKind = "sega-pictures", PutBackKind = "sega-pictures-put-back";
        /// <summary>what Console Composer and a private restore package say for a picture for the Sega Mini menu they leave out</summary>
        public static string NotWritten => global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.picture_for_the_sega_mini_menu");
        /// <summary>a file Console Composer and private restore packages never write: a picture for the Sega Mini menu in hakchi's game folders</summary>
        public static bool NeverWritten(string path) => path != null && path.StartsWith("hakchi/games/", StringComparison.Ordinal) && SegaPictures.LooksLike(path.Substring(path.LastIndexOf('/') + 1));
        static string Sha(byte[] b) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(b)); }

        static (BoundArchive prot, string why) Protect(RecoveryConsole con, EngineContext ctx, ConsoleIdentity id, string role)
        {
            ctx.Say("protect", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backing_up_the_console_as_it"));
            var prot = CaptureEngine.Run(con, ctx);
            if (!prot.Ok || prot.Verification == null || !prot.Verification.Ok || !ConsoleIdentity.SameConsole(prot.Verification.Hwid, id.Hwid) || !prot.Verification.RestoreReady)
                return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.backup_of_the_console_as_it", "problem", prot.Problem ?? prot.State));
            return (BoundArchive.From(role, prot.PrimaryPath, prot.Verification, con.SessionId), null);
        }

        /// <summary>the removal: the eligible pictures as the backup made now in this session shows them, each found exactly so on the console</summary>
        public static (SegaCleanupPlan plan, string why) PlanRemove(RecoveryConsole con, EngineContext ctx)
        {
            if (con.Profile != SessionProfile.Files) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_file"));
            var id = con.Identify(); var mw = ConsoleModels.RefusalFor(id, "files") ?? ConsoleData.Refusal(id); if (mw != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", mw));
            var p = new SegaCleanupPlan { Kind = RemoveKind, Hwid = id.Hwid, ConsoleTag = id.ShortTag, Session = con.SessionId, Simulated = con.Simulated };
            var (prot, pwhy) = Protect(con, ctx, id, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.backup_made_just_now_before_the")); if (prot == null) return (null, pwhy);
            p.Protective = prot;
            var open = BackupContents.Open(prot.Path, ctx.Settings, ctx.Cancelled);
            if (!open.Ok) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.backup_made_just_now_could_not", "problem", open.Problem));
            using (var c = open.Contents)
            {
                var set = SegaPictures.Find(c.Entries, d => { var b = c.ReadVerified(d, 64 * 1024, out _, ctx.Cancelled); return b == null ? null : Encoding.UTF8.GetString(b); }, !c.Salvage && c.DataProblem == null);
                foreach (var (e, why) in set.Kept) p.Kept.Add(e.ImagePath.Substring(1) + ": " + why);
                foreach (var s in set.Eligible)
                {
                    var b = c.ReadVerified(s.Entry, FilesEngine.MaxFileBytes, out var rwhy, ctx.Cancelled);
                    if (b == null) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.could_not_be_read_from_the", "path", s.Path, "rwhy", rwhy));
                    var sha = Sha(b);
                    if (s.Sha256 != null && s.Sha256 != sha) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.its_bytes_in_the_backup_made", "path", s.Path));
                    var (state, n) = con.FileStat("user", s.Path);
                    if (state != sha || n != b.LongLength) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.changed_on_the_console_while_it", "path", s.Path));
                    p.Changes.Add(new PlannedFileChange { Op = "del", Path = s.Path, OldState = sha, OldBytes = b.LongLength, Bytes = 0 });
                }
                var profile = (id.Model ?? ConsoleModels.Nes).Id;
                long? avail = c.DataFreeBytes != null && c.DataReservedBytes != null ? Math.Max(0, c.DataFreeBytes.Value - c.DataReservedBytes.Value) : (long?)null;
                p.Account = SegaPictures.Account(set, profile, avail, c.DataBlockBytes);
            }
            p.Notes.Add(SegaPictures.Explanation);
            if (p.Changes.Count == 0) { p.Refusal = global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.none_to_remove") + (p.Kept.Count > 0 ? " " + global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.kept_stay", "count", p.Kept.Count) : ""); return (p, null); }
            p.Notes.Add(SegaPictures.Recreated);
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.backup_made_just_now_keeps_every"));
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow; p.Digest = DigestOf(p);
            return (p, null);
        }

        /// <summary>putting back exactly the files a removal's record names, from the backup made before that removal</summary>
        public static (SegaCleanupPlan plan, string why) PlanPutBack(RecoveryConsole con, EngineContext ctx, string recordFile)
        {
            if (con.Profile != SessionProfile.Files) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_file"));
            Dictionary<string, object> rec;
            try { rec = Json.Parse(File.ReadAllText(recordFile)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException || ex is ArgumentException) { return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.removal_s_record_could_not_be", "error", ex.Message)); }
            var rp = rec.O("plan");
            if (rec.S("kind") != RemoveKind || rp == null || rp.S("kind") != RemoveKind) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.that_record_is_not_a_removal"));
            var removed = new HashSet<string>((rec.A("changes") ?? new List<object>()).OfType<Dictionary<string, object>>().Where(x => x.S("state") == "removed-tombstone").Select(x => x.S("path")), StringComparer.Ordinal);
            var planned = (rp.A("changes") ?? new List<object>()).OfType<Dictionary<string, object>>().Where(x => x.S("op") == "del" && removed.Contains(x.S("path"))).ToList();
            if (planned.Count == 0) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.that_removal_s_record_names_no"));
            var ev = (rp.A("evidence") ?? new List<object>()).OfType<Dictionary<string, object>>().FirstOrDefault();
            var srcPath = ev?.S("path");
            if (srcPath == null || !File.Exists(srcPath)) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.backup_made_before_the_removal_is", "src_path", srcPath));
            var id = con.Identify(); var mw = ConsoleModels.RefusalFor(id, "files") ?? ConsoleData.Refusal(id); if (mw != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", mw));
            var v = Verifier.VerifyFile(srcPath, null, ctx.Cancelled);
            if (!v.Ok) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.backup_made_before_the_removal_no", "problems", v.Problems[0]));
            if (v.ArchiveSha256 != ev.S("sha256")) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.backup_made_before_the_removal_is_not_the"));
            if (!ConsoleIdentity.SameConsole(v.Hwid, id.Hwid)) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.that_removal_was_made_on_a"));
            if (v.Simulated != con.Simulated) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.simulated_console_s_backup_and_a"));
            var p = new SegaCleanupPlan { Kind = PutBackKind, Hwid = id.Hwid, ConsoleTag = id.ShortTag, Session = con.SessionId, Simulated = con.Simulated, RemovalRecord = recordFile };
            p.Source = BoundArchive.From(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.backup_made_before_the_pictures_were"), srcPath, v);
            foreach (var x in planned)
            {
                var path = x.S("path"); var want = x.S("sha256");
                if (!FilesEngine.PathOk(path) || !FilesEngine.InScope("user", path) || !path.StartsWith("hakchi/games/", StringComparison.Ordinal) || !SegaPictures.LooksLike(path.Substring(path.LastIndexOf('/') + 1)))
                    return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.removal_s_record_names_a_file", "path", path));
                var b = ComposerEngine.FileOf(srcPath, path, out var why);
                if (b == null) { p.Kept.Add(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.not_put_back", "path", path, "why", why)); continue; }
                var sha = Sha(b);
                if (sha != want) { p.Kept.Add(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.not_put_back_its_bytes_in", "path", path)); continue; }
                var folder = path.Substring(0, path.LastIndexOf('/')); var desk = folder + "/" + folder.Substring(folder.LastIndexOf('/') + 1) + ".desktop";
                var (fs, _) = con.FileStat("user", folder); var (ds, _) = con.FileStat("user", desk);
                if (fs != "folder" || !Hex.IsHex(ds, 64)) { p.Kept.Add(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.not_put_back_its_game_s", "path", path)); continue; }
                var (state, n) = con.FileStat("user", path);
                if (state == sha) { p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.is_already_back_on_the_console", "path", path)); continue; }
                if (state != "absent") { p.Kept.Add(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.not_put_back_a_has_that", "hex", (Hex.IsHex(state, 64) ? "yes" : "no"), "path", path, "state", !(Hex.IsHex(state, 64)) ? (object)(state) : null)); continue; }
                p.Changes.Add(new PlannedFileChange { Op = "put", Path = path, Data = b, Bytes = b.LongLength, NewSha256 = sha, OldState = "absent" });
            }
            if (p.Changes.Count == 0) { p.Refusal = global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.nothing_needs_to_be_put_back", "kept", (p.Kept.Count > 0 ? "yes" : "no")); return (p, null); }
            p.Notes.Add(SegaPictures.Explanation);
            var (prot, pwhy) = Protect(con, ctx, id, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.backup_made_just_now_before_the_pictures_are")); if (prot == null) return (null, pwhy);
            p.Protective = prot;
            var room = Capacity.Check(prot.Path, p.Changes, out var need, out var have); if (room != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.nothing_was_changed", "room", room));
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow; p.Digest = DigestOf(p);
            return (p, null);
        }

        static string DigestOf(SegaCleanupPlan p)
        {
            var sb = new StringBuilder("ccs-sega-pictures-plan/1\n").Append(p.Kind).Append('\n').Append(ConsoleIdentity.NormalizeHwid(p.Hwid)).Append('\n').Append(p.Session).Append('\n');
            sb.Append(p.Source?.DigestLine()).Append('\n').Append(p.Protective?.DigestLine()).Append('\n').Append(p.RemovalRecord).Append('\n');
            foreach (var c in p.Changes) sb.Append(c.Op).Append(' ').Append(c.Path).Append(' ').Append(c.NewSha256 ?? "-").Append(' ').Append(c.Bytes.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(c.OldState).Append(' ').Append(c.OldBytes.ToString(CultureInfo.InvariantCulture)).Append('\n');
            sb.Append(p.Nonce);
            using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        public static FileOutcome Execute(RecoveryConsole con, SegaCleanupPlan plan, string digest, string nonce, EngineContext ctx)
        {
            var o = new FileOutcome();
            FileOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null || plan.Refusal != null) return Refuse(plan?.Refusal ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.confirmation_does_not_match_the_reviewed"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.confirmation_is_more_than_10_minutes"));
            if (con.SessionId != plan.Session || plan.Protective?.Session != plan.Session) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.console_was_connected_again_after_the"));
            var id = con.Identify();
            if (!ConsoleIdentity.SameConsole(id.Hwid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.different_console_is_connected_now_nothing"));
            using (var hold = Evidence.Hold.Open(new[] { plan.Source, plan.Protective }.Where(x => x != null).Select(x => x.Path).ToArray()))
            {
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.backup_the_review_relies_on_cannot", "problem", hold.Problem));
                if (plan.Source != null) { var sw = Evidence.Recheck(plan.Source, plan.Hwid, con.Simulated, null, ctx.Cancelled); if (sw != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", sw)); }
                var pw = Evidence.Recheck(plan.Protective, plan.Hwid, con.Simulated, con.SessionId, ctx.Cancelled); if (pw != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", pw));
                foreach (var c in plan.Changes)
                {
                    var (state, _) = con.FileStat("user", c.Path);
                    if (state != c.OldState) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.changed_on_the_console_after_the", "path", c.Path));
                }
                Record rec;
                try { rec = Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), plan.Kind, new JObj { { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", con.Simulated } }); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.record_could_not_be_saved_in", "records_folder", ctx.Settings.RecordsFolder, "error", ex.Message)); }
                plan.Nonce = null;
                o.RecordFile = rec.File; var log = new List<object>();
                var auth = new WriteAuthority(plan.Digest, plan.Hwid, plan.Changes.Select(c => c.Op + ":" + c.Path).ToArray(), () => con.Simulated || Gate.CleanupWrites, Gate.CleanupText);
                rec.State("writing"); con.Card("writing");
                foreach (var c in plan.Changes)
                {
                    if (ctx.Cancelled()) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.canceled_between_files")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.canceled_files_changed", "done", (o.Done.Count == 0 ? "yes" : "no"), "list", !(o.Done.Count == 0) ? (object)(string.Join(", ", o.Done)) : null); return o; }
                    ctx.Say("cleanup", global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.putting_back", "form", (c.Op == "del" ? "yes" : "no"), "path", c.Path));
                    log.Add(new JObj { { "op", c.Op }, { "path", c.Path }, { "state", "began" }, { "at", Record.Now() } }); rec.Set("changes", log).Save();
                    WriteResult r;
                    try { r = con.FileStep(c.Op, "user", c.Path, c.NewSha256, c.OldState, c.Op == "put" ? c.Data : null, auth); }
                    catch (GateClosedException ex) { rec.State("refused", ex.Message); o.State = "refused"; o.Problem = ex.Message; return o; }
                    log.Add(new JObj { { "op", c.Op }, { "path", c.Path }, { "state", r.Ok ? (c.Op == "del" ? "removed-tombstone" : "written-and-read-back") : "failed" }, { "sha256", c.Op == "del" ? c.OldState : c.NewSha256 }, { "detail", r.Line ?? r.Problem }, { "at", Record.Now() } }); rec.Set("changes", log).Save();
                    if (!r.Ok)
                    {
                        rec.State("stopped", r.Problem); con.Card("stopped"); o.State = "stopped";
                        o.Problem = global::CcsBackup.L10n.Msg.T("workbench.sega_cleanup.stopped_at_nothing_more_was_changed", "done", (o.Done.Count == 0 ? "yes" : "no"), "path", c.Path, "problem", global::CcsBackup.L10n.Msg.Reason(r.Problem), "list", !(o.Done.Count == 0) ? (object)(string.Join(", ", o.Done)) : null);
                        return o;
                    }
                    o.Done.Add(c.Path);
                }
                rec.State("changed"); con.Card("done"); o.State = "changed"; return o;
            }
        }
    }
}
