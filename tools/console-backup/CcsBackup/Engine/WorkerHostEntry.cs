// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Back Up Console's automatic start ({"cmd":"backup","entry":"auto",…}; WorkerHost.cs has the rest of the worker).
// A console prepared with hakchi that answers in its normal mode (on its menu, over the USB network link Classic Cart Studio uses) is
// sent the same read-only backup program the manual start loads through the console's boot ROM, by hakchi's own memory boot: Classic
// Cart Studio's console worker (ccs-console-worker.exe, installed beside this program; its "backup-entry" command, ConsoleOps.EntryRun)
// checks the console, pauses its menu (ending the console's automatic demo, never a game), copies the program into the console's memory
// with the pinned Hakchi2 CE 3.9.3 helper and loader (RecoveryImages.EntryTools; Hakchi2 CE's own online memory boot) and runs the
// helper's memboot, which restarts the console into it. Nothing is written to the console's storage to get there. This
// session then waits for the program's own USB link (RecoverySessions.OpenHandoff: its id checked) and makes the backup exactly as after
// the manual start, on the console the check identified (or the one the request names: any other is refused before anything is read).
// What cannot start this way says so and changes nothing (state "entry-manual": the manual start's steps follow; "entry-refused": a
// game or another program on the TV, or a menu that did not come; "wrong-console"); a restart that began and did not reach the program
// in time is "handoff-failed" (turning the console off, then the manual start, is safe: nothing on its storage was changed).
//   events    {"event":"progress","phase":"entry","stage":…,"text":…} for each step; then the backup's own events
//   results   {"event":"result","operation":"backup","state":"entry-manual"|"entry-refused"|"handoff-failed","reason"|"why":…,"problem":…,
//             "menu":… (the console's menu started again after a pause, when this request paused it), "stage" (the step the start reached),
//             "details" (Technical Details: what each step found, as lines; no game names, command lines, console identities or paths)}
// What each attempt that reached the console found is also kept in the backup folder's private records (auto-start-<id>.json), and the
// restart's outcome is added there once the backup program answers or does not (WorkerHost.cs).
using CcsBackup.Device;
using CcsBackup.Library;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CcsBackup.Engine
{
    /// <summary>one connection to the console transport worker's protocol (version 1: a request per line, its progress events, then one
    /// result or error), over the worker's standard input and output</summary>
    public sealed class EntryLink : IDisposable
    {
        readonly Stream toWorker; readonly Action dispose;
        readonly BlockingCollection<Dictionary<string, object>> lines = new BlockingCollection<Dictionary<string, object>>();
        int next;
        public EntryLink(Stream toWorker, Stream fromWorker, Action dispose)
        {
            this.toWorker = toWorker; this.dispose = dispose;
            new Thread(() =>
            {
                try
                {
                    var r = new StreamReader(fromWorker, new UTF8Encoding(false)); string l;
                    while ((l = r.ReadLine()) != null)
                    {
                        if (l.Length > 4 * 1000 * 1000) continue;
                        try { var d = Json.Parse(l); if (d != null) lines.Add(d); } catch { }
                    }
                }
                catch { }
                try { lines.Add(null); } catch { }
            }) { IsBackground = true, Name = "console worker answers" }.Start();
        }

        public sealed class Failed : Exception { public readonly string Code; public Failed(string code, string text) : base(text) { Code = code; } }

        /// <summary>one request: its result, or Failed (the worker's error code and text; "worker-ended" when it ended, "timeout" when it
        /// did not answer in timeoutMs). progress: each progress event of this request. stop: when it turns true the worker is asked once to
        /// cancel the request (it does so where it may; its answer to the request still ends this call)</summary>
        public Dictionary<string, object> Call(string cmd, JObj args, Action<Dictionary<string, object>> progress, int timeoutMs, Func<bool> stop = null)
        {
            var id = ++next;
            Write(new JObj { { "v", 1 }, { "id", id }, { "cmd", cmd }, { "args", args ?? new JObj() } });
            var until = DateTime.UtcNow.AddMilliseconds(timeoutMs); bool asked = false;
            while (true)
            {
                var left = (int)Math.Max(0, (until - DateTime.UtcNow).TotalMilliseconds);
                if (stop != null && !asked && stop()) { asked = true; try { Write(new JObj { { "v", 1 }, { "id", ++next }, { "cmd", "cancel" } }); } catch (Failed) { } }
                if (!lines.TryTake(out var d, stop != null && !asked ? Math.Min(left, 200) : left))
                {
                    if (DateTime.UtcNow < until) continue;
                    throw new Failed("timeout", cmd);
                }
                if (d == null) { try { lines.Add(null); } catch { } throw new Failed("worker-ended", cmd); }
                if (!(d.TryGetValue("id", out var did) && did is int di && di == id)) continue;
                var ev = d.S("event");
                if (ev == "progress") { progress?.Invoke(d); continue; }
                if (ev == "result") return d.O("result") ?? new Dictionary<string, object>();
                if (ev == "error") throw new Failed(d.S("code") ?? "error", d.S("text") ?? "");
            }
        }

        void Write(JObj req)
        {
            var b = new UTF8Encoding(false).GetBytes(Json.Write(req).Replace("\n", " ").Trim() + "\n");
            try { toWorker.Write(b, 0, b.Length); toWorker.Flush(); } catch (Exception ex) { throw new Failed("worker-ended", ex.Message); }
        }

        public void Dispose() { try { toWorker.Dispose(); } catch { } dispose?.Invoke(); }

        /// <summary>Classic Cart Studio's console worker of the installation this program belongs to: &lt;installation&gt;\workbench\this program,
        /// &lt;installation&gt;\ClassicCartStudio.exe and &lt;installation&gt;\_internal\console-worker\ccs-console-worker.exe; null otherwise</summary>
        public static string InstalledWorker(string self)
        {
            try
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(self));
                if (!string.Equals(Path.GetFileName(dir), "workbench", StringComparison.OrdinalIgnoreCase)) return null;
                var app = Path.GetDirectoryName(dir);
                var exe = Path.Combine(app, "_internal", "console-worker", "ccs-console-worker.exe");
                return File.Exists(Path.Combine(app, "ClassicCartStudio.exe")) && File.Exists(exe) ? exe : null;
            }
            catch { return null; }
        }

        /// <summary>the console worker started with no window, its protocol on its standard input and output</summary>
        public static EntryLink Start(string exe)
        {
            var p = new Process { StartInfo = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe) } };
            p.Start();
            p.ErrorDataReceived += (s, e) => { }; p.BeginErrorReadLine();
            return new EntryLink(p.StandardInput.BaseStream, p.StandardOutput.BaseStream, () =>
            {
                try { if (!p.WaitForExit(5000)) p.Kill(); } catch { }
                try { p.Dispose(); } catch { }
            });
        }
    }

    public static partial class WorkerHost
    {
        /// <summary>tests only: the console worker's connection (an in-process worker on a stand-in console) instead of the installed one</summary>
        internal static Func<EntryLink> EntryLinkFactory;
        /// <summary>this worker's own file (the installed Workbench in Classic Cart Studio's installation); set by Run</summary>
        static string selfExe;
        static bool installed;

        public const string EntryOwner = "backup-entry";
        public const int EntryConnectMs = 30000, EntryCheckMs = 30000, EntryStartMs = 300000;

        sealed partial class Session
        {
            /// <summary>the outcome of an automatic start: a result already sent (Done, with the exit code), or the console on its way into the
            /// backup program (Key, Model: the console the check identified)</summary>
            sealed class EntryOutcome { public bool Done; public int Code; public string Key, Model; }

            void EntryStage(string stage, Dictionary<string, object> facts = null)
            {
                string text;
                switch (stage)
                {
                    case "connect": text = global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.connecting"); break;
                    case "check": text = global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.checking"); break;
                    case "menu-wait":
                        text = global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.menu_wait", "state", facts.S("state") == "program" ? "program" : "starting", "seconds", (long)Math.Round(Convert.ToDouble(facts != null && facts.TryGetValue("elapsed", out var e) ? e : 0)));
                        break;
                    case "demo-end": text = global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.demo_end"); break;
                    case "stage": text = global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.staging"); break;
                    case "go": text = global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.restarting"); break;
                    case "begin": text = global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.pausing"); break;
                    default: return;
                }
                Send(new JObj { { "event", "progress" }, { "phase", "entry" }, { "stage", stage }, { "text", text }, { "done", 0 }, { "total", 0 } });
            }

            int EntryResult(string state, string reason, string problem, Dictionary<string, object> menu = null, string stage = null, List<string> details = null)
            {
                var ev = new JObj { { "event", "result" }, { "operation", "backup" }, { "state", state } };
                ev.Add(state == "entry-refused" ? "why" : "reason", reason);
                ev.Add("problem", problem);
                if (menu != null) ev.Add("menu", menu);
                if (stage != null) ev.Add("stage", stage);
                if (details != null && details.Count > 0) ev.Add("details", details.Cast<object>().ToList());
                Send(ev);
                return state == "entry-manual" || state == "canceled" ? 0 : 4;
            }

            /// <summary>the automatic start's private record (auto-start-ID.json in the backup folder's records): what each step found, then
            /// the restart's outcome (WorkerHost.cs); null when the attempt did not reach the console or the backup folder is not there</summary>
            Record entryRecord;

            void EntryNote(string state, JObj fields)
            {
                try
                {
                    if (entryRecord == null)
                    {
                        // only beside a backup folder that is there (a note never makes the folder)
                        var st = loadSettings(); if (st == null || string.IsNullOrEmpty(st.PrimaryFolder) || !Directory.Exists(st.PrimaryFolder)) return;
                        var folder = st.RecordsFolder;
                        entryRecord = Record.Start(folder, Hex16().Substring(0, 12), "auto-start", new JObj { { "operation", "backup-entry" }, { "tool", toolName }, { "tool_version", toolVersion } });
                    }
                    foreach (var kv in fields) entryRecord.Set(kv.Key, kv.Value);
                    entryRecord.State(state);
                }
                catch (Exception) { }   // the record is kept where it can be; the start itself never depends on it
            }

            /// <summary>the restart's outcome added to the automatic start's record: the backup program answered on its own link, or not in time</summary>
            void EntryRestart(bool answered, string problem)
            {
                if (entryRecord == null) return;
                try { entryRecord.Set("restart", new JObj { { "answered", answered }, { "waited_limit_seconds", RecoverySessions.HandoffWaitMs / 1000 } }); entryRecord.State(answered ? "started" : "handoff-failed", problem); }
                catch (Exception) { }
            }

            /// <summary>the console's checks, read only ("check": EntryFacts): every one that is not met, or all met with the free memory</summary>
            static string EntryChecks(Dictionary<string, object> f)
            {
                if (f == null) return null;
                bool Is(string k, bool want) => f.TryGetValue(k, out var v) && v is bool b && b == want;
                var unmet = new List<string>();
                if (!Is("atags", true)) unmet.Add("/proc/atags");
                if (!Is("sntool", true)) unmet.Add("sntool");
                if (!Is("functions", true)) unmet.Add("/etc/preinit");
                if (!Is("usb_device", true)) unmet.Add("usb device mode");
                if (!Is("kexec_loaded", false)) unmet.Add("kexec_loaded 0");
                if (!Is("tmp_ram", true)) unmet.Add("/tmp tmpfs");
                var free = f.L("tmp_free_bytes", 0);
                if (free < 16L * 1000 * 1000) unmet.Add("/tmp free");
                double mb = Math.Round(free / 1e6, 1);
                return unmet.Count == 0 ? global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.tech_checks", "all", "met", "free", mb, "list", "")
                                        : global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.tech_checks", "all", "unmet", "free", mb, "list", string.Join(", ", unmet));
            }

            /// <summary>Technical Details: the step reached, the console's checks, each staged file's size and checksum read back on the
            /// console, the loader's start, the memory boot's exit code and its own last lines (without its command line), the menu after the
            /// pause, the staged files removed, and the problem's own words</summary>
            static List<string> EntryDetails(string step, Dictionary<string, object> facts, Dictionary<string, object> entry, string problem)
            {
                string T(string key, params object[] a) => global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry." + key, a);
                var o = new List<string>();
                if (step != null) o.Add(T("tech_step", "step", step));
                var c = EntryChecks(facts); if (c != null) o.Add(c);
                foreach (var s in entry?.A("staged")?.OfType<Dictionary<string, object>>() ?? Enumerable.Empty<Dictionary<string, object>>())
                {
                    long bytes = s.L("bytes"), exp = s.L("expected", 0);
                    o.Add(T("tech_copy", "check", bytes < 0 ? "unread" : s.B("sha256_ok") ? "ok" : "bad", "file", s.S("file") ?? "", "bytes", bytes < 0 ? 0 : bytes, "expected", exp, "code", s.L("exit", 0)));
                }
                var ld = entry?.O("loader");
                if (ld != null) o.Add(T("tech_loader", "code", ld.L("exit", -1), "version", ld.S("version") ?? ""));
                if (entry != null && entry.TryGetValue("helper_exit", out var he) && he != null) o.Add(T("tech_helper", "code", entry.L("helper_exit")));
                foreach (var l in entry?.A("helper_log")?.OfType<string>() ?? Enumerable.Empty<string>()) o.Add(T("tech_message", "text", l));
                if (entry != null && entry.ContainsKey("menu"))
                {
                    var m = entry.O("menu");
                    o.Add(T("tech_menu", "menu", m == null ? "none" : m.B("restarted") ? "restarted" : m.B("already") ? "already" : "failed", "why", m?.S("why") ?? ""));
                }
                if (entry != null && entry.B("removed")) o.Add(T("tech_removed"));
                if (!string.IsNullOrEmpty(problem)) o.Add(T("tech_problem", "text", problem));
                return o;
            }

            /// <summary>the automatic start, before this session takes the console lock (the console worker holds it while it runs)</summary>
            EntryOutcome AutoEntry(string expectKey, string expectModel, bool simulated)
            {
                // what the attempt found so far (Technical Details and the private record)
                string failedAt = null, step = null, problem = null; Dictionary<string, object> facts = null, found = null;
                string Text(string reason)
                {
                    switch (reason)
                    {
                        case "portable": return global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.manual_portable");
                        case "no-worker": return global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.manual_no_worker");
                        case "not-reachable": return global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.manual_not_reachable");
                        case "not-prepared": return global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.manual_not_prepared");
                        case "not-ready": return global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.manual_not_ready");
                        case "failed": return global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.manual_failed");
                        case "failed-stage": return global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.manual_failed_at", "stage", failedAt);
                        default: return global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.manual_connection");
                    }
                }
                EntryOutcome Manual(string reason, Dictionary<string, object> menu = null)
                {
                    var text = Text(failedAt != null && reason == "failed" ? "failed-stage" : reason);
                    var details = reason == "portable" || reason == "no-worker" && facts == null ? null : EntryDetails(step, facts, found, problem);
                    if (step != null) EntryNote("manual", new JObj { { "reason", reason }, { "stage", step }, { "facts", facts }, { "entry", found }, { "problem", problem }, { "shown", text } });
                    return new EntryOutcome { Done = true, Code = EntryResult("entry-manual", reason, text, menu, step, details) };
                }
                EntryOutcome Refused(string why, Dictionary<string, object> menu = null)
                {
                    if (step != null) EntryNote("refused", new JObj { { "reason", why }, { "stage", step }, { "facts", facts }, { "entry", found }, { "problem", problem } });
                    return new EntryOutcome { Done = true, Code = EntryResult("entry-refused", why, global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.refused", "why", why), menu, step, step == null ? null : EntryDetails(step, facts, found, problem)) };
                }
                var factory = EntryLinkFactory;
                string exe = null;
                if (factory == null)
                {
                    if (simulated || !installed) return Manual("portable");
                    exe = EntryLink.InstalledWorker(selfExe);
                    if (exe == null) return Manual("no-worker");
                }
                byte[] image, helper, loader; string sha;
                try { (image, sha) = RecoveryImages.ImageFile(ImageKind.Backup); (helper, loader) = RecoveryImages.EntryTools(); }
                catch (Exception) { return Manual("no-worker"); }
                bool wentGo = false;
                EntryLink link = null;
                try
                {
                    try { link = factory != null ? factory() : EntryLink.Start(exe); }
                    catch (Exception) { return Manual("no-worker"); }
                    var caps = link.Call("capabilities", null, null, EntryCheckMs);
                    var features = caps.A("features")?.OfType<string>().ToList() ?? new List<string>();
                    if (!features.Contains("backup-entry") || !features.Contains("demo-pause") || !features.Contains("entry-tools")) return Manual("no-worker");
                    if (cancel) return new EntryOutcome { Done = true, Code = EntryResult("canceled", null, global::CcsBackup.L10n.Msg.T("workbench.worker_host.canceled_before_the_console_answered_nothing")) };
                    EntryStage("connect");
                    try { link.Call("connect", new JObj { { "transport", "ssh" } }, null, EntryConnectMs); }
                    catch (EntryLink.Failed ex) when (ex.Code == "busy") { Send(new JObj { { "event", "result" }, { "state", "busy" }, { "problem", ex.Message } }); return new EntryOutcome { Done = true, Code = 3 }; }
                    catch (EntryLink.Failed) { return Manual("not-reachable"); }
                    EntryStage("check"); step = "check";
                    var chk = link.Call("backup-entry", new JObj { { "step", "check" }, { "expect_console", expectKey }, { "expect_model", expectModel } }, null, EntryCheckMs);
                    facts = chk.O("facts");
                    if (chk.S("state") == "wrong-console")
                    {
                        step = null;   // another console: nothing of it is kept
                        Send(new JObj { { "event", "result" }, { "operation", "backup" }, { "state", "wrong-console" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.wrong_console") } });
                        return new EntryOutcome { Done = true, Code = 4 };
                    }
                    if (chk.S("state") != "ready") return Manual(chk.O("facts") == null ? "not-prepared" : "not-ready");
                    var key = chk.S("console_key"); var model = chk.S("model");
                    if (!ConsoleNameBook.IsKey(key) || ConsoleModels.ById(model) == null) return Manual("not-prepared");
                    // the pinned helper and loader, then the image, into the console worker's memory (the worker checks each whole)
                    foreach (var (file, bytes, fsha) in new[] { ("helper", helper, RecoveryImages.EntryHelperSha256), ("loader", loader, RecoveryImages.EntryLoaderSha256), ("image", image, sha) })
                        for (int off = 0; off < bytes.Length; off += WorkerPiece)
                        {
                            var n = Math.Min(WorkerPiece, bytes.Length - off); var piece = new byte[n]; Array.Copy(bytes, off, piece, 0, n);
                            link.Call("backup-entry", new JObj { { "step", "image" }, { "file", file }, { "offset", (long)off }, { "total", (long)bytes.Length }, { "sha256", fsha }, { "data", Convert.ToBase64String(piece) } }, null, EntryCheckMs);
                        }
                    if (cancel) return new EntryOutcome { Done = true, Code = EntryResult("canceled", null, global::CcsBackup.L10n.Msg.T("workbench.worker_host.canceled_before_the_console_answered_nothing")) };
                    var fence = Hex16();
                    Dictionary<string, object> r;
                    try
                    {
                        r = link.Call("backup-entry", new JObj { { "step", "start" }, { "owner", EntryOwner }, { "fence", fence }, { "sha256", sha } }, p =>
                        {
                            var st = p.S("stage"); if (st == null) return;
                            if (st == "go") wentGo = true;
                            step = st;
                            EntryStage(st, p);
                        }, EntryStartMs, () => cancel && !wentGo);
                    }
                    catch (EntryLink.Failed ex) when (wentGo && ex.Code != "request-outstanding")
                    {
                        // the go step's answer is lost when hakchi's memory boot ends its network shell first: the restart is under way
                        r = new Dictionary<string, object> { ["state"] = "unknown", ["entry"] = new Dictionary<string, object> { ["stage"] = "go", ["answer"] = "lost" } };
                    }
                    var state = r.S("state");
                    found = r.O("entry") ?? found;
                    step = found?.S("stage") ?? step;
                    if (state == "refused") return Refused(r.S("why") ?? "unclear", r.O("menu"));
                    if (state == "failed")
                    {
                        problem = r.S("problem");
                        var at = r.S("stage") ?? found?.S("stage");
                        failedAt = at == "loader" || at == "init" || at == "validate" || at == "load" || at == "verify" || at == "already" || at == "stage" ? at : null;
                        if (failedAt == null && r.S("code") == "entry-stage") failedAt = "stage";
                        if (failedAt == null && r.S("code") == "entry-loaded") failedAt = "already";
                        return Manual("failed", r.O("menu"));
                    }
                    if (state != "loaded" && state != "unknown") return Manual("not-ready");
                    EntryNote("restarting", new JObj { { "stage", step }, { "facts", facts }, { "entry", found } });
                    return new EntryOutcome { Key = key, Model = model };
                }
                catch (EntryLink.Failed ex) when (ex.Code == "request-outstanding") { problem = ex.Code; return Refused("request"); }
                catch (EntryLink.Failed ex) when (ex.Code == "cancelled") { return new EntryOutcome { Done = true, Code = EntryResult("canceled", null, global::CcsBackup.L10n.Msg.T("workbench.worker_host.canceled_before_the_console_answered_nothing")) }; }
                catch (EntryLink.Failed ex)
                {
                    // the connection ended or the worker refused before the restart began: nothing was started (the menu may be paused by this
                    // request: turning the console off, the manual start's first step, clears that). Only the error's code is kept
                    problem = ex.Code;
                    return Manual("connection");
                }
                finally
                {
                    if (link != null)
                    {
                        // the console worker gives the console lock back (its disconnect), then ends
                        try { link.Call("disconnect", null, null, 5000); } catch { }
                        try { link.Call("shutdown", null, null, 5000); } catch { }
                        link.Dispose();
                    }
                }
            }

            const int WorkerPiece = 512 * 1024;
            static string Hex16() { var b = new byte[8]; using (var g = RandomNumberGenerator.Create()) g.GetBytes(b); return string.Concat(b.Select(x => x.ToString("x2"))); }

            /// <summary>the backup program's own link after the automatic start: the simulated console's folder in tests, the clovershell link otherwise</summary>
            RecoveryConsole Handoff(Dictionary<string, object> req)
            {
                if (req.S("console") == "simulated")
                {
                    // a simulated console that is not there answers as a real one that never comes back as the backup program
                    var f = req.S("folder");
                    if (string.IsNullOrEmpty(f) || !File.Exists(Path.Combine(f, "console.json")))
                        throw new ConsoleRefusedException("no-link", global::CcsBackup.L10n.Msg.T("workbench.sessions.console_did_not_answer_after_its", "error", global::CcsBackup.L10n.Msg.T("workbench.sessions.no_connection")));
                    return RecoverySessions.OpenSimulated(f, ImageKind.Backup);
                }
                return RecoverySessions.OpenHandoff(ImageKind.Backup, t => Send(new JObj { { "event", "progress" }, { "phase", "entry" }, { "stage", "wait" }, { "text", t } }), () => cancel);
            }
        }
    }
}
