// Classic Cart Studio console engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Developer Mode's test boot: an Android boot image that is NOT one of Classic Cart Studio's console programs, started from the console's
// RAM by the same FEL sequence as RamBootLoader (Hakchi2 CE 3.9.3's memboot: fes1, the image at 0x47400000, u-boot with "boota 47400000"),
// with two differences:
//   - the image is checked against the console's own startup-image layout (StartupImage.Inspect), the layout both the console's genuine
//     kernel and hakchi's kernel use, instead of a Classic Cart Studio manifest; and
//   - the console's SID (its hardware id) is read with FEL_UPLOAD (reads only) when the connection opens, so the engine can refuse a
//     console that is not the one the reviewed plan names before anything is written to its memory (TestBootSession).
// The FEL connection is opened through FelEntry (2026-12-20): a console whose boot ROM shows its USB update mode is asked to switch to FEL
// within a bounded wait that can be canceled, and the same checks follow (board id, then the SID).
// Putting an image into RAM writes nothing to the console's storage. The image's own code, once it starts, controls the console and can
// write anything; that limit is stated by the engine and the window, never hidden by this loader.
using CcsConsole.Usb;
using FelLib;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CcsConsole.RamBoot
{
    /// <summary>An Android boot image (header version 0) checked against the console's startup-image layout: what it is, and every reason
    /// it cannot be a startup image of this console (Problems; empty when it can).</summary>
    public sealed class StartupImage
    {
        // the layout of the console's genuine kernels and of hakchi 3.9.3's (read from both): 2,048-byte pages, kernel at 0x40008000,
        // ramdisk at 0x41000000, kernel tags at 0x40000100, no second stage, header version 0, an ARM zImage kernel
        public const uint Page = 2048, KernelAddr = 0x40008000, RamdiskAddr = 0x41000000, TagsAddr = 0x40000100;
        public const uint KernelRoom = RamdiskAddr - KernelAddr;   // the kernel file must end below the ramdisk it is copied next to
        public const uint ZImageMagic = 0x016F2818;

        public uint KernelSize, RamdiskSize, SecondSize; public long Bytes, Padded; public string Cmdline, RamdiskFormat, Sha256, Md5;
        public bool? KeyInRamdisk;   // the console's key file ("key-file") in a ramdisk this loader can list (gzip, LZO or plain cpio; StartupFiles.cs); null: not checked
        public bool HakchiKeyFallback;   // an /init that takes the key from the console's own startup software (hakchi's recovery /init does)
        public readonly List<string> Problems = new List<string>();
        public bool Ok => Problems.Count == 0;
        public string[] Words => (Cmdline ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        /// <summary>the command line with any key it carries replaced (hakchi-key-file=base64:… holds the console's key: never shown or recorded)</summary>
        public string MaskedCmdline => string.Join(" ", Words.Select(Mask));
        public static string Mask(string w) => w.StartsWith("hakchi-key-file=", StringComparison.Ordinal) ? global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.hakchi_key_file_the_console_s") : w;

        static uint U(byte[] b, int o) => BitConverter.ToUInt32(b, o);

        public static StartupImage Inspect(byte[] raw)
        {
            var s = new StartupImage();
            if (raw == null || raw.Length < Page || Encoding.ASCII.GetString(raw, 0, 8) != "ANDROID!") { s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.engine_shared.it_is_not_an_android_boot")); return s; }
            uint ks = U(raw, 8), ka = U(raw, 12), rs = U(raw, 16), ra = U(raw, 20), ss = U(raw, 24), ta = U(raw, 32), ps = U(raw, 36), ver = U(raw, 40);
            s.KernelSize = ks; s.RamdiskSize = rs; s.SecondSize = ss;
            if (ps != Page) { s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.its_page_size_is_not_the", "value", ps.ToString())); return s; }
            if (ver != 0) s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.it_is_a_newer_boot_image", "ver", ver.ToString()));
            if (ka != KernelAddr || ra != RamdiskAddr || ta != TagsAddr) s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.its_load_addresses_differ_from_the"));
            if (ss != 0) s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.it_carries_a_second_stage_loader"));
            if (ks == 0) { s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.engine_shared.it_has_no_kernel")); return s; }
            if (ks > KernelRoom) s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.its_kernel_bytes_would_overlap_the", "bytes", ks, "kernel_room", KernelRoom));
            long Pages(long n) => (n + ps - 1) / ps;
            s.Bytes = ps * (1 + Pages(ks) + Pages(rs) + Pages(ss));
            s.Padded = (s.Bytes + Fel.sector_size - 1) / Fel.sector_size * Fel.sector_size;
            if (s.Bytes > raw.Length) { s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.it_is_shorter_than_its_header", "raw_count", raw.Length, "bytes", s.Bytes)); return s; }
            for (long i = s.Bytes; i < raw.Length; i++) if (raw[i] != 0) { s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.it_has_bytes_after_its_last")); break; }
            if (s.Padded > RamImage.ImageMax) s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.it_is_larger_than_the_32"));
            int nul = Array.IndexOf(raw, (byte)0, 64, 512);
            if (nul < 0) s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.its_command_line_has_no_end"));
            else
            {
                s.Cmdline = Encoding.ASCII.GetString(raw, 64, nul - 64);
                if (s.Cmdline.Any(ch => ch < 0x20 || ch > 0x7E)) s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.its_command_line_is_not_plain"));
            }
            for (int i = 48; i < 64; i++) if (raw[i] != 0 && (raw[i] < 0x20 || raw[i] > 0x7E)) { s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.its_name_field_is_not_plain")); break; }
            for (int i = 608; i < 1632; i++) if (raw[i] != 0) { s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.it_uses_the_extended_command_line")); break; }
            var kernel = Part(raw, ps, ks); var ramdisk = Part(raw, ps * (1 + Pages(ks)), rs); var second = Part(raw, ps * (1 + Pages(ks) + Pages(rs)), ss);
            if (ks < 0x30 || U(kernel, 0x24) != ZImageMagic || U(kernel, 0x2C) < U(kernel, 0x28) || U(kernel, 0x2C) - U(kernel, 0x28) > ks) s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.its_kernel_is_not_an_arm"));
            using (var h = SHA1.Create())
            {   // mkbootimg's id: SHA-1 over each part and its length (the console's genuine kernels and hakchi's carry it)
                foreach (var p in new[] { kernel, ramdisk, second }) { h.TransformBlock(p, 0, p.Length, null, 0); var l = BitConverter.GetBytes((uint)p.Length); h.TransformBlock(l, 0, 4, null, 0); }
                h.TransformFinalBlock(new byte[0], 0, 0);
                if (!h.Hash.SequenceEqual(raw.Skip(576).Take(20))) s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.its_own_checksum_does_not_match"));
            }
            s.RamdiskFormat = rs == 0 ? "none" : Format(ramdisk);
            if (s.RamdiskFormat == null) s.Problems.Add(global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.its_ramdisk_is_not_in_a"));
            if (s.RamdiskFormat == "gzip" || s.RamdiskFormat == "cpio" || s.RamdiskFormat == "lzo") ScanRamdisk(s, ramdisk);
            using (var h = SHA256.Create()) s.Sha256 = Hex(h.ComputeHash(raw, 0, (int)Math.Min(raw.Length, s.Bytes)));
            using (var h = MD5.Create()) s.Md5 = Hex(h.ComputeHash(raw, 0, (int)Math.Min(raw.Length, s.Bytes)));
            return s;
        }

        static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
        static byte[] Part(byte[] raw, long at, uint n) { var b = new byte[n]; if (n > 0) Array.Copy(raw, at, b, 0, n); return b; }
        static bool Starts(byte[] b, params int[] m) => b.Length >= m.Length && m.Select((x, i) => b[i] == x).All(x => x);
        static string Format(byte[] r) => Starts(r, 0x1F, 0x8B) ? "gzip" : Starts(r, 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00) ? "xz" : Starts(r, 0x89, 0x4C, 0x5A, 0x4F) ? "lzo"
            : Starts(r, 0x5D, 0x00, 0x00) ? "lzma" : Starts(r, 0x02, 0x21, 0x4C, 0x18) ? "lz4" : Starts(r, 0x42, 0x5A, 0x68) ? "bzip2" : Starts(r, 0x30, 0x37, 0x30, 0x37, 0x30) ? "cpio" : null;

        /// <summary>lists a gzip, LZO or plain cpio (newc) ramdisk (the shared bounded reader, Ramdisk in StartupFiles.cs): whether it holds
        /// the console's key file, and whether its /init is one that reads the key from the console's own startup software (hakchi's:
        /// "sunxi-flash ramdisk"); in memory, never extracted to disk; a ramdisk that cannot be read leaves it not checked</summary>
        static void ScanRamdisk(StartupImage s, byte[] ramdisk)
        {
            try
            {
                var rd = Ramdisk.Decode(ramdisk);
                s.KeyInRamdisk = rd.Entries.Any(e => e.Path == "/key-file" && e.TypeCode == 'f' && e.Size > 0);
                var init = rd.Entries.FirstOrDefault(e => e.Path == "/init" && e.TypeCode == 'f' && e.Size > 0);
                if (init != null && Encoding.ASCII.GetString(rd.Data, (int)init.DataAt, (int)init.Size).Contains("sunxi-flash ramdisk")) s.HakchiKeyFallback = true;
                Array.Clear(rd.Data, 0, rd.Data.Length);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException || ex is FormatException || ex is ArgumentException || ex is IOException) { s.KeyInRamdisk = null; }
        }
    }

    /// <summary>One FEL connection for a test boot: opened (exactly one FEL device, the NES Classic's board id, its SID read: nothing
    /// written), then, only if the caller still wants it, the image sent and started. Never throws from Boot: errors come back in the result.</summary>
    public sealed class TestBootSession : IDisposable
    {
        readonly IFelUsb usb; readonly Fel fel; bool sent;
        public string Device { get; private set; }
        /// <summary>the console's hardware id as the console itself prints it (four 32-bit words, as "sntool devmem 0x01c23800 32 | hexdump")</summary>
        public string Sid { get; private set; }
        /// <summary>how the connection was opened (UpdateMode: the console was switched from its USB update mode; Details: what each step found)</summary>
        public FelEntryResult Entry { get; private set; }
        public int DramInitSleepMs { get => fel.DramInitSleepMs; set => fel.DramInitSleepMs = value; }

        TestBootSession(IFelUsb usb, Fel fel) { this.usb = usb; this.fel = fel; }

        public static string SidText(byte[] b) => b == null || b.Length != 16 ? null : string.Join(" ", Enumerable.Range(0, 4).Select(i => BitConverter.ToUInt32(b, 4 * i).ToString("x8")));

        /// <summary>null with why when there is not exactly one console in FEL mode, it is not an NES Classic or its SID cannot be read</summary>
        public static TestBootSession Open(IUsbDeviceList devices, Func<IFelUsb> transport, byte[] fes1, byte[] ubootSd, out string why)
            => Open(devices, transport, fes1, ubootSd, null, out why, out _);

        /// <summary>the same, with the bounded wait, progress and cancellation of a console found in its USB update mode (options; null: the
        /// defaults, no progress, no cancellation); entry says how the connection was opened, or why not (entry.Canceled: the person canceled)</summary>
        public static TestBootSession Open(IUsbDeviceList devices, Func<IFelUsb> transport, byte[] fes1, byte[] ubootSd, FelEntryOptions options, out string why, out FelEntryResult entry)
        {
            entry = null;
            var found = FelDiscovery.FindFel(devices);
            if (found.Count == 0) { why = global::CcsConsole.L10n.Msg.T("workbench.engine_shared.no_console_in_fel_mode_was"); return null; }
            if (found.Count > 1) { why = global::CcsConsole.L10n.Msg.T("workbench.engine_shared.more_than_one_device_in_fel"); return null; }
            var usb = transport(); var fel = new Fel(usb) { Fes1Bin = fes1, UBootBin = ubootSd };
            try
            {
                entry = FelEntry.Open(devices, found[0], usb, fel, options);
                if (!entry.Ok) { why = entry.Error; usb.Dispose(); return null; }
                if (fel.UbootCommandOffset < 0) { why = global::CcsConsole.L10n.Msg.T("workbench.engine_shared.u_boot_has_no_bootcmd_variable"); fel.Dispose(); return null; }
                var s = new TestBootSession(usb, fel) { Device = (entry.Device ?? found[0]).ToString(), Entry = entry, Sid = SidText(fel.ReadSid()) };
                if (s.Sid == null) { why = global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.console_s_hardware_id_could_not"); s.Dispose(); return null; }
                why = null; return s;
            }
            catch (Exception ex) { why = global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.console_did_not_answer", "error", ex.Message); try { fel.Dispose(); } catch { } return null; }
        }

        /// <summary>the SID read again on this connection (reads only)</summary>
        public string ReadSid() { try { return SidText(fel.ReadSid()); } catch (Exception) { return null; } }

        /// <summary>DRAM through fes1, the padded image at 0x47400000, then u-boot with "boota 47400000"; once per connection</summary>
        public RamBootResult Boot(byte[] padded, Action<RamBootProgress> progress)
        {
            var res = new RamBootResult { Device = Device }; var t0 = DateTime.UtcNow; var stage = RamBootStage.DramInit;
            void Report(RamBootStage st, string m, long done = 0, long total = 0) => progress?.Invoke(new RamBootProgress { Stage = st, Message = m, Done = done, Total = total });
            if (sent) { res.Error = global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.this_connection_already_started_an_image"); res.FailedAt = stage; return res; }
            if (padded == null || padded.Length == 0 || padded.Length % Fel.sector_size != 0 || padded.Length > RamImage.ImageMax) { res.Error = global::CcsConsole.L10n.Msg.T("workbench.ram_boot_test_boot.image_is_not_a_padded_startup"); res.FailedAt = stage; return res; }
            sent = true;
            try
            {
                Report(stage, global::CcsConsole.L10n.Msg.T("workbench.engine_shared.initializing_the_console_s_memory_fes1")); fel.InitDram(true);
                stage = RamBootStage.Transfer; long total = padded.Length, done = 0;
                Report(stage, global::CcsConsole.L10n.Msg.T("workbench.engine_shared.transferring_the_image_to_ram_at"), 0, total);
                fel.WriteMemory(Fel.transfer_base_m, padded, (a, c) => { done = Math.Min(total, done + Fel.MaxBulkSize); Report(RamBootStage.Transfer, null, done, total); });
                res.Transferred = true;
                stage = RamBootStage.BootCommand; Report(stage, global::CcsConsole.L10n.Msg.T("workbench.engine_shared.starting_the_image", "boot_command", RamImage.BootCommand));
                fel.RunUbootCmd(RamImage.BootCommand);
                res.BootCommandSent = true; res.Elapsed = DateTime.UtcNow - t0; Report(RamBootStage.Done, RamBootResult.NotProof);
            }
            catch (Exception ex) { res.Error = ex.Message; res.FailedAt = stage; res.Elapsed = DateTime.UtcNow - t0; Report(RamBootStage.Failed, ex.Message); }
            return res;
        }

        public void Dispose() { try { fel.Dispose(); } catch { } try { usb.Dispose(); } catch { } }
    }
}
