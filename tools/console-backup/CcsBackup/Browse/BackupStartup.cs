// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The Backup Browser inside a backup's startup images and its encrypted system part (BackupContents, continued). Read-only, offline,
// in memory: nothing is extracted, decrypted or written to disk.
//   Startup images  restore/boot2-active.img (the startup software in use), restore/boot2-slot68.img (hakchi's spare slot, when the console
//                   has one) and recovery/original-kernel.img (the original Nintendo kernel CCS keeps), each an Android boot image
//                   (CcsConsole.RamBoot.BootParts): a container of the console's kernel and its ramdisk (and a second stage when it has
//                   one), not a bootloader (boot0 and boot1 are separate startup stages) and not itself a file system. Its parts are
//                   listed under it, and the ramdisk's files (its cpio archive, decoded from LZO, gzip or not compressed) under the
//                   ramdisk, each with the metadata the archive records. Another ramdisk compression is named and not decoded.
//   The system key  hakchi's own startup (its pinned /init) and the original Nintendo one open the encrypted system part with
//                   "cryptsetup open --type plain --cipher aes-xts-plain --key-file key-file", the key coming from a hakchi-key-file=
//                   word on the command line or a key-file in a stored ramdisk. Each startup image in the backup is looked in, the
//                   command line first. A key's bytes stay in this object's memory (systemKeys), are never shown or written to any list
//                   or record, and are cleared when the backup is closed. The key file itself is listed (it is a file of the ramdisk) as
//                   private: it is never previewed, and this separate entry is exported only when it is itself selected (alone or with
//                   other selected files); a folder, a type, a search or a game skips it. That does not take the key out of anything
//                   else: a whole startup image, its ramdisk and the raw NAND images in reference/ are exported exactly as the backup
//                   holds them (CanHoldKey), so they can still contain the key. No key is assumed to belong only to this console.
//   The system part the console's own system part (the layout's "rootfs" part, restore/nandb.img) as the console stores it. When a key
//                   from a startup image in the same backup decrypts it (Device/XtsView.cs) to a valid SquashFS superblock, it is browsed
//                   like any system image through that read-only decrypted view: every entry listed, previewed and exported with its
//                   checksum worked out on this PC and bound to the part's recorded SHA-256 and the key's startup image's (KeyFrom). A
//                   key that decrypts it to anything else is not used. Without a key that opens it (none in the backup, a damaged or
//                   unchecked startup image, an unsupported ramdisk compression, or a cipher or layout that does not decrypt to a file
//                   system) it stays one whole image with the exact reason, exportable exactly as it is stored. Browsing never makes
//                   anything a restore point.
// Trust: a startup image's parts and files are read only when the image itself matches the backup's checksum (in a salvage open: still
// matches a trusted checksum); a key is taken only from such an image, and the system part is decrypted only when it matches too.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsConsole.RamBoot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace CcsBackup.Browse
{
    public sealed partial class BackupContents
    {
        /// <summary>the startup images a backup can hold, in the order the system key is looked for in them</summary>
        internal static readonly string[] StartupMembers = { "restore/boot2-active.img", "restore/boot2-slot68.img", BackupFormat.OriginalKernelName };
        public static string KeyPrivateText => global::CcsBackup.L10n.Msg.T("workbench.backup_startup.console_s_system_key_the_key");

        /// <summary>a whole file that can contain the system key and is exported exactly as the backup holds it: a startup image (by its
        /// member name or as identified when the backup was opened), a startup image's ramdisk, or a raw NAND image in reference/ (the
        /// physical image holds the startup software; the logical one holds the start of the storage it is kept in). Exports never change
        /// such a file; the export's result and list say it can contain the key.</summary>
        public static bool CanHoldKey(BrowseEntry e) => e != null && e.Kind == EntryKind.File && (
            e.Source == EntrySource.Member && (StartupMembers.Contains(e.Member) || (e.ImageType ?? "").StartsWith("Startup software", StringComparison.Ordinal)
                                               || e.Member == "reference/nand-physical.bin" || e.Member == "reference/nand-logical-head.bin")
            || e.Source == EntrySource.StartupPart && e.Name.StartsWith("ramdisk", StringComparison.Ordinal));

        sealed class KeySource { public BrowseEntry Member; public byte[] Key; public string FoundIn, Why; }
        readonly List<KeySource> keySources = new List<KeySource>();
        /// <summary>the system part's id -> the key that opened it and the startup image it came from (memory only; cleared on Dispose)</summary>
        readonly Dictionary<string, (byte[] key, BrowseEntry from, string foundIn)> systemKeys = new Dictionary<string, (byte[], BrowseEntry, string)>(StringComparer.Ordinal);

        static byte[] ReadAll(Stream s, long n)
        {
            var b = new byte[n]; int got = 0;
            while (got < n) { int k = s.Read(b, got, (int)Math.Min(1 << 20, n - got)); if (k <= 0) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_startup.part_ends_early")); got += k; }
            return b;
        }

        static string RamdiskExtension(string fmt) => fmt == "lzo" ? ".cpio.lzo" : fmt == "gzip" ? ".cpio.gz" : fmt == "cpio" ? ".cpio" : fmt == "xz" ? ".cpio.xz" : fmt == "lzma" ? ".cpio.lzma"
            : fmt == "lz4" ? ".cpio.lz4" : fmt == "bzip2" ? ".cpio.bz2" : fmt == "zstd" ? ".cpio.zst" : "";

        // ------------------------------------------------------------------ startup images
        /// <summary>one startup image (a member): its parts and its ramdisk's files under it, and where the system key is in it</summary>
        void OpenStartup(BrowseEntry x, ZipReader z, List<BrowseEntry> all)
        {
            var ks = new KeySource { Member = x }; keySources.Add(ks);
            string raw = x.HashTrusted ? " " + global::CcsBackup.L10n.Msg.T("workbench.backup_startup.whole_image_can_be_exported_exactly") : "";
            var ze = zip.TryGetValue(x.Member, out var zz) ? zz : null;
            if (!x.HashTrusted || ze == null) { ks.Why = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.no_trusted_checksum_is_known_for"); x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_trusted_checksum_is_known_for"); return; }
            if (ze.Method != 0) { ks.Why = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.it_is_stored_compressed_in_the"); x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.android_boot_image_stored_compressed_in", "raw", raw); return; }
            if (ze.Size > BackupFormat.MaxSize(x.Member)) { ks.Why = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.it_is_larger_than_a_startup"); return; }
            byte[] img; using (var s = z.StoredWindow(ze)) img = ReadAll(s, ze.Size);
            var parts = BootParts.Parse(img.Length >= 2048 ? img.Take(4096).ToArray() : img, img.Length);
            if (!parts.Ok)
            {
                ks.Why = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.its_parts_cannot_be_read", "problem", parts.Problem);
                x.ImageType = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.startup_software_an_android_boot_image");
                x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.android_boot_image_whose_parts_this", "problem", parts.Problem, "raw", raw); return;
            }
            BrowseEntry Part(string name, long at, long size, string why) => new BrowseEntry
            {
                Id = "b:" + x.Id + "|" + name, ParentId = x.Id, Name = name, Source = EntrySource.StartupPart, Kind = EntryKind.File, TypeCode = 'f', Member = x.Member, Container = x,
                InnerPath = "/" + name, InnerRef = at, NestedPath = x.DisplayPath + "/" + name, Size = size, Mode = 0x1A4, Owner = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.startup_image"), Category = Category.SystemFiles, CategoryReason = why,
                HashOrigin = HashOrigin.None, HashText = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.not_worked_out_yet_it_is"),
                DateNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.startup_image_records_no_date_for"),
            };
            var stored = new byte[parts.RamdiskSize]; Buffer.BlockCopy(img, (int)parts.RamdiskAt, stored, 0, stored.Length);
            var fmt = parts.RamdiskSize == 0 ? "none" : BootParts.Format(stored); parts.RamdiskFormat = fmt;
            Add(all, Part("kernel", parts.KernelAt, parts.KernelSize, global::CcsBackup.L10n.Msg.T("workbench.backup_startup.startup_image_s_kernel_the_program")));
            BrowseEntry rpart = null;
            if (parts.RamdiskSize > 0)
            {
                rpart = Part("ramdisk" + RamdiskExtension(fmt), parts.RamdiskAt, parts.RamdiskSize, global::CcsBackup.L10n.Msg.T("workbench.backup_startup.startup_image_s_ramdisk_the_small", "form", (fmt == null ? "yes" : "no" + "_" + (fmt == "cpio" ? "yes" : "no")), "format_name", !(fmt == null) && !(fmt == "cpio") ? (object)(BootParts.FormatName(fmt)) : null));
                Add(all, rpart);
            }
            if (parts.SecondSize > 0) Add(all, Part("second-stage", parts.SecondAt, parts.SecondSize, global::CcsBackup.L10n.Msg.T("workbench.backup_startup.startup_image_s_second_stage")));
            Ramdisk rd = null; string rwhy = null;
            if (rpart == null) rwhy = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_has_no_ramdisk");
            else
                try { rd = Ramdisk.Decode(stored); }
                catch (InvalidDataException ex) { rwhy = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.its_ramdisk_is_damaged", "error", ex.Message); }
                catch (NotSupportedException ex) { rwhy = ex.Message; }
            var key = SystemKey.Find(parts, rd, rwhy);
            if (key.Found) { ks.Key = (byte[])key.Use().Clone(); ks.FoundIn = key.FoundIn; } else ks.Why = key.Why;
            key.Clear();
            int listed = 0;
            if (rd != null) { listed = RamdiskEntries(x, rpart, rd, all); Array.Clear(rd.Data, 0, rd.Data.Length); rd.Data = null; }
            else if (rpart != null) { rpart.IsImage = true; rpart.ImageType = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.ramdisk", "fmt", (fmt == null ? "yes" : "no"), "format_name", !(fmt == null) ? (object)(BootParts.FormatName(fmt)) : null); rpart.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.its_files_are_not_listed_it", "rwhy", rwhy); }
            if (rd != null) { rpart.IsImage = true; rpart.ImageType = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.ramdisk_cpio_archive", "format_name", BootParts.FormatName(fmt)); rpart.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.startup_file_system_the_kernel_unpacks", "found_in", (ks.FoundIn == global::CcsConsole.L10n.Msg.T("workbench.startup_files.ramdisk_s_key_file") ? "yes" : "no"), "listed", listed.ToString()); }
            x.ImageType = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.startup_software_an_android_boot_image_kernel_and", "form", (rd != null ? "yes" : "no"), "listed", (rd != null) ? (object)(listed.ToString()) : null);
            x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.android_boot_image_what") + " " + global::CcsBackup.L10n.Msg.T("workbench.backup_startup.android_boot_image_parts", "form", rd != null ? "yes" : "no", "reason", rwhy)
                + " " + global::CcsBackup.L10n.Msg.T("workbench.backup_startup.android_boot_image_page", "form", parts.MaskedCmdline.Length == 0 ? "yes" : "no", "page", parts.Page.ToString(), "command_line", parts.MaskedCmdline)
                + (ks.Key != null ? " " + global::CcsBackup.L10n.Msg.T("workbench.backup_startup.android_boot_image_key", "form", ks.FoundIn == global::CcsConsole.L10n.Msg.T("workbench.startup_files.ramdisk_s_key_file") ? "yes" : "no", "found_in", ks.FoundIn) : "") + raw;
            Array.Clear(stored, 0, stored.Length); Array.Clear(img, 0, img.Length);   // the image's bytes (the key among them) are read again when a part is
        }

        /// <summary>the ramdisk's files under its part, with the archive's metadata; folders the archive only implies are added as folders</summary>
        int RamdiskEntries(BrowseEntry x, BrowseEntry rpart, Ramdisk rd, List<BrowseEntry> all)
        {
            string Id(string p) => "r:" + rpart.Id + "|" + p;
            var have = new HashSet<string>(rd.Entries.Select(c => c.Path), StringComparer.Ordinal); int n = 0;
            void Implied(string p)
            {
                if (p.Length == 0 || have.Contains(p)) return;
                have.Add(p); int cut = p.LastIndexOf('/'); Implied(p.Substring(0, cut));
                Add(all, new BrowseEntry { Id = Id(p), ParentId = cut == 0 ? rpart.Id : Id(p.Substring(0, cut)), Name = p.Substring(cut + 1), Source = EntrySource.RamdiskFile, Kind = EntryKind.Folder, TypeCode = 'd', Member = x.Member, Container = rpart, InnerPath = p, NestedPath = rpart.DisplayPath + p, Owner = "ramdisk", Category = Category.SystemFiles, CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.folder_the_ramdisk_s_archive_implies") });
                n++;
            }
            foreach (var c in rd.Entries)
            {
                int cut = c.Path.LastIndexOf('/'); var parent = c.Path.Substring(0, cut); Implied(parent);
                var e = new BrowseEntry
                {
                    Id = Id(c.Path), ParentId = parent.Length == 0 ? rpart.Id : Id(parent), Name = c.Name, Source = EntrySource.RamdiskFile, Member = x.Member, Container = rpart, InnerPath = c.Path, NestedPath = rpart.DisplayPath + c.Path,
                    TypeCode = c.TypeCode, Mode = c.Mode & 0xFFF, Uid = c.Uid, Gid = c.Gid, Links = c.Links, Inode = c.Ino, LinkTarget = c.LinkTarget, Owner = "ramdisk",
                    Kind = c.TypeCode == 'd' ? EntryKind.Folder : c.TypeCode == 'f' ? EntryKind.File : c.TypeCode == 'l' ? EntryKind.Link : EntryKind.Special,
                    MtimeSeconds = c.Mtime, DateSource = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.as_recorded_in_the_ramdisk"), Category = Category.SystemFiles, CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.in_the_ramdisk_of_the_startup", "name", x.Name),
                };
                e.Size = e.Kind == EntryKind.File || e.Kind == EntryKind.Link ? c.Size : 0;
                if (c.Mtime == 0) e.DateNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.no_date_was_recorded_in_the");
                if (c.Problem != null) e.Unreadable = c.Problem;
                else if (c.TypeCode == '?') e.Unreadable = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.entry_of_a_kind_this_version");
                if (e.Kind == EntryKind.File)
                {
                    if (e.Unreadable != null) { e.HashOrigin = HashOrigin.Unreadable; e.HashText = e.Unreadable; }
                    else { e.HashOrigin = HashOrigin.None; e.HashText = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.not_worked_out_yet_it_is_worked_out"); }
                    if (c.Path == "/key-file") { e.Private = KeyPrivateText; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.console_s_system_key_file_in", "name", x.Name); }
                    if (c.Links > 1) { var k = rpart.Id + "|" + c.Ino; if (!byNestedInode.TryGetValue(k, out var l)) byNestedInode[k] = l = new List<BrowseEntry>(); l.Add(e); }
                }
                Add(all, e); n++;
            }
            return n;
        }

        // ------------------------------------------------------------------ the encrypted system part
        /// <summary>the system part, when it is not a file system as it is stored: decrypted on this PC with a key from a startup image in this
        /// backup, read only, when what that key decrypts it to is a valid SquashFS superblock; otherwise one whole image with the reason</summary>
        void OpenEncryptedSystem(BrowseEntry e, ZipReader z, List<BrowseEntry> all, Dictionary<string, GameGroup> games, Func<bool> cancelled)
        {
            string raw = e.Unreadable == null && e.HashTrusted ? " " + global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_can_be_exported_as_one") : "";
            var ze = zip.TryGetValue(e.Member, out var zz) ? zz : null;
            e.ImageType = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.system_part_not_a_file_system");
            if (!e.HashTrusted || ze == null) { e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.console_s_system_part_exactly_as"); return; }
            if (ze.Method != 0) { e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.console_s_system_part_stored_compressed", "raw", raw); return; }
            if (e.Size % XtsView.Sector != 0) { e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.console_s_system_part_exactly_as_the_console", "raw", raw); return; }
            var tried = new List<string>(); var seen = new List<byte[]>();
            foreach (var k in keySources)
            {
                if (k.Key == null) { tried.Add(k.Member.Member + ": " + k.Why); continue; }
                var same = seen.FindIndex(o => o.SequenceEqual(k.Key));
                if (same >= 0) { tried.Add(global::CcsBackup.L10n.Msg.T("workbench.backup_startup.same_key_as_above", "member", k.Member.Member)); continue; }
                seen.Add(k.Key);
                string why;
                try { using (var v = new XtsView(z.StoredWindow(ze), k.Key)) { new SquashFsReader(v); why = null; } }
                catch (InvalidDataException ex) { why = ex.Message == global::CcsBackup.L10n.Msg.T("workbench.squash_fs.not_a_squashfs_file_system") ? global::CcsBackup.L10n.Msg.T("workbench.backup_startup.decrypted_with_its_key_it_is", "found_in", k.FoundIn) : global::CcsBackup.L10n.Msg.T("workbench.backup_startup.decrypted_with_its_key_it_starts", "found_in", k.FoundIn, "error", ex.Message); }
                catch (IOException ex) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_could_not_be_read", "error", ex.Message); }
                if (why != null) { tried.Add(k.Member.Member + ": " + why); continue; }
                systemKeys[e.Id] = ((byte[])k.Key.Clone(), k.Member, k.FoundIn);
                e.KeyFrom = k.Member.Member; e.KeyFromSha256 = k.Member.Sha256;
                OpenSystemImage(e, () => new XtsView(z.StoredWindow(ze), systemKeys[e.Id].key), all, games, cancelled, true);
                return;
            }
            foreach (var m in StartupMembers.Where(n => !keySources.Any(k => k.Member.Member == n)))
                tried.Add(global::CcsBackup.L10n.Msg.T("workbench.backup_startup.key_member_tried", "form", byId.TryGetValue("m:" + m, out var me) && me.Unreadable != null ? "yes" : "no", "member", m, "reason", me != null && me.Unreadable != null ? char.ToLowerInvariant(me.Unreadable[0]) + me.Unreadable.Substring(1).TrimEnd('.') : null));
            bool anyKey = keySources.Any(k => k.Key != null);
            e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_startup.console_s_system_part_exactly_as_the_console_stores_it", "any_key", (anyKey ? "yes" : "no"), "list", string.Join("; ", tried), "raw", raw);
        }

        /// <summary>the decrypted view of a system part this backup opened with a key (null: it is read as it is stored)</summary>
        Stream DecryptedView(BrowseEntry holder, Stream stored) => systemKeys.TryGetValue(holder.Id, out var k) ? new XtsView(stored, k.key) : stored;

        /// <summary>the bytes of a startup image's part, or of a file in its ramdisk</summary>
        void CopyStartup(BrowseEntry e, Stream f, Stream sink, Func<bool> cancelled)
        {
            var part = e.Source == EntrySource.StartupPart ? e : e.Container;
            var member = part.Container; var z = Zip(f); var ze = z.Find(member.Member) ?? throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_startup.startup_image_is_not_in_the"));
            using (var s = z.StoredWindow(ze))
            {
                if (part.InnerRef < 0 || part.InnerRef + part.Size > s.Length) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_startup.part_lies_outside_the_startup_image"));
                s.Position = part.InnerRef;
                if (e.Source == EntrySource.StartupPart) { Streams.Copy(new SubStream(s, part.InnerRef, part.Size), sink, part.Size, cancelled); return; }
                var stored = ReadAll(s, part.Size); Ramdisk rd;
                try { rd = Ramdisk.Decode(stored); }
                catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException) { throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_startup.ramdisk_could_not_be_decoded", "error", ex.Message)); }
                try
                {
                    var c = rd.Entries.FirstOrDefault(x => x.Path == e.InnerPath) ?? throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_startup.it_is_not_in_the_ramdisk"));
                    if (c.Size != e.Size) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_reads_back_with_a_different"));
                    rd.CopyFile(c, sink);
                }
                finally { Array.Clear(rd.Data, 0, rd.Data.Length); rd.Data = null; }
            }
        }

        void ClearKeys()
        {
            foreach (var k in keySources) if (k.Key != null) Array.Clear(k.Key, 0, k.Key.Length);
            foreach (var k in systemKeys.Values) Array.Clear(k.key, 0, k.key.Length);
            keySources.Clear(); systemKeys.Clear();
        }
    }
}
