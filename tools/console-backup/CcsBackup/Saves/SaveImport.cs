// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Putting a battery save into a save folder: the Backup Browser's import and Expert's save drop use
// this one set of rules.
//   - a save is never replaced silently: a different save already there needs the person's choice, and a save there that is NEWER than
//     the incoming one (or whose age cannot be told) needs the explicit "replace-newer" choice; the default is always to keep it;
//   - every save replaced is kept first, exactly, write-once, in replaced-<time>-<id>/ beside it with its name, its date and a record
//     (replaced.json, ccs-replaced-save/1), read back before anything is replaced; ListReplaced finds them again and Recover turns one
//     back into an incoming save (imported by these same rules, so the save it replaces is kept in turn);
//   - a battery save of a different size is never put over another (it belongs to another game file or format), a saved state is never
//     taken for a battery save, and a conversion that is a comparison copy (not confirmed by play) is never imported;
//   - the save folder is read again just before the change: if it changed since the plan, nothing is written.
// Decide is the rule itself (no files): a store other than a PC folder applies the same decision.
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsBackup.Saves
{
    public sealed class SaveFile
    {
        public string Name; public byte[] Bytes; public DateTime? ModifiedUtc; public string Origin;
    }

    public sealed class ImportPlan
    {
        public string Folder, Name, Target;
        /// <summary>add | same | older-here | newer-here | undated | refused</summary>
        public string Status, Code, Text;
        public SaveFile Incoming; public string IncomingSha256;
        public bool CurrentExists; public string CurrentSha256; public long CurrentBytes = -1; public DateTime? CurrentModifiedUtc;
        /// <summary>the choices that change something here (keep is always possible)</summary>
        public IReadOnlyList<string> Choices = new string[0];
        public JObj ToJson() => new JObj
        {
            { "name", Name }, { "status", Status }, { "code", Code }, { "text", Text }, { "choices", Choices.ToList() },
            { "incoming", new JObj { { "bytes", Incoming?.Bytes?.LongLength ?? -1 }, { "sha256", IncomingSha256 }, { "modified_utc", SaveSource.Iso(Incoming?.ModifiedUtc) }, { "origin", Incoming?.Origin } } },
            { "current", CurrentExists ? new JObj { { "bytes", CurrentBytes }, { "sha256", CurrentSha256 }, { "modified_utc", SaveSource.Iso(CurrentModifiedUtc) } } : null },
        };
    }

    public sealed class ImportOutcome
    {
        public bool Ok, Changed; public string State, Text, KeptPath, RecordPath, WrittenSha256;
    }

    public sealed class ReplacedSave
    {
        public string Folder, Name, KeptPath, RecordPath, Sha256, ReplacedBySha256, Choice, IncomingOrigin;
        public long Bytes; public DateTime? OriginalModifiedUtc; public DateTime? ReplacedUtc; public bool Intact;
    }

    public static class SaveImport
    {
        public const string Keep = "keep", Add = "add", Replace = "replace", ReplaceNewer = "replace-newer";
        public const string RecordSchema = "ccs-replaced-save/1", RecordName = "replaced.json";
        static readonly Regex NameRe = new Regex("^[A-Za-z0-9][A-Za-z0-9._-]{0,119}$"), KeptRe = new Regex("^replaced-[0-9]{8}-[0-9]{6}-[0-9a-f]{8}$");
        static readonly byte[] StateMagic = Encoding.ASCII.GetBytes("CCSSTATE");
        const long MaxSave = 1 << 20;

        static string Sha(byte[] b) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(b)); }
        static bool IsBattery(string name) => name.EndsWith(".sav", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".sram", StringComparison.OrdinalIgnoreCase);

        /// <summary>the rule: what importing incoming over current (null: nothing there) would be. Returns status, code and a plain text.</summary>
        public static (string status, string code, string text) Decide(byte[] current, DateTime? currentModifiedUtc, SaveFile incoming, SaveConversion conversion = null)
        {
            if (incoming?.Bytes == null || incoming.Name == null || !NameRe.IsMatch(incoming.Name) || incoming.Name.Contains(".."))
                return ("refused", "damaged", global::CcsBackup.L10n.Msg.T("workbench.save_import.save_to_import_has_no_usable"));
            if (incoming.Bytes.LongLength > MaxSave) return ("refused", "too-large", global::CcsBackup.L10n.Msg.T("workbench.save_import.file_is_larger_than_any_battery"));
            if (StockSave.IsSuspendPointPath(incoming.Name)) return ("refused", "not-a-battery-save", global::CcsBackup.L10n.Msg.T("workbench.save_import.suspend_points_and_saved_states_are"));
            if (conversion != null)
            {
                if (!conversion.Ok) return ("refused", "not-converted", global::CcsBackup.L10n.Msg.T("workbench.save_import.save_was_not_converted_so_there"));
                if (conversion.Trial) return ("refused", "trial", L10n.Msg.T("workbench.saves.import_refused_comparison"));
                if (!conversion.Importable) return ("refused", "not-importable", global::CcsBackup.L10n.Msg.T("workbench.save_import.this_conversion_cannot_be_imported_nothing"));
                if (!conversion.Output.SequenceEqual(incoming.Bytes)) return ("refused", "not-the-conversion", global::CcsBackup.L10n.Msg.T("workbench.save_import.file_to_import_is_not_the"));
            }
            if (IsBattery(incoming.Name) && incoming.Bytes.Length >= StateMagic.Length && incoming.Bytes.Take(StateMagic.Length).SequenceEqual(StateMagic))
                return ("refused", "state-as-battery", global::CcsBackup.L10n.Msg.T("workbench.save_import.this_is_a_saved_state_not"));
            if (current == null) return ("add", "add", global::CcsBackup.L10n.Msg.T("workbench.save_import.there_is_no_save_here_yet"));
            if (current.SequenceEqual(incoming.Bytes)) return ("same", "same", global::CcsBackup.L10n.Msg.T("workbench.save_import.same_save_is_already_here_nothing"));
            if (IsBattery(incoming.Name) && current.LongLength != incoming.Bytes.LongLength)
                return ("refused", "different-size", global::CcsBackup.L10n.Msg.T("workbench.save_import.save_here_has_a_different_size"));
            if (currentModifiedUtc == null || incoming.ModifiedUtc == null)
                return ("undated", "undated", global::CcsBackup.L10n.Msg.T("workbench.save_import.different_save_is_already_here_and"));
            var c = SaveSource.Utc(currentModifiedUtc.Value); var i = SaveSource.Utc(incoming.ModifiedUtc.Value);
            if (c > i) return ("newer-here", "newer-here", global::CcsBackup.L10n.Msg.T("workbench.save_import.save_here_is_newer_than_the", "iso", SaveSource.Iso(c), "iso_2", SaveSource.Iso(i)));
            if (c < i) return ("older-here", "older-here", global::CcsBackup.L10n.Msg.T("workbench.save_import.different_older_save_is_here_it", "iso", SaveSource.Iso(c)));
            return ("undated", "same-time", global::CcsBackup.L10n.Msg.T("workbench.save_import.different_save_with_the_same_date"));
        }

        static (bool exists, byte[] bytes, DateTime? mtime) ReadCurrent(string target)
        {
            if (Directory.Exists(target)) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.save_import.folder_has_the_save_s_name"));
            if (!File.Exists(target)) return (false, null, null);
            var fi = new FileInfo(target);
            if (fi.Length > MaxSave) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.save_import.save_here_is_larger_than_any"));
            return (true, File.ReadAllBytes(target), fi.LastWriteTimeUtc);
        }

        public static ImportPlan Plan(string folder, SaveFile incoming, SaveConversion conversion = null)
        {
            var p = new ImportPlan { Folder = folder, Name = incoming?.Name, Incoming = incoming, IncomingSha256 = incoming?.Bytes == null ? null : Sha(incoming.Bytes) };
            (bool exists, byte[] bytes, DateTime? mtime) cur = (false, null, null);
            if (folder != null && incoming?.Name != null && NameRe.IsMatch(incoming.Name))
            {
                p.Target = Path.Combine(folder, incoming.Name);
                try { cur = ReadCurrent(p.Target); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { p.Status = "refused"; p.Code = "unreadable"; p.Text = global::CcsBackup.L10n.Msg.T("workbench.save_import.save_here_could_not_be_read", "error", ex.Message); return p; }
            }
            p.CurrentExists = cur.exists;
            if (cur.exists) { p.CurrentSha256 = Sha(cur.bytes); p.CurrentBytes = cur.bytes.LongLength; p.CurrentModifiedUtc = cur.mtime; }
            var (st, code, text) = Decide(cur.bytes, cur.mtime, incoming, conversion);
            if (folder == null && st != "refused") { st = "refused"; code = "damaged"; text = global::CcsBackup.L10n.Msg.T("workbench.save_import.no_save_folder_was_given_nothing"); }
            p.Status = st; p.Code = code; p.Text = text;
            p.Choices = st == "add" ? new[] { Add } : st == "older-here" ? new[] { Replace, ReplaceNewer } : st == "newer-here" || st == "undated" ? new[] { ReplaceNewer } : new string[0];
            return p;
        }

        static ImportOutcome Out(string state, string text, bool ok = false, bool changed = false) => new ImportOutcome { State = state, Text = text, Ok = ok, Changed = changed };

        /// <summary>carries out a plan with the person's choice (null: the default, which adds to an empty place and otherwise keeps)</summary>
        public static ImportOutcome Apply(ImportPlan plan, string choice = null)
        {
            if (plan == null || plan.Status == "refused" || plan.Target == null) return Out("refused", plan?.Text ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3"));
            if (plan.Status == "same") return Out("same", plan.Text, true);
            choice = choice ?? (plan.Status == "add" ? Add : Keep);
            if (choice == Keep) return Out("kept", plan.Status == "add" ? global::CcsBackup.L10n.Msg.T("workbench.save_import.nothing_was_imported") : global::CcsBackup.L10n.Msg.T("workbench.save_import.save_here_was_kept_nothing_was"), true);
            if (!plan.Choices.Contains(choice))
                return Out("refused", plan.Status == "newer-here" || plan.Status == "undated" ? global::CcsBackup.L10n.Msg.T("workbench.save_import.save_here_may_be_newer_than") : global::CcsBackup.L10n.Msg.T("workbench.save_import.that_choice_does_not_apply_to"));
            // the folder read again: it must be exactly as planned
            (bool exists, byte[] bytes, DateTime? mtime) now;
            try { now = ReadCurrent(plan.Target); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Out("refused", global::CcsBackup.L10n.Msg.T("workbench.save_import.save_here_could_not_be_read_again_nothing", "error", ex.Message)); }
            if (now.exists != plan.CurrentExists || (now.exists && Sha(now.bytes) != plan.CurrentSha256)) return Out("refused", global::CcsBackup.L10n.Msg.T("workbench.save_import.save_here_changed_since_this_import"));
            var data = plan.Incoming.Bytes; string keptPath = null, recordPath = null;
            if (now.exists)
            {
                try { (keptPath, recordPath) = KeepFirst(plan, now.bytes, now.mtime, choice); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Out("refused", global::CcsBackup.L10n.Msg.T("workbench.save_import.save_here_could_not_be_kept", "error", ex.Message)); }
            }
            try
            {
                if (now.exists) Durable.WriteAtomic(plan.Target, data);   // the old save or the new one, never a part
                else
                {
                    var tmp = Path.Combine(plan.Folder, "." + plan.Name + ".import-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    using (var f = Durable.CreateNew(tmp)) { f.Write(data, 0, data.Length); Durable.Flush(f); }
                    try { Durable.Publish(tmp, plan.Target); } catch { try { File.Delete(tmp); } catch { } throw; }
                }
                if (plan.Incoming.ModifiedUtc.HasValue) File.SetLastWriteTimeUtc(plan.Target, SaveSource.Utc(plan.Incoming.ModifiedUtc.Value));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new ImportOutcome { State = "failed", KeptPath = keptPath, RecordPath = recordPath, Text = global::CcsBackup.L10n.Msg.T("workbench.save_import.imported_save_could_not_be_written", "kept_path", (keptPath != null ? "yes" : "no"), "error", ex.Message, "file", (keptPath != null) ? (object)(Path.GetFileName(Path.GetDirectoryName(keptPath))) : null) };
            }
            var back = File.ReadAllBytes(plan.Target);
            if (!back.SequenceEqual(data)) return new ImportOutcome { State = "check-failed", KeptPath = keptPath, RecordPath = recordPath, Changed = true, Text = global::CcsBackup.L10n.Msg.T("workbench.save_import.imported_save_did_not_read_back", "kept_path", (keptPath != null ? "yes" : "no"), "file", (keptPath != null) ? (object)(Path.GetFileName(Path.GetDirectoryName(keptPath))) : null) };
            return new ImportOutcome
            {
                Ok = true, Changed = true, State = now.exists ? "replaced" : "added", KeptPath = keptPath, RecordPath = recordPath, WrittenSha256 = Sha(back),
                Text = now.exists ? global::CcsBackup.L10n.Msg.T("workbench.save_import.imported_the_save_that_was_here", "file", Path.GetFileName(Path.GetDirectoryName(keptPath))) : global::CcsBackup.L10n.Msg.T("workbench.save_import.imported"),
            };
        }

        /// <summary>the save being replaced, copied write-once beside it with its record, both read back</summary>
        static (string kept, string record) KeepFirst(ImportPlan plan, byte[] bytes, DateTime? mtime, string choice)
        {
            string dir = null;
            for (int i = 0; i < 20 && dir == null; i++)
            {
                var d = Path.Combine(plan.Folder, "replaced-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                if (!Directory.Exists(d) && !File.Exists(d)) { Directory.CreateDirectory(d); dir = d; }
            }
            if (dir == null) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.save_import.no_free_place_to_keep_the"));
            var kept = Path.Combine(dir, plan.Name);
            using (var f = Durable.CreateNew(kept)) { f.Write(bytes, 0, bytes.Length); Durable.Flush(f); }
            if (!File.ReadAllBytes(kept).SequenceEqual(bytes)) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.save_import.kept_copy_did_not_read_back"));
            if (mtime.HasValue) File.SetLastWriteTimeUtc(kept, mtime.Value);
            var rec = new JObj
            {
                { "schema", RecordSchema }, { "name", plan.Name }, { "replaced_utc", SaveSource.Iso(DateTime.UtcNow) }, { "choice", choice },
                { "original", new JObj { { "bytes", bytes.LongLength }, { "sha256", Sha(bytes) }, { "modified_utc", SaveSource.Iso(mtime) } } },
                { "replaced_by", new JObj { { "bytes", plan.Incoming.Bytes.LongLength }, { "sha256", plan.IncomingSha256 }, { "modified_utc", SaveSource.Iso(plan.Incoming.ModifiedUtc) }, { "origin", plan.Incoming.Origin } } },
                { "note", global::CcsBackup.L10n.Msg.T("workbench.save_import.save_that_was_here_before_an") },
            };
            var rp = Path.Combine(dir, RecordName); var rb = Json.Bytes(rec);
            using (var f = Durable.CreateNew(rp)) { f.Write(rb, 0, rb.Length); Durable.Flush(f); }
            return (kept, rp);
        }

        /// <summary>every save kept by an import in this folder, newest first; Intact: the kept bytes still match their record</summary>
        public static List<ReplacedSave> ListReplaced(string folder)
        {
            var list = new List<ReplacedSave>();
            if (folder == null || !Directory.Exists(folder)) return list;
            foreach (var d in Directory.GetDirectories(folder).Where(x => KeptRe.IsMatch(Path.GetFileName(x))))
            {
                var rp = Path.Combine(d, RecordName);
                if (!File.Exists(rp) || new FileInfo(rp).Length > 65536) continue;   // a restore's own replaced- folder has no such record
                Dictionary<string, object> r;
                try { r = Json.Parse(File.ReadAllText(rp, Encoding.UTF8)); } catch (FormatException) { continue; }
                if (r.S("schema") != RecordSchema || r.S("name") == null || !NameRe.IsMatch(r.S("name"))) continue;
                var o = r.O("original"); var by = r.O("replaced_by");
                var s = new ReplacedSave
                {
                    Folder = d, Name = r.S("name"), KeptPath = Path.Combine(d, r.S("name")), RecordPath = rp, Sha256 = o?.S("sha256"), Bytes = o?.L("bytes") ?? -1,
                    OriginalModifiedUtc = Time(o?.S("modified_utc")), ReplacedUtc = Time(r.S("replaced_utc")), ReplacedBySha256 = by?.S("sha256"), Choice = r.S("choice"), IncomingOrigin = by?.S("origin"),
                };
                s.Intact = File.Exists(s.KeptPath) && new FileInfo(s.KeptPath).Length == s.Bytes && Sha(File.ReadAllBytes(s.KeptPath)) == s.Sha256;
                list.Add(s);
            }
            return list.OrderByDescending(x => x.ReplacedUtc ?? DateTime.MinValue).ToList();
        }

        static DateTime? Time(string iso) => DateTime.TryParseExact(iso ?? "", "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : (DateTime?)null;

        /// <summary>a kept save as an incoming save, with its own name and date, to import back by the same rules</summary>
        public static SaveFile Recover(ReplacedSave r)
        {
            if (r == null || !r.Intact) return null;
            return new SaveFile { Name = r.Name, Bytes = File.ReadAllBytes(r.KeptPath), ModifiedUtc = r.OriginalModifiedUtc, Origin = global::CcsBackup.L10n.Msg.T("workbench.save_import.save_kept_on", "iso", SaveSource.Iso(r.ReplacedUtc)) };
        }
    }
}
