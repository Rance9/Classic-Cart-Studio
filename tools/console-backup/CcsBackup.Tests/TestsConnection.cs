// Classic Cart Studio console backup and restore engine tests: the console's USB connection check and repair (Driver/Connection*.cs) on a
// simulated PC that replays the recorded cases: Samsung's driver on the console, a removal waiting for a restart, code 31 before and code 43
// after the restart, a console power cycle, a disabled device, an adapter without an address or with a fixed one, a real phone with the same
// identity, two consoles, a refused permission prompt, a step whose report is not what happened, a device that changed before the step, a
// new USB port. Nothing here touches this PC's devices or drivers. GPL-3.0-or-later.
using CcsBackup.Driver;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    /// <summary>a PC as the connection code sees it: device instances, adapters, Windows' start time, and what each system call does</summary>
    sealed class FakeConnPc : IConnectionReader, ISystemConnectionApi, IElevatedRunner
    {
        public List<ConnNode> Nodes = new List<ConnNode>();
        public List<ConnAdapter> Adapters = new List<ConnAdapter>();
        public DateTime Boot = new DateTime(2026, 11, 28, 7, 0, 0, DateTimeKind.Utc);
        public bool ConsoleAnswers, ElevatedProcess = true, RefusePrompt, IgnoreChanges;
        public Func<ConnNode, ConnNode> AfterBind;          // what installing Windows' driver does to the device (scenario)
        public Func<ConnNode, ConnNode> AfterRestartDevice; // what restarting it does
        public List<string> Calls = new List<string>();
        public List<CompatibleDriver> Compatible = new List<CompatibleDriver>
        {
            new CompatibleDriver { Description = "SAMSUNG Mobile USB Remote NDIS Network Device", Provider = "SAMSUNG Electronics Co., Ltd.", InfName = "oem41.inf" },
            new CompatibleDriver { Description = "Remote NDIS Compatible Device", Provider = "Microsoft", InfName = "rndiscmp.inf" },
            new CompatibleDriver { Description = "Remote NDIS based Internet Sharing Device", Provider = "Microsoft", InfName = "wceisvista.inf" },
            new CompatibleDriver { Description = "Remote NDIS Compatible Device", Provider = "Contoso Tools", InfName = "oem77.inf" },
        };

        public string Kind => "fake";
        public ConnSnapshot Read(bool probe)
        {
            var s = new ConnSnapshot { TakenUtc = "2026-12-03T12:00:00Z", BootUtc = Boot.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") };
            foreach (var n in Nodes) s.Nodes.Add(ConnNode.From(CcsBackup.Json.Parse(CcsBackup.Json.Write(n.ToJson()))));
            foreach (var a in Adapters) s.Adapters.Add(ConnAdapter.From(CcsBackup.Json.Parse(CcsBackup.Json.Write(a.ToJson()))));
            if (probe && s.Adapters.Any(a => a.Up && a.LinkLocal)) s.ConsoleAnswers = ConsoleAnswers;
            return s;
        }
        // ISystemConnectionApi
        public bool Elevated => ElevatedProcess;
        public string NotNative => null;
        public ConnNode Node(string id) => Read(false).Nodes.FirstOrDefault(n => n.InstanceId == id);
        public int AdapterIndex(string id) { var s = Read(false); var n = s.Nodes.FirstOrDefault(x => x.InstanceId == id); return (s.AdapterOf(n) ?? s.ChildrenOf(n).Select(s.AdapterOf).FirstOrDefault(a => a != null))?.IfIndex ?? 0; }
        public SystemResult BindCompatible(string id, Func<CompatibleDriver, bool> choose, out CompatibleDriver chosen)
        {
            Calls.Add("bind " + id); chosen = Compatible.Where(choose).OrderByDescending(ConnectionActionHost.Preference).FirstOrDefault();
            if (chosen == null) return SystemResult.Failed(ConnectionExit.NoMicrosoftDriver);
            Calls.Add("chose " + chosen.InfName);
            var i = Nodes.FindIndex(n => n.InstanceId == id); var restart = false;
            if (!IgnoreChanges && AfterBind != null) { var nn = AfterBind(Nodes[i]); restart = nn.NeedsRestart; Nodes[i] = nn; }
            return SystemResult.Done(restart);
        }
        public SystemResult ChangeState(string id, StateChange c)
        {
            Calls.Add(c + " " + id); var i = Nodes.FindIndex(n => n.InstanceId == id);
            if (IgnoreChanges) return SystemResult.Done(false);
            if (c == StateChange.Enable) { Nodes[i].ProblemCode = 0; Nodes[i].Started = true; }
            else if (AfterRestartDevice != null) Nodes[i] = AfterRestartDevice(Nodes[i]);
            return SystemResult.Done(false);
        }
        public SystemResult AutomaticAddress(int ifIndex) { Calls.Add("auto-address " + ifIndex); var a = Adapters.First(x => x.IfIndex == ifIndex); if (!IgnoreChanges) a.Ipv4 = new List<string> { "169.254.13.40" }; return SystemResult.Done(false); }
        // IElevatedRunner: Windows' prompt (refused, or this process with permission) and the administrator step in-process
        public int Run(string arguments)
        {
            if (RefusePrompt) throw new ElevationCanceledException();
            var parts = arguments.Split(' ');
            return ConnectionActionHost.Run(parts[1], () => this);
        }
        // the machine changes the person makes
        public void RestartWindows() { Boot = Boot.AddHours(1); foreach (var n in Nodes) n.NeedsRestart = false; }
    }

    static partial class Tests
    {
        const string ConsoleId = @"USB\VID_04E8&PID_6863\5&1A2B3C&0&4", ChildId = @"USB\VID_04E8&PID_6863&MI_00\6&2B3C4D&0&0000", PhoneId = @"USB\VID_04E8&PID_6863\R58M123ABC";
        static ConnNode Rndis(string id, string product, string service, string inf, string provider, int problem = 0, string parent = "")
            => new ConnNode { InstanceId = id, ParentId = parent, Product = product, HardwareIds = { @"USB\VID_04E8&PID_6863&REV_0404", @"USB\VID_04E8&PID_6863" }, Present = true, Started = problem == 0,
                Service = service, InfPath = inf, Provider = provider, ProblemCode = problem, ClassGuid = ConsoleUsb.NetClassGuid };
        static ConnNode Microsoft(ConnNode n, int problem = 0, bool restart = false)
        { n.Service = "usbrndis6"; n.InfPath = "wceisvista.inf"; n.Provider = "Microsoft"; n.ProblemCode = problem; n.Started = problem == 0; n.NeedsRestart = restart; n.AdapterId = "{11111111-2222-3333-4444-555555555555}"; return n; }
        static ConnAdapter Adapter(bool up, params string[] ip) => new ConnAdapter { Id = "{11111111-2222-3333-4444-555555555555}", Name = "Ethernet 3", Up = up, IfIndex = 17, Ipv4 = ip.ToList() };

        /// <summary>the recorded incident's PC: Samsung's composite driver on the console with its Remote NDIS child, a Samsung phone beside it</summary>
        static FakeConnPc IncidentPc()
        {
            var pc = new FakeConnPc();
            pc.Nodes.Add(Rndis(ConsoleId, "classic\n", "dg_ssudbus", "oem40.inf", "SAMSUNG Electronics Co., Ltd."));
            pc.Nodes.Add(Rndis(ChildId, "RNDIS Communications Control", "ssudrndis", "oem41.inf", "SAMSUNG Electronics Co., Ltd.", 0, ConsoleId));
            pc.Nodes.Add(Rndis(PhoneId, "SAMSUNG_Android", "dg_ssudbus", "oem40.inf", "SAMSUNG Electronics Co., Ltd."));
            return pc;
        }

        public static void Connection()
        {
            var mem = new ConnMemory();
            // ---- 1. the recorded sequence: Samsung's driver, the switch, a restart Windows needs, code 43 after it, a device restart, a power cycle
            var pc = IncidentPc();
            var s = pc.Read(true); var a = ConnectionDoctor.Assess(s, mem);
            Check(a.State == ConnState.WrongDriver && a.Repair == ConnRepair.BindMicrosoftRndis && a.Console.InstanceId == ConsoleId && a.Ignored.Count == 1 && a.Ignored[0].Contains("SAMSUNG_Android"),
                  "connection: Samsung's driver on the console is WrongDriver with the Windows-driver repair for that device only; the Samsung phone beside it is listed as left alone");
            pc.AfterBind = n => { var m = Microsoft(n, 0, true); pc.Nodes.RemoveAll(x => x.ParentId == ConsoleId); return m; };   // the child's removal is vetoed: a restart is needed
            var r = ConnectionRepairFlow.Repair(a, s, pc, pc, mem, new string('a', 32));
            Check(pc.Calls.Contains("bind " + ConsoleId) && pc.Calls.Contains("chose wceisvista.inf") && !pc.Calls.Any(c => c.Contains(PhoneId)),
                  "connection: the step chose Windows' own Remote NDIS driver (wceisvista.inf, the one the console was seen working with; never another company's package that calls itself Remote NDIS) from the console's compatible list, and touched only the console (never the phone)");
            Check(r.ExitCode == ConnectionExit.DoneRestartNeeded && r.RestartRequired && !r.Verified && r.After.State == ConnState.RestartRequired,
                  "connection: a switch Windows finishes only after a restart is 'restart required', never reported as working");
            var phone = pc.Nodes.First(n => n.InstanceId == PhoneId);
            Check(phone.Service == "dg_ssudbus" && phone.InfPath == "oem40.inf", "connection: the phone keeps Samsung's driver");
            // Windows restarts; the console comes back with code 43 and no working adapter
            pc.RestartWindows(); var cn = pc.Nodes.First(n => n.InstanceId == ConsoleId); cn.ProblemCode = 43; cn.Started = false;
            s = pc.Read(true); a = ConnectionDoctor.Assess(s, mem);
            Check(a.State == ConnState.DeviceFailed && a.Repair == ConnRepair.RestartDevice && a.Detail.Contains("43"),
                  "connection: after the restart Windows' code 43 is checked afresh (not taken as finished): device failed, with a device restart offered");
            pc.AfterRestartDevice = n => n;   // still 43
            r = ConnectionRepairFlow.Repair(a, s, pc, pc, mem, new string('b', 32));
            Check(pc.Calls.Contains("Restart " + ConsoleId) && !r.Verified && r.After.State == ConnState.DeviceFailed && r.After.Repair == ConnRepair.None && r.After.PersonSteps.Any(p => p.Contains("POWER switch")),
                  "connection: a device restart that does not help is not a success; the next step is the console's POWER switch (keep the USB cable), with no further automatic change");
            // the person power-cycles the console: the device starts, its adapter gets a link-local address and the console answers
            cn.ProblemCode = 0; cn.Started = true; pc.Adapters.Add(Adapter(true, "169.254.211.7")); pc.ConsoleAnswers = true;
            s = pc.Read(true); a = ConnectionDoctor.Assess(s, mem);
            Check(a.State == ConnState.Ready && a.UsableNow && s.ConsoleAnswers == true, "connection: after the power cycle the console is Ready only because driver, adapter, address and the console's answer all check out");

            // ---- 2. code 31 right after the switch (no restart flag): a device failure with a restart of the device offered
            pc = IncidentPc(); mem = new ConnMemory();
            pc.AfterBind = n => { var m = Microsoft(n, 31); pc.Nodes.RemoveAll(x => x.ParentId == ConsoleId); return m; };
            s = pc.Read(true); r = ConnectionRepairFlow.Repair(ConnectionDoctor.Assess(s, mem), s, pc, pc, mem, new string('c', 32));
            Check(r.ExitCode == 0 && !r.Verified && r.After.State == ConnState.DeviceFailed && r.After.Repair == ConnRepair.RestartDevice && r.After.Detail.Contains("31"),
                  "connection: Windows' own driver chosen but the device fails (code 31): reported as a failure with the next repair, never as working");

            // ---- 3. a step that says done while nothing changed (false success)
            pc = IncidentPc(); mem = new ConnMemory(); pc.IgnoreChanges = true;
            s = pc.Read(true); r = ConnectionRepairFlow.Repair(ConnectionDoctor.Assess(s, mem), s, pc, pc, mem, new string('d', 32));
            Check(r.ExitCode == 0 && !r.Verified && r.After.State == ConnState.WrongDriver, "connection: a step that reports done while the console still has Samsung's driver is not a success; the PC read back decides");

            // ---- 4. the permission prompt refused: nothing changes, the state stays and says so
            pc = IncidentPc(); mem = new ConnMemory(); pc.RefusePrompt = true;
            s = pc.Read(true); r = ConnectionRepairFlow.Repair(ConnectionDoctor.Assess(s, mem), s, pc, pc, mem, new string('e', 32));
            Check(r.PermissionRefused && r.ExitCode == 1223 && !pc.Calls.Any() && r.After.State == ConnState.WrongDriver && mem.Outcome == "permission-refused",
                  "connection: a refused permission prompt changes nothing and is reported as refused (the repair can be asked again)");

            // ---- 5. the device changed between the check and the step: nothing is done
            pc = IncidentPc(); mem = new ConnMemory();
            s = pc.Read(true); a = ConnectionDoctor.Assess(s, mem);
            pc.Nodes.First(n => n.InstanceId == ConsoleId).Service = "something-else";
            r = ConnectionRepairFlow.Repair(a, s, pc, pc, mem, new string('f', 32));
            Check(r.ExitCode == ConnectionExit.StateChanged && !pc.Calls.Any(), "connection: a console device that changed since it was checked is left alone (the step re-reads it first)");

            // ---- 6. the administrator step refuses the phone, an interface, and a step without permission
            pc = IncidentPc();
            var phoneReq = new ConnectionActionRequest { OperationId = new string('1', 32), InstanceId = PhoneId, Repair = "BindMicrosoftRndis", ExpectService = "dg_ssudbus", ExpectInf = "oem40.inf" };
            Check(ConnectionActionHost.Run(phoneReq, pc) == ConnectionExit.NotTheConsole && !pc.Calls.Any(), "connection: a request naming the Samsung phone is refused by the administrator step itself");
            bool ifaceRefused; try { ConnectionActionRequest.Decode(new ConnectionActionRequest { OperationId = new string('1', 32), InstanceId = ChildId, Repair = "RestartDevice" }.Encode()); ifaceRefused = false; } catch (FormatException) { ifaceRefused = true; }
            Check(ifaceRefused, "connection: a request naming one of the console's interfaces instead of the device is not accepted");
            pc.ElevatedProcess = false;
            Check(ConnectionActionHost.Run(new ConnectionActionRequest { OperationId = new string('1', 32), InstanceId = ConsoleId, Repair = "BindMicrosoftRndis", ExpectService = "dg_ssudbus", ExpectInf = "oem40.inf" }, pc) == ConnectionExit.NotElevated,
                  "connection: the step does nothing without administrator permission");
            bool felBind; try { ConnectionActionRequest.Decode(new ConnectionActionRequest { OperationId = new string('1', 32), InstanceId = @"USB\VID_1F3A&PID_EFE8\5&1", Repair = "BindMicrosoftRndis", Fel = true }.Encode()); felBind = false; } catch (FormatException) { felBind = true; }
            Check(felBind, "connection: the network-driver repair is never accepted for the console's boot ROM device");

            // ---- 7. only a phone; two consoles
            pc = new FakeConnPc(); pc.Nodes.Add(Rndis(PhoneId, "SAMSUNG_Android", "dg_ssudbus", "oem40.inf", "SAMSUNG Electronics Co., Ltd."));
            a = ConnectionDoctor.Assess(pc.Read(true));
            Check(a.State == ConnState.OnlyOtherDevices && a.Repair == ConnRepair.None && a.Console == null, "connection: only a Samsung phone connected: no console, no repair offered");
            pc = new FakeConnPc(); pc.Nodes.Add(Microsoft(Rndis(ConsoleId, "classic", "", "", ""))); pc.Nodes.Add(Rndis(@"USB\VID_1F3A&PID_EFE8\5&9", "", "WinUSB", "oem7.inf", "libwdi")); pc.Nodes[1].HardwareIds = new List<string> { @"USB\VID_1F3A&PID_EFE8" };
            a = ConnectionDoctor.Assess(pc.Read(true));
            Check(a.State == ConnState.SeveralConsoles && a.Repair == ConnRepair.None, "connection: two consoles connected: nothing is changed, one at a time");

            // ---- 8. disabled device; adapter without an address; fixed address; not answering
            pc = new FakeConnPc(); mem = new ConnMemory(); var dn = Microsoft(Rndis(ConsoleId, "classic", "", "", ""), 22); pc.Nodes.Add(dn); pc.Adapters.Add(Adapter(false));
            s = pc.Read(true); a = ConnectionDoctor.Assess(s, mem);
            Check(a.State == ConnState.Disabled && a.Repair == ConnRepair.Enable, "connection: a disabled console device is offered Enable");
            r = ConnectionRepairFlow.Repair(a, s, pc, pc, mem, new string('9', 32));
            Check(pc.Calls.Contains("Enable " + ConsoleId) && r.After.State == ConnState.Starting && !r.Verified && r.After.WaitAndRecheck, "connection: enabled, the adapter is still coming up: 'starting', checked again, not yet working");
            pc.Adapters[0].Up = true; mem = new ConnMemory { InstanceId = ConsoleId };
            for (int i = 0; i < ConnectionDoctor.StartingChecksBeforeRepair; i++) { a = ConnectionDoctor.Assess(pc.Read(true), mem); mem.StartingChecks++; }
            a = ConnectionDoctor.Assess(pc.Read(true), mem);
            Check(a.State == ConnState.DeviceFailed && a.Repair == ConnRepair.RestartDevice, "connection: an adapter that gets no address within a minute of checks is offered a device restart");
            pc.Adapters[0].Ipv4 = new List<string> { "192.168.50.2" }; s = pc.Read(true); a = ConnectionDoctor.Assess(s, new ConnMemory());
            Check(a.State == ConnState.FixedAddress && a.Repair == ConnRepair.AutomaticAddress, "connection: a fixed address on the console's adapter is offered 'automatic address' for that adapter only");
            r = ConnectionRepairFlow.Repair(a, s, pc, pc, new ConnMemory(), new string('8', 32));
            Check(pc.Calls.Contains("auto-address 17") && r.After.LinkLocalReady(), "connection: the console's adapter (interface 17) gets its address automatically; nothing else");
            pc.ConsoleAnswers = false; a = ConnectionDoctor.Assess(pc.Read(true), new ConnMemory());
            Check(a.State == ConnState.NotAnswering && a.Repair == ConnRepair.None && a.PersonSteps.Count == 1, "connection: right driver and address but no answer from the console: wait or power-cycle it, no driver change");

            // ---- 9. a new USB port: a new device instance starts its own history
            mem = new ConnMemory { InstanceId = ConsoleId, DeviceRestarts = 3, PowerCycleAsked = true, BootUtcAtRepair = "2026-11-28T07:00:00Z" };
            pc = new FakeConnPc(); var moved = Microsoft(Rndis(@"USB\VID_04E8&PID_6863\5&77&0&2", "classic", "", "", ""), 43); pc.Nodes.Add(moved);
            a = ConnectionDoctor.Assess(pc.Read(true), mem);
            Check(a.State == ConnState.DeviceFailed && a.Repair == ConnRepair.RestartDevice && a.Console.InstanceId != ConsoleId, "connection: the console on another USB port is a new device instance with its own history (the old one's attempts do not carry over)");

            // ---- 10. the boot ROM (FEL) device
            pc = new FakeConnPc(); var fel = new ConnNode { InstanceId = @"USB\VID_1F3A&PID_EFE8\5&1", HardwareIds = { @"USB\VID_1F3A&PID_EFE8" }, Present = true };
            pc.Nodes.Add(fel); a = ConnectionDoctor.Assess(pc.Read(true));
            Check(a.State == ConnState.FelNeedsDriver && a.Repair == ConnRepair.None, "connection: the console's boot ROM without a driver goes to Workbench's driver setup");
            fel.Service = "WinUSB"; fel.InfPath = "oem7.inf"; fel.ProblemCode = 10; a = ConnectionDoctor.Assess(pc.Read(true));
            Check(a.State == ConnState.FelDriverFailed && a.Repair == ConnRepair.RestartDevice, "connection: the boot ROM device with a driver Windows cannot start is offered a device restart");

            // ---- 11. the check-up's first step (Workbench's Check Console): which mode the console is in, read only
            Check(ConnectionDoctor.ModeOf(a) == ConsoleMode.Recovery, "check-up mode: the boot ROM device is recovery mode, also before its driver works");
            fel.ProblemCode = 0; fel.Started = true;
            Check(ConnectionDoctor.ModeOf(ConnectionDoctor.Assess(pc.Read(true))) == ConsoleMode.Recovery, "check-up mode: the boot ROM device with its driver is recovery mode");
            pc = new FakeConnPc(); pc.Nodes.Add(Microsoft(Rndis(ConsoleId, "classic", "", "", ""))); pc.Adapters.Add(Adapter(true, "169.254.13.38"));
            Check(ConnectionDoctor.ModeOf(ConnectionDoctor.Assess(pc.Read(true), new ConnMemory())) == ConsoleMode.Normal, "check-up mode: the console's network device (hakchi on its usual menu) is the usual menu");
            pc = IncidentPc();
            Check(ConnectionDoctor.ModeOf(ConnectionDoctor.Assess(pc.Read(true))) == ConsoleMode.Normal, "check-up mode: on its usual menu with the wrong driver it is still the usual menu (the check-up does not run there)");
            pc = new FakeConnPc();
            Check(ConnectionDoctor.ModeOf(ConnectionDoctor.Assess(pc.Read(true))) == ConsoleMode.None, "check-up mode: nothing connected: no console");
            pc.Nodes.Add(Rndis(PhoneId, "SAMSUNG_Android", "dg_ssudbus", "oem40.inf", "SAMSUNG Electronics Co., Ltd."));
            Check(ConnectionDoctor.ModeOf(ConnectionDoctor.Assess(pc.Read(true))) == ConsoleMode.None, "check-up mode: only a phone: no console");
            pc.Nodes.Add(Microsoft(Rndis(ConsoleId, "classic", "", "", ""))); pc.Nodes.Add(new ConnNode { InstanceId = @"USB\VID_1F3A&PID_EFE8\5&9", HardwareIds = { @"USB\VID_1F3A&PID_EFE8" }, Present = true });
            Check(ConnectionDoctor.ModeOf(ConnectionDoctor.Assess(pc.Read(true))) == ConsoleMode.Several, "check-up mode: two consoles: one at a time, neither is read");
            Check(ConnectionDoctor.ModeOf(null) == null, "check-up mode: this PC's devices not read: the mode is not known (never 'no console')");

            // ---- 11. the commands: a repair the person agreed to is done only while it is still that repair for that device
            pc = IncidentPc(); var memFile = Path.Combine(Work, "connection", "memory.json"); Directory.CreateDirectory(Path.GetDirectoryName(memFile)); if (File.Exists(memFile)) File.Delete(memFile);
            var outp = new StringWriter();
            int code = ConnectionCli.Run(new[] { "--connection-repair", "--memory", memFile, "--expect-instance", PhoneId, "--expect-repair", "BindMicrosoftRndis" }, pc, () => pc, () => pc, outp);
            Check(code == 4 && !pc.Calls.Any() && outp.ToString().Contains("\"changed\""), "connection: a repair command for another device than the one assessed does nothing (exit 4)");
            outp = new StringWriter();
            code = ConnectionCli.Run(new[] { ConnectionCli.Check, "--probe", "--memory", memFile }, pc, () => pc, () => pc, outp);
            Check(code == 0 && outp.ToString().Contains("\"WrongDriver\"") && File.Exists(memFile), "connection: the check command reads only and reports the state (JSON)");
            pc.AfterBind = n => { var m = Microsoft(n); pc.Nodes.RemoveAll(x => x.ParentId == ConsoleId); pc.Adapters.Add(Adapter(true, "169.254.9.9")); pc.ConsoleAnswers = true; return m; };
            outp = new StringWriter();
            code = ConnectionCli.Run(new[] { "--connection-repair", "--memory", memFile, "--expect-instance", ConsoleId, "--expect-repair", "BindMicrosoftRndis" }, pc, () => pc, () => pc, outp);
            Check(code == 0 && outp.ToString().Contains("\"verified\": true") && ConnMemory.From(CcsBackup.Json.Parse(File.ReadAllText(memFile))).Outcome == "verified",
                  "connection: the agreed repair through the commands: Windows' driver on the console, read back, the console answers: verified (exit 0), recorded");

            // ---- 12. the simulation for the app's screens (test only): the file's devices, never Windows' own; "before" until the repair has
            // run, then "after"; 1223: the person refused Windows' permission, and nothing is marked as repaired
            var simFile = Path.Combine(Work, "connection", "sim.json"); var mem2 = Path.Combine(Work, "connection", "memory2.json");
            foreach (var f in new[] { simFile, simFile + ".repaired", mem2 }) if (File.Exists(f)) File.Delete(f);
            string SimDoc(int exit) => "{\"before\": " + CcsBackup.Json.Write(IncidentPc().Read(false).ToJson()) + ", \"after\": " + CcsBackup.Json.Write(pc.Read(true).ToJson()) + ", \"repair_exit\": " + exit + "}";
            File.WriteAllText(simFile, SimDoc(1223)); var sim = new SimulatedConnection(simFile);
            Func<ISystemConnectionApi> noApi = () => throw new InvalidOperationException("no administrator step in a simulation");
            outp = new StringWriter(); code = ConnectionCli.Run(new[] { ConnectionCli.Check, "--memory", mem2 }, sim, () => sim, noApi, outp);
            Check(code == 0 && outp.ToString().Contains("\"WrongDriver\"") && outp.ToString().Contains("\"simulated\": true"), "connection: the simulation's check reports the file's state, marked simulated");
            outp = new StringWriter(); code = ConnectionCli.Run(new[] { "--connection-repair", "--memory", mem2, "--expect-instance", ConsoleId, "--expect-repair", "BindMicrosoftRndis" }, sim, () => sim, noApi, outp);
            Check(code == 1 && outp.ToString().Contains("\"permission_refused\": true") && !File.Exists(simFile + ".repaired"), "connection: a refused permission in the simulation changes nothing");
            File.WriteAllText(simFile, SimDoc(0));
            outp = new StringWriter(); code = ConnectionCli.Run(new[] { "--connection-repair", "--memory", mem2, "--expect-instance", ConsoleId, "--expect-repair", "BindMicrosoftRndis" }, sim, () => sim, noApi, outp);
            Check(code == 0 && outp.ToString().Contains("\"verified\": true") && File.Exists(simFile + ".repaired"), "connection: the simulation's repair, then its \"after\" devices: verified");
        }

        /// <summary>this PC's own device list, read only (with --real-driver-store): the reader runs and its assessment is well formed</summary>
        public static void ConnectionReal()
        {
            if (!RealDriverStore) throw new SkipException("needs --real-driver-store (reads this PC's device list)");
            var s = new WindowsConnectionReader().Read(true); var a = ConnectionDoctor.Assess(s);
            Console.WriteLine("   this PC: " + s.Nodes.Count + " console-identity device instance(s) (" + s.Nodes.Count(n => n.Present) + " present), " + s.Adapters.Count + " adapter(s); state " + a.State);
            foreach (var n in s.Nodes)
                Console.WriteLine("     " + (n.Fel ? "boot ROM" : n.IsInterface ? "interface" : "network") + " present=" + n.Present + " product=" + n.Product + " service=" + n.Service + " provider=" + n.Provider + " inf=" + n.InfPath + " problem=" + n.ProblemCode + " microsoft_rndis=" + n.MicrosoftRndis);
            Check(!string.IsNullOrEmpty(s.BootUtc) && s.Nodes.All(n => !string.IsNullOrEmpty(n.InstanceId)) && Enum.IsDefined(typeof(ConnState), a.State), "connection-real: this PC's device list is read (nothing changed) and assessed");
        }

        static bool LinkLocalReady(this ConnAssessment a) => a.State == ConnState.Ready || a.State == ConnState.NotAnswering;
    }
}
