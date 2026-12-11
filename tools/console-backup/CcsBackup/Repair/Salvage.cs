// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Salvage: what can still be taken out of a damaged backup (one file, or several copies of the same backup), when it cannot be repaired.
// The backup stays damaged and is never changed; what is exported is a folder of ordinary files, never a backup: it cannot be restored to
// a console, has no backup name, and nothing here ever calls it complete or restore-ready.
//   Survey  every part of the backup (restore images, references, the file list, README, the .ccs export, the manifest and the repair
//           map) with its status: "verified" only when its bytes match a SURVIVING record: its SHA-256 in the manifest or the repair map
//           (whole, or each 1,048,576-byte piece from whichever copy holds it), the manifest by its CRC-32 and format (no SHA-256 of the
//           manifest exists anywhere), the repair map by its own check. Then every regular file on the console's data storage, when the
//           file list (inventory/data-files.json) itself verifies: a file is "verified" when its bytes, read from the data storage image
//           (each piece from a copy where it matches, else the damaged bytes as they are), match the SHA-256 the file list recorded for
//           it; a file the list has no checksum for is verified only through a data storage image that verifies whole. No checksum is
//           ever made up for anything: what has no surviving record is listed with the reason and not exported. Links and special files
//           are listed, not copied.
//   Export  the selected verified items into a NEW folder "<backup> (salvaged files <date>)": parts under "backup parts", files under
//           "data storage files" (names made safe for Windows, never outside the folder); each written as .partial, checked against its
//           record while it is written, then renamed; the report (JSON and text) inside. Cancel or failure removes the folder.
// The survey keeps the files open for reading (no other program can change them) until it is disposed.
using CcsBackup.Archive;
using CcsBackup.Engine;
using CcsBackup.Ext4;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace CcsBackup.Repair
{
    public sealed class SalvageItem
    {
        /// <summary>part (a member of the backup file) | file (a regular file on the console's data storage)</summary>
        public string Kind;
        /// <summary>the part's name in the backup, or the file's path on the data storage ("/x" is /var/lib/x on the console)</summary>
        public string Path;
        public long Size;
        /// <summary>verified | damaged | incomplete | not-found | no-recorded-checksum | not-exportable</summary>
        public string Status;
        /// <summary>how its content is proven (the chain of recorded checksums), or why it cannot be</summary>
        public string Trust;
        /// <summary>the recorded SHA-256 it is checked against (null when it is proven another way: see Trust)</summary>
        public string Sha256;
        public string Source, ExportedTo;
        public bool Exportable => Status == "verified";
        internal List<Piece> Pieces; internal Rec Rec; internal int Method; internal byte[] Literal; internal uint Inode;
    }

    public sealed class SalvageSurvey : IDisposable
    {
        public string Problem, Summary; public TrustedMap Map;
        /// <summary>plain words: which route can help (nothing damaged; a repaired file can be made; or only other files can help)</summary>
        public string Advice;
        /// <summary>each file given, as it was found (its condition in plain words)</summary>
        public IEnumerable<(string file, string condition)> Conditions => Files.Select(f => (f.Path, f.Condition()));
        public readonly List<SalvageItem> Items = new List<SalvageItem>();
        public readonly List<string> Notes = new List<string>();
        internal readonly List<BackupFile> Files = new List<BackupFile>();
        internal readonly Dictionary<string, (long len, DateTime t)> Before = new Dictionary<string, (long, DateTime)>(StringComparer.OrdinalIgnoreCase);
        internal Stream Image; internal Ext4Reader Fs;
        public IEnumerable<SalvageItem> Exportable => Items.Where(i => i.Exportable);
        public void Dispose() { foreach (var f in Files) f.Dispose(); Files.Clear(); }
    }

    public static class Salvage
    {
        static string N(long x) => x.ToString("N0", CultureInfo.InvariantCulture);

        /// <summary>Checks one damaged backup (and any copies of the same backup) and lists everything that can be exported, and what cannot
        /// and why. Nothing is written. Dispose the survey when done (it keeps the files open for reading).</summary>
        public static SalvageSurvey Survey(IList<string> copies, RepairOptions opt = null)
        {
            opt = opt ?? new RepairOptions();
            var s = new SalvageSurvey();
            if (copies == null || copies.Count == 0) { s.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_backup_file_was_given"); return s; }
            var all = copies.Select(System.IO.Path.GetFullPath).ToList();
            if (all.Distinct(StringComparer.OrdinalIgnoreCase).Count() != all.Count) { s.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.same_file_was_given_twice"); return s; }
            foreach (var p in all) if (!File.Exists(p)) { s.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.file_was_not_found", "file", p); return s; }
            foreach (var p in all) { var fi = new FileInfo(p); s.Before[p] = (fi.Length, fi.LastWriteTimeUtc); }
            try { Check(s, all, opt); }
            catch (OperationCanceledException) { s.Dispose(); s.Items.Clear(); s.Map = null; s.Problem = global::CcsBackup.L10n.Msg.T("workbench.salvage.canceled"); s.Summary = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.canceled_before_the_check_finished_nothing"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { s.Dispose(); s.Items.Clear(); s.Map = null; s.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.file_could_not_be_read", "error", ex.Message); s.Summary = s.Problem; }
            return s;
        }

        static void Check(SalvageSurvey s, List<string> all, RepairOptions opt)
        {
            for (int i = 0; i < all.Count; i++) s.Files.Add(BackupFile.Open(all[i], i == 0 ? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.damaged_backup_file") : global::CcsBackup.L10n.Msg.T("workbench.engine_shared.copy", "copy", (i + 1).ToString(), "file", System.IO.Path.GetFileName(all[i]))));
            var map = TrustedMap.Build(s.Files, out var problem);
            if (map == null) { s.Problem = problem; s.Summary = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_can_be_exported", "problem", problem); return; }
            s.Map = map;
            long total = s.Files.Sum(f => f.Length), seen = 0;
            foreach (var f in s.Files) f.Examine(map, opt.Cancelled, n => { seen += n; opt.Say("examine", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking", "label", f.Label), seen, total); });
            // the parts
            foreach (var r in map.Members)
            {
                var it = new SalvageItem { Kind = "part", Path = r.Path, Size = r.Size, Sha256 = r.Sha256, Rec = r };
                var proof = r.Sha256 != null ? global::CcsBackup.L10n.Msg.T("workbench.salvage.its_sha_256_matches_the_one", "recorded_by", r.RecordedBy) : global::CcsBackup.L10n.Msg.T("workbench.salvage.its_own_check_the_repair_map");
                var whole = s.Files.Select(f => (f, c: f.Check(r.Path))).FirstOrDefault(x => x.c != null && x.c.Verified);
                if (whole.c != null)
                {
                    it.Status = "verified"; it.Trust = proof; it.Source = whole.f.Label; it.Method = whole.c.At.Method; it.Size = whole.c.At.Size;
                    it.Pieces = new List<Piece> { new Piece { From = whole.f, Offset = whole.c.At.DataOffset, Length = whole.c.At.CompressedSize, Expect = whole.c.RawSha256, Member = r.Path } };
                }
                else if (r.Map?.Chunks != null && r.Map.Chunks.Count > 0 && r.Sha256 != null)
                {
                    var pieces = new List<Piece>(); int missing = 0;
                    for (int i = 0; i < r.Map.Chunks.Count; i++)
                    {
                        var hit = s.Files.Select(f => (f, c: f.Check(r.Path))).FirstOrDefault(x => x.c?.PieceOk != null && i < x.c.PieceOk.Length && x.c.PieceOk[i]);
                        if (hit.c == null) { missing++; continue; }
                        long off = (long)i * RepairMap.ChunkSize;
                        pieces.Add(new Piece { From = hit.f, Offset = hit.c.At.DataOffset + off, Length = Math.Min(RepairMap.ChunkSize, r.Map.CompressedSize - off), Expect = r.Map.Chunks[i], Member = r.Path, Index = i });
                    }
                    if (missing == 0) { it.Status = "verified"; it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.each_1_048_576_byte_piece", "list", string.Join(" and ", pieces.Select(p => p.From.Label).Distinct())); it.Source = string.Join(" and ", pieces.Select(p => p.From.Label).Distinct()); it.Pieces = pieces; it.Method = r.Map.Method; it.Size = r.Map.Size; }
                    else { it.Status = Worst(s.Files, r.Path); it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.of_its_pieces_of_1_048", "missing", missing.ToString(), "chunks_count", r.Map.Chunks.Count.ToString()); }
                }
                else { it.Status = Worst(s.Files, r.Path); it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.no_file_given_holds_it_with", "map", (r.Map == null ? "yes" : "no")); }
                s.Items.Add(it);
            }
            if (map.Manifest != null)
                s.Items.Add(new SalvageItem { Kind = "part", Path = BackupFormat.ManifestName, Status = "verified", Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.its_crc_32_and_format_check"), Source = map.ManifestFrom.Label,
                    Literal = map.ManifestFrom.Content(map.ManifestFrom.At[BackupFormat.ManifestName], out _, out _) });
            DataFiles(s, opt);
            int parts = s.Items.Count(i => i.Kind == "part");
            s.Advice = s.Files.Any(f => f.Complete) ? global::CcsBackup.L10n.Msg.T("workbench.salvage.this_backup_is_not_damaged_nothing", "files", (s.Files.Count > 1 ? "yes" : "no"))
                : map.Manifest != null && s.Items.Where(i => i.Kind == "part").All(i => i.Exportable) ? global::CcsBackup.L10n.Msg.T("workbench.salvage.every_part_of_this_backup_can", "files", (s.Files.Count > 1 ? "yes" : "no"))
                : global::CcsBackup.L10n.Msg.T("workbench.salvage.some_parts_are_damaged_or_missing");
            s.Summary = global::CcsBackup.L10n.Msg.T("workbench.salvage.of_parts_of_the_backup_and", "any", (s.Files.Any(f => f.Complete) ? "yes" : "no"), "count", (s.Items.Count(i => i.Kind == "part" && i.Exportable)).ToString(), "parts", parts.ToString(), "count_2", (s.Items.Count(i => i.Kind == "file" && i.Exportable)).ToString(), "count_3", (s.Items.Count(i => i.Kind == "file")).ToString());
        }

        static string Worst(IList<BackupFile> files, string path)
        {
            var st = files.Select(f => f.Check(path)?.Status).Where(x => x != null).ToList();
            return st.Contains("damaged") ? "damaged" : st.Contains("incomplete") ? "incomplete" : "not-found";
        }

        /// <summary>the bytes of a part from its planned pieces, each checked; deflated parts unpacked; null with the reason</summary>
        static byte[] PartBytes(SalvageItem it, out string why)
        {
            why = null; var m = new MemoryStream();
            foreach (var p in it.Pieces)
            {
                var b = p.From.ReadUpTo(p.Offset, p.Length);
                using (var h = FastHash.Sha256()) if (b.Length != p.Length || p.Expect != null && Hex.Of(h.ComputeHash(b)) != p.Expect) { why = global::CcsBackup.L10n.Msg.T("workbench.salvage.it_changed_since_it_was_checked"); return null; }
                m.Write(b, 0, b.Length);
            }
            if (it.Method == 0) return m.ToArray();
            try { m.Position = 0; using (var d = new DeflateStream(m, CompressionMode.Decompress)) { var o = new MemoryStream(); d.CopyTo(o); return o.ToArray(); } }
            catch (InvalidDataException) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_cannot_be_unpacked"); return null; }
        }

        /// <summary>the files of the data storage, through the verified file list and the (possibly damaged) data storage image</summary>
        static void DataFiles(SalvageSurvey s, RepairOptions opt)
        {
            var map = s.Map;
            var inv = s.Items.FirstOrDefault(i => i.Path == BackupFormat.InventoryName);
            if (inv == null) { s.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.this_backup_has_no_list_of")); return; }
            if (!inv.Exportable) { s.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.list_of_files_on_the_console", "inventory_name", BackupFormat.InventoryName)); return; }
            Dictionary<string, object> doc;
            try { var b = PartBytes(inv, out var why); if (b == null) { s.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.file_list_could_not_be_read", "why", why)); return; } doc = Json.Parse(new UTF8Encoding(false, true).GetString(b)); }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidOperationException || ex is DecoderFallbackException) { s.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.file_list_could_not_be_read_2", "error", ex.Message)); return; }
            var dev = doc.S("partition");
            var lay = map.Manifest?.O("layout")?.A("partitions")?.OfType<Dictionary<string, object>>().FirstOrDefault(p => p.S("label") == "data" || p.S("label") == "rootfs_data");
            if (lay != null) dev = lay.S("device");
            var imgRec = dev == null ? null : map.Find("restore/" + dev + ".img");
            var entries = (doc.A("entries") ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
            if (imgRec == null) { s.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.data_storage_image_is_not_part")); return; }
            var img = s.Items.First(i => i.Path == imgRec.Path);
            bool imageOk = img.Exportable;
            s.Image = PatchedImage.For(imgRec, s.Files, out var patchedNote);
            if (s.Image == null) { s.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.data_storage_image_is_not_in", "path", imgRec.Path)); return; }
            if (!imageOk) s.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.data_storage_image_is_damaged_its", "path", imgRec.Path, "patched_note", patchedNote));
            try { s.Fs = new Ext4Reader(s.Image); }
            catch (Ext4Exception ex) { s.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.data_storage_s_file_system_cannot", "error", ex.Message)); return; }
            var listProof = global::CcsBackup.L10n.Msg.T("workbench.salvage.its_sha_256_matches_the_one_in_the", "inventory_name", BackupFormat.InventoryName, "recorded_by", inv.Rec.RecordedBy);
            s.Items.AddRange(CheckFiles(s.Fs, entries, imageOk, listProof, imgRec.Path, opt.Cancelled, (k, n) => opt.Say("examine", global::CcsBackup.L10n.Msg.T("workbench.salvage.checking_the_files_on_the_console"), k, n)));
        }

        /// <summary>The per-file proof, shared with the Backup Browser (BackupContents on a backup whose data storage image fails its whole
        /// check): every entry of the backup's verified file list, in its order, never the image's own directories. A regular file is
        /// "verified" only when its bytes, read through fs from the image as it is, have exactly the size and SHA-256 the file list recorded
        /// for it, or (no checksum of its own) when the image itself verifies whole (imageOk); folders are skipped; links and special files are
        /// "not-exportable". The image's metadata only locates bytes: what it points at is accepted only by the recorded checksum.</summary>
        internal static List<SalvageItem> CheckFiles(Ext4Reader fs, IList<Dictionary<string, object>> entries, bool imageOk, string listProof, string source, Func<bool> cancelled, Action<int, int> progress = null)
        {
            var items = new List<SalvageItem>(); int k = 0;
            foreach (var e in entries)
            {
                if (cancelled != null && cancelled()) throw new OperationCanceledException();
                var path = e.S("path"); var type = e.S("type"); if (path == null || type == "d") continue;
                var it = new SalvageItem { Kind = "file", Path = path, Size = Math.Max(0, e.L("size")), Sha256 = e.S("sha256"), Source = source };
                if (type == "l") { it.Status = "not-exportable"; it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.link_to_links_are_listed_not", "target", e.S("target")); items.Add(it); continue; }
                if (type != "f") { it.Status = "not-exportable"; it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.special_file_type_listed_not_copied", "type", type); items.Add(it); continue; }
                long ino = e.L("inode");
                if (ino <= 0 || ino > uint.MaxValue) { it.Status = "not-found"; it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.file_list_does_not_say_where"); items.Add(it); continue; }
                it.Inode = (uint)ino;
                if (it.Sha256 == null || !Hex.IsHex(it.Sha256, 64))
                {
                    it.Sha256 = null;
                    if (imageOk) { it.Status = "verified"; it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.read_from_the_data_storage_image", "form", (e.S("unreadable") != null ? "yes" : "no"), "unreadable", (e.S("unreadable") != null) ? (object)(e.S("unreadable")) : null); }
                    else { it.Status = "no-recorded-checksum"; it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.file_list_keeps_no_checksum_for"); }
                    items.Add(it); continue;
                }
                try
                {
                    if (fs.FileSize(fs.Inode(it.Inode)) != it.Size) { it.Status = "damaged"; it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.its_size_in_the_damaged_image"); items.Add(it); continue; }   // never read past the recorded size
                    var h = new HashingSink(null, null, cancelled); fs.ReadFile(it.Inode, h, it.Size); h.Finish();
                    if (h.Sha256 == it.Sha256 && h.Count == it.Size) { it.Status = "verified"; it.Trust = listProof; }
                    else { it.Status = "damaged"; it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.its_bytes_in_the_damaged_image"); }
                }
                catch (Ext4Exception ex) { it.Status = "damaged"; it.Trust = global::CcsBackup.L10n.Msg.T("workbench.salvage.it_cannot_be_read_from_the", "error", ex.Message); }
                items.Add(it);
                if (++k % 50 == 0) progress?.Invoke(k, entries.Count);
            }
            return items;
        }

        static readonly HashSet<string> Reserved = new HashSet<string>(new[] { "CON", "PRN", "AUX", "NUL" }.Concat(Enumerable.Range(1, 9).SelectMany(i => new[] { "COM" + i, "LPT" + i })), StringComparer.OrdinalIgnoreCase);

        /// <summary>a console path made safe as a Windows path under root (characters Windows refuses become _), never outside root</summary>
        internal static string SafePath(string root, string consolePath)
        {
            var segs = consolePath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Select(seg =>
            {
                var b = new StringBuilder(); foreach (var ch in seg) b.Append(ch < 0x20 || "<>:\"\\|?*".IndexOf(ch) >= 0 ? '_' : ch);
                var r = b.ToString(); if (r.EndsWith(".") || r.EndsWith(" ")) r = r.TrimEnd('.', ' ') + "_";
                if (r.Length == 0 || r == "." || r == ".." || Reserved.Contains(r.Split('.')[0])) r = "_" + r;
                return r;
            }).ToArray();
            var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(new[] { root }.Concat(segs).ToArray()));
            var rootFull = System.IO.Path.GetFullPath(root).TrimEnd('\\') + "\\";
            if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.salvage.file_name_would_land_outside_the"));
            return full;
        }

        /// <summary>Exports the selected verified items (all verified items when select is null) into a NEW folder under outputParent. Never a
        /// backup; the damaged backup is not changed. Cancel or failure removes the folder.</summary>
        public static RepairResult Export(SalvageSurvey s, string outputParent, RepairOptions opt = null, Func<SalvageItem, bool> select = null)
        {
            opt = opt ?? new RepairOptions();
            var rep = new RepairReport("salvage", global::CcsBackup.L10n.Msg.T("workbench.salvage.export_what_can_still_be_trusted")); var res = new RepairResult { Report = rep };
            string folder = null; bool made = false;
            RepairResult End(string outcome, string summary)
            {
                rep.Outcome = res.Outcome = outcome; rep.Summary = summary; rep.FinishedUtc = DateTime.UtcNow;
                foreach (var kv in s.Before) { var fi = new FileInfo(kv.Key); rep.Originals.Add(new JObj { { "file", kv.Key }, { "unchanged", fi.Exists && fi.Length == kv.Value.len && fi.LastWriteTimeUtc == kv.Value.t } }); }
                if (outcome != "salvaged" && made) { try { Directory.Delete(folder, true); res.OutputPath = null; } catch (IOException ex) { rep.Errors.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.unfinished_folder_could_not_be_removed", "folder", folder, "error", ex.Message)); } }
                if (opt.SaveReport && outcome != "canceled")
                {
                    try { (res.ReportJson, res.ReportText) = outcome == "salvaged" ? rep.Save(folder, global::CcsBackup.L10n.Msg.T("workbench.salvage.salvage_report")) : rep.Save(outputParent, System.IO.Path.GetFileNameWithoutExtension(s.Files.FirstOrDefault()?.Path ?? "backup") + " (salvage report)"); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { rep.Errors.Add(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.report_could_not_be_saved", "error", ex.Message)); }
                }
                return res;
            }
            try
            {
                if (s == null || s.Files.Count == 0) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.salvage.there_is_nothing_to_export_no"));
                rep.Original = RepairReport.Identity(s.Files[0], s.Map, global::CcsBackup.L10n.Msg.T("workbench.salvage.damaged_backup"));
                foreach (var f in s.Files.Skip(1)) rep.Others.Add(RepairReport.Identity(f, s.Map, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.copy_of_the_same_backup")));
                if (s.Map == null) { rep.Lost(global::CcsBackup.L10n.Msg.T("workbench.salvage.whole_backup"), s.Problem); return End("not-repaired", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_can_be_exported", "problem", s.Problem)); }
                if (string.IsNullOrEmpty(outputParent)) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_folder_was_chosen_for_the_exported_files"));
                Directory.CreateDirectory(outputParent);
                var stem = System.IO.Path.GetFileNameWithoutExtension(s.Files[0].Path) + " (salvaged files " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ")";
                for (int i = 1; i < 1000 && folder == null; i++) { var c = System.IO.Path.Combine(outputParent, stem + (i == 1 ? "" : " (" + i + ")")); if (!Directory.Exists(c) && !File.Exists(c)) folder = c; }
                if (folder == null) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.salvage.too_many_exports_with_the_same"));
                Directory.CreateDirectory(folder); made = true; res.OutputPath = folder;
                rep.Methods.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.each_item_was_taken_only_with", "source", s.Map.Source));
                rep.Methods.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.each_exported_file_was_written_checked"));
                var chosen = s.Items.Where(i => i.Exportable && (select == null || select(i))).ToList();
                long total = chosen.Sum(i => Math.Max(0, i.Size)), done = 0, bytes = 0; var buf = new byte[Streams.Buffer];
                foreach (var it in chosen)
                {
                    if (opt.Cancelled()) throw new OperationCanceledException();
                    var dest = it.Kind == "part" ? SafePath(System.IO.Path.Combine(folder, "backup parts"), it.Path) : SafePath(System.IO.Path.Combine(folder, "data storage files"), it.Path);
                    for (int n = 2; File.Exists(dest) || File.Exists(dest + ".partial"); n++) dest = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(dest), System.IO.Path.GetFileNameWithoutExtension(dest) + " (" + n + ")" + System.IO.Path.GetExtension(dest));
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest));
                    var tmp = dest + ".partial"; string bad = null; HashingSink h;
                    using (var o = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
                    {
                        long at0 = done;
                        h = new HashingSink(o, w => opt.Say("export", global::CcsBackup.L10n.Msg.T("workbench.salvage.exporting", "path", it.Path), at0 + w, total), opt.Cancelled);
                        try
                        {
                            if (it.Literal != null) h.Write(it.Literal, 0, it.Literal.Length);
                            else if (it.Kind == "part" && it.Method == 0)
                                foreach (var p in it.Pieces)
                                {
                                    using (var ph = FastHash.Sha256())
                                    {
                                        p.From.S.Position = p.Offset; long left = p.Length;
                                        while (left > 0) { int got = p.From.S.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (got <= 0) { bad = global::CcsBackup.L10n.Msg.T("workbench.salvage.file_ended_while_it_was_being"); break; } ph.TransformBlock(buf, 0, got, null, 0); h.Write(buf, 0, got); left -= got; }
                                        ph.TransformFinalBlock(new byte[0], 0, 0);
                                        if (bad == null && p.Expect != null && Hex.Of(ph.Hash) != p.Expect) bad = global::CcsBackup.L10n.Msg.T("workbench.salvage.it_changed_since_it_was_checked");
                                    }
                                    if (bad != null) break;
                                }
                            else if (it.Kind == "part") { var b = PartBytes(it, out bad); if (b != null) h.Write(b, 0, b.Length); }
                            else s.Fs.ReadFile(it.Inode, h);
                        }
                        catch (Ext4Exception ex) { bad = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_could_not_be_read", "error", ex.Message); }
                        h.Finish(); o.Flush(true);
                    }
                    if (bad == null && it.Sha256 != null && h.Sha256 != it.Sha256) bad = global::CcsBackup.L10n.Msg.T("workbench.salvage.its_bytes_did_not_match_its");
                    if (bad == null && it.Kind == "part" && it.Sha256 == null && it.Literal == null && MapDoc.Parse(File.ReadAllBytes(tmp), out _) == null) bad = global::CcsBackup.L10n.Msg.T("workbench.salvage.its_own_check_did_not_match");
                    if (bad != null) { File.Delete(tmp); rep.Lost(it.Path, global::CcsBackup.L10n.Msg.T("workbench.salvage.not_exported", "bad", bad)); it.Status = "damaged"; continue; }
                    Durable.Publish(tmp, dest); it.ExportedTo = dest; bytes += h.Count; done += Math.Max(0, it.Size);
                    rep.Region(it.Path, it.Source ?? global::CcsBackup.L10n.Msg.T("workbench.salvage.backup"), 0, h.Count, it.Trust);
                }
                foreach (var it in s.Items.Where(i => !i.Exportable))
                    if (it.Status == "not-exportable") rep.Skip(it.Path, it.Trust); else rep.Lost(it.Path, it.Status.Replace('-', ' ') + ": " + it.Trust);
                foreach (var it in s.Items.Where(i => i.Exportable && select != null && !select(i))) rep.Skip(it.Path, global::CcsBackup.L10n.Msg.T("workbench.salvage.not_selected"));
                foreach (var n in s.Notes) rep.Notes.Add(n);
                rep.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.this_folder_is_not_a_backup"));
                rep.Unknowns.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.content_of_anything_listed_under_could"));
                rep.Unknowns.Add(global::CcsBackup.L10n.Msg.T("workbench.salvage.what_damaged_the_backup_file_salvage"));
                rep.Output = new JObj { { "path", folder }, { "bytes", bytes }, { "items", (long)chosen.Count(i => i.ExportedTo != null) },
                    { "checked", global::CcsBackup.L10n.Msg.T("workbench.salvage.every_exported_file_matched_its_record") } };
                int exported = chosen.Count(i => i.ExportedTo != null);
                return End("salvaged", global::CcsBackup.L10n.Msg.T("workbench.salvage.items_were_exported_to_could_not", "exported", exported.ToString(), "size", Units.Gb(bytes), "file", System.IO.Path.GetFileName(folder), "unrecoverable_count", rep.Unrecoverable.Count.ToString()));
            }
            catch (OperationCanceledException) { rep.Canceled = true; return End("canceled", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.canceled_the_unfinished_folder_was_removed")); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is Ext4Exception)
            { rep.Errors.Add(ex.Message); return End("failed", global::CcsBackup.L10n.Msg.T("workbench.salvage.export_stopped_the_unfinished_folder_was", "error", ex.Message)); }
        }
    }

    /// <summary>A data storage image read as one stream from the files given: each 1,048,576-byte piece from a file where it matches its
    /// recorded checksum, else from a file where it is present (as damaged as it is), else zeros. Only a file's own recorded checksum
    /// decides whether something read through it is trusted.</summary>
    sealed class PatchedImage : Stream
    {
        readonly (BackupFile f, long off)[] at; readonly long len; long pos;
        PatchedImage((BackupFile, long)[] at, long len) { this.at = at; this.len = len; }

        internal static PatchedImage For(Rec r, IList<BackupFile> files, out string note)
        {
            note = null;
            var held = files.Select(f => (f, c: f.Check(r.Path))).Where(x => x.c?.At != null && x.c.At.Method == 0).ToList();
            if (held.Count == 0) return null;
            long size = r.Size >= 0 ? r.Size : held[0].c.At.Size; int n = RepairMap.ChunkCount(size);
            var at = new (BackupFile, long)[n]; int good = 0, present = 0;
            for (int i = 0; i < n; i++)
            {
                long off = (long)i * RepairMap.ChunkSize;
                var v = held.FirstOrDefault(x => x.c.Verified || x.c.PieceOk != null && i < x.c.PieceOk.Length && x.c.PieceOk[i]);
                if (v.c != null) { at[i] = (v.f, v.c.At.DataOffset + off); good++; continue; }
                var p = held.FirstOrDefault(x => x.c.At.DataOffset + off < x.f.Length);
                if (p.c != null) { at[i] = (p.f, p.c.At.DataOffset + off); present++; }
            }
            if (r.Map?.Chunks != null) note = global::CcsBackup.L10n.Msg.T("workbench.salvage.of_its_pieces_match_their_recorded", "good", good.ToString(), "pieces", n.ToString(), "present", present.ToString(), "present_2", (n - good - present).ToString());
            else note = global::CcsBackup.L10n.Msg.T("workbench.salvage.this_backup_has_no_piece_checksums", "held", held[0].f.Label);
            return new PatchedImage(at, size);
        }

        public override int Read(byte[] b, int o, int c)
        {
            if (pos >= len) return 0;
            int piece = (int)(pos / RepairMap.ChunkSize); long within = pos % RepairMap.ChunkSize;
            int n = (int)Math.Min(c, Math.Min(RepairMap.ChunkSize - within, len - pos));
            var (f, off) = at[piece];
            int got = 0;
            if (f != null) { f.S.Position = off + within; while (got < n) { int r = f.S.Read(b, o + got, n - got); if (r <= 0) break; got += r; } }
            if (got < n) Array.Clear(b, o + got, n - got);
            pos += n; return n;
        }
        public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => false;
        public override long Length => len;
        public override long Position { get => pos; set { if (value < 0 || value > len) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.salvage.outside_the_image")); pos = value; } }
        public override long Seek(long o, SeekOrigin origin) { Position = origin == SeekOrigin.Begin ? o : origin == SeekOrigin.Current ? pos + o : len + o; return pos; }
        public override void Flush() { }
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }
}
