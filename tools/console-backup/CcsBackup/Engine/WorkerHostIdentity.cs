// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The controlled worker's early identity and Back Up Console's backup name (WorkerHost.cs has the rest of the worker).
//   {"event":"console","console_tag":…,"console_key":…,"physical_model":…,"model":…,"state_kind":…,"state_text":…}
//             sent once this session has checked the console's identity (its hardware ID, model and storage layout), before anything is
//             read from its storage (a backup, a task's backup made first, a check-up). console_tag is the short label the window shows;
//             console_key the full key of its hardware ID (ConsoleNameBook.KeyOf), for the window's friendly names only. Starting the
//             console's memory program is not an identification, and an identity that was refused is never sent.
//   {"event":"backup-name","console_tag":…,"console_key":…,"physical_model":…,"usual":…}
//             Back Up Console asked for a name ({"cmd":"backup","name":"ask",…}): once the console is identified and before anything is
//             read, the worker waits (at most ten minutes, in the same session) for {"cmd":"backup-name","name":…} (empty or missing: the
//             usual name), or "cancel" / "quit" / the window ending, which stop the backup before anything is read.
//   {"event":"result","operation":"identify","state":"identified","console_tag":…,"console_key":…,"physical_model":…,"model":…,"program":…}
//             Install on Console's first-time setup ({"cmd":"identify"}): the console in recovery mode, identified as a backup checks it
//             before reading (Support.CheckForBackup), and nothing else read; program: "backup" or "preparation", the console program found
//             running. state "unidentified" with "problem" when its identity cannot be established (nothing more happens).
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Library;
using CcsWorker.Shell;
using System;
using System.IO;
using System.Collections.Generic;

namespace CcsBackup.Engine
{
    public static partial class WorkerHost
    {
        /// <summary>the identity event for a checked identity</summary>
        public static JObj IdentityEvent(ConsoleIdentity id)
        {
            var j = new JObj
            {
                { "event", "console" }, { "console_tag", id.ShortTag }, { "console_key", ConsoleNameBook.KeyOf(id.Hwid) },
                { "physical_model", id.Model?.Id }, { "model", id.Model?.ShortName },
            };
            // what its startup software is, from this same identification (Manage Consoles keeps it as the console's last known state)
            try { var c = Support.Classify(id); if (c?.Kind != null) { j.Add("state_kind", c.Kind); j.Add("state_text", c.Text); } } catch (Exception) { }
            return j;
        }

        sealed partial class Session
        {
            /// <summary>sends this session's checked console identity to the window</summary>
            void SendIdentity(ConsoleIdentity id) { if (id != null && !string.IsNullOrEmpty(id.Hwid)) Send(IdentityEvent(id)); }

            /// <summary>Install on Console's first-time setup: which console is in recovery mode, checked as a backup checks it before its first
            /// read (its own identity, model and storage layout); nothing else is read and nothing is written. The session then waits as after
            /// a backup ("finish" restarts the console; "quit" leaves the console program running for the setup's next step).</summary>
            int IdentifyOp(RecoveryConsole con, EngineContext ctx)
            {
                Send(new JObj { { "event", "progress" }, { "phase", "identify" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_the_console") } });
                ConsoleIdentity id = null; string problem = null;
                var prep = RecoveryImages.IdOf(ImageKind.Prepare).id;
                try { id = con.Identify(); Support.CheckForBackup(id, id.Image == prep ? prep : ctx.RecoveryImageId); }
                catch (ConsoleRefusedException ex) { problem = ex.Message; }
                catch (Exception ex) when (ex is ShellException || ex is IOException) { problem = global::CcsBackup.L10n.Msg.T("workbench.worker_host_identity.identify_failed", "error", ex.Message); }
                if (problem != null)
                {
                    Send(new JObj { { "event", "result" }, { "operation", "identify" }, { "state", "unidentified" }, { "problem", problem }, { "console_tag", id?.ShortTag } });
                    AfterOperation(con); return 1;
                }
                SendIdentity(id);
                var ev = IdentityEvent(id); ev.Set("event", "result"); ev.Add("operation", "identify"); ev.Add("state", "identified"); ev.Add("program", id.Image == prep ? "preparation" : "backup");
                Send(ev);
                AfterOperation(con); return 0;
            }

            /// <summary>Back Up Console's backup name: asks the window, then waits for its answer in this same session</summary>
            BackupNameAnswer AskBackupName(ConsoleIdentity id, string usual)
            {
                var ev = IdentityEvent(id); ev.Set("event", "backup-name"); ev.Add("usual", usual);
                Send(ev);
                var c = Next(DateTime.UtcNow + RestoreEngine.ConfirmWindow, "backup-name");
                if (c == null || c.S("cmd") != "backup-name")
                    return new BackupNameAnswer { Stop = cancel || (c != null && c.S("cmd") == "quit") ? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.canceled_before_anything_was_read_nothing")
                                                                                                         : global::CcsBackup.L10n.Msg.T("workbench.worker_host_identity.backup_did_not_start_no_name") };
                var name = c.S("name");
                return new BackupNameAnswer { Name = string.IsNullOrWhiteSpace(name) || BackupNames.Clean(name).Length == 0 ? null : name };
            }
        }
    }
}
