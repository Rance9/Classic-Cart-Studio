// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Console Browser: the console's check-up and its files, read live from a backup-image session that runs in the console's memory
// (nothing installed on the console; the backup image has no code that writes its storage). The data storage is read through ccsbr's
// "range" verb, each piece checked end to end (the console's own count and MD5), and parsed on the PC by the same read-only ext4 reader
// backups use: no mount, no journal replay, no repair.
//   check-up   startup software recognized or not (a kernel outside the known list is "not recognized", never "fake"); what is installed
//              (Nintendo's, hakchi's, Classic Cart Studio's, other programs' files); the data storage's file system figures as the file
//              system itself records them: total, used, free, reserved for the system and available (free minus reserved); its condition.
//              A figure that cannot be read is reported as unknown, never estimated.
using CcsBackup.Device;
using CcsBackup.Ext4;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CcsBackup.Engine
{
    /// <summary>a read-only, seekable view of one console storage part, read in checked pieces of up to 1 MiB (a few kept in memory)</summary>
    public sealed class RemotePartStream : Stream
    {
        const int Chunk = 1 << 20; const int Keep = 16;
        readonly RecoveryConsole con; readonly string target; readonly long length; readonly Func<bool> cancelled;
        readonly Dictionary<long, byte[]> cache = new Dictionary<long, byte[]>(); readonly LinkedList<long> order = new LinkedList<long>();
        long pos; public long RangeReads { get; private set; }
        public RemotePartStream(RecoveryConsole con, string target, long length, Func<bool> cancelled = null) { this.con = con; this.target = target; this.length = length; this.cancelled = cancelled; }
        byte[] Get(long idx)
        {
            if (cache.TryGetValue(idx, out var b)) { order.Remove(idx); order.AddFirst(idx); return b; }
            long off = idx * Chunk; int n = (int)Math.Min(Chunk, length - off); n = (n + 4095) / 4096 * 4096;
            var ms = new MemoryStream(); var r = con.ReadRange(target, off, n, ms, cancelled); RangeReads++;
            if (!r.Ok) throw new IOException(r.Problem);
            b = ms.ToArray(); cache[idx] = b; order.AddFirst(idx);
            if (order.Count > Keep) { cache.Remove(order.Last.Value); order.RemoveLast(); }
            return b;
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (pos >= length) return 0; count = (int)Math.Min(count, length - pos); int done = 0;
            while (done < count)
            {
                var c = Get((pos + done) / Chunk); int at = (int)((pos + done) % Chunk); int k = Math.Min(count - done, c.Length - at);
                if (k <= 0) break; Buffer.BlockCopy(c, at, buffer, offset + done, k); done += k;
            }
            pos += done; return done;
        }
        public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => false;
        public override long Length => length; public override long Position { get => pos; set => pos = value; }
        public override long Seek(long o, SeekOrigin s) => pos = s == SeekOrigin.Begin ? o : s == SeekOrigin.Current ? pos + o : length + o;
        public override void Flush() { } public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    public sealed class ConsoleCheckup
    {
        public string ConsoleTag, KernelText, ActiveMd5, Condition, DataDevice, Problem; public bool KernelRecognized, HakchiPresent, CcsPresent;
        /// <summary>the console model its board and region answer with (ConsoleModels), its name and the games it ships with</summary>
        public string PhysicalModel, ModelName; public int StockGames;
        public long? PartBytes, TotalBytes, UsedBytes, FreeBytes, ReservedBytes, AvailableBytes; public JObj Installed;
        public JObj ToJson() => new JObj
        {
            { "console_tag", ConsoleTag }, { "physical_model", PhysicalModel }, { "model", ModelName }, { "stock_games", (long)StockGames }, { "kernel_recognized", KernelRecognized }, { "kernel", KernelText }, { "active_md5", ActiveMd5 }, { "hakchi", HakchiPresent }, { "classic_cart_studio", CcsPresent },
            { "data_device", DataDevice }, { "condition", Condition }, { "installed", Installed }, { "problem", Problem },
            { "storage", new JObj { { "part_bytes", PartBytes }, { "total_bytes", TotalBytes }, { "used_bytes", UsedBytes }, { "free_bytes", FreeBytes }, { "reserved_bytes", ReservedBytes }, { "available_bytes", AvailableBytes } } },
        };
    }

    /// <summary>what a Console Browser event or result says (Workbench.cs ShowCheckup): Checked (the console identified and read), Partial
    /// (identified, but something could not be read: its own problem), or NotIdentified (no console was identified: the session was refused,
    /// canceled, busy or unavailable before that, and the worker's own reason is the result's top-level problem)</summary>
    public enum CheckupKind { Checked, Partial, NotIdentified }

    public sealed class CheckupOutcome
    {
        public CheckupKind Kind; public string State, Problem, ConsoleTag; public Dictionary<string, object> Checkup;
        public static CheckupOutcome Of(Dictionary<string, object> ev)
        {
            var c = ev?.O("checkup"); var o = new CheckupOutcome { State = ev?.S("state"), Checkup = c, ConsoleTag = c?.S("console_tag") };
            if (c == null || string.IsNullOrEmpty(o.ConsoleTag)) { o.Kind = CheckupKind.NotIdentified; o.Problem = ev?.S("problem") ?? c?.S("problem"); return o; }
            o.Problem = c.S("problem");
            o.Kind = o.Problem != null || o.State == "partial" ? CheckupKind.Partial : CheckupKind.Checked;
            return o;
        }
    }

    public static class ConsoleBrowser
    {
        /// <summary>the check-up: reads only</summary>
        /// <summary>identified: told the console's identity once it is checked (before its storage is read), as CaptureEngine does</summary>
        public static ConsoleCheckup Checkup(RecoveryConsole con, string expectedImage, Func<bool> cancelled = null, Action<ConsoleIdentity> identified = null)
        {
            var id = con.Identify(); var c = new ConsoleCheckup { ConsoleTag = id.ShortTag, ActiveMd5 = id.ActiveMd5 };
            c.PhysicalModel = id.Model?.Id; c.ModelName = id.Model?.Name; c.StockGames = id.Model?.StockGames ?? 0;
            c.KernelRecognized = KnownKernels.IsStockFor(id.Model, id.Region, id.ActiveMd5);
            c.KernelText = c.KernelRecognized ? global::CcsBackup.L10n.Msg.T("workbench.console_browser.nintendo_s_original_startup_software", "release_for", KnownKernels.ReleaseFor(id.Model, id.Region, id.ActiveMd5))
                : id.ActiveHakchiEntries > 0 ? global::CcsBackup.L10n.Msg.T("workbench.console_browser.modified_startup_software_hakchi_not_on") : global::CcsBackup.L10n.Msg.T("workbench.console_browser.startup_software_not_on_this_version");
            List<PartitionEntry> parts;
            // a console whose identity is refused (none readable, another model, another layout) is not identified: its check-up names no
            // console (the window shows the reason, never a check-up, and records no console as seen)
            try { parts = Support.CheckForBackup(id, expectedImage, "identify"); } catch (ConsoleRefusedException ex) { c.Problem = ex.Message; c.ConsoleTag = null; return c; }
            identified?.Invoke(id);
            var data = parts.FirstOrDefault(p => p.Label == "data" || p.Label == "rootfs_data");
            if (data == null) { c.Problem = global::CcsBackup.L10n.Msg.T("workbench.console_browser.console_s_data_storage_was_not"); return c; }
            c.DataDevice = data.Device; c.PartBytes = data.Bytes;
            try
            {
                var st = new RemotePartStream(con, data.Device, data.Bytes, cancelled); var fs = new Ext4Reader(st);
                long bs = fs.BlockSize; c.Condition = fs.Condition;
                c.TotalBytes = fs.BlocksCount * bs; c.FreeBytes = fs.FreeBlocks * bs; c.ReservedBytes = fs.ReservedBlocks * bs;
                c.UsedBytes = c.TotalBytes - c.FreeBytes; c.AvailableBytes = Math.Max(0, c.FreeBytes.Value - c.ReservedBytes.Value);
                var inv = Inventory.Build(st, data.Device, cancelled);
                if (inv.Problem == null) { c.Installed = inv.Summary; c.HakchiPresent = inv.HakchiPresent; c.CcsPresent = inv.CcsPresent; }
                else c.Problem = global::CcsBackup.L10n.Msg.T("workbench.console_browser.data_storage_s_files_could_not", "problem", inv.Problem);
            }
            catch (Exception ex) when (ex is IOException || ex is Ext4Exception) { c.Problem = global::CcsBackup.L10n.Msg.T("workbench.console_browser.data_storage_could_not_be_read", "error", ex.Message); }
            return c;
        }
    }
}
