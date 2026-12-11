// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Console Composer's two backup-based starting points: Rebuild from My Backups (this console's backups) and Set Up Like My Other Console
// (another console's backup: its saves, settings, hakchi games and Classic Cart Studio data move; this console keeps its own startup
// software and identity). The files offered are those in the chosen backup's data storage under what Composer moves; nothing is guessed
// from names. The plan is made and applied in the controlled worker (ComposerEngine), under the strict policy: the console connected now is
// backed up in the same session before anything is written. Neither is a restore: a restore puts a whole backup back on the console it came
// from (Console Restore), with its own identity and startup rules.
using CcsBackup.Archive;
using CcsBackup.Engine;
using CcsBackup.Ext4;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        string composeKind;
        /// <summary>what the open composition review named: its kind, the console it changes and the backup made just before (for the result)</summary>
        string composePlanKind, composeTag, composeProtective;

        /// <summary>the regular files of a backup's data storage under Composer's folders, with sizes (reads only)</summary>
        static List<(string path, long size)> ComposableFiles(string backup, out string why)
        {
            why = null; var list = new List<(string, long)>();
            try
            {
                var m = History.Peek(backup);
                var dev = (m?.O("layout")?.A("partitions") ?? new List<object>()).OfType<Dictionary<string, object>>().FirstOrDefault(x => x.S("label") == "data" || x.S("label") == "rootfs_data")?.S("device");
                using (var z = ZipReader.Open(backup, BackupFormat.Allowed))
                {
                    var e = dev == null ? null : z.Find("restore/" + dev + ".img"); if (e == null || e.Method != 0) { why = L10n.Msg.T("workbench.composer.backup_no_data_storage"); return list; }
                    var fs = new Ext4Reader(z.StoredWindow(e));
                    foreach (var x in fs.List())
                    {
                        if (x.Type != 'f') continue; var p = x.Path.TrimStart('/');
                        if (FilesEngine.PathOk(p) && FilesEngine.InScope("compose", p)) list.Add((p, x.Size));
                    }
                }
            }
            catch (Exception ex) { why = L10n.Msg.T("workbench.composer.backups_files_could_not_listed", "error", ex.Message); }
            return list;
        }

        static string ComposeGroup(string path) => path.StartsWith("clover/") ? L10n.Msg.T("workbench.composer.saves_settings_nintendo_home") : path.StartsWith("hakchi/games/") ? L10n.Msg.T("workbench.composer.games_added_hakchi") : L10n.Msg.T("workbench.composer.classic_cart_studios_data");

        /// <summary>start: "like-my-other-console" or "rebuild-from-backups". keep: choices to show again (coming back from a package or a
        /// shared plan), with the plan name and the start method chosen then.</summary>
        void ShowComposerPlan(string start, List<(string backup, string path)> keep = null, string keepName = null, string keepPolicy = null)
        {
            settings = Reload();
            composeKind = start == "like-my-other-console" ? "migrate" : "rebuild";
            bool migrate = composeKind == "migrate";
            var sp = SectionHead(migrate ? L10n.Msg.T("workbench.composer.set_up_like_my_other_console") : L10n.Msg.T("workbench.composer.rebuild_my_backups"),
                migrate ? L10n.Msg.T("workbench.composer.copy_saves_settings_games_added_hakchi_classic", "console", Con)
                        : L10n.Msg.T("workbench.composer.put_chosen_files_own_backups_back_saves_settings", "console", Con));

            // what stays as it is: always on the page, never in Technical details
            var same = new StackPanel();
            same.Children.Add(T(migrate ? L10n.Msg.T("workbench.composer.console_keeps_own_startup_software_identity") : L10n.Msg.T("workbench.composer.only_files_choose_written"), Ty.Heading, true, false, new Thickness(0, 0, 0, 6)));
            same.Children.Add(T(migrate ? L10n.Msg.T("workbench.composer.connected_pc_keeps_own_startup_software", "console", Con)
                                        : L10n.Msg.T("workbench.composer.consoles_startup_software_bootloaders_storage", "console", Con), Ty.Text));
            same.Children.Add(T(migrate ? L10n.Msg.T("workbench.composer.not_restore_put_whole_backup_back_console_came")
                                        : L10n.Msg.T("workbench.composer.not_full_restore_put_whole_backup_back_exactly"), Ty.Small, false, true, new Thickness(0)));
            sp.Children.Add(Card(same));

            List<HistoryEntry> history; string readProblem = null;
            try { history = History.List(settings).Where(x => x.Status == BackupStatus.Verified || x.Status == BackupStatus.NeedsVerification).ToList(); }
            catch (Exception ex) { history = new List<HistoryEntry>(); readProblem = ex.Message; }
            var c = new StackPanel();
            var boxes = new List<(CheckBox box, string backup, string path)>();
            var sources = new StackPanel();
            // one source: a backup and its files. Rebuild can take several backups of this console (each file from the backup chosen for
            // it; a file chosen from two backups is refused); migration takes one backup of the other console.
            // select/pre: a backup chosen before and its files checked again (coming back to this page)
            void AddSource(string select = null, HashSet<string> pre = null)
            {
                var list = new ComboBox(); System.Windows.Automation.AutomationProperties.SetName(list, L10n.Msg.T("workbench.composer.source_backup", "count", ((sources.Children.Count + 1)).ToString()));
                foreach (var e in history) list.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.window_shared.console", "when", e.When, "console_tag", e.ConsoleTag), Tag = e.PrimaryPath });
                var files = new StackPanel { Margin = new Thickness(0, 4, 0, 0) }; var block = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                block.Children.Add(Field(migrate ? L10n.Msg.T("workbench.composer.backup_other_console") : sources.Children.Count == 0 ? L10n.Msg.T("workbench.window_shared.backup_console") : L10n.Msg.T("workbench.composer.another_backup_console"), list));
                block.Children.Add(new ScrollViewer { Content = files, MaxHeight = 340, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
                sources.Children.Add(block);
                var again = select == null ? null : list.Items.OfType<ComboBoxItem>().FirstOrDefault(x => string.Equals(x.Tag as string, select, StringComparison.OrdinalIgnoreCase));
                if (again != null) { list.SelectedItem = again; Load(select, files, pre); }
                list.SelectionChanged += (s, e) => Load((list.SelectedItem as ComboBoxItem)?.Tag as string, files, null);
            }
            void Load(string file, StackPanel files, HashSet<string> pre)
            {
                boxes.RemoveAll(x => files.Children.Contains(x.box)); files.Children.Clear(); if (file == null) return;
                var got = ComposableFiles(file, out var why);
                if (why != null) { files.Children.Add(Note(why, "bad")); return; }
                foreach (var g in got.GroupBy(x => ComposeGroup(x.path)))
                {
                    var all = new CheckBox { Content = new TextBlock { Text = g.Key + " (" + g.Count() + ")", FontWeight = FontWeights.SemiBold }, Margin = new Thickness(0, 10, 0, 4) }; System.Windows.Automation.AutomationProperties.SetName(all, g.Key + " (" + g.Count() + ")");
                    files.Children.Add(all); var mine = new List<CheckBox>();
                    foreach (var (path, size) in g.OrderBy(x => x.path, StringComparer.Ordinal))
                    {   // the file's place (shortened with "…" when long, whole in its tooltip) and its size in their own column
                        var row = new Grid(); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
                        row.Children.Add(new TextBlock { Text = path, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = path });
                        var sz = new TextBlock { Text = Units.Gb(size), FontSize = 12.5, Foreground = Res<System.Windows.Media.Brush>("B.Muted"), TextAlignment = TextAlignment.Right }; Grid.SetColumn(sz, 1); row.Children.Add(sz);
                        var b = new CheckBox { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(20, 2, 4, 2), IsChecked = pre != null && pre.Contains(path) }; System.Windows.Automation.AutomationProperties.SetName(b, path);
                        files.Children.Add(b); boxes.Add((b, file, path)); mine.Add(b);
                    }
                    all.IsChecked = mine.Count > 0 && mine.All(x => x.IsChecked == true);
                    all.Click += (s, e) => { foreach (var b in mine) b.IsChecked = all.IsChecked; };
                }
                if (files.Children.Count == 0) files.Children.Add(T(L10n.Msg.T("workbench.composer.backup_nothing_console_composer_moves"), 13, false, true));
            }
            c.Children.Add(T(L10n.Msg.T("workbench.composer.bring"), Ty.Heading, true, false, new Thickness(0, 0, 0, 6)));
            c.Children.Add(T(migrate ? L10n.Msg.T("workbench.composer.choose_backup_other_console_files_copy_groups")
                                     : L10n.Msg.T("workbench.composer.choose_backup_console_files_bring_back_take"), Ty.Small, false, true, new Thickness(0, 0, 0, 12)));
            if (readProblem != null)
            {
                c.Children.Add(Note(L10n.Msg.T("workbench.composer.backup_location_could_not_read_backups_cannot", "read_problem", readProblem), "bad"));
                c.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.try_again"), "Btn", () => ShowComposerPlan(start, keep, keepName, keepPolicy)), B(L10n.Msg.T("workbench.window_shared.backup_locations"), "Btn.Ghost", () => Go("Settings"))));
            }
            else if (history.Count == 0)
            {
                c.Children.Add(Note(migrate ? L10n.Msg.T("workbench.composer.no_complete_backups_backup_location_yet_connect")
                                            : L10n.Msg.T("workbench.composer.no_complete_backups_backup_location_yet_nothing"), "info"));
                c.Children.Add(Buttons(migrate ? B(L10n.Msg.T("workbench.window_shared.back_up_console"), "Btn", () => { if (LeaveOk()) { Enter("Console Backup"); ShowBackup(); } }) : null, B(L10n.Msg.T("workbench.window_shared.backup_locations"), "Btn.Ghost", () => Go("Settings"))));
            }
            else
            {
                var again = (keep ?? new List<(string backup, string path)>()).Select(x => x.backup).Distinct(StringComparer.OrdinalIgnoreCase).Take(migrate ? 1 : int.MaxValue).ToList();
                if (again.Count == 0) AddSource();
                foreach (var b in again) AddSource(b, new HashSet<string>(keep.Where(x => string.Equals(x.backup, b, StringComparison.OrdinalIgnoreCase)).Select(x => x.path), StringComparer.Ordinal));
                c.Children.Add(sources);
                if (!migrate) c.Children.Add(Buttons(B(L10n.Msg.T("workbench.composer.add_another_backup"), "Btn.Ghost", () => AddSource())));
            }
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"),
                L10n.Msg.T("workbench.composer.console_composer_moves_only_files_under_these"),
                L10n.Msg.T("workbench.composer.when_review_every_chosen_backup_checked_again"),
                migrate ? L10n.Msg.T("workbench.composer.backup_connected_console_refused_here_belongs")
                        : L10n.Msg.T("workbench.composer.backup_another_console_refused_here_belongs_set")));
            sp.Children.Add(Card(c));

            List<(string backup, string path)> Chosen()
            {
                var ch = boxes.Where(x => x.box.IsChecked == true).Select(x => (x.backup, x.path)).ToList();
                if (ch.Count == 0) { Tell(L10n.Msg.T("workbench.composer.choose_files_first"), L10n.Msg.T("workbench.composer.choose_backup_least_one_file")); return null; }
                var twice = ch.GroupBy(x => x.path).FirstOrDefault(g => g.Count() > 1);
                if (twice != null) { Tell(L10n.Msg.T("workbench.composer.chosen_twice"), L10n.Msg.T("workbench.composer.chosen_more_one_backup_choose_one", "key", twice.Key)); return null; }
                return ch;
            }
            var share = new StackPanel(); share.Children.Add(T(L10n.Msg.T("workbench.composer.keep_share_these_choices_optional"), Ty.Heading, true));
            share.Children.Add(T(L10n.Msg.T("workbench.composer.private_restore_package_holds_copies_chosen"), Ty.Small, false, true, new Thickness(0, 0, 0, 12)));
            var planName = new TextBox { Text = keepName ?? "" }; System.Windows.Automation.AutomationProperties.SetName(planName, L10n.Msg.T("workbench.composer.plan_name"));
            var policy = new ComboBox();
            foreach (var code in CcsBackup.Compose.Composition.InstallPolicies) policy.Items.Add(new ComboBoxItem { Content = CcsBackup.Compose.Composition.PolicyName(code), Tag = code, IsSelected = code == (keepPolicy ?? "ccs-mod") });
            if (policy.SelectedIndex < 0) policy.SelectedIndex = 0;
            System.Windows.Automation.AutomationProperties.SetName(policy, L10n.Msg.T("workbench.composer.add_ons"));
            share.Children.Add(FieldRow((L10n.Msg.T("workbench.composer.plan_name_shared_plan"), planName, 300), (L10n.Msg.T("workbench.composer.add_ons"), policy, 300)));
            string PolicyTag() => (string)((ComboBoxItem)policy.SelectedItem).Tag;
            share.Children.Add(Buttons(B(L10n.Msg.T("workbench.composer.build_private_restore_package"), "Btn", () =>
            {
                var ch = Chosen(); if (ch == null) return;
                ShowBuildPackage(start, PolicyTag(), ch, planName.Text);
            }), B(L10n.Msg.T("workbench.composer.save_shared_composition_plan"), "Btn", () =>
            {
                var ch = Chosen(); if (ch == null) return; var name = planName.Text; var pol = PolicyTag();
                ShowSharePlan(DraftFrom(start, pol, name, ch.First().backup, ch.Select(x => x.path).ToList()), () => ShowComposerPlan(start, ch, name, pol));
            })));
            sp.Children.Add(Card(share));
            if (string.IsNullOrEmpty(opt.SimulatedConsole) || !profile.ConsoleTasks) sp.Children.Add(ConnectSteps(L10n.Msg.T("workbench.window_shared.nothing_written_until_confirm_changes_console"), "compose"));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.composer.review_changes"), "Btn.Primary", () =>
            {
                var ch = Chosen(); if (ch == null) return;
                composePlanKind = composeTag = composeProtective = null;
                var r = ConsoleReq("compose"); r.Add("kind", composeKind); r.Add("items", ch.Select(x => (object)new JObj { { "source", x.backup }, { "path", x.path } }).ToList());
                StartOp("compose", L10n.Msg.T("workbench.window_shared.preparing_review"), L10n.Msg.T("workbench.composer.connected_console_identified_backed_up_every"), r);
            }), B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", () => { if (LeaveOk()) BackToSection(); })));
            Show(sp, "composer-plan");
            LeaveGuard(() => !boxes.Any(x => x.box.IsChecked == true) && planName.Text.Trim().Length == 0 ? null : L10n.Msg.T("workbench.composer.files_plan_name_chose_console_composer"),
                       L10n.Msg.T("workbench.composer.files_plan_name_chose_page_not_kept_leave_setup"), null, L10n.Msg.T("workbench.window_shared.leave_setup"));
        }

        /// <summary>the review of a composition (from backups or from a private restore package): the console it changes, where the files
        /// come from, the backup made just before, and every file written</summary>
        void ShowComposePlan(Dictionary<string, object> p)
        {
            var kind = p.S("kind"); composePlanKind = kind; composeTag = p.S("console_tag");
            var ev = (p.A("evidence") ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
            var prot = ev.FirstOrDefault(x => (x.S("role") ?? "").StartsWith("backup made just now", StringComparison.Ordinal));
            composeProtective = prot?.S("path");
            var srcs = ev.Where(x => x != prot).ToList();
            var changes = (p.A("changes") ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
            var title = kind == "migrate" ? L10n.Msg.T("workbench.composer.review_set_up_like_my_other_console") : kind == "package" ? L10n.Msg.T("workbench.composer.review_apply_private_restore_package") : L10n.Msg.T("workbench.composer.review_rebuild_my_backups");
            var originalNote = OriginalUnavailableNote(composeTag);
            var sp = SectionHead(title, L10n.Msg.T("workbench.composer.would_change_console_console_connected_pc_now", "console", Con, "compose_tag", composeTag));
            if (originalNote != null) sp.Children.Add(originalNote);

            // the destination and what stays: always visible
            var d = new StackPanel();
            d.Children.Add(T(L10n.Msg.T("workbench.composer.console_changes_console_connected_pc_now", "compose_tag", composeTag), Ty.Heading, true, false, new Thickness(0, 0, 0, 8)));
            string from = kind == "package" ? L10n.Msg.T("workbench.composer.private_restore_package", "file_name", Path.GetFileName(p.O("package")?.S("path") ?? ""))
                : string.Join("; ", srcs.Select(x => L10n.Msg.T("workbench.composer.other_consoles_backup_console", "case", (kind == "migrate") ? (x.S("console") != null) ? "your_other_console" : "your_other_empty" : (x.S("console") != null) ? "your_backup_console" : "your_backup_empty", "completed_utc", When(x.S("completed_utc")), "console", (x.S("console") != null) ? (object)(x.S("console")) : "")));
            d.Children.Add(KeyValues((L10n.Msg.T("workbench.composer.files_come"), from.Length == 0 ? null : from),
                                     (L10n.Msg.T("workbench.window_shared.backed_up_first"), prot == null ? L10n.Msg.T("workbench.composer.no_backup_made_just_now_named_review") : L10n.Msg.T("workbench.window_shared.made_session", "file_name", Path.GetFileName(prot.S("path"))))));
            d.Children.Add(Note(kind == "rebuild" ? L10n.Msg.T("workbench.composer.only_files_listed_below_written_consoles_startup")
                                                  : L10n.Msg.T("workbench.composer.console_keeps_own_startup_software_bootloaders"), "info"));
            sp.Children.Add(Card(d));

            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.window_shared.changes_console"), Ty.Heading, true, false, new Thickness(0, 0, 0, 6)));
            int added = changes.Count(x => x.S("old") == "absent"), replaced = changes.Count - added;
            if (changes.Count > 0) c.Children.Add(T(L10n.Msg.T("workbench.composer.files_added_replaced_all", "count", (changes.Count).ToString(), "added", (added).ToString(), "replaced", (replaced).ToString(), "size", Units.Gb(changes.Sum(x => x.L("bytes"))), "count_2", changes.Count), Ty.Text, false, true));
            c.Children.Add(ChangeTable(changes.Select(x => (x.S("old") == "absent" ? L10n.Msg.T("workbench.window_shared.add") : L10n.Msg.T("workbench.window_shared.replace"), x.S("path"), Units.Gb(x.L("bytes"))))));
            foreach (var n in (p.A("skipped") ?? new List<object>()).OfType<string>()) c.Children.Add(Note(L10n.Msg.T("workbench.composer.not_moved", "value", n), "warn"));
            // the engine's notes (its sentence about what this console keeps is said above in the same words)
            foreach (var n in (p.A("notes") ?? new List<object>()).OfType<string>().Where(n => !n.StartsWith("This console keeps its own startup software", StringComparison.Ordinal))) c.Children.Add(T("• " + n, Ty.Text, false, true));
            if (p.S("refusal") != null) c.Children.Add(Note(L10n.Msg.Reason(p.S("refusal")), "bad"));
            var tech = new List<object>();
            foreach (var x in ev) tech.Add(L10n.Msg.T("workbench.composer.source_backup_line", "simulated", x.B("simulated") ? "simulated" : "real", "role", x.S("role") != null ? Cap(x.S("role")) : L10n.Msg.T("workbench.composer.role_backup"), "path", x.S("path"), "sha256", x.S("sha256"), "size", Units.Gb(x.L("bytes")), "made", x.S("completed_utc") ?? L10n.Msg.T("workbench.composer.unknown"), "console", x.S("console") ?? L10n.Msg.T("workbench.composer.unknown"), "digest", x.S("coverage")));
            if (p.O("package") is Dictionary<string, object> pk) tech.Add(L10n.Msg.T("workbench.composer.private_restore_package_sha_256_package_id", "path", pk.S("path"), "sha256", pk.S("sha256"), "size", Units.Gb(pk.L("bytes")), "id", pk.S("id")));
            foreach (var x in changes) tech.Add(L10n.Msg.T("workbench.composer.add_new_sha_256_now", "case", (x.S("old") == "absent") ? (x.S("old") != "absent") ? "add_now" : "add_empty" : (x.S("old") != "absent") ? "replace_now" : "replace_empty", "path", x.S("path"), "new_sha256", x.S("new_sha256"), "old", (x.S("old") != "absent") ? (object)(x.S("old")) : ""));
            tech.Add(L10n.Msg.T("workbench.composer.each_file_written_new_name_compared_renamed_into"));
            tech.Add(L10n.Msg.T("workbench.window_shared.review_digest_confirmation_good_until_utc_once", "expires_utc_case", (p.S("expires_utc") != null) ? "value" : "unknown", "digest", p.S("digest"), "expires_utc", (p.S("expires_utc") != null) ? (object)(p.S("expires_utc")) : ""));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), tech.ToArray()));
            sp.Children.Add(Card(c));
            if (p.S("refusal") != null || p.S("nonce") == null) { sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.done"), "Btn", () => Leave("Console Composer")))); Show(sp, "compose-plan"); return; }
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.composer.apply_console"), "Btn.Primary", () =>
            {
                progress = new ProgressView(this, L10n.Msg.T("workbench.composer.writing_files"), L10n.Msg.T("workbench.window_shared.do_not_unplug_console_each_file_written_once"), L10n.Msg.T("workbench.window_shared.stop_after_file"), () => { worker?.Cancel(); progress.Say(L10n.Msg.T("workbench.window_shared.stopping_after_file")); });
                Show(progress.Panel, "progress");
                worker?.Send(new JObj { { "cmd", "compose-confirm" }, { "digest", p.S("digest") }, { "nonce", p.S("nonce") } });
            }), B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => Leave("Console Composer"))));
            Show(sp, "compose-plan");
        }

        void ComposeResult(Dictionary<string, object> r)
        {
            var st = r.S("state"); var sp = new StackPanel();
            var done = (r.A("done") ?? new List<object>()).OfType<string>().ToList();
            var (failTitle, failText) = NotDone(st, done.Count, "file");
            string title = st == "changed" ? L10n.Msg.T("workbench.composer.changes_written_checked") : failTitle;
            sp.Children.Add(PageHead(title, st == "changed" ? L10n.Msg.T("workbench.composer.chosen_files_console_each_one_read_back", "compose_tag_case", (composeTag != null) ? "console" : "empty", "console", Con, "compose_tag", (composeTag != null) ? (object)(composeTag) : "") : failText));
            if (st == "changed") sp.Children.Add(Note(L10n.Msg.T("workbench.composer.file_written_read_back_restart_console_use", "case", (done.Count == 1) ? (done.Count == 1) ? "file_was_it" : "file_was_them" : (done.Count == 1) ? "files_were_it" : "files_were_them", "count", (done.Count).ToString()), "ok"));
            else sp.Children.Add(Note(L10n.Msg.Reason(r.S("problem")) ?? "", st == "nothing-to-do" ? "info" : st == "canceled" ? "warn" : "bad"));
            if (composeProtective != null && st != "refused") { sp.Children.Add(T(L10n.Msg.T("workbench.window_shared.backup_console_made_just_before_kept"), Ty.Small, false, true)); sp.Children.Add(PathText(composeProtective)); }
            sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), done.Count > 0 ? L10n.Msg.T("workbench.window_shared.written", "join", string.Join(", ", done)) : null, r.S("record") != null ? L10n.Msg.T("workbench.window_shared.record", "record", r.S("record")) : null, L10n.Msg.T("workbench.window_shared.result", "value", st)));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.restart_console"), st == "changed" ? "Btn.Primary" : "Btn.Ghost", () => worker?.Send(new JObj { { "cmd", "finish" } })),
                                    B(L10n.Msg.T("workbench.window_shared.done"), st == "changed" ? "Btn.Ghost" : "Btn", () => { worker?.Send(new JObj { { "cmd", "quit" } }); Go("Console Composer"); })));
            Show(sp, "result");
        }
    }
}
