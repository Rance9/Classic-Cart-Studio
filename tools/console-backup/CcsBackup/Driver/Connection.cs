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
                a.Ignored.Add("a device with the same USB identity whose name is \"" + (string.IsNullOrEmpty(n.Product) ? "unknown" : n.Product) + "\" (not a console; left as it is)");
            if (consoles.Count > 1)
            {
                a.State = ConnState.SeveralConsoles; a.Title = "More than one console is connected";
                a.Detail = "Classic Cart Studio works with one console at a time, so nothing was changed.";
                a.PersonSteps.Add("Connect only the console you want to use (for example, choose its position on your USB switch), then choose Check Again.");
                return a;
            }
            if (consoles.Count == 0)
            {
                a.State = a.Ignored.Count > 0 ? ConnState.OnlyOtherDevices : ConnState.NotConnected;
                a.Title = "No console is connected";
                a.Detail = a.Ignored.Count > 0 ? "A device with the same USB identity is connected, but it is not a console. Classic Cart Studio leaves it as it is." : "Windows does not see a console on USB right now.";
                a.PersonSteps.Add("Connect the console to this PC with its USB cable (if you use a USB switch, choose the console's position) and turn the console on, then choose Check Again.");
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
                a.State = ConnState.RestartRequired; a.Title = "Windows needs to restart to finish";
                a.Detail = "Windows has to restart to finish changing the console's connection. Your games and collections are not affected.";
                a.PersonSteps.Add("Save your work in other programs and restart Windows. Classic Cart Studio checks the connection again when you open it after the restart.");
                return a;
            }
            if (!c.Bound)
            {
                a.State = ConnState.NoDriver; a.Repair = ConnRepair.BindMicrosoftRndis; a.Title = "The console's connection has no driver";
                a.Detail = "Windows did not set up a driver for the console's network connection. Classic Cart Studio can set up Windows' own network driver for this console only.";
                return a;
            }
            if (foreign != null)
            {
                a.State = ConnState.WrongDriver; a.Repair = ConnRepair.BindMicrosoftRndis; a.Title = "The console uses the wrong driver";
                a.Detail = "Windows connected the console with " + DriverWords(foreign) + ", which cannot talk to it. Classic Cart Studio can switch this console, and only this console, to Windows' own network driver. Other devices, such as phones, keep their drivers.";
                return a;
            }
            if (c.Disabled)
            {
                a.State = ConnState.Disabled; a.Repair = ConnRepair.Enable; a.Title = "The console's connection is turned off in Windows";
                a.Detail = "The console's device is disabled in Windows. Classic Cart Studio can turn it back on.";
                return a;
            }
            if (c.ProblemCode != 0 || kids.Any(k => k.ProblemCode != 0 && k.ProblemCode != 22))
            {
                int code = c.ProblemCode != 0 ? c.ProblemCode : kids.First(k => k.ProblemCode != 0).ProblemCode;
                a.State = ConnState.DeviceFailed; a.Title = "Windows could not start the console's connection";
                a.Detail = "Windows reports a problem with the console's network connection (code " + code.ToString(CultureInfo.InvariantCulture) + ").";
                bool restartedHere = PinnedDriver.Eq(memory.InstanceId, c.InstanceId) && !sameRepairRestarted;
                if (!restartedHere || memory.DeviceRestarts < DeviceRestartsBeforePowerCycle) { a.Repair = ConnRepair.RestartDevice; a.Detail += " Classic Cart Studio can restart this device in Windows."; }
                else if (!memory.PowerCycleAsked) a.PersonSteps.Add("Turn the console off with its POWER switch, wait five seconds, and turn it on again (keep its USB cable connected). Then choose Check Again.");
                else a.PersonSteps.Add("Unplug the console's USB cable from the PC (or switch your USB switch away and back), plug it in again, wait for the console to finish starting, then choose Check Again. If it still fails, restart Windows and open Classic Cart Studio again.");
                return a;
            }
            var adapter = s.AdapterOf(c) ?? kids.Select(s.AdapterOf).FirstOrDefault(x => x != null);
            if (adapter == null || !adapter.Up || adapter.Ipv4.Count == 0)
            {
                a.State = ConnState.Starting; a.Title = "Windows is still setting up the console's connection";
                a.Detail = adapter == null ? "The driver is right, and Windows is still creating the console's network connection." : !adapter.Up ? "The console's network connection is not up yet." : "The console's network connection has no address yet.";
                if (memory.StartingChecks >= StartingChecksBeforeRepair && PinnedDriver.Eq(memory.InstanceId, c.InstanceId))
                { a.State = ConnState.DeviceFailed; a.Repair = ConnRepair.RestartDevice; a.Title = "The console's connection did not come up"; a.Detail += " It has not come up after a minute; Classic Cart Studio can restart this device in Windows."; }
                return a;
            }
            if (!adapter.LinkLocal)
            {
                a.State = ConnState.FixedAddress; a.Repair = ConnRepair.AutomaticAddress; a.Title = "The console's connection has a fixed address";
                a.Detail = "The network connection Windows made for the console has a fixed address (" + string.Join(", ", adapter.Ipv4) + "), so it cannot reach the console. Classic Cart Studio can set this connection, and only this one, to get its address automatically.";
                return a;
            }
            if (s.ConsoleAnswers == false)
            {
                a.State = ConnState.NotAnswering; a.Title = "The console does not answer";
                a.Detail = "The connection is set up, but the console does not answer at its address. It may still be starting.";
                a.PersonSteps.Add("Wait until the console shows its menu on the TV, then choose Check Again. If it still does not answer, turn the console off with its POWER switch, wait five seconds, turn it on again, and choose Check Again.");
                return a;
            }
            a.State = ConnState.Ready; a.Title = "The console is connected";
            a.Detail = s.ConsoleAnswers == true ? "The connection works and the console answers. Classic Cart Studio identifies the console before each task." : "The connection is set up.";
            return a;
        }

        static ConnAssessment AssessFel(ConnAssessment a, ConnNode c)
        {
            if (c.NeedsRestart || c.ProblemCode == 14)
            {
                a.State = ConnState.RestartRequired; a.Title = "Windows needs to restart to finish";
                a.Detail = "Windows has to restart to finish setting up the console's USB driver.";
                a.PersonSteps.Add("Save your work in other programs and restart Windows. Then open the task again; it checks the driver first.");
                return a;
            }
            if (!c.Bound || c.ProblemCode == 28) { a.State = ConnState.FelNeedsDriver; a.Title = "The console's USB driver is needed"; a.Detail = "Windows has no driver for the console's USB connection yet."; return a; }
            if (c.Disabled) { a.State = ConnState.Disabled; a.Repair = ConnRepair.Enable; a.Title = "The console's USB device is turned off in Windows"; a.Detail = "Classic Cart Studio can turn it back on."; return a; }
            if (c.ProblemCode != 0)
            {
                a.State = ConnState.FelDriverFailed; a.Repair = ConnRepair.RestartDevice; a.Title = "Windows could not start the console's USB device";
                a.Detail = "Windows reports a problem with the console's USB device (code " + c.ProblemCode.ToString(CultureInfo.InvariantCulture) + "). Classic Cart Studio can restart this device in Windows.";
                return a;
            }
            a.State = ConnState.FelReady; a.Title = "The console is connected"; a.Detail = "The console's USB connection has a driver.";
            return a;
        }

        static string DriverWords(ConnNode n)
        {
            var who = string.IsNullOrEmpty(n.Provider) ? "another company's driver" : PinnedDriver.Eq(n.Provider, "Microsoft") ? "a different Windows driver" : n.Provider + "'s driver";
            return who + (string.IsNullOrEmpty(n.Service) ? "" : " (" + n.Service + ")");
        }
    }
}
