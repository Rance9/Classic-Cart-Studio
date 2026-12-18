// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The console's USB driver as commands of this program (no window; one JSON object on standard output), so Classic Cart Studio's Install on
// Console uses the very same driver code (DriverSetup) through the Workbench it installs, without opening the Workbench's window:
//   --driver-check --settings FILE    reads only (the PC's driver list and what this PC needs for a setup). A compatible association already
//                                     there is reused and recorded as pre-existing (DriverSetup.RecordReuse), as the window does.
//                                     {"state": "ready" | "setup" | "cannot-use" | "unreadable", "kind", "elevation", "blocker": {title, text}
//                                      or null, "available": the driver boundary is open, "message", "notes", "details"}
//   --driver-setup --settings FILE    after the person chose Set Up Driver in Studio: DriverSetup.Run (Windows asks for an administrator's
//                                     permission; the result is what the PC reads back afterwards, never the installer's report alone). A
//                                     driver Studio sets up is kept for the next time (its record says so).
//                                     {"result": SetupResult, "ok", "restart_pending", "message", "record"}
// The record of every step goes to the backup folder's driver records (DriverLedger), as for the window. Exit 0 when the JSON was written.
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CcsBackup.Driver
{
    public static class DriverCli
    {
        public const string CheckFlag = "--driver-check", SetupFlag = "--driver-setup";
        public static bool Handles(string[] args) => args.Contains(CheckFlag) || args.Contains(SetupFlag);

        static string Arg(string[] a, string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

        public static int Run(string[] args, string tool, string toolVersion)
        {
            var settings = Settings.Load(Arg(args, "--settings"));
            var store = new WindowsDriverStore();
            var ctx = new SetupContext
            {
                Store = store, Actions = new WindowsDriverActions(), Ledger = new DriverLedger(settings.PrimaryFolder), Elevation = Elevation.Current(),
                Plan = DriverSetupPlan.CcsWinUsb(), Host = HostKind.Embedded, Tool = tool, ToolVersion = toolVersion,
            };
            JObj o = args.Contains(SetupFlag) ? Setup(ctx) : Check(ctx, store);
            Console.Out.Write(Json.Write(o)); Console.Out.Flush();
            return 0;
        }

        static string Elev(ElevationState e) => e == ElevationState.Elevated ? "elevated" : e == ElevationState.CanElevate ? "can-elevate" : e == ElevationState.StandardUser ? "standard-user" : "unknown";

        static JObj Check(SetupContext ctx, IDriverStore store)
        {
            Assessment a;
            try { a = DriverSetup.Assess(store); }
            catch (Exception ex) { return new JObj { { "state", "unreadable" }, { "message", ex.Message }, { "elevation", Elev(ctx.Elevation) } }; }
            var o = new JObj { { "kind", a.Kind.ToString() }, { "elevation", Elev(ctx.Elevation) }, { "available", ctx.Actions.Available }, { "message", a.Message }, { "notes", a.Notes.Cast<object>().ToList() } };
            var details = new List<object> { "USB identity " + PinnedDriver.HardwareId + ": " + a.Kind + (a.StagedOnly ? " (package only)" : "") };
            if (a.Device != null) details.Add("device " + a.Device.InstanceId + "; service " + (a.Device.Service ?? "none") + "; package " + (a.Device.InfPath ?? "none") + (a.Device.ProblemCode != 0 ? "; problem code " + a.Device.ProblemCode : ""));
            if (a.Package != null) details.Add("package " + a.Package.PublishedName + (a.Package.OriginalName != null ? " (" + a.Package.OriginalName + ")" : "") + (a.Package.Provider != null ? "; provider " + a.Package.Provider : ""));
            o.Add("details", details);
            if (a.Kind == AssociationKind.Unreadable) { o.Add("state", "unreadable"); return o; }
            if (a.Reusable)
            {
                try { var r = DriverSetup.RecordReuse(ctx, a); o.Add("record", r?.File); } catch (Exception) { }   // the record is a courtesy; the driver is usable either way
                o.Add("state", "ready"); return o;
            }
            if (!a.SetupNeeded) { o.Add("state", "cannot-use"); return o; }
            Needs needs = null;
            try { needs = DriverPrerequisites.ForThisPc(ctx.Elevation); } catch (Exception) { }
            var b = needs?.Blocker;
            o.Add("state", "setup");
            o.Add("blocker", b == null ? null : new JObj { { "title", b.Title }, { "text", b.Text } });
            if (needs != null) foreach (var n in needs.Items) details.Add(n.Title + ": " + DriverPrerequisites.StateWords(n.State) + ". " + n.Text);
            if (ctx.Plan != null) foreach (var s in DriverText.SetupDetails(ctx.Plan)) details.Add(s);
            return o;
        }

        static JObj Setup(SetupContext ctx)
        {
            SetupOutcome r;
            try { r = DriverSetup.Run(ctx); }
            catch (Exception ex) { r = new SetupOutcome { Result = SetupResult.Failed, Message = ex.Message }; }
            bool ok = r.Result == SetupResult.Installed || r.Result == SetupResult.InstalledNotOwned || r.Result == SetupResult.Reused || r.Result == SetupResult.NotNeeded;
            if (ok && r.Record != null) { try { DriverSetup.Keep(ctx, r.Record); } catch (Exception) { } }   // Studio keeps the driver for its next console task
            return new JObj
            {
                { "result", r.Result.ToString() }, { "ok", ok }, { "restart_pending", r.Result == SetupResult.InstalledRestartPending },
                { "refused", r.Result == SetupResult.ElevationRefused || r.Result == SetupResult.Canceled }, { "message", r.Message }, { "record", r.Record?.File },
            };
        }
    }
}
