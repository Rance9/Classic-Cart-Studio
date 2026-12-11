// Classic Cart Studio console backup and restore engine tests: the shared engine's messages from the one message source. GPL-3.0-or-later.
// The generated catalog (CcsBackup/L10n/Messages.g.cs) gives the contract's English, chooses the same plural forms and writes the same
// numbers as the contract's rules (the same vectors the contract's own tests check in Python, JavaScript and C), and refuses an unknown key.
using M10 = CcsBackup.L10n.Msg;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        public static void L10nGroup()
        {
            var ru = new Dictionary<long, string> { { 1, "one" }, { 2, "few" }, { 4, "few" }, { 5, "many" }, { 11, "many" }, { 12, "many" }, { 14, "many" }, { 21, "one" }, { 22, "few" }, { 25, "many" }, { 101, "one" }, { 111, "many" }, { 0, "many" } };
            Check(ru.All(kv => M10.Plural("ru", kv.Key) == kv.Value), "Russian plural forms: 1/21/101 one, 2/4/22 few, 0/5/11/12/14/25/111 many");
            Check(M10.Plural("fr", 0) == "one" && M10.Plural("pt-BR", 1) == "one" && M10.Plural("es", 0) == "other" && M10.Plural("fr", 1000000) == "many" && M10.Plural("ja", 1) == "other",
                  "French/Portuguese 0 is one, Spanish 0 is other, a million is many, Japanese has one form");
            Check(M10.Number("en", 1234567) == "1,234,567" && M10.Number("es", 1234) == "1234" && M10.Number("es", 12345) == "12.345" && M10.Number("fr", 1234567) == "1 234 567"
                  && M10.Number("ru", -9876543) == "-9 876 543", "numbers: each language's separators");
            // the contract's English, read from the repository beside the tests' source
            string dir = AppContext.BaseDirectory; string contract = null;
            for (var d = new DirectoryInfo(dir); d != null; d = d.Parent) { var p = Path.Combine(d.FullName, "locales", "contract", "workbench.json"); if (File.Exists(p)) { contract = p; break; } }
            if (contract == null) { Check(false, "locales/contract/workbench.json found above " + dir); return; }
            {
                var bad = new List<string>(); int n = 0;
                foreach (var file in Directory.GetFiles(Path.GetDirectoryName(contract), "*.json").OrderBy(f => f, StringComparer.Ordinal))   // every namespace and part
                foreach (var m in global::CcsBackup.Json.Parse(File.ReadAllText(file)).O("messages"))
                {
                    var e = m.Value as Dictionary<string, object>; if (!(e["en"] is string en) || e.ContainsKey("placeholders")) continue;
                    bool used = ((object[])e["consumers"]).Any(c => { var d = c as Dictionary<string, object>; var a = d.S("adapter"); var s = d.S("source");
                        return a != null ? a == "tools/console-backup/CcsBackup/L10n/Messages.g.cs"
                             : s != null && (s.EndsWith(".cs", StringComparison.Ordinal) || s.EndsWith(".xaml", StringComparison.Ordinal)) && (s.StartsWith("tools/console-backup/", StringComparison.Ordinal) || s.StartsWith("tools/console-worker/", StringComparison.Ordinal)); });
                    if (used) { n++; if (M10.T(m.Key) != en) bad.Add(m.Key); }
                }
                Check(n > 0 && bad.Count == 0, "the engine's " + n + " keyed messages are the contract's English exactly" + (bad.Count > 0 ? " (" + string.Join(", ", bad) + ")" : ""));
            }
            // the same numbers, sizes and plural forms as every other adapter (tools/l10n/format-vectors.json, written from the contract's rules)
            string vec = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(contract))), "tools", "l10n", "format-vectors.json");
            {
                var v = global::CcsBackup.Json.Parse(File.ReadAllText(vec)); var bad = new List<string>(); int n = 0;
                var nums = ((object[])v["numbers"]).Select(x => Convert.ToDouble(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var sizes = ((object[])v["sizes"]).Select(x => Convert.ToInt64(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var counts = ((object[])v["counts"]).Select(x => Convert.ToInt64(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                foreach (var l in v.O("locales"))
                {
                    var want = l.Value as Dictionary<string, object>;
                    for (int d = 0; d <= 2; d++) { var w = (object[])want["d" + d]; for (int i = 0; i < nums.Length; i++, n++) if (M10.Number(l.Key, nums[i], d) != (string)w[i]) bad.Add(l.Key + " " + nums[i] + " d" + d + ": " + M10.Number(l.Key, nums[i], d)); }
                    var ws = (object[])want["size"]; for (int i = 0; i < sizes.Length; i++, n++) if (M10.Size(l.Key, sizes[i]) != (string)ws[i]) bad.Add(l.Key + " size " + sizes[i] + ": " + M10.Size(l.Key, sizes[i]));
                    var wp = (object[])want["plural"]; for (int i = 0; i < counts.Length; i++, n++) if (M10.Plural(l.Key, counts[i]) != (string)wp[i]) bad.Add(l.Key + " plural " + counts[i]);
                }
                Check(n > 500 && bad.Count == 0, "the engine writes every format vector the same as the contract (" + n + " values: fractions, carries, ties, negatives, grouping, sizes, plural forms)" + (bad.Count > 0 ? ": " + string.Join("; ", bad.Take(6)) : ""));
            }
            Check(M10.T("workbench.saves.import_refused_comparison") == "This is a comparison copy. It can be exported, but it cannot be added to your saves. Nothing was changed.",
                  "the comparison-copy refusal reads as approved");
            bool threw = false; try { M10.T("workbench.no.such_key"); } catch (KeyNotFoundException) { threw = true; }
            Check(threw, "an unknown key is an error, never a key name shown to a person");
            Check(M10.Has("workbench.saves.import_refused_comparison") && !M10.Has("workbench.no.such_key") && !M10.Has(null) && M10.TryT("workbench.no.such_key") == null
                  && M10.TryT("workbench.saves.import_refused_comparison") == M10.T("workbench.saves.import_refused_comparison"),
                  "a key built from data is looked up without an exception: TryT gives null when the contract has no such key, so the caller keeps its own text");
            var sel = typeof(M10).GetField("En", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null) as System.Collections.IDictionary;
            string selKey = null, selArg = null; System.Collections.Generic.List<string> cases = null;
            if (sel != null)
                foreach (System.Collections.DictionaryEntry de in sel)
                {
                    var en = de.Value; var arg = (string)en.GetType().GetField("Arg").GetValue(en); var forms = en.GetType().GetField("Forms").GetValue(en) as Dictionary<string, string>;
                    if (arg != null && arg.StartsWith("select:", StringComparison.Ordinal) && forms != null && !forms.ContainsKey("other")) { selKey = (string)de.Key; selArg = arg.Substring(7); cases = forms.Keys.ToList(); break; }
                }
            if (selKey == null) Check(false, "a select without an other form found in the engine's messages (reflection on Msg.En)");
            else
            {
                cases.Sort(StringComparer.Ordinal); var last = cases[cases.Count - 1];
                Check(M10.T(selKey, selArg, "\u0001no such form") == M10.T(selKey, selArg, last),
                      "a select value with no form of its own shows the alphabetically last form, as every adapter does (" + selKey + "), never an exception");
            }
        }
    }
}
