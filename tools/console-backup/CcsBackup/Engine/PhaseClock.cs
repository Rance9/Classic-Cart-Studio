// How long each phase of a worker's operation took, for the worker's diagnostic output (WorkerHost.Diagnostic): one line when a phase
// ends, and one for each wait for the person, so that afterwards the time the PC and the console needed can be told apart from the time a
// person took to read, decide or use the console's switches.
//   2026-12-23T22:10:11.123Z timing backup read 181.4s 1004838912/1004838912
//   2026-12-23T22:11:02.004Z timing prepare wait-prep-plan 42.0s
// The words are the operation's request, the engine's own phase name (or "wait-" and the event the person answers, or "wait-console" while
// the console's own steps are the person's) and, where the phase counted one, its last amount of its whole. Never a console's identity,
// a name, a folder or anything a person typed. It measures; it decides nothing.
using System;
using System.Diagnostics;
using System.Globalization;

namespace CcsBackup.Engine
{
    internal sealed class PhaseClock
    {
        readonly Action<string> say; readonly Func<long> nowMs; readonly object gate = new object();
        string op, phase; long start, done, total;

        public PhaseClock(Action<string> say, Func<long> nowMs = null)
        {
            this.say = say;
            if (nowMs != null) this.nowMs = nowMs; else { var w = Stopwatch.StartNew(); this.nowMs = () => w.ElapsedMilliseconds; }
        }

        /// <summary>the operation the phases that follow belong to (a request's own word; anything else in it is not kept)</summary>
        public void Operation(string name) { lock (gate) { Close(); op = Word(name); } }

        /// <summary>the phase now, with its amount when it counts one: a phase that differs from the one before ends that one</summary>
        public void At(string name, long amountDone = 0, long amountTotal = 0)
        {
            var w = Word(name); if (w == null) return;
            lock (gate)
            {
                if (w != phase) { Close(); phase = w; start = nowMs(); done = total = 0; }
                if (amountTotal > 0) { total = amountTotal; done = Math.Max(0, Math.Min(amountDone, amountTotal)); }
            }
        }

        /// <summary>the operation ended (its result, an error, the session's end): the phase under way ends</summary>
        public void End() { lock (gate) Close(); }

        void Close()
        {
            if (phase == null) return;
            var s = Math.Max(0, nowMs() - start) / 1000.0;
            var line = "timing " + (op ?? "-") + " " + phase + " " + s.ToString("0.0", CultureInfo.InvariantCulture) + "s" + (total > 0 ? " " + done.ToString(CultureInfo.InvariantCulture) + "/" + total.ToString(CultureInfo.InvariantCulture) : "");
            phase = null;
            try { say?.Invoke(line); } catch { }
        }

        /// <summary>the phase an event of the worker begins, or null when it begins none: the engine's own phase of a "progress"; the wait
        /// for the console ("usb-wait": "wait-console" while the person has steps to do there, "connect" otherwise); the wait for the
        /// person's answer to a plan or a question ("wait-" and the event's name)</summary>
        internal static string OfEvent(string kind, string phase, bool act)
        {
            if (kind == "progress") return Word(phase);
            if (kind == "usb-wait") return act ? "wait-console" : "connect";
            if (kind == "safety-ask" || kind == "plan" || kind != null && kind.EndsWith("-plan", StringComparison.Ordinal)) return Word("wait-" + kind);
            return null;
        }

        /// <summary>a phase or request word as the engine names them (lower-case letters, digits and hyphens, at most 40): anything else is
        /// no word, so nothing a person or a console supplied can reach the record</summary>
        internal static string Word(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 40) return null;
            foreach (var c in s) if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-')) return null;
            return s;
        }
    }
}
