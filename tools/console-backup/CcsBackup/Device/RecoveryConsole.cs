// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The console as the engine sees it during a recovery session: the fixed ccsbr verbs (tools/console-backup/ram/ccsbr) over a console
// shell (clovershell on a real console; SimulatedConsole on the PC). The engine never builds shell text from anything but these verbs
// and a target name checked against the fixed list, and never sends a path or a device. A backup session cannot write: Write refuses
// before anything is sent unless the session was opened for a restore or a preparation, the matching boundary in Gate is open (or the
// console is simulated) and the operation's WriteAuthority admits this exact target. Every read is checked end to end: the bytes the PC
// received (count, MD5, SHA-256) against the console's own count and MD5 of the same pass, and the exit status of the source.
using CcsWorker.Shell;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsBackup.Device
{
    public enum SessionProfile { Backup, Restore, Prepare, Rescue, Files }

    public sealed class StartupRead
    {
        public string State, Cmdline, Md5, Why;
        public bool Ok => State == "ok";
        /// <summary>the reason in plain words, after "The console's startup software ..."</summary>
        public string Text => State == "read-failed" ? global::CcsBackup.L10n.Msg.T("workbench.recovery_console.could_not_be_read_in_full", "why", global::CcsBackup.L10n.Msg.Reason(Why)) : State == "size" ? global::CcsBackup.L10n.Msg.T("workbench.recovery_console.read_back_with_a_size_no", "why", global::CcsBackup.L10n.Msg.Reason(Why))
            : State == "header" ? global::CcsBackup.L10n.Msg.T("workbench.recovery_console.read_back_without_a_valid_startup", "why", global::CcsBackup.L10n.Msg.Reason(Why)) : global::CcsBackup.L10n.Msg.T("workbench.recovery_console.was_read");
    }

    public sealed class ReadResult
    {
        public string Target; public long Bytes = -1; public string Sha256, Md5; public uint Crc;
        public string ConsoleMd5; public long ConsoleBytes = -1; public int SourceStatus = -1, TeeStatus = -1, ExitCode = -1; public long Expected = -1;
        public string Problem;
        public bool Ok => Problem == null;
    }

    public sealed class WriteResult { public string Target; public bool Ok; public bool Began; public string Line, Problem; public string ReadbackMd5; }

    /// <summary>What a restore or preparation has been admitted to write, and whether its boundary is open now. Revoke stops every later
    /// write (the first failure revokes it: there is never a second attempt in the same operation).</summary>
    public sealed class WriteAuthority
    {
        readonly string[] targets; readonly Func<bool> boundaryOpen; readonly string boundaryText;
        public readonly string PlanDigest, Hwid; public bool Revoked { get; private set; } public string RevokedWhy { get; private set; }
        public WriteAuthority(string planDigest, string hwid, string[] targets, Func<bool> boundaryOpen, string boundaryText)
        { PlanDigest = planDigest; Hwid = hwid; this.targets = targets ?? new string[0]; this.boundaryOpen = boundaryOpen; this.boundaryText = boundaryText; }
        public void Revoke(string why) { if (!Revoked) { Revoked = true; RevokedWhy = why; } }
        public void Require(string target, string hwid)
        {
            if (boundaryOpen == null || !boundaryOpen()) throw new GateClosedException(boundaryText ?? Gate.RestoreText, "write " + target);
            if (Revoked) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.writing_stopped_after_an_earlier_problem", "revoked_why", RevokedWhy));
            if (!targets.Contains(target)) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.reviewed_plan_does_not_include_writing", "target", target));
            if (!ConsoleIdentity.SameConsole(hwid, Hwid)) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.connected_console_is_not_the_one"));
        }
    }

    /// <summary>The console program answered that the console's POWER switch was turned off (ram/ccsbr status 75; ram/ccs-power then
    /// turns the console off, on purpose). For whatever was running it is an input/output failure (a backup being read stays incomplete),
    /// but it is never reported as a lost connection.</summary>
    public sealed class ConsolePowerOffException : IOException
    {
        public static string Text => global::CcsBackup.L10n.Msg.T("workbench.recovery_console.switched_off");
        public ConsolePowerOffException() : base(Text) { }
    }

    public sealed partial class RecoveryConsole   // (Community Mods' steps: CommunityConsole.cs)
    {
        public const string Helper = "/ccs/bin/ccsbr";
        public static readonly string[] Targets = { "boot0", "boot1", "boot2", "boot2-68", "nand", "nanda", "nandb", "nandc", "nandd", "nande", "phy", "parttable" };
        public static readonly string[] WriteTargets = { "boot2", "boot2-68", "nanda", "nandb", "nandc", "nandd", "nande" };
        public static readonly string[] Cards = { "starting", "connected", "reading", "writing", "done", "stopped", "restarting" };
        public const int ReadSilenceMs = 120000, WriteSilenceMs = 600000;

        readonly IConsoleShell shell;
        public readonly SessionProfile Profile;
        public readonly bool Simulated;
        /// <summary>this connection to the console program; a reconnection is a new session (what a plan captured belongs to its session)</summary>
        public readonly string SessionId = Guid.NewGuid().ToString("N");
        public string Hwid { get; private set; }
        /// <summary>the console program's own image (its "image" line: profile, format and build, no console's identity), once identified</summary>
        public string Image { get; private set; }

        public RecoveryConsole(IConsoleShell shell, SessionProfile profile, bool simulated)
        { this.shell = shell ?? throw new ArgumentNullException(nameof(shell)); Profile = profile; Simulated = simulated; }

        /// <summary>this same connection under the profile of the console program identified on it (RecoverySessions.AwaitEntry: a program
        /// found already running is represented by its own image's profile, never by the one the request was going to start); its identity
        /// read stays with it</summary>
        public RecoveryConsole Running(SessionProfile profile) => profile == Profile ? this : new RecoveryConsole(shell, profile, Simulated) { Hwid = Hwid, Image = Image, Power = Power, PowerNoted = PowerNoted, Stop = Stop, SilenceCap = SilenceCap };

        public string Kind => shell.Kind;
        public bool IsOnline => shell.IsOnline;
        /// <summary>the USB call of this connection that did not return (its link is lost; Windows may still have the call pending), or null</summary>
        public string Stuck => (shell as ClovershellShell)?.Stuck;
        /// <summary>after Disconnect: whether the device is released (a USB call still pending in Windows keeps it until Windows ends it)</summary>
        public bool Released => !(shell is ClovershellShell c) || c.Released;

        // ---- the automatic part of opening a session (RecoverySessions.AwaitEntry: the hand-over and a program found running) ----
        /// <summary>while set: a request that may be ended part way (Identify, and the hand-over's files into the console's RAM: nothing on
        /// the console's storage is written by them) also ends as soon as this gives a reason ("cancel", "stalled", "deadline"); the
        /// command is ended on the console and ShellStoppedException carries the reason. Never for a request that changes the console's
        /// storage, its hold, its release, the end of the session or the hand-over's start. It is also each of those requests' admission
        /// check, and the hand-over start's: asked at the moment the request would be sent (after any wait for the right to send), and a
        /// reason then means the request is not sent at all (ShellStoppedException, Sent false). The start, once sent, is never ended
        /// from here.</summary>
        internal Func<string> Stop;
        /// <summary>while set (not 0): the longest silence any request of this connection may have, when its own is longer</summary>
        internal int SilenceCap;

        static void CheckTarget(string t, string[] list) { if (!list.Contains(t)) throw new ArgumentException("not a console target: " + t); }

        // ---- the console's POWER switch (ram/ccs-power watches it; ram/ccsbr's POWER switch section; ram/ccs-work) ----
        /// <summary>the status every ccsbr request but card, hold, release and finish ends with once the console was switched off and no
        /// change is under way; finish, a refused hold and a step refused before it began end with it too</summary>
        public const int PowerOffStatus = 75;
        /// <summary>the one answer that grants a hold: with status 0, exactly this line and its line ending (the console program's own:
        /// one line feed), nothing before it, nothing after it and nothing in between</summary>
        public const string HoldGranted = "result hold ok";
        /// <summary>the one answer that confirms a restart at the end of a session (Finish), read the same way</summary>
        public const string FinishRestarting = "restarting";
        /// <summary>the console program's whole answer is exactly this one line: the words and one line feed. Added spaces, blank lines,
        /// a carriage return, other characters or other lines are a different answer</summary>
        static bool IsExactly(string answer, string line) => answer != null && answer == line + "\n";
        /// <summary>an answer as it is shown in a reason: its lines side by side, with what is not plain text made visible (a tab, a
        /// carriage return), quotation marks around an answer that begins or ends with a space or an empty line, and a note when its
        /// last line was not ended</summary>
        static string Shown(string answer)
        {
            var t = answer ?? ""; bool ended = t.EndsWith("\n", StringComparison.Ordinal); if (ended) t = t.Substring(0, t.Length - 1);
            var sb = new StringBuilder();
            foreach (var c in t) { if (c == '\n') sb.Append(" / "); else if (c == '\r') sb.Append("\\r"); else if (c == '\t') sb.Append("\\t"); else sb.Append(char.IsControl(c) ? ' ' : c); }
            var said = sb.ToString(); if (said.Length > 160) said = said.Substring(0, 160);
            if (said.Length > 0 && (said[0] == ' ' || said[said.Length - 1] == ' ')) said = "\"" + said + "\"";
            return said.Length > 0 && !ended ? global::CcsBackup.L10n.Msg.T("workbench.recovery_console.answer_cut", "answer", said) : said;
        }
        /// <summary>how long a granted hold stands before the console is asked again (on the console a hold lasts until release, or ten
        /// minutes without a step while the console is switched off)</summary>
        public const int HoldRefreshMs = 60000;
        /// <summary>the console program answered that the console was switched off: it turns itself off, and nothing more is asked of it</summary>
        public bool PowerOff { get; private set; }
        /// <summary>what the console program last said about the console's POWER switch (its "power" line in identify, its answer to
        /// "ccsbr power", its "switched off" to a request), or that it could not be asked. It is kept and passed on as the console
        /// said it; it decides nothing here (PowerOff alone says the console turns itself off)</summary>
        public PowerWatch Power { get; private set; } = PowerWatch.None;
        /// <summary>told whenever that answer changes (the same words again are not a change)</summary>
        public Action<PowerWatch> PowerNoted;
        void Note(PowerWatch p) { if (p == null || Power.Same(p)) return; Power = p; try { PowerNoted?.Invoke(p); } catch { } }
        DateTime heldUtc = DateTime.MinValue, askedUtc = DateTime.MinValue; bool askFailed, holdSent;

        static bool Says(Stream s, string words) { var m = s as MemoryStream; return m != null && m.Length <= 100000 && Encoding.UTF8.GetString(m.ToArray()).Contains(words); }
        static string[] AnswerLines(string t) => (t ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        /// <summary>the console's own words for "switched off" on stdout: a refused hold or step ("result NAME refused power-off") or the
        /// end of the session ("result finish power-off"), each a whole line</summary>
        static bool SaysOff(Stream s)
        {
            var m = s as MemoryStream; if (m == null || m.Length > 100000) return false;
            return AnswerLines(Encoding.UTF8.GetString(m.ToArray())).Any(l => l == "result finish power-off" || Regex.IsMatch(l, "^result [^ ]{1,200} refused power-off$"));
        }

        /// <summary>one request to a console program. The console's "switched off" answer (status 75 with its own words) is
        /// ConsolePowerOffException, never a read error or a lost connection; status 75 without those words is an ordinary status</summary>
        int Ask(string command, Stream stdin, Stream stdout, Stream stderr, int silenceMs, bool stoppable = false, bool kept = false)
        {
            if (SilenceCap > 0 && (silenceMs <= 0 || silenceMs > SilenceCap)) silenceMs = SilenceCap;
            var stop = stoppable ? Stop : null;
            // (the automatic part's requests, the hand-over's start and the automatic part's one request to end the program it found:
            // admitted only while Stop gives no reason at the moment of sending, under the link's write lock. kept: once sent, no stop,
            // and its silence ends nothing on the console)
            var admit = stoppable || kept ? Stop : null;
            int code;
            if ((admit != null || kept) && shell is IStoppableShell ss) code = ss.Execute(command, stdin, stdout, stderr, silenceMs, stop, admit, kept);
            else
            {
                var why = admit?.Invoke();
                if (why != null) throw new ShellStoppedException(why, global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.stopped", "reason", why), false);
                code = shell.Execute(command, stdin, stdout, stderr, silenceMs);
            }
            if (code == PowerOffStatus && (Says(stderr, "the console was switched off") || SaysOff(stdout))) { PowerOff = true; heldUtc = DateTime.MinValue; Note(Power.Requested()); throw new ConsolePowerOffException(); }
            return code;
        }

        /// <summary>one request that changes the console (ccsbr write, or a step of ccsprep, ccsrescue, ccsfiles, ccsdev or ccscomm). A
        /// connection that fails here leaves no hold to rely on: the console is asked again before anything else is written</summary>
        int Change(string command, Stream stdin, Stream stdout, Stream stderr)
        {
            try { return Ask(command, stdin, stdout, stderr, WriteSilenceMs); }
            catch { heldUtc = DateTime.MinValue; throw; }
        }

        /// <summary>Before a write: the console keeps itself on until Release (or Finish), whatever its POWER switch does meanwhile (ccsbr
        /// hold). The hold is granted, and granted again when the console is asked again (after HoldRefreshMs, or once the connection
        /// was in doubt), only by this session's console program answering with status 0 and exactly the one line HoldGranted
        /// (IsExactly). Anything else grants nothing and leaves nothing granted earlier standing: a refusal, another answer or none, the
        /// words with anything added (a space, an empty line, another line), an answer that does not come in time, a connection that
        /// fails. why is then what happened; it is the "switched off" text only when the console itself said so (status 75 with its
        /// own words).</summary>
        bool Hold(out string why)
        {
            why = null;
            if (PowerOff) { heldUtc = DateTime.MinValue; why = ConsolePowerOffException.Text; return false; }
            var age = (DateTime.UtcNow - heldUtc).TotalMilliseconds;
            if (heldUtc != DateTime.MinValue && age >= 0 && age < HoldRefreshMs && shell.IsOnline) return true;
            heldUtc = DateTime.MinValue; holdSent = true;
            string t; int code;
            try { t = Text("hold", null, 10000, out code); }
            catch (ConsolePowerOffException ex) { why = ex.Message; return false; }
            catch (Exception ex) { why = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.hold_no_answer", "error", ex.Message); return false; }
            if (code == 0 && IsExactly(t, HoldGranted)) { heldUtc = DateTime.UtcNow; return true; }
            var said = Shown(t);
            why = said.Length == 0 ? global::CcsBackup.L10n.Msg.T("workbench.recovery_console.hold_no_words", "code", code.ToString(CultureInfo.InvariantCulture))
                : global::CcsBackup.L10n.Msg.T("workbench.recovery_console.hold_refused", "answer", said, "code", code.ToString(CultureInfo.InvariantCulture));
            return false;
        }

        /// <summary>null when the write may go on; otherwise its refused result, with the reason the hold was not granted. Nothing was
        /// sent for this step, and nothing more is written in this operation (what was written before it stays as reported).</summary>
        WriteResult NotHeld(string target, WriteAuthority authority)
        {
            if (Hold(out var why)) return null;
            authority.Revoke(target + ": " + why);
            return new WriteResult { Target = target, Problem = why };
        }

        /// <summary>a step the console refused before it began because it was switched off (Ask): nothing was written by it</summary>
        static WriteResult Off(WriteResult wr, string target, WriteAuthority authority, ConsolePowerOffException ex) { authority.Revoke(target + ": " + ex.Message); wr.Problem = ex.Message; return wr; }

        /// <summary>After an operation's last step: its hold is over (ccsbr release; sent whenever a hold was asked for in this
        /// operation, also one whose answer never came). True when the console was switched off meanwhile (it turns itself off once no
        /// step that changes it, and nothing such a step started, is left).</summary>
        public bool Release()
        {
            heldUtc = DateTime.MinValue;
            if (!holdSent || PowerOff) { holdSent = false; return PowerOff; }
            holdSent = false;
            try { var t = Text("release", null, 10000, out var code); if (code == 0 && AnswerLines(t).Contains("result release ok power-off")) { PowerOff = true; Note(Power.Requested()); } } catch { }
            return PowerOff;
        }

        /// <summary>While the PC waits for the person: was the console switched off? (ccsbr power, at most every two seconds; the console
        /// program then turns the console off.) Any other answer is "no", and a connection that does not answer is not asked again.
        /// What the console program answers about its switch is kept (Power): its own words when it answered as itself, "unknown"
        /// when it answered with another status or the connection did not answer. Neither of those is ever "switched off".</summary>
        public bool SwitchedOff()
        {
            if (PowerOff) return true;
            if (askFailed || (DateTime.UtcNow - askedUtc).TotalSeconds < 2) return false;
            askedUtc = DateTime.UtcNow;
            var took = System.Diagnostics.Stopwatch.StartNew();
            try { var t = Text("power", null, 10000, out var code); Note(code == 0 ? PowerWatch.Parse(t) : PowerWatch.NotKnown("status")); }
            catch (ConsolePowerOffException) { }
            // (no answer: asked once and not again; kept is only which wait ended it and how long it took, PowerWatch.CauseOf)
            catch (Exception ex) { askFailed = true; Note(PowerWatch.NoAnswer(PowerWatch.CauseOf(ex, Stuck), took.ElapsedMilliseconds)); }
            return PowerOff;
        }

        string Text(string verb, string arg, int silenceMs, out int code, bool stoppable = false, bool kept = false)
        {
            var o = new MemoryStream(); var e = new MemoryStream();
            code = Ask(Helper + " " + verb + (arg == null ? "" : " " + arg), null, o, e, silenceMs, stoppable, kept);
            if (o.Length > 1000000) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_s_answer_was_unexpectedly_large"));
            return Encoding.UTF8.GetString(o.ToArray());
        }

        public ConsoleIdentity Identify()
        {
            var t = Text("identify", null, ReadSilenceMs, out var code, stoppable: true);
            if (code != 0) throw new ConsoleRefusedException("unreadable", global::CcsBackup.L10n.Msg.T("workbench.recovery_console.console_s_identity_could_not_be", "code", code.ToString()));
            var id = ConsoleIdentity.Parse(t); Hwid = id.Hwid; Image = id.Image;
            if (id.Raw.ContainsKey("power")) Note(PowerWatch.Parse(id.Get("power")));   // the console program's own line; a program that has none says nothing about its switch here
            return id;
        }

        /// <summary>Streams one target into sink (hashing it on the way); then compares the PC's count and MD5 with the console's.</summary>
        public ReadResult Read(string target, Stream sink, long expected, Action<long> progress, Func<bool> cancelled)
        {
            CheckTarget(target, Targets);
            var r = new ReadResult { Target = target, Expected = expected };
            var h = new HashingSink(sink, progress, cancelled); var err = new MemoryStream();
            try { r.ExitCode = Ask(Helper + " read " + target, null, h, err, ReadSilenceMs); }
            catch (ShellLostException) when (cancelled != null && cancelled()) { throw new OperationCanceledException("canceled"); }
            h.Finish(); r.Bytes = h.Count; r.Sha256 = h.Sha256; r.Md5 = h.Md5; r.Crc = h.Crc;
            var sum = Text("sum", target, ReadSilenceMs, out var sc);
            var m = Regex.Match(sum.Trim(), "^([0-9a-f]{32}|none) ([0-9]{1,15}) ([0-9]{1,3}) ([0-9]{1,3})$");
            if (sc != 0 || !m.Success) { r.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.console_did_not_report_its_own", "target", target); return r; }
            r.ConsoleMd5 = m.Groups[1].Value; r.ConsoleBytes = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            r.SourceStatus = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture); r.TeeStatus = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            if (r.ExitCode != 0 || r.SourceStatus != 0 || r.TeeStatus != 0) r.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.console_reported_a_read_error_for", "target", target, "exit_code", r.ExitCode.ToString(), "source_status", r.SourceStatus.ToString(), "tee_status", r.TeeStatus.ToString());
            else if (r.ConsoleBytes != r.Bytes) r.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.pc_received_bytes_of_but_the", "bytes", r.Bytes.ToString(), "target", target, "console_bytes", r.ConsoleBytes.ToString());
            else if (r.ConsoleMd5 != r.Md5) r.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.bytes_of_the_pc_received_differ", "target", target);
            else if (expected >= 0 && r.Bytes != expected) r.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.has_bytes_were_expected", "target", target, "bytes", r.Bytes.ToString(), "expected", expected.ToString());
            return r;
        }

        public static readonly string[] RangeTargets = { "nanda", "nandb", "nandc", "nandd", "nande" };
        public const int RangeMax = 16 * 1024 * 1024;

        /// <summary>Console Browser: length bytes of a logical storage part from offset (both multiples of 4096, at most 16,777,216 bytes),
        /// checked end to end as a whole read is (the console's own count and MD5 of the same pass). Reads only, in any session.</summary>
        public ReadResult ReadRange(string target, long offset, int length, Stream sink, Func<bool> cancelled)
        {
            CheckTarget(target, RangeTargets);
            if (offset < 0 || offset % 4096 != 0 || length <= 0 || length % 4096 != 0 || length > RangeMax) throw new ArgumentException("bad range");
            var r = new ReadResult { Target = target, Expected = length };
            var h = new HashingSink(sink, null, cancelled); var err = new MemoryStream();
            r.ExitCode = Ask(Helper + " range " + target + " " + offset.ToString(CultureInfo.InvariantCulture) + " " + length.ToString(CultureInfo.InvariantCulture), null, h, err, ReadSilenceMs);
            h.Finish(); r.Bytes = h.Count; r.Sha256 = h.Sha256; r.Md5 = h.Md5;
            var sum = Text("sum", target, ReadSilenceMs, out var sc);
            var m = Regex.Match(sum.Trim(), "^([0-9a-f]{32}|none) ([0-9]{1,15}) ([0-9]{1,3}) ([0-9]{1,3})$");
            if (sc != 0 || !m.Success) { r.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.console_did_not_report_its_own", "target", target); return r; }
            r.ConsoleMd5 = m.Groups[1].Value; r.ConsoleBytes = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            r.SourceStatus = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture); r.TeeStatus = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            if (r.ExitCode != 0 || r.SourceStatus != 0 || r.TeeStatus != 0) r.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.console_reported_a_read_error_for_2", "target", target);
            else if (r.ConsoleBytes != r.Bytes || r.ConsoleMd5 != r.Md5) r.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.bytes_of_the_pc_received_differ", "target", target);
            else if (r.Bytes > length) r.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.more_bytes_than_asked_for");
            return r;
        }

        /// <summary>The console reads the target again on its own (nothing is sent): its MD5 and byte count.</summary>
        public (string md5, long bytes, bool ok) Digest(string target)
        {
            CheckTarget(target, Targets);
            var t = Text("digest", target, WriteSilenceMs, out var code).Trim().Split('\n').LastOrDefault() ?? "";
            var m = Regex.Match(t.Trim(), "^([0-9a-f]{32}|none) ([0-9]{1,15}) ([0-9]{1,3}) ([0-9]{1,3})$");
            if (!m.Success) return (null, -1, false);
            return (m.Groups[1].Value, long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), code == 0 && m.Groups[3].Value == "0" && m.Groups[4].Value == "0");
        }

        /// <summary>Writes exactly size bytes of source onto target (restore and preparation sessions only); the console checks what it
        /// received, writes once and reads the target back. Any failure revokes the authority: nothing more is written.</summary>
        public WriteResult Write(string target, Stream source, long size, string md5, WriteAuthority authority)
        {
            if (Profile != SessionProfile.Restore && Profile != SessionProfile.Prepare) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.this_session_cannot_write_to_the"));
            CheckTarget(target, WriteTargets);
            if (authority == null) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.no_write_was_admitted"));
            authority.Require(target, Hwid);
            if (!Hex.IsHex(md5, 32) || size < 0) throw new ArgumentException("bad write request");
            var off = NotHeld(target, authority); if (off != null) return off;
            var wr = new WriteResult { Target = target };
            var o = new MemoryStream(); var e = new MemoryStream();
            int code;
            try { code = Change(Helper + " write " + target + " " + size.ToString(CultureInfo.InvariantCulture) + " " + md5, new LimitedStream(source, size), o, e); }
            catch (ConsolePowerOffException ex) { return Off(wr, target, authority, ex); }   // refused before anything was written
            catch (Exception ex) { authority.Revoke(target + ": " + ex.Message); wr.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.connection_ended_while_was_being_written", "target", target, "error", ex.Message); wr.Began = true; return wr; }
            var lines = Encoding.UTF8.GetString(o.ToArray()).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            wr.Began = lines.Any(l => l == "began " + target);
            wr.Line = lines.LastOrDefault(l => l.StartsWith("result " + target + " "));
            var m = Regex.Match(wr.Line ?? "", "^result " + Regex.Escape(target) + " ok ([0-9a-f]{32}) ([0-9]+)$");
            wr.Ok = code == 0 && m.Success && m.Groups[1].Value == md5 && m.Groups[2].Value == size.ToString(CultureInfo.InvariantCulture);
            if (wr.Ok) wr.ReadbackMd5 = m.Groups[1].Value;
            else { wr.Problem = wr.Line ?? (global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_result_from_the_console_status", "code", code.ToString())); authority.Revoke(target + ": " + wr.Problem); }
            return wr;
        }

        static string Md5Hex(byte[] b) { using (var h = System.Security.Cryptography.MD5.Create()) return Hex.Of(h.ComputeHash(b)); }

        /// <summary>the arguments each ccsprep step takes: MD5s the PC reviewed (m), byte counts (n), a CCS install-method package name (p)
        /// and its SHA-256 (s), a CCS HOME copy name (c) and the copy it replaces (q: a copy name or "absent"); unlist names one to three
        /// packages in order; nstart takes DEFAULT (native, ccs-home, or another option the console lists, kept as its own default), CHOOSER (always|never), HOME (on|off), SELECTION (default|last) and
        /// TIMEOUT (0-99 seconds); nmadd and nmdrop take a community menu's choice id (i), its hakchi package (k), its program as a console
        /// path under hakchi's overlay (r) and its label as base64 (b); ashut has its own form (AshutOk: the console's Auto-Shutdown, the
        /// menu's own save with its first-Settings flag and the note of the choice, each kept or written); ret-stage also sends exactly that
        /// many bytes of input (the console's own bootloader from its snapshot), ashut the new save when it sets the flag</summary>
        static readonly System.Collections.Generic.Dictionary<string, string> StepArgs = new System.Collections.Generic.Dictionary<string, string>
        { { "files", "" }, { "uboot", "" }, { "slot68", "" }, { "kernel", "" }, { "ret-stage", "nm" }, { "ret-kernel", "m" }, { "ret-uboot", "mm" }, { "ret-files", "" }, { "ret-table", "" }, { "method", "ps" }, { "unlist", "p" }, { "rput", "ins" }, { "rimport", "isnb" }, { "rdrop", "is" },
          { "hput", "cnsn" }, { "huse", "cq" }, { "hdrop", "cc" }, { "nstart", "dholt" }, { "nmadd", "ikrb" }, { "nmdrop", "ik" }, { "ashut", "*" } };

        /// <summary>One step of ram/ccsprep (preparation sessions only): a first-time preparation step, or a Return to Original Software
        /// step with the MD5s the PC reviewed (ret-kernel: what it replaces; ret-uboot: what it replaces and what it writes; ret-stage: the
        /// size and MD5 of input); admitted by the authority for this console.</summary>
        public WriteResult PrepStep(string step, WriteAuthority authority, string[] args = null, byte[] input = null)
        {
            if (Profile != SessionProfile.Prepare) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.only_a_preparation_session_prepares_a"));
            if (!Engine.Preparation.Order.Contains(step) && !Engine.ReturnEngine.Order.Contains(step) && !Engine.Methods.Steps.Contains(step) && !Engine.FirmwareEngine.Steps.Contains(step) && !Engine.HomePackage.Steps.Contains(step) && !Engine.CommunityMenus.Steps.Contains(step) || !StepArgs.TryGetValue(step, out var shape)) throw new ArgumentException("not a preparation step: " + step);
            args = args ?? new string[0];
            if (step == "unlist" ? !(args.Length >= 1 && args.Length <= 3 && Array.TrueForAll(args, Engine.Methods.IsPackage)) : step == "ashut" ? !AshutOk(args) : !ArgsOk(shape, args)) throw new ArgumentException("bad step request");
            if (step == "ret-stage" ? input == null || input.LongLength.ToString(CultureInfo.InvariantCulture) != args[0] || Md5Hex(input) != args[1]
                : step == "ashut" ? (args[8] == "0" ? input != null : input == null || input.LongLength.ToString(CultureInfo.InvariantCulture) != args[8] || Engine.MenuSave.Sha(input) != args[6])
                : input != null) throw new ArgumentException("bad step input");
            if (step == "rput" || step == "hput") throw new ArgumentException(step + " takes its bytes from a stream (PrepStepStream)");
            return PrepRun(step, authority, args, input != null ? new MemoryStream(input, false) : null);
        }

        /// <summary>ashut VALUE NOTE EXPECT NOTEEXPECT JSONSHA HASHSHA NEWJSONSHA NEWCHECK SIZE (PrepRun adds the word of the review in force):
        /// the setting in seconds (0 to 999999) or "keep";
        /// the note on, off or "keep"; what the setting must still be ("absent" or its file's SHA-256); the note the review read (none, on or
        /// off; "keep" exactly when the note is kept); the menu's save and check file the review read, the new save's SHA-256, its check value
        /// (16 capital hexadecimal digits) and size (1 to 65536), or "-" four times and 0 when the save is kept. At least one part changes</summary>
        public static bool AshutOk(string[] args)
        {
            if (args == null || args.Length != 9) return false;
            bool H(string x) => Hex.IsHex(x, 64);
            if (!(args[0] == "keep" || Regex.IsMatch(args[0] ?? "", "^(0|[1-9][0-9]{0,5})\\z"))) return false;
            if (!(args[1] == "keep" || args[1] == "on" || args[1] == "off")) return false;
            if (!(args[2] == "absent" || H(args[2]))) return false;
            if (args[1] == "keep" ? args[3] != "keep" : !(args[3] == "none" || args[3] == "on" || args[3] == "off")) return false;
            bool menu = args[4] != "-";
            if (menu ? !(H(args[4]) && H(args[5]) && H(args[6]) && Regex.IsMatch(args[7] ?? "", "^[0-9A-F]{16}\\z") && Regex.IsMatch(args[8] ?? "", "^[1-9][0-9]{0,4}\\z") && int.Parse(args[8], CultureInfo.InvariantCulture) <= Engine.MenuSave.Max)
                     : !(args[5] == "-" && args[6] == "-" && args[7] == "-" && args[8] == "0")) return false;
            return !(args[0] == "keep" && args[1] == "keep" && !menu);
        }

        static bool ArgsOk(string shape, string[] args)
        {
            if (args.Length != shape.Length) return false;
            for (int i = 0; i < args.Length; i++)
                if (shape[i] == 'm' ? !Hex.IsHex(args[i], 32) : shape[i] == 's' ? !Hex.IsHex(args[i], 64) : shape[i] == 'p' ? !Engine.Methods.IsPackage(args[i])
                    : shape[i] == 'i' ? !Engine.FirmwareEngine.IdOk(args[i]) : shape[i] == 'b' ? !Regex.IsMatch(args[i] ?? "", "^[A-Za-z0-9+/]{4,120}={0,2}$")
                    : shape[i] == 'd' ? !Regex.IsMatch(args[i] ?? "", "^[a-z0-9][a-z0-9-]{0,30}$") : shape[i] == 'h' ? !(args[i] == "always" || args[i] == "never")
                    : shape[i] == 'o' ? !(args[i] == "on" || args[i] == "off") : shape[i] == 'l' ? !(args[i] == "default" || args[i] == "last")
                    : shape[i] == 't' ? !Regex.IsMatch(args[i] ?? "", "^([0-9]|[1-9][0-9])$")
                    : shape[i] == 'v' ? !Regex.IsMatch(args[i] ?? "", "^(0|[1-9][0-9]{0,5})\\z") : shape[i] == 'e' ? !(args[i] == "absent" || Hex.IsHex(args[i], 64))
                    : shape[i] == 'k' ? !Engine.CommunityCatalog.PackageOk(args[i])
                    : shape[i] == 'r' ? !(args[i] != null && args[i].StartsWith("/var/lib/hakchi/rootfs/", StringComparison.Ordinal) && Engine.CommunityCatalog.ProgramRe.IsMatch(args[i].Substring(23)) && args[i].Length <= 200 && !args[i].Split('/').Any(x => x == ".." || x == "."))
                    : shape[i] == 'c' ? !Engine.HomePackage.CopyRe.IsMatch(args[i] ?? "") : shape[i] == 'q' ? !(args[i] == "absent" || Engine.HomePackage.CopyRe.IsMatch(args[i] ?? ""))
                    : !Regex.IsMatch(args[i] ?? "", "^[1-9][0-9]{0,8}$")) return false;
            return true;
        }

        /// <summary>A ccsprep step whose input is exactly size bytes of a stream, its size and SHA-256 among the arguments (the console checks
        /// both; the PC checked the stream's bytes when it bound them): rput (an owner's system image: ID SIZE SHA) or hput (CCS HOME's package
        /// archive: COPY SIZE SHA BYTES)</summary>
        public WriteResult PrepStepStream(string step, WriteAuthority authority, string[] args, Stream input, long size)
        {
            if (Profile != SessionProfile.Prepare) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.only_a_preparation_session_prepares_a"));
            if (step != "rput" && step != "hput" || args == null || input == null || !ArgsOk(StepArgs[step], args) || args[1] != size.ToString(CultureInfo.InvariantCulture)) throw new ArgumentException("bad step request");
            return PrepRun(step, authority, args, new LimitedStream(input, size));
        }

        WriteResult PrepRun(string step, WriteAuthority authority, string[] args, Stream input)
        {
            if (authority == null) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.no_preparation_was_admitted"));
            authority.Require(step, Hwid);
            var off = NotHeld(step, authority); if (off != null) return off;
            var wr = new WriteResult { Target = step }; var o = new MemoryStream(); var e = new MemoryStream(); int code;
            // ashut belongs to the review in force (the word ccsprep mstate last set): sent once, then no longer this session's to use
            string word = null;
            if (step == "ashut") { word = requestWord; requestWord = null; if (word == null) throw new InvalidOperationException("ashut needs the review read in this session (PrepState) just before it"); }
            try { code = Change("/ccs/bin/ccsprep " + step + (args.Length > 0 ? " " + string.Join(" ", args) : "") + (word != null ? " " + word : ""), input, o, e); }
            catch (ConsolePowerOffException ex) { return Off(wr, step, authority, ex); }
            catch (Exception ex) { authority.Revoke(step + ": " + ex.Message); wr.Began = true; wr.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.connection_ended_during", "step", step, "error", ex.Message); return wr; }
            var lines = Encoding.UTF8.GetString(o.ToArray()).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            wr.Began = lines.Any(l => l == "began " + step);
            wr.Line = lines.LastOrDefault(l => l.StartsWith("result " + step + " "));
            wr.Ok = code == 0 && wr.Line != null && Regex.IsMatch(wr.Line, "^result " + Regex.Escape(step) + " ok( |$)");
            if (!wr.Ok) { wr.Problem = wr.Line != null ? wr.Line.Substring(("result " + step + " ").Length) : global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_result_from_the_console_status", "code", code.ToString()); authority.Revoke(step + ": " + wr.Problem); }
            return wr;
        }

        /// <summary>the word of the review in force in this session (ccsprep mstate WORD set it on the console; ashut names it once): null
        /// before a review, after an ashut request was sent and when the console did not take the last review's word</summary>
        string requestWord;
        /// <summary>how long PrepState asks again while the console answers that an earlier request has not ended (the console decides
        /// that, whenever it is asked; this is only how long a review waits for it)</summary>
        public static int RequestWaitMs = 10000;
        static string NewWord() { var b = new byte[8]; using (var g = System.Security.Cryptography.RandomNumberGenerator.Create()) g.GetBytes(b); return Hex.Of(b); }

        /// <summary>ccsprep mstate WORD (preparation sessions only; reads only, the data storage mounted read-only without journal replay):
        /// hakchi's version, the hakchi packages installed, Classic Cart Studio's method in charge and what waits in hakchi's transfer folder.
        /// The console answers only when no earlier request still runs there (otherwise the state's Outstanding, with nothing read), and
        /// WORD becomes the word of the review that begins: an ashut request of an earlier review does nothing from then on</summary>
        public Engine.MethodState PrepState()
        {
            if (Profile != SessionProfile.Prepare) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.only_a_preparation_session_reads_the"));
            requestWord = null; var word = NewWord(); var end = DateTime.UtcNow.AddMilliseconds(RequestWaitMs);
            while (true)
            {
                var o = new MemoryStream(); var e = new MemoryStream();
                var code = shell.Execute("/ccs/bin/ccsprep mstate " + word, null, o, e, ReadSilenceMs);
                if (o.Length > 1000000) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_s_answer_was_unexpectedly_large"));
                var st = Engine.MethodState.Parse(Encoding.UTF8.GetString(o.ToArray()), code);
                if (st.Outstanding && DateTime.UtcNow < end) { System.Threading.Thread.Sleep(500); continue; }
                if (st.Ok) requestWord = word;
                return st;
            }
        }

        /// <summary>Console Rescue's read-only diagnosis (ram/ccsrescue diag): each boot stage's MD5 or ccsboot's typed result (invalid, noimage,
        /// unreadable, nodriver); the flash tool's MD5 or "damaged"</summary>
        public System.Collections.Generic.Dictionary<string, string> RescueDiagnose()
        {
            if (Profile != SessionProfile.Rescue) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.only_a_rescue_session_diagnoses_the"));
            var o = new MemoryStream(); var e = new MemoryStream();
            int code = shell.Execute("/ccs/bin/ccsrescue diag", null, o, e, ReadSilenceMs);
            var d = new System.Collections.Generic.Dictionary<string, string>();
            foreach (var l in Encoding.UTF8.GetString(o.ToArray()).Split('\n').Select(x => x.Trim()))
            { var m = Regex.Match(l, "^(boot0|boot0_size|boot1|boot1_flash_tool|boot1_size)=([0-9a-f]{32}|invalid|noimage|unreadable|nodriver|damaged|[0-9]{1,9})$"); if (m.Success) d[m.Groups[1].Value] = m.Groups[2].Value; }
            if (code != 0 || !d.ContainsKey("boot0") || !d.ContainsKey("boot1") || !d.ContainsKey("boot1_flash_tool")) throw new ConsoleRefusedException("unreadable", global::CcsBackup.L10n.Msg.T("workbench.recovery_console.console_s_startup_stages_could_not", "code", code.ToString()));
            return d;
        }

        static readonly System.Collections.Generic.Dictionary<string, string> RescueArgs = new System.Collections.Generic.Dictionary<string, string> { { "stage0", "nm" }, { "stage1", "nm" }, { "burn0", "dm" }, { "burn1", "dm" } };

        /// <summary>One step of ram/ccsrescue (rescue sessions only): stage0/stage1 (SIZE MD5 + exactly that input: this console's own boot stage
        /// from its verified backup) or burn0/burn1 (NOW WANT: NOW an MD5 or the typed word invalid, noimage or unreadable, never nodriver);
        /// admitted by the authority for this console.</summary>
        public WriteResult RescueStep(string step, WriteAuthority authority, string[] args, byte[] input = null)
        {
            if (Profile != SessionProfile.Rescue) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.only_a_rescue_session_repairs_startup"));
            if (!RescueArgs.TryGetValue(step, out var shape) || args == null || args.Length != shape.Length) throw new ArgumentException("bad rescue step");
            for (int i = 0; i < args.Length; i++)
                if (shape[i] == 'm' ? !Hex.IsHex(args[i], 32) : shape[i] == 'd' ? !(Hex.IsHex(args[i], 32) || Engine.RescueDiagnosis.DamageWords.Contains(args[i])) : !Regex.IsMatch(args[i] ?? "", "^[1-9][0-9]{0,6}$")) throw new ArgumentException("bad rescue step");
            if (step.StartsWith("stage") != (input != null) || input != null && (input.LongLength.ToString(CultureInfo.InvariantCulture) != args[0] || Md5Hex(input) != args[1])) throw new ArgumentException("bad rescue input");
            if (authority == null) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.no_rescue_was_admitted"));
            authority.Require(step, Hwid);
            var off = NotHeld(step, authority); if (off != null) return off;
            var wr = new WriteResult { Target = step }; var o = new MemoryStream(); var e = new MemoryStream(); int code;
            try { code = Change("/ccs/bin/ccsrescue " + step + " " + string.Join(" ", args), input != null ? new MemoryStream(input, false) : null, o, e); }
            catch (ConsolePowerOffException ex) { return Off(wr, step, authority, ex); }
            catch (Exception ex) { authority.Revoke(step + ": " + ex.Message); wr.Began = true; wr.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.connection_ended_during", "step", step, "error", ex.Message); return wr; }
            var lines = Encoding.UTF8.GetString(o.ToArray()).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            wr.Began = lines.Any(l => l == "began " + step);
            wr.Line = lines.LastOrDefault(l => l.StartsWith("result " + step + " "));
            wr.Ok = code == 0 && wr.Line != null && Regex.IsMatch(wr.Line, "^result " + Regex.Escape(step) + " ok( |$)");
            if (!wr.Ok) { wr.Problem = wr.Line != null ? wr.Line.Substring(("result " + step + " ").Length) : global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_result_from_the_console_status", "code", code.ToString()); authority.Revoke(step + ": " + wr.Problem); }
            return wr;
        }

        /// <summary>ram/ccsfiles stat (files sessions; read-only): the file's SHA-256, "absent", "folder", "link" or "special", and its size</summary>
        public (string state, long bytes) FileStat(string scope, string path)
        {
            if (Profile != SessionProfile.Files) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.only_a_file_session_reads_file"));
            if ((scope != "user" && scope != "dev" && scope != "compose") || !Engine.FilesEngine.PathOk(path)) throw new ArgumentException("bad file request");
            var o = new MemoryStream(); var e = new MemoryStream();
            int code = shell.Execute("/ccs/bin/ccsfiles stat " + scope + " " + Engine.FilesEngine.Quote(path), null, o, e, ReadSilenceMs);
            var m = Regex.Match(Encoding.UTF8.GetString(o.ToArray()), "result stat ok ([0-9a-f]{64}|absent|folder|link|special) ([0-9]{1,12})");
            if (code != 0 || !m.Success) throw new ConsoleRefusedException("unreadable", global::CcsBackup.L10n.Msg.T("workbench.recovery_console.file_s_state_could_not_be", "code", code.ToString()));
            return (m.Groups[1].Value, long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
        }

        /// <summary>ram/ccsfiles put/del (files sessions): one checked file change, admitted by the authority (its targets are the plan's
        /// change ids "put:PATH" / "del:PATH")</summary>
        public WriteResult FileStep(string op, string scope, string path, string sha256, string oldState, byte[] input, WriteAuthority authority)
        {
            if (Profile != SessionProfile.Files) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.only_a_file_session_changes_files"));
            if ((op != "put" && op != "del") || (scope != "user" && scope != "dev" && scope != "compose") || !Engine.FilesEngine.PathOk(path)) throw new ArgumentException("bad file request");
            if (op == "put" && (!Hex.IsHex(sha256, 64) || input == null || !(oldState == "absent" || Hex.IsHex(oldState, 64)))) throw new ArgumentException("bad file request");
            if (op == "del" && (input != null || !Hex.IsHex(oldState, 64))) throw new ArgumentException("bad file request");
            if (authority == null) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.no_file_change_was_admitted"));
            authority.Require(op + ":" + path, Hwid);
            var off = NotHeld(op + ":" + path, authority); if (off != null) return off;
            var cmd = "/ccs/bin/ccsfiles " + op + " " + scope + " " + Engine.FilesEngine.Quote(path) + (op == "put" ? " " + input.LongLength.ToString(CultureInfo.InvariantCulture) + " " + sha256 + " " + oldState : " " + oldState);
            var wr = new WriteResult { Target = op + ":" + path }; var o = new MemoryStream(); var e = new MemoryStream(); int code;
            try { code = Change(cmd, input != null ? new MemoryStream(input, false) : null, o, e); }
            catch (ConsolePowerOffException ex) { return Off(wr, op, authority, ex); }
            catch (Exception ex) { authority.Revoke(op + ": " + ex.Message); wr.Began = true; wr.Problem = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.connection_ended_during_the_change", "error", ex.Message); return wr; }
            var lines = Encoding.UTF8.GetString(o.ToArray()).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            wr.Began = lines.Any(l => l == "began " + op);
            wr.Line = lines.LastOrDefault(l => l.StartsWith("result " + op + " "));
            wr.Ok = code == 0 && wr.Line != null && wr.Line == "result " + op + " ok " + (op == "put" ? sha256 : "absent");
            if (!wr.Ok) { wr.Problem = wr.Line != null ? wr.Line.Substring(("result " + op + " ").Length) : global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_result_from_the_console_status", "code", code.ToString()); authority.Revoke(op + ": " + wr.Problem); }
            return wr;
        }

        /// <summary>the startup software's command line, read from the console's own startup image (reads only); null when it cannot be read</summary>
        /// <summary>the startup software (boot2) read whole and its header checked, with what went wrong kept apart: "ok" (Cmdline, Md5),
        /// "read-failed" (the read itself: the connection or the console's reader), "size" or "header" (the bytes read are not a startup image)</summary>
        public StartupRead ReadStartup()
        {
            var ms = new MemoryStream(); ReadResult r;
            try { r = Read("boot2", ms, -1, null, null); } catch (Exception ex) { return new StartupRead { State = "read-failed", Why = ex.Message }; }
            if (!r.Ok) return new StartupRead { State = "read-failed", Why = r.Problem };
            if (ms.Length < 1632 || ms.Length > 16_000_000) return new StartupRead { State = "size", Why = ms.Length.ToString("N0", CultureInfo.InvariantCulture) + " bytes" };
            var b = ms.ToArray(); var (_, cmd, why) = Engine.DeveloperEngine.BootHeader(b);
            if (why != null) return new StartupRead { State = "header", Why = why };
            return new StartupRead { State = "ok", Cmdline = cmd, Md5 = Md5Hex(b) };
        }

        public string ReadStartupCmdline() { var s = ReadStartup(); return s.Ok ? s.Cmdline : null; }

        /// <summary>ram/ccsdev (files sessions, Developer Mode): kstage SIZE MD5 + exactly that input, or kburn NOW WANT</summary>
        public WriteResult DevStep(string step, WriteAuthority authority, string[] args, byte[] input = null)
        {
            if (Profile != SessionProfile.Files) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.only_a_file_session_changes_the"));
            if ((step != "kstage" && step != "kburn") || args == null || args.Length != 2) throw new ArgumentException("bad developer step");
            if (step == "kstage" && (!Regex.IsMatch(args[0], "^[1-9][0-9]{0,7}$") || !Hex.IsHex(args[1], 32) || input == null || input.LongLength.ToString(CultureInfo.InvariantCulture) != args[0] || Md5Hex(input) != args[1])) throw new ArgumentException("bad developer step");
            if (step == "kburn" && (!Hex.IsHex(args[0], 32) || !Hex.IsHex(args[1], 32) || input != null)) throw new ArgumentException("bad developer step");
            if (authority == null) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.no_developer_change_was_admitted"));
            authority.Require(step, Hwid);
            var off = NotHeld(step, authority); if (off != null) return off;
            var wr = new WriteResult { Target = step }; var o = new MemoryStream(); var e = new MemoryStream(); int code;
            try { code = Change("/ccs/bin/ccsdev " + step + " " + args[0] + " " + args[1], input != null ? new MemoryStream(input, false) : null, o, e); }
            catch (ConsolePowerOffException ex) { return Off(wr, step, authority, ex); }
            catch (Exception ex) { authority.Revoke(step + ": " + ex.Message); wr.Began = true; wr.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.connection_ended_during", "step", step, "error", ex.Message); return wr; }
            var lines = Encoding.UTF8.GetString(o.ToArray()).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            wr.Began = lines.Any(l => l == "began " + step);
            wr.Line = lines.LastOrDefault(l => l.StartsWith("result " + step + " "));
            wr.Ok = code == 0 && wr.Line != null && Regex.IsMatch(wr.Line, "^result " + step + " ok( |$)");
            if (!wr.Ok) { wr.Problem = wr.Line != null ? wr.Line.Substring(("result " + step + " ").Length) : global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_result_from_the_console_status", "code", code.ToString()); authority.Revoke(step + ": " + wr.Problem); }
            return wr;
        }

        /// <summary>ram/ccsdev sinfo (files sessions, Developer Mode; reads only): the console's system part as its own startup opens it:
        /// system (crypt, plain or none), key (yes/no), part_bytes, comp and bytes_used (its SquashFS superblock), board, mem_free</summary>
        public System.Collections.Generic.Dictionary<string, string> DevSystemInfo()
        {
            if (Profile != SessionProfile.Files) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.only_a_file_session_reads_the"));
            var o = new MemoryStream(); var e = new MemoryStream();
            int code = shell.Execute("/ccs/bin/ccsdev sinfo", null, o, e, WriteSilenceMs);
            if (o.Length > 100000) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_s_answer_was_unexpectedly_large"));
            var d = new System.Collections.Generic.Dictionary<string, string>(); bool ok = false;
            foreach (var l in Encoding.UTF8.GetString(o.ToArray()).Split('\n').Select(x => x.Trim()))
            {
                if (l == "result sinfo ok") ok = true;
                var m = Regex.Match(l, "^(system|key|part_bytes|comp|bytes_used|board|mem_free)=([A-Za-z0-9_.-]{0,40})$"); if (m.Success && !d.ContainsKey(m.Groups[1].Value)) d[m.Groups[1].Value] = m.Groups[2].Value;
            }
            if (code != 0 || !ok || !d.ContainsKey("system")) throw new ConsoleRefusedException("unreadable", global::CcsBackup.L10n.Msg.T("workbench.recovery_console.console_s_system_part_could_not", "code", code.ToString()));
            return d;
        }

        /// <summary>ram/ccsdev sstage SIZE SHA256 (exactly SIZE bytes of input: a system image kept in the console's RAM and checked there) or
        /// sburn NOWMD5 SHA256 (the staged image written once through the console's own system-part mapping, read back); admitted by the
        /// authority for this console</summary>
        public WriteResult DevSystemStep(string step, WriteAuthority authority, string[] args, Stream input, long size)
        {
            if (Profile != SessionProfile.Files) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.only_a_file_session_changes_the_system_part"));
            if (step == "sstage" ? args == null || args.Length != 2 || args[0] != size.ToString(CultureInfo.InvariantCulture) || !Regex.IsMatch(args[0], "^[1-9][0-9]{0,8}$") || !Hex.IsHex(args[1], 64) || input == null
                : step != "sburn" || args == null || args.Length != 2 || !Hex.IsHex(args[0], 32) || !Hex.IsHex(args[1], 64) || input != null) throw new ArgumentException("bad developer step");
            if (authority == null) throw new InvalidOperationException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.no_developer_change_was_admitted"));
            authority.Require(step, Hwid);
            var off = NotHeld(step, authority); if (off != null) return off;
            var wr = new WriteResult { Target = step }; var o = new MemoryStream(); var e = new MemoryStream(); int code;
            try { code = Change("/ccs/bin/ccsdev " + step + " " + args[0] + " " + args[1], input != null ? new LimitedStream(input, size) : null, o, e); }
            catch (ConsolePowerOffException ex) { return Off(wr, step, authority, ex); }
            catch (Exception ex) { authority.Revoke(step + ": " + ex.Message); wr.Began = true; wr.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.connection_ended_during", "step", step, "error", ex.Message); return wr; }
            var lines = Encoding.UTF8.GetString(o.ToArray()).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            wr.Began = lines.Any(l => l == "began " + step);
            wr.Line = lines.LastOrDefault(l => l.StartsWith("result " + step + " "));
            wr.Ok = code == 0 && wr.Line != null && Regex.IsMatch(wr.Line, "^result " + step + " ok " + args[1] + "( |$)");
            if (!wr.Ok) { wr.Problem = wr.Line != null ? wr.Line.Substring(("result " + step + " ").Length) : global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_result_from_the_console_status", "code", code.ToString()); authority.Revoke(step + ": " + wr.Problem); }
            return wr;
        }

        public void Card(string name) { if (!Cards.Contains(name)) return; try { Text("card", name, 10000, out _); } catch { } }

        /// <summary>The backup program keeps the PC's one-time continuity token in RAM for the hand-over that follows (ccsbr carry, backup
        /// image only): the preparation program it starts then reports the token (identify "carry"). A restart clears RAM, so a reported token
        /// shows the preparation program was started from this program with no restart since. Nothing is written to the console's storage.</summary>
        public bool Carry(string token)
        {
            if (Profile != SessionProfile.Backup || token == null || token.Length != 32 || !Hex.IsHex(token, 32)) return false;
            try { var t = Text("carry", token, 10000, out var code); return code == 0 && t.Split('\n').Any(l => l.Trim() == "result carry ok " + token); } catch { return false; }
        }

        /// <summary>which kind of answer the last Finish got when it did not confirm a restart (null after a confirmed restart, and when
        /// the console was switched off: PowerOff says that): "working" (the console program refused in its own exact words: a step that
        /// changes the console is still under way on it), "guard" (it refused: it could not establish that none is), "other" (any other
        /// answer, or one that was cut off) or "no-answer" (none came: nothing is known). FinishDetail keeps the console's own answer and
        /// status, or the error, for Technical details. What the person is told is decided in one place, Engine/RestartOutcome.cs.</summary>
        public string FinishCode { get; private set; }
        public string FinishDetail { get; private set; }

        /// <summary>The end of a session (ccsbr finish; nothing is written). True only when the console program confirmed the restart:
        /// status 0 and exactly the one line FinishRestarting, which it gives only once it has established that no step that changes
        /// the console is still under way and has decided the restart. With its POWER switch off it turns itself off instead (false,
        /// and PowerOff says so). Anything else is false and no restart is reported: FinishCode says whether the console refused in
        /// its own words (nothing was restarted or interrupted) or whether nothing is known about the restart.</summary>
        public bool Finish() => Finish(false);
        /// <summary>Finish, as the automatic part's one request to end the program it found (AwaitEntry): sent only while Stop gives no
        /// reason, asked again under the link's write lock at the moment it would be sent, and kept once sent (never ended from here). A
        /// request that was not sent is ShellStoppedException with Sent false: nothing was asked of the console.</summary>
        internal bool Finish(bool automatic)
        {
            heldUtc = DateTime.MinValue; holdSent = false; FinishCode = null; FinishDetail = null;
            string t; int code;
            try { t = Text("finish", null, 10000, out code, kept: automatic); }
            catch (ConsolePowerOffException) { return false; }
            catch (ShellStoppedException ex) when (automatic && !ex.Sent) { throw; }   // (not sent: the caller's stop, with its own reason)
            catch (Exception ex) { FinishCode = "no-answer"; FinishDetail = global::CcsBackup.L10n.Msg.T("workbench.recovery_console.finish_no_answer", "error", ex.Message); return false; }
            if (code == 0 && IsExactly(t, FinishRestarting)) return true;
            FinishCode = code == 16 && IsExactly(t, "result finish refused working") ? "working" : code == 17 && IsExactly(t, "result finish refused power-guard") ? "guard" : "other";
            var said = Shown(t);
            FinishDetail = said.Length == 0 ? global::CcsBackup.L10n.Msg.T("workbench.recovery_console.finish_no_words", "code", code.ToString(CultureInfo.InvariantCulture))
                : global::CcsBackup.L10n.Msg.T("workbench.recovery_console.finish_said", "answer", said, "code", code.ToString(CultureInfo.InvariantCulture));
            return false;
        }

        /// <summary>The backup program's hand-over to the preparation program in RAM (first-time setup: the backup, then Prepare Console,
        /// after one start in recovery mode; ccsbr hstage and handoff, backup image only): the pinned loader and the pinned image are sent
        /// into the console's RAM and checked there by byte count and SHA-256, then the backup program starts the image in place of itself,
        /// as Hakchi2 CE 3.9.3's own memory start does. Nothing is written to the console's storage. Returns null once the start was handed
        /// over (only that: the caller waits for the new program to answer and checks its id and console), otherwise the console program's
        /// own refusal (one of its refusal lines with its own status: it then still runs, unchanged), or "profile"/"input" when nothing was
        /// sent. A step whose outcome is not known (its answer did not come, was lost, was empty or was not one the console program gives)
        /// is HandoffUnknownException: nothing more is sent after it. next: called with "loader", "image" and "start" immediately before
        /// that step's request (the caller decides there whether to go on: an exception from it means nothing of that step is sent).
        /// staged: which file ("loader", "image") and how many of its bytes the link has taken so far.</summary>
        public string Handoff(byte[] image, string imageSha256, byte[] loader, Action<string, long, long> staged = null, Action<string> next = null)
        {
            if (Profile != SessionProfile.Backup) return "profile";
            var sha = imageSha256?.ToLowerInvariant();
            if (image == null || loader == null || !Hex.IsHex(sha, 64)) return "input";
            // staged: which file ("loader", "image") and how many of its bytes the link has taken so far (each part is read only once the
            // part before it was written to the USB link)
            string Step(string verb, string args, byte[] input, string okLine)
            {
                var o = new MemoryStream(); var e = new MemoryStream();
                var name = verb == "hstage" ? args.Split(' ')[0] : "start";
                next?.Invoke(name);
                Stream inS = input == null ? null : new CountingStream(new MemoryStream(input, false), n => staged?.Invoke(name, n, input.Length));
                int code;
                try { code = Ask(Helper + " " + verb + " " + args, inS, o, e, WriteSilenceMs, stoppable: verb == "hstage", kept: verb == "handoff"); }
                catch (ShellStoppedException) { throw; }   // (a cancel or a limit: the caller's)
                catch (Exception ex) when ((ex is ShellException || ex is IOException) && !StuckIn(ex))
                {
                    // no answer (silence past its limit, the link lost without a USB call that did not return, its input not read):
                    // whether the console took this step is not known
                    throw new HandoffUnknownException(name, ex.Message, ex);
                }
                var raw = o.ToArray();
                var said = Encoding.UTF8.GetString(raw);
                // the whole answer, read as one of the console program's own: the step taken, or one of its refusals (it then still runs,
                // unchanged); anything else leaves the step's outcome not known
                if (code == 0 && IsExactly(said, okLine)) return null;
                var refused = HandoffRefusal(verb, raw, code);
                if (refused != null) return refused;
                var status = code.ToString(CultureInfo.InvariantCulture);
                throw new HandoffUnknownException(name, said.Trim().Length == 0 ? "no answer (status " + status + ")"
                    : !said.Split('\n').Any(l => l.Trim().StartsWith("result " + verb + " ", StringComparison.Ordinal)) ? "no result line (status " + status + ")"
                    : "unexpected answer \"" + Shown(said) + "\" (status " + status + ")");
            }
            string loaderSha; using (var h = System.Security.Cryptography.SHA256.Create()) loaderSha = string.Concat(h.ComputeHash(loader).Select(x => x.ToString("x2")));
            var why = Step("hstage", "loader", loader, "result hstage ok " + loaderSha + " " + loader.Length.ToString(CultureInfo.InvariantCulture));
            if (why != null) return "loader: " + why;
            why = Step("hstage", "image " + image.Length.ToString(CultureInfo.InvariantCulture) + " " + sha, image, "result hstage ok " + sha + " " + image.Length.ToString(CultureInfo.InvariantCulture));
            if (why != null) return "image: " + why;
            why = Step("handoff", sha, null, "result handoff ok");
            return why == null ? null : "start: " + why;
        }

        /// <summary>ccsbr's own refusals of the hand-over's steps (ram/ccsbr, hand-over section): the status each ends with and the fields
        /// its line has after the reason. Fields: none; "mismatch" (what the console received: its SHA-256 and its byte count); or
        /// "diagnostic" (one space, then at most the last 160 bytes of the loader's own messages, their line ends made spaces)</summary>
        static readonly Dictionary<string, Dictionary<string, (int status, string fields)>> HandoffRefusals = new Dictionary<string, Dictionary<string, (int, string)>>
        {
            { "hstage", new Dictionary<string, (int, string)> { { "profile", (13, null) }, { "staging", (14, null) }, { "size", (14, null) }, { "target", (14, null) }, { "sha256", (14, null) },
                { "received-mismatch", (15, "mismatch") }, { "invalid-boot-image", (16, null) } } },
            { "handoff", new Dictionary<string, (int, string)> { { "profile", (13, null) }, { "sha256", (14, null) }, { "not-staged", (14, null) }, { "loader", (15, null) }, { "image", (15, null) },
                { "no-start-tags", (16, null) }, { "unsupported", (16, null) }, { "load", (17, "diagnostic") }, { "not-loaded", (17, null) } } },
        };
        /// <summary>the refusal ("refused REASON ...") when the console program's whole answer is exactly one of its refusal lines for this
        /// step: one line and its line feed, nothing before or after it, the reason's own fields and nothing added, with exactly the
        /// reason's status. Otherwise null (another answer: never taken as a refusal, a line is never left out to make an answer fit)</summary>
        static string HandoffRefusal(string verb, byte[] raw, int code)
        {
            var lead = "result " + verb + " refused ";
            int n = raw.Length;
            if (n < lead.Length + 2 || raw[n - 1] != (byte)'\n' || Array.IndexOf(raw, (byte)'\n') != n - 1) return null;   // one line, ended once
            var line = Encoding.UTF8.GetString(raw, 0, n - 1);
            if (!line.StartsWith(lead, StringComparison.Ordinal)) return null;
            var rest = line.Substring(lead.Length); var sp = rest.IndexOf(' ');
            var reason = sp < 0 ? rest : rest.Substring(0, sp);
            if (!HandoffRefusals[verb].TryGetValue(reason, out var r) || r.status != code) return null;
            if (r.fields == null) { if (sp >= 0) return null; }
            else if (r.fields == "mismatch") { if (sp < 0 || !Regex.IsMatch(rest.Substring(sp), "^ [0-9a-f]{64} [0-9]{1,10}\\z")) return null; }
            else
            {
                // (the loader's messages: any bytes but a line end, at most 160 of them after the one space)
                var leadBytes = Encoding.ASCII.GetByteCount(lead + reason + " ");
                if (sp < 0 || n - 1 - leadBytes > 160) return null;
            }
            return line.Substring(("result " + verb + " ").Length).Trim();
        }
        /// <summary>a failure that is a USB call of this PC that did not return (the caller says so as such: Windows may still have it)</summary>
        bool StuckIn(Exception ex)
        {
            for (var x = ex; x != null; x = x.InnerException) if (x is TransportStuckException) return true;
            return Stuck != null;
        }

        public void Disconnect() { try { shell.Disconnect(); } catch { } }

        /// <summary>a stream read through, telling how many bytes have been read so far</summary>
        sealed class CountingStream : Stream
        {
            readonly Stream inner; readonly Action<long> told; long n;
            public CountingStream(Stream i, Action<long> t) { inner = i; told = t; }
            public override int Read(byte[] b, int o, int c) { int r = inner.Read(b, o, c); if (r > 0) { n += r; try { told?.Invoke(n); } catch { } } return r; }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException(); public override long Position { get => n; set => throw new NotSupportedException(); }
            public override void Flush() { } public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }

        sealed class LimitedStream : Stream
        {
            readonly Stream inner; long left;
            public LimitedStream(Stream i, long n) { inner = i; left = n; }
            public override int Read(byte[] b, int o, int c)
            {
                if (left <= 0) return 0;
                int n = inner.Read(b, o, (int)Math.Min(c, left));
                if (n <= 0) throw new EndOfStreamException(global::CcsBackup.L10n.Msg.T("workbench.recovery_console.backup_member_ended_early"));
                left -= n; return n;
            }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
    }

    /// <summary>a step of the hand-over whose outcome is not known: its answer did not come in time, the link was lost, the answer was
    /// empty or was not one the console program gives. Step: "loader", "image" or "start". Nothing more is sent after it; it is never
    /// taken as a refusal (which would leave the backup program running, unchanged) or as a start that was handed over</summary>
    public sealed class HandoffUnknownException : Exception
    {
        public readonly string Step;
        public HandoffUnknownException(string step, string detail, Exception inner = null) : base(detail, inner) { Step = step; }
    }
}
