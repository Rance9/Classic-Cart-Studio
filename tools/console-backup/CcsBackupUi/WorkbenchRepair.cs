// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Backup Repair (offline, no console and no USB driver): backup files on this PC are checked, copied, given recovery data or repaired,
// and a repair always writes a new file (the original stays exactly as it is). Open a Backup File... brings in a backup file from any
// folder on this PC for this window only: it is listed apart, with the same actions, and is never moved, copied first or added to the
// backup locations (Close This File puts it away again). It is not Console Rescue, which concerns a console that no
// longer starts and changes the console. The optional scheduled check is a per-user Windows task that the person turns on here, pointing
// at the Workbench program, settings file and report folder they choose; it checks backups offline and shows a window only when it finds a
// problem. Nothing is scheduled unless the person turns it on, and Remove Schedule takes it away again. A check of a file runs only when
// the person asks for it.
using CcsBackup.Browse;
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        /// <summary>the backups in the backup locations with what can be done to each file, then the optional scheduled check; justChecked:
        /// a file the person just checked here (its result is said at the top)</summary>
        void ShowBackupRepair(BackupListEntry justChecked = null, DateTime checkedFrom = default(DateTime))
        {
            settings = Reload();
            var sp = SectionHead(L10n.Msg.T("workbench.repair.backup_repair"), L10n.Msg.T("workbench.repair.check_copy_repair_backup_files_pc_without"));
            sp.Children.Add(T(L10n.Msg.T("workbench.repair.not_console_rescue_console_no_longer_starts"), Ty.Text, false, true, new Thickness(0, -8, 0, 12)));
            if (justChecked != null) sp.Children.Add(CheckedNote(justChecked, checkedFrom));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.open_backup_file"), "Btn", OpenFileForRepair), B(L10n.Msg.T("workbench.window_shared.backup_locations"), "Btn.Ghost", () => Go("Settings"))));
            List<BackupListEntry> list = null;
            try { list = BackupList.List(settings); }
            catch (Exception) { }
            // a backup file opened from another folder: listed apart, with the same actions; it stays where it is (in the backup locations
            // already, it is simply in the list below)
            if (repairOpened != null && list != null && list.Any(x => string.Equals(x.Path, repairOpened, StringComparison.OrdinalIgnoreCase))) repairOpened = null;
            if (repairOpened != null)
            {
                sp.Children.Add(Group(L10n.Msg.T("workbench.repair.backup_file_opened"), 0));
                sp.Children.Add(T(L10n.Msg.T("workbench.repair.stays_where_not_moved_added_backup_locations"), Ty.Text, false, true));
                var row = BackupList.Row(settings, repairOpened); var path = repairOpened;
                var acts = new List<UIElement> { File.Exists(path) ? B(L10n.Msg.T("workbench.window_shared.check_file"), "Btn.Ghost", () => CheckForRepair(path)) : null };
                if (row != null && path.EndsWith(CcsBackup.Archive.BackupFormat.Extension, StringComparison.OrdinalIgnoreCase) && (row.Status == BrowseStatus.Damaged || row.Status == BrowseStatus.Salvage) && File.Exists(path)) acts.Add(B(L10n.Msg.T("workbench.window_shared.find_saved"), "Btn.Ghost", () => FindWhatCanBeSaved(row)));
                if (row != null) acts.AddRange(RepairActionList(row));
                acts.Add(B(L10n.Msg.T("workbench.repair.close_file"), "Btn.Ghost", () => { repairOpened = null; ShowBackupRepair(); }));
                sp.Children.Add(row != null ? (UIElement)BackupEntryCard(row, acts.ToArray()) : Card(T(L10n.Msg.T("workbench.repair.file_could_not_read"), Ty.Text, false, true)));
            }
            sp.Children.Add(Group(L10n.Msg.T("workbench.window_shared.backups"), repairOpened != null ? 14 : 0));
            try { if (list == null) list = BackupList.List(settings); }
            catch (Exception ex) { sp.Children.Add(LocationsUnreadable(ex, () => ShowBackupRepair())); }
            if (list != null && list.Count == 0) sp.Children.Add(NoBackupsYet(true, () => ShowBackupRepair()));
            foreach (var e in list ?? new List<BackupListEntry>())
            {
                var x = e; var acts = new List<UIElement> { File.Exists(e.Path) ? B(L10n.Msg.T("workbench.window_shared.check_file"), "Btn.Ghost", () => CheckForRepair(x.Path)) : null }; acts.AddRange(RepairActionList(x));
                sp.Children.Add(BackupEntryCard(e, acts.ToArray()));
            }
            if (list != null && list.Count > 0) sp.Children.Add(T(VerifiedNote, Ty.Fine, false, true, new Thickness(0, 2, 0, 0)));
            sp.Children.Add(Group(L10n.Msg.T("workbench.repair.scheduled_check_optional"), 14));
            Func<bool> scheduleChanged = null;
            sp.Children.Add(ScheduleCard(f => scheduleChanged = f));
            Show(sp, "backup-repair");
            // the schedule's typed choices are not lost silently when the person opens another page
            LeaveGuard(() => scheduleChanged == null || !scheduleChanged() ? null : L10n.Msg.T("workbench.repair.scheduled_checks_choices_not_turned"),
                       L10n.Msg.T("workbench.repair.scheduled_checks_choices_not_turned_yet_leave"));
        }

        /// <summary>the repair routes offered for one backup (joined from the repair engine); null when there is none to offer</summary>
        partial void RepairActionsFor(BackupListEntry e, List<UIElement> into);
        List<UIElement> RepairActionList(BackupListEntry e) { var l = new List<UIElement>(); RepairActionsFor(e, l); return l; }

        void CheckForRepair(string path) => CheckFile(path, (row, from) => ShowBackupRepair(row, from));

        /// <summary>a backup file from another folder, opened in Backup Repair for this window (never saved, moved or added to a list)</summary>
        string repairOpened;

        /// <summary>Open a Backup File in Backup Repair: any console backup on this PC, chosen with the file picker; it is only read</summary>
        void OpenFileForRepair()
        {
            var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.repair.open_console_backup_check_repair"), null, FileKinds.ConsoleBackupFilter, "console-backup");
            if (chosenFile == null) return;
            repairOpened = chosenFile; ShowBackupRepair();
        }

        // ------------------------------------------------------------------ the optional scheduled check
        /// <summary>changed: given a test of whether the person has changed the schedule's choices without turning it on</summary>
        UIElement ScheduleCard(Action<Func<bool>> changed)
        {
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.repair.windows_run_ccs_console_workbench_schedule_check"), 13, false, true, new Thickness(0, 0, 0, 14)));
            ScheduleState st; try { st = ScheduledCheck.Query(new SchtasksScheduler()); } catch (Exception ex) { st = new ScheduleState { Problem = L10n.Msg.T("workbench.repair.windows_task_list_could_not_read", "error", ex.Message) }; }
            if (st.Registered)
            {
                c.Children.Add(T(L10n.Msg.T("workbench.repair.windows_checks_backups_user"), 13.5, true));
                c.Children.Add(KeyValues((L10n.Msg.T("workbench.repair.runs"), st.Trigger ?? L10n.Msg.T("workbench.window_shared.not_known")), (L10n.Msg.T("workbench.repair.next"), st.NextRun ?? L10n.Msg.T("workbench.window_shared.not_known")), (L10n.Msg.T("workbench.repair.last"), st.LastRun ?? L10n.Msg.T("workbench.repair.never"))));
                if (st.Problem != null) c.Children.Add(Note(st.Problem, "warn"));
                c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.repair.windows_task_user_only", "task_name", ScheduledCheck.TaskName), L10n.Msg.T("workbench.repair.program_starts", "exe_case", (st.Exe != null) ? "value" : "not_known", "exe", (st.Exe != null) ? (object)(st.Exe) : ""), st.LastResult != null ? L10n.Msg.T("workbench.repair.last_result_code", "last_result", st.LastResult) : null));
                c.Children.Add(Buttons(B(L10n.Msg.T("workbench.repair.remove_schedule"), "Btn", () =>
                {
                    var why = ScheduledCheck.Remove(new SchtasksScheduler()); if (why != null) Tell(L10n.Msg.T("workbench.repair.schedule_not_removed"), why); ShowBackupRepair();
                })));
                return Card(c);
            }
            c.Children.Add(T(L10n.Msg.T("workbench.repair.currently_off"), 13.5, true));
            if (st.Problem != null) c.Children.Add(Note(st.Problem, "warn"));
            if (settings.InMemory || string.IsNullOrEmpty(settings.Path))
            {
                c.Children.Add(Note(L10n.Msg.T("workbench.repair.turn_first_save_workbench_settings_file_settings"), "info"));
                c.Children.Add(Buttons(B(L10n.Msg.T("workbench.repair.settings"), "Btn.Ghost", () => Go("Settings"))));
                return Card(c);
            }
            var self = Process.GetCurrentProcess().MainModule.FileName;
            var exe = new TextBox { Text = opt.Portable ? self : "" }; System.Windows.Automation.AutomationProperties.SetName(exe, L10n.Msg.T("workbench.repair.workbench_program"));
            var report = new TextBox { Text = Path.Combine(settings.PrimaryFolder, "Check reports") }; System.Windows.Automation.AutomationProperties.SetName(report, L10n.Msg.T("workbench.repair.report_folder"));
            var freq = new ComboBox { MinWidth = 120 }; freq.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.repair.weekly"), Tag = "weekly", IsSelected = true }); freq.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.repair.daily"), Tag = "daily" });
            var day = new ComboBox { MinWidth = 140 }; foreach (DayOfWeek d in Enum.GetValues(typeof(DayOfWeek))) day.Items.Add(new ComboBoxItem { Content = d.ToString(), Tag = d, IsSelected = d == DayOfWeek.Sunday });
            var hour = new ComboBox { MinWidth = 110 }; for (int h = 0; h < 24; h++) hour.Items.Add(new ComboBoxItem { Content = new DateTime(2000, 1, 1, h, 0, 0).ToString("h tt", En), Tag = h, IsSelected = h == 12 });
            System.Windows.Automation.AutomationProperties.SetName(freq, L10n.Msg.T("workbench.repair.how_often")); System.Windows.Automation.AutomationProperties.SetName(day, L10n.Msg.T("workbench.repair.day")); System.Windows.Automation.AutomationProperties.SetName(hour, L10n.Msg.T("workbench.repair.time"));
            string exe0 = exe.Text, report0 = report.Text;
            changed(() => exe.Text != exe0 || report.Text != report0 || freq.SelectedIndex != 0 || day.SelectedIndex != (int)DayOfWeek.Sunday || hour.SelectedIndex != 12);
            c.Children.Add(Field(L10n.Msg.T("workbench.repair.workbench_program_keep_where_schedule_starts"), exe, B(L10n.Msg.T("workbench.window_shared.choose"), "Btn.Ghost", () => { var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.repair.choose_ccs_console_workbench_exe"), null, L10n.Msg.T("workbench.repair.ccs_console_workbench_exe") + "|*.exe", "workbench-program"); if (chosenFile != null) exe.Text = chosenFile; })));
            c.Children.Add(Field(L10n.Msg.T("workbench.repair.report_folder"), report));
            c.Children.Add(FieldRow((L10n.Msg.T("workbench.repair.how_often"), freq, 150), (L10n.Msg.T("workbench.repair.day_weekly"), day, 170), (L10n.Msg.T("workbench.repair.time"), hour, 130)));
            c.Children.Add(T(L10n.Msg.T("workbench.repair.settings_file_reads"), Ty.Small, false, true, new Thickness(0, 0, 0, 2))); c.Children.Add(PathText(settings.Path, 12));
            c.Children.Add(Buttons(B(L10n.Msg.T("workbench.repair.turn_schedule"), "Btn.Primary", () =>
            {
                var spec = new ScheduleSpec { Exe = exe.Text.Trim(), SettingsFile = settings.Path, ReportFolder = report.Text.Trim(), Frequency = (string)((ComboBoxItem)freq.SelectedItem).Tag, Day = (DayOfWeek)((ComboBoxItem)day.SelectedItem).Tag, Hour = (int)((ComboBoxItem)hour.SelectedItem).Tag };
                var why = spec.Problem();
                if (why == null && !File.Exists(spec.Exe)) why = L10n.Msg.T("workbench.repair.workbench_program_not_found_path");
                if (why == null && Ask(L10n.Msg.T("workbench.repair.turn_scheduled_check"), L10n.Msg.T("workbench.repair.windows_run_every_day_user_check_backups_offline", "daily", (spec.Frequency == "daily") ? "every_day" : "every", "file_name", Path.GetFileName(spec.Exe), "day", !(spec.Frequency == "daily") ? (object)(spec.Day) : "", "date_time", new DateTime(2000, 1, 1, spec.Hour, spec.Minute, 0).ToString("h:mm tt", En)),
                                       new[] { L10n.Msg.T("workbench.repair.turn"), L10n.Msg.T("workbench.window_shared.cancel") }, 0, 1) != 0) return;
                if (why == null) why = ScheduledCheck.Register(new SchtasksScheduler(), spec, Environment.UserDomainName + "\\" + Environment.UserName, Path.GetDirectoryName(settings.Path));
                if (why != null) Tell(L10n.Msg.T("workbench.repair.schedule_not_turned"), why);
                ShowBackupRepair();
            })));
            return Card(c);
        }
    }
}
