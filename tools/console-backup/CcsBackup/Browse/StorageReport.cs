// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Backup Browser -> Storage: how the console's data storage was used when a backup was made, worked out on this PC from the opened backup
// alone (no console, nothing written to the backup). Every figure says where it comes from:
//   recorded   the data storage's own file system header as the backup holds it (total, free blocks, the reserve, the block size): what the
//              console's storage recorded at that moment, not a reading of the console now
//   measured   each file's length and the space its inode records as allocated, read from the backup's data storage image
//   estimated  a file whose allocation cannot be read (a damaged image listed from the backup's file list): its length in whole blocks
//   unknown    what cannot be worked out; a damaged or incomplete inventory gives no exact total
// Each stored file counts once: hard links (several names, one inode) are one file. The files of system images, startup images and the
// CCS HOME package inside the backup are part of the parts that hold them and are never counted a second time; the backup file's own parts
// are listed apart, because the backup's size is not the console's storage (the raw reference and the logical parts hold the same chip).
// CCS HOME's copies (/var/lib/ccs/pkg/<copy>) are listed with the one the console used (its pkg/current) and the earlier ones kept beside it,
// each with its collection name and games (its MANIFEST.json), when it was installed and the copy before it (its record install/v-<copy>.json)
// and whether an entry of Original Menu names it; and the next CCS HOME update as the setting (Settings > CCS HOME > Earlier HOME versions)
// would make it on this storage: an update the size of the copy in use, sent beside it, the earlier versions the shared retention rule keeps
// and the ones it would remove after the switch, counted by the shared accounting (StorageSpec.Account) with the backup's recorded figures.
// Pictures for the Sega Mini menu (SegaPictures.cs): the files the shared rule offers for removal, with their bytes and the space removing
// them would give back (each stored file once), and the ones of that kind that stay, each with why.
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CcsBackup.Browse
{
    public sealed class StorageReport
    {
        public sealed class Row { public string Label; public int Files; public long Bytes, Allocated; public int Estimated; }
        public sealed class HomeCopy
        {
            public string Copy; public bool InUse; public int Files; public long Bytes, Allocated; public string Collection; public long? MtimeSeconds;
            public bool Recorded; public string Installed, Previous, Named = "no"; public long? Games;   // its record (this program's), its MANIFEST.json, Original Menu's entries
        }
        public sealed class Part { public string Name, What; public long Bytes; public bool Image; }

        public string Backup, ConsoleTag, ConsoleModel, ConsoleBoard, Made, BackupFile;
        public int EarlierKeep = StorageSpec.EarlierKeep(null);     // Settings > CCS HOME > Earlier HOME versions, for the next update's figures
        public bool Partial; public readonly List<string> PartialWhy = new List<string>();
        public long? Total, Free, Reserved, Block, Available, Used;   // recorded: the data storage's header (Available: free outside the reserve; Used: total minus free)
        public int Files, ExtraNames, Folders, Links, Special, Unreadable;
        public long Bytes, Allocated, FolderAllocated; public int EstimatedFiles;
        public long? OtherUse;                                      // recorded use not in a file or folder's own allocation (inode tables, journal, the file system's records)
        public int HashRecorded, HashOther;
        public readonly List<Row> Categories = new List<Row>(), Owners = new List<Row>();
        public readonly List<BrowseEntry> Largest = new List<BrowseEntry>();
        public readonly List<HomeCopy> HomeCopies = new List<HomeCopy>();
        public string HomeCurrent;                                  // the copy pkg/current names ("none", "unreadable" or null: no pointer)
        public readonly List<Part> Parts = new List<Part>();
        public int NestedFiles; public readonly List<string> NestedIn = new List<string>();
        public SegaPictureSet Sega = new SegaPictureSet(); public JObj SegaAccount;   // the Sega Mini menu pictures row

        static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
        public const string HomeDir = "/ccs/pkg/";

        /// <summary>the report for an opened backup (read only: entries and the header the backup holds; the HOME pointer is read through
        /// its verified checksum). Nothing is written anywhere.</summary>
        public static StorageReport Build(BackupContents c, int largest = 25, int? earlierKeep = null) =>
            Compute(c.Entries, c.DataTotalBytes, c.DataFreeBytes, c.DataReservedBytes, c.DataBlockBytes, c.Salvage, c.DataProblem, e => c.ReadVerified(e, SmallMax, out _),
                    new StorageReport { Backup = c.BackupId, ConsoleTag = c.ConsoleTag, ConsoleModel = c.ConsoleModel, ConsoleBoard = c.ConsoleBoard, Made = c.CompletedUtc, BackupFile = c.Path,
                                        EarlierKeep = StorageSpec.EarlierKeep(earlierKeep.HasValue ? (object)(long)earlierKeep.Value : null) }, largest);
        /// <summary>the largest small file read for the report (a HOME pointer, a copy record, a MANIFEST.json, an entry of Original Menu)</summary>
        public const long SmallMax = 4000000;

        /// <summary>the report from a backup's entries and the data storage header it holds (readSmall: a small file's verified bytes, or null)</summary>
        internal static StorageReport Compute(IEnumerable<BrowseEntry> entries, long? total, long? free, long? reserved, long? block, bool salvage, string dataProblem,
                                              Func<BrowseEntry, byte[]> readSmall, StorageReport r, int largest = 25)
        {
            r.Total = total; r.Free = free; r.Reserved = reserved; r.Block = block;
            if (r.Free != null && r.Reserved != null) r.Available = Math.Max(0, r.Free.Value - r.Reserved.Value);
            if (r.Total != null && r.Free != null) r.Used = r.Total.Value - r.Free.Value;
            if (salvage) { r.Partial = true; r.PartialWhy.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_report.backup_is_damaged_its_data_storage")); }
            if (dataProblem != null) { r.Partial = true; r.PartialWhy.Add(dataProblem); }
            if (r.Total == null) { r.Partial = true; r.PartialWhy.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_report.data_storage_s_own_header_could")); }
            var all = entries.ToList(); var data = all.Where(e => e.Source == EntrySource.DataFile).ToList();
            if (data.Count == 0 && dataProblem == null && !salvage) { r.Partial = true; r.PartialWhy.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_report.no_files_of_the_data_storage")); }
            long bs = r.Block ?? StorageSpec.DefaultBlockBytes;   // a damaged image's header unread: the specification's block size (labeled: estimated)
            // each stored file once (a hard link's other names are counted apart, never their bytes)
            var files = new List<BrowseEntry>(); var byInode = new HashSet<uint>();
            foreach (var e in data)
            {
                switch (e.Kind)
                {
                    case EntryKind.Folder: r.Folders++; if (e.Allocated >= 0) r.FolderAllocated += e.Allocated; continue;
                    case EntryKind.Link: r.Links++; if (e.Allocated > 0) r.FolderAllocated += e.Allocated; continue;   // a long link target takes a block
                    case EntryKind.Special: r.Special++; continue;
                }
                if (e.Inode != 0 && !byInode.Add(e.Inode)) { r.ExtraNames++; continue; }
                files.Add(e);
            }
            long Alloc(BrowseEntry e) => e.Allocated >= 0 ? e.Allocated : StorageSpec.Rounded(e.Size, bs);
            foreach (var e in files)
            {
                r.Files++; r.Bytes += e.Size; r.Allocated += Alloc(e); if (e.Allocated < 0) r.EstimatedFiles++;
                if (e.Unreadable != null) r.Unreadable++;
                if (e.HashTrusted) r.HashRecorded++; else r.HashOther++;
            }
            if (r.EstimatedFiles > 0) { r.Partial = true; r.PartialWhy.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_report.file_s_could_not_be_read", "estimated_files", r.EstimatedFiles)); }
            if (r.Used != null && !r.Partial) r.OtherUse = r.Used.Value - r.Allocated - r.FolderAllocated;
            foreach (var g in files.GroupBy(e => Browse.Categories.Label(e.Category)).OrderByDescending(g => g.Sum(Alloc)))
                r.Categories.Add(new Row { Label = g.Key, Files = g.Count(), Bytes = g.Sum(e => e.Size), Allocated = g.Sum(Alloc), Estimated = g.Count(e => e.Allocated < 0) });
            foreach (var g in files.GroupBy(e => OwnerLabel(e.Owner)).OrderByDescending(g => g.Sum(Alloc)))
                r.Owners.Add(new Row { Label = g.Key, Files = g.Count(), Bytes = g.Sum(e => e.Size), Allocated = g.Sum(Alloc), Estimated = g.Count(e => e.Allocated < 0) });
            r.Largest.AddRange(files.OrderByDescending(Alloc).ThenBy(e => e.ImagePath, StringComparer.Ordinal).Take(largest));
            // CCS HOME's copies and the one in use
            var ptr = data.FirstOrDefault(e => e.Kind == EntryKind.File && e.ImagePath == HomeDir + "current");
            if (ptr != null)
            {
                var b = ptr.Unreadable == null && ptr.Size <= 200 ? readSmall(ptr) : null;
                var t = b == null ? null : Encoding.ASCII.GetString(b).Trim();
                r.HomeCurrent = t == null ? "unreadable" : t.Length == 0 ? "none" : t;
            }
            foreach (var g in files.Where(e => e.ImagePath != null && e.ImagePath.StartsWith(HomeDir, StringComparison.Ordinal) && e.ImagePath.IndexOf('/', HomeDir.Length) > 0)
                                   .GroupBy(e => e.ImagePath.Substring(HomeDir.Length, e.ImagePath.IndexOf('/', HomeDir.Length) - HomeDir.Length)).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var hc = new HomeCopy { Copy = g.Key, InUse = g.Key == r.HomeCurrent, Files = g.Count(), Bytes = g.Sum(e => e.Size), Allocated = g.Sum(Alloc), MtimeSeconds = g.Max(e => e.MtimeSeconds) };
                r.HomeCopies.Add(hc);
            }
            // each copy's record, name and games, and which copies an entry of Original Menu names (its .desktop files in hakchi's folders;
            // entries the console program recorded on a USB drive or SD card are not in the backup: unknown)
            var byPath = new Dictionary<string, BrowseEntry>(StringComparer.Ordinal);
            foreach (var e in files) if (e.ImagePath != null && !byPath.ContainsKey(e.ImagePath)) byPath[e.ImagePath] = e;
            byte[] Small(string path) => byPath.TryGetValue(path, out var se) && se.Unreadable == null && se.Size <= SmallMax ? readSmall(se) : null;
            var named = new HashSet<string>(StringComparer.Ordinal); bool namedUnknown = false;
            foreach (var e in files.Where(e => e.ImagePath != null && e.ImagePath.StartsWith("/hakchi/", StringComparison.Ordinal) && e.ImagePath.EndsWith(".desktop", StringComparison.Ordinal)))
            {
                var b = e.Unreadable == null && e.Size <= 65536 ? readSmall(e) : null;
                if (b == null) { namedUnknown = true; continue; }
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(Encoding.UTF8.GetString(b), "ccs/pkg/([0-9a-f]{16}\\.[0-9a-f]{8})/")) named.Add(m.Groups[1].Value);
            }
            var own = Small("/ccs/owned/published.own");
            if (own != null && System.Text.RegularExpressions.Regex.IsMatch(Encoding.UTF8.GetString(own), "(?m)^file=[0-9a-f]{64} [0-7]{4} /media/")) namedUnknown = true;
            foreach (var h in r.HomeCopies)
            {
                h.Named = named.Contains(h.Copy) ? "yes" : namedUnknown ? "unknown" : "no";
                var rb = Small("/ccs/install/v-" + h.Copy + ".json");
                if (rb != null)
                {
                    try
                    {
                        var rj = Json.Parse(Encoding.UTF8.GetString(rb));
                        if (rj.S("schema") == "ccs-owned-copy/1" && rj.S("copy") == h.Copy)
                        {
                            h.Recorded = true; var pv = rj.S("previous"); if (pv != null && HomePackage.CopyRe.IsMatch(pv)) h.Previous = pv;
                            var iu = rj.S("installed_utc"); if (iu != null && HomeArchive.InstalledRe.IsMatch(iu)) h.Installed = iu;
                        }
                    }
                    catch (FormatException) { }
                }
                var mb = Small(HomeDir + h.Copy + "/MANIFEST.json");
                if (mb != null)
                {
                    try { var mj = Json.Parse(Encoding.UTF8.GetString(mb)); h.Collection = mj.S("label"); var gl = mj.L("games"); if (gl >= 0) h.Games = gl; }
                    catch (FormatException) { }
                }
            }
            // the backup file's own parts (containers) and what is inside them (never counted again)
            foreach (var e in all.Where(e => e.Source == EntrySource.Member && e.Kind == EntryKind.File).OrderBy(e => e.Name, StringComparer.Ordinal))
                r.Parts.Add(new Part { Name = e.Member ?? e.Name, What = e.ImageType ?? e.CategoryReason, Bytes = e.Size, Image = e.IsImage });
            var nested = all.Where(e => e.Container != null && e.Kind == EntryKind.File).ToList();
            r.NestedFiles = nested.Count; r.NestedIn.AddRange(nested.Select(e => e.Container.DisplayPath).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal));
            // pictures for the Sega Mini menu (SegaPictures: the shared rule; removing them counted once each by the shared accounting)
            r.Sega = SegaPictures.Find(entries, e => { var b = readSmall(e); return b == null ? null : Encoding.UTF8.GetString(b); }, !salvage && dataProblem == null);
            r.SegaAccount = r.Sega.Eligible.Count == 0 ? null : SegaPictures.Account(r.Sega, r.Profile, r.Available, r.Block);
            return r;
        }

        /// <summary>a file's space: as its inode records it, or (not readable) its length in whole blocks, estimated</summary>
        public long AllocationOf(BrowseEntry e) => e.Allocated >= 0 ? e.Allocated : StorageSpec.Rounded(e.Size, Block ?? StorageSpec.DefaultBlockBytes);

        static string OwnerLabel(string owner)
        {
            switch (owner)
            {
                case "classic-cart-studio": return "Classic Cart Studio";
                case "hakchi": return global::CcsBackup.L10n.Msg.T("workbench.storage_report.hakchi_and_its_mods");
                case "nintendo": return global::CcsBackup.L10n.Msg.T("workbench.storage_report.console_s_own_data_saves_and");
                default: return global::CcsBackup.L10n.Msg.T("workbench.storage_report.other_programs_and_unknown_files");
            }
        }

        static string Mb(long? b) => b == null ? global::CcsBackup.L10n.Msg.T("workbench.storage_report.not_known") : Units.Gb(b.Value) + " (" + b.Value.ToString("N0", En) + " bytes)";

        /// <summary>the storage profile of the backup's console (the specification's references): its board, else its model's name</summary>
        public string Profile => ConsoleBoard == "dp-nes" || ConsoleBoard == null && ConsoleModel == "NES Classic Edition" ? "nes-classic-edition"
                               : ConsoleBoard == "dp-shvc" ? "snes-classic-edition" : null;

        /// <summary>the next CCS HOME update as this storage and the setting would make it (null: no copy in use): an update the size of the copy
        /// in use is sent beside it (the peak), then the earlier copies the shared retention rule does not keep are removed. A copy is assumed
        /// unchanged here; the console checks each against its record again before it removes one</summary>
        public sealed class NextUpdate
        {
            public int Keep; public string Current; public JObj Retention, Account; public List<string> Remove;
            public string Status => Account["status"] as string;
            public long? Peak => N("peak_bytes"); public long? Steady => N("steady_bytes"); public long? Available => N("available_bytes");
            long? N(string k) => Account[k] is long v ? v : Account[k] is int i ? i : (long?)null;
        }
        public NextUpdate NextHomeUpdate()
        {
            var cur = HomeCopies.FirstOrDefault(h => h.InUse); if (cur == null) return null;
            const string next = "next-update";
            var items = HomeCopies.Select(h => (object)new Dictionary<string, object> { ["copy"] = h.Copy, ["owned"] = h.Recorded, ["unchanged"] = true, ["referenced"] = h.Named != "no", ["previous"] = h.Previous }).ToList();
            items.Add(new Dictionary<string, object> { ["copy"] = next, ["owned"] = true, ["unchanged"] = true });
            var ret = StorageSpec.Retention(new Dictionary<string, object> { ["keep"] = (long)EarlierKeep, ["current"] = next, ["prior"] = cur.Copy, ["copies"] = items.ToArray() });
            var remove = ((List<object>)ret["remove"]).Cast<string>().ToList();
            var storage = Free != null && Reserved != null ? new Dictionary<string, object> { ["source"] = "measured", ["free_bytes"] = Free.Value, ["reserved_bytes"] = Reserved.Value, ["block_bytes"] = Block ?? StorageSpec.DefaultBlockBytes } : null;
            var acc = new Dictionary<string, object>
            {
                ["profile"] = Profile ?? "unknown", ["storage"] = storage,
                ["items"] = new object[] { new Dictionary<string, object> { ["category"] = "home", ["label"] = global::CcsBackup.L10n.Msg.T("workbench.storage_report.next_ccs_home_update_the_size"), ["estimate"] = new Dictionary<string, object> { ["logical_bytes"] = cur.Bytes, ["allocated_bytes"] = cur.Allocated } } },
                ["removed_after"] = HomeCopies.Where(h => remove.Contains(h.Copy)).Select(h => (object)new Dictionary<string, object> { ["label"] = h.Copy, ["allocated_bytes"] = h.Allocated }).ToArray(),
            };
            return new NextUpdate { Keep = EarlierKeep, Current = cur.Copy, Retention = ret, Account = StorageSpec.Account(acc), Remove = remove };
        }

        static string CopyLine(HomeCopy h) => global::CcsBackup.L10n.Msg.T("workbench.storage_report.copy_line", "copy", global::CcsBackup.L10n.Msg.T(h.InUse ? "workbench.storage_report.copy_in_use" : "workbench.storage_report.copy_earlier", "copy", h.Copy), "facts", string.Join(", ", new[] {
                h.Collection ?? global::CcsBackup.L10n.Msg.T("workbench.storage_report.collection_name_not_known"), h.Games != null ? global::CcsBackup.L10n.Msg.T("workbench.storage_report.copy_games", "count", h.Games.Value) : null,
                global::CcsBackup.L10n.Msg.T("workbench.storage_report.copy_installed", "date", h.Installed ?? global::CcsBackup.L10n.Msg.T("workbench.storage_report.date_not_known")), h.Recorded ? null : global::CcsBackup.L10n.Msg.T("workbench.storage_report.copy_no_record"),
                h.Named == "yes" ? global::CcsBackup.L10n.Msg.T("workbench.storage_report.copy_named_by_original_menu") : h.Named == "unknown" ? global::CcsBackup.L10n.Msg.T("workbench.storage_report.copy_maybe_named") : null }.Where(x => x != null)),
                "size", Mb(h.Bytes), "allocated", Mb(h.Allocated), "files", h.Files);
        static string When(string utc)
        {
            DateTime t; return DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) ? t.ToString("MMMM d, yyyy 'at' HH:mm 'UTC'", En) : global::CcsBackup.L10n.Msg.T("workbench.storage_report.at_a_time_not_known");
        }

        /// <summary>the plain text report (what Export Report writes)</summary>
        public string Text()
        {
            var sb = new StringBuilder();
            void L(string s = "") => sb.Append(s).Append("\r\n");
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.storage_report_console_data_storage_in"));
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.backup_of_console_made", "form", (ConsoleModel != null ? "yes" : "no"), "backup", Backup ?? global::CcsBackup.L10n.Msg.T("workbench.storage_report.not_known"), "console_tag", ConsoleTag ?? global::CcsBackup.L10n.Msg.T("workbench.storage_report.not_known"), "console_model", (ConsoleModel != null) ? (object)(ConsoleModel) : null, "when", When(Made)));
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.backup_file", "backup_file", BackupFile));
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.worked_out_on_this_pc_from"));
            L();
            if (Partial) { L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.partial_these_figures_are_not_an")); foreach (var w in PartialWhy) L("  - " + w); L(); }
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.data_storage_as_its_own_header"));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.total", "size", Mb(Total)));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.free_the_reserve_included", "size", Mb(Free)));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.kept_in_reserve_by_the_system", "size", Mb(Reserved)));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.available_outside_the_reserve", "size", Mb(Available)));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.in_use", "size", Mb(Used)));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.block_size_bytes", "form", (Block == null ? "yes" : "no"), "block", !(Block == null) ? (object)(Block.Value) : null));
            L();
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.files_each_stored_file_counted_once", "form", (ExtraNames > 0 ? "yes" : "no"), "files", Files, "extra_names", (ExtraNames > 0) ? (object)(ExtraNames) : null));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.their_length", "size", Mb(Bytes)));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.space_allocated_to_them_measured", "form", (EstimatedFiles > 0 ? "yes" : "no"), "size", Mb(Allocated), "estimated_files", (EstimatedFiles > 0) ? (object)(EstimatedFiles) : null));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.folders_and_links", "folders", Folders, "links", Links, "size", Mb(FolderAllocated)));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.other_use_of_the_storage_the", "other_use", (OtherUse == null ? "yes" : "no"), "size", !(OtherUse == null) ? (object)(Mb(OtherUse)) : null));
            L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.checksums_recorded_when_the_backup_was", "form", (Unreadable > 0 ? "yes" : "no"), "hash_recorded", HashRecorded, "hash_other", HashOther, "unreadable", (Unreadable > 0) ? (object)(Unreadable) : null));
            L();
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.by_type")); foreach (var x in Categories) L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.file_s", "pad_right", x.Label.PadRight(36), "size", Mb(x.Allocated), "files", x.Files));
            L();
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.by_who_added_them")); foreach (var x in Owners) L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.file_s", "pad_right", x.Label.PadRight(56), "size", Mb(x.Allocated), "files", x.Files));
            L();
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.ccs_home_on_the_console_pkg", "form", (HomeCurrent == null ? "yes" : "no"), "home_current", !(HomeCurrent == null) ? (object)(HomeCurrent) : null));
            if (HomeCopies.Count == 0) L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.no_ccs_home_copy"));
            foreach (var h in HomeCopies) L("  " + CopyLine(h));
            var nu = NextHomeUpdate();
            if (nu != null)
            {
                L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.next_ccs_home_update_keeping_earlier", "earlier_keep", EarlierKeep));
                L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.sent_beside_the_copy_in_use", "size", Mb(nu.Peak), "size_2", Mb(nu.Available), "status", nu.Status));
                L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.removed_after_the_switch", "remove", (nu.Remove.Count == 0 ? "yes" : "no"), "list", !(nu.Remove.Count == 0) ? (object)(string.Join(", ", nu.Remove)) : null));
                L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.after_the_update_needed", "size", Mb(nu.Steady)));
                L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.each_earlier_copy_is_checked_against"));
            }
            L();
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.largest_files")); foreach (var e in Largest) L("  " + (Mb(AllocationOf(e)) + (e.Allocated >= 0 ? "" : " estimated")).PadRight(40) + " " + e.DisplayPath);
            L();
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.backup_file_s_own_parts_they"));
            foreach (var p in Parts) L("  " + p.Name.PadRight(36) + Mb(p.Bytes));
            if (NestedFiles > 0) L("  " + global::CcsBackup.L10n.Msg.T("workbench.storage_report.files_inside_system_images_startup_images", "nested_files", NestedFiles));
            L();
            L(global::CcsBackup.L10n.Msg.T("workbench.storage_report.mb_1_000_000_bytes"));
            return sb.ToString();
        }

        /// <summary>writes the text report into a NEW folder inside the chosen folder, the export's way: the destination checked, a new file
        /// created (never written over), flushed, read back from the disk and compared with its SHA-256 before it gets its name</summary>
        public const string DefaultFolderName = "Storage report";

        /// <summary>folderName: the new folder's name as the person confirmed it (the default: "Storage report"; never the backup file's own
        /// name, which can carry a console's ID); " (2)", " (3)" ... when it is taken</summary>
        public static ExportResult Export(StorageReport r, string destination, string folderName = null)
        {
            var res = new ExportResult();
            var why = Exporter.CheckDestination(destination); if (why != null) { res.Problem = why; return res; }
            var bytes = new UTF8Encoding(false).GetBytes(r.Text()); string sha; using (var h = SHA256.Create()) sha = Hex.Of(h.ComputeHash(bytes));
            try
            {
                var root = Exporter.NewExportFolder(System.IO.Path.GetFullPath(destination).TrimEnd('\\'), ExportNames.Clean(folderName) ?? DefaultFolderName);
                res.Folder = root;
                var final = System.IO.Path.Combine(root, "storage-report.txt"); var tmp = final + ".part";
                using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { f.Write(bytes, 0, bytes.Length); f.Flush(true); }
                string back; using (var f = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.None)) using (var h = SHA256.Create()) back = Hex.Of(h.ComputeHash(f));
                if (back != sha) { File.Delete(tmp); res.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_report.report_read_back_from_the_disk"); return res; }
                File.Move(tmp, final);
                res.Bytes = bytes.LongLength; res.State = "complete"; res.ManifestPath = final;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { res.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_report.report_could_not_be_written_there", "error", ex.Message); }
            return res;
        }
    }
}
