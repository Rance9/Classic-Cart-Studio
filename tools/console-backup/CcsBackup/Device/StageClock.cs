// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The automatic part of opening a console session: the steps no person takes once a console program is found running on the USB
// (RecoverySessions.AwaitEntry): connecting to it, identifying it, sending the hand-over's files into the console's RAM, the start,
// waiting for the new program and recognizing it. Each stage has its own stall limit (how long it may go without progress: bytes that
// actually moved over the link, or the stage's step completing) and all stages share one overall deadline. Time is monotonic
// (Stopwatch). A repeated look at the USB, a poll that finds nothing new or a timer is never progress. Time a person needs (starting the
// console in recovery mode, reading a plan) is not counted: the clock runs only while the step is automatic.
// Each stage begins, makes progress, completes, or ends by a timeout or a cancel; each of those is reported (Report) for the window and
// for the worker's diagnostic output: stage names, durations and amounts only, never a console's identity, a path or a name.
using System;
using System.Diagnostics;

namespace CcsBackup.Device
{
    public sealed class StageClock
    {
        /// <summary>the whole automatic transition, from the first look at a program found running to the session (tests make these short)</summary>
        internal static int DeadlineMs = 360000;
        /// <summary>each stage's stall limit: connect (open the device and the first answer), identify, stage-loader and stage-image (no
        /// byte moved), start (the start's answer), reconnect (the new program's link appearing: the hand-over's own wait), recognize
        /// (connecting to it and identifying it)</summary>
        internal static int ConnectMs = 45000, IdentifyMs = 60000, StagingMs = 60000, StartMs = 60000, RecognizeMs = 90000;
        internal static int ReconnectMs => RecoverySessions.HandoffWaitMs + 30000;

        public static int StallOf(string stage) => stage == "connect" ? ConnectMs : stage == "identify" ? IdentifyMs : stage == "stage-loader" || stage == "stage-image" ? StagingMs
            : stage == "start" ? StartMs : stage == "reconnect" ? ReconnectMs : stage == "recognize" ? RecognizeMs : IdentifyMs;

        public sealed class Report
        {
            public string Stage, State;   // State: begin, progress, done, timeout, cancel
            public long ElapsedMs, QuietMs, StageMs, Done, Total;
            public string Last;           // the last step that completed (a stage name), or null
        }

        readonly Stopwatch all = new Stopwatch();
        readonly object gate = new object();
        string stage, last; long stageAt, progressAt, done, total, lastReportAt = -1000000;
        public Action<Report> Told;

        public bool Running => all.IsRunning;
        public string Stage { get { lock (gate) return stage; } }
        public string Last { get { lock (gate) return last; } }
        public long ElapsedMs => all.ElapsedMilliseconds;
        /// <summary>how long the stage under way has gone without progress</summary>
        public long QuietMs { get { lock (gate) return stage == null ? 0 : all.ElapsedMilliseconds - progressAt; } }

        Report Make(string state) => new Report { Stage = stage, State = state, ElapsedMs = all.ElapsedMilliseconds, QuietMs = all.ElapsedMilliseconds - progressAt, StageMs = all.ElapsedMilliseconds - stageAt, Done = done, Total = total, Last = last };
        void Tell(Report r) { try { Told?.Invoke(r); } catch { } }

        /// <summary>a stage begins (the clock starts with the first one); the stage before it, if any, completed</summary>
        public void Begin(string name)
        {
            Report doneR = null, beginR;
            lock (gate)
            {
                if (!all.IsRunning) all.Start();
                if (stage != null && stage != name) { doneR = Make("done"); last = stage; }
                if (stage == name) return;
                stage = name; stageAt = progressAt = all.ElapsedMilliseconds; done = total = 0;
                beginR = Make("begin");
            }
            if (doneR != null) Tell(doneR);
            Tell(beginR);
        }

        /// <summary>real progress in the stage under way: bytes that moved (done of total), or a step that completed. Reported at most
        /// once a second, and always when the amount completes</summary>
        public void Progress(long amountDone = 0, long amountTotal = 0)
        {
            Report r = null;
            lock (gate)
            {
                if (stage == null) return;
                if (amountTotal > 0 && amountDone <= done && amountTotal == total) return;   // no byte moved: not progress
                progressAt = all.ElapsedMilliseconds;
                if (amountTotal > 0) { done = Math.Min(amountDone, amountTotal); total = amountTotal; }
                if (progressAt - lastReportAt >= 1000 || amountTotal > 0 && done >= total) { lastReportAt = progressAt; r = Make("progress"); }
            }
            if (r != null) Tell(r);
        }

        /// <summary>the stage under way completed and the automatic part is over (the session is ready, or the person has something to do now)</summary>
        public void Complete()
        {
            Report r = null;
            lock (gate) { if (stage != null) { r = Make("done"); last = stage; stage = null; } all.Stop(); }
            if (r != null) Tell(r);
        }

        /// <summary>the stage under way ended by a timeout or a cancel ("timeout", "cancel"); the clock stops</summary>
        public void End(string state)
        {
            Report r = null;
            lock (gate) { if (stage != null) { r = Make(state); stage = null; } all.Stop(); }
            if (r != null) Tell(r);
        }

        /// <summary>null while the automatic part may go on; otherwise why it may not: "stalled" (the stage went past its stall limit
        /// without progress) or "deadline" (the whole transition went past DeadlineMs)</summary>
        public string Over()
        {
            lock (gate)
            {
                if (!all.IsRunning || stage == null) return null;
                var now = all.ElapsedMilliseconds;
                if (now >= DeadlineMs) return "deadline";
                if (now - progressAt >= StallOf(stage)) return "stalled";
                return null;
            }
        }
    }
}
