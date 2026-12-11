// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Applying a HOME design on THIS console, and Revert Design, through the files image (ram/ccsfiles,
// scope "compose") under Console Composer's STRICT policy and its own boundary Gate.ComposerWrites (false in this version):
//   layout     on the data storage (the console's /var/lib): ccs/data/home-design/
//                d/<id>/design.json, d/<id>/img/<sha256>.png|.jpg   a compiled design (id = SHA-256 of its design.json), never changed
//                current       the design the HOME shows: a design id, or "none" (the theme defaults, chosen)
//                known-good    the design the HOME falls back to when current does not check out: a design id or "none"
//                journal.json  what the last apply or revert was doing: written before the commit and again after it
//              The HOME reads current -> known-good -> the theme defaults at every start (design.h design_resolve) and uses a design only
//              when every one of its files checks out. Saves, Game Settings and the HOME's other choices are other files: never touched.
//   plan       the compiled design checked again (every file against its SHA-256); a complete backup of the console as it is now, in this
//              session (strict policy); the console's design state, its installed HOME package and free space read from that backup; the
//              render check run with the native HOME on the console's own package and this design, and passed (its report bound); every
//              file change bound to the state it must find (a stat now); one-time confirmation. The design's files first, then the
//              journal ("commit"), then known-good, then current (one rename: the commit), then the journal ("committed"), then the files
//              of designs neither current nor known-good any more.
//   execute    the protective backup verified again under a hold; the record saved first; each change once (stage, compare, new name,
//              sync, rename, sync, read back); the first failure stops every later change. A stop before the commit leaves the HOME as
//              it was; a stop after it leaves the new design in place with its fallback named.
//   revert     appearance only: current := known-good ("previous") or "none" ("defaults"), with the journal; nothing else changes
using CcsBackup.Archive;
using CcsBackup.Compose;
using CcsBackup.Device;
using CcsBackup.Ext4;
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
    /// <summary>the console's HOME designs as one backup holds them</summary>
    public sealed class DesignConsoleState
    {
        public string Current, KnownGood;                  // a design id, "none", or null (no such file)
        public string CurrentRaw, KnownGoodRaw;            // the pointer files' SHA-256 ("absent" when there is none)
        public string JournalSha256 = "absent";
        public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.Ordinal);   // path under the data storage -> SHA-256
        public HashSet<string> Designs = new HashSet<string>(StringComparer.Ordinal);
        public HashSet<string> Intact = new HashSet<string>(StringComparer.Ordinal);   // designs whose every listed file is there and unchanged
        public string PackManifestSha256;                  // the installed HOME package's manifest.json (ccs/pkg/current -> pkg/<copy>/home/)
        public string PackCopy;
        public long FreeBytes, ReservedBytes, BlockBytes;   // the data storage's file system header: free blocks (the reserve included), the reserve, the block size
    }

    public sealed class DesignApplyPlan
    {
        /// <summary>the connected console's model id (its room for saves in the storage check)</summary>
        public string Profile;
        public string Kind, Hwid, ConsoleTag, Session, Digest, Nonce, Refusal, DesignId, DesignName, RevertTo, RenderCheckSha256, PackManifestSha256;
        public string CurrentBefore, KnownGoodBefore, CurrentAfter, KnownGoodAfter;
        public DateTime ExpiresUtc; public bool Simulated; public long NewBytes, FreeBytes;
        public BoundArchive Protective; public JObj CompiledManifest;
        public List<PlannedFileChange> Changes = new List<PlannedFileChange>(); public List<string> Notes = new List<string>(), LeftOut = new List<string>();
        public RenderCheckResult Check;
        public JObj ToJson() => new JObj
        {
            { "kind", Kind }, { "console_tag", ConsoleTag }, { "design", DesignId }, { "design_name", DesignName }, { "revert_to", RevertTo }, { "compiled", CompiledManifest },
            { "render_check_sha256", RenderCheckSha256 }, { "home_package_manifest_sha256", PackManifestSha256 },
            { "before", new JObj { { "current", CurrentBefore }, { "known_good", KnownGoodBefore } } }, { "after", new JObj { { "current", CurrentAfter }, { "known_good", KnownGoodAfter } } },
            { "evidence", Protective == null ? new List<object>() : new List<object> { Protective.ToJson() } },
            { "changes", Changes.Select(c => (object)new JObj { { "op", c.Op }, { "path", c.Path }, { "new_sha256", c.NewSha256 }, { "bytes", c.Bytes }, { "old", c.OldState } }).ToList() },
            { "new_bytes", NewBytes }, { "free_bytes", FreeBytes }, { "notes", Notes }, { "left_out", LeftOut }, { "refusal", Refusal }, { "digest", Digest }, { "nonce", Nonce },
            { "expires_utc", ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) },
        };
    }

    public static class DesignApplyEngine
    {
        public const string Root = "ccs/data/home-design", Current = Root + "/current", KnownGood = Root + "/known-good", JournalPath = Root + "/journal.json";
        public const string JournalSchema = "ccs-home-design-journal/1";
        public static string Folder(string id) => Root + "/d/" + id;
        static readonly Regex Id = new Regex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant);
        static string Sha(byte[] b) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(b)); }

        /// <summary>the console's designs, pointers, installed HOME package and free space, as a verified backup holds them (reads only)</summary>
        /// <summary>the room a design apply needs (the shared storage accounting): the new design's files beside the ones in use, against the
        /// data storage's free blocks outside the reserve as the session's backup recorded them; the older designs it removes are freed only
        /// after the switch, so they lower the final figure, never the peak</summary>
        public static JObj Room(DesignConsoleState st, IEnumerable<PlannedFileChange> changes, string profile = StorageSpec.NesModel)
        {
            var list = changes.ToList();
            var room = Capacity.Input(new Dictionary<string, object> { ["source"] = "measured", ["free_bytes"] = st.FreeBytes, ["reserved_bytes"] = st.ReservedBytes, ["block_bytes"] = st.BlockBytes }, list, profile);
            room["removed_after"] = list.Where(c => c.Op == "del").Select(c => (object)new Dictionary<string, object> { ["label"] = c.Path, ["allocated_bytes"] = StorageSpec.Rounded(c.OldBytes, st.BlockBytes) }).ToArray();
            return StorageSpec.Account(room);
        }

        public static DesignConsoleState ReadState(string backup)
        {
            var st = new DesignConsoleState();
            var m = History.Peek(backup);
            var dev = (m?.O("layout")?.A("partitions") ?? new List<object>()).OfType<Dictionary<string, object>>().FirstOrDefault(x => x.S("label") == "data" || x.S("label") == "rootfs_data")?.S("device");
            using (var z = ZipReader.Open(backup, BackupFormat.Allowed))
            {
                var e = dev == null ? null : z.Find("restore/" + dev + ".img");
                if (e == null || e.Method != 0) throw new InvalidDataException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_has_no_data_storage"));
                var fs = new Ext4Reader(z.StoredWindow(e));
                st.FreeBytes = fs.FreeBlocks * fs.BlockSize; st.ReservedBytes = fs.ReservedBlocks * fs.BlockSize; st.BlockBytes = fs.BlockSize;
                byte[] Read(string p, long max) { var ino = fs.Lookup("/" + p); return ino != null && fs.IsRegular(ino.Value) && fs.FileSize(fs.Inode(ino.Value)) <= max ? fs.ReadAll(ino.Value, max) : null; }
                string Pointer(string p, out string raw) { var b = Read(p, 200); raw = b == null ? "absent" : Sha(b); if (b == null) return null; var t = Encoding.ASCII.GetString(b).Trim(); return t == "none" || Id.IsMatch(t) ? t : "unreadable"; }
                st.Current = Pointer(Current, out st.CurrentRaw); st.KnownGood = Pointer(KnownGood, out st.KnownGoodRaw);
                var jb = Read(JournalPath, 100000); if (jb != null) st.JournalSha256 = Sha(jb);
                foreach (var en in fs.List().Where(x => x.Type == 'f' && x.Path.StartsWith("/" + Root + "/d/", StringComparison.Ordinal)))
                {
                    var rel = en.Path.Substring(1); var b = Read(rel, FilesEngine.MaxFileBytes); if (b == null) continue; st.Files[rel] = Sha(b);
                    var id = rel.Substring((Root + "/d/").Length).Split('/')[0]; if (Id.IsMatch(id)) st.Designs.Add(id);
                }
                foreach (var id in st.Designs)
                {
                    if (!st.Files.TryGetValue(Folder(id) + "/design.json", out var js) || js != id) continue;
                    try
                    {
                        var doc = StrictJson.ParseObject(Read(Folder(id) + "/design.json", 2000000), new JsonLimits { MaxBytes = 2000000, MaxDepth = 16, MaxValues = 400000, MaxString = 4000 }, "design");
                        bool ok = (doc["files"] as List<object> ?? new List<object>()).OfType<JObj>().All(f => st.Files.TryGetValue(Folder(id) + "/" + (f["name"] as string), out var s) && s == f["sha256"] as string);
                        if (ok) st.Intact.Add(id);
                    }
                    catch (ComposeException) { }
                }
                var pc = Read("ccs/pkg/current", 200);
                if (pc != null) { st.PackCopy = Encoding.ASCII.GetString(pc).Trim(); var mb = Regex.IsMatch(st.PackCopy, "^[0-9a-f]{16}\\.[0-9a-f]{8}$") ? Read("ccs/pkg/" + st.PackCopy + "/home/manifest.json", 32000000) : null; if (mb != null) st.PackManifestSha256 = Sha(mb); }
            }
            return st;
        }

        /// <summary>the HOME package the console runs, as files on this PC: packDir (checked file by file against the console's own
        /// home/manifest.json) or, when null, copied out of the backup into outDir</summary>
        public static string HomePackage(string backup, DesignConsoleState st, string packDir, string outDir)
        {
            if (st.PackManifestSha256 == null) throw new InvalidDataException(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.classic_cart_studio_s_home_is"));
            if (packDir != null)
            {
                var mp = Path.Combine(packDir, "manifest.json");
                if (!File.Exists(mp) || Sha(File.ReadAllBytes(mp)) != st.PackManifestSha256) throw new InvalidDataException(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.home_package_on_this_computer_is"));
                foreach (var f in (Json.Parse(File.ReadAllText(mp, Encoding.UTF8)).A("files") ?? new List<object>()).OfType<Dictionary<string, object>>())
                {
                    var p = Path.Combine(packDir, (f.S("path") ?? "").Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(p) || new FileInfo(p).Length != f.L("size") || Sha(File.ReadAllBytes(p)) != f.S("sha256")) throw new InvalidDataException(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.home_package_on_this_computer_differs", "path", f.S("path")));
                }
                return packDir;
            }
            var m = History.Peek(backup);
            var dev = (m?.O("layout")?.A("partitions") ?? new List<object>()).OfType<Dictionary<string, object>>().First(x => x.S("label") == "data" || x.S("label") == "rootfs_data").S("device");
            using (var z = ZipReader.Open(backup, BackupFormat.Allowed))
            {
                var fs = new Ext4Reader(z.StoredWindow(z.Find("restore/" + dev + ".img")));
                var home = "/ccs/pkg/" + st.PackCopy + "/home/";
                foreach (var en in fs.List().Where(x => x.Type == 'f' && x.Path.StartsWith(home, StringComparison.Ordinal)))
                {
                    var rel = en.Path.Substring(home.Length); if (!FilesEngine.PathOk(rel)) continue;
                    var dst = Path.Combine(outDir, rel.Replace('/', Path.DirectorySeparatorChar)); Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    using (var o = new FileStream(dst, FileMode.CreateNew, FileAccess.Write)) fs.ReadFile(fs.Lookup(en.Path).Value, o, 64L * 1000 * 1000);
                }
            }
            return HomePackage(backup, st, outDir, null);
        }

        static (DesignApplyPlan, string) Begin(RecoveryConsole con, EngineContext ctx, string kind, out DesignConsoleState st, out string backup)
        {
            st = null; backup = null;
            if (con.Profile != SessionProfile.Files) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_file"));
            var id = con.Identify();
            var mw = ConsoleModels.RefusalFor(id, "addons") ?? ConsoleData.Refusal(id); if (mw != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", mw));
            var p = new DesignApplyPlan { Kind = kind, Hwid = id.Hwid, ConsoleTag = id.ShortTag, Session = con.SessionId, Simulated = con.Simulated, Profile = id.Model?.Id ?? StorageSpec.NesModel };
            ctx.Say("protect", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backing_up_the_console_as_it"));
            var prot = CaptureEngine.Run(con, ctx);
            if (!prot.Ok || prot.Verification == null || !prot.Verification.Ok || !ConsoleIdentity.SameConsole(prot.Verification.Hwid, id.Hwid) || !prot.Verification.RestoreReady)
                return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_of_the_console_as_it", "problem", prot.Problem ?? prot.State));
            p.Protective = BoundArchive.From(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.backup_made_just_now_before_changing"), prot.PrimaryPath, prot.Verification, con.SessionId);
            backup = prot.PrimaryPath;
            try { st = ReadState(backup); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is Ext4Exception) { return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.console_s_home_designs_could_not", "error", ex.Message)); }
            if (st.Current == "unreadable" || st.KnownGood == "unreadable") p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.design_pointer_on_the_console_was"));
            p.CurrentBefore = st.Current ?? "none"; p.KnownGoodBefore = st.KnownGood ?? "none"; p.FreeBytes = st.FreeBytes;
            return (p, null);
        }

        static void Pointer(RecoveryConsole con, DesignApplyPlan p, string path, string value)
        {
            var b = Encoding.ASCII.GetBytes(value + "\n"); var (state, n) = con.FileStat("compose", path);
            if (state == Sha(b)) return;
            if (state == "folder" || state == "link" || state == "special") throw new InvalidDataException(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.is_a_on_the_console", "path", path, "state", state));
            p.Changes.Add(new PlannedFileChange { Op = "put", Path = path, Data = b, Bytes = b.Length, NewSha256 = Sha(b), OldState = state, OldBytes = n });
        }
        static void Journal(DesignApplyPlan p, string step, string old)
        {
            var j = new JObj { { "schema", JournalSchema }, { "operation", p.Kind == "design-revert" ? "revert" : "apply" }, { "step", step }, { "design", p.DesignId }, { "revert_to", p.RevertTo },
                               { "before", new JObj { { "current", p.CurrentBefore }, { "known_good", p.KnownGoodBefore } } }, { "after", new JObj { { "current", p.CurrentAfter }, { "known_good", p.KnownGoodAfter } } },
                               { "nonce", p.Nonce } };
            var b = Json.Bytes(j); p.Changes.Add(new PlannedFileChange { Op = "put", Path = JournalPath, Data = b, Bytes = b.Length, NewSha256 = Sha(b), OldState = old });
        }
        static void Finish(DesignApplyPlan p) { p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow; p.Digest = DigestOf(p); }

        /// <summary>why the console's HOME package cannot show this compiled design (null: it can). A design that moves the HOME's controls
        /// (compiled Schema2) needs a HOME package whose pack.json lists that schema under "design_schemas" (written by the package builder of
        /// this version): an earlier CCS HOME would set the design aside at every start.</summary>
        public static string PackageRefuses(string packDir, CompiledDesign design)
        {
            if (design.SchemaName == CompiledDesign.Schema) return null;
            Dictionary<string, object> pk; try { pk = Json.Parse(File.ReadAllText(Path.Combine(packDir, "pack.json"), Encoding.UTF8)); } catch (Exception ex) when (ex is IOException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException) { pk = null; }
            var schemas = (pk?.A("design_schemas") ?? new List<object>()).OfType<string>();
            return schemas.Contains(design.SchemaName) ? null : global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.ccs_home_on_this_console_is");
        }

        /// <summary>applying one compiled design. renderer: the native HOME (HomeRenderers.Find); packDir: the console's HOME package on this
        /// PC (checked against the console's own), or null to take it from the backup made in this plan</summary>
        public static (DesignApplyPlan plan, string why) PlanApply(RecoveryConsole con, EngineContext ctx, CompiledDesign design, IHomeRenderer renderer, string packDir = null)
        {
            if (design == null) return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.no_design_was_chosen"));
            if (renderer == null) return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.console_home_renderer_is_not_available"));
            foreach (var f in design.Manifest) if (!design.Files.TryGetValue(f.Name, out var fb) || Sha(fb) != f.Sha256 || fb.LongLength != f.Bytes) return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.compiled_design_changed_after_it_was", "name", f.Name));
            if (Sha(design.DesignJson) != design.Id) return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.compiled_design_s_id_does_not"));
            var (p, why) = Begin(con, ctx, "design-apply", out var st, out var backup); if (p == null) return (null, why);
            p.DesignId = design.Id; p.DesignName = design.Name; p.CompiledManifest = design.ManifestJson(); p.LeftOut.AddRange(design.LeftOut); p.Notes.AddRange(design.NotShown.Select(x => global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.not_shown_on_the_console", "value", x)));
            // the render check: this design with the console's own HOME package, on the native renderer, before anything is admitted
            var work = Path.Combine(Path.GetTempPath(), "ccs-design-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(work);
                string pack; try { pack = HomePackage(backup, st, packDir, packDir == null ? Path.Combine(work, "home") : null); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is Ext4Exception) { return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.so_the_design_cannot_be_checked", "message", ex.Message.Substring(0, 1).ToUpperInvariant(), "message_2", ex.Message.Substring(1))); }
                var unsupported = PackageRefuses(pack, design); if (unsupported != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.nothing_was_changed", "unsupported", unsupported));
                var dd = Path.Combine(work, "design"); design.WriteTo(dd);
                ctx.Say("check", global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.drawing_every_home_screen_with_the"));
                var check = renderer.Check(pack, dd, new RenderCheckOptions { WorkDir = Path.Combine(work, "check"), Frames = false });
                p.Check = check; p.RenderCheckSha256 = check.ReportSha256; p.PackManifestSha256 = st.PackManifestSha256;
                if (!check.Ok || check.DesignId != design.Id) return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.design_did_not_pass_the_check", "problems", (check.Problems.Count > 3 ? "yes" : "no"), "list", string.Join("; ", check.Problems.Take(3)), "count", (check.Problems.Count > 3) ? (object)((check.Problems.Count - 3).ToString()) : null));
            }
            finally { try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            // the changes, each bound to what is on the console now
            var known = st.Current != null && st.Current != "none" && st.Current != design.Id && st.Intact.Contains(st.Current) ? st.Current : st.KnownGood ?? "none";
            if (known != "none" && !st.Intact.Contains(known)) known = "none";
            p.CurrentAfter = design.Id; p.KnownGoodAfter = known; p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray());
            try
            {
                foreach (var f in design.Manifest)
                {
                    var path = Folder(design.Id) + "/" + f.Name; var (state, n) = con.FileStat("compose", path);
                    if (state == f.Sha256) continue;
                    if (state == "folder" || state == "link" || state == "special") return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.is_a_on_the_console_nothing", "path", path, "state", state));
                    var b = design.Files[f.Name]; p.Changes.Add(new PlannedFileChange { Op = "put", Path = path, Data = b, Bytes = b.LongLength, NewSha256 = f.Sha256, OldState = state, OldBytes = n }); p.NewBytes += b.LongLength;
                }
                var (js, _) = con.FileStat("compose", JournalPath); Journal(p, "commit", js);
                Pointer(con, p, KnownGood, known); Pointer(con, p, Current, design.Id);
                Journal(p, "committed", p.Changes.Last(c => c.Path == JournalPath).NewSha256);
                foreach (var kv in st.Files.Where(kv => { var id = kv.Key.Substring((Root + "/d/").Length).Split('/')[0]; return id != design.Id && id != known; }).OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    var (now, n) = con.FileStat("compose", kv.Key); if (now != kv.Value) continue;   // changed since the backup: kept
                    p.Changes.Add(new PlannedFileChange { Op = "del", Path = kv.Key, NewSha256 = null, OldState = now, OldBytes = n });
                }
            }
            catch (InvalidDataException ex) { return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.nothing_was_changed_2", "error", ex.Message)); }
            var acct = Room(st, p.Changes, p.Profile);
            if (!(bool)acct["write_ok"]) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_2", "why", Capacity.Why(acct, out _, out _)));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.only_the_home_s_appearance_changes"));
            if (known != "none") p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.if_the_new_design_cannot_be")); else p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.if_the_new_design_cannot_be_shown_at"));
            Finish(p); return (p, null);
        }

        /// <summary>Revert Design: to = "previous" (the known-good design) or "defaults" (the themes as they come); appearance only</summary>
        public static (DesignApplyPlan plan, string why) PlanRevert(RecoveryConsole con, EngineContext ctx, string to)
        {
            if (to != "previous" && to != "defaults") return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.unknown_choice"));
            var (p, why) = Begin(con, ctx, "design-revert", out var st, out _); if (p == null) return (null, why);
            p.RevertTo = to;
            var target = to == "defaults" ? "none" : st.KnownGood;
            if (to == "previous" && (target == null || target == "none")) return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.there_is_no_earlier_design_on"));
            if (to == "previous" && !st.Intact.Contains(target)) return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.earlier_design_on_this_console_is"));
            if ((st.Current ?? "none") == target) { p.Refusal = global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.console_already_shows_that_design", "target", (target == "none" ? "yes" : "no")); p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); Finish(p); return (p, null); }
            p.DesignId = target; p.CurrentAfter = target; p.KnownGoodAfter = st.KnownGood ?? "none"; p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray());
            try
            {
                var (js, _) = con.FileStat("compose", JournalPath); Journal(p, "commit", js);
                Pointer(con, p, Current, target);
                Journal(p, "committed", p.Changes.Last(c => c.Path == JournalPath).NewSha256);
            }
            catch (InvalidDataException ex) { return (null, global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.nothing_was_changed_2", "error", ex.Message)); }
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.only_the_home_s_appearance_changes"));
            Finish(p); return (p, null);
        }

        static string DigestOf(DesignApplyPlan p)
        {
            var sb = new StringBuilder("ccs-home-design-plan/1\n").Append(p.Kind).Append('\n').Append(ConsoleIdentity.NormalizeHwid(p.Hwid)).Append('\n').Append(p.Session).Append('\n')
                .Append(p.Protective?.DigestLine()).Append('\n').Append(p.DesignId).Append('\n').Append(p.RenderCheckSha256).Append('\n').Append(p.PackManifestSha256).Append('\n')
                .Append(p.CurrentBefore).Append('>').Append(p.CurrentAfter).Append(' ').Append(p.KnownGoodBefore).Append('>').Append(p.KnownGoodAfter).Append('\n');
            foreach (var c in p.Changes) sb.Append(c.Op).Append(' ').Append(c.Path).Append(' ').Append(c.NewSha256 ?? "-").Append(' ').Append(c.Bytes.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(c.OldState).Append('\n');
            sb.Append(p.Nonce);
            using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        public static FileOutcome Execute(RecoveryConsole con, DesignApplyPlan plan, string digest, string nonce, EngineContext ctx)
        {
            var o = new FileOutcome();
            FileOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null || plan.Refusal != null) return Refuse(plan?.Refusal ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_does_not_match_the_reviewed"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_is_more_than_10_minutes"));
            if (con.SessionId != plan.Session || plan.Protective?.Session != plan.Session) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_was_connected_again_after_the"));
            if (!ConsoleIdentity.SameConsole(con.Identify().Hwid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.different_console_is_connected_now_nothing"));
            using (var hold = Evidence.Hold.Open(plan.Protective.Path))
            {
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.backup_made_for_this_change_cannot", "problem", hold.Problem));
                var pw = Evidence.Recheck(plan.Protective, plan.Hwid, con.Simulated, con.SessionId, ctx.Cancelled); if (pw != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", pw));
                Record rec;
                try { rec = Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), plan.Kind, new JObj { { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", con.Simulated } }); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.change_s_record_could_not_be", "error", ex.Message)); }
                plan.Nonce = null; o.RecordFile = rec.File; var log = new List<object>(); bool committed = false;
                var auth = new WriteAuthority(plan.Digest, plan.Hwid, plan.Changes.Select(c => c.Op + ":" + c.Path).Distinct().ToArray(), () => con.Simulated || Gate.ComposerWrites, Gate.ComposerText);
                rec.State("writing"); con.Card("writing");
                foreach (var c in plan.Changes)
                {
                    if (ctx.Cancelled()) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.canceled_between_files")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.canceled_the_home_looks_as_it", "committed", (committed ? "yes" : "no")); return o; }
                    ctx.Say("design", global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.removing", "form", (c.Op == "put" ? "yes" : "no"), "path", c.Path));
                    WriteResult r;
                    try { r = con.FileStep(c.Op, "compose", c.Path, c.NewSha256, c.OldState, c.Op == "put" ? c.Data : null, auth); }
                    catch (GateClosedException ex) { rec.State("refused", ex.Message); o.State = "refused"; o.Problem = ex.Message; return o; }
                    log.Add(new JObj { { "op", c.Op }, { "path", c.Path }, { "state", r.Ok ? (c.Op == "del" ? "removed" : "written-and-read-back") : "failed" }, { "detail", r.Line ?? r.Problem }, { "at", Record.Now() } }); rec.Set("changes", log).Save();
                    if (!r.Ok)
                    {
                        rec.State("stopped", r.Problem); con.Card("stopped"); o.State = "stopped";
                        o.Problem = global::CcsBackup.L10n.Msg.T("workbench.design_apply_engine.stopped_at_nothing_more_was_changed", "form", (committed ? "yes" + "_" + (plan.KnownGoodAfter == "none" ? "yes" : "no") : "no"), "path", c.Path, "problem", global::CcsBackup.L10n.Msg.Reason(r.Problem));
                        return o;
                    }
                    if (c.Path == Current) committed = true;
                    o.Done.Add(c.Path);
                }
                rec.State("changed"); con.Card("done"); o.State = "changed"; return o;
            }
        }
    }
}
