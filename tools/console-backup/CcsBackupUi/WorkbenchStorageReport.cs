// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Backup Browser -> Storage (the fourth view of an opened backup): how the console's data storage was used when the backup was made, from
// the backup alone (CcsBackup.Browse.StorageReport): what the storage's own header recorded (total, free, the reserve), every stored file
// counted once (hard links once), by type and by who added them, CCS HOME's copy in use and the earlier copies kept beside it, the largest
// files, and the backup file's own parts apart (the backup's size is not the console's storage). A damaged or incomplete backup says its
// figures are partial. Export Report writes a plain text report the export's way (a new folder, the file read back and checked). Nothing
// here changes the backup or any console: this view only reports. Its row of pictures for the Sega Mini menu offers the separate, reviewed
// clean-up (WorkbenchSega.cs), which is a console task of its own.
using CcsBackup.Browse;
using CcsBackup.Engine;
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        static readonly CultureInfo StorageEn = CultureInfo.GetCultureInfo("en-US");
        static string Sz(long? b) => b == null ? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.not_known") : Units.Gb(b.Value);

        /// <summary>a two-column table of figures: a label and a value, each value with its exact bytes in its tooltip</summary>
        Grid Figures(params (string label, long? bytes, string note)[] rows)
        {
            var g = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < rows.Length; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = T(rows[i].label + (rows[i].note != null ? " (" + rows[i].note + ")" : ""), Ty.Text, false, false, new Thickness(0, 3, 16, 3));
                var v = T(Sz(rows[i].bytes), Ty.Text, true, false, new Thickness(0, 3, 0, 3)); v.TextAlignment = TextAlignment.Right;
                if (rows[i].bytes != null) v.ToolTip = L10n.Msg.T("workbench.ccs_backup_ui_storage_report.bytes", "bytes", rows[i].bytes.Value);
                Grid.SetRow(l, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1); g.Children.Add(l); g.Children.Add(v);
                if (i > 0) { var line = new Border { BorderBrush = Res<Brush>("B.Line"), BorderThickness = new Thickness(0, 1, 0, 0) }; Grid.SetRow(line, i); Grid.SetColumnSpan(line, 2); g.Children.Add(line); }
            }
            return g;
        }

        /// <summary>the Storage view of the open backup</summary>
        UIElement StorageView(BackupContents c)
        {
            var sp = new StackPanel();
            StorageReport r;
            try { r = StorageReport.Build(c, earlierKeep: settings.EarlierHomeKeep); }
            catch (Exception ex) when (ex is System.IO.IOException || ex is InvalidOperationException || ex is CcsBackup.Ext4.Ext4Exception)
            { sp.Children.Add(Note(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.storage_figures_could_not_worked_out_backup", "error", ex.Message), "bad")); return sp; }
            sp.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.how_consoles_data_storage_used_when_backup_made"), Ty.Body, false, true, new Thickness(0, 0, 0, 10)));
            if (r.Partial) sp.Children.Add(Note(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.these_figures_partial_not_exact_total", "join", string.Join(" ", r.PartialWhy)), "warn"));
            var head = new StackPanel();
            head.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.data_storage"), Ty.CardTitle, true));
            head.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.own_file_system_header_recorded_when_backup_made"), Ty.Small, false, true));
            head.Children.Add(Figures((L10n.Msg.T("workbench.ccs_backup_ui_storage_report.total"), r.Total, null), (L10n.Msg.T("workbench.ccs_backup_ui_storage_report.available_outside_reserve"), r.Available, null), (L10n.Msg.T("workbench.ccs_backup_ui_storage_report.kept_reserve_system"), r.Reserved, L10n.Msg.T("workbench.ccs_backup_ui_storage_report.part_free_space_not_used_files")), (L10n.Msg.T("workbench.ccs_backup_ui_storage_report.use"), r.Used, null)));
            sp.Children.Add(Card(head, 18));
            var files = new StackPanel();
            files.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.files"), Ty.CardTitle, true));
            files.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.stored_file_each_counted_once_more_name_same", "extra_names_case", (r.ExtraNames > 0) ? "more_name" : "empty", "files", r.Files, "extra_names", (r.ExtraNames > 0) ? (object)(r.ExtraNames) : ""), Ty.Small, false, true));
            files.Children.Add(Figures((L10n.Msg.T("workbench.ccs_backup_ui_storage_report.length"), r.Bytes, null), (L10n.Msg.T("workbench.ccs_backup_ui_storage_report.space_allocated_them"), r.Allocated, r.EstimatedFiles > 0 ? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.partly_estimated") : L10n.Msg.T("workbench.ccs_backup_ui_storage_report.measured_backup")),
                (L10n.Msg.T("workbench.ccs_backup_ui_storage_report.folders_links"), r.FolderAllocated, null), (L10n.Msg.T("workbench.ccs_backup_ui_storage_report.file_systems_own_records_journal"), r.OtherUse, null)));
            sp.Children.Add(Card(files, 18));
            UIElement Table(string title, string sub, System.Collections.Generic.IEnumerable<StorageReport.Row> rows)
            {
                var t = new StackPanel(); t.Children.Add(T(title, Ty.CardTitle, true)); if (sub != null) t.Children.Add(T(sub, Ty.Small, false, true));
                t.Children.Add(Figures(rows.Select(x => (x.Label + " (" + x.Files.ToString("N0", StorageEn) + " file" + (x.Files == 1 ? "" : "s") + ")", (long?)x.Allocated, x.Estimated > 0 ? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.partly_estimated") : null)).ToArray()));
                return Card(t, 18);
            }
            sp.Children.Add(Table(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.type"), null, r.Categories));
            sp.Children.Add(Table(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.who_added_them"), L10n.Msg.T("workbench.ccs_backup_ui_storage_report.saves_settings_consoles_own_games_count_consoles"), r.Owners));
            var home = new StackPanel(); home.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.ccs_home_console"), Ty.CardTitle, true));
            if (r.HomeCopies.Count == 0) home.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.backup_holds_no_ccs_home_copy"), Ty.Text, false, true));
            else
            {
                home.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.copy_use_earlier_copies_kept_beside_backup_holds"), Ty.Small, false, true));
                string When(string u) => DateTime.TryParseExact(u ?? "", "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
                    ? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.installed", "to_local_time", t.ToLocalTime().ToString("MMMM d, yyyy", StorageEn)) : L10n.Msg.T("workbench.ccs_backup_ui_storage_report.date_not_known");
                var hf = Figures(r.HomeCopies.Select(h => ((h.Games != null ? L10n.Msg.T(h.InUse ? "workbench.ccs_backup_ui_storage_report.home_in_use_games" : "workbench.ccs_backup_ui_storage_report.home_earlier_games", "name", h.Collection ?? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.name_not_known"), "count", h.Games.Value)
                        : L10n.Msg.T("workbench.ccs_backup_ui_storage_report.home_copy", "state", h.InUse ? "in_use" : "earlier", "name", h.Collection ?? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.name_not_known")))
                    + " · " + When(h.Installed) + " · " + L10n.Msg.T("workbench.ccs_backup_ui_storage_report.size_long", "size", Sz(h.Bytes)) + (h.Named == "yes" ? " · " + L10n.Msg.T("workbench.ccs_backup_ui_storage_report.named_by_original_menu") : ""), (long?)h.Allocated, (string)null)).ToArray());
                SetNoTerms(hf, true); home.Children.Add(hf);
                var nu = r.NextHomeUpdate();
                if (nu != null)
                {
                    var rm = nu.Remove;
                    home.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.next_update"), Ty.Body, true, false, new Thickness(0, 10, 0, 2)));
                    home.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.update_size_copy_use_keeping_no_earlier_version", "case", (r.EarlierKeep == 0) ? (r.EarlierKeep == 1) ? "no_earlier_one_earlier" : "no_earlier_earlier_versions" : (r.EarlierKeep == 1) ? "one_earlier_one_earlier" : "one_earlier_earlier_versions", "earlier_keep", !(r.EarlierKeep == 0) && !(r.EarlierKeep == 1) ? (object)(r.EarlierKeep.ToString(StorageEn)) : ""), Ty.Small, false, true));
                    home.Children.Add(Figures((L10n.Msg.T("workbench.ccs_backup_ui_storage_report.needed_while_both_peak"), nu.Peak, null), (L10n.Msg.T("workbench.ccs_backup_ui_storage_report.available_storage_when_backup_made"), nu.Available, null),
                        (L10n.Msg.T("workbench.ccs_backup_ui_storage_report.needed_after_update"), nu.Steady, rm.Count == 0 ? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.nothing_removed") : L10n.Msg.T("workbench.ccs_backup_ui_storage_report.earlier_versions_removed", "count", (rm.Count).ToString(), "count_2", rm.Count))));
                    var stt = nu.Status;
                    home.Children.Add(Note(stt == "fits" ? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.would_fit") : stt == "near" ? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.would_fit_little_room_spare") : stt == "over-at-peak" ? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.would_not_fit_while_both_copies_though_would_fit") : stt == "over" ? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.would_not_fit") : L10n.Msg.T("workbench.ccs_backup_ui_storage_report.not_known_backup_does_not_record_enough_storage"),
                        stt == "fits" ? "ok" : stt == "near" ? "warn" : stt == "unconfirmed" ? "warn" : "bad"));
                }
            }
            sp.Children.Add(Card(home, 18));
            if (r.Sega.Eligible.Count > 0 || r.Sega.Kept.Count > 0)
            {
                var sg = new StackPanel(); sg.Children.Add(T(SegaPictures.Title, Ty.CardTitle, true));
                sg.Children.Add(T(SegaPictures.Explanation, Ty.Text, false, true));
                var rbo = r.SegaAccount?["removed_bytes"]; var removed = rbo != null ? Convert.ToInt64(rbo, CultureInfo.InvariantCulture) : (long?)null;
                if (r.Sega.Eligible.Count > 0)
                    sg.Children.Add(Figures((L10n.Msg.T("workbench.ccs_backup_ui_storage_report.pictures_workbench_remove", "sega", r.Sega.Eligible.Count), r.Sega.Bytes, L10n.Msg.T("workbench.ccs_backup_ui_storage_report.length_2")),
                        (L10n.Msg.T("workbench.ccs_backup_ui_storage_report.space_removing_them_would_give_back"), removed, L10n.Msg.T("workbench.ccs_backup_ui_storage_report.each_file_once")),
                        (L10n.Msg.T("workbench.ccs_backup_ui_storage_report.available_afterwards"), r.Available != null && removed != null ? r.Available + removed : null, null)));
                else sg.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.none_them_removed_workbench"), Ty.Text, false, true));
                if (r.Sega.Eligible.Count > 0) { var ef = Details(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.files_2", "sega", r.Sega.Eligible.Count), r.Sega.Eligible.Select(x => (object)(x.Path + " · " + Units.Gb(x.Bytes))).ToArray()); SetNoTerms(ef, true); sg.Children.Add(ef); }
                if (r.Sega.Kept.Count > 0) { var kf = Details(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.pictures_kind_stay", "sega", r.Sega.Kept.Count), r.Sega.Kept.Select(x => (object)(x.entry.ImagePath.Substring(1) + ": " + x.why)).ToArray()); SetNoTerms(kf, true); sg.Children.Add(kf); }
                sg.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.removing_them_optional_consoles_list_made_again", "recreated", SegaPictures.Recreated), Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
                if (r.Sega.Eligible.Count > 0) sg.Children.Add(Buttons(B(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.remove_console"), "Btn", () => ShowSegaPictures())));
                sp.Children.Add(Card(sg, 18));
            }
            var big = new StackPanel(); big.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.largest_files"), Ty.CardTitle, true));
            var bf = Figures(r.Largest.Select(e => (e.DisplayPath, (long?)r.AllocationOf(e), e.Allocated >= 0 ? (string)null : "estimated")).ToArray()); SetNoTerms(bf, true);
            big.Children.Add(bf); sp.Children.Add(Card(big, 18));
            var parts = new StackPanel(); parts.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.backup_files_own_parts"), Ty.CardTitle, true));
            parts.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.they_hold_consoles_storage_areas_together_they", "nested_files", (r.NestedFiles > 0) ? "files_inside" : "empty"), Ty.Small, false, true));
            var pf = Figures(r.Parts.Select(p => (p.Name, (long?)p.Bytes, (string)null)).ToArray()); SetNoTerms(pf, true); parts.Children.Add(pf);
            sp.Children.Add(Card(parts, 18));
            var result = new StackPanel();
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.export_report"), "Btn", () =>
            {
                var q = new ExportRequest { FolderName = StorageReport.DefaultFolderName };
                if (!ChooseExportTarget(q, L10n.Msg.T("workbench.ccs_backup_ui_storage_report.export_report_2"), L10n.Msg.T("workbench.ccs_backup_ui_storage_report.figures_saved_text_file_new_folder"))) return;
                var x = StorageReport.Export(r, q.Destination, q.FolderName);
                result.Children.Clear();
                result.Children.Add(x.Ok ? Note(L10n.Msg.T("workbench.ccs_backup_ui_storage_report.report_saved_read_back", "manifest_path", x.ManifestPath), "ok") : Note(x.Problem ?? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.report_not_saved"), "bad"));
            })));
            sp.Children.Add(result);
            sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"),
                L10n.Msg.T("workbench.ccs_backup_ui_storage_report.totals_line", "total", r.Total.HasValue ? L10n.Msg.Number(L10n.Msg.Locale, r.Total.Value) : L10n.Msg.T("workbench.ccs_backup_ui_storage_report.value_not_known"), "free", r.Free.HasValue ? L10n.Msg.Number(L10n.Msg.Locale, r.Free.Value) : L10n.Msg.T("workbench.ccs_backup_ui_storage_report.value_not_known"), "reserve", r.Reserved.HasValue ? L10n.Msg.Number(L10n.Msg.Locale, r.Reserved.Value) : L10n.Msg.T("workbench.ccs_backup_ui_storage_report.value_not_known"), "block", r.Block.HasValue ? L10n.Msg.Number(L10n.Msg.Locale, r.Block.Value) : L10n.Msg.T("workbench.ccs_backup_ui_storage_report.value_not_known")),
                L10n.Msg.T("workbench.ccs_backup_ui_storage_report.files_bytes_long_bytes_allocated_each_files_own", "bytes", r.Bytes, "allocated", r.Allocated, "estimated_files", r.EstimatedFiles),
                L10n.Msg.T("workbench.ccs_backup_ui_storage_report.checksums_recorded_when_backup_made_file_worked", "hash_recorded", r.HashRecorded, "hash_other", r.HashOther),
                r.HomeCurrent != null ? L10n.Msg.T("workbench.ccs_backup_ui_storage_report.ccs_homes_pointer_pkg_current_names", "home_current", r.HomeCurrent) : L10n.Msg.T("workbench.ccs_backup_ui_storage_report.no_ccs_home_pointer_pkg_current_backup"),
                L10n.Msg.T("workbench.ccs_backup_ui_storage_report.mb_1_000_000_bytes")));
            return sp;
        }
    }
}
