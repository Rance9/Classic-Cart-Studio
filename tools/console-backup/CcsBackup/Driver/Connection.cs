// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The console's USB connection on this PC, as data, and what it needs before Classic Cart Studio or Workbench can use it. Nothing here
// changes the PC: IConnectionReader reads (WindowsConnectionReader: Connection.Windows.cs), ConnectionDoctor decides, and the one place that
// changes anything is the administrator step (ConnectionActions.cs), which repairs only the console it proved.
// The console reaches Windows in one of two ways:
//   1F3A:EFE8  the console's Allwinner boot ROM (FEL) and its USB shell (clovershell): Windows' WinUSB driver (DriverSetup.cs)
//   04E8:6863  the network connection of a console running hakchi (its S92rndis gadget borrows Samsung's tethering identity, with the product
//              string "classic"): Windows' own Remote NDIS driver gives it a network adapter with a link-local address, and the console
//              answers at 169.254.13.37. A real Samsung phone has the same identity with another product string: it is never this console
//              and nothing here ever changes it.
// Windows may pick Samsung's driver for the console (it matches the identity exactly), leave the device disabled, fail to start it (codes 31,
// 43), wait for a restart, or bring up its adapter without an address. Each is a state below with the person's next step and, where Classic
// Cart Studio can fix it, one repair with Windows' permission. Ready means the device, its driver, its adapter and its address are right AND
// the console answers there; the caller still identifies the console itself before any task (a working connection is never a console's
// identity or a permission to write).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CcsBackup.Driver
{
    public static class ConsoleUsb
    {
        public const ushort RndisVid = 0x04E8, RndisPid = 0x6863, FelVid = 0x1F3A, FelPid = 0xEFE8;
        public const string RndisProduct = "classic";          // hakchi's S92rndis product string
        public const string ConsoleAddress = "169.254.13.37";   // the console's own address on that connection
        public const string NetClassGuid = "{4D36E972-E325-11CE-BFC1-08002BE10318}";
        /// <summary>Windows' own Remote NDIS services (the in-box wceisvista.inf and rndiscmp.inf drivers)</summary>
        public static readonly string[] MicrosoftRndisServices = { "usbrndis6", "rndismp6", "rndismp", "usb80236" };
        public static bool IsInterface(string instanceId) => (instanceId ?? "").IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>one device instance Windows knows for one of the console's identities (present or not), with its driver and state</summary>
    public sealed class ConnNode
    {
        public string InstanceId, ParentId = "", Product = "", Service = "", InfPath = "", Provider = "", ClassGuid = "", AdapterId = "";
        public List<string> HardwareIds = new List<string>();
        public bool Present, Started, NeedsRestart;
        public int ProblemCode;
        public bool Fel => HardwareIds.Any(h => UsbId.Matches(h, ConsoleUsb.FelVid, ConsoleUsb.FelPid));
        public bool Rndis => HardwareIds.Any(h => UsbId.Matches(h, ConsoleUsb.RndisVid, ConsoleUsb.RndisPid));
        public bool IsInterface => ConsoleUsb.IsInterface(InstanceId);
        public bool Bound => !string.IsNullOrEmpty(Service) || !string.IsNullOrEmpty(InfPath);
        /// <summary>Windows' own in-box Remote NDIS driver (not a published oemNN.inf, provider Microsoft, one of its services)</summary>
        public bool MicrosoftRndis => Bound && !UsbId.IsPublishedName(System.IO.Path.GetFileName(InfPath)) && PinnedDriver.Eq(Provider, "Microsoft")
            && ConsoleUsb.MicrosoftRndisServices.Any(s => PinnedDriver.Eq(s, Service));
        public bool Disabled => ProblemCode == 22;   // CM_PROB_DISABLED

        public JObj ToJson() => new JObj { { "instance_id", InstanceId }, { "parent_id", ParentId }, { "product", Product }, { "hardware_ids", HardwareIds }, { "present", Present },
            { "started", Started }, { "service", Service }, { "inf", InfPath }, { "provider", Provider }, { "class_guid", ClassGuid }, { "problem_code", ProblemCode },
            { "needs_restart", NeedsRestart }, { "adapter_id", AdapterId } };
        public static ConnNode From(Dictionary<string, object> d) => d == null ? null : new ConnNode
        {
            InstanceId = d.S("instance_id"), ParentId = d.S("parent_id") ?? "", Product = (d.S("product") ?? "").Trim(), HardwareIds = DeviceBinding.Strs(d.A("hardware_ids")), Present = d.B("present"),
            Started = d.B("started"), Service = d.S("service") ?? "", InfPath = d.S("inf") ?? "", Provider = d.S("provider") ?? "", ClassGuid = d.S("class_guid") ?? "",
            ProblemCode = (int)d.L("problem_code", 0), NeedsRestart = d.B("needs_restart"), AdapterId = d.S("adapter_id") ?? "",
        };
    }

    /// <summary>a network adapter Windows made for a device (matched by its NetCfgInstanceId)</summary>
    public sealed class ConnAdapter
    {
        public string Id = "", Name = "";
        public bool Up;
        public int IfIndex;
        public List<string> Ipv4 = new List<string>();
        public bool LinkLocal => Ipv4.Any(a => a.StartsWith("169.254.", StringComparison.Ordinal));
        public JObj ToJson() => new JObj { { "id", Id }, { "name", Name }, { "up", Up }, { "if_index", IfIndex }, { "ipv4", Ipv4 } };
        public static ConnAdapter From(Dictionary<string, object> d) => d == null ? null : new ConnAdapter
        { Id = d.S("id") ?? "", Name = d.S("name") ?? "", Up = d.B("up"), IfIndex = (int)d.L("if_index", 0), Ipv4 = DeviceBinding.Strs(d.A("ipv4")) };
    }

    public sealed class ConnSnapshot
    {
        public string TakenUtc = "", BootUtc = "";
        public List<ConnNode> Nodes = new List<ConnNode>();
        public List<ConnAdapter> Adapters = new List<ConnAdapter>();
        public bool? ConsoleAnswers;            // a TCP connection to 169.254.13.37:22 was accepted (null: not tried)
        public ConnAdapter AdapterOf(ConnNode n) => n == null || string.IsNullOrEmpty(n.AdapterId) ? null : Adapters.FirstOrDefault(a => PinnedDriver.Eq(a.Id, n.AdapterId));
        public IEnumerable<ConnNode> ChildrenOf(ConnNode n) => Nodes.Where(c => PinnedDriver.Eq(c.ParentId, n.InstanceId));
        public JObj ToJson() => new JObj { { "schema", "ccs-connection-snapshot/1" }, { "taken_utc", TakenUtc }, { "boot_utc", BootUtc }, { "nodes", Nodes.Select(n => (object)n.ToJson()).ToList() },
            { "adapters", Adapters.Select(a => (object)a.ToJson()).ToList() }, { "console_answers", ConsoleAnswers } };
        public static ConnSnapshot From(Dictionary<string, object> d)
        {
            var s = new ConnSnapshot { TakenUtc = d.S("taken_utc") ?? "", BootUtc = d.S("boot_utc") ?? "" };
            foreach (var o in d.A("nodes") ?? new List<object>()) s.Nodes.Add(ConnNode.From(o as Dictionary<string, object>));
            foreach (var o in d.A("adapters") ?? new List<object>()) s.Adapters.Add(ConnAdapter.From(o as Dictionary<string, object>));
            s.ConsoleAnswers = d.ContainsKey("console_answers") && d["console_answers"] is bool b ? b : (bool?)null;
            return s;
        }
    }

    public interface IConnectionReader
    {
        string Kind { get; }
        /// <summary>the console's devices, their adapters and when Windows last started; probe: also try the console's address (port 22)</summary>
        ConnSnapshot Read(bool probe);
    }

    public enum ConnState
    {
        NotConnected,        // no console device present
        Ready,               // network connection working and the console answers at its address
        FelReady,            // the console's boot ROM / USB shell, with a driver Workbench can use (DriverSetup decides the rest)
        FelNeedsDriver,      // the boot ROM / USB shell without a usable driver (DriverSetup offers Workbench's)
        FelDriverFailed,     // a driver is bound but Windows reports a problem with the device
        WrongDriver,         // the network connection uses a driver other than Windows' own Remote NDIS driver (usually Samsung's)
        NoDriver,            // the network connection has no driver
        Disabled,            // the device is disabled in Windows
        DeviceFailed,        // Windows reports a problem starting the device (codes 10, 31, 43 and others)
        RestartRequired,     // Windows needs a restart to finish a change to this device
        Starting,            // the driver is right; Windows is still setting up the adapter or its address
        NotAnswering,        // adapter and address are right, but the console does not answer at its address
        FixedAddress,        // the adapter has a fixed address on another network, so it cannot reach the console
        SeveralConsoles,     // more than one console is connected
        OnlyOtherDevices,    // only devices with the same identity that are not a console (such as a Samsung phone)
    }

    public enum ConnRepair { None, BindMicrosoftRndis, Enable, RestartDevice, AutomaticAddress }

    /// <summary>how the console is connected now, as Console Browser's check-up asks before it starts (Workbench.cs): in recovery mode (its
    /// boot ROM's USB identity: the check-up runs there), on its usual menu (hakchi's network connection: the check-up does not run there
    /// and nothing restarts the console for it), more than one console, or none Windows sees (a console on its usual menu without hakchi
    /// is not visible over USB at all)</summary>
    public enum ConsoleMode { None, Normal, Recovery, Several }

    /// <summary>what the person sees and can do: the state, plain words, the one repair Classic Cart Studio can make (with Windows'
    /// permission), and steps only the person can take (switches and cables)</summary>
    public sealed class ConnAssessment
    {
        public ConnState State;
        public ConnNode Console;                 // the console's device (for a repair, the only device it touches)
        public ConnRepair Repair;
        public string Title = "", Detail = "";
        public List<string> PersonSteps = new List<string>();
        public List<string> Ignored = new List<string>();   // other devices with the console's identity, left alone
        public bool UsableNow => State == ConnState.Ready || State == ConnState.FelReady;
        public bool WaitAndRecheck => State == ConnState.Starting;
        public JObj ToJson() => new JObj { { "schema", "ccs-connection-assessment/1" }, { "state", State.ToString() }, { "usable", UsableNow }, { "repair", Repair.ToString() },
            { "title", Title }, { "detail", Detail }, { "person_steps", PersonSteps }, { "ignored", Ignored }, { "wait_and_recheck", WaitAndRecheck },
            { "console", Console?.ToJson() } };
    }

    /// <summary>what Classic Cart Studio remembers between checks about one repair (data folder, connection-repair.json): which device,
    /// what was done, and when Windows last started then, so a restart is noticed and the console is checked again from the start</summary>
    public sealed class ConnMemory
    {
        public string InstanceId = "", LastRepair = "", BootUtcAtRepair = "", Outcome = "";
        public int DeviceRestarts, StartingChecks;
        public bool PowerCycleAsked;
        public bool RestartedSince(string bootUtc) => !string.IsNullOrEmpty(BootUtcAtRepair) && string.CompareOrdinal(bootUtc ?? "", BootUtcAtRepair) > 0;
        public JObj ToJson() => new JObj { { "schema", "ccs-connection-memory/1" }, { "instance_id", InstanceId }, { "last_repair", LastRepair }, { "boot_utc_at_repair", BootUtcAtRepair },
            { "outcome", Outcome }, { "device_restarts", DeviceRestarts }, { "starting_checks", StartingChecks }, { "power_cycle_asked", PowerCycleAsked } };
        public static ConnMemory From(Dictionary<string, object> d) => d == null ? new ConnMemory() : new ConnMemory
        {
            InstanceId = d.S("instance_id") ?? "", LastRepair = d.S("last_repair") ?? "", BootUtcAtRepair = d.S("boot_utc_at_repair") ?? "", Outcome = d.S("outcome") ?? "",
            DeviceRestarts = (int)d.L("device_restarts", 0), StartingChecks = (int)d.L("starting_checks", 0), PowerCycleAsked = d.B("power_cycle_asked"),
        };
    }

    public static class ConnectionDoctor
    {
        public const int StartingChecksBeforeRepair = 6;   // about a minute of rechecks (10 s apart) before an adapter without an address is restarted
        public const int DeviceRestartsBeforePowerCycle = 1;

        /// <summary>the console's own device among those present: the device itself (not one of its interfaces) whose product is "classic";
        /// the FEL identity is the console's own boot ROM</summary>
        static bool IsConsole(ConnNode n) => n.Present && !n.IsInterface && (n.Fel || n.Rndis && PinnedDriver.Eq(n.Product, ConsoleUsb.RndisProduct));

        public static ConnAssessment Assess(ConnSnapshot s, ConnMemory memory = null)
        {
            memory = memory ?? new ConnMemory();
            var a = new ConnAssessment();
            var consoles = s.Nodes.Where(IsConsole).ToList();
            foreach (var n in s.Nodes.Where(n => n.Present && !n.IsInterface && n.Rndis && !IsConsole(n)))
                a.Ignored.Add(global::CcsBackup.L10n.Msg.T("workbench.connection.device_with_the_same_usb_identity", "null_or_empty", (string.IsNullOrEmpty(n.Product) ? "yes" : "no"), "product", !(string.IsNullOrEmpty(n.Product)) ? (object)(n.Product) : null));
            if (consoles.Count > 1)
            {
                a.State = ConnState.SeveralConsoles; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.more_than_one_console_is_connected");
                a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.classic_cart_studio_works_with_one");
                a.PersonSteps.Add(global::CcsBackup.L10n.Msg.T("workbench.connection.connect_only_the_console_you_want"));
                return a;
            }
            if (consoles.Count == 0)
            {
                a.State = a.Ignored.Count > 0 ? ConnState.OnlyOtherDevices : ConnState.NotConnected;
                a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.no_console_is_connected");
                a.Detail = a.Ignored.Count > 0 ? global::CcsBackup.L10n.Msg.T("workbench.connection.device_with_the_same_usb_identity_is_connected") : global::CcsBackup.L10n.Msg.T("workbench.connection.windows_does_not_see_a_console");
                a.PersonSteps.Add(global::CcsBackup.L10n.Msg.T("workbench.connection.connect_the_console_to_this_pc"));
                return a;
            }
            var c = a.Console = consoles[0];
            if (c.Fel) return AssessFel(a, c);

            // the network connection: the device, every interface under it, its adapter
            var kids = s.ChildrenOf(c).Where(k => k.Present).ToList();
            var foreign = new[] { c }.Concat(kids).FirstOrDefault(n => n.Bound && !n.MicrosoftRndis && !PinnedDriver.Eq(n.Service, "usbccgp"));
            bool sameRepairRestarted = PinnedDriver.Eq(memory.InstanceId, c.InstanceId) && memory.RestartedSince(s.BootUtc);
            if (c.NeedsRestart || c.ProblemCode == 14 || kids.Any(k => k.NeedsRestart || k.ProblemCode == 14 || k.ProblemCode == 21))
            {
                a.State = ConnState.RestartRequired; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_needs_to_restart_to_finish");
                a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_has_to_restart_to_finish");
                a.PersonSteps.Add(global::CcsBackup.L10n.Msg.T("workbench.connection.save_your_work_in_other_programs"));
                return a;
            }
            if (!c.Bound)
            {
                a.State = ConnState.NoDriver; a.Repair = ConnRepair.BindMicrosoftRndis; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.console_s_connection_has_no_driver");
                a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_did_not_set_up_a");
                return a;
            }
            if (foreign != null)
            {
                a.State = ConnState.WrongDriver; a.Repair = ConnRepair.BindMicrosoftRndis; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.console_uses_the_wrong_driver");
                a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_connected_the_console_with_which", "driver_words", DriverWords(foreign));
                return a;
            }
            if (c.Disabled)
            {
                a.State = ConnState.Disabled; a.Repair = ConnRepair.Enable; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.console_s_connection_is_turned_off");
                a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.console_s_device_is_disabled_in");
                return a;
            }
            if (c.ProblemCode != 0 || kids.Any(k => k.ProblemCode != 0 && k.ProblemCode != 22))
            {
                int code = c.ProblemCode != 0 ? c.ProblemCode : kids.First(k => k.ProblemCode != 0).ProblemCode;
                a.State = ConnState.DeviceFailed; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_could_not_start_the_console");
                a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_reports_a_problem_with_the", "code", code.ToString(CultureInfo.InvariantCulture));
                bool restartedHere = PinnedDriver.Eq(memory.InstanceId, c.InstanceId) && !sameRepairRestarted;
                if (!restartedHere || memory.DeviceRestarts < DeviceRestartsBeforePowerCycle) { a.Repair = ConnRepair.RestartDevice; a.Detail += " " + global::CcsBackup.L10n.Msg.T("workbench.connection.classic_cart_studio_can_restart_this"); }
                else if (!memory.PowerCycleAsked) a.PersonSteps.Add(global::CcsBackup.L10n.Msg.T("workbench.connection.turn_the_console_off_with_its"));
                else a.PersonSteps.Add(global::CcsBackup.L10n.Msg.T("workbench.connection.unplug_the_console_s_usb_cable"));
                return a;
            }
            var adapter = s.AdapterOf(c) ?? kids.Select(s.AdapterOf).FirstOrDefault(x => x != null);
            if (adapter == null || !adapter.Up || adapter.Ipv4.Count == 0)
            {
                a.State = ConnState.Starting; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_is_still_setting_up_the");
                a.Detail = adapter == null ? global::CcsBackup.L10n.Msg.T("workbench.connection.driver_is_right_and_windows_is") : !adapter.Up ? global::CcsBackup.L10n.Msg.T("workbench.connection.console_s_network_connection_is_not") : global::CcsBackup.L10n.Msg.T("workbench.connection.console_s_network_connection_has_no");
                if (memory.StartingChecks >= StartingChecksBeforeRepair && PinnedDriver.Eq(memory.InstanceId, c.InstanceId))
                { a.State = ConnState.DeviceFailed; a.Repair = ConnRepair.RestartDevice; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.console_s_connection_did_not_come"); a.Detail += " " + global::CcsBackup.L10n.Msg.T("workbench.connection.it_has_not_come_up_after"); }
                return a;
            }
            if (!adapter.LinkLocal)
            {
                a.State = ConnState.FixedAddress; a.Repair = ConnRepair.AutomaticAddress; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.console_s_connection_has_a_fixed");
                a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.network_connection_windows_made_for_the", "list", string.Join(", ", adapter.Ipv4));
                return a;
            }
            if (s.ConsoleAnswers == false)
            {
                a.State = ConnState.NotAnswering; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.console_does_not_answer");
                a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.connection_is_set_up_but_the");
                a.PersonSteps.Add(global::CcsBackup.L10n.Msg.T("workbench.connection.wait_until_the_console_shows_its"));
                return a;
            }
            a.State = ConnState.Ready; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.console_is_connected");
            a.Detail = s.ConsoleAnswers == true ? global::CcsBackup.L10n.Msg.T("workbench.connection.connection_works_and_the_console_answers") : global::CcsBackup.L10n.Msg.T("workbench.connection.connection_is_set_up");
            return a;
        }

        /// <summary>the console's mode from an assessment (null: this PC's devices could not be read, which says nothing about the console)</summary>
        public static ConsoleMode? ModeOf(ConnAssessment a) => a == null ? (ConsoleMode?)null : a.State == ConnState.SeveralConsoles ? ConsoleMode.Several
            : a.Console == null ? ConsoleMode.None : a.Console.Fel ? ConsoleMode.Recovery : ConsoleMode.Normal;

        static ConnAssessment AssessFel(ConnAssessment a, ConnNode c)
        {
            if (c.NeedsRestart || c.ProblemCode == 14)
            {
                a.State = ConnState.RestartRequired; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_needs_to_restart_to_finish");
                a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_has_to_restart_to_finish_setting_up");
                a.PersonSteps.Add(global::CcsBackup.L10n.Msg.T("workbench.connection.save_your_work_in_other_programs_and_restart"));
                return a;
            }
            if (!c.Bound || c.ProblemCode == 28) { a.State = ConnState.FelNeedsDriver; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.console_s_usb_driver_is_needed"); a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_has_no_driver_for_the"); return a; }
            if (c.Disabled) { a.State = ConnState.Disabled; a.Repair = ConnRepair.Enable; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.console_s_usb_device_is_turned"); a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.classic_cart_studio_can_turn_it"); return a; }
            if (c.ProblemCode != 0)
            {
                a.State = ConnState.FelDriverFailed; a.Repair = ConnRepair.RestartDevice; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_could_not_start_the_console_s_usb");
                a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.windows_reports_a_problem_with_the_console_s", "problem_code", c.ProblemCode.ToString(CultureInfo.InvariantCulture));
                return a;
            }
            a.State = ConnState.FelReady; a.Title = global::CcsBackup.L10n.Msg.T("workbench.connection.console_is_connected"); a.Detail = global::CcsBackup.L10n.Msg.T("workbench.connection.console_s_usb_connection_has_a");
            return a;
        }

        static string DriverWords(ConnNode n)
        {
            var who = string.IsNullOrEmpty(n.Provider) ? global::CcsBackup.L10n.Msg.T("workbench.connection.another_company_s_driver") : PinnedDriver.Eq(n.Provider, "Microsoft") ? global::CcsBackup.L10n.Msg.T("workbench.connection.different_windows_driver") : n.Provider + "'s driver";
            return who + (string.IsNullOrEmpty(n.Service) ? "" : " (" + n.Service + ")");
        }
    }
}
