// Classic Cart Studio console backup and restore engine tests: the Workbench window's messages that were assembled from pieces before (forms
// chosen by a condition or a count, numbers, names kept apart from words) give exactly the English the window wrote before, for sample
// values on every branch. Each check states the window's earlier expression beside the keyed call. GPL-3.0-or-later.
using M10 = CcsBackup.L10n.Msg;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        public static void L10nWindowGroup()
        {
            var en = CultureInfo.GetCultureInfo("en-US");
            var bad = new List<string>(); int n = 0;
            void Same(string what, string before, string now) { n++; if (before != now) bad.Add(what + ": «" + before + "» became «" + now + "»"); }

            // the file dialog: a row's accessible name (FileRow.Spoken)
            foreach (var drive in new[] { true, false })
            foreach (var folder in new[] { true, false })
            foreach (var bytes in new long?[] { null, 1234 })
            foreach (var date in new[] { null, "Dec 8, 2026  3:04 PM" })
            foreach (var type in new[] { "ZIP file", null })
            {
                string size = folder || bytes == null ? "" : "1.2 KB";
                string before = "game.zip" + ", " + (drive ? "drive" : folder ? "folder" : type + (bytes != null ? ", " + size : "")) + (date != null ? ", changed " + date : "");
                string now = drive || folder ? M10.T(drive ? "workbench.file_dialog.row_spoken_drive" : "workbench.file_dialog.row_spoken_folder", "changed", date != null ? "changed" : "plain", "name", "game.zip", "date", date ?? "")
                    : M10.T("workbench.file_dialog.row_spoken_file", "case", bytes != null ? (date != null ? "size_changed" : "size") : (date != null ? "changed" : "plain"), "name", "game.zip", "type", type, "size", size, "date", date ?? "");
                Same("row name " + drive + folder + bytes + date + type, before, now);
            }
            // Backup Repair: the backup being repaired (the approved English: no space before the undated forms' comma or end)
            foreach (var when in new DateTime?[] { new DateTime(2026, 12, 8, 15, 4, 0), null })
            foreach (var tag in new[] { "a1b2c3", null })
            foreach (var sim in new[] { true, false })
            {
                var d = when?.ToString("MMMM d, yyyy 'at' h:mm tt", en);
                string before = "Backup" + (when != null ? " of " + d : "") + (tag != null ? ", " + (sim ? "simulated console " : "console ") + tag : "");
                string now = M10.T("workbench.repair_routes.backup_heading", "case", (when != null ? "dated" : "undated") + (tag != null ? (sim ? "_simulated" : "_console") : ""), "date", d ?? "", "tag", tag);
                Same("repair heading " + when + tag + sim, before, now);
            }
            // Back and Forward: tooltips, help text and the arrow with nowhere to go
            foreach (var way in new[] { "Back", "Forward" })
            {
                Same("tooltip " + way, way + " to " + "Console Backup" + " (" + "Alt+Left" + ")", M10.T("workbench.nav.history_tooltip", "way", way, "page", "Console Backup", "keys", "Alt+Left"));
                Same("help " + way, way + " to " + "Settings", M10.T("workbench.nav.history_help", "way", way, "page", "Settings"));
                Same("none " + way, way == "Back" ? "No earlier page" : "No later page", M10.T("workbench.nav.history_none", "way", way));
            }
            // a restore review: a startup stage that will be written
            foreach (var stage in new[] { "boot0", "boot1" })
            foreach (var now0 in new[] { "unreadable", "invalid", "noimage", "differs" })
            {
                string before = "• " + (stage == "boot0" ? "The first startup stage (boot0)" : "The bootloader (boot1, u-boot)") + ": " + (now0 == "unreadable" ? "cannot be read now, so it is written without comparing it first" : now0 == "invalid" || now0 == "noimage" ? "damaged now" : "differs from your backup now") + ". " + "24.6 KB" + " will be written from your backup.";
                Same("stage " + stage + now0, before, M10.T("workbench.workbench.startup_stage_written", "case", (stage == "boot0" ? "boot0" : "boot1") + "_" + (now0 == "unreadable" ? "unreadable" : now0 == "invalid" || now0 == "noimage" ? "damaged" : "differs"), "size", "24.6 KB"));
            }
            // counts: grouped as before ("1,873 files"), singular for one
            foreach (var c in new long[] { 0, 1, 2, 999, 1873, 1234567 })
            {
                string Count(long k, string one) => k.ToString("N0", en) + " " + (k == 1 ? one : one + "s");
                Same("files " + c, Count(c, "file"), M10.T("workbench.storage.files", "count", c));
                Same("new files " + c, Count(c, "new file"), M10.T("workbench.storage.new_files", "count", c));
                Same("drives " + c, Count(c, "drive"), M10.T("workbench.file_dialog.drive_count", "count", (int)Math.Min(c, int.MaxValue)));
                Same("sega removed " + c, Count(c, "picture") + " for the Sega Mini menu " + (c == 1 ? "was" : "were") + " removed from your " + "NES Classic" + "; each was checked gone.",
                     M10.T("workbench.sega.pictures_removed_result", "count", (int)c, "console", "NES Classic"));
                Same("sega back " + c, Count(c, "picture") + " " + (c == 1 ? "was" : "were") + " put back on your " + "SNES Classic" + " and read back.", M10.T("workbench.sega.pictures_put_back_result", "count", (int)c, "console", "SNES Classic"));
                Same("folder games " + c, "Mario" + "  (" + Count(c, "game") + ")", M10.T("workbench.designer.folder_with_games", "folder", "Mario", "count", c));
                // an earlier CCS HOME copy: its game count written as plain digits
                Same("copy games " + c, "Favorites" + ", " + c.ToString(CultureInfo.InvariantCulture) + " game" + (c == 1 ? "" : "s"), M10.T("workbench.ccs_backup_ui_earlier_home.copy_with_games", "name", "Favorites", "count", c.ToString(CultureInfo.InvariantCulture)));
                // the storage report: a CCS HOME copy with its games
                Same("home copy " + c, "In use: " + "Favorites" + ", " + c.ToString("N0", en) + " game" + (c == 1 ? "" : "s"), M10.T("workbench.ccs_backup_ui_storage_report.home_in_use_games", "name", "Favorites", "count", c));
                // the backup's file facts: its size with the exact byte count
                Same("size bytes " + c, "Size: " + "1.9 KB" + " (" + c.ToString("N0", en) + " bytes)", M10.T("workbench.browser.size_bytes", "size", "1.9 KB", "bytes", c));
            }
            // the storage report's totals: grouped byte counts, or not known
            foreach (var v in new long?[] { null, 0, 4096, 314572800 })
            {
                string N(long? x) => x?.ToString("N0", en) ?? "not known";
                string T2(long? x) => x.HasValue ? M10.Number(M10.Locale, x.Value) : M10.T("workbench.ccs_backup_ui_storage_report.value_not_known");
                Same("totals " + v, "Total: " + N(v) + " bytes; free (the reserve included): " + N(v) + "; reserve: " + N(v) + "; block size: " + N(v) + " bytes.",
                     M10.T("workbench.ccs_backup_ui_storage_report.totals_line", "total", T2(v), "free", T2(v), "reserve", T2(v), "block", T2(v)));
            }
            // the file dialog: a name with a character Windows does not allow, for a folder and a file
            foreach (var what in new[] { "folder", "file" })
                Same("name rule " + what, "A " + what + " name cannot contain any of these: \\ / : * ? \" < > |", M10.T("workbench.file_dialog.name_cannot_contain", "what", what, "characters", "\\ / : * ? \" < > |"));
            // the file dialog's other name rules said the kind as a word: one form per kind
            foreach (var what in new[] { "folder", "file" })
            {
                Same("type a name " + what, "Type a name for the " + what + ".", M10.T("workbench.file_dialog.type_name", "what", what));
                Same("period " + what, "A " + what + " name cannot end with a period or a space.", M10.T("workbench.file_dialog.name_cannot_end_period_space", "what", what));
            }
            // a remembered console's line, and the console strip's identified console
            foreach (var sim in new[] { true, false })
            foreach (var renamed in new[] { true, false })
                Same("remembered " + sim + renamed, "NES Classic" + " · " + (sim ? "Simulated console " : "Console ") + "a1b2" + (renamed ? " · now called " + "Living room" : ""),
                     M10.T("workbench.nav.remembered_console_line", "case", (sim ? "simulated" : "console") + (renamed ? "_renamed" : ""), "model", "NES Classic", "tag", "a1b2", "display", renamed ? "Living room" : null));
            // the HOME Designer: a design's state line
            foreach (var path in new[] { null, @"D:\Designs\My HOME.ccshome" })
            foreach (var dirty in new[] { true, false })
                Same("design state " + path + dirty, "My HOME" + "  ·  " + (path == null ? (dirty ? "not saved yet" : "new, not saved yet") : dirty ? "changes not saved" : "saved as " + System.IO.Path.GetFileName(path)),
                     M10.T("workbench.designer.design_state_line", "state", path == null ? (dirty ? "not_saved" : "new") : dirty ? "changed" : "saved", "name", "My HOME", "file", path == null ? "" : System.IO.Path.GetFileName(path)));
            // what turning CCS Nucleus off does
            foreach (var chooser in new[] { true, false })
            foreach (var others in new[] { 0, 2 })
                Same("nucleus off " + chooser + others, "CCS Nucleus will be removed" + (chooser ? ", with its startup chooser" : "") + ". Then Original Menu opens when the console is turned on" + (others > 0 ? ", unless another add-on on this console changes that" : "") + ".",
                     M10.T("workbench.methods.nucleus_removed_then", "case", (chooser ? "chooser" : "plain") + (others > 0 ? "_others" : "")));
            // the version as people see it
            Same("preview version", "0.13.0" + " (Preview)", M10.T("workbench.updates.version_preview", "version", "0.13.0"));
            Same("window title", "CCS Console Workbench" + " — v" + "0.13.0 (Preview)", M10.T("workbench.updates.window_title", "version_label", "0.13.0 (Preview)"));
            Check(n > 100 && bad.Count == 0, "the window's reassembled messages give the English it wrote before (" + n + " samples on every branch)" + (bad.Count > 0 ? ": " + string.Join("; ", bad.Take(6)) : ""));
        }
    }
}
