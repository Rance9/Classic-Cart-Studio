// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Backup Browser's Game save file conversion (CcsBackup.Saves): a battery save from a backup (or the console, read live) checked and
// converted to the plain battery file the CCS player uses, only for an exact game whose entry allows it. The original bytes are never
// changed; the result is a new Game save file the person saves on this PC, with its conversion report beside it. A game entry not yet
// confirmed on a real console gives a labeled comparison copy only, never something to import or put on a console (said on the page, not
// only in the file name). Suspend points are not battery saves and are refused.
using CcsBackup.Browse;
using CcsBackup.Saves;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        /// <summary>the SHA-256 of an NES game file's content after its 16-byte header (and trainer), as Classic Cart Studio identifies games</summary>
        static string NesContentSha(byte[] b)
        {
            if (b == null || b.Length < 16 || b[0] != 'N' || b[1] != 'E' || b[2] != 'S' || b[3] != 0x1A) return null;
            int skip = 16 + ((b[6] & 4) != 0 ? 512 : 0); if (b.Length <= skip) return null;
            using (var h = SHA256.Create()) return CcsBackup.Hex.Of(h.ComputeHash(b, skip, b.Length - skip));
        }

        /// <summary>converts one battery save into a Game save file, in its own area of the preview (cleared each time)</summary>
        void ConvertSave(BrowseEntry e, StackPanel into)
        {
            var c = browsing; if (c == null) return;
            into.Children.Clear();
            into.Children.Add(T(L10n.Msg.T("workbench.saves.convert_game_save_file"), Ty.Body, true, false, new Thickness(0, 8, 0, 2)));
            into.Children.Add(T(L10n.Msg.T("workbench.saves.makes_battery_save_classic_cart_studios_player", "live", (c.Live) ? "console" : "backup"), Ty.Small, false, true));
            var wait = T(L10n.Msg.T("workbench.saves.checking_save"), 12.5, false, true); into.Children.Add(wait);
            Task.Run<(StockSaveInspection, SaveConversion, string)>(() =>
            {
                if (!c.NesSaves) return (null, null, L10n.Msg.T("workbench.saves.consoles_saves_kept_exported_exactly_they"));
                var bytes = c.ReadVerified(e, 1_000_000, out var why);
                if (bytes == null) return (null, null, why ?? L10n.Msg.T("workbench.saves.could_not_read_against_checksum"));
                var src = SaveSource.FromConsolePath(e.ConsolePath ?? e.DisplayPath, e.MtimeUtc, c.Live ? L10n.Msg.T("workbench.saves.console_read_live", "console_tag", c.ConsoleTag) : L10n.Msg.T("workbench.saves.console_backup", "backup_id", c.BackupId));
                var ins = StockSave.Inspect(bytes, src);
                if (!ins.Recognized) return (ins, null, ins.Text);
                // the exact game: a game file in the same game group that this program can read (games the console's own system holds are
                // inside its encrypted system storage and cannot be read on a PC: their entry then gives a comparison copy at most)
                var g = c.Game(e.GameKey); string content = null;
                foreach (var gf in g?.GameFiles ?? Enumerable.Empty<BrowseEntry>()) { var gb = c.ReadVerified(gf, 8_000_000, out _); content = NesContentSha(gb); if (content != null) break; }
                var game = new GameIdentity { ConsoleCode = src.ConsoleCode, ContentSha256 = content, Title = g?.Title, IdentitySource = content != null ? L10n.Msg.T("workbench.saves.game_file_same_backup") : null };
                var entry = BatteryTable.For(game);
                if (entry == null) return (ins, null, L10n.Msg.T("workbench.saves.game_no_battery_save_entry_version_save_not"));
                return (ins, StockSave.ConvertToRaw(bytes, game, entry, src), null);
            }).ContinueWith(t =>
            {
                if (browsing != c) return; into.Children.Remove(wait);
                if (t.IsFaulted) { into.Children.Add(Note(L10n.Msg.T("workbench.saves.save_could_not_converted"), "warn")); into.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), t.Exception.GetBaseException().Message)); return; }
                var (ins, conv, why) = t.Result;
                if (ins != null && (conv != null || why != ins.Text)) into.Children.Add(T(L10n.Msg.T("workbench.saves.found", "text", ins.Text), 12.5));   // not said twice when it is also the reason
                if (conv == null) { into.Children.Add(Note(why ?? L10n.Msg.T("workbench.saves.not_converted"), "warn")); return; }
                if (!conv.Ok) { into.Children.Add(Note(L10n.Msg.T("workbench.saves.not_converted_2", "text", conv.Text), "warn")); return; }
                // a comparison copy's limits stay on the page, not only in its file name
                into.Children.Add(Note(conv.Trial ? L10n.Msg.T("workbench.saves.comparison_copy_only_conversion_not_available") : conv.Text, conv.Trial ? "warn" : "ok"));
                var saved = new StackPanel();
                into.Children.Add(Buttons(B(conv.Trial ? L10n.Msg.T("workbench.saves.save_comparison_copy") : L10n.Msg.T("workbench.saves.save_game_save_file"), "Btn", () =>
                {
                    var name = L10n.Msg.T("workbench.saves.comparison_only", "trial", (conv.Trial) ? "comparison_only" : "empty", "output_name", conv.OutputName);
                    var ext = Path.GetExtension(conv.OutputName);
                    var chosenFile = CcsFileDialog.SaveFile(this, conv.Trial ? L10n.Msg.T("workbench.saves.save_comparison_copy_checking_only") : L10n.Msg.T("workbench.saves.save_game_save_file_2"), null, name,
                                                             string.IsNullOrEmpty(ext) ? L10n.Msg.T("workbench.window_shared.all_files") + "|*.*" : L10n.Msg.T("workbench.saves.game_save_file_type", "pattern", "*" + ext) + "|*" + ext + "|" + L10n.Msg.T("workbench.window_shared.all_files") + "|*.*", false, "game-save");
                    if (chosenFile == null) return;
                    if (File.Exists(chosenFile) || File.Exists(chosenFile + ".conversion.json")) { Tell(L10n.Msg.T("workbench.saves.choose_another_name"), L10n.Msg.T("workbench.saves.file_name_already_exists_choose_another_name")); return; }
                    try
                    {
                        using (var f = new FileStream(chosenFile, FileMode.CreateNew)) f.Write(conv.Output, 0, conv.Output.Length);
                        File.WriteAllText(chosenFile + ".conversion.json", CcsBackup.Json.Write(conv.Report));
                        saved.Children.Clear();
                        saved.Children.Add(Note(L10n.Msg.T("workbench.saves.comparison_copy_saved_conversion_report_beside", "case", (conv.Trial) ? (c.Live) ? "comparison_copy_console" : "comparison_copy_backup" : (c.Live) ? "saved_console" : "saved_backup"), "ok"));
                        saved.Children.Add(PathText(chosenFile)); saved.Children.Add(PathText(chosenFile + ".conversion.json", 12));
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Tell(L10n.Msg.T("workbench.saves.not_saved"), L10n.Msg.T("workbench.saves.could_not_saved", "error", ex.Message)); }
                })));
                into.Children.Add(saved);
                into.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.saves.direction_consoles_battery_save_players_plain", "output_name", conv.OutputName),
                    conv.Entry != null ? L10n.Msg.T("workbench.saves.battery_save_entry", "title", conv.Entry.Title, "id", conv.Entry.Id, "status", conv.Entry.Status) : null,
                    conv.OutputSha256 != null ? L10n.Msg.T("workbench.saves.sha_256_converted_file", "output_sha256", conv.OutputSha256) : null,
                    L10n.Msg.T("workbench.saves.conversion_report_beside_conversion_json_records")));
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
