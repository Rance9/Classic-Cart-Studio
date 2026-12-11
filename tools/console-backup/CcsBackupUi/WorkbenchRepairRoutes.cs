// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Backup Repair's routes for one backup file on this PC (CcsBackup.Repair): a second copy; for a backup that does not pass its check,
// rebuilding its table of contents, merging copies of it, repairing from other backups of the same console, supplying a startup software
// file and copying out what can still be saved; recovery data (PAR2 parity) to protect a complete backup, check it, rebuild from it, and
// the one-file copy with recovery data. Every route writes a new file or folder and never changes the original; each ends with the result
// in plain words, where it was saved, and the full report under Technical details. How each route works (part finder, pieces, PAR2) is
// under Technical details too. None of this touches a console (that is Console Rescue's job, and it changes the console).
using CcsBackup.Browse;
using CcsBackup.Engine;
using CcsBackup.Library;
using CcsBackup.Repair;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        partial void RepairActionsFor(BackupListEntry e, List<UIElement> into)
        {
            if (!File.Exists(e.Path ?? "")) return;
            var x = e;
            into.Add(B(L10n.Msg.T("workbench.repair_routes.copy_another_folder"), "Btn.Ghost", () =>
            {
                var dest = PickFolder(); if (dest == null) return;
                RunRepair(L10n.Msg.T("workbench.repair_routes.making_second_copy"), L10n.Msg.T("workbench.repair_routes.backup_file_copied_folder_chose_copy_read_back"), o => SecondCopy.Make(x.Path, dest, o));
            }));
            if (e.Status != BrowseStatus.Complete || e.Check == CheckState.Failed) into.Add(B(L10n.Msg.T("workbench.repair_routes.repair"), "Btn", () => ShowRepairRoutes(x)));
            if (e.Status == BrowseStatus.Complete) into.Add(B(L10n.Msg.T("workbench.repair_routes.recovery_data_2"), "Btn.Ghost", () => ShowParity(x)));
        }

        RepairOptions Options(CancellationTokenSource cts, ProgressView pv, string backupId) => new RepairOptions
        {
            Cancelled = () => cts.IsCancellationRequested,
            Progress = p => Dispatcher.BeginInvoke(new Action(() => pv.Update(p.Text ?? p.Phase, p.Done, p.Total))),
            RecordedSha256 = backupId == null ? null : RecordedIdentity.Find(settings, backupId)?.sha256,
            RecordedBytes = backupId == null ? -1 : RecordedIdentity.Find(settings, backupId)?.bytes ?? -1,
        };

        /// <summary>runs one repair route on this PC with its progress; its result page follows (unless the person has left the progress page)</summary>
        void RunRepair(string title, string note, Func<RepairOptions, RepairResult> work, string backupId = null)
        {
            var cts = new CancellationTokenSource();
            var pv = new ProgressView(this, title, note, L10n.Msg.T("workbench.window_shared.cancel"), () => cts.Cancel()); Show(pv.Panel, "progress");
            var opt0 = Options(cts, pv, backupId);
            Task.Run(() =>
            {
                try { return work(opt0); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is RepairException || ex is InvalidDataException) { return new RepairResult { Outcome = "failed", OutputPath = null, ReportText = ex.Message }; }
            }).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) { UpdateStatus(L10n.Msg.T("workbench.repair_routes.finished_problem", "is_faulted", (t.IsFaulted) ? "problem" : "value", "title", title, "outcome", !(t.IsFaulted) ? (object)(t.Result.Text ?? t.Result.Outcome) : "")); return; }
                ShowRepairResult(title, t.IsFaulted ? new RepairResult { Outcome = "failed", ReportText = t.Exception.GetBaseException().Message } : t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>a repair route's result: the outcome as the title, what it means in a sentence, the engine's summary, where the new file
        /// or folder was saved and where its report is; the whole report under Technical details</summary>
        void ShowRepairResult(string title, RepairResult r)
        {
            var o = r.Outcome;
            bool good = o == "repaired" || o == "copied" || o == "salvaged" || o == "not-needed";
            string head = o == "repaired" ? L10n.Msg.T("workbench.repair_routes.repaired_copy_made") : o == "copied" ? L10n.Msg.T("workbench.repair_routes.copy_made_checked") : o == "salvaged" ? L10n.Msg.T("workbench.repair_routes.files_copied_out") : o == "not-needed" ? L10n.Msg.T("workbench.repair_routes.nothing_needed_repairing")
                : o == "canceled" ? L10n.Msg.T("workbench.repair_routes.canceled") : o == "failed" ? L10n.Msg.T("workbench.repair_routes.repair_stopped_problem") : L10n.Msg.T("workbench.repair_routes.not_repaired");
            string first = o == "repaired" ? L10n.Msg.T("workbench.repair_routes.new_backup_file_made_pc_passed_full_check")
                : o == "copied" ? L10n.Msg.T("workbench.repair_routes.copy_backup_file_made_pc_read_back_full_matches")
                : o == "salvaged" ? L10n.Msg.T("workbench.repair_routes.files_still_match_recorded_checksums_copied_new")
                : o == "not-needed" ? L10n.Msg.T("workbench.repair_routes.backup_file_needed_no_repair_nothing_written")
                : o == "canceled" ? L10n.Msg.T("workbench.repair_routes.canceled_before_finished_nothing_making_kept")
                : L10n.Msg.T("workbench.repair_routes.no_new_backup_file_made_backup_file_only_read");
            var sp = SectionHead(head, first);
            var c = new StackPanel();
            c.Children.Add(T(title, Ty.Heading, true, false, new Thickness(0, 0, 0, 4)));
            // the engine's summary of what happened; a problem without a report (it stopped early) is described here and shown exactly below
            // (with a report, ReportText is where the report was saved, never the summary)
            var summary = r.Text ?? (r.Report != null ? null : o == "failed" ? L10n.Msg.T("workbench.repair_routes.stopped_problem_before_finished") : r.ReportText);
            if (summary != null) c.Children.Add(Note(summary, good ? "ok" : o == "canceled" ? "info" : "bad"));
            if (o == "failed" && r.Report == null) c.Children.Add(T(L10n.Msg.T("workbench.repair_routes.file_drive_not_connected_open_another_program"), Ty.Small, false, true));
            if (r.OutputPath != null) { c.Children.Add(T(o == "salvaged" ? L10n.Msg.T("workbench.window_shared.saved_folder") : L10n.Msg.T("workbench.window_shared.saved"), Ty.Small, false, true, new Thickness(0, 4, 0, 2))); c.Children.Add(PathText(r.OutputPath, 13)); }
            if (r.SameDrive == "same") c.Children.Add(Note(L10n.Msg.T("workbench.repair_routes.copy_same_physical_drive_backup_protects_against"), "warn"));
            else if (r.SameDrive == "unknown") c.Children.Add(Note(L10n.Msg.T("workbench.repair_routes.whether_copy_another_physical_drive_could_not"), "info"));
            if (r.RestorePoint) c.Children.Add(T(L10n.Msg.T("workbench.repair_routes.complete_backup_passed_full_check"), 12.5, false, true));
            var rep = r.Report;
            // what is known about the new file as a whole: the same bytes as the original file (its recorded checksum matches), a new file
            // whose every part is proven, or, without a recorded checksum of the original file, not known
            if (o == "repaired" && rep?.Output != null && rep.Output.Has("identical_to_original"))
            {
                var same = rep.Output["identical_to_original"] as bool?;
                c.Children.Add(T(same == true ? L10n.Msg.T("workbench.repair_routes.byte_byte_original_backup_file_checksum_equals")
                    : same == false ? L10n.Msg.T("workbench.repair_routes.every_part_matches_recorded_checksum_but_file")
                    : L10n.Msg.T("workbench.repair_routes.every_part_matches_recorded_checksum_whether"), 12.5, false, true, new Thickness(0, 2, 0, 4)));
            }
            if (rep != null && rep.Unrecoverable.Count > 0) c.Children.Add(Note(L10n.Msg.T("workbench.repair_routes.parts_could_not_recovered_report_below_lists", "rep", (rep.Unrecoverable.Count).ToString(), "count", rep.Unrecoverable.Count), "warn"));
            if (rep != null) foreach (var u in rep.Unknowns.Where(u => !u.StartsWith("Whether the new file is byte-for-byte", StringComparison.Ordinal)).Take(3)) c.Children.Add(Note(L10n.Msg.T("workbench.repair_routes.not_known", "value", u), "warn"));
            if (rep != null && r.ReportText != null) { c.Children.Add(T(L10n.Msg.T("workbench.repair_routes.report_saved_beside"), Ty.Small, false, true, new Thickness(0, 6, 0, 2))); c.Children.Add(PathText(r.ReportText, 12)); }
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), rep != null ? rep.ToText() : r.ReportText, rep != null && r.ReportJson != null ? L10n.Msg.T("workbench.repair_routes.same_report_json", "report_json", r.ReportJson) : null));
            sp.Children.Add(Card(c));
            var folder = r.OutputPath == null ? null : (Directory.Exists(r.OutputPath) ? r.OutputPath : Path.GetDirectoryName(r.OutputPath));
            var made = r.OutputPath;
            sp.Children.Add(Buttons((o == "repaired" || o == "copied") && r.RestorePoint && made != null && File.Exists(made) ? B(o == "repaired" ? L10n.Msg.T("workbench.repair_routes.browse_repaired_backup") : L10n.Msg.T("workbench.repair_routes.browse_copy"), "Btn.Primary", () => OpenBrowse(made, false)) : null,
                folder != null && Directory.Exists(folder) ? B(L10n.Msg.T("workbench.window_shared.open_folder_2"), "Btn", () => { try { System.Diagnostics.Process.Start("explorer.exe", "\"" + folder + "\""); } catch { } }) : null, BackToFiles()));
            Show(sp, "repair-result");
        }

        void ShowRepairRoutes(BackupListEntry e)
        {
            List<BackupListEntry> all; try { all = BackupList.List(Reload()); } catch (Exception) { all = new List<BackupListEntry>(); }
            var copies = all.Where(x => x.BackupId == e.BackupId && x.Path != e.Path && File.Exists(x.Path ?? "")).ToList();
            var donors = all.Where(x => x.ConsoleTag == e.ConsoleTag && x.BackupId != e.BackupId && x.Status == BrowseStatus.Complete && File.Exists(x.Path ?? "")).ToList();
            var folder = Path.GetDirectoryName(e.Path);
            var sp = SectionHead(L10n.Msg.T("workbench.repair_routes.repair_backup"), L10n.Msg.T("workbench.repair_routes.ways_make_repaired_copy_backup_file_pc_each_one"));
            var which = new StackPanel();
            which.Children.Add(T(L10n.Msg.T("workbench.repair_routes.backup_heading", "case", (e.MadeUtc != null ? "dated" : "undated") + (e.ConsoleTag != null ? (e.Simulated ? "_simulated" : "_console") : ""), "date", e.MadeUtc != null ? e.MadeUtc.Value.ToLocalTime().ToString("MMMM d, yyyy 'at' h:mm tt", En) : "", "tag", e.ConsoleTag), Ty.Body, true, false, new Thickness(0, 0, 0, 2)));
            which.Children.Add(PathText(e.Path, 13));
            which.Children.Add(T(L10n.Msg.T("workbench.repair_routes.new_files_saved_beside_same_folder_copy_out_asks"), Ty.Small, false, true, new Thickness(0, 4, 0, 0)));
            var wc = Card(which, 16); wc.Margin = new Thickness(0, 0, 0, 14); sp.Children.Add(wc);
            var c = CardGrid(280, 2);
            void Route(string title, string text, string button, Action go, bool enabled = true, string why = null)
            {   // one way to repair: what it does, why it cannot be used here (when it cannot), and its button at the bottom of the card
                var g = new Grid(); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                g.Children.Add(T(title, 15, true, false, new Thickness(0, 0, 0, 6)));
                var body = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; body.Children.Add(T(text, 13, false, true));
                if (!enabled && why != null) body.Children.Add(T(why, 12.5, false, false, new Thickness(0, 4, 0, 0)));
                Grid.SetRow(body, 1); g.Children.Add(body);
                var b = B(button.Trim(), "Btn", go, enabled); b.Margin = new Thickness(0); Grid.SetRow(b, 2); g.Children.Add(b);
                var card = Card(g, 18); card.Margin = new Thickness(0); c.Children.Add(card);
            }
            Route(L10n.Msg.T("workbench.repair_routes.rebuild_table_contents"), L10n.Msg.T("workbench.repair_routes.backup_whose_end_cut_off_whose_list_parts"), L10n.Msg.T("workbench.repair_routes.rebuild"),
                  () => RunRepair(L10n.Msg.T("workbench.window_shared.rebuilding_table_contents"), L10n.Msg.T("workbench.window_shared.every_part_checked_against_recorded_checksums"), o => ZipIndexRecovery.Run(e.Path, folder, o), e.BackupId));
            Route(L10n.Msg.T("workbench.repair_routes.merge_another_copy_backup"), L10n.Msg.T("workbench.repair_routes.when_two_copies_damaged_different_places_intact"), L10n.Msg.T("workbench.repair_routes.merge", "case", (copies.Count == 0) ? (copies.Count == 1) ? "empty_y" : "empty_ies" : (copies.Count == 1) ? "other_copyies_y" : "other_copyies_ies", "count", !(copies.Count == 0) ? (object)((copies.Count).ToString()) : ""),
                  () => RunRepair(L10n.Msg.T("workbench.repair_routes.merging_copies"), L10n.Msg.T("workbench.repair_routes.each_piece_comes_copy_whose_piece_matches"), o => Merge.Run(new[] { e.Path }.Concat(copies.Select(x => x.Path)).ToList(), folder, o), e.BackupId),
                  copies.Count > 0, L10n.Msg.T("workbench.repair_routes.no_other_copy_backup_found_backup_locations"));
            Route(L10n.Msg.T("workbench.repair_routes.repair_other_backups_console"), L10n.Msg.T("workbench.repair_routes.pieces_byte_byte_same_another_backup_console"), L10n.Msg.T("workbench.repair_routes.repair_2", "case", (donors.Count == 0) ? (donors.Count == 1) ? "empty_empty" : "empty_s" : (donors.Count == 1) ? "other_backups_empty" : "other_backups_s", "count", !(donors.Count == 0) ? (object)((donors.Count).ToString()) : ""),
                  () => RunRepair(L10n.Msg.T("workbench.repair_routes.repairing_other_backups"), L10n.Msg.T("workbench.repair_routes.only_pieces_whose_checksums_match_damaged"), o => Donor.Run(e.Path, donors.Select(x => x.Path).ToList(), folder, o, copies.Select(x => x.Path).ToList()), e.BackupId),
                  donors.Count > 0, L10n.Msg.T("workbench.repair_routes.no_other_complete_backup_console_found_backup"));
            Route(L10n.Msg.T("workbench.repair_routes.copy_out_still_saved"), L10n.Msg.T("workbench.repair_routes.when_cannot_repaired_every_file_whose_checksum"), L10n.Msg.T("workbench.repair_routes.copy_out"), () =>
            {
                var dest = PickFolder(); if (dest == null) return;
                RunRepair(L10n.Msg.T("workbench.window_shared.copying_out_saved"), L10n.Msg.T("workbench.window_shared.only_files_whose_recorded_checksums_still_match"), o => { using (var s = Salvage.Survey(new[] { e.Path }.Concat(copies.Select(x => x.Path)).ToList(), o)) return Salvage.Export(s, dest, o, i => i.Exportable); }, e.BackupId);
            });
            Route(L10n.Msg.T("workbench.repair_routes.supply_startup_software_file"), L10n.Msg.T("workbench.repair_routes.when_consoles_startup_software_saved_backup"), L10n.Msg.T("workbench.repair_routes.supply_file"),
                  () => ShowSupply(e, copies.Select(x => x.Path).ToList()));
            if (File.Exists(Parity.IndexOf(e.Path))) Route(L10n.Msg.T("workbench.repair_routes.rebuild_recovery_data"), L10n.Msg.T("workbench.repair_routes.backup_recovery_data_beside_damaged_blocks"), L10n.Msg.T("workbench.repair_routes.rebuild_recovery_data_2"), () => RunParity(L10n.Msg.T("workbench.repair_routes.rebuilding_recovery_data"), (p, ct) => Parity.Rebuild(e.Path, p, ct)), Par2Native.Available, ParityUnavailableText);
            sp.Children.Add(c);
            sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"),
                L10n.Msg.T("workbench.repair_routes.rebuild_table_contents_parts_found_through"),
                L10n.Msg.T("workbench.repair_routes.merge_repair_other_backups_every_1_048_576_byte"),
                L10n.Msg.T("workbench.repair_routes.new_file_written_as", "pattern", "<name> (repaired <date>).zip.partial"),
                L10n.Msg.T("workbench.repair_routes.copy_out_every_part_file_checked_against"),
                L10n.Msg.T("workbench.repair_routes.supply_startup_software_file_file_accepted_only"),
                File.Exists(Parity.IndexOf(e.Path)) ? L10n.Msg.T("workbench.repair_routes.recovery_data_par2_parity_beside_backup_volume", "file_name", Path.GetFileName(Parity.IndexOf(e.Path))) : null,
                L10n.Msg.T("workbench.repair_routes.backup_backup_id", "backup_id_case", (e.BackupId != null) ? "backup_id" : "empty", "path", e.Path, "backup_id", (e.BackupId != null) ? (object)(e.BackupId) : "")));
            sp.Children.Add(Buttons(BackToFiles()));
            Show(sp, "repair-routes");
        }

        /// <summary>Supply a startup software file: the backup's recorded startup software parts are checked first (only read), then each
        /// damaged or missing one can be given a file from this PC; the engine accepts a file only when it is byte-for-byte that part as
        /// recorded (KernelSupply) and makes a new backup file.</summary>
        void ShowSupply(BackupListEntry e, List<string> copies)
        {
            var cts = new CancellationTokenSource();
            var pv = new ProgressView(this, L10n.Msg.T("workbench.window_shared.checking_backup_file"), L10n.Msg.T("workbench.repair_routes.startup_software_parts_checked_against_backups"), L10n.Msg.T("workbench.window_shared.cancel"), () => cts.Cancel()); Show(pv.Panel, "progress");
            var o = new RepairOptions { Cancelled = () => cts.IsCancellationRequested, Progress = p => Dispatcher.BeginInvoke(new Action(() => pv.Update(p.Text ?? p.Phase, p.Done, p.Total))) };
            Task.Run(() => KernelSupply.Parts(e.Path, copies, o)).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) return;
                ShowSupplyParts(e, copies, t.IsFaulted ? new SupplySurvey { Problem = t.Exception.GetBaseException().Message } : t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ShowSupplyParts(BackupListEntry e, List<string> copies, SupplySurvey sv)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.repair_routes.supply_startup_software_file_2"), L10n.Msg.T("workbench.repair_routes.fill_damaged_missing_startup_software_part"));
            sp.Children.Add(T(L10n.Msg.T("workbench.repair_routes.file_used_only_exactly_size_checksum_backup"), Ty.Text, false, true, new Thickness(0, -8, 0, 8)));
            var at = PathText(e.Path, 13); at.Margin = new Thickness(0, 0, 0, 14); sp.Children.Add(at);
            var back = B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", () => ShowRepairRoutes(e));
            if (sv.Problem != null) { sp.Children.Add(Note(sv.Problem, "bad")); sp.Children.Add(Buttons(back)); Show(sp, "supply"); return; }
            var chosen = new Dictionary<string, TextBox>();
            foreach (var part in sv.Parts)
            {
                var c = new StackPanel(); var pt = part;
                c.Children.Add(T(part.Name, 15, true, false, new Thickness(0, 0, 0, 6)));
                c.Children.Add(KeyValues((L10n.Msg.T("workbench.window_shared.condition"), part.State == "intact" ? L10n.Msg.T("workbench.repair_routes.intact_nothing_supply") : part.State == "damaged" ? L10n.Msg.T("workbench.repair_routes.damaged_every_copy") : L10n.Msg.T("workbench.repair_routes.missing_every_copy")),
                    (L10n.Msg.T("workbench.window_shared.size"), L10n.Msg.T("workbench.repair_routes.bytes", "size", Units.Gb(part.Size), "size_2", part.Size))));
                if (part.Needed)
                {
                    var box = new TextBox { IsReadOnly = true }; chosen[part.Member] = box;
                    c.Children.Add(Field(L10n.Msg.T("workbench.repair_routes.file_use_must_exactly_size_sha_256_under"), box, B(L10n.Msg.T("workbench.window_shared.choose"), "Btn.Ghost", () =>
                    {
                        var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.repair_routes.choose_file", "name", pt.Name.ToLowerInvariant()), null, L10n.Msg.T("workbench.window_shared.all_files") + "|*.*", "repair-part");
                        if (chosenFile != null) box.Text = chosenFile;
                    })));
                }
                c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.repair_routes.part", "member", part.Member), L10n.Msg.T("workbench.window_shared.sha_256", "sha256", part.Sha256), L10n.Msg.T("workbench.repair_routes.size_bytes", "size", part.Size)));
                sp.Children.Add(Card(c));
            }
            if (!sv.Parts.Any(p => p.Needed)) { sp.Children.Add(Note(L10n.Msg.T("workbench.repair_routes.every_startup_software_part_backup_intact"), "ok")); sp.Children.Add(Buttons(back)); Show(sp, "supply"); return; }
            var folder = Path.GetDirectoryName(e.Path);
            sp.Children.Add(T(L10n.Msg.T("workbench.repair_routes.new_backup_file_saved_beside_one_same_folder"), Ty.Small, false, true));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.repair_routes.make_repaired_backup"), "Btn.Primary", () =>
            {
                var list = chosen.Where(kv => kv.Value.Text.Length > 0).Select(kv => (kv.Key, kv.Value.Text)).ToList();
                if (list.Count == 0) { Tell(L10n.Msg.T("workbench.repair_routes.choose_file_first"), L10n.Msg.T("workbench.repair_routes.choose_file_damaged_missing_part_first")); return; }
                RunRepair(L10n.Msg.T("workbench.repair_routes.supplying_startup_software_file"), L10n.Msg.T("workbench.repair_routes.each_file_chose_checked_against_backups_own"), o => KernelSupply.Run(e.Path, list, folder, o, copies), e.BackupId);
            }), back));
            Show(sp, "supply");
            // files chosen here are not lost silently when the person opens another page
            LeaveGuard(() => !chosen.Values.Any(b => b.Text.Length > 0) ? null : L10n.Msg.T("workbench.repair_routes.files_chose_repaired_backup_not_made_yet"),
                       L10n.Msg.T("workbench.repair_routes.files_chose_not_been_used_yet_leave_setup_they"), null, L10n.Msg.T("workbench.window_shared.leave_setup"));
        }

        /// <summary>why recovery data cannot be made, checked or used in this copy, in plain words (the exact reason under Technical details)</summary>
        static string ParityUnavailableText => L10n.Msg.T("workbench.repair_routes.recovery_data_cannot_made_checked_used_copy");

        void RunParity(string title, Func<Action<string, long, long>, CancellationToken, ParityResult> work)
        {
            var cts = new CancellationTokenSource();
            var pv = new ProgressView(this, title, L10n.Msg.T("workbench.repair_routes.backup_file_only_read_anything_new_written"), L10n.Msg.T("workbench.window_shared.cancel"), () => cts.Cancel()); Show(pv.Panel, "progress");
            Task.Run(() => work((s, d, t) => Dispatcher.BeginInvoke(new Action(() => pv.Update(s, d, t))), cts.Token)).ContinueWith(t =>
            {
                var r = t.IsFaulted ? new ParityResult { Text = t.Exception.GetBaseException().Message } : t.Result;
                if (page.Content != pv.Panel) { UpdateStatus(L10n.Msg.T("workbench.repair_routes.finished_done", "ok", (r.Ok) ? "done" : "did_not", "title", title)); return; }
                var (okTitle, notTitle) = ParityTitles(title);
                var sp = SectionHead(r.Ok ? okTitle : notTitle, L10n.Msg.T("workbench.repair_routes.finished_pc_files_read_unchanged", "ok", (r.Ok) ? "finished_pc" : "did_not"));
                var c = new StackPanel();
                bool missing = !r.Ok && !Par2Native.Available && r.Text != null && r.Text == Par2Native.UnavailableReason;   // the library is not in this copy: said plainly, the exact reason below
                c.Children.Add(Note(t.IsFaulted ? L10n.Msg.T("workbench.repair_routes.stopped_problem_before_finished") : missing ? ParityUnavailableText : r.Text ?? "", r.Ok ? "ok" : "bad"));
                if (r.OutputPath != null) { c.Children.Add(T(L10n.Msg.T("workbench.window_shared.saved"), Ty.Small, false, true, new Thickness(0, 4, 0, 2))); c.Children.Add(PathText(r.OutputPath, 13)); }
                c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), t.IsFaulted || missing ? r.Text : null,
                    r.Report != null ? L10n.Msg.T("workbench.repair_routes.blocks_bytes_recovery_blocks_recovery_data", "source_blocks", (r.Report.SourceBlocks).ToString(), "block_size", r.Report.BlockSize, "recovery_blocks", (r.Report.RecoveryBlocks).ToString(), "size", Units.Gb(r.Report.ParityBytes)) : null,
                    r.RecordPath != null ? L10n.Msg.T("workbench.repair_routes.settings_recorded", "record_path", r.RecordPath) : null, L10n.Msg.T("workbench.repair_routes.recovery_data_par2_parity")));
                sp.Children.Add(Card(c)); sp.Children.Add(Buttons(BackToFiles("Btn")));
                Show(sp, "parity-result");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>a recovery-data task's result titles: done, and not done</summary>
        static (string, string) ParityTitles(string title)
        {
            switch (title)
            {
                case "Making Recovery Data": return (L10n.Msg.T("workbench.repair_routes.recovery_data_made"), L10n.Msg.T("workbench.repair_routes.recovery_data_not_made"));
                case "Checking Against the Recovery Data": return (L10n.Msg.T("workbench.repair_routes.backup_matches_recovery_data"), L10n.Msg.T("workbench.repair_routes.backup_does_not_match_recovery_data"));
                case "Rebuilding from the Recovery Data": return (L10n.Msg.T("workbench.repair_routes.rebuilt_recovery_data"), L10n.Msg.T("workbench.repair_routes.not_rebuilt"));
                case "Making a One-File Copy": return (L10n.Msg.T("workbench.repair_routes.one_file_copy_made"), L10n.Msg.T("workbench.repair_routes.one_file_copy_not_made"));
                case "Unpacking the One-File Copy": return (L10n.Msg.T("workbench.repair_routes.one_file_copy_unpacked"), L10n.Msg.T("workbench.repair_routes.one_file_copy_not_unpacked"));
                default: return (L10n.Msg.T("workbench.repair_routes.done", "title", title), L10n.Msg.T("workbench.repair_routes.not_done", "title", title));
            }
        }

        void ShowParity(BackupListEntry e)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.repair_routes.recovery_data_backup"), L10n.Msg.T("workbench.repair_routes.make_check_use_recovery_data_backup_file_pc"));
            { var at = PathText(e.Path, 13); at.Margin = new Thickness(0, 0, 0, 12); sp.Children.Add(at); }
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.repair_routes.backup_itself_only_read_new_files_written_beside"), 13, false, true, new Thickness(0, 0, 0, 12)));
            string why = Par2Native.Available ? null : L10n.Msg.T("workbench.repair_routes.why_not_available", "unavailable_reason_case", (Par2Native.UnavailableReason != null) ? "value" : "parity_not", "unavailable_reason", (Par2Native.UnavailableReason != null) ? (object)(Par2Native.UnavailableReason) : "");
            if (why != null) c.Children.Add(Note(ParityUnavailableText, "warn"));
            var has = File.Exists(Parity.IndexOf(e.Path));
            if (has)
            {
                var files = Parity.FilesOf(e.Path);
                c.Children.Add(T(L10n.Msg.T("workbench.repair_routes.backup_recovery_data_beside_files", "count", (files.Count).ToString(), "count_2", files.Count), 13, true));
                c.Children.Add(Buttons(B(L10n.Msg.T("workbench.repair_routes.check_against_recovery_data"), "Btn", () => RunParity(L10n.Msg.T("workbench.repair_routes.checking_against_recovery_data"), (p, ct) => Parity.Check(e.Path, p, ct)), Par2Native.Available),
                                       B(L10n.Msg.T("workbench.repair_routes.make_one_file_copy_recovery_data"), "Btn.Ghost", () => { var dest = PickFolder(); if (dest != null) RunParity(L10n.Msg.T("workbench.repair_routes.making_one_file_copy"), (p, ct) => Parity.MakeTransport(e.Path, dest, p, ct)); }, Par2Native.Available)));
                c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), new object[] { why, L10n.Msg.T("workbench.repair_routes.recovery_data_par2_parity_index_file_volume", "file_name", Path.GetFileName(Parity.RecordOf(e.Path))) }.Concat(files.Select(f => (object)Path.GetFileName(f))).ToArray()));
            }
            else
            {
                var pct = new ComboBox { MinWidth = 140 }; foreach (var n in new[] { 5, 10, 20, 30 }) pct.Items.Add(new ComboBoxItem { Content = n + "%", Tag = n, IsSelected = n == 10 });
                System.Windows.Automation.AutomationProperties.SetName(pct, L10n.Msg.T("workbench.repair_routes.how_much_recovery_data"));
                c.Children.Add(T(L10n.Msg.T("workbench.repair_routes.how_much_recovery_data_about_share_backups_size"), 13, false, false, new Thickness(0, 0, 0, 6)));
                c.Children.Add(FieldRow((L10n.Msg.T("workbench.repair_routes.recovery_data"), pct, 160)));
                c.Children.Add(Buttons(B(L10n.Msg.T("workbench.repair_routes.make_recovery_data"), "Btn.Primary", () => { var n = (int)((ComboBoxItem)pct.SelectedItem).Tag; RunParity(L10n.Msg.T("workbench.repair_routes.making_recovery_data"), (p, ct) => Parity.Protect(e.Path, n, p, ct)); }, Par2Native.Available)));
                c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), why, L10n.Msg.T("workbench.repair_routes.recovery_data_par2_parity_made_only_backup", "file_name", Path.GetFileName(Parity.IndexOf(e.Path)), "file_name_2", Path.GetFileName(Parity.RecordOf(e.Path)))));
            }
            sp.Children.Add(Card(c));
            var u = new StackPanel(); u.Children.Add(T(L10n.Msg.T("workbench.repair_routes.unpack_one_file_copy"), 15, true));
            u.Children.Add(T(L10n.Msg.T("workbench.repair_routes.one_file_copy_made_here_holds_backup_recovery"), 13, false, true));
            u.Children.Add(Buttons(B(L10n.Msg.T("workbench.repair_routes.unpack_one_file_copy_2"), "Btn.Ghost", () =>
            {
                var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.repair_routes.open_one_file_copy_recovery_data"), null, L10n.Msg.T("workbench.repair_routes.one_file_copy_recovery_data_zip") + "|*.zip", "one-file-copy"); if (chosenFile == null) return;
                var dest = PickFolder(); if (dest == null) return;
                RunParity(L10n.Msg.T("workbench.repair_routes.unpacking_one_file_copy"), (p, ct) => Parity.Unpack(chosenFile, dest, p, ct));
            })));
            u.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.repair_routes.one_file_copy_holds", "backup_part", "backup/<name>.zip", "parity_part", "parity/<its .par2 files>"), L10n.Msg.T("workbench.repair_routes.unpacking_never_writes_over_file_part_damaged")));
            sp.Children.Add(Card(u));
            sp.Children.Add(Buttons(BackToFiles()));
            Show(sp, "parity");
        }
    }
}
