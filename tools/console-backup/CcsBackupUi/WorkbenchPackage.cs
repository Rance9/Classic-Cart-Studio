// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Console Composer's Private Restore Package: built here without a console from the files chosen in Console Composer (a ZIP labeled
// PRIVATE, for one console), then applied later to that console in the controlled worker (PackageComposer, strict policy: that console is
// backed up in the same session first). It is only for the console it was built for, never offered for sharing and never a restore point.
using CcsBackup.Compose;
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CUnits = CcsBackup.Compose.Units;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        static string PackageFilter => L10n.Msg.T("workbench.package.private_restore_packages_zip") + "|*.zip";

        void ShowBuildPackage(string start, string policy, List<(string backup, string path)> items, string planName = null)
        {
            var backup = items.First().backup; bool migrate = start == "like-my-other-console";
            var sourceTag = History.Peek(backup)?.O("console")?.S("tag");
            var sp = SectionHead(L10n.Msg.T("workbench.package.build_private_restore_package"), L10n.Msg.T("workbench.package.save_files_chose_into_one_private_restore", "count", (items.Count).ToString(), "count_2", items.Count));
            void Back() => ShowComposerPlan(start, items, planName, policy);
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.package.console"), Ty.Heading, true, false, new Thickness(0, 0, 0, 8)));
            var dest = new ComboBox(); Button build = null; var why = T("", Ty.Small, false, true, new Thickness(0, 0, 0, 0));
            if (migrate)
            {
                c.Children.Add(T(L10n.Msg.T("workbench.package.choose_backup_console_receive_these_files_not"), Ty.Text));
                try
                {
                    foreach (var e in History.List(settings).Where(x => x.Status == BackupStatus.Verified && !string.Equals(x.PrimaryPath, backup, StringComparison.OrdinalIgnoreCase) && (sourceTag == null || x.ConsoleTag != sourceTag)))
                        dest.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.window_shared.console", "when", e.When, "console_tag", e.ConsoleTag), Tag = e.PrimaryPath });
                }
                catch (Exception ex) { c.Children.Add(Note(L10n.Msg.T("workbench.window_shared.backup_location_could_not_read", "error", ex.Message), "bad")); }
                c.Children.Add(Field(L10n.Msg.T("workbench.package.backup_console_package"), dest));
                if (dest.Items.Count == 0)
                {
                    c.Children.Add(Note(L10n.Msg.T("workbench.package.no_checked_backup_another_console_backup"), "info"));
                    c.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_up_console"), "Btn", () => { Enter("Console Backup"); ShowBackup(); })));
                }
            }
            else c.Children.Add(T(L10n.Msg.T("workbench.package.console_console_these_backups_came_package", "source_tag_case", (sourceTag != null) ? "value" : "unknown", "source_tag", (sourceTag != null) ? (object)(sourceTag) : ""), Ty.Text));
            c.Children.Add(Note(L10n.Msg.T("workbench.package.holds_copies_chosen_files_identity_console_never", "label", PrivatePackage.Label), "warn"));
            sp.Children.Add(Card(c));
            build = B(L10n.Msg.T("workbench.package.build_package"), "Btn.Primary", () =>
            {
                var destBackup = migrate ? (dest.SelectedItem as ComboBoxItem)?.Tag as string : backup;
                if (destBackup == null) return;
                var tag = History.Peek(destBackup)?.O("console")?.S("tag") ?? "unknown";
                var chosenFile = CcsFileDialog.SaveFile(this, L10n.Msg.T("workbench.package.save_private_restore_package"), null, L10n.Msg.T("workbench.package.zip", "file_stem", PrivatePackage.FileStem(DateTime.Now, tag)), PackageFilter, false, "restore-package");
                if (chosenFile == null) return;
                var pv = new ProgressView(this, L10n.Msg.T("workbench.package.building_private_restore_package"), L10n.Msg.T("workbench.package.backups_checked_again_chosen_files_copied_into"), null, null); Show(pv.Panel, "progress");
                Task.Run(() =>
                {
                    try { return (PackageComposer.Build(items, destBackup, policy, start, chosenFile, opt.Version), (string)null); }
                    catch (Exception ex) when (ex is ComposeException || ex is IOException || ex is UnauthorizedAccessException) { return ((PrivatePackageInfo)null, ex.Message); }
                }).ContinueWith(t =>
                {
                    var (info, problem) = t.Result;
                    if (info == null)
                    {
                        var ep = SectionHead(L10n.Msg.T("workbench.package.package_not_built"), L10n.Msg.T("workbench.package.nothing_saved_backups_unchanged"));
                        ep.Children.Add(Note(problem ?? "", "bad"));
                        ep.Children.Add(Buttons(B(L10n.Msg.T("workbench.package.back_package"), "Btn", () => ShowBuildPackage(start, policy, items, planName)), B(L10n.Msg.T("workbench.window_shared.done"), "Btn.Ghost", () => Go("Console Composer"))));
                        Show(ep, "msg"); return;
                    }
                    long bytes = 0; try { bytes = new FileInfo(chosenFile).Length; } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    ShowPackageBuilt(chosenFile, bytes, info);
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }, !migrate || dest.SelectedItem != null);
            if (migrate)
            {
                why.Text = L10n.Msg.T("workbench.package.choose_console_package_build");
                dest.SelectionChanged += (s, e) => { build.IsEnabled = dest.SelectedItem != null; why.Visibility = build.IsEnabled ? Visibility.Collapsed : Visibility.Visible; };
            }
            else why.Visibility = Visibility.Collapsed;
            sp.Children.Add(Buttons(build, B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", Back)));
            sp.Children.Add(why);
            Show(sp, "build-package");
        }

        /// <summary>the built package: where it was saved, the console it is for, and how to apply it</summary>
        void ShowPackageBuilt(string file, long bytes, PrivatePackageInfo info)
        {
            var r = SectionHead(L10n.Msg.T("workbench.package.private_restore_package_saved"), L10n.Msg.T("workbench.package.opened_again_pc_every_file_checked_nothing", "destination_tag", info.DestinationTag));
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.window_shared.saved"), Ty.Small, false, true, new Thickness(0, 0, 0, 2))); c.Children.Add(PathText(file, 13));
            c.Children.Add(KeyValues((L10n.Msg.T("workbench.package.for"), L10n.Msg.T("workbench.package.console_only", "destination_tag", info.DestinationTag)), (L10n.Msg.T("workbench.package.files"), info.Members.Count.ToString(En)), (L10n.Msg.T("workbench.window_shared.size"), bytes > 0 ? CUnits.Size(bytes) : null)));
            c.Children.Add(Note(PrivatePackage.Label, "warn"));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), new object[] { L10n.Msg.T("workbench.package.package_id", "package_id", info.PackageId) }.Concat(info.Members.Take(40).Select(m => (object)L10n.Msg.T("workbench.package.sha_256", "role", m.Role, "join", string.Join(", ", m.Places), "sha256", m.Sha256, "size", CUnits.Size(m.Size)))).ToArray()));
            r.Children.Add(Card(c));
            r.Children.Add(Buttons(B(L10n.Msg.T("workbench.package.apply_console"), "Btn.Primary", () => ShowApplyPackageReview(file, info)), B(L10n.Msg.T("workbench.window_shared.open_folder"), "Btn", () => OpenFolder(file)), B(L10n.Msg.T("workbench.window_shared.done"), "Btn.Ghost", () => Go("Console Composer"))));
            Show(r, "package-built");
        }

        void ShowApplyPackage()
        {
            var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.package.open_private_restore_package"), null, PackageFilter, "restore-package");
            if (chosenFile == null) return;
            PrivatePackageInfo info = null; string why = null;
            try
            {
                var role = ShareGuard.Classify(chosenFile);
                if (role != FileRole.PrivateRestorePackage) throw new ComposeException("private.role", L10n.Msg.T("workbench.package.not_private_restore_package", "describe", ShareGuard.Describe(role)));
                info = PrivatePackage.Open(chosenFile, true);
            }
            catch (Exception ex) when (ex is ComposeException || ex is IOException || ex is UnauthorizedAccessException) { why = ex.Message; }
            if (info == null)
            {
                var ep = SectionHead(L10n.Msg.T("workbench.package.file_cannot_applied"), L10n.Msg.T("workbench.package.did_not_pass_check_private_restore_package"));
                ep.Children.Add(Note(why ?? "", "bad")); ep.Children.Add(PathText(chosenFile));
                ep.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.choose_another_file"), "Btn", ShowApplyPackage), B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", BackToSection)));
                Show(ep, "msg"); return;
            }
            ShowApplyPackageReview(chosenFile, info);
        }

        /// <summary>a checked private package before a console is connected: the console it is for and the files it holds</summary>
        void ShowApplyPackageReview(string path, PrivatePackageInfo info)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.package.apply_private_restore_package"), L10n.Msg.T("workbench.package.put_files_package_console_built_console_changes", "destination_tag", info.DestinationTag));
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.package.console_only_2", "destination_tag", info.DestinationTag), Ty.Heading, true, false, new Thickness(0, 0, 0, 6)));
            c.Children.Add(T(L10n.Msg.T("workbench.package.any_other_console_refused_console_keeps_own"), Ty.Text));
            c.Children.Add(T(L10n.Msg.T("workbench.package.package"), Ty.Small, false, true, new Thickness(0, 4, 0, 2))); c.Children.Add(PathText(path, 13));
            c.Children.Add(Note(PrivatePackage.Label, "warn"));
            sp.Children.Add(Card(c));
            var w = new StackPanel();
            w.Children.Add(T(L10n.Msg.T("workbench.package.holds"), Ty.Heading, true, false, new Thickness(0, 0, 0, 6)));
            w.Children.Add(T(L10n.Msg.T("workbench.package.files_every_one_checked_just_now_whether_each", "info", (info.Members.Count).ToString(), "count", info.Members.Count), Ty.Small, false, true));
            w.Children.Add(ChangeTable(info.Members.Take(30).Select(m => (L10n.Msg.T("workbench.package.file"), string.Join(", ", m.Places.Select(p => p.StartsWith("data:") ? p.Substring(5) : p)), CUnits.Size(m.Size)))));
            if (info.Members.Count > 30) w.Children.Add(T(L10n.Msg.T("workbench.window_shared.more", "count", ((info.Members.Count - 30)).ToString()), 12.5, false, true));
            w.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), new object[] { L10n.Msg.T("workbench.package.package_id", "package_id", info.PackageId) }.Concat(info.Members.Take(30).Select(m => (object)L10n.Msg.T("workbench.package.sha_256_2", "join", string.Join(", ", m.Places), "sha256", m.Sha256))).ToArray()));
            sp.Children.Add(Card(w));
            if (string.IsNullOrEmpty(opt.SimulatedConsole) || !profile.ConsoleTasks) sp.Children.Add(ConnectSteps(L10n.Msg.T("workbench.window_shared.nothing_written_until_confirm_changes_console"), "compose"));
            sp.Children.Add(Buttons(B(string.IsNullOrEmpty(opt.SimulatedConsole) ? L10n.Msg.T("workbench.package.connect_review") : L10n.Msg.T("workbench.package.connect_review_simulated"), "Btn.Primary", () =>
            {
                composePlanKind = composeTag = composeProtective = null;
                var r = ConsoleReq("compose"); r.Add("kind", "package"); r.Add("package", path);
                StartOp("compose", L10n.Msg.T("workbench.window_shared.preparing_review"), L10n.Msg.T("workbench.package.connected_console_identified_backed_up_package"), r);
            }), B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", BackToSection)));
            Show(sp, "apply-package");
        }
    }
}
