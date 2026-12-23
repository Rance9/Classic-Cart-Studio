// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// What is known after a restart of the console was asked for at the end of a recovery session, and what a person is told then. One place
// decides it for the worker (its "finished" event), for the Workbench window (its result page) and for Classic Cart Studio (which reads the
// event's "outcome", "code", "detail" and "again"):
//   restarting   the console program confirmed the restart (RecoveryConsole.Finish: status 0 and exactly its one line)
//   off          the console's POWER switch is off, and the console program said so: the console turns itself off instead
//   deferred     the console program refused, and said so in its own exact words: a step that changes the console is still under way on
//                it ("working"), or it could not establish that none is ("guard"). Nothing was restarted or interrupted. While the session
//                is still open the person may ask again (Again): that is a new request, which the console decides again by itself.
//   unknown      nothing establishes whether the console restarted: another answer, an answer that was cut off, no answer, a lost
//                connection, or the program that talks to the console ended before an answer came ("ended").
// For deferred and unknown the person gets one instruction that is safe whichever happened (Text): the console stays on and its cable stays
// connected. Nothing here ever says to switch it off, to unplug it or to wait a certain time, because none of that is known to be safe
// then; the console's own answer, status or the error is kept apart as Detail. A step that succeeded earlier is never taken as a sign that
// the console restarted.
// What can be done next is decided here too (Next): ask the same open session once more after an explicit refusal, or look at how this
// PC sees the console (a read on this PC; nothing on the console is changed and nothing restarts it). A session that has ended is never
// said to be able to restart the console.
using CcsBackup.Device;
using CcsBackup.Driver;
using CcsBackup.Library;
using System.Collections.Generic;

namespace CcsBackup.Engine
{
    public sealed class RestartOutcome
    {
        public const string Restarting = "restarting", Off = "off", Deferred = "deferred", Unknown = "unknown";
        /// <summary>the code of an outcome nothing answered: the program that talks to the console ended first</summary>
        public const string Ended = "ended";

        /// <summary>one of Restarting, Off, Deferred, Unknown</summary>
        public string Kind { get; private set; }
        /// <summary>which reason: "working" or "guard" (Deferred); "other", "no-answer" or "ended" (Unknown); otherwise null</summary>
        public string Code { get; private set; }
        /// <summary>the result page's heading</summary>
        public string Heading { get; private set; }
        /// <summary>what the person is told: for Deferred and Unknown the one safe instruction</summary>
        public string Text { get; private set; }
        /// <summary>the console's own answer and status, or the error, for Technical details (null when there is none)</summary>
        public string Detail { get; private set; }
        /// <summary>the session is still open after an explicit refusal, so the restart can be asked for again (a new request)</summary>
        public bool Again { get; private set; }
        /// <summary>the console confirmed what it does next (it restarts, or it turns itself off)</summary>
        public bool Confirmed => Kind == Restarting || Kind == Off;

        /// <summary>what the result page offers next: "again" (Try Restart Again: one new request to the same open session), "look"
        /// (Check the Connection: how this PC sees the console now), or null when the console confirmed what it does</summary>
        public string Next => Confirmed ? null : Again ? "again" : "look";
        /// <summary>what that next action does, said under the instruction (null when there is none)</summary>
        public string NextNote => Next == "again" ? T("next_again") : Next == "look" ? T("next_look") : null;
        /// <summary>that leaving the page is safe, for Deferred and Unknown (null otherwise)</summary>
        public string LeaveNote => Confirmed ? null : T("leave");

        static string T(string key) => global::CcsBackup.L10n.Msg.T("workbench.restart_outcome." + key);

        /// <summary>the same outcome once its session has ended: it can no longer be asked again</summary>
        public RestartOutcome SessionEnded() => Again ? Of(false, false, Code, Detail, false) : this;

        /// <summary>Restart the Console was chosen when the session had already ended: nothing was sent to the console</summary>
        public static RestartOutcome NotSent(bool powerOffSeen) => Of(false, powerOffSeen, "not-sent", T("detail_not_sent"), false);

        /// <summary>what Check the Connection found, as a fact with no step to take (mode null: this PC's devices could not be read)</summary>
        public static string Seen(ConsoleMode? mode) =>
            mode == ConsoleMode.Normal ? T("seen_normal") : mode == ConsoleMode.Recovery ? T("seen_other") : mode == ConsoleMode.Several ? T("seen_several") : mode == ConsoleMode.None ? T("seen_none") : T("seen_unread");

        /// <summary>restarting and powerOff as the console program said them; code and detail as RecoveryConsole.Finish left them;
        /// sessionOpen: the session that asked is still connected to the console program</summary>
        public static RestartOutcome Of(bool restarting, bool powerOff, string code, string detail, bool sessionOpen)
        {
            if (restarting) return new RestartOutcome { Kind = Restarting, Heading = T("heading_restarting"), Text = T("text_restarting") };
            if (powerOff) return new RestartOutcome { Kind = Off, Heading = T("heading_off"), Text = ConsolePowerOffException.Text };
            detail = string.IsNullOrEmpty(detail) ? null : detail;
            if (code == "working") return new RestartOutcome { Kind = Deferred, Code = code, Heading = T("heading_deferred"), Text = T("text_working"), Detail = detail, Again = sessionOpen };
            if (code == "guard") return new RestartOutcome { Kind = Deferred, Code = code, Heading = T("heading_deferred"), Text = T("text_guard"), Detail = detail, Again = sessionOpen };
            return new RestartOutcome { Kind = Unknown, Code = string.IsNullOrEmpty(code) ? "other" : code, Heading = T("heading_unknown"), Text = T("text_unknown"), Detail = detail };
        }

        /// <summary>after RecoveryConsole.Finish answered ok on a session that is still connected</summary>
        public static RestartOutcome After(RecoveryConsole con, bool ok) => Of(ok, con.PowerOff, con.FinishCode, con.FinishDetail, true);

        /// <summary>a restart was asked for and the program that talks to the console ended without answering it. powerOffSeen: that
        /// program had said before that the console's POWER switch is off (the console then turns itself off)</summary>
        public static RestartOutcome WithoutAnswer(bool powerOffSeen) => Of(false, powerOffSeen, Ended, T("detail_ended"), false);

        /// <summary>from the worker's "finished" event (the detail is the worker's own words, shown as they are)</summary>
        public static RestartOutcome FromEvent(Dictionary<string, object> ev) =>
            Of(ev.B("restarting"), ev.B("power_off"), ev.S("code"), global::CcsBackup.L10n.Msg.Reason(ev.S("detail")), ev.B("again"));

        /// <summary>the worker's "finished" event: "restarting" true only for a confirmed restart; "problem" is the one instruction</summary>
        public JObj ToEvent()
        {
            var ev = new JObj { { "event", "finished" }, { "restarting", Kind == Restarting }, { "outcome", Kind } };
            if (Kind == Deferred || Kind == Unknown) { ev.Set("problem", Text); ev.Set("code", Code); ev.Set("again", Again); if (Detail != null) ev.Set("detail", Detail); }
            return ev;
        }
    }
}
