// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Friendly console names: what CCS Console Workbench calls each console it has identified ("NES Classic (1)", "SNES Classic (2)", or a name
// the person gave it). A name is only a label on this PC: it never identifies a console, never takes part in a backup's admission, a
// restore's same-console check or any other decision, and it is never written to a console, a backup file, a shared plan or a design.
//   key       the console's complete hardware ID in its one normalized form (ConsoleIdentity.NormalizeHwid), as its full SHA-256 in
//             lowercase hex (64 characters). Never the 8-character short tag (which is only the first 8 characters of this same hash, so two
//             consoles can share it), never a USB port, the order consoles were connected in, or the software a console runs. The ID itself
//             is not written to the settings file.
//   number    given once, when a console of that model is first identified: one more than the highest number any console of the same model
//             has had. Never given again to another console and never changed, also when consoles are seen one at a time.
//   name      the person's own name for it (Rename Console); none means the model's name and number
//   first_seen, last_seen  when this PC first and last identified it (UTC); last_state  what it reported then (labeled "last known",
//             never a current reading); updated_utc  when the entry last changed (which of two copies of the settings is newer)
// Forget Console removes an entry and keeps only a note of it (console_names_forgotten: its key, model, number and when): its number is
// never given again, and an older copy of the settings (a window opened before, the other program) never brings it back. A later genuine
// identification adds it again as a new entry with a new number. Its backups, the console and every backup's admission are not affected.
// Kept in the Workbench's settings (console_names): in memory and in the settings file, under the same saving rules as every other setting;
// a save merges with what the file holds now (Merge), so two programs open at once keep each other's changes.
using CcsBackup.Device;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CcsBackup.Library
{
    public sealed class ConsoleNameBook
    {
        public sealed class Entry
        {
            public string Key, Model, Name; public int Number;
            /// <summary>when this PC first and last identified the console and when the entry last changed (UTC, Record.Now form; null:
            /// not known, an entry an earlier version wrote)</summary>
            public string FirstSeen, LastSeen, Updated;
            /// <summary>what the console reported when it was last identified (labeled "last known" wherever it is shown); null: nothing</summary>
            public Dictionary<string, object> LastState;
            /// <summary>fields of the entry this version does not use (a newer version's): kept and written back</summary>
            internal List<KeyValuePair<string, object>> Other = new List<KeyValuePair<string, object>>();
            /// <summary>the name shown for this console: the person's own, or its model's short name and number ("NES Classic (1)")</summary>
            public string Display => !string.IsNullOrEmpty(Name) ? Name : ModelName(Model) + " (" + Number.ToString(CultureInfo.InvariantCulture) + ")";
            /// <summary>its model's short name ("NES Classic"), so a console with a name of its own still says what kind of console it is</summary>
            public string ModelShort => ModelName(Model);
            public bool Custom => !string.IsNullOrEmpty(Name);
            internal Entry Copy() => new Entry { Key = Key, Model = Model, Name = Name, Number = Number, FirstSeen = FirstSeen, LastSeen = LastSeen, Updated = Updated,
                LastState = LastState == null ? null : new Dictionary<string, object>(LastState), Other = new List<KeyValuePair<string, object>>(Other) };
        }

        /// <summary>a forgotten console: only what keeps its number from being given again and an older copy of the settings from bringing it
        /// back (its key, model, number and when it was forgotten)</summary>
        public sealed class Forgotten
        {
            public string Key, Model, At; public int Number;
            internal Forgotten Copy() => new Forgotten { Key = Key, Model = Model, At = At, Number = Number };
        }

        /// <summary>the longest name the person can give a console (characters)</summary>
        public const int MaxName = 40;
        readonly List<Entry> entries = new List<Entry>();
        readonly List<Forgotten> forgotten = new List<Forgotten>();
        public IReadOnlyList<Entry> Entries => entries;
        public IReadOnlyList<Forgotten> ForgottenEntries => forgotten;
        static string Now() => Record.Now();
        /// <summary>the next number for a console of this model: one more than the highest any console of that model has had, forgotten ones
        /// included</summary>
        int NextNumber(string model) => 1 + entries.Where(x => x.Model == model).Select(x => x.Number).Concat(forgotten.Where(x => x.Model == model).Select(x => x.Number)).DefaultIfEmpty(0).Max();

        /// <summary>the key for a console's hardware ID: the full SHA-256 of its normalized form (null for no ID)</summary>
        public static string KeyOf(string hwid)
        {
            var n = ConsoleIdentity.NormalizeHwid(hwid);
            if (n.Length == 0) return null;
            using (var h = System.Security.Cryptography.SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.ASCII.GetBytes(n)));
        }
        /// <summary>a well-formed key: 64 lowercase hex characters</summary>
        public static bool IsKey(string k) => k != null && k.Length == 64 && k.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

        static string ModelName(string model) => ConsoleModels.ById(model)?.ShortName ?? global::CcsBackup.L10n.Msg.T("workbench.console_names.console");

        public Entry Find(string key) => key == null ? null : entries.FirstOrDefault(e => e.Key == key);

        /// <summary>the console with this key, given its number the first time it is seen (added: true then). A known console keeps its
        /// number and name, whatever model a later identification names.</summary>
        public Entry Note(string key, string model, out bool added)
        {
            added = false;
            if (!IsKey(key)) throw new ArgumentException("not a console key");
            var e = Find(key); if (e != null) return e;
            var now = Now();
            e = new Entry { Key = key, Model = model, Number = NextNumber(model), FirstSeen = now, LastSeen = now, Updated = now }; entries.Add(e); added = true;
            return e;
        }

        /// <summary>a genuine identification of a known console: when it was seen and what it reported (state null: kept as it was). Not a
        /// change of its name or number. False when the key is unknown.</summary>
        public bool Seen(string key, Dictionary<string, object> state)
        {
            var e = Find(key); if (e == null) return false;
            e.LastSeen = e.Updated = Now(); if (e.FirstSeen == null) e.FirstSeen = e.LastSeen;
            if (state != null && state.Count > 0) e.LastState = new Dictionary<string, object>(state) { ["at"] = e.LastSeen };
            return true;
        }

        /// <summary>Forget Console: the entry removed, and its note kept (its number is never given again; an older copy of the settings never
        /// brings it back). Only this PC's list: no backup, no console and no backup's admission is affected. False when the key is unknown.</summary>
        public bool Forget(string key)
        {
            var e = Find(key); if (e == null) return false;
            entries.Remove(e);
            forgotten.RemoveAll(f => f.Key == key);
            forgotten.Add(new Forgotten { Key = key, Model = e.Model, Number = e.Number, At = Now() });
            return true;
        }

        /// <summary>a save's merge: this book (what this program holds) and the file's (what the other program or an earlier save wrote).
        /// Every console either one holds; for one both hold, the newer entry (by updated_utc) with the earliest first sighting and the latest
        /// sighting of the two; a forgotten note keeps a console out unless its entry changed after it was forgotten (a genuine identification
        /// or a rename after Forget). Notes are never dropped. The result replaces this book's contents.</summary>
        public void Merge(ConsoleNameBook file)
        {
            if (file == null) return;
            static int Cmp(string a, string b) => string.CompareOrdinal(a ?? "", b ?? "");
            foreach (var f in file.forgotten)
            {
                var mine = forgotten.FirstOrDefault(x => x.Key == f.Key);
                if (mine == null) forgotten.Add(f.Copy());
                else if (Cmp(f.At, mine.At) > 0) { forgotten.Remove(mine); forgotten.Add(f.Copy()); }
            }
            foreach (var fe in file.entries)
            {
                var e = Find(fe.Key);
                if (e == null) { entries.Add(fe.Copy()); continue; }
                var newer = Cmp(fe.Updated, e.Updated) > 0 ? fe : e;
                var first = new[] { e.FirstSeen, fe.FirstSeen }.Where(x => x != null).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault();
                var lastOf = Cmp(fe.LastSeen, e.LastSeen) > 0 ? fe : e;
                var m = newer.Copy(); m.FirstSeen = first; m.LastSeen = lastOf.LastSeen; m.LastState = lastOf.LastState ?? newer.LastState;
                m.Number = Math.Min(e.Number, fe.Number);
                entries[entries.IndexOf(e)] = m;
            }
            entries.RemoveAll(e => forgotten.Any(f => f.Key == e.Key && Cmp(e.Updated, f.At) <= 0));
        }

        /// <summary>the person's name for a console (null or empty: back to the model's name and number); false when the key is unknown or the
        /// name is not one Workbench can keep (NameProblem says why)</summary>
        public bool Rename(string key, string name)
        {
            var e = Find(key); if (e == null) return false;
            var clean = CleanName(name);
            if (clean.Length > 0 && NameProblem(clean) != null) return false;
            e.Name = clean.Length == 0 ? null : clean; e.Updated = Now();
            return true;
        }

        /// <summary>a typed name in its kept form: control characters removed, runs of spaces made one, trimmed, in Unicode's composed form</summary>
        public static string CleanName(string name)
        {
            if (name == null) return "";
            var sb = new StringBuilder(); bool space = false;
            foreach (var ch in CcsBackup.Archive.BackupNames.WholeCharacters(name).Normalize(NormalizationForm.FormC))
            {
                if (char.IsControl(ch)) continue;
                if (char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
                if (space) { sb.Append(' '); space = false; }
                sb.Append(ch);
            }
            return sb.ToString();
        }

        /// <summary>why a (cleaned) name cannot be kept, or null</summary>
        public static string NameProblem(string clean)
        {
            if (clean.Length > MaxName) return global::CcsBackup.L10n.Msg.T("workbench.console_names.console_s_name_can_be_at", "max_name", MaxName.ToString());
            for (int i = 0; i < clean.Length; i++)
            {
                if (char.IsHighSurrogate(clean[i]) && (i + 1 >= clean.Length || !char.IsLowSurrogate(clean[i + 1]))) return global::CcsBackup.L10n.Msg.T("workbench.console_names.name_has_a_character_that_cannot");
                if (char.IsLowSurrogate(clean[i]) && (i == 0 || !char.IsHighSurrogate(clean[i - 1]))) return global::CcsBackup.L10n.Msg.T("workbench.console_names.name_has_a_character_that_cannot");
            }
            return null;
        }

        public ConsoleNameBook Copy() { var c = new ConsoleNameBook(); c.entries.AddRange(entries.Select(e => e.Copy())); c.forgotten.AddRange(forgotten.Select(f => f.Copy())); return c; }

        /// <summary>the names and numbers the book holds and the consoles it has forgotten, in one line (two books with the same text hold the
        /// same names; when a console was last seen is not part of it)</summary>
        public string Signature() => string.Join("|", entries.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => e.Key + "," + e.Model + "," + e.Number.ToString(CultureInfo.InvariantCulture) + "," + (e.Name ?? "")))
            + "|-" + string.Join(",", forgotten.Select(f => f.Key).OrderBy(k => k, StringComparer.Ordinal));

        public List<object> ToJson() => entries.Select(e =>
        {
            var j = new JObj { { "key", e.Key }, { "model", e.Model }, { "number", (long)e.Number } };
            if (e.Custom) j.Add("name", e.Name);
            if (e.FirstSeen != null) j.Add("first_seen", e.FirstSeen);
            if (e.LastSeen != null) j.Add("last_seen", e.LastSeen);
            if (e.Updated != null) j.Add("updated_utc", e.Updated);
            if (e.LastState != null) { var st = new JObj(); foreach (var kv in e.LastState) st.Add(kv.Key, kv.Value); j.Add("last_state", st); }
            foreach (var kv in e.Other) if (!j.Has(kv.Key)) j.Add(kv.Key, kv.Value);
            return (object)j;
        }).ToList();

        public List<object> ForgottenJson() => forgotten.Select(f => (object)new JObj { { "key", f.Key }, { "model", f.Model }, { "number", (long)f.Number }, { "forgotten_utc", f.At } }).ToList();
        static readonly string[] EntryFields = { "key", "model", "number", "name", "first_seen", "last_seen", "updated_utc", "last_state" };

        /// <summary>a settings file's console_names: entries that are not well formed are left out (never guessed); a key listed twice keeps
        /// its first entry</summary>
        public static ConsoleNameBook FromJson(List<object> list, List<object> forgottenList = null)
        {
            var b = new ConsoleNameBook();
            foreach (var d in (forgottenList ?? new List<object>()).OfType<Dictionary<string, object>>())
            {
                var key = d.S("key"); long n = d.L("number"); var model = d.S("model");
                if (!IsKey(key) || n < 1 || n > 100000 || string.IsNullOrEmpty(model) || model.Length > 64 || b.forgotten.Any(f => f.Key == key)) continue;
                b.forgotten.Add(new Forgotten { Key = key, Model = model, Number = (int)n, At = Stamp(d.S("forgotten_utc")) ?? "" });
            }
            foreach (var d in (list ?? new List<object>()).OfType<Dictionary<string, object>>())
            {
                var key = d.S("key"); long n = d.L("number"); var model = d.S("model");
                if (!IsKey(key) || n < 1 || n > 100000 || b.Find(key) != null || string.IsNullOrEmpty(model) || model.Length > 64) continue;
                var name = CleanName(d.S("name"));
                var e = new Entry { Key = key, Model = model, Number = (int)n, Name = name.Length > 0 && NameProblem(name) == null ? name : null,
                    FirstSeen = Stamp(d.S("first_seen")), LastSeen = Stamp(d.S("last_seen")), Updated = Stamp(d.S("updated_utc")), LastState = d.O("last_state") };
                foreach (var kv in d) if (Array.IndexOf(EntryFields, kv.Key) < 0) e.Other.Add(kv);
                b.entries.Add(e);
            }
            return b;
        }
        /// <summary>a time as Record.Now writes it (anything else: none)</summary>
        static string Stamp(string v) => v != null && v.Length == 24 && DateTime.TryParseExact(v, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out _) ? v : null;
    }
}
