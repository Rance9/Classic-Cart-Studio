// Classic Cart Studio console transport worker. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The worker protocol, version 1 (docs/console-install-architecture.md section 3; the same envelope as console_engine/worker.py):
// newline-delimited JSON on stdin/stdout. A request {"v":1,"id":…,"cmd":…,"args":{…}} gets zero or more progress events and then
// exactly one result or error. One request at a time; only "cancel" is read while an operation runs. stdout carries protocol lines
// only. The worker never takes a transport, host, port, device or shell text from its client: "connect" goes to RealTransports, which asks
// Gate G1 in code (both tiers open in this version) and connects only through hakchi's clovershell or SSH.
using CcsWorker.Ops;
using CcsWorker.Shell;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CcsWorker.Protocol
{
    public sealed class WorkerServer
    {
        public const int ProtocolVersion = 1;
        public const int MaxLine = 1000000;
        public static readonly string[] Commands = { "capabilities", "connect", "admit", "identify", "df", "stat", "list", "sha256", "read", "put", "mkdir", "rmdir", "rename", "remove", "pointer",
            "module-install", "module-uninstall", "module-files", "nucleus-start", "collections", "menu-refs", "menu-list", "menu-state", "storage", "menu-pause", "menu-resume", "auto-shutdown", "auto-shutdown-set", "request-begin",
            "backup-entry", "save-state", "save-write", "sync", "cancel", "disconnect", "shutdown" };
        // additions inside protocol 1 (a client checks for them in capabilities): read with offset/length in pieces, sync (with the page
        // cache dropped for a readback from storage), pointer with the state it expects to replace, nucleus-start (CCS Nucleus's own start command: what opens at power-on),
        // collections (the console program that adds a collection to the console's menu as ordinary Hakchi games), menu-refs (read only:
        // the menu entries that name one of this program's copies, before an earlier copy is removed), menu-pause (the console's menu paused before a
        // change and started again after it; menu-state reads it) and auto-shutdown (the console's own Auto-Shutdown setting: read, and written only
        // while the menu is paused; with "menu": true, read only, the menu's own save and its check value) and request-guard (request-begin:
        // an operation begins only while no earlier request still runs on the console; menu-pause, menu-resume and auto-shutdown-set name
        // its word, "fence", and do nothing while an earlier request runs or once a later operation began) and storage (read only: the storage
        // layout and how much a few fixed folders hold, for the review's storage chart) and menu-list (read only: every entry the console's menus
        // can list and the menu profile's folders that hold saves, for View Connected Console) and demo-pause (menu-pause tells the console's
        // automatic demo apart, state "demo" with its identity, and with "demo": that identity, ends it for the pause: ConsoleOps.DemoPause)
        // and backup-entry (Back Up Console's automatic start: "check" reads the console's identity and whether hakchi's memory boot can run,
        // "image" takes the backup program in pieces into this worker's memory, "start" runs ConsoleOps.EntryRun under the write tier; it
        // needs no backup admission, since it is how a backup begins, and writes nothing to the console's storage) and entry-tools (its
        // "image" step also takes the pinned Hakchi2 CE 3.9.3 helper and loader, "file": helper, loader, and "start" stages all three and runs
        // the helper's own memory boot, as Hakchi2 CE's Memboot does: RecoveryImages.EntryTools) and save-sync (save-state reads the
        // cartridge saves of Classic Cart Studio's game player in its shared saves folder; save-write sends one, only under a save-sync
        // admission for the exact reviewed set: ConsoleOps.SaveWrite, CcsBackup.Engine.SaveSet)
        public static readonly string[] Features = { "read-chunks", "sync", "pointer-expect", "write-tier", "backup-admission", "nucleus-start", "collections", "menu-refs", "menu-pause", "auto-shutdown", "request-guard", "storage", "menu-list", "demo-pause", "backup-entry", "entry-tools", "save-sync" };
        // the commands that change the console: each asks the write tier, whatever the session was opened for ("write-tier" above), so an
        // inspect session never writes. sync is not one: it writes no file (it makes earlier writes persistent and, for a read-back, may
        // drop the clean page cache), and the verification after an installation, a read, asks for it
        public static readonly string[] WriteCommands = { "put", "mkdir", "rmdir", "rename", "remove", "pointer", "module-install", "module-uninstall", "nucleus-start", "collections",
            "menu-pause", "menu-resume", "auto-shutdown-set", "request-begin", "save-write" };
        // what each kind of admission admits: a save-sync admission only save-write and the request that begins its operation (sending
        // saves on their own never pauses or starts the menu: save-write waits for the console's usual menu); one session can hold an
        // installation's admission and a save-sync admission, each for its own commands; save-write needs an admission naming exactly that
        // save (ConsoleOps.SaveWrite's key, the file it expects and the new file)
        public static readonly string[] SaveSyncCommands = { "save-write", "request-begin" };
        public static readonly string[] Upstream = { "hakchi:25bfcfd04b8ed12f7d513dc87c2a0f7096d38ebc", "sshnet:32181aeb4ce69e8f07e5e1d585fd592a44017bc1", "libusbdotnet:2.2.29" };

        sealed class Line { public Dictionary<string, object> Req; public object Id; public string Error, Text; public bool Eof; }

        readonly Stream input; readonly Stream output; readonly string packageRoot;
        readonly Func<string, IConsoleShell> opener; readonly Func<bool> writesOpen;
        // the backup prerequisite (CcsBackup.Engine.Admission, shared with Console Backup & Restore): "admit" checks the single-use admission
        // the backend obtained for one operation against the console identity read now, and every write command needs it; a new connect,
        // a disconnect or the end of the worker voids it. There is no other way to write: no option, flag, setting or request field.
        // a removal with data or a recovery (Admission.NeedsLiveTree) is admitted only with what this connection reads on the console now:
        // Classic Cart Studio's data area compared with the newest backup (ConsoleOps.Tree), so a save made since the backup refuses it
        readonly Func<string, string, string, string, CcsBackup.Engine.LiveTree, CcsBackup.Engine.AdmissionResult> admitter;
        CcsBackup.Engine.AdmissionResult admitted; CcsBackup.Engine.ConsoleLock consoleLock;
        // every admission this session holds, by its operation ("*": a test's own attached shell); voided with admitted
        readonly Dictionary<string, CcsBackup.Engine.AdmissionResult> admittedFor = new Dictionary<string, CcsBackup.Engine.AdmissionResult>(StringComparer.Ordinal);
        readonly HashSet<string> savesSent = new HashSet<string>(StringComparer.Ordinal);   // save folders a save-write was sent to in this session (one write each)
        readonly object outLock = new object();
        readonly BlockingCollection<Line> queue = new BlockingCollection<Line>();
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 64 };
        IConsoleShell shell; string brokenWhy;
        // Back Up Console's automatic start: the backup program, the helper and the loader received in pieces ("backup-entry" "image", "file"),
        // held only in this worker's memory
        sealed class EntryFile { public MemoryStream Data; public long Total; public string Sha; public bool Whole => Data != null && Data.Length == Total; }
        readonly Dictionary<string, EntryFile> entryFiles = new Dictionary<string, EntryFile>(); string entryKey;
        /// <summary>tests only: the helper's and loader's pins (the shipped worker always takes the pinned Hakchi2 CE 3.9.3 files)</summary>
        internal string EntryHelperPin = CcsBackup.Device.RecoveryImages.EntryHelperSha256, EntryLoaderPin = CcsBackup.Device.RecoveryImages.EntryLoaderSha256;
        public const int EntryImageMax = 16 * 1000 * 1000, EntryPieceMax = 600 * 1000;
        volatile bool busy, cancelRequested;

        public WorkerServer(Stream input, Stream output, string packageRoot, string settingsPath = null)
            : this(input, output, packageRoot, RealTransports.Open, null, () => Gate.PhysicalWriteEnabled,
                   (ticket, op, subject, hwid, live) => CcsBackup.Engine.Admission.Use(CcsBackup.Library.Settings.Load(settingsPath), ticket, op, subject, hwid, null, false, live, null)) { }

        /// <summary>For the test project: its own opener (one that never reaches a console) and a shell already attached (a scripted,
        /// simulated or BusyBox shell in a disposable folder), whose writes the test allows or refuses (writesOpen).</summary>
        internal WorkerServer(Stream input, Stream output, string packageRoot, Func<string, IConsoleShell> opener, IConsoleShell attached, Func<bool> writesOpen,
                              Func<string, string, string, string, CcsBackup.Engine.LiveTree, CcsBackup.Engine.AdmissionResult> admitter = null, bool startAdmitted = false)
        {
            this.input = input; this.output = output; this.packageRoot = packageRoot; this.opener = opener; shell = attached; this.writesOpen = writesOpen ?? (() => Gate.PhysicalWriteEnabled);
            this.admitter = admitter ?? ((t, o, s, h, l) => new CcsBackup.Engine.AdmissionResult { Ok = false, Code = "backup-required", Text = global::CcsBackup.L10n.Msg.T("workbench.worker_server.no_backup_admission_is_possible_here") });
            if (startAdmitted) { admitted = new CcsBackup.Engine.AdmissionResult { Ok = true, Code = "test-attached-shell", Text = "a test's own attached shell" }; admittedFor["*"] = admitted; }   // tests only (this internal constructor)
        }

        public int Run()
        {
            var reader = new Thread(ReadLoop) { IsBackground = true, Name = "protocol reader" };
            reader.Start();
            foreach (var line in queue.GetConsumingEnumerable())
            {
                if (line.Eof) break;
                if (Handle(line)) break;
            }
            try { shell?.Disconnect(); } catch { }
            shell = null; admitted = null; admittedFor.Clear(); savesSent.Clear(); consoleLock?.Dispose(); consoleLock = null;
            return 0;
        }

        // ---------------------------------------------------------------- reading (bounded; cancel is answered here at once)
        void ReadLoop()
        {
            var buf = new byte[65536]; var cur = new MemoryStream(); bool discarding = false;
            try
            {
                int n;
                while ((n = input.Read(buf, 0, buf.Length)) > 0)
                {
                    int start = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (buf[i] != (byte)'\n') continue;
                        Append(cur, buf, start, i - start, ref discarding); start = i + 1;
                        if (discarding) Enqueue(new Line { Error = "too-large", Text = global::CcsBackup.L10n.Msg.T("workbench.worker_server.request_line_may_be_at_most") });
                        else if (cur.Length > 0) Parsed(Encoding.UTF8.GetString(cur.ToArray()).TrimEnd('\r'));
                        cur.SetLength(0); discarding = false;
                    }
                    Append(cur, buf, start, n - start, ref discarding);
                }
            }
            catch (Exception) { }
            if (busy) cancelRequested = true;   // end of input: the running operation is cancelled where it may be
            queue.Add(new Line { Eof = true });
        }

        static void Append(MemoryStream cur, byte[] b, int o, int c, ref bool discarding)
        {
            if (discarding || c <= 0) return;
            if (cur.Length + c > MaxLine) { discarding = true; cur.SetLength(0); return; }
            cur.Write(b, o, c);
        }

        void Parsed(string text)
        {
            if (text.Trim().Length == 0) return;
            Dictionary<string, object> req;
            try { req = json.DeserializeObject(text) as Dictionary<string, object>; }
            catch (Exception) { Enqueue(new Line { Error = "bad-json", Text = global::CcsBackup.L10n.Msg.T("workbench.worker_server.request_is_not_json") }); return; }
            if (req == null) { Enqueue(new Line { Error = "bad-json", Text = global::CcsBackup.L10n.Msg.T("workbench.worker_server.request_is_not_a_json_object") }); return; }
            req.TryGetValue("id", out var id);
            if (!(req.TryGetValue("v", out var v) && v is int iv && iv == ProtocolVersion)) { Enqueue(new Line { Id = id, Error = "bad-version", Text = global::CcsBackup.L10n.Msg.T("workbench.worker_server.protocol_version_1_required") }); return; }
            if (busy && req.TryGetValue("cmd", out var c) && c as string == "cancel")
            {
                cancelRequested = true;
                Send(new Dictionary<string, object> { ["id"] = id, ["event"] = "result", ["result"] = new Dictionary<string, object> { ["accepted"] = true } });
                return;
            }
            Enqueue(new Line { Req = req, Id = id });
        }

        void Enqueue(Line l) { try { queue.Add(l); } catch (InvalidOperationException) { } }

        // ---------------------------------------------------------------- writing
        void Send(Dictionary<string, object> ev)
        {
            var o = new Dictionary<string, object> { ["v"] = ProtocolVersion };
            foreach (var kv in ev) o[kv.Key] = kv.Value;
            var b = new UTF8Encoding(false).GetBytes(json.Serialize(o) + "\n");
            lock (outLock) { output.Write(b, 0, b.Length); output.Flush(); }
        }
        void Result(object id, Dictionary<string, object> r) => Send(new Dictionary<string, object> { ["id"] = id, ["event"] = "result", ["result"] = r });
        void Error(object id, string code, string text, string why = null)
        {
            var e = new Dictionary<string, object> { ["id"] = id, ["event"] = "error", ["code"] = code, ["text"] = text };
            if (why != null) e["why"] = why;
            Send(e);
        }

        /// <summary>whether this session's admissions cover this changing command: save-write only an admission whose reviewed set of
        /// saves (a save-sync ticket's, or an installation's that also sends them) names exactly this save (its folder, the file it expects
        /// there, or none, and the new file), once per save folder in a session; every other changing command an admission of another kind
        /// than save-sync (pausing and starting the menu among them); the request that begins an operation any admission (a test's own
        /// attached shell: every command)</summary>
        bool AdmittedFor(string cmd, Dictionary<string, object> a)
        {
            if (admittedFor.ContainsKey("*")) return true;
            if (cmd == "save-write")
            {
                var key = Str(a, "key"); var ex = a.TryGetValue("expect", out var eo) ? eo as Dictionary<string, object> : null;
                if (key == null || ex == null || savesSent.Contains(key)) return false;
                var ss = admittedFor.Values.FirstOrDefault(x => x.Saves != null && x.Saves.ContainsKey(key));
                if (ss == null || !ss.Saves.TryGetValue(key, out var it)) return false;
                var absent = ex.TryGetValue("absent", out var ab) && ab is bool abb && abb;
                // (the save folder save-state read, "dir_id", only narrows where it goes)
                if (absent) { if (it.Expect != null || ex.Count != (ex.ContainsKey("dir_id") ? 2 : 1)) return false; }
                else
                {
                    var esha = ex.TryGetValue("sha256", out var es) ? es as string : null;
                    long esize; try { esize = ex.TryGetValue("size", out var ez) ? Convert.ToInt64(ez, System.Globalization.CultureInfo.InvariantCulture) : -1; } catch (Exception) { return false; }
                    if (it.Expect == null || esha != it.Expect || esize != it.ExpectSize) return false;
                }
                return Str(a, "sha256") == it.New && a.TryGetValue("size", out var so) && so is int n && n == it.NewSize;
            }
            if (SaveSyncCommands.Contains(cmd)) return admittedFor.Count > 0;
            return admittedFor.Keys.Any(k => k != "save-sync");
        }

        // ---------------------------------------------------------------- one request; true ends the worker
        bool Handle(Line line)
        {
            if (line.Error != null) { Error(line.Id, line.Error, line.Text); return false; }
            var req = line.Req; var id = line.Id;
            var cmd = req.TryGetValue("cmd", out var c) ? c as string : null;
            req.TryGetValue("args", out var ao);
            var a = ao == null ? new Dictionary<string, object>() : ao as Dictionary<string, object>;
            if (cmd == null || !Commands.Contains(cmd) || a == null) { Error(id, "bad-command", global::CcsBackup.L10n.Msg.T("workbench.worker_server.unknown_command_or_arguments")); return false; }
            // a request that names a game system, console model, provider or capability this version does not support stops here, before
            // any connection or console command; one that names none is the NES Classic, as always
            var target = CcsBackup.Compose.Capabilities.CheckRequest(a);
            if (!target.Ok) { Error(id, "unsupported-target", target.Text); return false; }
            cancelRequested = false; busy = true;
            try
            {
                switch (cmd)
                {
                    case "capabilities": Result(id, Capabilities()); return false;
                    case "connect":
                        var kind = a.TryGetValue("transport", out var t) ? t as string : null;
                        var s = opener(kind);   // Gate G1: RealTransports refuses before any device, socket or discovery
                        admitted = null; admittedFor.Clear(); savesSent.Clear();
                        if (consoleLock == null) { consoleLock = CcsBackup.Engine.ConsoleLock.TryAcquire(global::CcsBackup.L10n.Msg.T("workbench.worker_server.classic_cart_studio_console_worker"), global::CcsBackup.L10n.Msg.T("workbench.worker_server.home_maintenance"), out var busyWith); if (consoleLock == null) { try { s.Disconnect(); } catch { } throw new OpException("busy", global::CcsBackup.L10n.Msg.T("workbench.worker_server.another_console_operation_is_running_in", "busy_with", busyWith)); } }
                        shell = s; brokenWhy = null; Result(id, new Dictionary<string, object> { ["transport"] = s.Kind }); return false;
                    case "cancel": Result(id, new Dictionary<string, object> { ["accepted"] = false, ["text"] = global::CcsBackup.L10n.Msg.T("workbench.worker_server.no_operation_is_running") }); return false;
                    case "disconnect": try { shell?.Disconnect(); } catch { } shell = null; brokenWhy = null; admitted = null; admittedFor.Clear(); savesSent.Clear(); consoleLock?.Dispose(); consoleLock = null; Result(id, new Dictionary<string, object>()); return false;
                    case "shutdown": Result(id, new Dictionary<string, object>()); return true;
                }
                if (WriteCommands.Contains(cmd) && !writesOpen()) throw new GateClosedException("write " + cmd);   // the write tier, for this command, before anything else
                if (cmd == "backup-entry" && Str(a, "step") == "start" && !writesOpen()) throw new GateClosedException("write " + cmd);   // and for the automatic start (it restarts the console)
                if (WriteCommands.Contains(cmd) && admitted == null) throw new OpException("backup-required", global::CcsBackup.L10n.Msg.T("workbench.worker_server.no_verified_backup_admission_for_this"));
                if (WriteCommands.Contains(cmd) && !AdmittedFor(cmd, a)) throw new OpException("backup-required", global::CcsBackup.L10n.Msg.T("workbench.worker_server.admission_does_not_cover_this"));
                if (shell == null) throw new OpException("not-connected", global::CcsBackup.L10n.Msg.T("workbench.worker_server.no_console_is_connected"));
                if (brokenWhy != null || !shell.IsOnline) throw new OpException("connection-lost", brokenWhy ?? global::CcsBackup.L10n.Msg.T("workbench.worker_server.console_connection_ended"));
                var ops = new ConsoleOps(shell, packageRoot, () => cancelRequested, (done, total) => Send(new Dictionary<string, object> { ["id"] = id, ["event"] = "progress", ["bytes"] = done, ["total"] = total }));
                ops.EntryHelperPin = EntryHelperPin; ops.EntryLoaderPin = EntryLoaderPin;
                Dictionary<string, object> r;
                switch (cmd)
                {
                    case "identify": r = ops.Identify(); break;
                    case "admit":
                    {
                        var hw = ops.Identify().TryGetValue("hwid", out var hv) ? hv as string : null;   // the identity read now, never one from the request
                        var opName = Str(a, "operation");
                        CcsBackup.Engine.LiveTree live = null;
                        if (CcsBackup.Engine.Admission.MayNeedLiveTree(opName)) { try { live = ops.Tree(); } catch (Exception ex) when (!(ex is OperationCanceledException)) { live = CcsBackup.Engine.LiveTree.Unreadable(ex.Message); } }
                        var ar = admitter(Str(a, "ticket"), opName, Str(a, "subject"), hw, live);
                        if (ar == null || !ar.Ok) { admitted = null; admittedFor.Clear(); savesSent.Clear(); throw new OpException(ar?.Code ?? "backup-required", ar?.Text ?? global::CcsBackup.L10n.Msg.T("workbench.worker_server.backup_admission_was_refused")); }
                        if (opName == "save-sync" && (ar.Saves == null || ar.Saves.Count == 0)) { admitted = null; admittedFor.Clear(); savesSent.Clear(); throw new OpException("backup-required", global::CcsBackup.L10n.Msg.T("workbench.worker_server.backup_admission_was_refused")); }
                        admitted = ar; admittedFor[opName] = ar; r = new Dictionary<string, object> { ["admitted"] = true, ["baseline"] = ar.BaselinePath, ["current"] = ar.CurrentPath };
                        break;
                    }
                    case "df": r = ops.Df(Str(a, "path")); break;
                    case "stat": r = ops.Stat(Str(a, "path")); break;
                    case "list": r = ops.List(Str(a, "path")); break;
                    case "sha256": r = ops.Sha256(a.TryGetValue("paths", out var ps) && ps is object[] arr ? arr.ToList() : (ps as System.Collections.ArrayList)?.Cast<object>().ToList()); break;
                    case "read":
                        if (a.ContainsKey("offset") || a.ContainsKey("length")) r = ops.ReadChunk(Str(a, "path"), Long(a, "offset"), Long(a, "length"));
                        else r = ops.Read(Str(a, "path"), a.TryGetValue("max_bytes", out var mb) && (mb is int || mb is long) ? Convert.ToInt64(mb) : -1);
                        break;
                    case "sync": r = ops.Sync(a.TryGetValue("drop_caches", out var dc) && dc is bool b && b); break;
                    case "put": r = ops.Put(a); break;
                    case "mkdir": r = ops.Mkdir(Str(a, "path")); break;
                    case "rmdir": r = ops.Rmdir(Str(a, "path")); break;
                    case "rename": r = ops.Rename(Str(a, "from"), Str(a, "to")); break;
                    case "remove": r = ops.Remove(Str(a, "path"), Str(a, "sha256")); break;
                    case "pointer":
                        if (a.ContainsKey("expect") && !(a["expect"] is string)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.worker_server.expect_absent_or_a_sha_256"));
                        r = ops.Pointer(Str(a, "path"), Str(a, "value"), Str(a, "expect")); break;
                    case "module-install": r = ops.ModuleInstall(a); break;
                    case "module-uninstall": r = ops.ModuleUninstall(Str(a, "name")); break;
                    case "module-files": r = ops.ModuleFiles(Str(a, "name")); break;
                    case "collections": r = ops.Collections(Str(a, "command"), Str(a, "stage")); break;
                    case "menu-refs": r = ops.MenuRefs(a.TryGetValue("names", out var mn) && mn is object[] marr ? marr.ToList() : (mn as System.Collections.ArrayList)?.Cast<object>().ToList()); break;
                    case "menu-state": r = ops.MenuState(); break;
                    case "menu-list": r = ops.MenuList(); break;
                    case "storage": r = ops.Storage(Str(a, "part"), a.TryGetValue("roots", out var sr) && sr is object[] sarr ? sarr.ToList() : (sr as System.Collections.ArrayList)?.Cast<object>().ToList()); break;
                    case "menu-pause": r = ops.MenuPause(Str(a, "owner"), Str(a, "token"), Str(a, "fence"), Str(a, "demo")); break;
                    case "backup-entry": r = BackupEntry(id, a, ops); break;
                    case "menu-resume": r = ops.MenuResume(Str(a, "owner"), Str(a, "fence")); break;
                    case "request-begin": r = ops.RequestBegin(Str(a, "fence")); break;
                    case "auto-shutdown": r = a.TryGetValue("menu", out var asm) && asm is bool asmb && asmb ? ops.MenuSaveRead() : ops.AutoShutdownRead(); break;
                    case "auto-shutdown-set": r = ops.AutoShutdownSet(Str(a, "value"), Str(a, "expect"), Str(a, "record"), Str(a, "record_expect") ?? "keep", a.TryGetValue("menu", out var mo) ? mo as Dictionary<string, object> : null, Str(a, "fence")); break;
                    case "save-state": r = ops.SaveState(a.TryGetValue("keys", out var sk) && sk is object[] skarr ? skarr.ToList() : (sk as System.Collections.ArrayList)?.Cast<object>().ToList()); break;
                    case "save-write": savesSent.Add(Str(a, "key")); r = ops.SaveWrite(a); break;   // (counted before it is sent: a lost answer is never sent again in this session)
                    case "nucleus-start": r = ops.NucleusStart(Str(a, "default"), Str(a, "chooser"), Str(a, "home"), Str(a, "selection") ?? "default", Str(a, "timeout") ?? "10"); break;
                    default: throw new OpException("bad-command", global::CcsBackup.L10n.Msg.T("workbench.worker_server.unknown_command"));
                }
                Result(id, r);
            }
            catch (GateClosedException ex) { Error(id, "physical-disabled", ex.Message); }
            catch (OpException ex) { Error(id, ex.Code, ex.Message, ex.Why); }
            catch (OperationCanceledException ex) { Error(id, "cancelled", ex.Message); }
            catch (ShellTimeoutException ex) { brokenWhy = global::CcsBackup.L10n.Msg.T("workbench.worker_server.earlier_command_timed_out", "error", ex.Message); Error(id, "timeout", ex.Message); }
            catch (ShellLostException ex) { brokenWhy = ex.Message; Error(id, "connection-lost", ex.Message); }
            catch (Exception ex) { Error(id, "worker-error", ex.GetType().Name + ": " + ex.Message); }
            finally { busy = false; cancelRequested = false; }
            return false;
        }

        /// <summary>Back Up Console's automatic start (Feature backup-entry). "check": this console's identity read now (its key, as
        /// ConsoleNameBook.KeyOf, compared with expect_console when the client names one: another console is refused, "wrong-console") and
        /// ConsoleOps.EntryFacts. "image": offset, data (base64, at most EntryPieceMax bytes), total and sha256: the pieces in order, kept in
        /// memory and checked whole; "file" helper or loader: the pinned Hakchi2 CE 3.9.3 files, nothing else. "start": owner and fence; only on the
        /// console "check" identified in this connection (read again), with all three files whole, under the write tier; progress events name
        /// each step ("stage")</summary>
        Dictionary<string, object> BackupEntry(object id, Dictionary<string, object> a, ConsoleOps ops)
        {
            var step = Str(a, "step");
            if (step == "check")
            {
                var idn = ops.Identify(); var hw = idn.TryGetValue("hwid", out var hv) ? hv as string : null;
                var key = CcsBackup.Library.ConsoleNameBook.KeyOf(hw);
                var model = CcsBackup.Device.ConsoleModels.For(idn["board"] as string, idn["region"] as string)?.Id;
                var want = Str(a, "expect_console"); var wantModel = Str(a, "expect_model");
                if (key == null) throw new OpException("no-identity", global::CcsBackup.L10n.Msg.T("workbench.worker_server.entry_no_identity"));
                // another console: its key differs, or its model is known and differs (a model that cannot be read, as on a console whose hakchi
                // cannot be asked, is not another console: it is not ready below, and the manual start is offered)
                if (want != null && want != key || wantModel != null && model != null && wantModel != model) { entryKey = null; return new Dictionary<string, object> { ["state"] = "wrong-console", ["console_key"] = key, ["model"] = model }; }
                var facts = idn["can_interact"] is bool ci && ci && model != null ? ops.EntryFacts() : null;
                entryKey = facts != null && facts["ready"] is bool fr && fr ? key : null;
                return new Dictionary<string, object> { ["state"] = entryKey != null ? "ready" : "not-ready", ["console_key"] = key, ["model"] = model, ["can_interact"] = idn["can_interact"], ["facts"] = facts };
            }
            if (step == "image")
            {
                // "file": image (the backup program, named by its sha256), helper or loader (only the pinned Hakchi2 CE 3.9.3 files)
                var name = Str(a, "file") ?? "image";
                if (name != "image" && name != "helper" && name != "loader") throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.worker_server.unknown_command_or_arguments"));
                long off = Long(a, "offset"), total = Long(a, "total"); var sha = Str(a, "sha256"); var data = Str(a, "data");
                byte[] piece; try { piece = Convert.FromBase64String(data ?? ""); } catch (FormatException) { piece = null; }
                var pin = name == "helper" ? EntryHelperPin : name == "loader" ? EntryLoaderPin : null;
                if (off == 0) entryFiles[name] = new EntryFile { Data = new MemoryStream(), Total = total, Sha = sha };
                entryFiles.TryGetValue(name, out var ef);
                if (piece == null || piece.Length == 0 || piece.Length > EntryPieceMax || ef == null || ef.Data == null || total != ef.Total || sha != ef.Sha || total <= 0 || total > EntryImageMax || off != ef.Data.Length || off + piece.Length > total
                    || pin != null && sha != pin)
                { entryFiles.Remove(name); throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_mismatch")); }
                ef.Data.Write(piece, 0, piece.Length);
                if (ef.Whole && ConsoleOps.Sha(ef.Data.ToArray()) != ef.Sha) { entryFiles.Remove(name); throw new OpException("source-mismatch", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_mismatch")); }
                return new Dictionary<string, object> { ["file"] = name, ["received"] = ef.Data.Length, ["total"] = ef.Total, ["complete"] = ef.Whole };
            }
            if (step == "start")
            {
                entryFiles.TryGetValue("image", out var im); entryFiles.TryGetValue("helper", out var he); entryFiles.TryGetValue("loader", out var lo);
                if (im == null || !im.Whole || Str(a, "sha256") != im.Sha || he == null || !he.Whole || lo == null || !lo.Whole) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_mismatch"));
                var owner = Str(a, "owner");
                if (owner == null || !ConsoleOps.MenuOwner.IsMatch(owner)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_owner_arguments"));
                // the console "check" found ready, in this same connection, is still the one here
                var hw = ops.Identify().TryGetValue("hwid", out var hv2) ? hv2 as string : null;
                if (entryKey == null || CcsBackup.Library.ConsoleNameBook.KeyOf(hw) != entryKey) throw new OpException("wrong-console", global::CcsBackup.L10n.Msg.T("workbench.worker_server.entry_not_checked"));
                var p = new EntryPayload { Image = im.Data.ToArray(), ImageSha = im.Sha, Helper = he.Data.ToArray(), Loader = lo.Data.ToArray() };
                entryFiles.Clear();
                return ops.EntryRun(owner, Str(a, "fence"), p, (stage, facts) =>
                {
                    var ev = new Dictionary<string, object> { ["id"] = id, ["event"] = "progress", ["stage"] = stage };
                    if (facts != null) foreach (var kv in facts) ev[kv.Key] = kv.Value;
                    Send(ev);
                });
            }
            throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.worker_server.unknown_command_or_arguments"));
        }

        static string Str(Dictionary<string, object> a, string k) => a.TryGetValue(k, out var v) ? v as string : null;
        static long Long(Dictionary<string, object> a, string k) => a.TryGetValue(k, out var v) && (v is int || v is long) ? Convert.ToInt64(v) : throw new OpException("bad-args", k + ": a whole number");

        Dictionary<string, object> Capabilities()
        {
            string sha = null, ver = null;
            try
            {
                var exe = Process.GetCurrentProcess().MainModule.FileName; sha = ConsoleOps.Sha(File.ReadAllBytes(exe));
                ver = typeof(WorkerServer).Assembly.GetName().Version.ToString();
            }
            catch { }
            return new Dictionary<string, object>
            {
                ["protocol"] = ProtocolVersion, ["worker"] = "ccs-console-worker", ["version"] = ver, ["sha256"] = sha,
                ["transports"] = new List<object> { "clovershell", "ssh" },
                ["tiers"] = new Dictionary<string, object> { ["inspect"] = Gate.PhysicalInspectEnabled, ["install"] = Gate.PhysicalWriteEnabled },
                ["ops"] = Commands.Cast<object>().ToList(), ["features"] = Features.Cast<object>().ToList(),
                ["limits"] = new Dictionary<string, object> { ["read_max_bytes"] = 1000000, ["chunk_unit"] = ConsoleOps.ChunkUnit, ["chunk_max"] = ConsoleOps.ChunkMax },
                ["upstream"] = Upstream.ToDictionary(u => u.Split(':')[0], u => (object)u.Split(':')[1]),
                ["package"] = packageRoot != null && Directory.Exists(packageRoot),
            };
        }
    }
}
