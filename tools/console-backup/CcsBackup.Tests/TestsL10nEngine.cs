// Classic Cart Studio console backup and restore engine tests: the engine's keyed messages say exactly what the code said before they were
// keyed. Each check here compares a message built from the message source with the words the earlier code joined itself (copied below as
// the reference), for the places where one sentence was rebuilt from several pieces. GPL-3.0-or-later.
using CcsBackup.Archive;
using CcsBackup.Compose;
using CcsBackup.Engine;
using System;
using System.Collections.Generic;
using System.Linq;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        public static void L10nEngine()
        {
            // README.txt inside a console backup: every combination the earlier code could write
            foreach (var sim in new[] { false, true })
            foreach (var kernel in new[] { false, true })
            foreach (var repair in new[] { false, true })
            foreach (var model in new[] { null, "Super NES Classic Edition" })
            {
                var m = new Dictionary<string, object> { { "simulated", sim }, { "completed_utc", "2026-12-08T10:00:00Z" },
                    { "console", new Dictionary<string, object> { { "model", model }, { "tag", "f328069e" }, { "region", "USA" }, { "oem_version", "1.0.3" } } },
                    { "state", new Dictionary<string, object> { { "text", "Stock console" }, { "original_kernel", kernel } } },
                    { "tool", new Dictionary<string, object> { { "name", "CCS Console Workbench" }, { "version", "1.2.3" } } } };
                Check(BackupFormat.Readme(m, repair) == OldReadme(m, repair), "README.txt of a backup reads as before (simulated " + sim + ", original kernel " + kernel + ", repair map " + repair + ", model " + (model ?? "not recorded") + ")");
            }
            // the earlier CCS HOME versions note: none, one, several kept; 0, 1, 2 removed
            var bad = new List<string>();
            foreach (var keep in new[] { 0, 1, 2, 12 })
            foreach (var stay in new[] { 0, 1, 3 })
            foreach (var go in new[] { 0, 1, 2 })
            {
                var e = new EarlierPlan { Keep = keep, Current = "c0", Retention = new JObj { { "remove", Enumerable.Range(1, go).Select(i => (object)("g" + i)).ToList() } } };
                e.Copies.Add(new EarlierCopy { Copy = "c0" });
                for (int i = 1; i <= stay; i++) e.Copies.Add(new EarlierCopy { Copy = "s" + i });
                for (int i = 1; i <= go; i++) e.Copies.Add(new EarlierCopy { Copy = "g" + i });
                if (MethodEngine.EarlierNote(e) != OldEarlierNote(e)) bad.Add(keep + "/" + stay + "/" + go + ": " + MethodEngine.EarlierNote(e));
            }
            Check(bad.Count == 0, "the earlier CCS HOME versions note reads as before for every count (keep, stay, removed)" + (bad.Count > 0 ? ": " + string.Join(" | ", bad.Take(3)) : ""));
            // a check's reason finished by the place that shows it: the same words the caller joined before
            var texts = new (string s, int max, bool multi, string why)[]
            {
                (null, 10, false, "is not text"), (new string('a', 11), 10, false, "is longer than 10 characters"), ("a\u0001b", 10, false, "has a control character"),
                ("a\u202Eb", 10, false, "has an invisible formatting character"), ("cafe\u0301", 10, false, "is not in Unicode normal form C"), ("Visit https://example.com", 80, false, "contains a web or file link (links are never followed, and a file may not carry one)"),
                ("D:\\Profiles\\x", 80, false, "contains a file or folder location"), ("<b>x</b>", 80, false, "contains markup (text is shown as plain text only)"),
            };
            bad.Clear();
            foreach (var t in texts)
            {
                var (code, why) = PlainText.Check(t.s, t.max, t.multi);
                if (why == null) { bad.Add("no reason for " + t.why); continue; }
                if (why.In("where", "where", ".title") != ".title " + t.why) bad.Add(why.In("where", "where", ".title"));
                if (why.In("plan", "where", ".title") != "This plan was refused: .title " + t.why + ".") bad.Add(why.In("plan", "where", ".title"));
                if (why.In("design", "where", ".name") != "This HOME design was refused: .name " + t.why + ".") bad.Add(why.In("design", "where", ".name"));
                if (why.In("plan_name") != "Change the plan's name: it " + t.why + ".") bad.Add(why.In("plan_name"));
                if (why.In("readme") != "This HOME design was refused: its README " + t.why + ".") bad.Add(why.In("readme"));
            }
            Check(bad.Count == 0, "a plain text check's reason reads as before in each of its five places" + (bad.Count > 0 ? ": " + string.Join(" | ", bad.Take(3)) : ""));
            var zipName = SafeZip.NameProblem("a/../b").why;
            Check(zipName != null && zipName.In("member", "what", "HOME design", "name", "a/../b") == "This HOME design was refused: member \"a/../b\" leads outside the archive's folder ('..').",
                  "a ZIP member name's reason reads as before");
            var role = PrivateRoles.Check("game-nes", new System.IO.MemoryStream(new byte[8]));
            Check(role != null && role.In("member", "name", "payload/games/x.nes") == "This private restore package was refused: member payload/games/x.nes is too short to be an NES game file."
                  && role.In("given_file", "file", "x.nes", "role", "a game") == "This private restore package was refused: \"x.nes\" was given as a game but is too short to be an NES game file."
                  && role.In("skipped", "target", "/var/games/x.nes") == "/var/games/x.nes: is too short to be an NES game file", "a private package member's reason reads as before in its places");
        }

        // ---- the earlier code, kept here as the reference ---------------------------------------------------------------------------
        static string OldReadme(Dictionary<string, object> m, bool repairMap)
        {
            var c = m.O("console"); var st = m.O("state");
            var lines = new List<string>
            {
                "Classic Cart Studio console backup" + (m.B("simulated") ? " (SIMULATED: made from a simulated console on a PC, not from hardware)" : ""),
                "",
                "Backs up your console's built-in storage. Games and saves on USB or SD storage are not included.",
                "",
                "Made:      " + m.S("completed_utc") + " (UTC)",
                "Console:   " + (c.S("model") ?? "NES Classic Edition") + ", console " + c.S("tag") + ", region " + c.S("region") + ", system " + c.S("oem_version"),
                "State:     " + st.S("text"),
                "Made with: " + m.O("tool").S("name") + " " + m.O("tool").S("version"),
                "",
                "What this file is",
                "  A complete copy of the console's built-in storage at the time above, made by reading it from a Classic Cart Studio",
                "  program running in the console's memory (nothing was written to the console). Open it with CCS Console Workbench (on",
                "  its own, or in Classic Cart Studio for Windows) to check it, browse it or restore it to THIS console. Restoring is only",
                "  offered for the same console, and only when its storage is still laid out the same way.",
                "",
                "What is inside",
                "  restore/     the startup software and each part of the built-in storage, exactly as read: what a restore puts back",
                "  recovery/    the console's original Nintendo kernel, on its own" + (st.B("original_kernel") ? "" : " (NOT found on this console: see the manifest)"),
                "  reference/   the raw NAND image, the bootloaders and the storage table: kept as evidence, never written to a console",
                "  inventory/   the list of files on the data storage (games, saves, settings, other programs), read on the PC",
                "  CCS/         Console-HOME.ccs, the console's Classic Cart Studio HOME as an ordinary .ccs package, when there is one",
            };
            if (repairMap) lines.Add("  repair/      a second list of everything here, with checksums of every piece, so a damaged copy can be repaired");
            lines.AddRange(new[]
            {
                "  " + BackupFormat.ManifestName + "   every file above with its size and checksums",
                "",
                "Unpacking this file with a ZIP program is fine for looking at it; it does not restore a console. Keep it private: it",
                "contains your console's identity and everything on it.",
            });
            return string.Join("\r\n", lines) + "\r\n";
        }

        static string OldEarlierNote(EarlierPlan e)
        {
            var go = e.Remove; var kept = e.Copies.Where(c => c.Copy != e.Current && !go.Contains(c.Copy)).ToList();
            return "Earlier HOME versions: this console keeps " + (e.Keep == 0 ? "none" : e.Keep == 1 ? "one" : e.Keep.ToString(System.Globalization.CultureInfo.InvariantCulture)) + " (Settings > CCS HOME > Earlier HOME versions). "
                + (kept.Count == 0 ? "No earlier version stays." : kept.Count + " earlier version" + (kept.Count == 1 ? " stays" : "s stay") + ". ")
                + (go.Count == 0 ? "" : go.Count + " earlier version" + (go.Count == 1 ? " is" : "s are") + " removed after the new one is in use and read back, each checked against its record first; the backup made just now keeps " + (go.Count == 1 ? "it" : "them") + ".");
        }
    }
}
