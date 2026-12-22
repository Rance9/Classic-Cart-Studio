// Classic Cart Studio console engine tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// A simulated Allwinner FEL device speaking the protocol FelLib uses (AWUC/AWUS USB wrapper; FEL_VERIFY_DEVICE,
// FEL_DOWNLOAD, FEL_RUN, FEL_UPLOAD). It is a PC-side model of the protocol, not of the console: it proves what the loader
// sends, in which order and to which addresses, and how it reacts to refusals and errors.
// It can also start in the boot ROM's USB update mode (the same USB identity, endpoints IN 0x81 / OUT 0x02): there it answers the update
// mode's questions (probe 0, enter FEL 2; FelLib/UsbUpdate.cs) with chosen faults, and once released after the enter-FEL question it
// leaves this PC's USB list for a few looks and comes back in FEL mode (SimulatedBus lists it), or never comes back, or stays.
using CcsConsole.Usb;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CcsConsole.Tests
{
    public sealed class SimulatedFelDevice : IFelUsb
    {
        public uint Board = 0x00166700;
        public bool OpenSucceeds = true; public string OpenRefusal = "unexpected endpoints in 0x83 / out 0x04 (FEL uses 0x82 / 0x01)";
        public int FailDownloadAtChunk = -1;          // FEL_DOWNLOAD number (0-based) that returns an error status
        public bool DramReady;                        // set when fes1 (0x2000) is executed, or preset by a test
        public bool Gone;                             // after u-boot runs the device leaves FEL
        public readonly List<string> Log = new List<string>();
        public readonly List<uint> Executed = new List<uint>();
        public readonly List<(uint addr, int len)> Downloads = new List<(uint, int)>();
        public readonly List<string> Violations = new List<string>();
        public string BootCommand;
        public int Opens;

        // ---- the USB update mode ----
        public FelUsbMode Found { get; private set; }
        public string Location { get; private set; }
        /// <summary>its USB port as this PC names it (SimulatedBus lists the same); null: Windows does not say</summary>
        public string Port = "PCIROOT(0)#PCI(1400)#USBROOT(0)#USB(2) | Port_#0002.Hub_#0001";
        public bool UpdateMode;                       // the boot ROM shows its USB update mode instead of FEL
        public bool ShellMode;                        // a console program already runs in the console's memory: its link (IN 0x81, OUT 0x01) shows
        public string ShellRefusal = "the console is running a console program (simulated)";
        public string UpdateRefusal = "the console is in its USB update mode (simulated)";
        public string ProbeReply = "usb_update_probe_ok", EnterReply = "usb_update_efex";
        /// <summary>a fault in the answer to the probe (0) or the enter-FEL question (2): null, "signature", "tag", "status", "short" (the
        /// status block ends early), "silent" (no answer: the read times out), "unwritable" (the question cannot be written)</summary>
        public string ProbeFault, EnterFault;
        public bool SwitchOnEnter = true;             // released after the enter-FEL question, it switches (whatever its answer said)
        public int AbsentAfterSwitch = 2;             // looks at the USB list during which it is not listed after the switch
        public bool NeverReturns;                     // after the switch it is never listed again
        public bool StaysInUpdate;                    // after the switch it is listed in the update mode again
        public uint? BoardAfterSwitch; public string PortAfterSwitch;
        public readonly List<byte> UpdateQuestions = new List<byte>();
        public int Switches, UpdateOpens;
        bool updateOpen, switchPending, unplugged, shortReads; int absent;

        readonly Dictionary<uint, byte[]> pages = new Dictionary<uint, byte[]>();   // 64 KiB pages
        readonly Queue<byte> outQ = new Queue<byte>();
        int pendingWrite = -1; readonly List<byte> payload = new List<byte>();
        enum Next { None, VerifyData, Status, UploadData }
        Next next = Next.None; uint dlAddr; int dlLen = -1; uint upAddr; int upLen; int downloads; byte pendingState;
        bool open;

        public byte ReadByte(uint a) => pages.TryGetValue(a & ~0xFFFFu, out var p) ? p[a & 0xFFFF] : (byte)0;
        public byte[] Read(uint a, int n) { var r = new byte[n]; for (int i = 0; i < n; i++) r[i] = ReadByte((uint)(a + i)); return r; }
        public void Poke(uint a, byte[] data) { for (int i = 0; i < data.Length; i++) { uint x = (uint)(a + i); if (!pages.TryGetValue(x & ~0xFFFFu, out var p)) pages[x & ~0xFFFFu] = p = new byte[0x10000]; p[x & 0xFFFF] = data[i]; } }

        public bool Open(ushort vid, ushort pid, out string why)
        {
            Opens++; Close(); Found = FelUsbMode.None; Location = null;
            if (unplugged || absent > 0) { why = "no USB device 1F3A:EFE8 (simulated)"; return false; }
            Location = Port;
            if (!Gone && ShellMode && vid == 0x1F3A && pid == 0xEFE8) { Found = FelUsbMode.Shell; why = ShellRefusal; Log.Add("open refused: console program"); return false; }
            if (!Gone && UpdateMode && vid == 0x1F3A && pid == 0xEFE8) { Found = FelUsbMode.Update; why = UpdateRefusal; Log.Add("open refused: update mode"); return false; }
            if (Gone || !OpenSucceeds || vid != 0x1F3A || pid != 0xEFE8) { why = Gone ? "device gone" : OpenRefusal; return false; }
            Found = FelUsbMode.Fel; open = true; why = null; Log.Add("open"); return true;
        }
        public bool OpenUpdate(ushort vid, ushort pid, out string why)
        {
            UpdateOpens++; Close(); Found = FelUsbMode.None; Location = null;
            if (unplugged || absent > 0 || Gone || vid != 0x1F3A || pid != 0xEFE8) { why = "no USB device 1F3A:EFE8 (simulated)"; return false; }
            Location = Port;
            if (!UpdateMode) { Found = FelUsbMode.Fel; why = "the console is in FEL mode (simulated)"; return false; }
            Found = FelUsbMode.Update; updateOpen = true; shortReads = false; outQ.Clear(); why = null; Log.Add("open update"); return true;
        }
        public void Close()
        {
            if (open) Log.Add("close");
            if (updateOpen)
            {
                Log.Add("close update"); updateOpen = false;
                if (switchPending)
                {   // the boot ROM switches once this PC lets go of it: it leaves the USB list, then comes back in FEL mode
                    switchPending = false; Switches++; outQ.Clear();
                    if (NeverReturns) unplugged = true; else absent = AbsentAfterSwitch;
                    if (!StaysInUpdate) UpdateMode = false;
                    if (BoardAfterSwitch.HasValue) Board = BoardAfterSwitch.Value;
                    if (PortAfterSwitch != null) Port = PortAfterSwitch;
                }
            }
            open = false;
        }
        /// <summary>one look at this PC's USB list (SimulatedBus): whether the device is listed now</summary>
        public bool ListedNow()
        {
            if (unplugged) return false;
            if (absent > 0) { absent--; return false; }
            return true;
        }
        public void Dispose() => Close();

        public int Write(byte[] buffer, int offset, int count, int timeoutMs)
        {
            if (updateOpen) return OnUpdateQuestion(buffer.Skip(offset).Take(count).ToArray());
            if (!open || Gone) return 0;
            var data = buffer.Skip(offset).Take(count).ToArray();
            if (pendingWrite >= 0)
            {
                payload.AddRange(data);
                if (payload.Count >= pendingWrite) { var p = payload.ToArray(); payload.Clear(); pendingWrite = -1; OnPayload(p); Respond(0); }
                return count;
            }
            if (count != 32 || Encoding.ASCII.GetString(data, 0, 4) != "AWUC") { Violations.Add("bad USB request"); return count; }
            uint len = BitConverter.ToUInt32(data, 8); byte cmd = data[16];
            if (cmd == 0x12) pendingWrite = (int)len;
            else if (cmd == 0x11) OnRead((int)len);
            else Violations.Add("unknown AW request " + cmd);
            return count;
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            if (updateOpen && outQ.Count == 0 && shortReads) return 0;
            if (!open && !updateOpen) throw new Exception("USB read error: not open");
            if (outQ.Count == 0) throw new Exception("USB read error: IoTimedOut");
            int n = Math.Min(count, outQ.Count); for (int i = 0; i < n; i++) buffer[offset + i] = outQ.Dequeue(); return n;
        }

        /// <summary>the update mode's question (31 bytes): checked field by field as the boot ROM's answer expects it, then answered with
        /// its 32-byte text and 13-byte status block (with the chosen fault)</summary>
        int OnUpdateQuestion(byte[] q)
        {
            if (q.Length != 31) { Violations.Add("update question of " + q.Length + " bytes"); return q.Length; }
            uint sig = BitConverter.ToUInt32(q, 0), tag = BitConverter.ToUInt32(q, 4), len = BitConverter.ToUInt32(q, 8); byte op = q[16];
            if (sig != 0x43425355) Violations.Add("update question signature " + sig.ToString("X8"));
            if (tag != 0x4b485348u + op) Violations.Add("update question tag " + tag.ToString("X8"));
            if (len != 32 || q[12] != 0x80 || q[13] != 0 || q[14] != 2 || q[15] != 0xF8) Violations.Add("update question fields");
            if (op != 0 && op != 2) Violations.Add("update question " + op + " (only probe 0 and enter FEL 2 are expected)");
            if (op == 2 && !UpdateQuestions.Contains(0)) Violations.Add("enter FEL asked before the probe");
            var fault = op == 0 ? ProbeFault : EnterFault;
            if (fault == "unwritable") return 0;
            UpdateQuestions.Add(op); Log.Add("update question " + op);
            if (op == 2 && SwitchOnEnter) switchPending = true;
            if (fault == "silent") return q.Length;
            var reply = new byte[32]; var text = Encoding.ASCII.GetBytes(op == 0 ? ProbeReply : EnterReply); Array.Copy(text, reply, Math.Min(32, text.Length));
            var csw = new byte[13];
            BitConverter.GetBytes(fault == "signature" ? 0x12345678u : 0x53425355u).CopyTo(csw, 0);
            BitConverter.GetBytes(fault == "tag" ? tag + 1 : tag).CopyTo(csw, 4);
            csw[12] = (byte)(fault == "status" ? 1 : 0);
            foreach (var b in reply) outQ.Enqueue(b);
            foreach (var b in fault == "short" ? csw.Take(5) : csw) outQ.Enqueue(b);
            shortReads = fault == "short";
            return q.Length;
        }

        void Respond(byte csw) { var r = new byte[13]; Encoding.ASCII.GetBytes("AWUS").CopyTo(r, 0); r[12] = csw; foreach (var b in r) outQ.Enqueue(b); }
        void Status(byte state) { var s = new byte[8]; s[0] = 0xFF; s[1] = 0xFF; s[4] = state; foreach (var b in s) outQ.Enqueue(b); Respond(0); }

        void OnPayload(byte[] p)
        {
            if (dlLen >= 0)
            {   // data phase of FEL_DOWNLOAD
                if (p.Length != dlLen) Violations.Add("download length mismatch");
                bool dram = dlAddr >= 0x40000000;
                if (dram && !DramReady) { Violations.Add($"DRAM written at 0x{dlAddr:X8} before fes1 ran"); pendingState = 1; }
                else if (downloads == FailDownloadAtChunk) pendingState = 1;
                else { Poke(dlAddr, p); pendingState = 0; }
                Downloads.Add((dlAddr, p.Length)); downloads++; dlLen = -1; next = Next.Status; return;
            }
            ushort cmd = BitConverter.ToUInt16(p, 0);
            if (cmd == 0x1) { Log.Add("verify"); next = Next.VerifyData; return; }
            uint addr = BitConverter.ToUInt32(p, 4); int len = (int)BitConverter.ToUInt32(p, 8);
            if (cmd == 0x101) { dlAddr = addr; dlLen = len; if (len > 0x10000) Violations.Add("download chunk larger than 64 KiB"); return; }
            if (cmd == 0x103) { if (addr >= 0x40000000 && !DramReady) Violations.Add($"DRAM read at 0x{addr:X8} before fes1 ran"); upAddr = addr; upLen = len; next = Next.UploadData; return; }
            if (cmd == 0x102)
            {
                Executed.Add(addr); Log.Add($"run 0x{addr:X8}"); pendingState = 0; next = Next.Status;
                if (addr == 0x2000) DramReady = true;
                else if (addr == 0x47000000)
                {   // u-boot runs its bootcmd: read it back from memory (as u-boot would), then the device leaves FEL
                    var region = Read(0x47000000, 0xC0000); var s = Encoding.ASCII.GetString(region);
                    int k = s.IndexOf("bootcmd=", StringComparison.Ordinal); if (k < 0) Violations.Add("u-boot without bootcmd");
                    else { int e = s.IndexOf('\0', k); BootCommand = s.Substring(k + 8, e - k - 8); }
                }
                else Violations.Add($"execution of unexpected address 0x{addr:X8}");
                return;
            }
            Violations.Add("unexpected FEL request 0x" + cmd.ToString("X"));
        }

        void OnRead(int len)
        {
            switch (next)
            {
                case Next.VerifyData:
                    var v = new byte[32]; Encoding.ASCII.GetBytes("AWUSBFEX").CopyTo(v, 0); BitConverter.GetBytes(Board).CopyTo(v, 8); BitConverter.GetBytes((ushort)0).CopyTo(v, 16);
                    foreach (var b in v.Take(len)) outQ.Enqueue(b); Respond(0); next = Next.Status; pendingState = 0; return;
                case Next.Status:
                    var s = new byte[8]; s[0] = 0xFF; s[1] = 0xFF; s[4] = pendingState; foreach (var b in s.Take(len)) outQ.Enqueue(b); Respond(0); next = Next.None;
                    if (Executed.LastOrDefault() == 0x47000000 && BootCommand != null) Gone = true;
                    return;
                case Next.UploadData:
                    foreach (var b in Read(upAddr, len)) outQ.Enqueue(b); Respond(0); next = Next.Status; pendingState = 0; return;
                default:
                    Violations.Add("read with nothing pending"); Respond(1); return;
            }
        }
    }

    /// <summary>this PC's USB list with one simulated console on it (listed only while it is; SimulatedFelDevice.ListedNow), other devices,
    /// and from one look on a second device with the console's USB identity</summary>
    public sealed class SimulatedBus : IUsbDeviceList
    {
        public SimulatedFelDevice Device;
        public readonly List<UsbDeviceEntry> Others = new List<UsbDeviceEntry>();
        public int Looks;
        /// <summary>the look (1-based) from which a second 1F3A:EFE8 device is listed; 0: never</summary>
        public int SecondFromLook;
        public Action<int> OnLook;
        public IEnumerable<UsbDeviceEntry> Devices()
        {
            Looks++; OnLook?.Invoke(Looks);
            var l = new List<UsbDeviceEntry>(Others);
            if (Device != null && Device.ListedNow()) l.Add(new UsbDeviceEntry { Vid = 0x1F3A, Pid = 0xEFE8, Name = "Nintendo Classic (simulated)", Path = "usb#1f3aefe8#sim", Location = Device.Port });
            if (SecondFromLook > 0 && Looks >= SecondFromLook) l.Add(new UsbDeviceEntry { Vid = 0x1F3A, Pid = 0xEFE8, Name = "second device (simulated)", Path = "usb#1f3aefe8#second", Location = "PCIROOT(0)#USB(7)" });
            return l;
        }
    }

    public sealed class FakeDeviceList : IUsbDeviceList
    {
        public List<UsbDeviceEntry> Items = new List<UsbDeviceEntry>();
        public IEnumerable<UsbDeviceEntry> Devices() => Items;
        public static UsbDeviceEntry Dev(ushort vid, ushort pid, string name) => new UsbDeviceEntry { Vid = vid, Pid = pid, Name = name, Path = $"usb#{vid:x4}{pid:x4}" };
    }
}
