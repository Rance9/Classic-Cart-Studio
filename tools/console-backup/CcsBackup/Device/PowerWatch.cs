// Classic Cart Studio console backup and restore engine: what a recovery program says about the console's POWER switch.
// Copyright (C) 2026 Rance9. GPL-3.0-or-later.
using System;
using System.Globalization;
using System.Text.RegularExpressions;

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
        /// when it said nothing at all) and for "unknown" (this PC's: "no-answer", "status", "unrecognized"); "no-reading" with
        /// "off-requested", "off-deferred" and "off": the switch's request stands and its line gives no readings just now</summary>
        public readonly string Reason;
        /// <summary>the line the console program watches, once it has established one</summary>
        public readonly int? Line;
        /// <summary>where the console's kernel took its key from: "table" (the key it was built with) or "config" (the board
        /// configuration's keys); null when the console program did not say</summary>
        public readonly string Source;
        /// <summary>when this PC first got this answer</summary>
        public readonly DateTime SinceUtc;

        PowerWatch(string state, string reason, int? line, string source) { State = state; Reason = reason; Line = line; Source = source; SinceUtc = DateTime.UtcNow; }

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

        /// <summary>the console program answered a request with its "switched off" (status 75 and its own words): the switch's request
        /// stands, on the line the program named before</summary>
        public PowerWatch Requested() => State == Off || State == OffRequested ? this : new PowerWatch(OffRequested, State == OffDeferred ? Reason : null, Line, Source);

        /// <summary>the console program's words, in its own form ("watching 359 table", "unsupported no-line", "unknown no-answer")</summary>
        public string Words => State + (Reason != null ? " " + Reason : "") + (Line != null ? " " + Line.Value.ToString(CultureInfo.InvariantCulture) : "") + (Source != null ? " " + Source : "");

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
