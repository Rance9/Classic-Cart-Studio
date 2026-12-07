// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The connection check and repair as commands of this program (no window; JSON on standard output), so Classic Cart Studio uses the very
// same code through the Workbench it installs, and Workbench's own window calls it in-process:
//   --connection-check [--probe] [--memory FILE]       reads only: the snapshot and the assessment
//   --connection-repair --memory FILE --expect-instance ID --expect-repair KIND
//                                                      the repair the person agreed to, only while the assessment is still that repair for
//                                                      that device (otherwise nothing is done, exit 4); Windows asks for permission; then
//                                                      the PC is read back and the connection checked again (exit 0 only when it works)
//   --connection-action REQUEST                        the administrator step itself (started by the repair through Windows)
// Exit codes of check: 0. Of repair: 0 verified, 1 not working yet (the JSON says the next step), 4 the state changed before anything was
// done, 2 bad arguments.
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace CcsBackup.Driver
{
    public static class ConnectionCli
    {
        public const string Check = "--connection-check", RepairFlag = "--connection-repair", Action = "--connection-action";
        public static bool Handles(string[] args) => args.Contains(Check) || args.Contains(RepairFlag) || args.Contains(Action);

        static string Arg(string[] a, string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

        public const string SimulateVar = "CCS_CONNECTION_SIMULATE";
        public static int Run(string[] args)
        {
            var sim = Environment.GetEnvironmentVariable(SimulateVar);
            if (!string.IsNullOrEmpty(sim) && !args.Contains(Action))   // test only: Windows' devices are never read or changed (SimulatedConnection)
            { var c = new SimulatedConnection(sim); return Run(args, c, () => c, () => throw new InvalidOperationException("a simulated connection has no administrator step"), Console.Out); }
            return Run(args, new WindowsConnectionReader(), Runner, Api, Console.Out);
        }

        /// <summary>the repair an assessment offers, for a window of this program (Workbench): Windows' permission, the step, the PC read back
        /// and checked again; memoryPath null keeps the history in memory only</summary>
        public static ConnectionRepairResult Repair(ConnAssessment a, ConnSnapshot s, ConnMemory memory)
            => ConnectionRepairFlow.Repair(a, s, new WindowsConnectionReader(), Runner(), memory ?? new ConnMemory(), NewOperationId());

        /// <summary>Windows' permission prompt for this same program's administrator step (only while the DriverChanges boundary is open)</summary>
        static IElevatedRunner Runner()
        {
            if (!Gate.DriverChanges) throw new GateClosedException(Gate.DriverText, "the connection repair");
            return RunasLauncher.Open(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName);
        }

        /// <summary>the real system functions, inside the administrator step only (only while the DriverChanges boundary is open)</summary>
        static ISystemConnectionApi Api()
        {
            if (!Gate.DriverChanges) throw new GateClosedException(Gate.DriverText, "the connection repair");
            return WindowsConnectionApi.Open();
        }

        public static int Run(string[] args, IConnectionReader reader, Func<IElevatedRunner> runner, Func<ISystemConnectionApi> api, TextWriter output)
        {
            if (args.Contains(Action)) return ConnectionActionHost.Run(Arg(args, Action), api);
            var memPath = Arg(args, "--memory");
            var memory = LoadMemory(memPath);
            if (args.Contains(Check))
            {
                var s = reader.Read(args.Contains("--probe"));
                var a = ConnectionDoctor.Assess(s, memory);
                Track(memory, a);
                SaveMemory(memPath, memory);
                output.Write(Json.Write(new JObj { { "schema", "ccs-connection-check/1" }, { "assessment", a.ToJson() }, { "snapshot", s.ToJson() }, { "memory", memory.ToJson() }, { "simulated", reader is SimulatedConnection } }));
                return 0;
            }
            if (args.Contains(RepairFlag))
            {
                var wantInstance = Arg(args, "--expect-instance"); var wantRepair = Arg(args, "--expect-repair");
                if (string.IsNullOrEmpty(wantInstance) || string.IsNullOrEmpty(wantRepair) || memPath == null) return 2;
                var s = reader.Read(false);
                var a = ConnectionDoctor.Assess(s, memory);
                if (a.Console == null || a.Repair == ConnRepair.None || !PinnedDriver.Eq(a.Console.InstanceId, wantInstance) || a.Repair.ToString() != wantRepair)
                {
                    output.Write(Json.Write(new JObj { { "schema", "ccs-connection-repair/1" }, { "changed", true }, { "assessment", a.ToJson() } }));
                    return 4;
                }
                var r = ConnectionRepairFlow.Repair(a, s, reader, runner(), memory, NewOperationId());
                SaveMemory(memPath, memory);
                output.Write(Json.Write(r.ToJson()));
                return r.Verified ? 0 : 1;
            }
            return 2;
        }

        /// <summary>how many checks in a row found the right driver still starting (after a minute of them the doctor offers a device restart);
        /// a working connection or another device starts over</summary>
        static void Track(ConnMemory m, ConnAssessment a)
        {
            if (a.Console == null) return;
            if (!PinnedDriver.Eq(m.InstanceId, a.Console.InstanceId)) { m.InstanceId = a.Console.InstanceId; m.DeviceRestarts = 0; m.StartingChecks = 0; m.PowerCycleAsked = false; m.LastRepair = ""; m.BootUtcAtRepair = ""; }
            if (a.State == ConnState.Starting) m.StartingChecks++;
            else if (a.UsableNow) { m.StartingChecks = 0; m.DeviceRestarts = 0; m.PowerCycleAsked = false; m.Outcome = "verified"; }
            if (a.PersonSteps.Any(p => p.Contains("POWER switch")) && a.State == ConnState.DeviceFailed) m.PowerCycleAsked = true;
        }

        public static ConnMemory LoadMemory(string path)
        {
            try { return path != null && File.Exists(path) ? ConnMemory.From(Json.Parse(File.ReadAllText(path))) : new ConnMemory(); }
            catch { return new ConnMemory(); }   // an unreadable note only means the repair history starts over; it never authorizes anything
        }
        static void SaveMemory(string path, ConnMemory m)
        {
            if (path == null) return;
            var dir = Path.GetDirectoryName(Path.GetFullPath(path)); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            CcsBackup.Library.Durable.WriteAtomic(path, Json.Write(m.ToJson()));
        }
        static string NewOperationId() { var b = new byte[16]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return Hex.Of(b); }
    }

    /// <summary>Test only (CCS_CONNECTION_SIMULATE=FILE, for checking the app's own connection screens in Windows Sandbox): the console's devices
    /// as the file describes them, never Windows' own. FILE: {"before": snapshot, "after": snapshot, "repair_exit": n} (snapshot: ConnSnapshot's
    /// JSON). A check reads "before" until a repair has run, then "after"; the repair's administrator step is not run: its exit code is
    /// repair_exit (1223: the person refused Windows' permission). FILE.repaired marks that the repair ran.</summary>
    public sealed class SimulatedConnection : IConnectionReader, IElevatedRunner
    {
        readonly string path;
        public SimulatedConnection(string path) { this.path = path; }
        public string Kind => "simulated";
        System.Collections.Generic.Dictionary<string, object> Doc() => Json.Parse(File.ReadAllText(path));
        public ConnSnapshot Read(bool probe)
        {
            var d = Doc(); var after = File.Exists(path + ".repaired") && d.O("after") != null;
            return ConnSnapshot.From(d.O(after ? "after" : "before") ?? new System.Collections.Generic.Dictionary<string, object>());
        }
        public int Run(string arguments)
        {
            int code = (int)Doc().L("repair_exit", 0);
            if (code == 1223) throw new ElevationCanceledException();
            File.WriteAllText(path + ".repaired", arguments.Length.ToString()); return code;
        }
    }
}
