// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The private built restore package (schema ccs-private-restore/1): one self-contained standard ZIP that Console
// Composer builds for ONE destination console. It holds the owner's own files (payload/<role>/<sha256><ext>, each stored), a README
// that says it is private, and ccs-private-restore.json (last) binding every payload member by role, size, SHA-256 and provenance (which
// backup and member, or which file or public build it came from), the destination console, the exact target plan and the shared plan it
// was built from, if any. It is labeled PRIVATE in its manifest, its README and its file name; ShareGuard refuses it on every share path,
// and no shared plan or design can carry it or its payload. It is not a console backup and never replaces one.
//
// Roles are decided by content, never by a name or an extension (PrivateRoles.Check): a SquashFS root by its superblock, an encrypted
// system partition by being whole partition-sized ciphertext that is neither SquashFS nor ext4, an ext4 file system by its superblock and
// root folder (Ext4Reader), a kernel by its Android boot image header and declared size, boot0/boot1 by their eGON/uboot headers and
// checksums (BootImage.Check), an NES game by its iNES/NES 2.0 header and exact size, a battery save by its size (and not being a game,
// an archive or a save state), a mod by its gzip + tar (ustar) structure, file system metadata by its own JSON schema, a nested .ccs by
// being a Classic Cart Studio collection package. Ordinary composed restores never write boot0, boot1, the storage table or the
// console's identity: boot stages here are evidence ("reference") or the destination console's own repair material, which must come
// from a backup of that same console ("same-console-repair", routed through Rescue, never through an ordinary composed write).
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Ext4;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsBackup.Compose
{
    public static class PrivateRoles
    {
        public sealed class Role { public string Id, Dir, Ext, Text, Place; public long Max; }
        static Role R(string id, string dir, string ext, long max, string text, string place) => new Role { Id = id, Dir = dir, Ext = ext, Max = max, Text = text, Place = place };
        const string Env = @"environment:[a-z][a-z0-9-]{0,15}/";
        public static readonly Dictionary<string, Role> All = new[]
        {
            R("root-squashfs", "system", ".hsqs", 536870912, global::CcsBackup.L10n.Msg.T("workbench.private_package.system_root_file_system_squashfs"), "^" + Env + "root$"),
            R("encrypted-partition", "partitions", ".img", 536870912, global::CcsBackup.L10n.Msg.T("workbench.private_package.encrypted_system_partition"), "^partition:system$"),
            R("filesystem-image", "filesystems", ".img", 536870912, global::CcsBackup.L10n.Msg.T("workbench.private_package.data_file_system_image_ext4"), "^partition:(data|private|udisk)$"),
            R("kernel", "kernels", ".img", 32L * 1024 * 1024, global::CcsBackup.L10n.Msg.T("workbench.private_package.kernel_boot_image"), "^(kernel:(active|spare)|" + Env + "kernel)$"),
            R("boot0", "boot", ".boot0", BootImage.Boot0Max, global::CcsBackup.L10n.Msg.T("workbench.private_package.first_boot_stage_boot0"), "^(reference|same-console-repair)$"),
            R("boot1", "boot", ".boot1", BootImage.Boot1Max, global::CcsBackup.L10n.Msg.T("workbench.private_package.second_boot_stage_boot1_u_boot"), "^(reference|same-console-repair)$"),
            R("game-nes", "games", ".nes", 64000000, global::CcsBackup.L10n.Msg.T("workbench.private_package.nes_game_file"), "^" + Env + "games$"),
            R("save-battery", "saves", ".sav", 131072, global::CcsBackup.L10n.Msg.T("workbench.private_package.battery_save"), "^" + Env + "saves$"),
            R("mod-overlay", "mods", ".hmod", 512000000, global::CcsBackup.L10n.Msg.T("workbench.private_package.mod_package"), "^" + Env + "mods$"),
            R("fs-metadata", "metadata", ".json", 16000000, global::CcsBackup.L10n.Msg.T("workbench.private_package.file_system_metadata"), "^" + Env + "metadata$"),
            R("ccs-collection", "collections", ".ccs", 2000000000, global::CcsBackup.L10n.Msg.T("workbench.private_package.classic_cart_studio_collection_package"), "^" + Env + "collection$"),
            // Console Composer's own files: the exact path on the console's data storage it goes to (only what Composer may write)
            R("data-file", "files", ".bin", Engine.FilesEngine.MaxFileBytes, global::CcsBackup.L10n.Msg.T("workbench.private_package.file_for_the_console_s_data"), "^data:(clover/profiles|hakchi/games|ccs)/[^\\:*?\"<>|\u0000-\u001f]{1,240}$"),
        }.ToDictionary(r => r.Id);

        public static string MemberName(string role, string sha) => "payload/" + All[role].Dir + "/" + sha + All[role].Ext;

        static uint U32(byte[] b, int o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);
        static ushort U16(byte[] b, int o) => (ushort)(b[o] | b[o + 1] << 8);
        static ulong U64(byte[] b, int o) => U32(b, o) | (ulong)U32(b, o + 4) << 32;
        static byte[] Head(Stream s, long at, int n)
        {
            if (at < 0 || at + n > s.Length) return null;
            var b = new byte[n]; s.Position = at; int got = 0;
            while (got < n) { int r = s.Read(b, got, n - got); if (r <= 0) return null; got += r; }
            return b;
        }

        /// <summary>null when the content really is that role; otherwise why not, in plain words</summary>
        public static global::CcsBackup.L10n.Why Check(string role, Stream s)
        {
            if (!All.TryGetValue(role ?? "", out var r)) return new global::CcsBackup.L10n.Why("workbench.private_package.is_of_an_unknown_kind", "role", role);
            if (s.Length > r.Max) return new global::CcsBackup.L10n.Why("workbench.private_package.is_larger_than_can_be", "text", r.Text, "size", Units.Size(r.Max));
            if (s.Length == 0) return new global::CcsBackup.L10n.Why("workbench.private_package.is_empty");
            try
            {
                switch (role)
                {
                    case "root-squashfs": return SquashFs(s);
                    case "encrypted-partition": return Encrypted(s);
                    case "filesystem-image": return Ext4Fs(s);
                    case "kernel": return Kernel(s);
                    case "boot0": case "boot1": { var b = Head(s, 0, (int)s.Length); var why = BootImage.Check(b, role == "boot0"); return why == null ? null : new global::CcsBackup.L10n.Why("workbench.private_package.is_not_a_valid_boot_image", "image", role == "boot0" ? "boot0" : "boot1", "why", why); }
                    case "game-nes": return Nes(s);
                    case "save-battery": return Save(s);
                    case "mod-overlay": return Hmod(s);
                    case "fs-metadata": return FsMeta(s);
                    case "ccs-collection": return Ccs(s);
                    case "data-file": return null;   // any content; its place is checked (a game file target is checked as one when applied)
                }
            }
            catch (IOException ex) { return new global::CcsBackup.L10n.Why("workbench.private_package.could_not_be_read", "error", ex.Message); }
            catch (InvalidDataException) { return new global::CcsBackup.L10n.Why("workbench.private_package.is_damaged_it_cannot_be_decompressed"); }
            return new global::CcsBackup.L10n.Why("workbench.private_package.is_of_an_unknown_kind_2");
        }

        static global::CcsBackup.L10n.Why SquashFs(Stream s)
        {
            var b = Head(s, 0, 96); if (b == null) return new global::CcsBackup.L10n.Why("workbench.private_package.is_too_short_to_be_a");
            if (Encoding.ASCII.GetString(b, 0, 4) != "hsqs") return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_a_squashfs_file_system");
            if (U16(b, 28) != 4 || U16(b, 30) != 0) return new global::CcsBackup.L10n.Why("workbench.private_package.is_a_squashfs_version_this_program", "u16", (U16(b, 28)).ToString(), "u16_2", (U16(b, 30)).ToString());
            uint bs = U32(b, 12); int log = U16(b, 22);
            if (log < 12 || log > 20 || bs != 1u << log) return new global::CcsBackup.L10n.Why("workbench.private_package.has_a_damaged_squashfs_superblock_block");
            if (U16(b, 20) < 1 || U16(b, 20) > 6) return new global::CcsBackup.L10n.Why("workbench.private_package.has_a_damaged_squashfs_superblock_compression");
            if (U32(b, 4) == 0 || U16(b, 26) == 0) return new global::CcsBackup.L10n.Why("workbench.private_package.has_a_damaged_squashfs_superblock_no");
            ulong used = U64(b, 40), none = ulong.MaxValue;
            if (used < 96 || used > (ulong)s.Length) return new global::CcsBackup.L10n.Why("workbench.private_package.is_shorter_than_its_squashfs_superblock", "used", used.ToString());
            ulong ino = U64(b, 64), dir = U64(b, 72), ids = U64(b, 48);
            if (ino < 96 || dir <= ino || dir >= used || ids >= used || ids <= dir) return new global::CcsBackup.L10n.Why("workbench.private_package.has_a_damaged_squashfs_superblock_table");
            foreach (var t in new[] { U64(b, 56), U64(b, 80), U64(b, 88) }) if (t != none && t >= used) return new global::CcsBackup.L10n.Why("workbench.private_package.has_a_damaged_squashfs_superblock_table");
            return null;
        }

        /// <summary>plain dm-crypt has no header: what can be checked without the console's key is that the image is partition-sized,
        /// is not a readable file system, and that its first 65,536 bytes are ciphertext-like (byte frequencies close to uniform)</summary>
        static global::CcsBackup.L10n.Why Encrypted(Stream s)
        {
            if (s.Length < 1024 * 1024 || s.Length % 4096 != 0) return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_the_size_of_a");
            var b = Head(s, 0, 65536);
            if (Encoding.ASCII.GetString(b, 0, 4) == "hsqs") return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_encrypted_it_is_a");
            if (U16(b, 1080) == 0xEF53) return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_encrypted_it_is_an");
            var c = new int[256]; foreach (var x in b) c[x]++;
            double chi = c.Sum(k => (k - 256.0) * (k - 256.0) / 256.0);
            return chi > 400 ? new global::CcsBackup.L10n.Why("workbench.private_package.does_not_look_encrypted_its_first") : null;
        }

        static global::CcsBackup.L10n.Why Ext4Fs(Stream s)
        {
            try
            {
                var r = new Ext4Reader(s); var root = r.Inode(2);
                return (U16(root, 0) & 0xF000) != 0x4000 ? new global::CcsBackup.L10n.Why("workbench.private_package.is_an_ext4_file_system_without") : null;
            }
            catch (Ext4Exception ex) { return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_a_usable_ext4_file", "error", ex.Message); }
        }

        static global::CcsBackup.L10n.Why Kernel(Stream s)
        {
            var b = Head(s, 0, 2048); if (b == null) return new global::CcsBackup.L10n.Why("workbench.private_package.is_too_short_to_be_a_kernel_boot");
            if (Encoding.ASCII.GetString(b, 0, 8) != "ANDROID!") return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_a_kernel_boot_image");
            uint page = U32(b, 36);
            if (U32(b, 8) == 0) return new global::CcsBackup.L10n.Why("workbench.private_package.is_a_boot_image_without_a");
            if (page < 2048 || page > 16384 || (page & (page - 1)) != 0) return new global::CcsBackup.L10n.Why("workbench.private_package.has_a_damaged_boot_image_header");
            long size = Verifier.BootImageSize(b);
            if (size < 0 || size > s.Length) return new global::CcsBackup.L10n.Why("workbench.private_package.is_shorter_than_its_boot_image");
            return null;
        }

        static global::CcsBackup.L10n.Why Nes(Stream s)
        {
            var h = Head(s, 0, 16); if (h == null) return new global::CcsBackup.L10n.Why("workbench.private_package.is_too_short_to_be_an");
            if (!(h[0] == 'N' && h[1] == 'E' && h[2] == 'S' && h[3] == 0x1A)) return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_an_nes_game_file");
            bool nes2 = (h[7] & 0x0C) == 0x08;
            long Size(int lsb, int msb, long unit) => !nes2 ? lsb * unit : msb == 0x0F ? (1L << (lsb >> 2)) * ((lsb & 3) * 2 + 1) : ((long)msb << 8 | (uint)lsb) * unit;
            long prg = Size(h[4], h[9] & 0x0F, 16384), chr = Size(h[5], h[9] >> 4, 8192), trainer = (h[6] & 4) != 0 ? 512 : 0, expect = 16 + trainer + prg + chr;
            if (prg == 0) return new global::CcsBackup.L10n.Why("workbench.private_package.declares_no_program_data");
            bool pc10 = (h[7] & 2) != 0 && (s.Length == expect + 8192 || s.Length == expect + 8192 + 16 || s.Length == expect + 8192 + 32);
            return s.Length == expect || pc10 ? null : new global::CcsBackup.L10n.Why("workbench.private_package.is_not_the_size_its_header", "expect", expect, "count", s.Length);
        }

        static global::CcsBackup.L10n.Why Save(Stream s)
        {
            long n = s.Length;
            if (n < 1024 || n > 131072 || (n & (n - 1)) != 0) return new global::CcsBackup.L10n.Why("workbench.private_package.is_bytes_a_battery_save_is", "bytes", n);
            var h = Head(s, 0, 4);
            if (h[0] == 'N' && h[1] == 'E' && h[2] == 'S' && h[3] == 0x1A) return new global::CcsBackup.L10n.Why("workbench.private_package.is_a_game_file_not_a");
            if (Encoding.ASCII.GetString(h) == "FCSX") return new global::CcsBackup.L10n.Why("workbench.private_package.is_a_suspend_point_a_save");
            if (h[0] == 0x1F && h[1] == 0x8B) return new global::CcsBackup.L10n.Why("workbench.private_package.is_compressed_data_a_save_state");
            if (h[0] == 'P' && h[1] == 'K' && h[2] == 3 && h[3] == 4) return new global::CcsBackup.L10n.Why("workbench.private_package.is_an_archive_not_a_battery");
            return null;
        }

        static global::CcsBackup.L10n.Why Hmod(Stream s)
        {
            var h = Head(s, 0, 3); byte[] tar;
            if (h[0] == 0x1F && h[1] == 0x8B && h[2] == 8)
            {
                s.Position = 0; tar = new byte[512]; int got = 0;
                using (var gz = new GZipStream(new SubStream(s, 0, s.Length), CompressionMode.Decompress))
                    while (got < 512) { int r = gz.Read(tar, got, 512 - got); if (r <= 0) return new global::CcsBackup.L10n.Why("workbench.private_package.is_a_gzip_file_too_short"); got += r; }
            }
            else tar = Head(s, 0, 512);
            if (tar == null || Encoding.ASCII.GetString(tar, 257, 5) != "ustar") return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_a_mod_package_a");
            if (tar[0] == 0) return new global::CcsBackup.L10n.Why("workbench.private_package.is_a_mod_package_without_files");
            long sum = 0; for (int i = 0; i < 512; i++) sum += i >= 148 && i < 156 ? 32 : tar[i];
            var oct = Encoding.ASCII.GetString(tar, 148, 8).Trim('\0', ' ');
            long want; try { want = Convert.ToInt64(oct, 8); } catch (Exception) { return new global::CcsBackup.L10n.Why("workbench.private_package.is_a_mod_package_with_a"); }
            return want == sum ? null : new global::CcsBackup.L10n.Why("workbench.private_package.is_a_mod_package_with_a_damaged_first");
        }

        static global::CcsBackup.L10n.Why FsMeta(Stream s)
        {
            var b = Head(s, 0, (int)s.Length);
            JObj d;
            try { d = StrictJson.ParseObject(b, new JsonLimits { MaxBytes = 16000000, MaxDepth = 8, MaxValues = 2000000, MaxString = 4096 }, "metadata"); }
            catch (ComposeException ex) { return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_file_system_metadata", "error", ex.Message); }
            if (d["schema"] as string != "ccs-fs-metadata/1") return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_file_system_metadata_schema");
            var es = Doc.Arr(d["entries"]); if (es == null || es.Count > 200000) return new global::CcsBackup.L10n.Why("workbench.private_package.has_no_entry_list_or_more");
            foreach (var x in es)
            {
                var e = x as JObj; if (e == null) return new global::CcsBackup.L10n.Why("workbench.private_package.has_an_entry_that_is_not");
                var p = e["path"] as string; if (p == null || SafeZip.NameProblem(p).code != null) return new global::CcsBackup.L10n.Why("workbench.private_package.has_an_entry_with_a_path");
                var t = e["type"] as string; if (t != "f" && t != "d" && t != "l") return new global::CcsBackup.L10n.Why("workbench.private_package.has_an_entry_of_an_unknown");
                foreach (var (k, max) in new[] { ("mode", 4095L), ("uid", 65535L), ("gid", 65535L), ("size", long.MaxValue) }) if (!(e[k] is long v) || v < 0 || v > max) return new global::CcsBackup.L10n.Why("workbench.private_package.has_an_entry_with_a_damaged", "damaged", k);
                if (e.Has("sha256") && !Sha.Is(e["sha256"] as string)) return new global::CcsBackup.L10n.Why("workbench.private_package.has_an_entry_with_a_damaged_fingerprint");
                if (t == "l" && !(e["target"] is string)) return new global::CcsBackup.L10n.Why("workbench.private_package.has_a_link_without_a_target");
            }
            return null;
        }

        static global::CcsBackup.L10n.Why Ccs(Stream s)
        {
            var lim = new ZipLimits { What = global::CcsBackup.L10n.Msg.T("workbench.private_package.collection_package"), MaxMembers = 50000, MaxArchiveBytes = 2000000000, MaxTotalBytes = 8000000000, MaxRatio = 400, MaxMemberBytes = n => 2000000000 };
            try
            {
                using (var z = SafeZip.Open(new SubStream(s, 0, s.Length), lim))
                {
                    var m = z.Find("ccs-manifest.json"); if (m == null) return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_a_classic_cart_studio");
                    var d = StrictJson.ParseObject(z.ReadAll(m, 64000000), new JsonLimits { MaxBytes = 64000000, MaxDepth = 16, MaxValues = 4000000, MaxString = 1000000 }, "collection_manifest");
                    if (d["format"] as string != "classic-cart-studio-package" || d["schema"] as string != "ccs-package/2" || !(d["kind"] as string == "collection" || d["kind"] as string == "studio") || Doc.Arr(d["files"]) == null)
                        return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_a_classic_cart_studio_collection_package");
                    return null;
                }
            }
            catch (ComposeException ex) { return new global::CcsBackup.L10n.Why("workbench.private_package.is_not_a_usable_collection_package", "error", ex.Message); }
        }
    }

    public sealed class PrivateMemberSource
    {
        public string Role, Place, Path; public byte[] Bytes; public JObj Provenance;
        internal Stream Open() => Bytes != null ? (Stream)new MemoryStream(Bytes, false) : new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
    }

    public sealed class PrivatePackageSpec
    {
        public string DestinationHwid, InstallPolicy, StartingPoint, ToolName = "Classic Cart Studio", ToolVersion = "";
        public List<(string id, string kind)> Environments = new List<(string, string)>();
        public JObj CompositionRef;   // {id, revision, sha256} of the shared plan it was built from, or null
        public List<PrivateMemberSource> Members = new List<PrivateMemberSource>();
    }

    public sealed class PrivatePackageInfo
    {
        public sealed class Member { public string Name, Role, Sha256; public long Size; public JObj Provenance; public List<string> Places = new List<string>(); }
        public JObj Manifest; public string PackageId, DestinationHwid, DestinationTag, Label; public List<Member> Members = new List<Member>();
    }

    public static class PrivatePackage
    {
        public const string Format = "classic-cart-studio-private-restore", Schema = "ccs-private-restore/1", ManifestName = "ccs-private-restore.json", ReadmeName = "README-PRIVATE.txt";
        public static string Label => global::CcsBackup.L10n.Msg.T("workbench.private_package.label");
        public static string TypeName => global::CcsBackup.L10n.Msg.T("workbench.private_package.type_name");
        public const long MaxArchiveBytes = 4000000000L, MaxManifestBytes = 16000000;
        static readonly Regex Payload = new Regex(@"^payload/(system|partitions|filesystems|kernels|boot|games|saves|mods|metadata|collections|files)/[0-9a-f]{64}\.(hsqs|img|boot0|boot1|nes|sav|hmod|json|ccs|bin)$", RegexOptions.CultureInvariant);
        static readonly Regex Hwid = new Regex("^[0-9a-f]{8}( [0-9a-f]{8}){3}$", RegexOptions.CultureInvariant);

        public static string FileStem(DateTime local, string consoleTag) => "PRIVATE NES Classic Restore Package " + local.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + " (console " + consoleTag + ")";

        public static string Readme =>
            (global::CcsBackup.L10n.Msg.T("workbench.private_package.readme_p1") + "\n\n" + global::CcsBackup.L10n.Msg.T("workbench.private_package.readme_p2") + "\n\n" + global::CcsBackup.L10n.Msg.T("workbench.private_package.readme_p3") + "\n").Replace("\n", "\r\n");

        static ComposeException Refuse(string code, string why) => new ComposeException(code, global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused", "why", why));

        static ZipLimits Limits => new ZipLimits
        {
            What = global::CcsBackup.L10n.Msg.T("workbench.private_package.private_restore_package"), MaxMembers = 4096, MaxArchiveBytes = MaxArchiveBytes, MaxTotalBytes = MaxArchiveBytes, MaxRatio = 100,
            Allowed = n => n == ManifestName || n == ReadmeName || Payload.IsMatch(n),
            MaxMemberBytes = n => n == ManifestName ? MaxManifestBytes : n == ReadmeName ? 64000 : PrivateRoles.All.Values.Where(r => n.StartsWith("payload/" + r.Dir + "/") && n.EndsWith(r.Ext)).Select(r => r.Max).DefaultIfEmpty(0).Max(),
            MustBeStored = n => n.StartsWith("payload/"),
        };

        /// <summary>builds the package: every source is checked for its role and hashed first, written once (the hash written must equal
        /// the hash checked: a file that changes meanwhile stops the build), the finished file is opened and verified in full, and only
        /// then moved into place. Nothing is ever overwritten.</summary>
        public static PrivatePackageInfo Write(string outPath, PrivatePackageSpec spec)
        {
            var ext = Path.GetExtension(outPath).ToLowerInvariant();
            if (ext == DesignProfile.Extension || ext == Composition.Extension) throw new ComposeException("private.extension", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_a_private", "ext", ext));
            if (File.Exists(outPath)) throw new ComposeException("private.exists", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_a_file"));
            if (!Hwid.IsMatch(spec.DestinationHwid ?? "")) throw new ComposeException("private.destination", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_the_destination"));
            var checkedMembers = new List<(PrivateMemberSource src, string sha, long size)>();
            foreach (var m in spec.Members)
            {
                if (!PrivateRoles.All.ContainsKey(m.Role ?? "")) throw new ComposeException("private.role", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_a_member", "role", m.Role));
                using (var s = m.Open())
                {
                    var why = PrivateRoles.Check(m.Role, s);
                    if (why != null) throw new ComposeException("private.role", m.Path != null ? why.In("given_file", "file", System.IO.Path.GetFileName(m.Path), "role", PrivateRoles.All[m.Role].Text) : why.In("given_member", "role", PrivateRoles.All[m.Role].Text));
                    s.Position = 0; checkedMembers.Add((m, Sha.Of(s), s.Length));
                }
            }
            var manifest = new JObj
            {
                { "format", Format }, { "schema", Schema }, { "private", true }, { "label", Label }, { "package_id", NewId.Make() },
                { "created_utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) }, { "tool", new JObj { { "name", spec.ToolName }, { "version", spec.ToolVersion } } },
                { "destination", new JObj { { "hwid", spec.DestinationHwid }, { "tag", ConsoleIdentity.HwidTag(spec.DestinationHwid) } } },
            };
            if (spec.CompositionRef != null) manifest["composition"] = spec.CompositionRef;
            var members = new List<object>(); var components = new List<object>(); var written = new Dictionary<string, string>();
            foreach (var (src, sha, size) in checkedMembers)
            {
                var name = PrivateRoles.MemberName(src.Role, sha);
                components.Add(new JObj { { "role", src.Role }, { "sha256", sha }, { "place", src.Place } });
                if (written.ContainsKey(name)) continue;
                written[name] = sha;
                members.Add(new JObj { { "name", name }, { "role", src.Role }, { "size", size }, { "sha256", sha }, { "provenance", src.Provenance ?? new JObj { { "kind", "user-file" } } } });
            }
            manifest["target_plan"] = new JObj
            {
                { "install_policy", spec.InstallPolicy }, { "starting_point", spec.StartingPoint },
                { "environments", spec.Environments.Select(e => (object)new JObj { { "id", e.id }, { "kind", e.kind } }).ToList() }, { "components", components },
            };
            manifest["members"] = members;
            var tmp = outPath + ".partial";
            try
            {
                using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.ReadWrite))
                {
                    var w = new ZipWriter(f, DateTime.Now);
                    var rb = Encoding.UTF8.GetBytes(Readme); w.Add(ReadmeName, true, s => s.Write(rb, 0, rb.Length));
                    var done = new HashSet<string>();
                    foreach (var (src, sha, size) in checkedMembers)
                    {
                        var name = PrivateRoles.MemberName(src.Role, sha); if (!done.Add(name)) continue;
                        string got;
                        using (var s = src.Open()) got = w.Add(name, false, o => Streams.Copy(s, o)).sha256;
                        if (got != sha) throw new ComposeException("private.changed", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_changed_while", "path", src.Path ?? name));
                    }
                    var mb = Json.Bytes(manifest); w.Add(ManifestName, true, s => s.Write(mb, 0, mb.Length));
                    w.Finish(); f.Flush(true);
                }
                var info = Open(tmp, true);
                File.Move(tmp, outPath);
                return info;
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        /// <summary>one member's bytes, checked against its SHA-256 (for applying a package that Open has already checked)</summary>
        public static byte[] ReadMember(string path, PrivatePackageInfo.Member m)
        {
            using (var z = SafeZip.Open(path, Limits))
            {
                var e = z.Find(m.Name) ?? throw new ComposeException("private.missing", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_member_is", "name", m.Name));
                byte[] b; using (var s = z.OpenMember(e)) { var ms = new MemoryStream(); s.CopyTo(ms); b = ms.ToArray(); }
                if (Sha.Of(b) != m.Sha256) throw new ComposeException("private.hash", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_member_is_not_the", "name", m.Name));
                return b;
            }
        }

        /// <summary>opens and checks a private package: archive safety, the manifest (private label, destination, plan, members), every
        /// payload member listed and bound (and, with verifyPayload, its SHA-256, CRC-32 and real role)</summary>
        public static PrivatePackageInfo Open(string path, bool verifyPayload = true)
        {
            using (var z = SafeZip.Open(path, Limits))
            {
                var me = z.Find(ManifestName) ?? throw new ComposeException("private.manifest", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_it_has", "manifest_name", ManifestName));
                var d = StrictJson.ParseObject(z.ReadAll(me, MaxManifestBytes), new JsonLimits { MaxBytes = (int)MaxManifestBytes, MaxDepth = 16, MaxValues = 1000000, MaxString = 4096 }, "package_manifest");
                if (d["format"] as string != Format || d["schema"] as string != Schema) throw new ComposeException("private.format", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_it_is", "schema", Schema));
                if (!(d["private"] is bool pr && pr) || !(d["label"] is string lb && lb.StartsWith("PRIVATE"))) throw new ComposeException("private.label", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_it_is_not_labeled"));
                var dest = d["destination"] as JObj; var hw = dest?["hwid"] as string;
                if (hw == null || !Hwid.IsMatch(hw) || dest["tag"] as string != ConsoleIdentity.HwidTag(hw)) throw new ComposeException("private.destination", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_it_does"));
                var info = new PrivatePackageInfo { Manifest = d, PackageId = d["package_id"] as string, DestinationHwid = hw, DestinationTag = dest["tag"] as string, Label = d["label"] as string };
                if (!NewId.Is(info.PackageId)) throw new ComposeException("private.format", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_its_package"));
                var byName = new Dictionary<string, PrivatePackageInfo.Member>();
                foreach (var x in Doc.Arr(d["members"]) ?? throw new ComposeException("private.format", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_it_has_no_member")))
                {
                    var m = x as JObj ?? throw new ComposeException("private.format", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_a_member_entry_is"));
                    var mm = new PrivatePackageInfo.Member { Name = m["name"] as string, Role = m["role"] as string, Sha256 = m["sha256"] as string, Size = Doc.Int(m["size"]), Provenance = m["provenance"] as JObj };
                    if (!PrivateRoles.All.ContainsKey(mm.Role ?? "") || !Sha.Is(mm.Sha256) || mm.Name != PrivateRoles.MemberName(mm.Role, mm.Sha256)) throw new ComposeException("private.format", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_member_is_not_named", "name", Display.Line(mm.Name, 80)));
                    if (mm.Provenance == null || !(mm.Provenance["kind"] is string pk && new[] { "console-backup", "user-file", "public-build", "ccs-built" }.Contains(pk))) throw new ComposeException("private.provenance", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_member_does", "name", mm.Name));
                    if (byName.ContainsKey(mm.Name)) throw new ComposeException("private.format", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_member_is_listed_twice", "name", mm.Name));
                    var e = z.Find(mm.Name) ?? throw new ComposeException("private.missing", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_member_is_listed_but", "name", mm.Name));
                    if (e.Size != mm.Size) throw new ComposeException("private.size", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_member_is_not_the_size_the", "name", mm.Name));
                    byName[mm.Name] = mm; info.Members.Add(mm);
                }
                foreach (var e in z.Entries) if (e.Name != ManifestName && e.Name != ReadmeName && !byName.ContainsKey(e.Name)) throw new ComposeException("private.unlisted", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_member_is_not_listed", "name", e.Name));
                // the exact target plan: every component names a member of its role, in a place that role may go; every member is used
                var plan = d["target_plan"] as JObj ?? throw new ComposeException("private.plan", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_it_has_no_target"));
                if (!Composition.InstallPolicies.Contains(plan["install_policy"] as string) || !Composition.StartingPoints.Contains(plan["starting_point"] as string)) throw new ComposeException("private.plan", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_its_target"));
                var envIds = new HashSet<string>((Doc.Arr(plan["environments"]) ?? new List<object>()).OfType<JObj>().Select(e => e["id"] as string).Where(i => i != null));
                var used = new HashSet<string>();
                foreach (var x in Doc.Arr(plan["components"]) ?? throw new ComposeException("private.plan", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_its_target_plan_lists")))
                {
                    var c = x as JObj ?? throw new ComposeException("private.plan", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_a_component"));
                    string role = c["role"] as string, sha = c["sha256"] as string, place = c["place"] as string;
                    if (!PrivateRoles.All.TryGetValue(role ?? "", out var r) || !Sha.Is(sha) || !byName.TryGetValue(PrivateRoles.MemberName(role, sha), out var mm)) throw new ComposeException("private.plan", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_a_component_names_no"));
                    if (place == null || !Regex.IsMatch(place, r.Place)) throw new ComposeException("private.place", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_is_not", "place", Display.Line(place, 60), "text", r.Text));
                    if (role == "data-file" && !(Engine.FilesEngine.PathOk(place.Substring(5)) && Engine.FilesEngine.InScope("compose", place.Substring(5)))) throw new ComposeException("private.place", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_is_not_a_path", "place", Display.Line(place, 60)));
                    var em = Regex.Match(place, "^environment:([a-z][a-z0-9-]{0,15})/"); if (em.Success && !envIds.Contains(em.Groups[1].Value)) throw new ComposeException("private.place", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_a_component_names_an"));
                    if (place == "same-console-repair" && !(mm.Provenance["kind"] as string == "console-backup" && mm.Provenance["console_tag"] as string == info.DestinationTag))
                        throw new ComposeException("private.boot-transplant", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_boot_stage"));
                    mm.Places.Add(place); used.Add(mm.Name);
                }
                foreach (var mm in info.Members) if (!used.Contains(mm.Name)) throw new ComposeException("private.unexplained", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_member_is_not_used", "name", mm.Name));
                if (verifyPayload)
                    foreach (var mm in info.Members)
                    {
                        var e = z.Find(mm.Name);
                        string sha;
                        try { using (var s = z.OpenMember(e)) sha = Sha.Of(s); }
                        catch (IOException ex) { throw Refuse("private.damaged", ex.Message); }
                        if (sha != mm.Sha256) throw new ComposeException("private.hash", global::CcsBackup.L10n.Msg.T("workbench.private_package.this_private_restore_package_was_refused_member_is_not_the", "name", mm.Name));
                        using (var w = z.StoredWindow(e)) { var why = PrivateRoles.Check(mm.Role, w); if (why != null) throw new ComposeException("private.role", why.In("member", "name", mm.Name)); }
                    }
                return info;
            }
        }
    }
}
