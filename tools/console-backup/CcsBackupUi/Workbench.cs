// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// CCS Console Workbench: the window's sections, the same in the standalone (CCS-Console-Workbench.exe) and in Classic Cart Studio (the side
// column and the Dashboard are in WorkbenchShell.cs):
//   Console Operations  Console Backup · Console Restore (a backup, the way back from preparation) · Console Rescue (startup stages) ·
//                       Console Composer (fresh setup, rebuilding, migration, HOME Designer) · Console Browser (check-up; Expert Mode inside)
//   Backup Files        Backup Browser · Backup Repair
//   Advanced            Developer Mode
// Every console operation runs in the controlled worker (WorkerClient), each under its own write boundary in Gate; offline work on backup
// files never needs a console or a USB driver.
using CcsBackup.Driver;
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        StackPanel SectionHead(string title, string text) => PageHead(title, text);

        /// <summary>a console task's connection steps, after one line on whether this version does the task with a real console of the chosen
        /// family (cmd: the task's worker request): available (a task that only reads, or one that changes the console after its review and
        /// your confirmation), not available for this console model, or behind a closed boundary. operation: the console model operation when
        /// the request alone does not say it (a file session: Expert Mode's "files" or Developer Mode's "developer")</summary>
        UIElement ConnectSteps(string what, string cmd, string operation = null, string heading = null)
        {
            if (!profile.ConsoleTasks || profile.RecoveryStep == null) return FamilyNotYetNote();
            var steps = new StackPanel();
            var modelWhy = CcsBackup.Device.ConsoleModels.ById(profile.PhysicalModel)?.Refusal(operation ?? OperationOfRequest(cmd));
            var closed = ClosedOnRealConsole(cmd);
            steps.Children.Add(modelWhy != null ? Note(L10n.Msg.T("workbench.workbench.page_starts_nothing", "model_why", modelWhy), "info")
                : closed != null ? Note(L10n.Msg.T("workbench.window_shared.page_starts_nothing", "closed", closed), "warn")
                : ReadOnlyRequest(cmd) ? Note(L10n.Msg.T("workbench.workbench.available_real_task_only_reads_console_nothing", "console", Con), "ok")
                : Note(L10n.Msg.T("workbench.workbench.available_real_task_changes_console_only_after", "console", Con), "ok"));
            steps.Children.Add(T(heading ?? L10n.Msg.T("workbench.window_shared.connect_console"), 15, true, false, new Thickness(0, 0, 0, 10)));
            steps.Children.Add(Numbered(L10n.Msg.T("workbench.workbench.turn_off_connect_pc_usb_cable", "console", Con), profile.RecoveryStep, L10n.Msg.T("workbench.workbench.tv_stays_dark_until_start_task_below_shows", "what", what)));
            steps.Children.Add(T(DriverStepNote, 12.5, false, true, new Thickness(0, 6, 0, 0)));
            return Card(steps);
        }

        void StartOp(string op, string title, string note, JObj req)
        {
            // a file session is Developer Mode's operation when its scope is "dev", Expert Mode's otherwise (each console model's own capability)
            if (!FamilyHasTasks(op == "files" && req["scope"] as string == "dev" ? "developer" : OperationOf(op)) || !BoundaryOpen(req["cmd"] as string) || !OwnTaskAllows(OpTitle(op))) return;
            if (!driverReady && string.IsNullOrEmpty(opt.SimulatedConsole)) { WithDriver(() => StartOp(op, title, note, req)); return; }
            if (ConsoleLock.IsBusy()) { Show(Message(L10n.Msg.T("workbench.window_shared.another_console_task_running"), L10n.Msg.T("workbench.window_shared.console_already_use_window_another_ccs_console"), "bad"), "msg"); return; }
            progress = new ProgressView(this, title, note, L10n.Msg.T("workbench.window_shared.cancel"), () => { worker?.Cancel(); progress.Say(L10n.Msg.T("workbench.window_shared.canceling")); });
            Show(progress.Panel, "progress");
            NewSession(op);
            worker.Send(req);
        }

        // ------------------------------------------------------------------ Console Restore
        void ShowRestoreHub()
        {
            var sp = SectionHead(L10n.Msg.T("workbench.workbench.console_restore"), L10n.Msg.T("workbench.workbench.put_backup_back_console_came_undo_classic_cart", "console", Con));
            sp.Children.Add(CardGrid(260, 3,
                ActionCard(L10n.Msg.T("workbench.window_shared.restore_backup"), L10n.Msg.T("workbench.workbench.put_backup_console_back_review_exactly_changes"), "Btn.Primary", () => ShowRestorePick()),
                ActionCard(L10n.Msg.T("workbench.workbench.add_ons_startup"), L10n.Msg.T("workbench.workbench.add_remove_ccs_mod_ccs_home_ccs_nucleus_choose"), "Btn", () => ShowMethods(), L10n.Msg.T("workbench.workbench.choose_add_ons")),
                ActionCard(L10n.Msg.T("workbench.workbench.return_original_software"), L10n.Msg.T("workbench.workbench.undo_classic_cart_studios_preparation_put_back"), "Btn", () => ShowReturn())));
            sp.Children.Add(T(L10n.Msg.T("workbench.workbench.console_no_longer_starts_console_rescue_writes"), Ty.Small, false, true));
            Show(sp, "restore-hub");
        }

        // ------------------------------------------------------------------ Console Rescue (startup stages)
        Dictionary<string, object> rescueDiag; string rescueTag;
        void ShowRescue()
        {
            var sp = SectionHead("Console Rescue", L10n.Msg.T("workbench.workbench.no_longer_starts_because_stage_bootloader", "console", Con));
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.window_shared.how_works"), 15, true, false, new Thickness(0, 0, 0, 10)));
            c.Children.Add(Numbered(L10n.Msg.T("workbench.workbench.consoles_startup_stages_read_checked_nothing"), L10n.Msg.T("workbench.workbench.choose_backup_same_console_holds_complete_copies"), L10n.Msg.T("workbench.workbench.console_now_backed_up_first_damaged_stage_kept"), L10n.Msg.T("workbench.workbench.only_chosen_stage_written_once_read_back_switch")));
            c.Children.Add(Note(L10n.Msg.T("workbench.workbench.stage_only_ever_taken_backup_same_console_black"), "warn"));
            c.Children.Add(T(L10n.Msg.T("workbench.workbench.not_same_backup_repair_backup_repair_fixes"), Ty.Small, false, true));
            c.Children.Add(Details(TechNes, L10n.Msg.T("workbench.workbench.startup_stages_boot0_first_stage_boot1_u_boot"), L10n.Msg.T("workbench.workbench.each_chosen_stage_written_once_read_back_write")));
            sp.Children.Add(Card(c));
            if (string.IsNullOrEmpty(opt.SimulatedConsole) || !profile.ConsoleTasks) sp.Children.Add(ConnectSteps(L10n.Msg.T("workbench.workbench.nothing_written_until_confirm_plan"), "rescue"));
            sp.Children.Add(Buttons(B(string.IsNullOrEmpty(opt.SimulatedConsole) ? L10n.Msg.T("workbench.window_shared.check_console") : L10n.Msg.T("workbench.workbench.check_console_simulated"), "Btn.Primary", () => StartOp("rescue", L10n.Msg.T("workbench.workbench.checking_startup_stages"), L10n.Msg.T("workbench.workbench.keep_usb_cable_connected"), ConsoleReq("rescue")))));
            Show(sp, "rescue");
        }

        void ShowRescueChoice(Dictionary<string, object> ev)
        {
            rescueDiag = ev; rescueTag = ev.S("console_tag");
            var sp = SectionHead("Console Rescue", L10n.Msg.Reason(ev.S("text")));
            var damaged = (ev.A("damaged") ?? new List<object>()).OfType<string>().ToList();
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.workbench.stages_write"), 14, true));
            var cb1 = new CheckBox { Content = L10n.Msg.T("workbench.workbench.bootloader_boot1_u_boot"), IsChecked = damaged.Contains("boot1"), Margin = new Thickness(0, 4, 0, 4) };
            var cb0 = new CheckBox { Content = L10n.Msg.T("workbench.workbench.first_startup_stage_boot0"), IsChecked = damaged.Contains("boot0"), Margin = new Thickness(0, 4, 0, 4) };
            c.Children.Add(cb1); c.Children.Add(cb0);
            var list = new ComboBox();
            foreach (var e in History.List(settings).Where(x => (x.Status == BackupStatus.Verified || x.Status == BackupStatus.NeedsVerification) && (rescueTag == null || x.ConsoleTag == rescueTag)))
                list.Items.Add(new ComboBoxItem { Content = e.When + "  ·  " + Path.GetFileName(e.PrimaryPath), Tag = e.PrimaryPath });
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            c.Children.Add(new Border { Height = 10 });
            c.Children.Add(Field(L10n.Msg.T("workbench.workbench.backup_console_take_them"), list, B(L10n.Msg.T("workbench.window_shared.browse"), "Btn.Ghost", () => { var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.workbench.choose_backup_console"), null, FileKinds.ConsoleBackupFilter, "console-backup"); if (chosenFile != null) { list.Items.Insert(0, new ComboBoxItem { Content = chosenFile, Tag = chosenFile }); list.SelectedIndex = 0; } })));
            TextBox ack = null;
            if (damaged.Count > 0)
            {
                c.Children.Add(Note(L10n.Msg.T("workbench.workbench.damaged_stage_cannot_saved_continue_type_exactly", "acknowledgment", ev.S("acknowledgment")), "warn"));
                ack = new TextBox(); System.Windows.Automation.AutomationProperties.SetName(ack, L10n.Msg.T("workbench.workbench.acknowledgment")); c.Children.Add(Field(L10n.Msg.T("workbench.workbench.type_here"), ack));
            }
            sp.Children.Add(Card(c));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.workbench.review_repair"), "Btn.Primary", () =>
            {
                var stages = new List<object>(); if (cb1.IsChecked == true) stages.Add("boot1"); if (cb0.IsChecked == true) stages.Add("boot0");
                var file = (list.SelectedItem as ComboBoxItem)?.Tag as string;
                Show(progress.Panel, "progress"); progress.Update(L10n.Msg.T("workbench.workbench.backing_up_console_now"), 0, 0);
                worker?.Send(new JObj { { "cmd", "rescue-choose" }, { "backup", file }, { "stages", stages }, { "ack", ack?.Text } });
            }), B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => Leave("Console Rescue"))));
            Show(sp, "rescue-choose");
        }

        void ShowRescuePlan(Dictionary<string, object> p)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.workbench.review_repair"), L10n.Msg.T("workbench.workbench.console_rescue_would_write_nothing_been_written", "console", Con));
            var c = new StackPanel();
            foreach (var s in (p.A("stages") ?? new List<object>()).OfType<Dictionary<string, object>>().Where(x => x.B("change")))
                c.Children.Add(T(L10n.Msg.T("workbench.workbench.startup_stage_written", "case", (s.S("stage") == "boot0" ? "boot0" : "boot1") + "_" + (s.S("now") == "unreadable" ? "unreadable" : s.S("now") == "invalid" || s.S("now") == "noimage" ? "damaged" : "differs"), "size", Units.Gb(s.L("bytes"))), 13));
            foreach (var n in (p.A("not_preserved") ?? new List<object>()).OfType<string>()) c.Children.Add(Note(L10n.Msg.T("workbench.workbench.not_preserved", "value", n), "warn"));
            foreach (var n in (p.A("notes") ?? new List<object>()).OfType<string>()) c.Children.Add(T(n, 13));
            sp.Children.Add(Card(c));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.workbench.repair_now"), "Btn.Primary", () => { Show(progress.Panel, "progress"); worker?.Send(new JObj { { "cmd", "rescue-confirm" }, { "digest", p.S("digest") }, { "nonce", p.S("nonce") } }); }),
                                    B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => Leave("Console Rescue"))));
            Show(sp, "rescue-plan");
        }

        void RescueResult(Dictionary<string, object> r)
        {
            var st = r.S("state"); var sp = new StackPanel();
            if (st == "rescued")
            {
                sp.Children.Add(PageTitle(L10n.Msg.T("workbench.workbench.repaired_read_back")));
                sp.Children.Add(Note(L10n.Msg.T("workbench.workbench.switch_console_off_disconnect_usb_cable_switch"), "ok"));
            }
            else { sp.Children.Add(PageTitle(st == "nothing-to-do" ? L10n.Msg.T("workbench.workbench.nothing_repair") : st == "canceled" ? L10n.Msg.T("workbench.window_shared.canceled") : L10n.Msg.T("workbench.workbench.repair_did_not_complete"))); sp.Children.Add(Note(L10n.Msg.Reason(r.S("problem")) ?? "", st == "nothing-to-do" ? "info" : "bad")); }
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.done"), "Btn", () => { worker?.Send(new JObj { { "cmd", "quit" } }); Go("Console Rescue"); })));
            Show(sp, "result");
        }

        // ------------------------------------------------------------------ Console Composer
        void ShowComposer()
        {
            var sp = SectionHead("Console Composer", L10n.Msg.T("workbench.workbench.set_up_own_backups_files_fresh_classic_cart", "console", Con));
            sp.Children.Add(Group(L10n.Msg.T("workbench.workbench.set_up_console"), 0));
            sp.Children.Add(CardGrid(270, 3,
                ActionCard(L10n.Msg.T("workbench.workbench.start_fresh_classic_cart_studio"), L10n.Msg.T("workbench.workbench.prepare_console_classic_cart_studios_home_after"), "Btn.Primary", () => ShowPrepare(), L10n.Msg.T("workbench.workbench.start_fresh")),
                ActionCard(L10n.Msg.T("workbench.workbench.set_up_like_my_other_console"), L10n.Msg.T("workbench.workbench.use_backup_another_console_source_games_saves"), "Btn", () => ShowComposerPlan("like-my-other-console")),
                ActionCard(L10n.Msg.T("workbench.workbench.rebuild_my_backups"), L10n.Msg.T("workbench.workbench.choose_bring_back_one_more_backups_console"), "Btn", () => ShowComposerPlan("rebuild-from-backups"))));
            sp.Children.Add(Group(L10n.Msg.T("workbench.workbench.community_mods")));
            sp.Children.Add(CardGrid(270, 2, ActionCard(L10n.Msg.T("workbench.workbench.community_mods_2"), L10n.Msg.T("workbench.workbench.browse_mods_other_authors_make_install_update", "console", Con), "Btn", () => ShowCommunity("browse"))));
            sp.Children.Add(Group(L10n.Msg.T("workbench.workbench.designs_system_images_packages")));
            sp.Children.Add(CardGrid(270, 2,
                ActionCard("HOME Designer", L10n.Msg.T("workbench.workbench.design_classic_cart_studios_home_own_pictures"), "Btn", () => ShowDesigner()),
                ActionCard(L10n.Msg.T("workbench.workbench.system_images"), L10n.Msg.T("workbench.workbench.add_system_image_own_ccs_nucleus_start_choice"), "Btn", () => ShowFirmware()),
                ActionCard(L10n.Msg.T("workbench.workbench.apply_private_restore_package"), L10n.Msg.T("workbench.workbench.put_files_private_restore_package_built_console"), "Btn", () => ShowApplyPackage()),
                ActionCard(CcsBackup.Browse.SegaPictures.Title, L10n.Msg.T("workbench.workbench.see_them_choose_whether_remove_them_console", "explanation", CcsBackup.Browse.SegaPictures.Explanation), "Btn", () => ShowSegaPictures()),
                ActionCard(L10n.Msg.T("workbench.workbench.open_shared_plan"), L10n.Msg.T("workbench.workbench.see_shared_composition_plan_someone_shared_asks"), "Btn", () => OpenPlan())));
            Show(sp, "composer");
        }

        // ------------------------------------------------------------------ Console Browser (check-up; Expert Mode inside)
        void ShowConsoleBrowser()
        {
            var sp = SectionHead("Console Browser", L10n.Msg.T("workbench.workbench.check_look_through_files_while_connected_check", "console", Con));
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.workbench.check_up_shows_whether_startup_software_one"), 13));
            c.Children.Add(T(L10n.Msg.T("workbench.workbench.check_up_recovery_mode_usual_menu"), 13, false, false, new Thickness(0, 6, 0, 0)));
            c.Children.Add(Note(L10n.Msg.T("workbench.workbench.console_session_runs_memory_nothing_installed"), "info"));
            sp.Children.Add(Card(c));
            if (string.IsNullOrEmpty(opt.SimulatedConsole) || !profile.ConsoleTasks) sp.Children.Add(ConnectSteps(L10n.Msg.T("workbench.workbench.session_only_reads"), "browse"));
            sp.Children.Add(Buttons(B(StartCheckupLabel, "Btn.Primary", StartCheckup),
                                    B(L10n.Msg.T("workbench.workbench.expert_mode_2"), "Btn.Ghost", () => ShowFilesIntro("user"))));
            Show(sp, "console-browser");
        }

        string StartCheckupLabel => string.IsNullOrEmpty(opt.SimulatedConsole) ? L10n.Msg.T("workbench.workbench.start_check_up") : L10n.Msg.T("workbench.workbench.start_check_up_simulated");

        /// <summary>Start the Check-Up: first how the console is connected, from this PC's own list of devices (nothing is sent to the console
        /// and nothing on this PC changes). In recovery mode the check-up starts; on its usual menu, with no console or with several, the mode
        /// page says what this PC sees and how to switch to recovery mode. The check-up never restarts a console on its own.</summary>
        void StartCheckup()
        {
            if (!string.IsNullOrEmpty(opt.SimulatedConsole)) { StartBrowse(); return; }
            if (!FamilyHasTasks(OperationOf("browse")) || !BoundaryOpen("browse")) return;
            Show(new ProgressView(this, L10n.Msg.T("workbench.workbench.check_up_looking_console"), L10n.Msg.T("workbench.workbench.check_up_looking_console_text", "console", Con), null, null).Panel, "progress");
            ReadConsoleMode((a, error) => { if (ConnectionDoctor.ModeOf(a) == ConsoleMode.Recovery) StartBrowse(); else ShowCheckMode(null, a, error); });
        }

        void StartBrowse() => StartOp("browse", L10n.Msg.T("workbench.window_shared.checking_console"), L10n.Msg.T("workbench.workbench.session_only_reads_keep_usb_cable_connected"), ConsoleReq("browse"));

        /// <summary>how the console is connected now (Connection.cs: reads this PC's devices and tries the console's network address; changes
        /// nothing); then on this window's thread: the assessment, or null with the reason this PC's devices could not be read</summary>
        void ReadConsoleMode(Action<ConnAssessment, string> then) =>
            Task.Run(() => ConnectionDoctor.Assess(new WindowsConnectionReader().Read(true), connMemory))
                .ContinueWith(t => then(t.IsFaulted ? null : t.Result, t.IsFaulted ? t.Exception.GetBaseException().Message : null), TaskScheduler.FromCurrentSynchronizationContext());

        /// <summary>the check-up did not identify a console (o: the session's own outcome, with its reason), or it did not start because the
        /// console is not in recovery mode (o null): what this PC sees now (a), how to switch to recovery mode, and Check Again or Back. A
        /// console on its usual menu is never restarted for this; inside Classic Cart Studio its View Connected Console is offered instead.</summary>
        void ShowCheckMode(CheckupOutcome o, ConnAssessment a, string readError)
        {
            var mode = ConnectionDoctor.ModeOf(a);
            string title = o == null
                ? (mode == ConsoleMode.Normal ? L10n.Msg.T("workbench.workbench.check_up_console_usual_menu") : mode == ConsoleMode.Several ? a.Title
                   : mode == null ? L10n.Msg.T("workbench.workbench.check_up_usb_devices_not_read") : L10n.Msg.T("workbench.workbench.check_up_no_console_found"))
                : o.State == "canceled" ? L10n.Msg.T("workbench.workbench.check_up_canceled") : o.State == "busy" ? L10n.Msg.T("workbench.window_shared.another_console_task_running")
                : o.State == "unavailable" ? L10n.Msg.T("workbench.workbench.check_up_not_available") : o.State == "refused" ? L10n.Msg.T("workbench.workbench.check_up_did_not_start")
                : L10n.Msg.T("workbench.workbench.check_up_console_not_identified");   // the session started, but the console's identity could not be read
            var sp = SectionHead(title, o == null ? L10n.Msg.T("workbench.workbench.check_up_reads_recovery_mode_nothing_sent") : L10n.Msg.T("workbench.workbench.check_up_no_console_identified"));
            var k = new StackPanel();
            if (o?.Problem != null) k.Children.Add(Note(L10n.Msg.Reason(o.Problem), o.State == "canceled" ? "info" : "warn"));
            bool real = string.IsNullOrEmpty(opt.SimulatedConsole), studio = real && mode == ConsoleMode.Normal && opt.Studio != null && StudioExeOk();
            if (real)   // a simulated console has no USB connection to describe
            {
                k.Children.Add(T(L10n.Msg.T("workbench.workbench.check_up_pc_sees_now"), 15, true, false, new Thickness(0, o?.Problem != null ? 10 : 0, 0, 6)));
                k.Children.Add(T(mode == ConsoleMode.Recovery ? L10n.Msg.T("workbench.workbench.check_up_sees_recovery")
                    : mode == ConsoleMode.Normal ? L10n.Msg.T("workbench.workbench.check_up_sees_usual_menu", "studio", studio ? "studio" : "alone")
                    : mode == ConsoleMode.Several ? a.Detail
                    : mode == null ? L10n.Msg.T("workbench.workbench.check_up_sees_unread") : L10n.Msg.T("workbench.workbench.check_up_sees_none", "console", Con), Ty.Text));
                if (a != null && a.Console != null && !a.UsableNow && !a.WaitAndRecheck) k.Children.Add(T(a.Title + ". " + a.Detail, Ty.Small, false, true, new Thickness(0, 6, 0, 0)));   // the connection's own state (a driver Windows chose, a device that failed): told, nothing repaired for a check-up
                if (readError != null) k.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), readError));
            }
            if (k.Children.Count > 0) sp.Children.Add(Card(k));
            if (real && mode != ConsoleMode.Recovery) sp.Children.Add(ConnectSteps(L10n.Msg.T("workbench.workbench.session_only_reads"), "browse"));
            Border opened = null;
            sp.Children.Add(Buttons(B(mode == ConsoleMode.Recovery || !real ? StartCheckupLabel : L10n.Msg.T("workbench.workbench.check_up_check_again"), "Btn.Primary", StartCheckup),
                studio ? B(L10n.Msg.T("workbench.workbench.check_up_view_in_studio"), "Btn", () =>
                {
                    if (opened != null) sp.Children.Remove(opened);
                    opened = Note(StartStudioView(opt.Studio.Exe) ? L10n.Msg.T("workbench.workbench.check_up_studio_opens_view") : L10n.Msg.T("workbench.workbench.check_up_studio_not_opened"), "info");
                    sp.Children.Add(opened);
                }) : null,
                B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", () => Go("Console Browser"))));
            Show(sp, "check-mode");
        }

        /// <summary>asks Classic Cart Studio (its installed program) for its View Connected Console (tests may replace it); false when it could
        /// not be started</summary>
        internal static Func<string, bool> StartStudioView = exe =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--view-console") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) }); return true; }
            catch (Exception) { return false; }
        };

        Dictionary<string, object> lastCheckup;
        /// <summary>the data storage's file system condition as the file system itself records it in its header (Ext4Reader.Condition): a
        /// recorded status, not the result of a complete file system check, which Workbench does not run</summary>
        static string FileSystemCondition(string condition)
        {
            switch (condition)
            {
                case "clean": return L10n.Msg.T("workbench.workbench.file_system_marked_clean");
                case "needs-recovery": return L10n.Msg.T("workbench.workbench.file_system_marked_needing_recovery_journal");
                case "not-cleanly-unmounted": return L10n.Msg.T("workbench.workbench.file_system_not_marked_clean_not_closed_normally");
                case null: return L10n.Msg.T("workbench.workbench.not_known_file_system_could_not_read");
                default: return L10n.Msg.T("workbench.workbench.not_known");
            }
        }
        static string FileSystemConditionDetail(string condition) =>
            L10n.Msg.T("workbench.workbench.condition_status_file_system_records_own_header", "condition_case", (condition == null) ? "not_read" : "recorded_value", "condition", !(condition == null) ? (object)(condition) : "");

        void ShowCheckup(Dictionary<string, object> r, bool ended = false)
        {
            // no console identified (refused, canceled, busy, unavailable, or a check-up without the console's identity): the session's own
            // reason and what this PC sees now, never a table of unknowns under the check-up's heading
            var outcome = CheckupOutcome.Of(r);
            if (outcome.Kind == CheckupKind.NotIdentified)
            {
                if (!ended) return;   // the session's result follows at once (WorkerHost Browse); that one page is shown, once
                if (!string.IsNullOrEmpty(opt.SimulatedConsole)) { ShowCheckMode(outcome, null, null); return; }
                Show(new ProgressView(this, L10n.Msg.T("workbench.workbench.check_up_looking_console"), L10n.Msg.T("workbench.workbench.check_up_looking_console_text", "console", Con), null, null).Panel, "progress");
                ReadConsoleMode((a, error) => ShowCheckMode(outcome, a, error)); return;
            }
            lastCheckup = r;
            var c = r.O("checkup") ?? new Dictionary<string, object>(); var s = c.O("storage") ?? new Dictionary<string, object>();
            string Gb(string k) => s.L(k) >= 0 ? Units.Gb(s.L(k)) : L10n.Msg.T("workbench.workbench.check_up_not_read");   // L(): whole numbers arrive as int or long
            var who = seenNow != null && seenNow.Tag == c.S("console_tag") && FriendlyName(seenNow) is string fn ? L10n.Msg.T("workbench.workbench.who_named_console", "friendly_name", fn, "console_tag", c.S("console_tag")) : L10n.Msg.T("workbench.workbench.who_console", "console_tag", c.S("console_tag"));
            var sp = SectionHead(outcome.Kind == CheckupKind.Partial ? L10n.Msg.T("workbench.workbench.console_check_up_partly_read") : L10n.Msg.T("workbench.workbench.console_check_up"), L10n.Msg.T("workbench.workbench.workbench_read_just_now_nothing_console_changed", "who", who));
            var k = new StackPanel();
            var inv = c.O("installed"); var by = inv?.O("files_by_owner");
            k.Children.Add(KeyValues((L10n.Msg.T("workbench.workbench.startup_software"), c.S("kernel") ?? L10n.Msg.T("workbench.workbench.unknown")),
                (L10n.Msg.T("workbench.workbench.installed"), by == null ? L10n.Msg.T("workbench.workbench.could_not_listed") : L10n.Msg.T("workbench.workbench.files_nintendos_hakchis_classic_cart_studios", "nintendo", by.L("nintendo"), "hakchi", by.L("hakchi"), "classic_cart_studio", by.L("classic_cart_studio"), "other", by.L("other"), "count", inv.L("files"))),
                (L10n.Msg.T("workbench.workbench.data_storage"), L10n.Msg.T("workbench.workbench.used_of_total", "used", Gb("used_bytes"), "total", Gb("total_bytes"))),
                (L10n.Msg.T("workbench.workbench.free"), L10n.Msg.T("workbench.workbench.free_of_which_reserved", "free", Gb("free_bytes"), "reserved", Gb("reserved_bytes"))),
                (L10n.Msg.T("workbench.workbench.available"), Gb("available_bytes")),
                (L10n.Msg.T("workbench.window_shared.condition"), FileSystemCondition(c.S("condition")))));
            k.Children.Add(T(L10n.Msg.T("workbench.workbench.these_file_systems_own_figures_not_size_backup"), 12.5, false, true, new Thickness(0, 4, 0, 0)));
            if (c.S("problem") != null) k.Children.Add(Note(L10n.Msg.Reason(c.S("problem")), "warn"));
            k.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), FileSystemConditionDetail(c.S("condition")), c.S("active_md5") != null ? L10n.Msg.T("workbench.workbench.startup_softwares_md5_versions_list", "kernel_recognized", (c.B("kernel_recognized")) ? "version_list" : "not_version", "active_md5", c.S("active_md5")) : null,
                L10n.Msg.T("workbench.workbench.hakchis_files_present_classic_cart_studios_files", "case", (c.B("hakchi")) ? (c.B("classic_cart_studio")) ? "present_present" : "present_not_found" : (c.B("classic_cart_studio")) ? "not_found_present" : "not_found_not_found"),
                s.L("part_bytes") > 0 ? L10n.Msg.T("workbench.workbench.data_storage_part", "size", Units.Gb(s.L("part_bytes"))) : null));
            sp.Children.Add(Card(k));
            sp.Children.Add(Note(L10n.Msg.T("workbench.workbench.session_runs_consoles_memory_nothing_installed"), "info"));
            bool canBrowse = !ended && r.S("state") == "checked" && worker != null && worker.Running && s.L("part_bytes") > 0;
            if (ended) sp.Children.Add(Note(L10n.Msg.T("workbench.workbench.console_session_ended_start_check_up_again"), "info"));
            sp.Children.Add(Buttons(canBrowse ? B(L10n.Msg.T("workbench.workbench.browse_files"), "Btn.Primary", () => OpenLiveBrowse(s.L("part_bytes"), c.S("console_tag"), c.S("kernel"), c.S("physical_model"))) : null,
                                    !ended && worker != null && worker.Running ? B(L10n.Msg.T("workbench.window_shared.restart_console"), "Btn.Ghost", () => worker?.Send(new JObj { { "cmd", "finish" } })) : null,
                                    ended ? B(L10n.Msg.T("workbench.workbench.check_up_check_again"), "Btn.Ghost", StartCheckup) : null, B(L10n.Msg.T("workbench.window_shared.done"), "Btn", () => Leave("Console Browser"))));
            Show(sp, "checkup");
        }

        // ------------------------------------------------------------------ Expert Mode and Developer Mode (one file session each)
        string filesScope; Dictionary<string, object> filesPoint; Dictionary<string, object> filesPlan;
        void ShowFilesIntro(string scope)
        {
            filesScope = scope;
            var sp = SectionHead(scope == "dev" ? L10n.Msg.T("workbench.window_shared.developer_mode") : L10n.Msg.T("workbench.workbench.expert_mode"), scope == "dev"
                ? L10n.Msg.T("workbench.workbench.change_own_software_any_file_data_storage", "console", Con)
                : L10n.Msg.T("workbench.workbench.change_own_files_add_replace_remove_game_files", "console", Con));
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.workbench.before_first_change_choose_backup_console"), 13));
            c.Children.Add(T(L10n.Msg.T("workbench.workbench.each_change_checked_before_written_read_back"), 13));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.workbench.before_change_file_console_must_still_exactly")));
            if (scope == "dev") c.Children.Add(Note(L10n.Msg.T("workbench.workbench.developer_mode_change_consoles_own_software_code"), "warn"));
            sp.Children.Add(Card(c));
            if (string.IsNullOrEmpty(opt.SimulatedConsole) || !profile.ConsoleTasks) sp.Children.Add(ConnectSteps(L10n.Msg.T("workbench.workbench.files_change_only_confirm"), "files", scope == "dev" ? "developer" : "files"));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.workbench.start_session"), "Btn.Primary", () => { var r = ConsoleReq("files"); r.Add("scope", scope); StartOp("files", scope == "dev" ? L10n.Msg.T("workbench.workbench.developer_mode_session") : L10n.Msg.T("workbench.workbench.expert_mode_session"), L10n.Msg.T("workbench.workbench.keep_usb_cable_connected"), r); }), B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", () => Go(scope == "dev" ? "Developer Mode" : "Console Browser"))));
            Show(sp, "files-intro");
        }

        void ShowFilesSession(string message = null, string kind = "info")
        {
            var sp = SectionHead(filesScope == "dev" ? L10n.Msg.T("workbench.window_shared.developer_mode") : L10n.Msg.T("workbench.workbench.expert_mode"), null);
            if (filesPoint == null)
            {
                var c = new StackPanel(); c.Children.Add(T(L10n.Msg.T("workbench.workbench.choose_restore_point"), 15, true, false, new Thickness(0, 0, 0, 6)));
                c.Children.Add(T(L10n.Msg.T("workbench.workbench.choose_backup_console_something_goes_wrong"), Ty.Text, false, true));
                var list = new ComboBox();
                foreach (var e in History.List(settings).Where(x => x.Status == BackupStatus.Verified || x.Status == BackupStatus.NeedsVerification))
                    list.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.workbench.console", "when", e.When, "console_tag", e.ConsoleTag), Tag = e.PrimaryPath });
                if (list.Items.Count > 0) list.SelectedIndex = 0;
                c.Children.Add(Field(L10n.Msg.T("workbench.window_shared.backup_console"), list));
                c.Children.Add(Buttons(B(L10n.Msg.T("workbench.workbench.use_backup"), "Btn.Primary", () => worker?.Send(new JObj { { "cmd", "restore-point" }, { "backup", (list.SelectedItem as ComboBoxItem)?.Tag as string } })),
                    B(L10n.Msg.T("workbench.window_shared.browse"), "Btn.Ghost", () => { var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.workbench.choose_backup_console_restore_point"), null, FileKinds.ConsoleBackupFilter, "console-backup"); if (chosenFile != null) worker?.Send(new JObj { { "cmd", "restore-point" }, { "backup", chosenFile } }); })));
                sp.Children.Add(Card(c));
            }
            else
            {
                sp.Children.Add(Note(filesPoint.S("banner") ?? SessionRestorePoint.NoticeText, "warn"));
                var c = new StackPanel(); c.Children.Add(T(L10n.Msg.T("workbench.workbench.change_file"), 15, true, false, new Thickness(0, 0, 0, 10)));
                var path = new TextBox(); System.Windows.Automation.AutomationProperties.SetName(path, L10n.Msg.T("workbench.workbench.file_console"));
                c.Children.Add(Field(filesScope == "dev" ? L10n.Msg.T("workbench.workbench.path_data_storage_example_hakchi_rootfs_etc") : L10n.Msg.T("workbench.workbench.path_data_storage_inside_clover_profiles_hakchi"), path, null, 760));
                c.Children.Add(Buttons(
                    B(L10n.Msg.T("workbench.workbench.add_replace_file"), "Btn", () => { var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.workbench.choose_file_put_console"), null, null, "console-file"); if (chosenFile != null) worker?.Send(new JObj { { "cmd", "files-plan" }, { "changes", new List<object> { new JObj { { "op", "put" }, { "path", path.Text.Trim() }, { "from", chosenFile } } } } }); }),
                    B(L10n.Msg.T("workbench.window_shared.remove"), "Btn.Ghost", () => worker?.Send(new JObj { { "cmd", "files-plan" }, { "changes", new List<object> { new JObj { { "op", "del" }, { "path", path.Text.Trim() } } } } })),
                    B(L10n.Msg.T("workbench.workbench.check"), "Btn.Ghost", () => worker?.Send(new JObj { { "cmd", "stat" }, { "path", path.Text.Trim() } }))));
                sp.Children.Add(Card(c));
                sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.workbench.update_restore_point"), "Btn.Ghost", () => { progress.Update(L10n.Msg.T("workbench.workbench.backing_up_console_now"), 0, 0); Show(progress.Panel, "progress"); worker?.Send(new JObj { { "cmd", "update-restore-point" } }); }),
                    filesScope == "dev" ? B(L10n.Msg.T("workbench.workbench.replace_startup_software"), "Btn.Ghost", PickKernel) : null, filesScope == "dev" ? B(L10n.Msg.T("workbench.workbench.replace_system_part"), "Btn.Ghost", PickSystem) : null));
                if (filesScope == "dev") sp.Children.Add(Note(DeveloperSystem.CodeNotice, "info"));
            }
            if (message != null) sp.Children.Add(Note(message, kind));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.workbench.end_session"), "Btn.Ghost", () => { worker?.Send(new JObj { { "cmd", "end" } }); })));
            Show(sp, "files");
        }

        void ShowFilesPlan(Dictionary<string, object> p)
        {
            filesPlan = p;
            var sp = SectionHead(L10n.Msg.T("workbench.workbench.review_changes"), L10n.Msg.T("workbench.workbench.would_change_console_nothing_been_written_yet"));
            sp.Children.Add(Note(filesPoint?.S("banner") ?? SessionRestorePoint.NoticeText, "warn"));
            var c = new StackPanel();
            c.Children.Add(ChangeTable((p.A("changes") ?? new List<object>()).OfType<Dictionary<string, object>>().Select(x => (x.S("op") == "del" ? L10n.Msg.T("workbench.window_shared.remove_2") : x.S("old") == "absent" ? L10n.Msg.T("workbench.window_shared.add") : L10n.Msg.T("workbench.window_shared.replace"), x.S("path"), x.S("op") == "put" ? Units.Gb(x.L("bytes")) : ""))));
            foreach (var n in (p.A("notes") ?? new List<object>()).OfType<string>().Where(n => !n.StartsWith(WorkbenchDeveloperRestore.Lead, StringComparison.Ordinal))) c.Children.Add(T(n, 13, false, true));
            sp.Children.Add(Card(c));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.workbench.make_these_changes"), "Btn.Primary", () => worker?.Send(new JObj { { "cmd", "files-confirm" }, { "digest", p.S("digest") }, { "nonce", p.S("nonce") } })), B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => ShowFilesSession())));
            Show(sp, "files-plan");
        }

        // ------------------------------------------------------------------ Developer Mode: WorkbenchDeveloper.cs

        /// <summary>the Workbench's own worker events (rescue and file sessions); the rest are handled with the backup and restore ones</summary>
        bool OnWorkbenchEvent(Dictionary<string, object> ev)
        {
            switch (ev.S("event"))
            {
                case "checkup": ShowCheckup(ev); return true;
                case "home-design-plan": ShowDesignPlan(ev.O("plan")); return true;
                case "addon-state": OnAddonState(ev); return true;
                case "method-plan": ShowMethodOrFirmwarePlan("method", ev.O("plan")); return true;
                case "firmware-plan": ShowMethodOrFirmwarePlan("firmware", ev.O("plan")); return true;
                case "rescue-diagnosis": ShowRescueChoice(ev); return true;
                case "rescue-plan": ShowRescuePlan(ev.O("plan")); return true;
                case "compose-plan": ShowComposePlan(ev.O("plan")); return true;
                case "sega-pictures-plan": ShowSegaPlan(ev.O("plan")); return true;
                case "files-ready": filesPoint = null; ShowFilesSession(); return true;
                case "restore-point": if (ev.B("ok")) filesPoint = new Dictionary<string, object> { { "banner", ev.S("banner") } }; ShowFilesSession(ev.B("ok") ? null : L10n.Msg.Reason(ev.S("problem")), ev.B("ok") ? "info" : "bad"); return true;
                case "stat": ShowFilesSession(L10n.Msg.T("workbench.workbench.file_state_on_console", "state", ev.S("state") == "absent" || ev.S("state") == "folder" || ev.S("state") == "link" ? ev.S("state") : "file", "path", ev.S("path"), "size", ev.S("state") == "absent" || ev.S("state") == "folder" || ev.S("state") == "link" ? "" : Units.Gb(ev.L("bytes")), "sha256", ev.S("state"))); return true;
                case "files-plan": if (ev.B("ok")) ShowFilesPlan(ev.O("plan")); else ShowFilesSession(L10n.Msg.Reason(ev.S("problem")), "bad"); return true;
                case "files-result": ShowFilesSession(ev.S("state") == "changed" ? L10n.Msg.T("workbench.workbench.changed_read_back", "of_type", string.Join(", ", (ev.A("done") ?? new List<object>()).OfType<string>())) : L10n.Msg.Reason(ev.S("problem")), ev.S("state") == "changed" ? "ok" : "bad"); return true;
            }
            return OnCommunityEvent(ev) || OnDeveloperEvent(ev);
        }
    }
}
