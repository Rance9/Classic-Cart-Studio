// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The Backup Browser inside the parts of a backup that hold other files (BackupContents, continued). Read-only, offline, nothing is ever
// extracted to disk: every file is read in place through the backup file the browser holds open.
//   System images   a SquashFS console system root, wherever the backup holds one: a file on the data storage whose bytes start as one
//                   (CCS Nucleus's own roots, /var/lib/ccs/nucleus/roots/*.hsqs; hakchi's firmware folder, /var/lib/hakchi/firmware/*.hsqs;
//                   anything else that is one), or a storage part of the backup that is one. Supported: SquashFS 4.0 with gzip or xz
//                   (LZMA2) contents (Device/SquashFs.cs). Each is identified by hakchi's own rules (Engine/SystemImage.cs: NES Classic,
//                   Famicom Mini or SNES Classic system, its region and recorded version) and every entry inside it is listed under it
//                   with its metadata. Another compression, an image whose superblock or file list cannot be read, or a part that is not a
//                   file system stays one whole item with the exact reason and what is missing (a decoder, the console's key); a whole item
//                   that matches its checksum can still be exported exactly as the backup holds it.
//   The system part the console's own system part (the layout's "rootfs" part) is stored as the console reads it from its storage. A
//                   plain SquashFS system part is browsed like any other system image. An encrypted one (the NES Classic's own) is
//                   decrypted on this PC, read only, with the system key a startup image in the same backup carries, and browsed the same
//                   way when what it decrypts to is a valid SquashFS file system; otherwise it stays one exact image with the precise
//                   reason (BackupStartup.cs, which also lists every startup image's parts and ramdisk files).
//   The package     CCS/Console-HOME.ccs, the console's CCS HOME as a .ccs collection package (Ext4/CcsExport.cs), read with the strict
//                   package reader (Compose/SafeZip.cs) straight from the backup file: its games, saves, artwork, the collection and its
//                   settings, and the startup picture and HOME design collection.json carries, each a file of its own.
// Checksums, and where each comes from:
//   recorded        a file of the package that its own list (ccs-manifest.json) records with its size and SHA-256 (PackageList), and the
//                   startup picture and design collection.json records the same way: recorded when the backup was made, inside a part
//                   that matches the backup's checksum;
//   derived         a file of a system image (an image keeps no checksum of each of its files), and a package file its list does not
//                   record: worked out on this PC by reading it through its holder, only when the holder's own checksum is trusted
//                   (recorded, or itself worked out from the verified data storage), and bound to that holder's path and SHA-256 (BoundTo,
//                   BoundToSha256). Never written into the backup, never presented as a checksum from the time the backup was made;
//   none            a holder that is damaged or cannot be checked is never opened: a damaged backup offers a system image only when the
//                   image file itself still matches the checksum the backup's file list recorded for it (the per-file proof).
using CcsBackup.Archive;
using CcsBackup.Compose;
using CcsBackup.Device;
using CcsBackup.Engine;
using CcsBackup.Ext4;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CcsBackup.Browse
{
    public sealed partial class BackupContents
    {
        /// <summary>at most this many entries inside system images and the package of one backup (each image also has its own limit)</summary>
        public const int MaxNestedEntries = 400000;
        const long MaxListJson = 64000000;
        static string Pkg => global::CcsBackup.L10n.Msg.T("workbench.backup_nested.classic_cart_studio_home_package");
        static readonly Regex Hex64Re = new Regex("^[0-9a-f]{64}$", RegexOptions.CultureInvariant), SlotRe = new Regex(@"^slot([1-4])\.ccsstate$", RegexOptions.CultureInvariant);
        internal static readonly ZipLimits PackageLimits = new ZipLimits
        {
            What = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.collection_package"), MaxMembers = 50000, MaxArchiveBytes = BackupFormat.MaxSize(BackupFormat.ExportName), MaxTotalBytes = 8000000000, MaxRatio = 400,
            MaxMemberBytes = n => 2000000000, Allowed = n => true,   // every safe name is listed; one a package never has is shown as unexpected
        };

        List<ZipEntryInfo> parts;   // a backup whose table of contents is damaged: the parts Backup Repair's part finder located and checked
        public string FoundBy { get; private set; }
        int nested;
        readonly Dictionary<string, List<BrowseEntry>> byNestedInode = new Dictionary<string, List<BrowseEntry>>(StringComparer.Ordinal);

        /// <summary>the backup file's parts: through its own table of contents, or (damaged) through the places the part finder checked</summary>
        ZipReader Zip(Stream f) => parts == null ? new ZipReader(f, BackupFormat.Allowed) : ZipReader.OfLocatedParts(f, parts);

        // ------------------------------------------------------------------ finding the holders
        /// <summary>Every system image, the system part's explanation and the package, with what is inside each (called once by Build, with the
        /// backup file open). data: the data storage's reader (null when none of its files can be read).</summary>
        void Nest(List<BrowseEntry> all, ZipReader z, Stream f, Dictionary<string, object> m, Ext4Reader data, List<GameGroup> games, Func<bool> cancelled)
        {
            var sysDev = (m?.O("layout")?.A("partitions") ?? new List<object>()).OfType<Dictionary<string, object>>().FirstOrDefault(p => p.S("label") == "rootfs")?.S("device");
            var sysMember = sysDev == null ? null : "restore/" + sysDev + ".img";
            var keys = games.ToDictionary(g => g.Key, StringComparer.Ordinal);
            var members = all.Where(x => x.Source == EntrySource.Member && x.Kind == EntryKind.File).ToList();
            // the startup images first (each one's parts and ramdisk files, and where its system key is), the named ones in the order the key
            // is looked for in them
            bool IsStartup(BrowseEntry e) => e.IsImage && e.Unreadable == null && !e.Member.StartsWith("reference/", StringComparison.Ordinal) && (e.ImageType ?? "").StartsWith("Startup software", StringComparison.Ordinal);
            foreach (var e in members.Where(IsStartup).OrderBy(e => Array.IndexOf(StartupMembers, e.Member) is int i && i >= 0 ? i : StartupMembers.Length).ThenBy(e => e.Member, StringComparer.Ordinal).ToList())
            {
                if (cancelled != null && cancelled()) throw new OperationCanceledException();
                OpenStartup(e, z, all);
            }
            foreach (var e in members)
            {
                if (cancelled != null && cancelled()) throw new OperationCanceledException();
                if (e.Member == BackupFormat.ExportName) { OpenPackage(e, z, all, keys); continue; }
                if (!e.IsImage || e.Unreadable != null || e.Member == DataMember || e.Member.StartsWith("reference/", StringComparison.Ordinal) || IsStartup(e)) continue;   // a damaged or missing part keeps its own note
                var ze = zip.TryGetValue(e.Member, out var zz) ? zz : null;
                var t = e.ImageType ?? "";
                if (t == global::CcsBackup.L10n.Msg.T("workbench.backup_contents.squashfs_file_system") && ze != null && ze.Method == 0)
                    OpenSystemImage(e, () => z.StoredWindow(ze), all, keys, cancelled, e.Member == sysMember);
                else if (e.Member == sysMember && !t.StartsWith("SquashFS", StringComparison.Ordinal) && !t.StartsWith("ext2", StringComparison.Ordinal) && !t.StartsWith("FAT", StringComparison.Ordinal) && !t.StartsWith("Empty", StringComparison.Ordinal))
                    OpenEncryptedSystem(e, z, all, keys, cancelled);
                else MemberImageNote(e, e.Member == sysMember);
            }
            // an image file in a damaged data storage that has no per-file proof: never opened (nothing inside it could be checked)
            foreach (var e in all.Where(x => x.Source == EntrySource.DataFile && x.Kind == EntryKind.File && x.Unreadable != null && x.Name.EndsWith(".hsqs", StringComparison.OrdinalIgnoreCase)))
                e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.system_image_file_that_cannot_be");
            if (data != null)
                foreach (var e in all.Where(x => x.Source == EntrySource.DataFile && x.Kind == EntryKind.File && x.Unreadable == null && x.Size >= 96).ToList())
                {
                    if (cancelled != null && cancelled()) throw new OperationCanceledException();
                    byte[] head; try { head = Head(data, e.Inode, 4); } catch (Ext4Exception) { head = null; }
                    if (head == null || head.Length < 4 || head[0] != 'h' || head[1] != 's' || head[2] != 'q' || head[3] != 's') continue;
                    if (!e.HashTrusted && e.HashOrigin != HashOrigin.None) continue;
                    OpenSystemImage(e, () => data.OpenFile(e.Inode), all, keys, cancelled, false);
                }
            games.Clear(); games.AddRange(keys.Values.Where(g => g.Entries.Count > 0).OrderBy(x => x.Title, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Key, StringComparer.Ordinal));
        }

        /// <summary>what a storage part that is not browsed holds, and exactly what is missing to list its files</summary>
        static void MemberImageNote(BrowseEntry e, bool systemPart)
        {
            var t = e.ImageType ?? "";
            string raw = e.Unreadable == null && e.HashTrusted ? " " + global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_can_be_exported_as_one") : "";
            if (systemPart && t.StartsWith("Empty", StringComparison.Ordinal)) { e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.console_s_system_part_it_starts", "raw", raw); return; }
            if (t.StartsWith("Bootloader", StringComparison.Ordinal)) e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.startup_stage_of_the_console_a", "raw", raw);
            else if (t.StartsWith("ext2", StringComparison.Ordinal)) e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.ext2_3_4_file_system_that", "raw", raw);
            else if (t.StartsWith("FAT", StringComparison.Ordinal)) e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.fat_file_system_this_version_has", "raw", raw);
            else if (t.StartsWith("Empty", StringComparison.Ordinal)) e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.it_starts_with_zeros_no_file", "raw", raw);
            else if (t.IndexOf("SquashFS", StringComparison.Ordinal) >= 0) e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.squashfs_file_system_that_is_not", "raw", raw);
            else e.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.not_a_file_system_this_version", "raw", raw);
        }

        // ------------------------------------------------------------------ system images
        /// <summary>One system image (x: the file on the data storage or the storage part that is one): identified, then listed entry by
        /// entry under it; or kept whole with the reason. open: a new seekable stream of the image's exact bytes.</summary>
        void OpenSystemImage(BrowseEntry x, Func<Stream> open, List<BrowseEntry> all, Dictionary<string, GameGroup> games, Func<bool> cancelled, bool systemPart)
        {
            x.IsImage = true;
            bool dec = systemKeys.TryGetValue(x.Id, out var key);
            string raw = x.HashTrusted ? " " + global::CcsBackup.L10n.Msg.T("workbench.backup_nested.whole_image_can_be_exported_exactly", "dec", (dec ? "yes" : "no")) : "";
            string what = systemPart ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.console_s_system_part") : global::CcsBackup.L10n.Msg.T("workbench.backup_nested.this_system_image");
            string decText = dec ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.decrypted_on_this_pc_read_only", "member", key.from.Member, "found_in", key.foundIn) + " " : "";
            Stream st; SquashFsReader sq;
            try { st = open(); sq = new SquashFsReader(st); }
            catch (Exception ex) when (ex is InvalidDataException || ex is Ext4Exception || ex is IOException)
            {
                x.ImageType = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.not_a_readable_system_image");
                x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.it_starts_as_a_squashfs_file", "error", ex.Message, "raw", raw); return;
            }
            if (!sq.CanRead)
            {
                x.ImageType = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.squashfs_file_system", "compression_name", sq.CompressionName);
                x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.squashfs_file_system_whose_contents_are", "compression_name", sq.CompressionName, "raw", raw); return;
            }
            SystemImageInfo id;
            try { id = SystemImage.Identify(st); }
            catch (Exception ex) when (ex is Ext4Exception || ex is IOException) { id = new SystemImageInfo { Why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.could_not_be_read", "error", ex.Message) }; }
            List<SquashFsReader.Node> nodes;
            try { nodes = sq.ListAll(cancelled, Math.Min(SquashFsReader.MaxEntries, MaxNestedEntries - nested)); }
            catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException || ex is Ext4Exception || ex is IOException)
            {
                x.ImageType = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.squashfs_file_system_damaged", "form", (systemPart ? "yes" + "_" + (dec ? "yes" : "no") : "no"), "compression_name", sq.CompressionName);
                x.ImageSystem = id.Ok ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.text", "form", (id.Version != null ? "yes" : "no"), "text", id.Text, "version", (id.Version != null) ? (object)(id.Version) : null) : null;
                x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.its_list_of_files_cannot_be", "dec_text", decText, "error", ex.Message, "what", what, "raw", raw); return;
            }
            nested += nodes.Count;
            x.ImageSystem = id.Ok ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.text", "form", (id.Version != null ? "yes" : "no"), "text", id.Text, "version", (id.Version != null) ? (object)(id.Version) : null) : null;
            x.ImageType = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.system_image_squashfs", "form", (systemPart ? "yes" : "no") + "_" + (dec ? "yes" : "no") + "_" + (id.Ok ? "yes" : "no"), "compression_name", sq.CompressionName, "text", (id.Ok) ? (object)(id.Text) : null);
            x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.squashfs_file_system_it_its_entries", "form", (id.Ok ? "yes" : "no") + "_" + (x.HashTrusted ? "yes" : "no") + "_" + (dec ? "yes" : "no") + "_" + (dec ? "yes" : "no"), "image_system", (id.Ok) ? (object)(x.ImageSystem) : null, "why", !(id.Ok) ? (object)(id.Why) : null, "dec_text", decText, "nodes_count", nodes.Count.ToString(), "raw", raw);
            var list = new List<BrowseEntry>();
            foreach (var n in nodes)
            {
                int cut = n.Path.LastIndexOf('/'); var parent = n.Path.Substring(0, cut);
                var e = new BrowseEntry
                {
                    Id = "s:" + x.Id + "|" + n.Path, ParentId = parent.Length == 0 ? x.Id : "s:" + x.Id + "|" + parent, Name = n.Name, Source = EntrySource.ImageFile, Member = x.Member,
                    Container = x, InnerPath = n.Path, InnerRef = n.Ref, NestedPath = x.DisplayPath + n.Path, TypeCode = n.TypeCode, Mode = n.Mode, Uid = n.Uid, Gid = n.Gid, Links = n.Links, Inode = n.InodeNumber,
                    Kind = n.Type == 1 ? EntryKind.Folder : n.Type == 2 ? EntryKind.File : n.Type == 3 ? EntryKind.Link : EntryKind.Special, LinkTarget = n.LinkTarget, Owner = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.system_image"),
                    MtimeSeconds = n.Mtime, DateSource = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.as_recorded_in_the_system_image"), Category = Category.SystemFiles, CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.part_of_the_system_image", "name", x.Name),
                };
                e.Size = e.Kind == EntryKind.File || e.Kind == EntryKind.Link ? n.Size : 0;
                if (n.Mtime == 0) e.DateNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.no_date_was_recorded_in_the");
                if (e.Kind == EntryKind.File) { e.HashOrigin = HashOrigin.None; e.HashText = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.not_worked_out_yet_it_is", "form", (dec ? "yes" : "no") + "_" + (x.HashTrusted ? "yes" : "no")); }
                if (dec) { e.KeyFrom = key.from.Member; e.KeyFromSha256 = key.from.Sha256; }
                if (n.Type == 0) { e.TypeCode = '?'; e.Unreadable = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.entry_of_a_kind_this_version"); }
                list.Add(e); Add(all, e);
                if (e.Kind == EntryKind.File) { var k = x.Id + "|" + e.Inode; if (!byNestedInode.TryGetValue(k, out var l)) byNestedInode[k] = l = new List<BrowseEntry>(); l.Add(e); }
            }
            try { ClassifyImage(x, list, sq, games); } catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException || ex is Ext4Exception || ex is IOException) { }
        }

        /// <summary>games inside a system image: a folder X under /usr/share/games/ holding X.desktop (the stock systems' own layout, the same
        /// rule as hakchi's game folders: its .desktop's Name=, Code=, Exec= and Icon=; a game file is also recognized by its NES header)</summary>
        static void ClassifyImage(BrowseEntry x, List<BrowseEntry> es, SquashFsReader sq, Dictionary<string, GameGroup> games)
        {
            var kids = es.GroupBy(e => e.InnerPath.Substring(0, e.InnerPath.LastIndexOf('/'))).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            byte[] Read(BrowseEntry e, long max) { if (e.Kind != EntryKind.File || e.Size > max) return null; var ms = new MemoryStream(); sq.ReadFile(e.InnerRef, ms, max); return ms.ToArray(); }
            foreach (var d in es.Where(e => e.Kind == EntryKind.Folder && e.InnerPath.StartsWith("/usr/share/games/", StringComparison.Ordinal)).OrderBy(e => e.InnerPath.Count(c => c == '/')))
            {
                if (!kids.TryGetValue(d.InnerPath, out var inside)) continue;
                var desk = inside.FirstOrDefault(k => k.Kind == EntryKind.File && k.Name == d.Name + ".desktop"); if (desk == null || desk.GameKey != null) continue;
                var b = Read(desk, 64000); var f = Classifier.Desktop(b == null ? null : Encoding.UTF8.GetString(b));
                var code = f.TryGetValue("Code", out var c0) && c0.Trim().Length > 0 ? c0.Trim() : d.Name;
                var key = "img:" + x.Id + "|" + code;
                if (!games.TryGetValue(key, out var g))
                {
                    var title = f.TryGetValue("Name", out var nm) && nm.Trim().Length > 0 ? nm.Trim() : null;
                    if (title != null && title.Length > 200) title = title.Substring(0, 200);
                    var stock = title == null && Classifier.StockGames.TryGetValue(code, out var st) ? st : null;
                    games[key] = g = new GameGroup { Key = key, Code = code, Title = title ?? stock ?? code, TitleKnown = title != null || stock != null, TitleSource = title != null ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.game_s_entry_in_the_system", "display_path", desk.DisplayPath) : stock != null ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.nes_classic_s_own_game_list") : global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_name_is_recorded_for_it"), Kind = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.game_in_the_system_image", "name", x.Name) };
                }
                string Local(string v)
                {
                    if (string.IsNullOrEmpty(v)) return null;
                    foreach (var pre in new[] { d.InnerPath + "/", "/var/games/" + d.Name + "/" })
                        if (v.StartsWith(pre, StringComparison.Ordinal) && v.Length > pre.Length && v.IndexOf('/', pre.Length) < 0) return v.Substring(pre.Length);
                    return null;
                }
                var exec = new HashSet<string>(StringComparer.Ordinal);
                if (f.TryGetValue("Exec", out var ex)) foreach (var t in ex.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)) { var n = Local(t.Trim('"', '\'')); if (n != null) exec.Add(n); }
                var icon = f.TryGetValue("Icon", out var ic) ? Local(ic.Trim()) : null;
                var art = new HashSet<string>(StringComparer.Ordinal) { code + ".png", code + "_small.png", code + "_original.png", code + "_spine.png", code + "_logo.png" };
                void Set(BrowseEntry e, Category cat, string why, string role) { e.Category = cat; e.CategoryReason = why; e.GameKey = key; e.Role = role; e.GameRelative = e.InnerPath.Substring(d.InnerPath.Length + 1); if (e.Kind != EntryKind.Folder) g.Entries.Add(e); }
                IEnumerable<BrowseEntry> Under(string dir) { if (kids.TryGetValue(dir, out var l)) foreach (var k in l) { yield return k; if (k.Kind == EntryKind.Folder) foreach (var u in Under(k.InnerPath)) yield return u; } }
                foreach (var e in Under(d.InnerPath))
                {
                    bool direct = e.InnerPath.LastIndexOf('/') == d.InnerPath.Length;
                    if (e == desk) { Set(e, Category.Games, global::CcsBackup.L10n.Msg.T("workbench.backup_nested.game_s_entry_in_the_system_image_its"), "game-entry"); continue; }
                    if (direct && e.Kind == EntryKind.File)
                    {
                        if (exec.Contains(e.Name)) { Set(e, Category.Games, global::CcsBackup.L10n.Msg.T("workbench.backup_nested.game_file_its_entry_starts"), "game-file"); continue; }
                        var h = e.Size >= 4 ? Read(e, 4096)?.Take(4).ToArray() : null;
                        if (e.Size <= 4096 && h != null && h.Length == 4 && (h[0] == 'N' && h[1] == 'E' && h[2] == 'S' || h[0] == 'F' && h[1] == 'D' && h[2] == 'S') && h[3] == 0x1A) { Set(e, Category.Games, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nes_game_file_it_starts_with"), "game-file"); continue; }
                        if (icon == e.Name) { Set(e, Category.Artwork, global::CcsBackup.L10n.Msg.T("workbench.backup_nested.game_s_picture_its_entry_shows"), "box-art"); continue; }
                        if (art.Contains(e.Name)) { Set(e, Category.Artwork, global::CcsBackup.L10n.Msg.T("workbench.backup_nested.one_of_the_game_s_pictures"), "artwork"); continue; }
                    }
                    Set(e, Category.EverythingElse, global::CcsBackup.L10n.Msg.T("workbench.backup_nested.in_this_game_s_folder_in"), e.Kind == EntryKind.Folder ? "folder" : "other");
                }
                d.Category = Category.Games; d.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.game_s_folder_in_the_system"); d.GameKey = key; d.Role = "folder";
                g.Entries.Sort((a, c) => string.CompareOrdinal(a.InnerPath, c.InnerPath));
                g.BoxArt = g.Entries.FirstOrDefault(e => e.Role == "box-art") ?? g.Entries.FirstOrDefault(e => e.Category == Category.Artwork);
            }
        }

        // ------------------------------------------------------------------ the CCS HOME package
        /// <summary>CCS/Console-HOME.ccs: every file in it under it, with the checksum its own list records; the startup picture and HOME
        /// design that collection.json carries as files of their own</summary>
        void OpenPackage(BrowseEntry x, ZipReader z, List<BrowseEntry> all, Dictionary<string, GameGroup> games)
        {
            if (x.Unreadable != null) { x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.it_is_damaged_so_nothing_inside"); return; }
            if (!x.HashTrusted) { x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_trusted_checksum_is_known_for"); return; }
            var ze = zip.TryGetValue(x.Member, out var zz) ? zz : null;
            if (ze == null) return;
            if (ze.Method != 0) { x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.it_is_stored_compressed_in_the"); return; }
            SafeZip pz; Dictionary<string, object> man = null; string manWhy = null; byte[] manBytes = null;
            try { pz = SafeZip.Open(z.StoredWindow(ze), PackageLimits); }
            catch (Exception ex) when (ex is ComposeException || ex is IOException) { x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.its_files_cannot_be_listed_it", "error", ex.Message); return; }
            var me = pz.Find("ccs-manifest.json");
            if (me == null) manWhy = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.it_has_no_list_of_its");
            else
            {
                try { manBytes = pz.ReadAll(me, MaxListJson); man = BigJson(Encoding.UTF8.GetString(manBytes)); }
                catch (Exception ex) when (ex is ComposeException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException) { manWhy = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.its_list_of_its_files_cannot", "message", ex.Message.TrimEnd('.')); }
                if (man != null && (man.S("format") != "classic-cart-studio-package" || man.S("schema") != "ccs-package/2")) { manWhy = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.its_list_of_its_files_is"); man = null; }
            }
            var listed = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            foreach (var r in (man?.A("files") ?? new List<object>()).OfType<Dictionary<string, object>>()) { var p = r.S("path"); if (p != null && !listed.ContainsKey(p)) listed[p] = r; }
            nested += pz.Entries.Count;
            if (nested > MaxNestedEntries) { x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.it_holds_more_files_than_this", "entries_count", pz.Entries.Count.ToString()); return; }
            x.ImageType = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.classic_cart_studio_collection_package_ccs");
            x.ImageNote = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.console_s_ccs_home_as_a", "form", (manWhy != null ? "yes" : "no"), "entries_count", pz.Entries.Count.ToString(), "man_why", (manWhy != null) ? (object)(manWhy) : null);
            var folders = new HashSet<string>(StringComparer.Ordinal);
            string FolderId(string p) => "c:" + x.Id + "|" + p + "/";
            foreach (var pe in pz.Entries.OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                var segs = pe.Name.Split('/'); string at = "";
                for (int i = 0; i < segs.Length - 1; i++)
                {
                    var next = at.Length == 0 ? segs[i] : at + "/" + segs[i];
                    if (folders.Add(next)) Add(all, new BrowseEntry { Id = FolderId(next), ParentId = at.Length == 0 ? x.Id : FolderId(at), Name = segs[i], Source = EntrySource.PackageFile, Kind = EntryKind.Folder, TypeCode = 'd', Member = x.Member, Container = x, InnerPath = next, NestedPath = x.DisplayPath + "/" + next, Category = Category.EverythingElse, CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.folder_inside", "pkg", Pkg) });
                    at = next;
                }
                var e = new BrowseEntry
                {
                    Id = "c:" + x.Id + "|" + pe.Name, ParentId = at.Length == 0 ? x.Id : FolderId(at), Name = segs[segs.Length - 1], Source = EntrySource.PackageFile, Kind = EntryKind.File, TypeCode = 'f',
                    Member = x.Member, Container = x, InnerPath = pe.Name, NestedPath = x.DisplayPath + "/" + pe.Name, Size = pe.Size, Mode = 0x1A4, Owner = "package",
                };
                if (pe.Name == "ccs-manifest.json" && manBytes != null) Bind(e, x, Sha.Of(manBytes), global::CcsBackup.L10n.Msg.T("workbench.backup_nested.worked_out_on_this_pc_from"));
                else if (listed.TryGetValue(pe.Name, out var r) && Hex64Re.IsMatch(r.S("sha256") ?? "") && r.L("size", -1) == pe.Size)
                { e.Sha256 = r.S("sha256"); e.HashOrigin = HashOrigin.PackageList; e.HashText = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.recorded_in_the_package_s_own"); }
                else { e.HashOrigin = HashOrigin.None; e.HashText = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.package_s_own_list_of_its", "man", (man != null ? "yes" : "no")); }
                PackageCategory(e, listed.TryGetValue(pe.Name, out var row) ? row : null, games);
                Add(all, e);
                if (pe.Name == "collection.json") Embedded(e, x, pz, pe, all);
            }
        }

        static Dictionary<string, object> BigJson(string text) => text.Length <= Json.MaxText ? Json.Parse(text)
            : new JavaScriptSerializer { MaxJsonLength = (int)MaxListJson * 2, RecursionLimit = 32 }.DeserializeObject(text) as Dictionary<string, object> ?? throw new FormatException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.not_a_json_object"));

        /// <summary>a derived checksum: worked out on this PC through the verified holder, and bound to it</summary>
        static void Bind(BrowseEntry e, BrowseEntry holder, string sha, string text)
        {
            e.Sha256 = sha; e.HashOrigin = HashOrigin.Derived; e.BoundTo = holder.DisplayPath; e.BoundToSha256 = holder.Sha256; e.HashText = text;
        }

        /// <summary>a file of the package, by the package format's own paths (tools/companion/CCS-FORMAT.md); its game, by the identity its
        /// list records (a game file's content SHA-256; a save folder's name)</summary>
        static void PackageCategory(BrowseEntry e, Dictionary<string, object> row, Dictionary<string, GameGroup> games)
        {
            var n = e.InnerPath; var parts = n.Split('/');
            void Game(string sha, string title, string rel)
            {
                if (!Hex64Re.IsMatch(sha ?? "")) return;
                var key = "ccs:" + sha;
                if (!games.TryGetValue(key, out var g))
                    games[key] = g = new GameGroup { Key = key, ContentSha256 = sha, Title = title ?? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.unknown_game", "sha", sha.Substring(0, 16)), TitleKnown = title != null, TitleSource = title != null ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.package_s_own_list", "display_path", e.Container.DisplayPath) : global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_name_is_recorded_for_it"), Kind = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.classic_cart_studio_game_in", "name", e.Container.Name) };
                e.GameKey = key; e.Role = "package-copy"; e.GameRelative = rel; g.Entries.Add(e);
            }
            if (n == "ccs-manifest.json") { e.Category = Category.EverythingElse; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.package_s_own_list_of_its_files"); }
            else if (n == "collection.json") { e.Category = Category.Settings; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.collection_its_games_in_order_their"); }
            else if (n == "studio.json") { e.Category = Category.Settings; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.full_studio_backup_s_lists_and"); }
            else if (n == "README.txt") { e.Category = Category.EverythingElse; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.package_s_description"); }
            else if (parts.Length == 2 && parts[0] == "roms")
            {
                e.Category = Category.Games; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.game_file_the_package_carries_its");
                var t = row?.S("title")?.Trim(); Game(row?.S("content_sha256"), string.IsNullOrEmpty(t) ? null : t.Length > 200 ? t.Substring(0, 200) : t, parts[1]);
            }
            else if (parts.Length == 2 && parts[0] == "art") { e.Category = Category.Artwork; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.artwork_the_collection_carries"); }
            else if (parts.Length == 3 && parts[0] == "progress" && Hex64Re.IsMatch(parts[1]))
            {
                var f = parts[2]; Match mm;
                if (f == "cart.sav" || f.StartsWith("cart-set-aside-", StringComparison.Ordinal) && f.EndsWith(".sav", StringComparison.Ordinal)) { e.Category = Category.Saves; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.battery_save_the_package_carries"); }
                else if ((mm = SlotRe.Match(f)).Success) { e.Category = Category.SuspendPoints; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.suspend_point_save_slot_the_package", "groups", mm.Groups[1].Value); e.SuspendSet = int.Parse(mm.Groups[1].Value); }
                else if (f == "continue.ccsstate") { e.Category = Category.SuspendPoints; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.older_version_s_automatic_continuation_the"); e.SuspendSet = 0; }
                else if (f == "last-used.json" || f == "slot-names.json" || f == "game.json") { e.Category = Category.Settings; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.details_of_the_game_s_saves"); }
                else { e.Category = Category.EverythingElse; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.in_a_game_s_saves_inside"); }
                Game(parts[1], null, f);
            }
            else if (parts[0] == "custom") { var low = n.ToLowerInvariant(); e.Category = low.EndsWith(".png") || low.EndsWith(".jpg") || low.EndsWith(".jpeg") ? Category.Artwork : Category.EverythingElse; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.custom_artwork_or_text_the_package"); }
            else { e.Category = Category.EverythingElse; e.CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.not_one_of_the_files_a"); }
        }

        /// <summary>the startup picture and the HOME design collection.json carries (Base64 inside it), each a file of its own under it</summary>
        void Embedded(BrowseEntry coll, BrowseEntry x, SafeZip pz, ZipEntryInfo ce, List<BrowseEntry> all)
        {
            Dictionary<string, object> home;
            try { home = BigJson(Encoding.UTF8.GetString(pz.ReadAll(ce, MaxListJson))).O("ccs_collection")?.O("home"); }
            catch (Exception ex) when (ex is ComposeException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException) { return; }
            string Carried = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.inside_collection_json");
            void One(string kind, Dictionary<string, object> o, string name, Category cat, string why)
            {
                if (o == null) return;
                byte[] b; try { b = Convert.FromBase64String(o.S("data") ?? ""); } catch (FormatException) { b = null; }
                if (b == null || b.Length == 0) return;
                if (!byId.ContainsKey(coll.Id + "#"))
                    Add(all, new BrowseEntry { Id = coll.Id + "#", ParentId = x.Id, Name = Carried, Source = EntrySource.PackageFile, Kind = EntryKind.Folder, TypeCode = 'd', Member = x.Member, Container = x, InnerPath = Carried, NestedPath = x.DisplayPath + "/" + Carried, Category = Category.Settings, CategoryReason = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.what_collection_json_carries_inside_it") });
                var e = new BrowseEntry
                {
                    Id = coll.Id + "#" + kind, ParentId = coll.Id + "#", Name = name, Source = EntrySource.PackageFile, Kind = EntryKind.File, TypeCode = 'f', Member = x.Member, Container = x, InnerPath = Carried + "/" + name, Embedded = kind,
                    NestedPath = x.DisplayPath + "/" + Carried + "/" + name, Size = b.Length, Mode = 0x1A4, Owner = "package", Category = cat, CategoryReason = why,
                };
                var sha = o.S("sha256");
                if (Hex64Re.IsMatch(sha ?? "")) { e.Sha256 = sha; e.HashOrigin = HashOrigin.PackageList; e.HashText = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.recorded_in_the_collection_collection_json"); }
                else { e.HashOrigin = HashOrigin.None; e.HashText = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.collection_does_not_record_its_checksum"); }
                Add(all, e);
            }
            var sc = home?.O("startup_custom");
            One("startup", sc, "startup picture.jpg", Category.Artwork, global::CcsBackup.L10n.Msg.T("workbench.backup_nested.collection_s_own_startup_picture_carried"));
            var d = home?.O("design"); var dn = (d?.S("name") ?? "").Trim();
            One("design", d, (dn.Length == 0 ? "HOME design" : SafeNames.Component(dn, 60)) + ".ccshome", Category.Settings, global::CcsBackup.L10n.Msg.T("workbench.backup_nested.collection_s_home_design_ccshome_carried"));
        }

        // ------------------------------------------------------------------ reading what is inside
        /// <summary>the exact bytes of a holder (a storage part, or a file on the data storage) as a seekable stream over the backup file</summary>
        Stream HolderStream(Stream f, BrowseEntry holder)
        {
            if (holder.Source == EntrySource.Member) { var z = Zip(f); var ze = z.Find(holder.Member) ?? throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_nested.part_is_not_in_the_backup")); return DecryptedView(holder, z.StoredWindow(ze)); }
            if (holder.Source == EntrySource.DataFile)
            {
                var dz = zip[DataMember]; var fs = new Ext4Reader(new SubStream(f, dz.DataOffset, dz.Size)); var st = fs.OpenFile(holder.Inode);
                if (st.Length != holder.Size) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_nested.system_image_s_size_in_the"));
                return st;
            }
            throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_nested.it_is_not_held_in_a"));
        }

        /// <summary>streams the bytes of an entry inside a system image or the package (CopyTo)</summary>
        void CopyNested(BrowseEntry e, Stream sink, Func<bool> cancelled)
        {
            try
            {
                using (var f = Read())
                {
                    if (e.Source == EntrySource.StartupPart || e.Source == EntrySource.RamdiskFile) { CopyStartup(e, f, sink, cancelled); return; }
                    if (e.Source == EntrySource.ImageFile)
                    {
                        var sq = new SquashFsReader(HolderStream(f, e.Container));
                        sq.ReadFile(e.InnerRef, sink, e.Size, cancelled);
                        return;
                    }
                    var pz = SafeZip.Open(HolderStream(f, e.Container), PackageLimits);
                    var pe = pz.Find(e.Embedded != null ? "collection.json" : e.InnerPath) ?? throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_nested.it_is_not_in_the_package"));
                    if (e.Embedded == null) { using (var s = pz.OpenMember(pe)) Streams.Copy(s, sink, -1, cancelled); return; }
                    var home = BigJson(Encoding.UTF8.GetString(pz.ReadAll(pe, MaxListJson))).O("ccs_collection")?.O("home");
                    var o = e.Embedded == "startup" ? home?.O("startup_custom") : home?.O("design");
                    var b = Convert.FromBase64String(o?.S("data") ?? "");
                    if (b.Length != e.Size) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_reads_back_with_a_different"));
                    sink.Write(b, 0, b.Length);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException || ex is Ext4Exception || ex is ComposeException || ex is FormatException || ex is ZipFormatException)
            { throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_nested.it_could_not_be_read_from", "form", (e.Source == EntrySource.ImageFile ? "yes" : "no" + "_" + (e.Source == EntrySource.PackageFile ? "yes" : "no")), "message", ex.Message.TrimEnd('.'))); }
        }

        /// <summary>the checksum of an entry inside a system image or the package that its holder keeps none for: worked out now by reading it
        /// through the holder, only when the holder's own checksum is trusted (worked out first when it is not yet), and bound to it</summary>
        string NestedHash(BrowseEntry e, Func<bool> cancelled, Action<long> progress)
        {
            var holder = e.Container;
            if (holder == null || holder.Unreadable != null) return null;
            var hsha = holder.HashTrusted ? holder.Sha256 : ExpectedHash(holder, cancelled);
            if (hsha == null) return null;
            var h = new HashingSink(null, progress, cancelled);
            CopyTo(e, h, cancelled); h.Finish();
            if (h.Count != e.Size) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.backup_nested.file_read_back_with_a_different"));
            bool dec = systemKeys.TryGetValue(holder.Id, out var key);
            var what = e.Source == EntrySource.ImageFile ? (dec ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.system_part", "display_path", holder.DisplayPath) : global::CcsBackup.L10n.Msg.T("workbench.backup_nested.system_image_2", "display_path", holder.DisplayPath))
                : e.Source == EntrySource.PackageFile ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.package", "display_path", holder.DisplayPath) : e.Source == EntrySource.StartupPart ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.startup_image", "display_path", holder.DisplayPath) : global::CcsBackup.L10n.Msg.T("workbench.backup_nested.ramdisk", "display_path", holder.DisplayPath);
            var from = holder.HashOrigin == HashOrigin.Inventory ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.recorded_in_the_backup_s_file") : holder.HashOrigin == HashOrigin.Manifest ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.recorded_in_the_backup_s_own")
                : holder.Source == EntrySource.StartupPart ? global::CcsBackup.L10n.Msg.T("workbench.backup_nested.worked_out_from_its_startup_image") : global::CcsBackup.L10n.Msg.T("workbench.backup_nested.worked_out_from_the_backup_s");
            var text = global::CcsBackup.L10n.Msg.T("workbench.backup_nested.worked_out_on_this_pc_from_its_sha", "form", (dec ? "yes" : "no") + "_" + (dec ? "yes" : "no"), "what", what, "hsha", hsha.Substring(0, 16), "from", from, "member", (dec) ? (object)(key.from.Member) : null, "sha256", (dec) ? (object)(key.from.Sha256.Substring(0, 16)) : null);
            lock (gate)
                foreach (var x in ((e.Source == EntrySource.ImageFile || e.Source == EntrySource.RamdiskFile) && byNestedInode.TryGetValue(holder.Id + "|" + e.Inode, out var same) && same.Contains(e) ? same : new List<BrowseEntry> { e }).Where(x => !x.HashTrusted && x.Unreadable == null))
                { x.Sha256 = h.Sha256; x.HashOrigin = HashOrigin.Derived; x.BoundTo = holder.DisplayPath; x.BoundToSha256 = hsha; x.HashText = text; if (dec) { x.KeyFrom = key.from.Member; x.KeyFromSha256 = key.from.Sha256; } }
            return h.Sha256;
        }
    }
}
