// Classic Cart Studio console backup and restore engine: what a recovery program says about the console's POWER switch.
// Copyright (C) 2026 Rance9. GPL-3.0-or-later.
using System;
using System.Globalization;
using System.Text.RegularExpressions;
using CcsWorker.Shell;

namespace CcsBackup.Device
{
    /// <summary>One answer of a recovery program about the console's POWER switch, kept as the console said it: ccs-power's own words
    /// (power.state), which "ccsbr power" prints and every "identify" carries in its "power" line. Nothing here decides anything. That a
    /// console was switched off is only ever what the console program answers to a request (RecoveryConsole.PowerOff); a connection that
    /// does not answer is "unknown", never "off".</summary>
    public sealed class PowerWatch
    {
        public const string NotAsked = "not-asked", Starting = "starting", Unsupported = "unsupported", Waiting = "waiting", Watching = "watching",
            OffRequested = "off-requested", OffDeferred = "off-deferred", Off = "off", Failed = "failed", Unknown = "unknown";
        /// <summary>how long a line may stay without reading "on" before the switch counts as not usable (the watcher needs one second
        /// of "on"; a console in a recovery program was started with its switch on)</summary>
        public const int SettleSeconds = 6;

        /// <summary>one of the words above</summary>
        public readonly string State;
        /// <summary>why, for "unsupported" and "failed" (the console program's own short word: no-line, conflict, no-lock…; "not-running"
        /// when it said nothing at all) and for "unknown" (this PC's: "no-answer", with its Cause, "status", "unrecognized"); "no-reading" with
        /// "off-requested", "off-deferred" and "off": the switch's request stands and its line gives no readings just now</summary>
        public readonly string Reason;
        /// <summary>the line the console program watches, once it has established one</summary>
        public readonly int? Line;
        /// <summary>where the console's kernel took its key from: "table" (the key it was built with) or "config" (the board
        /// configuration's keys); null when the console program did not say</summary>
        public readonly string Source;
        /// <summary>for "unknown no-answer" only (NoAnswer): what this PC saw of the request that got no answer, one of Causes; null otherwise</summary>
        public readonly string Cause;
        /// <summary>for "unknown no-answer" only: how long that request took until it failed, in whole milliseconds; null otherwise. It
        /// goes only into the worker's diagnostic line ("after=<ms>ms"), never into Words or Detail: the window's Technical details show
        /// the cause, not the time</summary>
        public readonly int? AskMs;
        /// <summary>when this PC first got this answer</summary>
        public readonly DateTime SinceUtc;

        PowerWatch(string state, string reason, int? line, string source, string cause = null, int? askMs = null) { State = state; Reason = reason; Line = line; Source = source; Cause = cause; AskMs = askMs; SinceUtc = DateTime.UtcNow; }

        /// <summary>why a request got no answer, as this PC saw it at that moment: "timeout-accept" (the console did not take the request),
        /// "timeout-silent" (it took it and then said nothing for longer than the limit), "timeout" (a limit ran out, which one is not
        /// known), "lost" (the connection ended), "io-pending" (a USB call of this PC had not returned: Windows may still have it),
        /// "other" (any other failure). A USB call that does not return is only known once its own bound ran out (GuardedPipe), so a
        /// shorter limit can end the wait first: then the exit's count of pending calls is the later fact.</summary>
        public static readonly string[] Causes = { "timeout-accept", "timeout-silent", "timeout", "lost", "io-pending", "other" };

        public static readonly PowerWatch None = new PowerWatch(NotAsked, null, null, null);
        static readonly Regex Seen = new Regex("^(waiting|watching|off-requested|off-deferred|off) ([0-9]{1,5})(?: (table|config))?$", RegexOptions.CultureInvariant);
        /// <summary>the switch's request, said while the line gives no readings ("off-requested no-reading 359 table"): the request stands</summary>
        static readonly Regex SeenUnread = new Regex("^(off-requested|off-deferred|off) (no-reading) ([0-9]{1,5})(?: (table|config))?$", RegexOptions.CultureInvariant);
        static readonly Regex Why = new Regex("^(unsupported|failed) ([a-z0-9-]{1,40})$", RegexOptions.CultureInvariant);

        /// <summary>the console program's answer, read whole: anything that is not one of its own sentences is "unknown unrecognized"</summary>
        public static PowerWatch Parse(string said)
        {
            var t = (said ?? "").Trim();
            if (t.Length == 0 || t == Unsupported) return new PowerWatch(Unsupported, "not-running", null, null);   // no state at all: the watcher did not start, or ended before it said anything
            if (t == Starting) return new PowerWatch(Starting, null, null, null);
            var m = Why.Match(t); if (m.Success) return new PowerWatch(m.Groups[1].Value, m.Groups[2].Value, null, null);
            m = Seen.Match(t);
            if (m.Success) return new PowerWatch(m.Groups[1].Value, null, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), m.Groups[3].Success ? m.Groups[3].Value : null);
            m = SeenUnread.Match(t);
            if (m.Success) return new PowerWatch(m.Groups[1].Value, m.Groups[2].Value, int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), m.Groups[4].Success ? m.Groups[4].Value : null);
            return new PowerWatch(Unknown, "unrecognized", null, null);
        }

        /// <summary>the console program could not be asked, or did not answer as itself (why: "no-answer", "status")</summary>
        public static PowerWatch NotKnown(string why) => new PowerWatch(Unknown, why, null, null);

        /// <summary>the console program's answer about its switch did not come ("unknown no-answer"), with what this PC saw of that one
        /// request (cause: one of Causes; anything else is "other") and how long it took (ms, kept between 0 and 999999). Still only
        /// "unknown": never "off", never "unsupported".</summary>
        public static PowerWatch NoAnswer(string cause, long ms) =>
            new PowerWatch(Unknown, "no-answer", null, null, Array.IndexOf(Causes, cause) >= 0 ? cause : "other", (int)Math.Max(0, Math.Min(ms, 999999)));

        /// <summary>which of Causes a failed request was: stuckCall is the USB call of this PC that had not returned when it failed (or null)</summary>
        public static string CauseOf(Exception ex, string stuckCall)
        {
            if (stuckCall != null) return "io-pending";
            for (var x = ex; x != null; x = x.InnerException) if (x is TransportStuckException) return "io-pending";
            if (ex is ShellTimeoutException t) return t.Kind == "accept" ? "timeout-accept" : t.Kind == "silence" ? "timeout-silent" : "timeout";
            if (ex is ShellLostException) return "lost";
            return "other";
        }

        /// <summary>the console program answered a request with its "switched off" (status 75 and its own words): the switch's request
        /// stands, on the line the program named before</summary>
        public PowerWatch Requested() => State == Off || State == OffRequested ? this : new PowerWatch(OffRequested, State == OffDeferred ? Reason : null, Line, Source);

        /// <summary>the console program's words, in its own form ("watching 359 table", "unsupported no-line"); for an answer that did
        /// not come, this PC's ("unknown no-answer timeout-accept")</summary>
        public string Words => State + (Reason != null ? " " + Reason : "") + (Cause != null ? " " + Cause : "") + (Line != null ? " " + Line.Value.ToString(CultureInfo.InvariantCulture) : "") + (Source != null ? " " + Source : "");

        public bool Same(PowerWatch o) => o != null && o.Words == Words;

        /// <summary>Can the switch turn this console off right now? "yes": the console program watches it (also while it defers a
        /// power-off). "no": it does not: it said why, it could not turn the console off, or the line has not read "on" within
        /// SettleSeconds. "unknown": the console program could not be asked. "pending": not established yet. "none": a stand-in
        /// console on this PC, which has no switch.</summary>
        public string Available(DateTime nowUtc)
        {
            switch (State)
            {
                case Watching: case OffRequested: case OffDeferred: case Off: return "yes";
                case Unsupported: return Reason == "simulated" ? "none" : "no";
                case Failed: return "no";
                case Unknown: return "unknown";
                case Waiting: case Starting: return (nowUtc - SinceUtc).TotalSeconds >= SettleSeconds ? "no" : "pending";
                default: return "pending";
            }
        }

        /// <summary>the one sentence for the person while it matters (the switch cannot be used, or could not be checked; a power-off
        /// that waits for the step under way), or null: nothing to say</summary>
        public string Sentence(DateTime nowUtc)
        {
            if (State == OffDeferred) return global::CcsBackup.L10n.Msg.T("workbench.power_watch.deferred");
            var a = Available(nowUtc);
            return a == "no" ? global::CcsBackup.L10n.Msg.T("workbench.power_watch.unavailable") : a == "unknown" ? global::CcsBackup.L10n.Msg.T("workbench.power_watch.not_checked") : null;
        }

        /// <summary>the line under Technical details: the console program's own words about the switch</summary>
        public string Detail => global::CcsBackup.L10n.Msg.T("workbench.power_watch.tech", "words", Words);
    }
}
