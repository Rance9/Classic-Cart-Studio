// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The controlled worker's setup-backups request (WorkerHost.cs has the rest of the worker): Classic Cart Studio's Set Up This Console offers to
// go on with a console's first backup already made (on this PC, by this app or the Workbench) instead of making it again. No console takes
// part and the console lock is not taken: only the backup library is listed, as the Workbench's own history lists it (History.List: records,
// file sizes and times, each backup's small manifest). Nothing is verified here: whether a backup lets Prepare Console go on is decided by
// the preparation's own backup prerequisite (Admission.Admit), on the console it then identifies, every time.
//   {"cmd":"setup-backups"}
//             {"event":"result","operation":"setup-backups","state":"listed","backups":[{"id","key","tag","model","name","created_utc",
//             "two_copies","simulated"}…]}: complete backups that can return the console to its earlier software (recovery_baseline), whose
//             file is still the one the record describes, newest first, one per console
using CcsBackup.Device;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CcsBackup.Engine
{
    public static partial class WorkerHost
    {
        sealed partial class Session
        {
            static bool IsSetupCmd(string cmd) => cmd == "setup-backups";

            int SetupBackupsOp()
            {
                Settings settings;
                try { settings = loadSettings(); }
                catch (Exception ex) { Send(new JObj { { "event", "result" }, { "operation", "setup-backups" }, { "state", "failed" }, { "problem", ex.Message } }); return 1; }
                Send(new JObj { { "event", "result" }, { "operation", "setup-backups" }, { "state", "listed" }, { "backups", SetupList(settings, History.List(settings), History.Peek) } });
                return 0;
            }
        }

        /// <summary>the first backups Set Up This Console can go on with, from the library's own list (newest first): complete, the file still
        /// the one its record describes, able to return the console to its earlier software, one per console (its newest)</summary>
        internal static List<object> SetupList(Settings settings, IEnumerable<HistoryEntry> entries, Func<string, Dictionary<string, object>> peek)
        {
            var list = new List<object>(); var seen = new HashSet<string>();
            foreach (var e in entries)
            {
                var state = e.RecordData?.S("state");
                if (!e.RecoveryBaseline || e.Status != BackupStatus.Verified || state != "complete" && state != "complete-one-copy") continue;
                var m = peek(e.PrimaryPath); var con = m?.O("console");
                var key = ConsoleNameBook.KeyOf(con?.S("hwid")); var model = ConsoleModels.OfManifest(m);
                if (key == null || model == null || !seen.Add(key)) continue;
                list.Add(new JObj { { "id", e.Id }, { "key", key }, { "tag", key.Substring(0, 8) }, { "model", model.Id }, { "name", settings.ConsoleNames.Find(key)?.Display ?? model.ShortName },
                                    { "created_utc", e.CreatedUtc?.ToString("o", CultureInfo.InvariantCulture) }, { "two_copies", e.TwoCopies }, { "simulated", e.Simulated } });
            }
            return list;
        }
    }
}
