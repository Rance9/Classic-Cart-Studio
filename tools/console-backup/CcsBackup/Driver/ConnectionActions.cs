// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Repairing the console's USB connection: the one repair an assessment offers (ConnectionDoctor), for the one device it proved is the console,
// with Windows' permission. The window (Classic Cart Studio, or Workbench in either launch mode) plans it; the administrator step (this same
// program started again by Windows with "runas" and "--connection-action <request>", hidden, before any window) re-reads that device and does
// it only while the device is still exactly the one planned:
//   BindMicrosoftRndis  Windows' own in-box Remote NDIS driver (provider Microsoft, an INF that is part of Windows) chosen from the drivers
//                       Windows itself lists as compatible with THIS device instance, and installed on that instance only (DiInstallDevice).
//                       No driver package is added or removed; Samsung's or any other company's package stays on the PC for its own devices.
//   Enable              the device turned back on (DIF_PROPERTYCHANGE, DICS_ENABLE)
//   RestartDevice       the device stopped and started again by Windows (DIF_PROPERTYCHANGE, DICS_PROPCHANGE)
//   AutomaticAddress    that device's own network adapter (by its interface index, read again) set to get its address automatically
// It never touches a device whose reported product is not the console's, an interface instead of the device, or a device that changed since
// the plan; it never restarts Windows or the console. The exit code is only the step's own account: the window reads the PC back and checks
// the connection again (ConnectionRepairFlow) and says the repair worked only when that check does.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CcsBackup.Driver
{
    public sealed class ConnectionActionRequest
    {
        public const string Schema = "ccs-connection-action/1";
        public string OperationId, InstanceId, Repair;
        public string ExpectService = "", ExpectInf = "";
        public int ExpectProblem, IfIndex;
        public bool Fel;

        public static ConnectionActionRequest For(ConnAssessment a, ConnSnapshot s, string operationId)
        {
            if (a?.Console == null || a.Repair == ConnRepair.None) throw new InvalidOperationException("this state has no repair");
            var adapter = s.AdapterOf(a.Console) ?? s.ChildrenOf(a.Console).Select(s.AdapterOf).FirstOrDefault(x => x != null);
            return new ConnectionActionRequest { OperationId = operationId, InstanceId = a.Console.InstanceId, Repair = a.Repair.ToString(), ExpectService = a.Console.Service ?? "",
                ExpectInf = a.Console.InfPath ?? "", ExpectProblem = a.Console.ProblemCode, IfIndex = a.Repair == ConnRepair.AutomaticAddress ? adapter?.IfIndex ?? 0 : 0, Fel = a.Console.Fel };
        }

        public JObj ToJson() => new JObj { { "schema", Schema }, { "operation_id", OperationId }, { "instance_id", InstanceId }, { "repair", Repair }, { "expect_service", ExpectService },
            { "expect_inf", ExpectInf }, { "expect_problem", ExpectProblem }, { "if_index", IfIndex }, { "fel", Fel } };
        public string Encode() => Convert.ToBase64String(Encoding.UTF8.GetBytes(Json.Write(ToJson()))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static ConnectionActionRequest Decode(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 4000 || s.Any(c => !(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-' || c == '_')))
                throw new FormatException(global::CcsBackup.L10n.Msg.T("workbench.connection_actions.connection_request_is_not_one_encoded"));
            var b = s.Replace('-', '+').Replace('_', '/'); b += new string('=', (4 - b.Length % 4) % 4);
            var d = Json.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b)));
            if (d.S("schema") != Schema) throw new FormatException(global::CcsBackup.L10n.Msg.T("workbench.connection_actions.not_a_connection_request"));
            var r = new ConnectionActionRequest { OperationId = d.S("operation_id"), InstanceId = d.S("instance_id"), Repair = d.S("repair"), ExpectService = d.S("expect_service") ?? "",
                ExpectInf = d.S("expect_inf") ?? "", ExpectProblem = (int)d.L("expect_problem", 0), IfIndex = (int)d.L("if_index", 0), Fel = d.B("fel") };
            if (!Hex.IsHex(r.OperationId, 32)) throw new FormatException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.request_names_no_operation"));
            if (string.IsNullOrEmpty(r.InstanceId) || r.InstanceId.Length > 400 || ConsoleUsb.IsInterface(r.InstanceId)) throw new FormatException(global::CcsBackup.L10n.Msg.T("workbench.connection_actions.request_names_no_console_device"));
            if (!Enum.TryParse<ConnRepair>(r.Repair, out var k) || k == ConnRepair.None) throw new FormatException(global::CcsBackup.L10n.Msg.T("workbench.connection_actions.unknown_repair"));
            if (r.Fel && k == ConnRepair.BindMicrosoftRndis || k == ConnRepair.AutomaticAddress && r.IfIndex <= 0) throw new FormatException(global::CcsBackup.L10n.Msg.T("workbench.connection_actions.that_repair_does_not_fit_that"));
            return r;
        }
    }

    public enum StateChange { Enable = 1, Restart = 3 }   // DICS_ENABLE, DICS_PROPCHANGE

    /// <summary>a driver Windows lists as compatible with one device instance</summary>
    public sealed class CompatibleDriver { public string Description = "", Provider = "", InfName = ""; }

    /// <summary>the system functions the administrator step uses (WindowsConnectionApi; a fake in the tests)</summary>
    public interface ISystemConnectionApi
    {
        bool Elevated { get; }
        string NotNative { get; }
        /// <summary>the device instance as Windows has it now (null when it is not present)</summary>
        ConnNode Node(string instanceId);
        /// <summary>the adapter's interface index as Windows has it now for that device (0 when none)</summary>
        int AdapterIndex(string instanceId);
        SystemResult BindCompatible(string instanceId, Func<CompatibleDriver, bool> choose, out CompatibleDriver chosen);
        SystemResult ChangeState(string instanceId, StateChange change);
        SystemResult AutomaticAddress(int ifIndex);
    }

    public static class ConnectionExit
    {
        public const int Done = 0, DoneRestartNeeded = 3010;
        public const int GateClosed = 0x43431001, BadRequest = 0x43431002, NotElevated = 0x43431003, NotNative = 0x43431004, Gone = 0x43431005, NotTheConsole = 0x43431006,
            StateChanged = 0x43431007, NoMicrosoftDriver = 0x43431008, Unexpected = 0x43431009;
        public static string Words(int code)
        {
            switch (code)
            {
                case Done: return "done";
                case DoneRestartNeeded: return global::CcsBackup.L10n.Msg.T("workbench.connection_actions.done_windows_needs_a_restart_to");
                case 1223: return global::CcsBackup.L10n.Msg.T("workbench.connection_actions.windows_did_not_give_permission_the");
                case GateClosed: return Gate.DriverText;
                case BadRequest: return global::CcsBackup.L10n.Msg.T("workbench.connection_actions.administrator_step_did_not_accept_the");
                case NotElevated: return global::CcsBackup.L10n.Msg.T("workbench.engine_shared.administrator_step_ran_without_administrator_permission");
                case NotNative: return global::CcsBackup.L10n.Msg.T("workbench.connection_actions.this_copy_is_not_made_for");
                case Gone: return global::CcsBackup.L10n.Msg.T("workbench.connection_actions.console_s_device_is_no_longer");
                case NotTheConsole: return global::CcsBackup.L10n.Msg.T("workbench.connection_actions.device_is_not_the_console_so");
                case StateChanged: return global::CcsBackup.L10n.Msg.T("workbench.connection_actions.console_s_device_changed_since_it");
                case NoMicrosoftDriver: return global::CcsBackup.L10n.Msg.T("workbench.connection_actions.windows_does_not_list_its_own");
                case Unexpected: return global::CcsBackup.L10n.Msg.T("workbench.engine_shared.administrator_step_stopped_unexpectedly");
                default: return global::CcsBackup.L10n.Msg.T("workbench.connection_actions.windows_stopped_the_change_error", "code", code.ToString());
            }
        }
    }

    /// <summary>the administrator step (runs in the elevated process); returns its exit code</summary>
    public static class ConnectionActionHost
    {
        public static int Run(string encoded, Func<ISystemConnectionApi> open)
        {
            if (!Gate.DriverChanges) return ConnectionExit.GateClosed;
            ConnectionActionRequest r;
            try { r = ConnectionActionRequest.Decode(encoded); } catch (FormatException) { return ConnectionExit.BadRequest; }
            try { return Run(r, open()); }
            catch (Exception) { return ConnectionExit.Unexpected; }
        }

        public static int Run(ConnectionActionRequest r, ISystemConnectionApi api)
        {
            if (!api.Elevated) return ConnectionExit.NotElevated;
            if (api.NotNative != null) return ConnectionExit.NotNative;
            var n = api.Node(r.InstanceId);
            if (n == null || !n.Present) return ConnectionExit.Gone;
            if (n.IsInterface || (r.Fel ? !n.Fel : !(n.Rndis && PinnedDriver.Eq(n.Product, ConsoleUsb.RndisProduct)))) return ConnectionExit.NotTheConsole;
            if (!PinnedDriver.Eq(n.Service, r.ExpectService) || !PinnedDriver.Eq(n.InfPath, r.ExpectInf) || n.ProblemCode != r.ExpectProblem) return ConnectionExit.StateChanged;
            SystemResult res;
            switch ((ConnRepair)Enum.Parse(typeof(ConnRepair), r.Repair))
            {
                case ConnRepair.BindMicrosoftRndis:
                    res = api.BindCompatible(r.InstanceId, IsMicrosoftRndis, out var chosen);
                    if (!res.Ok && res.Error == ConnectionExit.NoMicrosoftDriver) return ConnectionExit.NoMicrosoftDriver;
                    break;
                case ConnRepair.Enable: res = api.ChangeState(r.InstanceId, StateChange.Enable); break;
                case ConnRepair.RestartDevice: res = api.ChangeState(r.InstanceId, StateChange.Restart); break;
                case ConnRepair.AutomaticAddress:
                    if (api.AdapterIndex(r.InstanceId) != r.IfIndex) return ConnectionExit.StateChanged;
                    res = api.AutomaticAddress(r.IfIndex); break;
                default: return ConnectionExit.BadRequest;
            }
            if (!res.Ok) return res.Error;
            return res.NeedsRestart ? ConnectionExit.DoneRestartNeeded : ConnectionExit.Done;
        }

        /// <summary>Windows' own in-box Remote NDIS driver: provider Microsoft, an INF that is part of Windows (not a published oemNN.inf),
        /// described as Remote NDIS</summary>
        public static bool IsMicrosoftRndis(CompatibleDriver d) => d != null && PinnedDriver.Eq(d.Provider, "Microsoft") && !UsbId.IsPublishedName(d.InfName)
            && !string.IsNullOrEmpty(d.InfName) && (d.Description ?? "").IndexOf("Remote NDIS", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>among Windows' own Remote NDIS drivers for the device: wceisvista.inf first (the one the console was seen working with),
        /// then rndiscmp.inf, then any other</summary>
        public static int Preference(CompatibleDriver d) => PinnedDriver.Eq(d?.InfName, "wceisvista.inf") ? 2 : PinnedDriver.Eq(d?.InfName, "rndiscmp.inf") ? 1 : 0;
    }

    /// <summary>The window's side of one repair: the step with Windows' permission, then the PC read back and the connection assessed again.
    /// Only that new assessment decides what the person is told; an exit code alone never says a repair worked.</summary>
    public sealed class ConnectionRepairResult
    {
        public ConnAssessment Before, After;
        public ConnSnapshot AfterSnapshot;
        public int ExitCode;
        public bool PermissionRefused, Verified, RestartRequired;
        public string StepWords = "";
        public JObj ToJson() => new JObj { { "schema", "ccs-connection-repair/1" }, { "repair", Before?.Repair.ToString() }, { "exit_code", ExitCode }, { "step", StepWords },
            { "permission_refused", PermissionRefused }, { "verified", Verified }, { "restart_required", RestartRequired }, { "before", Before?.ToJson() }, { "after", After?.ToJson() } };
    }

    public static class ConnectionRepairFlow
    {
        /// <summary>run the assessment's repair through runner ("--connection-action ..."), then read and assess again; memory is updated</summary>
        public static ConnectionRepairResult Repair(ConnAssessment before, ConnSnapshot beforeSnapshot, IConnectionReader reader, IElevatedRunner runner, ConnMemory memory, string operationId)
        {
            var req = ConnectionActionRequest.For(before, beforeSnapshot, operationId);
            var res = new ConnectionRepairResult { Before = before };
            try { res.ExitCode = runner.Run("--connection-action " + req.Encode()); }
            catch (ElevationCanceledException) { res.ExitCode = 1223; res.PermissionRefused = true; }
            res.StepWords = ConnectionExit.Words(res.ExitCode);
            if (!PinnedDriver.Eq(memory.InstanceId, before.Console.InstanceId)) { memory.InstanceId = before.Console.InstanceId; memory.DeviceRestarts = 0; memory.StartingChecks = 0; memory.PowerCycleAsked = false; }
            if (!res.PermissionRefused)
            {
                memory.LastRepair = before.Repair.ToString(); memory.BootUtcAtRepair = beforeSnapshot.BootUtc;
                if (before.Repair == ConnRepair.RestartDevice) memory.DeviceRestarts++;
                memory.StartingChecks = 0;
            }
            // Windows takes a moment to start the device again: the caller rechecks while the new assessment says it is still starting
            res.AfterSnapshot = reader.Read(true);
            res.After = ConnectionDoctor.Assess(res.AfterSnapshot, memory);
            res.RestartRequired = res.After.State == ConnState.RestartRequired || res.ExitCode == ConnectionExit.DoneRestartNeeded && !res.After.UsableNow;
            res.Verified = res.After.UsableNow;
            memory.Outcome = res.Verified ? "verified" : res.RestartRequired ? "restart-required" : res.PermissionRefused ? "permission-refused" : res.After.State.ToString();
            return res;
        }
    }
}
