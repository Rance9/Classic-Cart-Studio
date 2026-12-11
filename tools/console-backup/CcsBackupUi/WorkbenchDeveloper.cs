// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// CCS Console Workbench: Developer Mode, separate from Expert Mode. Its hub, the file session's developer steps (the startup software and the
// system part, each reviewed and read back), the test boot of a startup image in the console's memory, and the guided way back to a
// restore point (Console Restore and Console Rescue, each with its own checks). Every console step runs in the controlled worker under the
// session restore point; the window never claims that code started on the console writes nothing. Each page says first what it changes;
// formats, checksums, sizes, part names and the test boot's own workings are under its Technical details, while the restore point's date
// and notice, the code warning and the destination console stay on the page.
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        /// <summary>the warning Developer Mode's hub shows before anything is chosen (the same facts as DeveloperSystem.CodeNotice and
        /// TestBootEngine.ImageNotice, said of the mode rather than of one file)</summary>
        static string DeveloperCodeWarning => L10n.Msg.T("workbench.developer.code_put_console_runs_full_control_once_starts");
        /// <summary>the session restore point policy in the hub's and the test boot's words (Restore, Rescue, Prepare, Return and Composer
        /// make a fresh backup in their own session instead)</summary>
        static string DeveloperPointPolicy => L10n.Msg.T("workbench.developer.developer_mode_does_not_make_fresh_backup_before");

        void ShowDeveloper()
        {
            var sp = SectionHead(L10n.Msg.T("workbench.window_shared.developer_mode"), L10n.Msg.T("workbench.developer.developer_mode_changes_own_software_startup", "console", Con));
            sp.Children.Add(Note(DeveloperCodeWarning, "warn"));
            sp.Children.Add(Note(L10n.Msg.T("workbench.developer.developer_mode_does_not_make_fresh_backup_before_2", "notice_text", SessionRestorePoint.NoticeText), "warn"));
            sp.Children.Add(CardGrid(270, 3,
                ActionCard(L10n.Msg.T("workbench.developer.files_startup_software_system"), L10n.Msg.T("workbench.developer.change_any_file_data_storage_including_hakchis"), "Btn.Primary", () => ShowFilesIntro("dev"), L10n.Msg.T("workbench.developer.start_session")),
                ActionCard(L10n.Msg.T("workbench.developer.test_boot_memory"), L10n.Msg.T("workbench.developer.try_startup_image_restore_points_own_startup"), "Btn", () => ShowTestBootIntro(), L10n.Msg.T("workbench.developer.test_boot")),
                ActionCard(L10n.Msg.T("workbench.developer.return_restore_point"), L10n.Msg.T("workbench.developer.put_console_back_way_one_backups_recorded"), "Btn", () => ShowDeveloperReturn(), L10n.Msg.T("workbench.developer.return"))));
            sp.Children.Add(T(L10n.Msg.T("workbench.developer.developer_mode_never_writes_consoles_startup"), Ty.Small, false, true));
            sp.Children.Add(Details(TechNes,
                L10n.Msg.T("workbench.developer.startup_software_consoles_active_startup_image"),
                L10n.Msg.T("workbench.developer.system_part_consoles_root_file_system_rootfs"),
                L10n.Msg.T("workbench.developer.data_storage_any_regular_file_including_hakchi"),
                L10n.Msg.T("workbench.developer.never_written_developer_mode_startup_stages"),
                L10n.Msg.T("workbench.developer.test_boot_console_connected_boot_roms_usb_mode")));
            Show(sp, "developer");
        }

        // ------------------------------------------------------------------ in the file session: the startup software and the system part
        string pickedKernel;   // the startup image file chosen for the review (shown by name; the plan itself carries its checksums)
        void PickKernel() { var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.developer.choose_startup_image_file"), null, null, "startup-image"); if (chosenFile != null) { pickedKernel = chosenFile; worker?.Send(new JObj { { "cmd", "kernel-plan" }, { "from", chosenFile } }); } }
        void PickSystem() { var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.developer.choose_system_image_file"), null, L10n.Msg.T("workbench.developer.system_images_hsqs_squashfs_img") + "|*.hsqs;*.squashfs;*.img" + "|" + L10n.Msg.T("workbench.developer.all_files") + "|*.*", "system-image"); if (chosenFile != null) worker?.Send(new JObj { { "cmd", "system-plan" }, { "from", chosenFile } }); }

        static string Banner(Dictionary<string, object> p) => (p.A("notes") ?? new List<object>()).OfType<string>().FirstOrDefault(n => n.StartsWith(WorkbenchDeveloperRestore.Lead, StringComparison.Ordinal)) ?? SessionRestorePoint.NoticeText;
        void Bullets(StackPanel c, string title, IEnumerable<string> items)
        {
            var list = items.ToList(); if (list.Count == 0) return;
            if (title != null) c.Children.Add(T(title, Ty.Text, true, false, new Thickness(0, 8, 0, 4)));
            foreach (var x in list) c.Children.Add(T("• " + x, Ty.Small));
        }
        static IEnumerable<string> PlanNotes(Dictionary<string, object> p) => (p.A("notes") ?? new List<object>()).OfType<string>().Where(n => !n.StartsWith(WorkbenchDeveloperRestore.Lead, StringComparison.Ordinal));
        static List<string> CmdlineDiffs(Dictionary<string, object> p) => (p.A("cmdline_differences") ?? new List<object>()).OfType<string>().ToList();

        /// <summary>the startup command line in one plain sentence; the differences themselves are under Technical details</summary>
        static string CmdlineSummary(List<string> diffs, string against) => diffs.Count == 0 ? L10n.Msg.T("workbench.developer.startup_command_line_same", "against", against)
            : L10n.Msg.T("workbench.developer.startup_command_line_differs_places_listed_under", "against", against, "count", (diffs.Count).ToString(), "count_2", diffs.Count);

        /// <summary>the plan's restore point and its one-time confirmation, for Technical details</summary>
        static IEnumerable<string> PointDetails(Dictionary<string, object> p)
        {
            var rp = p.O("restore_point"); var a = rp?.O("archive");
            if (a?.S("path") != null) yield return L10n.Msg.T("workbench.developer.restore_point_file", "path", a.S("path"));
            if (a?.S("sha256") != null) yield return L10n.Msg.T("workbench.developer.sha_256_restore_point_file_checked_when_chosen", "sha256", a.S("sha256"));
            var covers = (rp?.A("covers") ?? new List<object>()).OfType<string>().Select(x => x == RestorePoints.BootStages ? L10n.Msg.T("workbench.developer.startup_stages") : x == RestorePoints.Kernel ? L10n.Msg.T("workbench.developer.startup_software") : x == RestorePoints.SystemPart ? L10n.Msg.T("workbench.developer.system_part") : x == RestorePoints.UserFiles ? L10n.Msg.T("workbench.developer.files_data_storage") : x == RestorePoints.Layout ? L10n.Msg.T("workbench.developer.storage_table_same_now") : x).ToList();
            if (covers.Count > 0) yield return L10n.Msg.T("workbench.developer.restore_point_bring_back", "join", string.Join(", ", covers));
            if (DateTime.TryParse(p.S("expires_utc") ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t))
                yield return L10n.Msg.T("workbench.developer.review_confirmed_until_after_review_again", "to_local_time", t.ToLocalTime().ToString("h:mm tt", En));
        }

        void ShowKernelPlan(Dictionary<string, object> p)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.developer.replace_startup_software"), L10n.Msg.T("workbench.developer.would_change_startup_software_would_replaced", "console", Con));
            sp.Children.Add(Note(filesPoint?.S("banner") ?? SessionRestorePoint.NoticeText, "warn"));
            var c = new StackPanel();
            c.Children.Add(KeyValues((L10n.Msg.T("workbench.window_shared.console_2"), p.S("console_tag")), (L10n.Msg.T("workbench.developer.new_startup_image"), pickedKernel != null ? Path.GetFileName(pickedKernel) : null), (L10n.Msg.T("workbench.developer.changes"), L10n.Msg.T("workbench.developer.startup_software_only"))));
            var diffs = CmdlineDiffs(p);
            c.Children.Add(T(CmdlineSummary(diffs, L10n.Msg.T("workbench.developer.consoles_current_one")), Ty.Text, false, false, new Thickness(0, 8, 0, 4)));
            Bullets(c, L10n.Msg.T("workbench.developer.needs_console"), (p.A("dependencies") ?? new List<object>()).OfType<string>());
            foreach (var n in PlanNotes(p)) c.Children.Add(T(n, Ty.Text, false, true));
            var tech = new List<object> { pickedKernel != null ? L10n.Msg.T("workbench.developer.file_line", "file", pickedKernel) : null, L10n.Msg.T("workbench.developer.format_android_boot_image_ramdisk_compressed_2", "ramdisk_format_case", (p.S("ramdisk_format") != null) ? "its_ramdisk" : "empty", "ramdisk_format", (p.S("ramdisk_format") != null) ? (object)(p.S("ramdisk_format")) : ""),
                L10n.Msg.T("workbench.developer.size_bytes", "bytes", p.L("bytes"), "size", Units.Gb(p.L("bytes"))), p.S("want_sha256") != null ? L10n.Msg.T("workbench.developer.sha_256_new_image", "want_sha256", p.S("want_sha256")) : null,
                p.S("want_md5") != null ? L10n.Msg.T("workbench.developer.md5_new_image", "want_md5", p.S("want_md5")) : null, p.S("now_md5") != null ? L10n.Msg.T("workbench.developer.md5_consoles_startup_software_now", "now_md5", p.S("now_md5")) : null,
                diffs.Count > 0 ? L10n.Msg.T("workbench.developer.command_line_differences", "join", string.Join("; ", diffs)) : null,
                L10n.Msg.T("workbench.developer.written_active_startup_slot_boot2_only_once_read") };
            tech.AddRange(PointDetails(p));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), tech.ToArray()));
            sp.Children.Add(Card(c));
            sp.Children.Add(Note(p.S("code_notice") ?? DeveloperSystem.CodeNotice, "warn"));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.developer.write_startup_software"), "Btn.Primary", () => { if (progress != null) { Show(progress.Panel, "progress"); progress.Update(L10n.Msg.T("workbench.developer.writing_startup_software"), 0, 0); } worker?.Send(new JObj { { "cmd", "kernel-confirm" }, { "digest", p.S("digest") }, { "nonce", p.S("nonce") } }); }),
                                    B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => ShowFilesSession())));
            sp.Children.Add(T(L10n.Msg.T("workbench.developer.cancel_goes_back_session_without_writing"), Ty.Small, false, true));
            Show(sp, "kernel-plan");
        }

        void ShowSystemPlan(Dictionary<string, object> p)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.developer.replace_system_part"), L10n.Msg.T("workbench.developer.would_change_system_part_would_replaced_system", "console", Con));
            sp.Children.Add(Note(filesPoint?.S("banner") ?? SessionRestorePoint.NoticeText, "warn"));
            var c = new StackPanel();
            c.Children.Add(KeyValues((L10n.Msg.T("workbench.window_shared.console_2"), p.S("console_tag")), (L10n.Msg.T("workbench.developer.new_system_image"), p.S("origin")), (L10n.Msg.T("workbench.developer.changes"), L10n.Msg.T("workbench.developer.system_part_only"))));
            c.Children.Add(T(L10n.Msg.T("workbench.developer.checked_system_consoles_board_uses_same"), Ty.Text, false, false, new Thickness(0, 8, 0, 4)));
            foreach (var n in PlanNotes(p)) c.Children.Add(T(n, Ty.Text, false, true));
            var tech = new List<object> { L10n.Msg.T("workbench.developer.format_squashfs_compressed_made_board", "case", (p.S("compression") != null) ? (p.S("board") != null) ? "compressed_made_board" : "compressed_empty" : (p.S("board") != null) ? "empty_made_board" : "empty_empty", "compression", (p.S("compression") != null) ? (object)(p.S("compression")) : "", "board", (p.S("board") != null) ? (object)(p.S("board")) : ""),
                L10n.Msg.T("workbench.developer.size_bytes", "bytes", p.L("bytes"), "size", Units.Gb(p.L("bytes"))), p.S("want_sha256") != null ? L10n.Msg.T("workbench.developer.sha_256_new_image", "want_sha256", p.S("want_sha256")) : null,
                L10n.Msg.T("workbench.developer.system_part_rootfs_nandb_current_system_uses_new", "case", (p.L("current_bytes_used") >= 0) ? (p.L("bytes_used") > 0) ? "value_new_one" : "value_empty" : (p.L("bytes_used") > 0) ? "unknown_amount_new_one" : "unknown_amount_empty", "size", Units.Gb(p.L("part_bytes")), "current_bytes_used", (p.L("current_bytes_used") >= 0) ? (object)(Units.Gb(p.L("current_bytes_used"))) : "", "bytes_used", (p.L("bytes_used") > 0) ? (object)(Units.Gb(p.L("bytes_used"))) : ""),
                p.S("now_md5") != null ? L10n.Msg.T("workbench.developer.md5_system_part_now", "now_md5", p.S("now_md5")) : null,
                L10n.Msg.T("workbench.developer.written_through_consoles_own_encryption_system", "crypt", (p.S("encryption") == "crypt") ? "through_console" : "as_console") };
            tech.AddRange(PointDetails(p));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), tech.ToArray()));
            sp.Children.Add(Card(c));
            sp.Children.Add(Note(p.S("code_notice") ?? DeveloperSystem.CodeNotice, "warn"));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.developer.write_system_part"), "Btn.Primary", () => { if (progress != null) { Show(progress.Panel, "progress"); progress.Update(L10n.Msg.T("workbench.developer.writing_system_part"), 0, 0); } worker?.Send(new JObj { { "cmd", "system-confirm" }, { "digest", p.S("digest") }, { "nonce", p.S("nonce") } }); }),
                                    B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => ShowFilesSession())));
            sp.Children.Add(T(L10n.Msg.T("workbench.developer.cancel_goes_back_session_without_writing"), Ty.Small, false, true));
            Show(sp, "system-plan");
        }

        // ------------------------------------------------------------------ choosing a restore point (the test boot and the way back)
        /// <summary>the complete console backups in the backup location for a restore point, with the reason when the list is empty or could
        /// not be read (the restore point's own check decides whether a backup is this console's)</summary>
        (ComboBox list, string empty) RestorePointList()
        {
            var list = new ComboBox(); string empty = null;
            try
            {
                foreach (var e in History.List(settings).Where(x => (x.Status == BackupStatus.Verified || x.Status == BackupStatus.NeedsVerification) && (x.PrimaryPath ?? x.ArchivePath) != null))
                    list.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.developer.simulated_console", "simulated", (e.Simulated) ? "simulated" : "empty", "when", e.When, "console_tag", e.ConsoleTag), Tag = e.PrimaryPath ?? e.ArchivePath });
                if (list.Items.Count == 0) empty = L10n.Msg.T("workbench.developer.no_complete_console_backups_backup_location");
            }
            catch (Exception) { empty = L10n.Msg.T("workbench.developer.backup_location_could_not_read_choose_browse_use"); }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            return (list, empty);
        }
        Button BrowseRestorePoint(ComboBox list, Action chosen = null) => B(L10n.Msg.T("workbench.window_shared.browse"), "Btn.Ghost", () =>
        {
            var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.developer.choose_console_backup_restore_point"), null, FileKinds.ConsoleBackupFilter, "console-backup");
            if (chosenFile != null) { list.Items.Insert(0, new ComboBoxItem { Content = chosenFile, Tag = chosenFile }); list.SelectedIndex = 0; chosen?.Invoke(); }
        });

        // ------------------------------------------------------------------ test boot in memory
        void ShowTestBootIntro()
        {
            var sp = SectionHead(L10n.Msg.T("workbench.developer.test_boot_memory"), L10n.Msg.T("workbench.developer.try_startup_image_starting_consoles_memory", "console", Con));
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.developer.start"), Ty.Heading, true, false, new Thickness(0, 0, 0, 8)));
            var own = new RadioButton { Content = L10n.Msg.T("workbench.developer.my_restore_points_own_startup_software"), GroupName = "testboot", IsChecked = true, Margin = new Thickness(0, 4, 0, 6) };
            var file = new RadioButton { Content = L10n.Msg.T("workbench.developer.startup_image_file"), GroupName = "testboot", Margin = new Thickness(0, 4, 0, 10) };
            c.Children.Add(own); c.Children.Add(file);
            var path = new TextBox { IsReadOnly = true };
            c.Children.Add(Field(L10n.Msg.T("workbench.developer.startup_image_file_2"), path, B(L10n.Msg.T("workbench.window_shared.browse"), "Btn.Ghost", () => { var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.developer.choose_startup_image_file"), null, null, "startup-image"); if (chosenFile != null) { path.Text = chosenFile; file.IsChecked = true; } })));
            c.Children.Add(T(L10n.Msg.T("workbench.developer.restore_point"), Ty.Heading, true, false, new Thickness(0, 6, 0, 6)));
            c.Children.Add(T(L10n.Msg.T("workbench.developer.test_boot_does_not_make_fresh_backup_first", "notice_text", SessionRestorePoint.NoticeText), Ty.Text, false, true, new Thickness(0, 0, 0, 10)));
            var (list, empty) = RestorePointList();
            var emptyLine = T(empty ?? "", Ty.Small, false, true); emptyLine.Visibility = empty == null ? Visibility.Collapsed : Visibility.Visible;
            c.Children.Add(Field(L10n.Msg.T("workbench.developer.restore_point_backup_console"), list, BrowseRestorePoint(list, () => emptyLine.Visibility = Visibility.Collapsed)));
            c.Children.Add(emptyLine);
            c.Children.Add(Details(TechNes,
                L10n.Msg.T("workbench.developer.startup_image_file_must_android_boot_image"),
                L10n.Msg.T("workbench.developer.my_restore_points_own_startup_software_startup"),
                L10n.Msg.T("workbench.developer.console_waits_boot_roms_usb_mode_fel_workbench")));
            sp.Children.Add(Card(c));
            sp.Children.Add(Note(TestBootEngine.ImageNotice, "warn"));
            if (!profile.ConsoleTasks || profile.TestBootRecoveryStep == null) sp.Children.Add(FamilyNotYetNote());
            else if (string.IsNullOrEmpty(opt.SimulatedConsole))
            {
                var s = new StackPanel();
                var closed = ClosedOnRealConsole("test-boot");   // the test boot's own boundary (Gate.DeveloperTestBoot)
                if (closed != null) s.Children.Add(Note(L10n.Msg.T("workbench.window_shared.page_starts_nothing", "closed", closed), "warn"));
                s.Children.Add(T(L10n.Msg.T("workbench.window_shared.connect_console"), Ty.Heading, true, false, new Thickness(0, 0, 0, 10)));
                s.Children.Add(Numbered(L10n.Msg.T("workbench.developer.turn_off_connect_pc_usb_cable", "console", Con), profile.TestBootRecoveryStep, L10n.Msg.T("workbench.developer.workbench_reads_only_consoles_hardware_id_until")));
                s.Children.Add(T(DriverStepNote, Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
                sp.Children.Add(Card(s));
            }
            var problem = new ContentControl { Focusable = false };
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.developer.review_test_boot"), "Btn.Primary", () =>
            {
                var rp = (list.SelectedItem as ComboBoxItem)?.Tag as string; bool img = file.IsChecked == true;
                if (string.IsNullOrEmpty(rp)) { problem.Content = Note(L10n.Msg.T("workbench.developer.choose_restore_point_backup_console"), "bad"); return; }
                if (img && string.IsNullOrEmpty(path.Text)) { problem.Content = Note(L10n.Msg.T("workbench.developer.choose_startup_image_file_2"), "bad"); return; }
                problem.Content = null;
                var r = ConsoleReq("test-boot"); r.Add("class", img ? TestBootEngine.ImageFile : TestBootEngine.OwnStartup); r.Add("backup", rp); if (img) r.Add("image", path.Text);
                StartOp("test-boot", L10n.Msg.T("workbench.developer.checking_restore_point"), L10n.Msg.T("workbench.developer.console_only_identified_nothing_sent_until"), r);
            }), B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", BackToSection)));
            sp.Children.Add(problem);
            Show(sp, "test-boot");
        }

        void ShowTestBootPlan(Dictionary<string, object> p)
        {
            bool own = p.S("class") == TestBootEngine.OwnStartup;
            var sp = SectionHead(L10n.Msg.T("workbench.developer.review_test_boot"), L10n.Msg.T("workbench.developer.workbench_would_send_memory_start_nothing_been", "console", Con));
            sp.Children.Add(Note(Banner(p), "warn"));
            var c = new StackPanel();
            c.Children.Add(KeyValues((L10n.Msg.T("workbench.window_shared.console_2"), p.S("console_tag")), (L10n.Msg.T("workbench.developer.starts"), p.S("origin"))));
            var diffs = CmdlineDiffs(p);
            if (!own) c.Children.Add(T(CmdlineSummary(diffs, L10n.Msg.T("workbench.developer.restore_points_startup_software")), Ty.Text, false, false, new Thickness(0, 8, 0, 4)));
            Bullets(c, L10n.Msg.T("workbench.developer.needs_console"), (p.A("dependencies") ?? new List<object>()).OfType<string>());
            foreach (var n in PlanNotes(p)) c.Children.Add(T(n, Ty.Text, false, true));
            var tech = new List<object> { L10n.Msg.T("workbench.developer.format_android_boot_image_ramdisk_compressed", "ramdisk_bytes", (p.S("ramdisk_format") != null && p.L("ramdisk_bytes") > 0) ? "its_ramdisk" : "empty", "ramdisk_format", (p.S("ramdisk_format") != null && p.L("ramdisk_bytes") > 0) ? (object)(p.S("ramdisk_format")) : ""),
                L10n.Msg.T("workbench.developer.size_bytes_bytes_sent_memory_padding", "sent_bytes_case", (p.L("sent_bytes") > 0) ? "bytes_sent" : "empty", "bytes", p.L("bytes"), "size", Units.Gb(p.L("bytes")), "sent_bytes", (p.L("sent_bytes") > 0) ? (object)(p.L("sent_bytes")) : ""),
                L10n.Msg.T("workbench.developer.kernel_ramdisk", "ramdisk_bytes_case", (p.L("ramdisk_bytes") > 0) ? "value" : "none", "size", Units.Gb(p.L("kernel_bytes")), "ramdisk_bytes", (p.L("ramdisk_bytes") > 0) ? (object)(Units.Gb(p.L("ramdisk_bytes"))) : ""),
                p.S("sha256") != null ? L10n.Msg.T("workbench.developer.sha_256", "sha256", p.S("sha256")) : null, p.S("md5") != null ? L10n.Msg.T("workbench.developer.md5", "md5", p.S("md5")) : null,
                p.S("cmdline") != null ? L10n.Msg.T("workbench.developer.command_line", "cmdline", p.S("cmdline")) : null,
                diffs.Count > 0 ? L10n.Msg.T("workbench.developer.command_line_differences_restore_points_startup", "join", string.Join("; ", diffs)) : null,
                L10n.Msg.T("workbench.developer.sent_once_consoles_memory_boot_roms_usb_mode_fel") };
            tech.AddRange(PointDetails(p));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), tech.ToArray()));
            sp.Children.Add(Card(c));
            sp.Children.Add(Note(p.S("notice"), own ? "info" : "warn"));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.developer.start_memory"), "Btn.Primary", () => { Show(progress.Panel, "progress"); progress.Update(L10n.Msg.T("workbench.developer.sending_image_consoles_memory"), 0, 0); worker?.Send(new JObj { { "cmd", "test-boot-confirm" }, { "digest", p.S("digest") }, { "nonce", p.S("nonce") } }); }),
                                    B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => Leave("Developer Mode"))));
            Show(sp, "test-boot-plan");
        }

        void TestBootResult(Dictionary<string, object> r)
        {
            var st = r.S("state"); var sp = new StackPanel();
            if (st == "sent")
            {
                sp.Children.Add(PageHead(L10n.Msg.T("workbench.developer.started_consoles_memory"), L10n.Msg.T("workbench.developer.image_memory_started_only_tv_shows_whether_runs", "console", Con)));
                sp.Children.Add(Note(L10n.Msg.T("workbench.developer.workbench_wrote_nothing_consoles_storage_image"), "info"));
                if (r.S("record") != null) sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.developer.record_test_boot", "record", r.S("record"))));
                sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.developer.return_restore_point"), "Btn", () => { BackToSection(); ShowDeveloperReturn(); }), B(L10n.Msg.T("workbench.window_shared.done"), "Btn.Ghost", BackToSection)));
            }
            else
            {
                sp.Children.Add(PageTitle(st == "canceled" ? L10n.Msg.T("workbench.developer.test_boot_canceled") : st == "unavailable" ? L10n.Msg.T("workbench.window_shared.not_available_version") : L10n.Msg.T("workbench.developer.test_boot_did_not_start")));
                sp.Children.Add(Note(L10n.Msg.Reason(r.S("problem")) ?? L10n.Msg.T("workbench.developer.nothing_sent_console"), st == "canceled" ? "info" : "bad"));
                if (st != "unavailable") sp.Children.Add(T(L10n.Msg.T("workbench.developer.workbench_wrote_nothing_consoles_storage"), Ty.Text, false, true));
                if (r.S("record") != null) sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.developer.record_test_boot", "record", r.S("record"))));
                sp.Children.Add(Buttons(st == "unavailable" ? null : B(L10n.Msg.T("workbench.window_shared.try_again"), "Btn", () => { BackToSection(); ShowTestBootIntro(); }), B(L10n.Msg.T("workbench.window_shared.done"), st == "unavailable" ? "Btn" : "Btn.Ghost", BackToSection)));
            }
            Show(sp, "result");
        }

        // ------------------------------------------------------------------ the guided way back
        void ShowDeveloperReturn()
        {
            var sp = SectionHead(L10n.Msg.T("workbench.developer.return_restore_point"), L10n.Msg.T("workbench.developer.put_back_way_one_backups_recorded_changes", "console", Con));
            var c = new StackPanel();
            c.Children.Add(Numbered(L10n.Msg.T("workbench.developer.choose_backup_used_restore_point"), L10n.Msg.T("workbench.developer.workbench_opens_console_restore_connect_console"),
                L10n.Msg.T("workbench.developer.console_restore_backs_up_console_now_writes_back"),
                L10n.Msg.T("workbench.developer.consoles_startup_stages_changed_use_console")));
            var (list, empty) = RestorePointList();
            var emptyLine = T(empty ?? "", Ty.Small, false, true); emptyLine.Visibility = empty == null ? Visibility.Collapsed : Visibility.Visible;
            Button open = null; var why = T(L10n.Msg.T("workbench.developer.choose_restore_point_above_open_console_restore"), Ty.Small, false, true); why.Visibility = list.Items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            c.Children.Add(Field(L10n.Msg.T("workbench.developer.restore_point"), list, BrowseRestorePoint(list, () => { emptyLine.Visibility = Visibility.Collapsed; why.Visibility = Visibility.Collapsed; if (open != null) open.IsEnabled = true; })));
            c.Children.Add(emptyLine);
            c.Children.Add(Details(TechNes, L10n.Msg.T("workbench.developer.startup_stages_boot0_boot1_u_boot_console"),
                L10n.Msg.T("workbench.developer.console_restore_checks_console_backups_console")));
            sp.Children.Add(Card(c));
            sp.Children.Add(Note(SessionRestorePoint.NoticeText, "warn"));
            open = B(L10n.Msg.T("workbench.developer.open_console_restore"), "Btn.Primary", () => { if ((list.SelectedItem as ComboBoxItem)?.Tag is string f) { Enter("Console Restore"); ShowRestoreReview(f); } }, list.Items.Count > 0);
            sp.Children.Add(Buttons(open, B("Console Rescue", "Btn", () => Go("Console Rescue")), B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", BackToSection)));
            sp.Children.Add(why);
            Show(sp, "developer-return");
        }

        /// <summary>Developer Mode's worker events (the rest are the file session's and the Workbench's)</summary>
        bool OnDeveloperEvent(Dictionary<string, object> ev)
        {
            switch (ev.S("event"))
            {
                case "kernel-plan": if (ev.B("ok")) ShowKernelPlan(ev.O("plan")); else ShowFilesSession(L10n.Msg.Reason(ev.S("problem")), "bad"); return true;
                case "system-plan": if (ev.B("ok")) ShowSystemPlan(ev.O("plan")); else ShowFilesSession(L10n.Msg.Reason(ev.S("problem")), "bad"); return true;
                case "test-boot-plan": ShowTestBootPlan(ev.O("plan")); return true;
            }
            return false;
        }
    }

    /// <summary>the words a restore point's banner starts with (workbench.restore_point.restore_point up to its first value), as the
    /// engine writes it in the language in use</summary>
    static class WorkbenchDeveloperRestore
    {
        internal static string Lead { get { var t = L10n.Msg.T("workbench.restore_point.restore_point", "date_text", "\u0001", "notice_text", "\u0001"); int i = t.IndexOf('\u0001'); return i < 0 ? t : t.Substring(0, i); } }
    }
}
