// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The controlled worker's Manage Consoles requests (WorkerHost.cs has the rest of the worker): the consoles this PC has identified, as the
// shared console names list them (Library/ConsoleNames.cs), with what each one last reported and a summary of its backups from the backup
// library's own records. No console takes part and the console lock is not taken: nothing is scanned, read from a console or verified.
//   {"cmd":"consoles"}
//             {"event":"result","operation":"consoles","state":"listed","consoles":[{"key","tag","model","model_name","number","name","custom",
//             "display","usual","first_seen","last_seen","last_state","backups":{"count","latest_utc","latest_status","latest_file"}}…]}
//             (most recently seen first; backups: the library's backups of that console, simulated ones never counted; latest_status is what
//             the library's record says, never a new check)
//   {"cmd":"console-rename","key":…,"name":…}   the person's name for a listed console (empty: its usual name); state "renamed"
//   {"cmd":"console-forget","key":…}   the console taken off this PC's list (Forget Console); state "forgotten". Its backups, the console
//             and every backup's admission are not affected, and its number is never given again
//   any of them: state "refused" with "problem" (a console this PC does not list, a name that cannot be kept) or "failed" (the settings
//             could not be read or saved; nothing was changed then)
using CcsBackup.Device;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CcsBackup.Engine
{
    public static partial class WorkerHost
    {
        sealed partial class Session
        {
            static bool IsConsolesCmd(string cmd) => cmd == "consoles" || cmd == "console-rename" || cmd == "console-forget";

            int ConsolesOp(Dictionary<string, object> req)
            {
                var cmd = req.S("cmd");
                JObj Result(string state) => new JObj { { "event", "result" }, { "operation", cmd }, { "state", state } };
                Settings settings;
                try { settings = loadSettings(); }
                catch (Exception ex) { var r = Result("failed"); r.Add("problem", ex.Message); Send(r); return 1; }
                if (cmd == "consoles")
                {
                    var r = Result("listed"); r.Add("consoles", ConsoleList(settings.ConsoleNames, History.List(settings), History.Peek)); Send(r);
                    return 0;
                }
                var key = req.S("key");
                var e = ConsoleNameBook.IsKey(key) ? settings.ConsoleNames.Find(key) : null;
                if (e == null) { var r = Result("refused"); r.Add("problem", global::CcsBackup.L10n.Msg.T("workbench.worker_host_consoles.not_listed")); Send(r); return 1; }
                if (cmd == "console-rename")
                {
                    var clean = ConsoleNameBook.CleanName(req.S("name"));
                    var why = clean.Length > 0 ? ConsoleNameBook.NameProblem(clean) : null;
                    if (why != null) { var r = Result("refused"); r.Add("problem", why); Send(r); return 1; }
                    if ((e.Name ?? "") != clean) settings.ConsoleNames.Rename(key, clean);
                }
                else settings.ConsoleNames.Forget(key);
                try { settings.Save(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                {
                    var r = Result("failed"); r.Add("problem", global::CcsBackup.L10n.Msg.T("workbench.worker_host_consoles.not_saved", "error", ex.Message)); Send(r); return 1;
                }
                var done = Result(cmd == "console-rename" ? "renamed" : "forgotten");
                var now = settings.ConsoleNames.Find(key);
                if (cmd == "console-rename" && now != null) done.Add("console", ConsoleJson(now, null));
                Send(done);
                return 0;
            }
        }

        /// <summary>one listed console: its names, when it was seen, what it last reported, and its backups' summary (null: not counted)</summary>
        public static JObj ConsoleJson(ConsoleNameBook.Entry e, JObj backups)
        {
            var model = ConsoleModels.ById(e.Model);
            var usual = (model?.ShortName ?? global::CcsBackup.L10n.Msg.T("workbench.console_names.console")) + " (" + e.Number.ToString(CultureInfo.InvariantCulture) + ")";
            var j = new JObj { { "key", e.Key }, { "tag", e.Key.Substring(0, 8) }, { "model", e.Model }, { "model_name", model?.Name ?? e.ModelShort }, { "short", e.ModelShort },
                               { "number", (long)e.Number }, { "name", e.Name ?? "" }, { "custom", e.Custom }, { "display", e.Custom ? e.Name + " (" + e.ModelShort + ")" : usual }, { "usual", usual },
                               { "first_seen", e.FirstSeen }, { "last_seen", e.LastSeen } };
            if (e.LastState != null) { var st = new JObj(); foreach (var kv in e.LastState) st.Add(kv.Key, kv.Value); j.Add("last_state", st); }
            if (backups != null) j.Add("backups", backups);
            return j;
        }

        /// <summary>the listed consoles, most recently seen first, each with its backups' summary from the library's own list (no backup is
        /// opened beyond its small manifest, none is verified)</summary>
        public static List<object> ConsoleList(ConsoleNameBook book, IEnumerable<HistoryEntry> entries, Func<string, Dictionary<string, object>> peek)
        {
            var all = entries.Where(x => !x.Simulated && (x.PrimaryPath != null || x.ArchivePath != null)).ToList();
            var keyOf = new Dictionary<HistoryEntry, string>();
            foreach (var x in all)
            {
                string k = null;
                try { var p = x.PrimaryPath ?? x.ArchivePath; k = ConsoleNameBook.KeyOf(peek(p)?.O("console")?.S("hwid")); } catch (Exception) { }
                keyOf[x] = k;
            }
            var list = new List<object>();
            foreach (var e in book.Entries.OrderByDescending(x => x.LastSeen ?? x.FirstSeen ?? "", StringComparer.Ordinal).ThenBy(x => x.Number))
            {
                var mine = all.Where(x => keyOf[x] == e.Key || keyOf[x] == null && x.ConsoleTag == e.Key.Substring(0, 8)).OrderByDescending(x => x.CreatedUtc ?? DateTime.MinValue).ToList();
                var b = new JObj { { "count", (long)mine.Count } };
                if (mine.Count > 0)
                {
                    var n = mine[0];
                    b.Add("latest_utc", n.CreatedUtc?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
                    b.Add("latest_status", n.StatusText);
                    b.Add("latest_file", Path.GetFileName(n.PrimaryPath ?? n.ArchivePath));
                }
                list.Add(ConsoleJson(e, b));
            }
            return list;
        }
    }
}
