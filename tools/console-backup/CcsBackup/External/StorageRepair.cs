// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Repairing USB and SD storage backups. Every route reads the files it is given and writes only something NEW; a damaged file is never
// changed, and a new backup file gets its name only after it passes the full check (StorageVerifier) from scratch.
//   Protect / CheckParity / RebuildFromParity   recovery data (PAR2) for a checked backup, checking against it, and a damaged backup
//                rebuilt from it into a new file: the shared Repair/Parity.cs code, which checks a storage backup with its own verifier.
//   SecondCopy   the shared Repair/SecondCopy.cs (checked in full first, copied, read back and compared; never a damaged file).
//   Rebuild      one new, complete backup file from a damaged one: each member's local header from its map record, each 1,048,576-byte
//                piece from whichever file holds it with its recorded SHA-256: the damaged file itself, other copies of the same backup,
//                or other backups of the SAME storage (the same identity key) where a piece has exactly that checksum (an unchanged
//                region of a drive image, an unchanged large file, a pack that is byte for byte the same). Maps from wherever they verify
//                (a map or its copy); the manifest from a copy where it is intact (it is never rebuilt: its bytes are recorded nowhere
//                else). Anything without such a source makes the repair stop and write nothing.
//   Salvage      when a backup cannot be repaired: every file whose bytes, read through the backup's surviving records (each piece from a
//                file where it matches its recorded checksum), still have the SHA-256 its list recorded, exported into a NEW folder that is
//                never a backup. Nothing without a surviving recorded checksum is exported.
// Members are found in a damaged file through its member index when the strict reader accepts it, else by walking the local headers from
// the start (each next header exactly where the previous member ends; names only from this format's list; ZIP64 sizes from a well-formed
// extra field; nothing past the file's end).
using CcsBackup.Archive;
using CcsBackup.Engine;
using CcsBackup.Library;
using CcsBackup.Repair;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CcsBackup.External
{
    /// <summary>One storage backup file as found (possibly damaged), open for reading only.</summary>
    public sealed class StorageFile : IDisposable
    {
        public string Path, Label, IndexProblem, LocatedBy, ManifestProblem; public long Length; internal FileStream S;
        public bool IndexIntact; public Dictionary<string, object> Manifest; public byte[] ManifestRaw, ManifestHeader;
        public readonly Dictionary<string, Located> At = new Dictionary<string, Located>(StringComparer.Ordinal);
        public readonly Dictionary<int, StorageMap> Maps = new Dictionary<int, StorageMap>();
        public readonly Dictionary<int, byte[]> MapBytes = new Dictionary<int, byte[]>();
        public string BackupId => Manifest?.S("backup_id") ?? Maps.Values.FirstOrDefault()?.BackupId;
        public HashSet<string> SourceKeys => new HashSet<string>((Manifest?.A("sources") ?? new List<object>()).OfType<Dictionary<string, object>>().Select(x => x.O("identity")?.S("key")).Where(k => k != null), StringComparer.Ordinal);

        public static StorageFile Open(string path, string label)
        {
            var f = new StorageFile { Path = System.IO.Path.GetFullPath(path), Label = label };
            f.S = new FileStream(f.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess); f.Length = f.S.Length;
            try
            {
                var z = new ZipReader(f.S, ExternalFormat.Allowed, false, ExternalFormat.Limits);
                foreach (var e in z.Entries) f.At[e.Name] = new Located { Name = e.Name, HeaderOffset = e.HeaderOffset, DataOffset = e.DataOffset, CompressedSize = e.CompressedSize, Size = e.Size, Method = e.Method, Crc = e.Crc, Flags = e.Flags, Header = z.LocalHeaderBytes(e), Zip64Local = e.Zip64Local };
                f.IndexIntact = true; f.LocatedBy = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.file_s_table_of_contents_its");
            }
            catch (Exception ex) when (ex is ZipFormatException || ex is IOException) { f.IndexProblem = ex.Message; f.Walk(); }
            f.ReadRecords();
            return f;
        }

        public void Dispose() { S?.Dispose(); S = null; }

        internal byte[] ReadUpTo(long pos, long n)
        {
            if (pos < 0 || pos >= Length || n <= 0) return new byte[0];
            var b = new byte[(int)Math.Min(n, Length - pos)]; S.Position = pos; int got = 0;
            while (got < b.Length) { int r = S.Read(b, got, b.Length - got); if (r <= 0) break; got += r; }
            if (got < b.Length) Array.Resize(ref b, got);
            return b;
        }

        void Walk()
        {
            long pos = 0; var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (pos + 30 <= Length && At.Count < 4_000_000)
            {
                var h = ReadUpTo(pos, 30); if (h.Length < 30 || BitConverter.ToUInt32(h, 0) != 0x04034b50) break;
                int nl = BitConverter.ToUInt16(h, 26), xl = BitConverter.ToUInt16(h, 28); if (nl == 0 || nl > 64 || xl > 64) break;
                var rest = ReadUpTo(pos + 30, nl + xl); if (rest.Length < nl + xl) break;
                var name = Encoding.ASCII.GetString(rest, 0, nl); if (!ExternalFormat.Allowed(name) || !seen.Add(name)) break;
                long cs = BitConverter.ToUInt32(h, 18), us = BitConverter.ToUInt32(h, 22); bool z64 = false;
                for (int p = nl; p + 4 <= nl + xl;) { int tag = BitConverter.ToUInt16(rest, p), sz = BitConverter.ToUInt16(rest, p + 2); if (tag == 1 && sz >= 16) { us = BitConverter.ToInt64(rest, p + 4); cs = BitConverter.ToInt64(rest, p + 12); z64 = true; } p += 4 + sz; }
                ushort method = BitConverter.ToUInt16(h, 8);
                if (cs < 0 || us < 0 || cs == 0xFFFFFFFF || (method != 0 && method != 8) || method == 0 && cs != us) break;
                var L = new Located { Name = name, HeaderOffset = pos, DataOffset = pos + 30 + nl + xl, CompressedSize = cs, Size = us, Method = method, Crc = BitConverter.ToUInt32(h, 14), Flags = BitConverter.ToUInt16(h, 6), Header = h.Concat(rest).ToArray(), Zip64Local = z64 };
                At[name] = L; pos = L.DataEnd;
                if (name == ExternalFormat.ManifestName) break;
            }
            LocatedBy = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.walk_through_the_part_headers_from");
        }

        internal byte[] Content(Located L, out string why)
        {
            why = null;
            if (L.CompressedSize > Json.MaxText * 2L || L.Size > Json.MaxText) { why = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.it_is_larger_than_its_kind"); return null; }
            var raw = ReadUpTo(L.DataOffset, L.CompressedSize); if (raw.Length != L.CompressedSize) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.file_ends_inside_it"); return null; }
            byte[] b = raw;
            if (L.Method == 8) { try { using (var d = new DeflateStream(new MemoryStream(raw), CompressionMode.Decompress)) { var m = new MemoryStream(); d.CopyTo(m); b = m.ToArray(); } } catch (InvalidDataException) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_cannot_be_unpacked"); return null; } }
            var c = new Crc32(); c.Update(b, 0, b.Length); if (b.Length != L.Size || c.Value != L.Crc) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_is_damaged_its_crc_32"); return null; }
            return b;
        }

        void ReadRecords()
        {
            if (At.TryGetValue(ExternalFormat.ManifestName, out var me))
            {
                var b = Content(me, out var why);
                if (b == null) ManifestProblem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.manifest_cannot_be_used", "why", why);
                else
                {
                    try { var m = Json.Parse(new UTF8Encoding(false, true).GetString(b)); if (m.S("format") == ExternalFormat.Format && m.S("schema") == ExternalFormat.Schema) { Manifest = m; ManifestRaw = ReadUpTo(me.DataOffset, me.CompressedSize); ManifestHeader = me.Header; } else ManifestProblem = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.manifest_is_not_a_usb_and"); }
                    catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is DecoderFallbackException) { ManifestProblem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.manifest_is_not_readable"); }
                }
            }
            else ManifestProblem = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.manifest_the_list_of_contents_at");
            foreach (var kv in At.Where(x => ExternalFormat.IsMap(x.Key)))
            {
                var b = Content(kv.Value, out _); if (b == null) continue;
                var m = StorageMap.Parse(b, out _); if (m == null || Maps.ContainsKey(m.Index)) continue;
                Maps[m.Index] = m; MapBytes[m.Index] = b;
            }
        }

        /// <summary>the SHA-256 of each 1,048,576-byte piece of [from, from+len) as it is in this file (null where the file ends first)</summary>
        internal string[] Pieces(long from, long len, Func<bool> cancelled)
        {
            int n = RepairMap.ChunkCount(len); var r = new string[n]; var buf = new byte[ExternalFormat.ChunkSize];
            using (var h = FastHash.Sha256())
                for (int i = 0; i < n; i++)
                {
                    if (cancelled != null && cancelled()) throw new OperationCanceledException();
                    long off = from + (long)i * ExternalFormat.ChunkSize; int want = (int)Math.Min(ExternalFormat.ChunkSize, len - (long)i * ExternalFormat.ChunkSize);
                    if (off + want > Length) break;
                    S.Position = off; int got = 0; while (got < want) { int k = S.Read(buf, got, want - got); if (k <= 0) break; got += k; }
                    if (got < want) break;
                    r[i] = Hex.Of(h.ComputeHash(buf, 0, want));
                }
            return r;
        }
    }

    /// <summary>The records trusted for one backup, from one or more copies of it: the manifest, every map, every member's record.</summary>
    public sealed class StorageRecords
    {
        public string BackupId, Problem; public Dictionary<string, object> Manifest; public StorageFile ManifestFrom;
        public readonly Dictionary<int, (byte[] bytes, StorageMap map)> Maps = new Dictionary<int, (byte[], StorageMap)>();
        public readonly List<MapMember> Members = new List<MapMember>();
        public List<Dictionary<string, object>> Listings => (Manifest?.A("maps") ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
        public ushort DosTime, DosDate;

        public static StorageRecords Build(IList<StorageFile> copies)
        {
            var t = new StorageRecords();
            var ids = copies.Select(c => c.BackupId).Where(x => x != null).Distinct().ToList();
            if (ids.Count == 0) { t.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.no_trustworthy_list_of_this_backup", "list", string.Join(" ", copies.Select(c => c.Label + ": " + (c.ManifestProblem ?? global::CcsBackup.L10n.Msg.T("workbench.storage_repair.no_readable_map")) + "."))); return t; }
            if (ids.Count > 1) { t.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.files_given_are_not_copies_of"); return t; }
            t.BackupId = ids[0];
            var mans = copies.Where(c => c.Manifest != null).ToList();
            if (mans.Select(c => Hex.Of(SHA256.Create().ComputeHash(c.ManifestRaw))).Distinct().Count() > 1) { t.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.copies_manifests_differ_so_they_are"); return t; }
            if (mans.Count > 0) { t.Manifest = mans[0].Manifest; t.ManifestFrom = mans[0]; }
            foreach (var c in copies)
                foreach (var kv in c.Maps)
                {
                    if (kv.Value.BackupId != t.BackupId) continue;
                    if (t.Maps.TryGetValue(kv.Key, out var have)) { if (!have.bytes.SequenceEqual(c.MapBytes[kv.Key])) { t.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.two_copies_of_map_differ_nothing", "key", kv.Key.ToString()); return t; } continue; }
                    t.Maps[kv.Key] = (c.MapBytes[kv.Key], kv.Value);
                }
            if (t.Manifest != null)
                foreach (var l in t.Listings)
                    if (t.Maps.TryGetValue((int)l.L("map"), out var m)) using (var h = SHA256.Create()) if (Hex.Of(h.ComputeHash(m.bytes)) != l.S("sha256")) { t.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.map_does_not_match_the_checksum"); return t; }
            foreach (var m in t.Maps.OrderBy(x => x.Key)) t.Members.AddRange(m.Value.map.Members);
            var first = t.Maps.Values.Select(x => x.map).FirstOrDefault(); if (first != null) { t.DosTime = first.DosTime; t.DosDate = first.DosDate; }
            return t;
        }

        public MapMember Find(string path) => Members.FirstOrDefault(m => m.Path == path);
    }

    public static class StorageRepair
    {
        // ------------------------------------------------------------------ recovery data and the second copy (the shared code)
        public static ParityResult Protect(string backup, int percent, Action<string, long, long> progress = null, Func<bool> cancelled = null)
        {
            if (!ExternalFormat.Is(backup)) return new ParityResult { Text = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.this_file_is_not_a_usb") };
            if (cancelled != null && cancelled()) return new ParityResult { Text = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.canceled_no_recovery_data_was_made") };
            return Parity.Protect(backup, percent, progress, CancellationToken.None);
        }
        public static ParityResult CheckParity(string backup, Action<string, long, long> progress = null) => Parity.Check(backup, progress);
        public static ParityResult RebuildFromParity(string backup, Action<string, long, long> progress = null) => Parity.Rebuild(backup, progress);
        public static RepairResult MakeSecondCopy(string backup, string folder, RepairOptions opt = null) => SecondCopy.Make(backup, folder, opt);

        // ------------------------------------------------------------------ the rebuild
        sealed class Part { public string Name; public byte[] Literal; public StorageFile From; public long Offset, Length; public string Expect; }

        /// <summary>A new, complete backup file in outputFolder from the damaged copies of one backup and other backups of the same storage
        /// (donors). Everything given is only read; nothing is written unless every byte has a source with its recorded checksum.</summary>
        public static RepairResult Rebuild(IList<string> copies, IList<string> donors, string outputFolder, RepairOptions opt = null)
        {
            opt = opt ?? new RepairOptions();
            var rep = new RepairReport("storage-repair", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.repair_a_damaged_usb_and_sd")); var res = new RepairResult { Report = rep };
            var files = new List<StorageFile>(); var dons = new List<StorageFile>(); string partial = null;
            var before = new Dictionary<string, (long, DateTime)>(StringComparer.OrdinalIgnoreCase);
            RepairResult End(string outcome, string summary)
            {
                rep.Outcome = res.Outcome = outcome; rep.Summary = summary; rep.FinishedUtc = DateTime.UtcNow;
                foreach (var f in files.Concat(dons)) f.Dispose();
                foreach (var kv in before) { var fi = new FileInfo(kv.Key); rep.Originals.Add(new JObj { { "file", kv.Key }, { "unchanged", fi.Exists && fi.Length == kv.Value.Item1 && fi.LastWriteTimeUtc == kv.Value.Item2 } }); }
                if (partial != null && File.Exists(partial)) { try { File.Delete(partial); } catch (IOException ex) { rep.Errors.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.unfinished_file_could_not_be_removed", "error", ex.Message)); } }
                if (opt.SaveReport && outcome != "canceled" && outputFolder != null && copies?.Count > 0)
                    try { (res.ReportJson, res.ReportText) = rep.Save(outputFolder, System.IO.Path.GetFileNameWithoutExtension(copies[0]) + " (repair report " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ")"); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { rep.Errors.Add(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.report_could_not_be_saved", "error", ex.Message)); }
                return res;
            }
            try
            {
                if (copies == null || copies.Count == 0) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_backup_file_was_given"));
                var all = copies.Concat(donors ?? new string[0]).Select(System.IO.Path.GetFullPath).ToList();
                if (all.Distinct(StringComparer.OrdinalIgnoreCase).Count() != all.Count) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.same_file_was_given_twice"));
                foreach (var p in all) if (!File.Exists(p)) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.file_was_not_found", "file", p));
                if (string.IsNullOrEmpty(outputFolder)) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_folder_was_chosen_for_the"));
                Directory.CreateDirectory(outputFolder);
                foreach (var p in all) { var fi = new FileInfo(p); before[p] = (fi.Length, fi.LastWriteTimeUtc); }
                for (int i = 0; i < copies.Count; i++) files.Add(StorageFile.Open(copies[i], i == 0 ? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.damaged_backup_file") : global::CcsBackup.L10n.Msg.T("workbench.storage_repair.its_copy", "file", System.IO.Path.GetFileName(copies[i]))));
                var t = StorageRecords.Build(files);
                rep.Original = Identity(files[0], t);
                foreach (var f in files.Skip(1)) rep.Others.Add(Identity(f, t));
                if (t.Problem != null) { rep.Lost(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.whole_backup"), t.Problem); return End(t.BackupId == null ? "not-repaired" : "refused", t.Problem); }
                {
                    var v0 = StorageVerifier.Verify(files[0].Path, null, opt.Cancelled, (d, n) => opt.Say("examine", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_the_backup_file"), d, n));
                    if (v0.Ok) return End("not-needed", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.backup_file_is_not_damaged_it"));
                }
                if (t.Manifest == null) { rep.Lost(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.manifest"), global::CcsBackup.L10n.Msg.T("workbench.storage_repair.it_is_damaged_or_missing_in")); rep.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.salvage_can_still_export_every_file")); return End("not-repaired", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.backup_could_not_be_repaired_its")); }
                var keys = files[0].SourceKeys;
                foreach (var d in donors ?? new string[0])
                {
                    var df = StorageFile.Open(d, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.another_backup", "file", System.IO.Path.GetFileName(d)));
                    if (df.Manifest == null) { rep.Skip(df.Label, global::CcsBackup.L10n.Msg.T("workbench.storage_repair.its_own_manifest_is_not_readable")); df.Dispose(); continue; }
                    if (df.BackupId == t.BackupId) df.Label = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.another_copy_of_the_same_backup", "file", System.IO.Path.GetFileName(d));
                    else if (!df.SourceKeys.Overlaps(keys)) { rep.Skip(df.Label, global::CcsBackup.L10n.Msg.T("workbench.storage_repair.it_is_a_backup_of_other")); df.Dispose(); continue; }
                    dons.Add(df);
                }
                rep.Methods.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.backup_s_own_records_were_used"));
                rep.Methods.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.each_1_048_576_byte_piece"));
                // which maps are missing in every file given
                foreach (var l in t.Listings.Where(l => !l.B("copy")))
                    if (!t.Maps.ContainsKey((int)l.L("map"))) rep.Lost(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.map_the_records_of_part_of", "map", (l.L("map")).ToString()), global::CcsBackup.L10n.Msg.T("workbench.storage_repair.it_and_its_copy_are_damaged"));
                if (rep.Unrecoverable.Count > 0) return End("not-repaired", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.backup_could_not_be_repaired_some"));
                // every piece's sources: the copies at the recorded places, then donors' pieces by checksum
                long total = files.Concat(dons).Sum(f => f.Length), seen = 0;
                var have = new Dictionary<string, (StorageFile f, long off)>(StringComparer.Ordinal);
                foreach (var d in dons)
                    foreach (var L in d.At.Values.Where(x => ExternalFormat.IsPayload(x.Name)))
                    {
                        var ps = d.Pieces(L.DataOffset, L.CompressedSize, opt.Cancelled); seen += L.CompressedSize; opt.Say("examine", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking", "label", d.Label), seen, total);
                        for (int i = 0; i < ps.Length; i++) if (ps[i] != null) { long len = Math.Min(ExternalFormat.ChunkSize, L.CompressedSize - (long)i * ExternalFormat.ChunkSize); var key = ps[i] + ":" + len; if (!have.ContainsKey(key)) have[key] = (d, L.DataOffset + (long)i * ExternalFormat.ChunkSize); }
                    }
                var parts = new List<Part>(); var entries = new List<ZipEntryInfo>(); long pos = 0; int fromDonor = 0, fromCopies = 0;
                var layout = t.Members.Select(m => (m.HeaderOffset, kind: "member", m, l: (Dictionary<string, object>)null))
                    .Concat(t.Listings.Select(l => (HeaderOffset: l.L("header_offset"), kind: "map", m: (MapMember)null, l))).OrderBy(x => x.HeaderOffset).ToList();
                var copyPieces = new Dictionary<(StorageFile, string), string[]>();
                foreach (var x in layout)
                {
                    if (opt.Cancelled()) throw new OperationCanceledException();
                    if (x.HeaderOffset != pos) { rep.Lost(x.kind == "map" ? x.l.S("path") : x.m.Path, global::CcsBackup.L10n.Msg.T("workbench.storage_repair.its_recorded_place_cannot_be_reproduced")); break; }
                    if (x.kind == "map")
                    {
                        var (bytes, _) = t.Maps[(int)x.l.L("map")]; var crc = new Crc32(); crc.Update(bytes, 0, bytes.Length);
                        var e = new ZipEntryInfo { Name = x.l.S("path"), Method = 0, Crc = crc.Value, Size = bytes.Length, CompressedSize = bytes.Length, Flags = 0x0800, ExternalAttributes = ZipWriter.UnixRegular0644, MadeBy = ZipWriter.WriterMadeBy, Zip64Local = true, HeaderOffset = pos };
                        var h = ZipWriter.LocalHeader(e, t.DosTime, t.DosDate); e.DataOffset = pos + h.Length;
                        parts.Add(new Part { Name = e.Name, Literal = h }); parts.Add(new Part { Name = e.Name, Literal = bytes }); entries.Add(e); pos = e.DataOffset + bytes.Length; continue;
                    }
                    var m = x.m; var hb = FromHex(m.LocalHeader);
                    var me = new ZipEntryInfo { Name = m.Path, Method = (ushort)m.Method, Crc = m.Crc, Size = m.Size, CompressedSize = m.CompressedSize, Flags = 0x0800, ExternalAttributes = ZipWriter.UnixRegular0644, MadeBy = ZipWriter.WriterMadeBy, Zip64Local = true, HeaderOffset = pos, DataOffset = pos + hb.Length };
                    if (me.DataOffset != m.DataOffset) { rep.Lost(m.Path, global::CcsBackup.L10n.Msg.T("workbench.storage_repair.its_recorded_header_does_not_fit")); break; }
                    parts.Add(new Part { Name = m.Path, Literal = hb }); entries.Add(me);
                    for (int i = 0; i < m.Chunks.Count; i++)
                    {
                        long off = (long)i * ExternalFormat.ChunkSize, len = Math.Min(ExternalFormat.ChunkSize, m.CompressedSize - off);
                        Part p = null;
                        foreach (var f in files)
                        {
                            if (!copyPieces.TryGetValue((f, m.Path), out var ps)) { ps = f.Pieces(m.DataOffset, m.CompressedSize, opt.Cancelled); copyPieces[(f, m.Path)] = ps; seen += m.CompressedSize; opt.Say("examine", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.checking_the_damaged_backup"), seen, total); }
                            if (i < ps.Length && ps[i] == m.Chunks[i]) { p = new Part { Name = m.Path, From = f, Offset = m.DataOffset + off, Length = len, Expect = m.Chunks[i] }; if (f != files[0]) fromCopies++; break; }
                        }
                        if (p == null && have.TryGetValue(m.Chunks[i] + ":" + len, out var dh)) { p = new Part { Name = m.Path, From = dh.f, Offset = dh.off, Length = len, Expect = m.Chunks[i] }; fromDonor++; }
                        if (p == null) { rep.Lost(m.Path + ", piece " + (i + 1) + " of " + m.Chunks.Count, global::CcsBackup.L10n.Msg.T("workbench.storage_repair.no_file_given_holds_this_piece"), m.DataOffset + off, m.DataOffset + off + len); continue; }
                        parts.Add(p);
                    }
                    foreach (var f in files) copyPieces.Remove((f, m.Path));
                    pos = me.DataOffset + m.CompressedSize;
                }
                if (rep.Unrecoverable.Count > 0)
                {
                    rep.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.no_file_was_made_a_backup"));
                    return End("not-repaired", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.backup_could_not_be_repaired_pieces", "unrecoverable_count", rep.Unrecoverable.Count.ToString()));
                }
                // the manifest, as it is in a copy where it is intact
                var mf = t.ManifestFrom; var mh = mf.ManifestHeader; var mraw = mf.ManifestRaw;
                var ml = mf.At[ExternalFormat.ManifestName];
                var mze = new ZipEntryInfo { Name = ExternalFormat.ManifestName, Method = (ushort)ml.Method, Crc = ml.Crc, Size = ml.Size, CompressedSize = ml.CompressedSize, Flags = 0x0800, ExternalAttributes = ZipWriter.UnixRegular0644, MadeBy = ZipWriter.WriterMadeBy, Zip64Local = true, HeaderOffset = pos, DataOffset = pos + mh.Length };
                parts.Add(new Part { Name = mze.Name, Literal = mh }); parts.Add(new Part { Name = mze.Name, Literal = mraw }); entries.Add(mze); long length = mze.DataOffset + mraw.Length;
                // write, check, publish
                var stem = System.IO.Path.GetFileNameWithoutExtension(copies[0]) + " (repaired " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ")";
                partial = CaptureEngine.Unique(outputFolder, stem, ExternalFormat.Partial);
                using (var o = Durable.CreateNew(partial))
                {
                    var buf = new byte[Streams.Buffer]; long done = 0;
                    foreach (var p in parts)
                    {
                        if (opt.Cancelled()) throw new OperationCanceledException();
                        if (p.Literal != null) { o.Write(p.Literal, 0, p.Literal.Length); done += p.Literal.Length; continue; }
                        using (var sha = FastHash.Sha256())
                        {
                            p.From.S.Position = p.Offset; long left = p.Length;
                            while (left > 0) { int n = p.From.S.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (n <= 0) throw new RepairException(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.ended_early_while_it_was_read", "label", p.From.Label)); sha.TransformBlock(buf, 0, n, null, 0); o.Write(buf, 0, n); left -= n; done += n; opt.Say("write", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.writing_the_repaired_backup"), done, length); }
                            sha.TransformFinalBlock(new byte[0], 0, 0);
                            if (Hex.Of(sha.Hash) != p.Expect) throw new RepairException(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.changed_while_it_was_read_nothing", "label", p.From.Label, "name", p.Name));
                        }
                    }
                    if (o.Position != length) throw new RepairException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.repaired_file_came_out_at_an"));
                    ZipWriter.WriteDirectory(o, entries, t.DosTime, t.DosDate, true); Durable.Flush(o);
                }
                opt.Say("verify", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_the_repaired_backup"));
                var v = StorageVerifier.Verify(partial, t.Members.ToDictionary(m => m.Path, m => m.Sha256), opt.Cancelled, (d, n) => opt.Say("verify", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_the_repaired_backup"), d, n));
                if (!v.Ok) { rep.Errors.AddRange(v.Problems); return End("failed", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.repaired_file_did_not_pass_the", "problems", v.Problems[0])); }
                var final = partial.Substring(0, partial.Length - ".partial".Length);
                Durable.Publish(partial, final); partial = null; res.OutputPath = final; res.RestorePoint = true;
                bool? identical = opt.RecordedSha256 == null ? (bool?)null : v.ArchiveSha256 == opt.RecordedSha256;
                if (fromCopies > 0) rep.Repair(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.pieces_of_the_backup"), global::CcsBackup.L10n.Msg.T("workbench.storage_repair.piece_s_taken_from_its_other", "from_copies", fromCopies));
                if (fromDonor > 0) rep.Repair(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.pieces_of_the_backup"), global::CcsBackup.L10n.Msg.T("workbench.storage_repair.piece_s_taken_from_other_backups", "from_donor", fromDonor));
                if (!files[0].IndexIntact) rep.Repair(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.table_of_contents_zip_index"), global::CcsBackup.L10n.Msg.T("workbench.storage_repair.written_again_by_workbench_s_zip"));
                rep.Output = new JObj { { "path", final }, { "bytes", v.Bytes }, { "sha256", v.ArchiveSha256 }, { "backup_id", t.BackupId }, { "identical_to_original", identical },
                    { "checked", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.it_passed_the_full_check_from") },
                    { "container", identical == true ? global::CcsBackup.L10n.Msg.T("workbench.storage_repair.it_is_byte_for_byte_the") : global::CcsBackup.L10n.Msg.T("workbench.storage_repair.every_part_matches_its_recorded_checksum", "identical", (identical == false ? "yes" : "no")) } };
                rep.Unknowns.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.what_damaged_the_original_file_a"));
                rep.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.damaged_file_is_unchanged_and_still"));
                return End("repaired", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.repaired_backup_file_was_made_and", "file", System.IO.Path.GetFileName(final)));
            }
            catch (OperationCanceledException) { rep.Canceled = true; return End("canceled", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.canceled_nothing_was_kept_and_the")); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is RepairException)
            { rep.Errors.Add(ex.Message); return End("failed", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.repair_stopped_nothing_was_kept_and", "error", ex.Message)); }
        }

        static byte[] FromHex(string h) { var b = new byte[h.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(2 * i, 2), 16); return b; }

        static JObj Identity(StorageFile f, StorageRecords t) => new JObj
        {
            { "role", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.storage_backup") }, { "label", f.Label }, { "file", System.IO.Path.GetFileName(f.Path) }, { "folder", System.IO.Path.GetDirectoryName(f.Path) }, { "bytes", f.Length },
            { "backup_id", f.BackupId ?? t?.BackupId }, { "located_by", f.LocatedBy }, { "condition", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.its_table_of_contents_is_damaged", "form", (f.IndexIntact ? "yes" : "no") + "_" + (f.Manifest == null ? "yes" : "no"), "index_problem", !(f.IndexIntact) ? (object)(f.IndexProblem) : null, "located_by", !(f.IndexIntact) ? (object)(f.LocatedBy) : null, "manifest_problem", (f.Manifest == null) ? (object)(f.ManifestProblem) : null) },
        };

        // ------------------------------------------------------------------ salvage
        public sealed class SalvageFile { public string Source, Path, Status, Trust, Sha256; public long Size; internal Func<Stream, bool> Copy; public string ExportedTo; }

        /// <summary>Every file of the damaged backup (and its copies) whose bytes still have the SHA-256 its surviving list recorded, ready to
        /// export; what cannot be checked is listed with the reason. Reads only. Dispose the files afterwards (Export does).</summary>
        public static (List<SalvageFile> files, List<string> notes, List<StorageFile> open, StorageRecords records) Survey(IList<string> copies, Func<bool> cancelled = null)
        {
            var open = copies.Select((p, i) => StorageFile.Open(p, i == 0 ? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.damaged_backup_file") : "copy " + (i + 1))).ToList();
            var t = StorageRecords.Build(open); var notes = new List<string>(); var list = new List<SalvageFile>();
            if (t.Problem != null) { notes.Add(t.Problem); return (list, notes, open, t); }
            // a member read piece by piece from the first file where each piece matches (else not readable)
            byte[] Member(MapMember m)
            {
                if (m.CompressedSize > Json.MaxText * 2L) return null;
                var o = new MemoryStream();
                for (int i = 0; i < m.Chunks.Count; i++)
                {
                    long off = (long)i * ExternalFormat.ChunkSize; int len = (int)Math.Min(ExternalFormat.ChunkSize, m.CompressedSize - off); byte[] good = null;
                    foreach (var f in open) { var b = f.ReadUpTo(m.DataOffset + off, len); if (b.Length == len) using (var h = FastHash.Sha256()) if (Hex.Of(h.ComputeHash(b)) == m.Chunks[i]) { good = b; break; } }
                    if (good == null) return null; o.Write(good, 0, good.Length);
                }
                var raw = o.ToArray(); if (m.Method == 0) return raw;
                try { using (var d = new DeflateStream(new MemoryStream(raw), CompressionMode.Decompress)) { var x = new MemoryStream(); d.CopyTo(x); return x.ToArray(); } } catch (InvalidDataException) { return null; }
            }
            var patchedCache = new Dictionary<string, PatchedMember>(StringComparer.Ordinal);
            PatchedMember Patched(MapMember m) { if (!patchedCache.TryGetValue(m.Path, out var x)) patchedCache[m.Path] = x = new PatchedMember(m, open); return x; }
            foreach (var m in t.Members.Where(x => x.Path.Contains("/inventory/")))
            {
                var b = Member(m); if (b == null) { notes.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.list_is_damaged_in_every_file", "path", m.Path)); continue; }
                Dictionary<string, object> d; try { d = Json.Parse(new UTF8Encoding(false, true).GetString(b)); } catch (Exception) { notes.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.list_is_not_readable", "path", m.Path)); continue; }
                var src = d.S("source");
                foreach (var r in (d.A("entries") ?? new List<object>()).OfType<Dictionary<string, object>>().Where(x => x.S("type") == "file"))
                {
                    var sf = new SalvageFile { Source = src, Path = r.S("path"), Size = r.L("size"), Sha256 = r.S("sha256") };
                    if (!StorageVerifier.SafePath(sf.Path)) continue;
                    if (r.S("state") != "ok") { sf.Status = "not-exportable"; sf.Trust = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_was_not_copied_unchanged_when", "problem", r.S("problem") ?? r.S("state")); list.Add(sf); continue; }
                    var pm = t.Find(r.S("member")); long off = r.L("offset");
                    if (pm == null || off < 0 || off + sf.Size > pm.Size || pm.Method != 0) { sf.Status = "not-found"; sf.Trust = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.its_place_in_the_backup_is"); list.Add(sf); continue; }
                    sf.Copy = sink => { var s = Patched(pm); s.Position = off; var h = new HashingSink(sink, null, cancelled); Streams.Copy(s, h, sf.Size, cancelled); h.Finish(); return h.Sha256 == sf.Sha256; };
                    sf.Status = "check"; sf.Trust = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.its_sha_256_recorded_in_the", "path", m.Path);
                    list.Add(sf);
                }
            }
            foreach (var lm in t.Members.Where(x => x.Path.EndsWith("/index/layout.json", StringComparison.Ordinal)))
            {
                var src = ExternalFormat.SourceOf(lm.Path); var b = Member(lm);
                if (b == null) { notes.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.layout_record_of_the_drive_image", "src", src)); continue; }
                var lay = Json.Parse(new UTF8Encoding(false, true).GetString(b)); long R = lay.L("region_size"), bytes = lay.L("bytes");
                var regs = Enumerable.Range(1, (int)lay.L("regions")).Select(i => t.Find(ExternalFormat.Region(src, i))).ToList();
                if (regs.Any(x => x == null)) { notes.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.drive_image_is_missing_region_records", "src", src)); continue; }
                PatchedRegions patched = null;
                foreach (var im in t.Members.Where(x => ExternalFormat.SourceOf(x.Path) == src && x.Path.Contains("/index/files-")))
                {
                    var ib = Member(im); if (ib == null) { notes.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.index_is_damaged_in_every_file", "path", im.Path)); continue; }
                    var d = Json.Parse(new UTF8Encoding(false, true).GetString(ib));
                    foreach (var r in (d.A("entries") ?? new List<object>()).OfType<Dictionary<string, object>>().Where(x => x.S("type") == "file"))
                    {
                        var sf = new SalvageFile { Source = src, Path = "/partition " + r.L("partition") + r.S("path"), Size = r.L("size"), Sha256 = r.S("sha256") };
                        if (!StorageVerifier.SafePath(r.S("path"))) continue;
                        if (r.S("problem") != null || sf.Sha256 == null) { sf.Status = "not-exportable"; sf.Trust = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_could_not_be_read_when"); list.Add(sf); continue; }
                        var ext = (r.A("extents") ?? new List<object>()).Select(x => ((IEnumerable<object>)x).Select(Convert.ToInt64).ToArray()).ToList();
                        sf.Copy = sink =>
                        {
                            if (patched == null) patched = new PatchedRegions(regs, R, open);
                            {
                                var view = new RegionView(patched, R, regs.Select((x, i) => (long)i * R).ToList(), bytes);
                                var h = new HashingSink(sink, null, cancelled); var zero = new byte[65536];
                                foreach (var e in ext) { if (e[0] < 0) { for (long left = e[1]; left > 0;) { int n = (int)Math.Min(zero.Length, left); h.Write(zero, 0, n); left -= n; } } else { view.Position = e[0]; Streams.Copy(view, h, e[1], cancelled); } }
                                h.Finish(); return h.Sha256 == sf.Sha256;
                            }
                        };
                        sf.Status = "check"; sf.Trust = global::CcsBackup.L10n.Msg.T("workbench.storage_repair.its_sha_256_recorded_in_the_backup_s", "path", im.Path);
                        list.Add(sf);
                    }
                }
            }
            return (list, notes, open, t);
        }

        /// <summary>Exports every file that still matches its recorded SHA-256 into a NEW folder "&lt;backup&gt; (salvaged files &lt;date&gt;)" under
        /// outputParent (each written as .partial, checked while it is written, then renamed); never a backup. The files given stay unchanged.</summary>
        public static RepairResult Salvage(IList<string> copies, string outputParent, RepairOptions opt = null)
        {
            opt = opt ?? new RepairOptions();
            var rep = new RepairReport("storage-salvage", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.export_what_can_still_be_trusted")); var res = new RepairResult { Report = rep };
            string folder = null;
            var (files, notes, open, t) = Survey(copies, opt.Cancelled);
            try
            {
                foreach (var n in notes) rep.Notes.Add(n);
                if (t.Problem != null) { rep.Lost(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.whole_backup"), t.Problem); return Done("not-repaired", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_can_be_exported", "problem", t.Problem)); }
                if (string.IsNullOrEmpty(outputParent)) return Done("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_folder_was_chosen_for_the_exported_files"));
                Directory.CreateDirectory(outputParent);
                var stem = System.IO.Path.GetFileNameWithoutExtension(copies[0]) + " (salvaged files " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ")";
                for (int i = 1; i < 1000 && folder == null; i++) { var c = System.IO.Path.Combine(outputParent, stem + (i == 1 ? "" : " (" + i + ")")); if (!Directory.Exists(c) && !File.Exists(c)) folder = c; }
                Directory.CreateDirectory(folder); res.OutputPath = folder;
                long bytes = 0; int ok = 0;
                foreach (var f in files)
                {
                    if (opt.Cancelled()) throw new OperationCanceledException();
                    if (f.Copy == null) { rep.Lost(f.Source + f.Path, f.Status.Replace('-', ' ') + ": " + f.Trust); continue; }
                    var dest = System.IO.Path.Combine(new[] { folder, f.Source }.Concat(f.Path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Select(x => Words.Component(x))).ToArray());
                    if (!System.IO.Path.GetFullPath(dest).StartsWith(System.IO.Path.GetFullPath(folder) + "\\", StringComparison.OrdinalIgnoreCase)) { rep.Lost(f.Path, global::CcsBackup.L10n.Msg.T("workbench.storage_repair.its_name_would_land_outside_the")); continue; }
                    for (int n = 2; File.Exists(NativeFiles.Long(dest)) || File.Exists(NativeFiles.Long(dest + ".partial")); n++) dest = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(dest), System.IO.Path.GetFileNameWithoutExtension(dest) + " (" + n + ")" + System.IO.Path.GetExtension(dest));
                    bool match; string ioProblem = null; var tmp = NativeFiles.Long(dest + ".partial");   // long paths: a deep folder of a drive stays exportable
                    try { Directory.CreateDirectory(NativeFiles.Long(System.IO.Path.GetDirectoryName(dest))); using (var o = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write)) { match = f.Copy(o); o.Flush(true); } }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { match = false; ioProblem = ex.Message; }
                    if (!match) { try { File.Delete(tmp); } catch (Exception) { } f.Status = ioProblem != null ? "not-written" : "damaged"; rep.Lost(f.Source + f.Path, ioProblem != null ? global::CcsBackup.L10n.Msg.T("workbench.storage_repair.it_could_not_be_written_to", "io_problem", ioProblem.TrimEnd('.')) : global::CcsBackup.L10n.Msg.T("workbench.storage_repair.its_bytes_in_the_files_given")); continue; }
                    Durable.Publish(tmp, NativeFiles.Long(dest)); f.ExportedTo = dest; f.Status = "verified"; ok++; bytes += f.Size;
                    rep.Region(f.Source + f.Path, global::CcsBackup.L10n.Msg.T("workbench.storage_repair.backup"), 0, f.Size, f.Trust);
                }
                rep.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.this_folder_is_not_a_backup"));
                rep.Output = new JObj { { "path", folder }, { "bytes", bytes }, { "items", (long)ok }, { "checked", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.every_exported_file_matched_its_recorded") } };
                return Done("salvaged", global::CcsBackup.L10n.Msg.T("workbench.storage_repair.file_s_were_exported_to_could", "value", ok, "size", Units.Gb(bytes), "file", System.IO.Path.GetFileName(folder), "unrecoverable_count", rep.Unrecoverable.Count));
            }
            catch (OperationCanceledException) { rep.Canceled = true; if (folder != null) try { Directory.Delete(folder, true); } catch (IOException) { } res.OutputPath = null; return Done("canceled", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.canceled_the_unfinished_folder_was_removed")); }
            finally { foreach (var f in open) f.Dispose(); }
            RepairResult Done(string outcome, string summary)
            {
                rep.Outcome = res.Outcome = outcome; rep.Summary = summary; rep.FinishedUtc = DateTime.UtcNow;
                if (opt.SaveReport && outcome == "salvaged") try { (res.ReportJson, res.ReportText) = rep.Save(folder, global::CcsBackup.L10n.Msg.T("workbench.storage_repair.salvage_report")); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { rep.Errors.Add(ex.Message); }
                return res;
            }
        }

        /// <summary>a member read as one stream from the files given: each piece from a file where it matches its recorded checksum, else from
        /// the first file as it is (only a recorded per-file checksum decides whether anything read through it is trusted)</summary>
        sealed class PatchedMember : Stream
        {
            readonly MapMember m; readonly IList<StorageFile> files; readonly (StorageFile f, long off)[] at; long pos;
            public PatchedMember(MapMember m, IList<StorageFile> files)
            {
                this.m = m; this.files = files; at = new (StorageFile, long)[m.Chunks.Count];
                for (int i = 0; i < at.Length; i++)
                {
                    long off = m.DataOffset + (long)i * ExternalFormat.ChunkSize; int len = (int)Math.Min(ExternalFormat.ChunkSize, m.CompressedSize - (long)i * ExternalFormat.ChunkSize);
                    var hit = files.FirstOrDefault(f => { var b = f.ReadUpTo(off, len); if (b.Length != len) return false; using (var h = FastHash.Sha256()) return Hex.Of(h.ComputeHash(b)) == m.Chunks[i]; });
                    at[i] = (hit ?? files[0], off);
                }
            }
            public override int Read(byte[] b, int o, int c)
            {
                if (pos >= m.Size || c <= 0) return 0;
                int k = (int)(pos / ExternalFormat.ChunkSize); long within = pos % ExternalFormat.ChunkSize;
                int n = (int)Math.Min(c, Math.Min(ExternalFormat.ChunkSize - within, m.Size - pos));
                var x = at[k]; var got = x.f.ReadUpTo(x.off + within, n); Buffer.BlockCopy(got, 0, b, o, got.Length); if (got.Length < n) Array.Clear(b, o + got.Length, n - got.Length);
                pos += n; return n;
            }
            public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => false;
            public override long Length => m.Size;
            public override long Position { get => pos; set { if (value < 0 || value > m.Size) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.storage_repair.outside_the_member")); pos = value; } }
            public override long Seek(long o, SeekOrigin so) { Position = so == SeekOrigin.Begin ? o : so == SeekOrigin.Current ? pos + o : m.Size + o; return pos; }
            public override void Flush() { }
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }

        /// <summary>the regions of a damaged image as one "file" whose region k starts at k*R (for RegionView), each read through PatchedMember</summary>
        sealed class PatchedRegions : Stream
        {
            readonly PatchedMember[] regs; readonly long R; long pos;
            public PatchedRegions(IList<MapMember> regions, long regionSize, IList<StorageFile> files) { regs = regions.Select(x => new PatchedMember(x, files)).ToArray(); R = regionSize; }
            public override int Read(byte[] b, int o, int c)
            {
                int k = (int)(pos / R); if (k >= regs.Length) return 0;
                regs[k].Position = pos % R; int n = regs[k].Read(b, o, (int)Math.Min(c, R - pos % R)); pos += n; return n;
            }
            public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => false;
            public override long Length => (long)regs.Length * R;
            public override long Position { get => pos; set => pos = value; }
            public override long Seek(long o, SeekOrigin so) { pos = so == SeekOrigin.Begin ? o : so == SeekOrigin.Current ? pos + o : Length + o; return pos; }
            public override void Flush() { }
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
    }
}
