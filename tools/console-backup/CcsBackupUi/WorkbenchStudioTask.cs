// CCS Console Workbench: Back Up Console for Classic Cart Studio's Install on Console. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Classic Cart Studio for Windows starts the installed Workbench (or hands an open installed window the request: InstalledLaunch.cs) with
//   --task backup --task-console KEY --task-result FILE [--task-model MODEL] [--task-folder FOLDER]
// KEY is the key of the hardware ID of the console Studio checked (ConsoleNameBook.KeyOf); FILE is where this window says what happened
// (tools/companion/backup_task.py reads it); MODEL is that console's model as it said it (the window shows that console family's steps;
// it still identifies the console itself); FOLDER is the backup folder the person chose in Studio, saved here as the backup location.
// The window opens Back Up Console with a short note of who asked; the person starts the backup there as always, with this program's own
// engine, identity checks, archive format and verification. A console whose key is not KEY is refused before anything is read (the
// backup is canceled at its name step). The result file holds only the task's state and the folders the backup went to:
//   {"schema":"ccs-workbench-task/1","console_key":KEY,"state":"open"|"complete"|"complete-one-copy"|"canceled"|"failed"|"refused"|"busy"|
//    "wrong-console"|"closed","at":…,"problem":…,"primary":…,"archive":…,"two_copies":…,"same_disk":…,"copy_problem":…,"seen_tag":…}
// Every request ends with one final state, written once: the backup's result, the backup's program ending without one, the window closing,
// the person leaving Back Up Console before a backup runs for it ("canceled"; its Edit in Settings trip, its USB driver steps and its
// messages belong to it), one of Start Backup's checks refusing it ("busy" or "refused"), or a newer request from Studio taking its place
// while nothing runs for it ("canceled"). Studio may then ask again in this same window.
// Nothing here starts a backup, writes a console or decides whether Studio may change one: Studio checks the backups again itself.
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CcsBackup.Ui
{
    /// <summary>a backup Classic Cart Studio asked for: the console's key, the result file, the console's model (or null) and the chosen
    /// backup folder (or null)</summary>
    public sealed class StudioTaskRequest { public string Kind, ConsoleKey, ResultFile, Model, Folder; }

    public sealed partial class BackupWorkspace
    {
        public const string StudioTaskSchema = "ccs-workbench-task/1";
        StudioTaskRequest studioTask; bool studioTaskDone;
        bool studioSettingsTrip;   // Back Up Console's Edit in Settings while Studio's request waits: that Settings page belongs to the request
        string studioArchiveMade;   // the additional-copy folder the person agreed to make again for this request (Start Backup's question)
        /// <summary>the pages that belong to Studio's request while no backup runs for it: Back Up Console, its progress, its USB driver steps,
        /// its messages and its result; leaving them for any other page ends the request</summary>
        static readonly HashSet<string> StudioTaskPages = new HashSet<string> { "backup", "progress", "driver", "driver-setup", "msg", "result" };
        string studioWrongText;   // the wrong console's words, for the canceled backup's result page
        string StudioTaskTag => studioTask?.ConsoleKey?.Substring(0, 8);

        void StudioTaskInit()
        {
            Closed += (s, e) => { if (studioTask != null && !studioTaskDone) StudioTaskEnd("closed"); };
            if (opt.StudioTask != null) { var t = opt.StudioTask; Loaded += (s, e) => Dispatcher.BeginInvoke(new Action(() => BeginStudioTask(t))); }
        }

        /// <summary>a request from Studio (at the start, or handed to this open window): Back Up Console for that console, or "busy" when this
        /// window cannot take it now (a backup for an earlier request, another console task, or the open page's unsaved work kept by the
        /// person). An earlier request that is still open with nothing running for it ends ("canceled") and this one takes its place.</summary>
        public void BeginStudioTask(StudioTaskRequest t)
        {
            if (t == null || t.Kind != "backup" || !ConsoleNameBook.IsKey(t.ConsoleKey) || string.IsNullOrEmpty(t.ResultFile)) return;
            bool open = studioTask != null && !studioTaskDone;
            if (open && string.Equals(studioTask.ResultFile, t.ResultFile, StringComparison.OrdinalIgnoreCase)) return;   // the same request again
            if (open && worker != null && worker.Running && workerOp == "backup") { Write(t, "busy", L10n.Msg.T("workbench.studio_task.another_request_open")); return; }
            if (Busy || ConsoleLock.IsBusy()) { Write(t, "busy", L10n.Msg.T("workbench.studio_task.another_console_task")); return; }
            if (!LeaveOk()) { Write(t, "busy", L10n.Msg.T("workbench.studio_task.open_page_unsaved")); return; }
            if (open) StudioTaskEnd("canceled");   // the earlier request waited with nothing running for it: this newer one replaces it
            // the console family Studio's console said it is: that family's steps on Back Up Console (the one guarded change; nothing runs now)
            var family = string.IsNullOrEmpty(t.Model) ? null : ConsoleProfile.Supported.FirstOrDefault(p => p.PhysicalModel == t.Model);
            if (family != null && family != profile && !ApplyProfile(family, out var refused)) { Write(t, "busy", refused); return; }
            studioTask = t; studioTaskDone = false; studioSettingsTrip = false; studioArchiveMade = null;
            if (!string.IsNullOrEmpty(t.Folder) && !string.Equals(settings.PrimaryFolder ?? "", t.Folder, StringComparison.OrdinalIgnoreCase)) { settings.PrimaryFolder = t.Folder; PrefsChanged(); }
            Write(t, "open", null);
            Enter("Console Backup"); ShowBackup();
        }

        /// <summary>Show's step for Studio's request: the window goes to a page that does not belong to the request while no backup runs for
        /// it, so the request ends now ("canceled"; nothing was read) and Studio may ask again in this window</summary>
        void StudioTaskFollow(string tag)
        {
            if (studioTask == null || studioTaskDone) { studioSettingsTrip = false; return; }
            if (worker != null && worker.Running && workerOp == "backup") return;   // a backup runs for it: its result or its end decides
            if (tag == "backup") { studioSettingsTrip = false; return; }
            if (tag == "settings" && studioSettingsTrip) return;   // Edit in Settings, whose Back returns to Back Up Console
            if (tag != null && StudioTaskPages.Contains(tag)) return;
            studioSettingsTrip = false;
            StudioTaskEnd("canceled");
        }

        /// <summary>Back Up Console's Edit in Settings: the Settings page it opens belongs to Studio's open request</summary>
        void StudioTaskSettingsTrip(bool going) { studioSettingsTrip = going && studioTask != null && !studioTaskDone; }

        /// <summary>Start Backup for Studio's request: the additional-copy folder that is not there now is made again only when the person
        /// says so here (or another place is chosen in Settings); false: the backup does not start now</summary>
        bool StudioTaskArchiveOk()
        {
            if (studioTask == null || studioTaskDone) return true;
            var a = settings.ArchiveFolder;
            if (string.IsNullOrEmpty(a) || string.Equals(a, studioArchiveMade, StringComparison.OrdinalIgnoreCase)) return true;
            bool there, makeable;
            try { there = Directory.Exists(a); makeable = !there && NearestIsFolder(a); } catch (Exception) { there = false; makeable = false; }
            if (there) return true;
            var title = L10n.Msg.T("workbench.studio_task.archive_missing_title");
            var edit = L10n.Msg.T("workbench.backup_workspace.edit_settings"); var cancel = L10n.Msg.T("workbench.window_shared.cancel");
            int k = makeable
                ? Ask(title, L10n.Msg.T("workbench.studio_task.archive_missing_text", "folder", a), new[] { L10n.Msg.T("workbench.studio_task.make_folder"), edit, cancel }, 0, 2)
                : Ask(title, L10n.Msg.T("workbench.studio_task.archive_unreachable_text", "folder", a), new[] { edit, cancel }, 0, 1) + 1;
            if (k == 0) { studioArchiveMade = a; return true; }
            if (k == 1) EditBackupLocation();
            return false;
        }

        /// <summary>the folder's nearest existing parent is a folder (its drive or share is there): it can be made</summary>
        static bool NearestIsFolder(string path)
        {
            var q = Path.GetFullPath(path);
            while (true)
            {
                var up = Path.GetDirectoryName(q);
                if (string.IsNullOrEmpty(up)) return false;
                if (Directory.Exists(up)) return true;
                if (File.Exists(up)) return false;
                q = up;
            }
        }

        /// <summary>Back Up Console's note of who asked (only while Studio's request is open)</summary>
        void StudioTaskBanner(StackPanel sp)
        {
            if (studioTask == null || studioTaskDone) return;
            sp.Children.Add(Note(L10n.Msg.T("workbench.studio_task.banner", "console_tag", StudioTaskTag), "info"));
        }

        /// <summary>the backup's name step: true when the identified console is not the one Studio asked for (the backup is canceled before
        /// anything is read, and the page says why)</summary>
        bool StudioTaskWrongConsole(Dictionary<string, object> ev)
        {
            if (studioTask == null || studioTaskDone || workerOp != "backup") return false;
            var key = ev.S("console_key");
            if (string.Equals(key, studioTask.ConsoleKey, StringComparison.Ordinal)) return false;
            var expected = StudioTaskTag; var seen = ev.S("console_tag") ?? "";
            StudioTaskEnd("wrong-console", L10n.Msg.T("workbench.studio_task.wrong_console", "expected_tag", expected, "seen_tag", seen), seen);
            studioWrongText = L10n.Msg.T("workbench.studio_task.wrong_console", "expected_tag", expected, "seen_tag", seen);
            worker?.Cancel();
            if (progress != null) { Show(progress.Panel, "progress"); progress.Say(L10n.Msg.T("workbench.window_shared.canceling")); }
            return true;
        }

        /// <summary>Back Up Console's result, for Studio's request (the page shows it as always)</summary>
        void StudioTaskResult(Dictionary<string, object> r)
        {
            if (studioTask == null || studioTaskDone) return;
            var st = r.S("state"); var tag = r.S("console_tag");
            if ((st == "complete" || st == "complete-one-copy") && tag != null && tag != StudioTaskTag) { StudioTaskEnd("wrong-console", null, tag); return; }
            var state = st == "complete" || st == "complete-one-copy" || st == "canceled" || st == "busy" || st == "refused" ? st : st == "unavailable" ? "refused" : "failed";
            StudioTaskEnd(state, L10n.Msg.Reason(r.S("problem")), null, r);
        }

        /// <summary>the backup's program stopped without a result while Studio's request was open</summary>
        void StudioTaskWorkerEnded()
        {
            if (studioTask == null || studioTaskDone || workerOp != "backup") return;
            StudioTaskEnd("failed", L10n.Msg.T("workbench.backup_workspace.program_doing_backup_stopped_before_finished"));
        }

        /// <summary>the request's one final state (a request that has ended keeps the state it ended with)</summary>
        void StudioTaskEnd(string state, string problem = null, string seenTag = null, Dictionary<string, object> r = null)
        {
            var t = studioTask; if (t == null || studioTaskDone) return;
            studioTaskDone = true;
            Write(t, state, problem, seenTag, r);
        }

        /// <summary>the result file, replaced in one step; a file that cannot be written is left (Studio then says the window went without a
        /// result once it is closed)</summary>
        static void Write(StudioTaskRequest t, string state, string problem, string seenTag = null, Dictionary<string, object> r = null)
        {
            var o = new JObj { { "schema", StudioTaskSchema }, { "console_key", t.ConsoleKey }, { "state", state }, { "at", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture) } };
            if (!string.IsNullOrEmpty(problem)) o.Add("problem", problem.Length > 600 ? problem.Substring(0, 600) : problem);
            if (!string.IsNullOrEmpty(seenTag)) o.Add("seen_tag", seenTag);
            if (r != null)
            {
                if (r.S("primary") != null) o.Add("primary", r.S("primary"));
                if (r.S("archive") != null) o.Add("archive", r.S("archive"));
                o.Add("two_copies", r.B("two_copies")); o.Add("same_disk", r.B("same_disk"));
                if (r.S("copy_problem") != null) o.Add("copy_problem", L10n.Msg.Reason(r.S("copy_problem")));
            }
            try { if (Directory.Exists(Path.GetDirectoryName(t.ResultFile))) Durable.WriteAtomic(t.ResultFile, Json.Write(o)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) { }
        }
    }
}
