// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The window's side of a whole-drive read or write (the elevated side: RawDiskHost.cs). The window itself never has administrator
// permission and never opens a drive for reading or writing. For one operation it:
//   1. makes a pipe with a random name that only the person's own account and administrators can open, and never over the network;
//   2. writes the request file (RawDiskRequestFile) and asks Windows to start this same program with administrator permission, once
//      (RunasRawDiskLauncher: Windows' permission prompt; an already elevated window is not asked again). A refused prompt is reported as
//      that, with nothing read or written;
//   3. checks that the process connected to its pipe is the one Windows started, and that it holds the request's secret, and proves its
//      own; then waits for the step to check the drive again and say it is ready (or why it refused);
//   4. compares the identity the step read through the opened drive with the reviewed one, then gives the go-ahead: a read streams the
//      drive's bytes and each region's SHA-256 (RawDiskReader); a write reports progress, its own read-back and the result (Write).
// A write the step was told to start and never said it finished is reported as an incomplete drive (interrupted), never as finished or
// as unchanged. Cancel is sent to the step, which stops after the piece in progress and says exactly where.
using CcsBackup.Driver;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;

namespace CcsBackup.External
{
    public interface IRawDiskProcess : IDisposable { int Id { get; } bool HasExited { get; } int ExitCode { get; } bool WaitForExit(int ms); }
    public interface IRawDiskLauncher { IRawDiskProcess Start(string arguments); }

    /// <summary>the real start: this same program through Windows' "runas" (its permission prompt), hidden, in System32 as its working folder.
    /// Made only through Open, right after the boundary check.</summary>
    public sealed class RunasRawDiskLauncher : IRawDiskLauncher
    {
        readonly string exe;
        RunasRawDiskLauncher(string exe) { this.exe = exe; }

        internal static IRawDiskLauncher Open(string kind)
        {
            if (kind == "read" ? !Gate.StorageRawReads : !Gate.StorageDiskWrites) throw new GateClosedException(kind == "read" ? Gate.StorageRawText : Gate.StorageDiskText, "the administrator step");
            return new RunasRawDiskLauncher(Process.GetCurrentProcess().MainModule.FileName);
        }

        public IRawDiskProcess Start(string arguments)
        {
            var psi = new ProcessStartInfo(exe, arguments) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Environment.SystemDirectory };
            Process p;
            try { p = Process.Start(psi); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == RawDiskExit.Canceled) { throw new ElevationCanceledException(); }
            if (p == null) throw new Win32Exception(RawDiskExit.Canceled);
            return new Proc(p);
        }

        sealed class Proc : IRawDiskProcess
        {
            readonly Process p; public Proc(Process p) { this.p = p; }
            public int Id => p.Id; public bool HasExited => p.HasExited; public int ExitCode => p.ExitCode;
            public bool WaitForExit(int ms) => p.WaitForExit(ms);
            public void Dispose() => p.Dispose();
        }
    }

    public sealed class RawDiskSession : IDisposable
    {
        /// <summary>why nothing was (or will be) read or written; null while the session can go ahead</summary>
        public string Refusal; public bool Declined, Canceled; public int? ExitCode; public string RefusalKind;
        public DiskIdentity Identity; public List<DiskVolume> Volumes = new List<DiskVolume>(); public bool Consistent; public List<string> NotLocked = new List<string>();
        internal FrameChannel Channel; internal IRawDiskProcess Process; internal NamedPipeServerStream Server; internal string RequestFolder;
        internal Dictionary<string, object> FinalResult; internal bool Finished; bool go;
        public bool GoSent => go;
        internal void Go() { Channel.Send(RawFrame.Go); go = true; }
        internal void Cancel() { try { Channel?.Send(RawFrame.Cancel); } catch (Exception) { } }
        public void Dispose()
        {
            if (!Finished) Cancel();
            Channel?.Dispose(); try { Server?.Dispose(); } catch (Exception) { }   // a step still waiting or working sees the pipe end and stops
            try { Process?.WaitForExit(20000); } catch (Exception) { }
            if (RequestFolder != null && Directory.Exists(RequestFolder)) try { Directory.Delete(RequestFolder, true); } catch (Exception) { }
            Process?.Dispose();
        }
    }

    /// <summary>the drive's bytes as one stream, in order, from the step (each region's SHA-256 as the step computed it is kept for comparing)</summary>
    public sealed class RawDiskReader : Stream
    {
        readonly RawDiskSession s; readonly Func<bool> cancelled; byte[] cur; int pos; bool done; long read;
        public readonly List<(long k, string sha256, long bytes)> Regions = new List<(long, string, long)>();
        internal RawDiskReader(RawDiskSession s, Func<bool> cancelled) { this.s = s; this.cancelled = cancelled ?? (() => false); }
        public Dictionary<string, object> Result => s.FinalResult;

        bool Next()
        {
            var f = s.Channel.Take(250);
            if (f == null)
            {
                if (cancelled()) throw new OperationCanceledException();
                if (s.Channel.Ended) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_s_administrator_step_ended_before", "size", Engine.Units.Gb(read)));
                return false;
            }
            switch (f.Value.type)
            {
                case RawFrame.Data: cur = f.Value.payload; pos = 0; read += cur.Length; break;
                case RawFrame.Region: var j = RawFrame.P(f.Value.payload); Regions.Add((j.L("k"), j.S("sha256"), j.L("bytes"))); break;
                case RawFrame.Result:
                    done = true; s.Finished = true; s.FinalResult = RawFrame.P(f.Value.payload);
                    if (s.FinalResult?.L("code") != RawDiskExit.Done) throw new IOException(s.FinalResult?.S("text") ?? global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_s_administrator_step_stopped_reading"));
                    break;
            }
            return true;
        }

        public override int Read(byte[] b, int o, int c)
        {
            while (cur == null || pos >= cur.Length) { if (done) return 0; Next(); }
            int n = Math.Min(c, cur.Length - pos); Buffer.BlockCopy(cur, pos, b, o, n); pos += n; return n;
        }
        /// <summary>the rest of the conversation, up to the step's result (which must be that it finished)</summary>
        public Dictionary<string, object> Finish() { while (!done) Next(); return s.FinalResult; }

        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin so) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    public sealed class RawDiskWriteResult
    {
        /// <summary>complete | declined | refused | canceled (nothing written) | canceled-incomplete | stopped-incomplete | interrupted |
        /// written-not-checked | read-back-differs</summary>
        public string State, Text; public long Written, Checked; public List<long> BadRegions = new List<long>(); public DiskIdentity Identity; public int? ExitCode;
        public bool Ok => State == "complete";
        /// <summary>nothing was written to the drive (only for states where that is known)</summary>
        public bool NothingWritten => State == "declined" || State == "refused" || State == "canceled";
    }

    public static class RawDiskClient
    {
        /// <summary>how the step is started (tests: on a thread of this process with stand-in drives)</summary>
        internal static Func<string, IRawDiskLauncher> Launcher = kind => RunasRawDiskLauncher.Open(kind);
        /// <summary>this program's own file, which the step must also be</summary>
        internal static Func<string> Program = () => System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
        /// <summary>where request folders are made (null: the person's temporary folder)</summary>
        internal static string TempRoot;

        public static string DeclinedText(string kind) => kind == "read" ? global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.windows_did_not_give_administrator_permission") : global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.windows_did_not_give_administrator_permission_so_nothing");

        /// <summary>a whole-drive read, checked and ready for the go-ahead (RawDiskReader), or a session whose Refusal says why not</summary>
        public static RawDiskSession OpenRead(DiskIdentity target, long regionSize, IEnumerable<ProtectedPath> protect, Func<bool> cancelled)
            => Open(new RawDiskRequest { Kind = "read", Target = target, RegionSize = regionSize, Protect = (protect ?? Enumerable.Empty<ProtectedPath>()).Where(p => p?.Path != null).ToList() }, cancelled);

        public static RawDiskReader StartReading(RawDiskSession s, Func<bool> cancelled) { s.Go(); return new RawDiskReader(s, cancelled); }

        static NamedPipeServerStream NewServer(string name)
        {
            var ps = new PipeSecurity();
            ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            ps.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
            ps.SetAccessRuleProtection(true, false);
            return new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1 << 20, 1 << 20, ps);
        }

        /// <summary>the next message from the step within ms, or null (the step gone, ended, or silent that long)</summary>
        static (byte type, byte[] payload)? Next(RawDiskSession s, int ms, Func<bool> cancelled)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until)
            {
                var f = s.Channel.Take(250);
                if (f != null) return f;
                if (s.Channel.Ended || cancelled()) return null;
            }
            return null;
        }

        internal static RawDiskSession Open(RawDiskRequest req, Func<bool> cancelled)
        {
            var s = new RawDiskSession(); cancelled = cancelled ?? (() => false);
            req.OperationId = Guid.NewGuid().ToString("N"); req.Nonce = Hex.Of(RawFrame.Random32()); req.Pipe = "ccs-raw-disk-" + Guid.NewGuid().ToString("N");
            req.WindowPid = System.Diagnostics.Process.GetCurrentProcess().Id; req.WindowProgram = Program(); req.CreatedUtc = DateTime.UtcNow;
            var problems = req.Problems(); if (problems.Count > 0) { s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_could_not_make_a_usable", "list", string.Join("; ", problems)); return s; }
            IRawDiskLauncher launcher;
            try { launcher = Launcher(req.Kind); } catch (GateClosedException ex) { s.Refusal = ex.Text; return s; }
            string file, sha;
            try { s.Server = NewServer(req.Pipe); (file, sha) = RawDiskRequestFile.Write(req, TempRoot); s.RequestFolder = Path.GetDirectoryName(file); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_could_not_prepare_its_administrator", "error", ex.Message); return s; }
            try { s.Process = launcher.Start(RawDiskHost.Flag + " \"" + file + "\" " + sha); }
            catch (ElevationCanceledException) { s.Declined = true; s.Refusal = DeclinedText(req.Kind); return s; }
            catch (Win32Exception ex) { s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.workbench_could_not_start_its_administrator", "error", ex.Message); return s; }
            // the step's connection, from the process Windows started and no other
            var ar = s.Server.BeginWaitForConnection(null, null); var until = DateTime.UtcNow.AddSeconds(90);
            while (!ar.AsyncWaitHandle.WaitOne(250))
            {
                if (s.Process.HasExited) { s.ExitCode = s.Process.ExitCode; s.Refusal = RawDiskExit.Text(s.Process.ExitCode); s.Finished = true; return s; }
                if (cancelled()) { s.Canceled = true; s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.canceled_before_the_drive_was_opened"); return s; }
                if (DateTime.UtcNow > until) { s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_s_administrator_step_did_not"); return s; }
            }
            try { s.Server.EndWaitForConnection(ar); } catch (IOException ex) { s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.connection_to_workbench_s_administrator_step", "error", ex.Message); return s; }
            if (!N.GetNamedPipeClientProcessId(s.Server.SafePipeHandle, out int pid) || pid != s.Process.Id) { s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.program_other_than_workbench_s_administrator"); return s; }
            s.Channel = new FrameChannel(s.Server);
            var mine = RawFrame.Random32(); s.Channel.Send(RawFrame.Challenge, mine);
            var hello = Next(s, 30000, cancelled); var hj = hello?.type == RawFrame.Hello ? RawFrame.P(hello.Value.payload) : null;
            if (hj == null && cancelled()) { s.Canceled = true; s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.canceled_before_the_drive_was_opened"); return s; }
            if (hj == null || hj.S("operation_id") != req.OperationId || !RawFrame.Same(hj.S("proof"), RawFrame.Proof(req.Nonce, "helper", req.OperationId, mine)) || !Hex.IsHex(hj.S("challenge"), 64))
            {
                s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_could_not_confirm_that_its");
                if (hj == null && s.Process.WaitForExit(3000)) { s.ExitCode = s.Process.ExitCode; s.Refusal += " " + RawDiskExit.Text(s.Process.ExitCode); }
                return s;
            }
            var theirs = Enumerable.Range(0, 32).Select(i => Convert.ToByte(hj.S("challenge").Substring(2 * i, 2), 16)).ToArray();
            s.Channel.Send(RawFrame.Accept, RawFrame.J(new JObj { { "proof", RawFrame.Proof(req.Nonce, "window", req.OperationId, theirs) } }));
            var ready = Next(s, 180000, cancelled);
            if (ready?.type == RawFrame.Result)
            {
                var r = RawFrame.P(ready.Value.payload); s.Finished = true;
                s.Refusal = r?.S("text") ?? global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_s_administrator_step_refused_so"); s.RefusalKind = r?.S("refusal") ?? r?.S("state");
                return s;
            }
            if (ready?.type != RawFrame.Ready)
            {
                if (cancelled()) { s.Canceled = true; s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.canceled_before_the_drive_was_opened"); return s; }
                s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_s_administrator_step_stopped_before"); return s;
            }
            var rj = RawFrame.P(ready.Value.payload);
            s.Identity = DiskIdentity.FromJson(rj?.O("identity")); s.Consistent = rj?.B("consistent") ?? false;
            foreach (var v in rj?.A("volumes") ?? new List<object>()) { var dv = DiskVolume.FromJson(v as Dictionary<string, object>); if (dv != null) s.Volumes.Add(dv); }
            foreach (var v in rj?.A("not_locked") ?? new List<object>()) if (v is string t) s.NotLocked.Add(t);
            var d = req.Target.Differs(s.Identity);
            if (d != null) { s.Refusal = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.drive_the_administrator_step_opened_is", "value", d); s.Cancel(); return s; }
            return s;
        }

        /// <summary>a whole drive image written onto the drive, read back by the step, and the result as it happened. beforeGo runs just
        /// before the go-ahead (the operation record says "writing" from then on).</summary>
        public static RawDiskWriteResult Write(DiskIdentity target, RawImagePlan image, IEnumerable<ProtectedPath> protect, Func<bool> cancelled, Action<string, long, long> progress, Action beforeGo)
        {
            var w = new RawDiskWriteResult(); cancelled = cancelled ?? (() => false);
            string Of(long n) => Engine.Units.Gb(n);
            using (var s = Open(new RawDiskRequest { Kind = "write", Target = target, Image = image, Protect = (protect ?? Enumerable.Empty<ProtectedPath>()).Where(p => p?.Path != null).ToList() }, cancelled))
            {
                w.ExitCode = s.ExitCode; w.Identity = s.Identity;
                if (s.Refusal != null)
                {
                    w.State = s.Declined ? "declined" : s.Canceled ? "canceled" : "refused";
                    w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.nothing_was_written_to_the_drive", "contains", (s.Refusal.Contains("Nothing was written") || s.Refusal.Contains("nothing was written") || s.Refusal.Contains("nothing was read or written") ? "yes" : "no"), "refusal", s.Refusal);
                    return w;
                }
                if (cancelled()) { w.State = "canceled"; w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.canceled_before_anything_was_written_nothing"); return w; }
                beforeGo?.Invoke();
                try { s.Go(); }
                catch (IOException)
                {   // the step ended as it was told to start: whether it began is not known, so the drive is not called unchanged
                    w.State = "interrupted"; w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_s_administrator_step_ended_just");
                    return w;
                }
                bool cancelSent = false;
                while (true)
                {
                    if (!cancelSent && cancelled()) { s.Cancel(); cancelSent = true; }
                    var f = s.Channel.Take(250);
                    if (f == null)
                    {
                        if (s.Channel.Ended)
                        {
                            if (s.Process.WaitForExit(5000)) w.ExitCode = s.Process.ExitCode;
                            w.State = "interrupted";
                            w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_s_administrator_step_ended_before_it_said", "written", (w.Written > 0 ? "yes" : "no"), "written_2", (w.Written > 0) ? (object)(Of(w.Written)) : null, "of_2", (w.Written > 0) ? (object)(Of(image.ImageBytes)) : null);
                            return w;
                        }
                        continue;
                    }
                    if (f.Value.type == RawFrame.Progress)
                    {
                        var j = RawFrame.P(f.Value.payload); var phase = j?.S("phase");
                        if (phase == "write") w.Written = j.L("done", w.Written); else if (phase == "readback") w.Checked = j.L("done", w.Checked);
                        progress?.Invoke(phase, j?.L("done") ?? 0, j?.L("total") ?? 0);
                        continue;
                    }
                    if (f.Value.type != RawFrame.Result) continue;
                    var r = RawFrame.P(f.Value.payload); s.Finished = true;
                    var state = r?.S("state"); w.Written = r?.L("written", w.Written) ?? w.Written; w.Checked = r?.L("checked", w.Checked) ?? w.Checked;
                    foreach (var b in r?.A("bad_regions") ?? new List<object>()) w.BadRegions.Add(Convert.ToInt64(b, CultureInfo.InvariantCulture));
                    if (s.Process.WaitForExit(10000)) w.ExitCode = s.Process.ExitCode;
                    var why = r?.S("text") ?? "";
                    switch (state)
                    {
                        case "done": w.State = "complete"; w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.drive_image_was_written_and_read"); break;
                        case "canceled" when w.Written == 0: w.State = "canceled"; w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.canceled_before_anything_was_written_nothing"); break;
                        case "canceled":
                        case "canceled-incomplete": w.State = "canceled-incomplete"; w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.canceled_while_writing_after_of_the", "of", Of(w.Written), "of_2", Of(image.ImageBytes)); break;
                        case "stopped-incomplete": w.State = "stopped-incomplete"; w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.writing_stopped_after_of_the_drive", "of", Of(w.Written), "of_2", Of(image.ImageBytes), "why", why.TrimEnd('.')); break;
                        case "written-not-checked": w.State = "written-not-checked"; w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.do_not_rely_on_the_drive", "why", why.TrimEnd('.')); break;
                        case "read-back-differs": w.State = "read-back-differs"; w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.image_was_written_but_regions_read", "count", w.BadRegions.Count); break;
                        default: w.State = "interrupted"; w.Text = global::CcsBackup.L10n.Msg.T("workbench.raw_disk_client.workbench_s_administrator_step_stopped_while", "why", why.TrimEnd('.')); break;
                    }
                    return w;
                }
            }
        }
    }
}
