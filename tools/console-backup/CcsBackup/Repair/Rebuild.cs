// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The one way a repair makes a new backup file (ZipIndexRecovery, Merge, Donor): every byte of the new file comes from a place whose
// recorded checksum it matches, or from the backup's own records, and the result must pass the full check (Verifier) before it gets its
// name. Nothing is ever written to a file that was read.
//   Plan    for each part of the backup, in its recorded order: its header (the exact bytes recorded in the repair map; else the header of
//           a copy whose content verifies; else rebuilt by the writer's rule, said so), then its bytes, piece by piece (1,048,576-byte
//           pieces, each from the first file whose piece matches the recorded piece checksum: the damaged file, a copy of the same backup,
//           another backup of the same console only where its piece is byte-identical by checksum), or whole (a part whose checksum,
//           size and stored form match exactly). The early descriptor, when it is damaged in every file, is rebuilt from the chunk map and
//           the manifest and used only when its SHA-256 equals the one the manifest recorded for it (then it is the original bytes). Then
//           the manifest, as it is in a copy where it is intact (it is never rebuilt: its bytes are recorded nowhere else). Anything
//           without such a source is unrecoverable, and then nothing is written at all.
//   Write   <name> (repaired <date>).zip.partial, created new; every piece re-hashed as it is copied (a source that changed since it was
//           checked stops the repair); the table of contents written again by the writer's own rule (ZipWriter.WriteDirectory); flushed.
//   Check   Verifier.VerifyFile from scratch, with every part's recorded SHA-256 as the expected value; then the whole file's SHA-256
//           compared with the original file's recorded one when it is known (byte-for-byte identical, or a new container, said exactly).
//   Publish renamed to .zip, never over a file. Cancel or any failure: the .partial file is deleted; no partial output is left.
using CcsBackup.Archive;
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace CcsBackup.Repair
{
    public sealed class RepairOptions
    {
        public Func<bool> Cancelled = () => false;
        public Action<EngineProgress> Progress = _ => { };
        /// <summary>the original file's SHA-256 and size as recorded when it was made (RecordedIdentity.Find): only to say whether the new
        /// file is byte-for-byte that file. A record never stands in for checking anything.</summary>
        public string RecordedSha256; public long RecordedBytes = -1;
        /// <summary>save the report (JSON and text) next to what was made; a canceled run saves nothing</summary>
        public bool SaveReport = true;
        internal void Say(string phase, string text, long done = 0, long total = 0) => Progress?.Invoke(new EngineProgress { Phase = phase, Text = text, Done = done, Total = total });
    }

    public sealed class RepairResult
    {
        /// <summary>repaired | copied | salvaged | not-needed | not-repaired | refused | canceled | failed</summary>
        public string Outcome;
        public string OutputPath, ReportJson, ReportText; public RepairReport Report; public Verification OutputCheck;
        /// <summary>a complete backup file that passed the full check was made (a repaired backup or a verified copy); never a salvage</summary>
        public bool RestorePoint;
        /// <summary>second copy only: same | different | unknown (the physical drive of the copy and of the backup)</summary>
        public string SameDrive;
        public string Text => Report?.Summary;
    }

    public static class RecordedIdentity
    {
        /// <summary>the SHA-256 and size the backup's record (in the records folder) says its file had when it was made; null when there is
        /// no readable record. History, never proof: used only to compare a repaired file with.</summary>
        public static (string sha256, long bytes)? Find(Settings s, string backupId)
        {
            if (s == null || string.IsNullOrEmpty(backupId) || backupId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            var d = Record.Load(Path.Combine(s.RecordsFolder, "backup-" + backupId + ".json"));
            var p = d?.O("primary"); var sha = p?.S("sha256"); long b = p?.L("bytes") ?? -1;
            if (d?.S("id") != backupId || !Hex.IsHex(sha, 64) || b <= 0) return null;
            return (sha, b);
        }
    }

    internal sealed class Piece
    {
        public BackupFile From; public long Offset, Length; public string Expect; public byte[] Literal; public string Member, How; public int Index = -1;
    }

    internal sealed class RebuildPlan
    {
        public readonly List<Piece> Pieces = new List<Piece>(); public readonly List<ZipEntryInfo> Entries = new List<ZipEntryInfo>();
        public readonly List<string> RebuiltHeaders = new List<string>(), RecordedHeaders = new List<string>(), Regenerated = new List<string>();
        public long Length; public bool Complete = true;
    }

    internal static class Rebuild
    {
        static ushort U16(byte[] b, int o) => (ushort)(b[o] | b[o + 1] << 8);
        static uint U32(byte[] b, int o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);
        static long U64(byte[] b, int o) => (long)U32(b, o) | (long)U32(b, o + 4) << 32;
        internal static byte[] FromHex(string h) { var b = new byte[h.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(2 * i, 2), 16); return b; }
        static string N(long x) => x.ToString("N0", CultureInfo.InvariantCulture);

        /// <summary>a header this repair will write, read back into an index entry (its sizes from the ZIP64 field when it has one)</summary>
        static ZipEntryInfo EntryOf(string name, byte[] h, long at)
        {
            long cs = U32(h, 18), us = U32(h, 22); int nl = U16(h, 26), xl = U16(h, 28); bool z64 = false;
            for (int p = 30 + nl; p + 4 <= 30 + nl + xl;) { int tag = U16(h, p), sz = U16(h, p + 2); if (tag == 1 && sz >= 16 && (cs == 0xFFFFFFFF || us == 0xFFFFFFFF)) { us = U64(h, p + 4); cs = U64(h, p + 12); z64 = true; } p += 4 + sz; }
            return new ZipEntryInfo { Name = name, Method = U16(h, 8), Flags = U16(h, 6), Crc = U32(h, 14), Size = us, CompressedSize = cs, HeaderOffset = at, DataOffset = at + h.Length, ExternalAttributes = ZipWriter.UnixRegular0644, MadeBy = ZipWriter.WriterMadeBy, Zip64Local = z64 };
        }

        /// <summary>every checked member of every file, for parts kept twice (the original kernel) or unchanged in another backup</summary>
        static IEnumerable<(BackupFile f, MemberCheck c)> All(IList<BackupFile> files) => files.SelectMany(f => f.Checks.Values.Where(c => c.At != null).Select(c => (f, c)));

        internal static RebuildPlan Plan(TrustedMap map, IList<BackupFile> copies, IList<BackupFile> donors, RepairReport rep, Func<BackupFile, string> source)
        {
            var plan = new RebuildPlan(); int C = RepairMap.ChunkSize; long pos = 0;
            var everyone = copies.Concat(donors).ToList();
            void Lost(string what, string why, long a = -1, long b = -1) { plan.Complete = false; rep.Lost(what, why, a, b); }
            if (map.Manifest == null) Lost(global::CcsBackup.L10n.Msg.T("workbench.rebuild.manifest_the_backup_s_list_of"), global::CcsBackup.L10n.Msg.T("workbench.rebuild.it_is_damaged_or_missing_in"));
            foreach (var r in map.Members)
            {
                // the early descriptor damaged in every copy: its bytes follow from the other records, and the manifest's SHA-256 proves them
                if (r.Path == BackupFormat.DescriptorName && !copies.Any(f => f.Check(r.Path) is MemberCheck dc && dc.Verified && dc.HeaderOk))
                {
                    var g = RegenerateDescriptor(map, everyone);
                    if (g != null)
                    {
                        plan.Entries.Add(EntryOf(r.Path, g.Value.header, pos));
                        plan.Pieces.Add(new Piece { Literal = g.Value.header, Member = r.Path, How = global::CcsBackup.L10n.Msg.T("workbench.rebuild.rebuilt_from_the_backup_s_other") });
                        plan.Pieces.Add(new Piece { Literal = g.Value.data, Member = r.Path, How = global::CcsBackup.L10n.Msg.T("workbench.rebuild.rebuilt_from_the_backup_s_other") });
                        plan.Regenerated.Add(r.Path); pos += g.Value.header.Length + g.Value.data.Length;
                        continue;
                    }
                }
                // the header
                byte[] header = null; string hhow = null;
                if (r.Map != null) { header = FromHex(r.Map.LocalHeader); hhow = global::CcsBackup.L10n.Msg.T("workbench.rebuild.exact_header_recorded_in_the_backup"); plan.RecordedHeaders.Add(r.Path); }
                else
                {
                    var own = copies.Select(f => (f, c: f.Check(r.Path))).FirstOrDefault(x => x.c != null && x.c.Verified && x.c.HeaderOk);
                    if (own.c != null) { header = own.c.At.Header; hhow = global::CcsBackup.L10n.Msg.T("workbench.rebuild.its_header_in_which_agrees_with", "source", source(own.f)); }
                    else
                    {
                        var any = All(everyone).FirstOrDefault(x => x.c.Verified && x.c.Sha256 == r.Sha256 && x.c.Md5 == r.Md5);
                        if (any.c != null)
                        {
                            header = ZipWriter.LocalHeader(new ZipEntryInfo { Name = r.Path, Method = (ushort)any.c.At.Method, Crc = any.c.Crc, Size = any.c.At.Size, CompressedSize = any.c.At.CompressedSize, Flags = 0x0800, Zip64Local = map.Zip64 }, map.DosTime, map.DosDate);
                            hhow = global::CcsBackup.L10n.Msg.T("workbench.rebuild.rebuilt_by_classic_cart_studio_s"); plan.RebuiltHeaders.Add(r.Path);
                        }
                    }
                }
                if (header == null)
                {
                    Lost(r.Path, global::CcsBackup.L10n.Msg.T("workbench.rebuild.no_file_given_holds_this_part", "sha256", r.Sha256));
                    pos += r.Map != null ? r.Map.DataEnd - r.Map.HeaderOffset : Math.Max(0, r.Size);
                    continue;
                }
                var e = EntryOf(r.Path, header, pos);
                if (r.Map != null && (r.Map.HeaderOffset != pos || e.CompressedSize != r.Map.CompressedSize) && plan.Complete)
                    Lost(r.Path, global::CcsBackup.L10n.Msg.T("workbench.rebuild.its_recorded_place_in_the_file", "offset", N(r.Map.HeaderOffset)));
                if (r.Size >= 0 && e.Size != r.Size) Lost(r.Path, global::CcsBackup.L10n.Msg.T("workbench.rebuild.its_header_and_its_recorded_size"));
                plan.Entries.Add(e);
                plan.Pieces.Add(new Piece { Literal = header, Member = r.Path, How = hhow });
                // the bytes
                var chunks = r.Map?.Chunks;
                if (chunks != null && (chunks.Count > 0 || e.CompressedSize == 0))
                {
                    for (int i = 0; i < chunks.Count; i++)
                    {
                        long off = (long)i * C, len = Math.Min(C, e.CompressedSize - off);
                        Piece p = null;
                        foreach (var f in copies) { var c = f.Check(r.Path); if (c?.PieceOk != null && i < c.PieceOk.Length && c.PieceOk[i]) { p = new Piece { From = f, Offset = c.At.DataOffset + off }; break; } }
                        if (p == null)
                            foreach (var (f, c) in All(everyone))
                            {
                                // the same piece of the same part in another file whose bytes there hash to this part's recorded piece checksum, or
                                // a part kept with exactly this content elsewhere (same checksum, size and stored form)
                                bool samePart = c.Path == r.Path && c.At.Method == e.Method && c.Pieces != null && i < c.Pieces.Length && c.Pieces[i] == chunks[i] && c.At.CompressedSize - off >= len;
                                bool sameContent = c.Verified && c.Sha256 == r.Sha256 && c.At.Method == e.Method && c.At.CompressedSize == e.CompressedSize && c.Pieces != null && i < c.Pieces.Length && c.Pieces[i] == chunks[i];
                                if (samePart || sameContent) { p = new Piece { From = f, Offset = c.At.DataOffset + off, How = c.Path == r.Path ? null : " " + global::CcsBackup.L10n.Msg.T("workbench.rebuild.its_part_which_holds_the_same", "path", c.Path) }; break; }
                            }
                        if (p == null)
                        {
                            bool other = donors.Any(d => d.Check(r.Path) is MemberCheck dc && dc.Pieces != null && i < dc.Pieces.Length && dc.Pieces[i] != null);
                            Lost(r.Path + ", piece " + (i + 1) + " of " + chunks.Count, global::CcsBackup.L10n.Msg.T("workbench.rebuild.no_file_given_holds_this_piece", "other", (other ? "yes" : "no")), pos + header.Length + off, pos + header.Length + off + len);
                            continue;
                        }
                        p.Length = len; p.Expect = chunks[i]; p.Member = r.Path; p.Index = i;
                        plan.Pieces.Add(p);
                    }
                }
                else
                {
                    // no piece checksums recorded (a backup made before the repair map, or the map's own early copy): the whole part, from a file
                    // where it verifies, with the same stored form
                    var w = copies.Select(f => (f, c: f.Check(r.Path))).Where(x => x.c != null).Concat(All(everyone))
                        .FirstOrDefault(x => x.c.Verified && (r.Sha256 == null ? x.c.Path == r.Path : x.c.Sha256 == r.Sha256 && x.c.Md5 == r.Md5) && x.c.At.Method == e.Method && x.c.At.CompressedSize == e.CompressedSize && x.c.At.Size == e.Size);
                    if (w.c == null) Lost(r.Path, global::CcsBackup.L10n.Msg.T("workbench.rebuild.no_file_given_holds_this_part", "sha256", r.Sha256 ?? "unknown"), pos + header.Length, pos + header.Length + e.CompressedSize);
                    else plan.Pieces.Add(new Piece { From = w.f, Offset = w.c.At.DataOffset, Length = e.CompressedSize, Expect = w.c.RawSha256, Member = r.Path, How = w.c.Path == r.Path ? null : " " + global::CcsBackup.L10n.Msg.T("workbench.rebuild.its_part_which_holds_the_same", "path", w.c.Path) });
                }
                pos += header.Length + e.CompressedSize;
            }
            if (map.Manifest != null)
            {
                var L = map.ManifestFrom.At[BackupFormat.ManifestName];
                var e = EntryOf(BackupFormat.ManifestName, L.Header, pos);
                plan.Entries.Add(e);
                plan.Pieces.Add(new Piece { Literal = L.Header, Member = BackupFormat.ManifestName, How = global::CcsBackup.L10n.Msg.T("workbench.rebuild.its_header_in", "source", source(map.ManifestFrom)) });
                plan.Pieces.Add(new Piece { Literal = map.ManifestFrom.ManifestRaw, Member = BackupFormat.ManifestName, How = source(map.ManifestFrom) });
                pos += L.Header.Length + map.ManifestFrom.ManifestRaw.Length;
            }
            plan.Length = pos;
            return plan;
        }

        /// <summary>The early descriptor's exact bytes from the backup's other records: the chunk map (every member before it), the chunk
        /// map's own member as it is in a file where it verifies, and the manifest (identity). Accepted only when their SHA-256 equals the one
        /// the manifest recorded for the descriptor and they fit exactly before the first member; otherwise null.</summary>
        static (byte[] header, byte[] data)? RegenerateDescriptor(TrustedMap map, IList<BackupFile> files)
        {
            var rec = map.Find(BackupFormat.DescriptorName); var cmRec = map.Find(BackupFormat.ChunkMapName); var cm = map.ChunkMap; var man = map.Manifest;
            if (rec?.Sha256 == null || cmRec?.Sha256 == null || cm == null || man == null || cm.Members.Count == 0) return null;
            var hold = files.Select(f => f.Check(BackupFormat.ChunkMapName)).FirstOrDefault(c => c != null && c.Verified && c.HeaderOk && c.Sha256 == cmRec.Sha256 && c.Pieces != null && c.Pieces.All(p => p != null));
            if (hold == null) return null;
            var con = man.O("console"); var L = hold.At; long at = cm.Members.Max(m => m.DataEnd);
            var d = new MapDoc { Role = "descriptor", BackupId = man.S("backup_id"), Simulated = man.B("simulated"), CreatedUtc = man.S("created_utc"), CompletedUtc = man.S("completed_utc"), Board = con?.S("board"), Hwid = con?.S("hwid"), Tag = con?.S("tag"), DosTime = cm.DosTime, DosDate = cm.DosDate, Zip64 = cm.Zip64 };
            d.Members.AddRange(cm.Members);
            d.Members.Add(new MapMember { Path = BackupFormat.ChunkMapName, HeaderOffset = at, DataOffset = at + L.Header.Length, Method = L.Method, Crc = hold.Crc, Size = L.Size, CompressedSize = L.CompressedSize, Sha256 = cmRec.Sha256, Md5 = cmRec.Md5, LocalHeader = Hex.Of(L.Header), Chunks = hold.Pieces.ToList() });
            byte[] data; try { data = d.Bytes(RepairMap.DescriptorReserve); } catch (IOException) { return null; }
            using (var h = FastHash.Sha256()) if (Hex.Of(h.ComputeHash(data)) != rec.Sha256) return null;
            var crc = new Crc32(); crc.Update(data, 0, data.Length);
            var header = ZipWriter.LocalHeader(new ZipEntryInfo { Name = BackupFormat.DescriptorName, Method = 0, Crc = crc.Value, Size = data.Length, CompressedSize = data.Length, Flags = 0x0800, Zip64Local = cm.Zip64 }, cm.DosTime, cm.DosDate);
            if (header.Length + data.Length != cm.Members[0].HeaderOffset) return null;
            return (header, data);
        }

        /// <summary>the plan written to a new .partial file: every piece re-hashed as it is copied; the table of contents by the writer's rule</summary>
        internal static void Write(RebuildPlan plan, TrustedMap map, string partial, RepairOptions opt)
        {
            using (var o = Durable.CreateNew(partial))
            {
                var buf = new byte[Streams.Buffer]; long done = 0;
                foreach (var p in plan.Pieces)
                {
                    if (opt.Cancelled()) throw new OperationCanceledException();
                    if (p.Literal != null) { o.Write(p.Literal, 0, p.Literal.Length); done += p.Literal.Length; continue; }
                    using (var sha = FastHash.Sha256())
                    {
                        p.From.S.Position = p.Offset; long left = p.Length;
                        while (left > 0)
                        {
                            int n = p.From.S.Read(buf, 0, (int)Math.Min(buf.Length, left));
                            if (n <= 0) throw new RepairException(global::CcsBackup.L10n.Msg.T("workbench.rebuild.ended_early_while_it_was_being", "label", p.From.Label));
                            sha.TransformBlock(buf, 0, n, null, 0); o.Write(buf, 0, n); left -= n; done += n;
                            if (opt.Cancelled()) throw new OperationCanceledException();
                            opt.Say("write", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.writing_the_repaired_backup"), done, plan.Length);
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        if (p.Expect != null && Hex.Of(sha.Hash) != p.Expect) throw new RepairException(global::CcsBackup.L10n.Msg.T("workbench.rebuild.changed_while_it_was_being_read", "label", p.From.Label, "member", p.Member));
                    }
                }
                if (o.Position != plan.Length) throw new RepairException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.repaired_file_came_out_at_an"));
                ZipWriter.WriteDirectory(o, plan.Entries, map.DosTime, map.DosDate, map.Zip64);
                Durable.Flush(o);
            }
        }

        /// <summary>consecutive pieces of one part from one file, as report regions</summary>
        internal static void Regions(RebuildPlan plan, RepairReport rep, Func<BackupFile, string> source)
        {
            long at = 0; Piece first = null; long start = 0, end = 0; int count = 0;
            void Flush()
            {
                if (first == null) return;
                int all = RepairMap.ChunkCount(plan.Entries.First(x => x.Name == first.Member).CompressedSize);
                var what = global::CcsBackup.L10n.Msg.T("workbench.rebuild.pieces_to_of", "form", (first.Index < 0 || all == 1 && count == 1 ? "yes" : "no" + "_" + (count == all ? "yes" : "no" + "_" + (count == 1 ? "yes" : "no"))), "member", first.Member, "count", !(first.Index < 0 || all == 1 && count == 1) && (count == all) ? (object)(count.ToString()) : null, "index", !(first.Index < 0 || all == 1 && count == 1) && !(count == all) && !(count == 1) || !(first.Index < 0 || all == 1 && count == 1) && !(count == all) && (count == 1) ? (object)((first.Index + 1).ToString()) : null, "all", !(first.Index < 0 || all == 1 && count == 1) && !(count == all) && !(count == 1) || !(first.Index < 0 || all == 1 && count == 1) && !(count == all) && (count == 1) ? (object)(all.ToString()) : null, "count_2", !(first.Index < 0 || all == 1 && count == 1) && !(count == all) && !(count == 1) ? (object)((first.Index + count).ToString()) : null);
                rep.Region(what, source(first.From) + first.How, start, end, first.Index < 0 ? global::CcsBackup.L10n.Msg.T("workbench.rebuild.its_recorded_sha_256") : global::CcsBackup.L10n.Msg.T("workbench.rebuild.each_piece_s_recorded_sha_256"));
                first = null;
            }
            foreach (var p in plan.Pieces)
            {
                long len = p.Literal?.Length ?? p.Length;
                if (p.Literal != null) Flush();
                else if (first != null && p.From == first.From && p.Member == first.Member && p.Index == first.Index + count && first.Index >= 0 && p.How == first.How) { end = at + len; count++; }
                else { Flush(); first = p; start = at; end = at + len; count = 1; }
                at += len;
            }
            Flush();
        }
    }

    public sealed class RepairException : Exception { public RepairException(string m) : base(m) { } }

    /// <summary>The common run of the routes that make a new backup file (index, merge, donor, supply).</summary>
    internal static class Runner
    {
        static string When(string utc) => DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t.ToLocalTime().ToString("MMMM d, yyyy 'at' h:mm tt", CultureInfo.GetCultureInfo("en-US")) : global::CcsBackup.L10n.Msg.T("workbench.rebuild.unknown_date");

        /// <summary>supplied (kind "supply" only): for a recorded startup software part, a file the person chose (KernelSupply)</summary>
        internal static RepairResult Run(string kind, IList<string> copyPaths, IList<string> donorPaths, string outputFolder, RepairOptions opt, IList<(string member, string file)> supplied = null)
        {
            opt = opt ?? new RepairOptions();
            var title = kind == "index" ? global::CcsBackup.L10n.Msg.T("workbench.rebuild.rebuild_the_backup_s_table_of") : kind == "merge" ? global::CcsBackup.L10n.Msg.T("workbench.rebuild.make_one_good_backup_file_from") : kind == "supply" ? global::CcsBackup.L10n.Msg.T("workbench.rebuild.supply_a_missing_or_damaged_startup") : global::CcsBackup.L10n.Msg.T("workbench.rebuild.repair_damaged_parts_from_other_backups");
            var rep = new RepairReport(kind, title); var res = new RepairResult { Report = rep };
            var files = new List<BackupFile>(); var donors = new List<BackupFile>(); var supplies = new List<BackupFile>(); string partial = null;
            var before = new Dictionary<string, (long len, DateTime t)>(StringComparer.OrdinalIgnoreCase);
            RepairResult End(string outcome, string summary)
            {
                rep.Outcome = res.Outcome = outcome; rep.Summary = summary; rep.FinishedUtc = DateTime.UtcNow;
                foreach (var f in files.Concat(donors).Concat(supplies)) f.Dispose();
                foreach (var kv in before) { var fi = new FileInfo(kv.Key); bool same = fi.Exists && fi.Length == kv.Value.len && fi.LastWriteTimeUtc == kv.Value.t; rep.Originals.Add(new JObj { { "file", kv.Key }, { "unchanged", same } }); }
                if (partial != null && File.Exists(partial)) { try { File.Delete(partial); } catch (IOException ex) { rep.Errors.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.unfinished_file_could_not_be_removed", "partial", partial, "error", ex.Message)); } }
                if (opt.SaveReport && outcome != "canceled" && outputFolder != null && copyPaths.Count > 0)
                {
                    try { var stem = Path.GetFileNameWithoutExtension(copyPaths[0]) + " (repair report " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ")"; (res.ReportJson, res.ReportText) = rep.Save(outputFolder, stem); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { rep.Errors.Add(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.report_could_not_be_saved", "error", ex.Message)); }
                }
                return res;
            }
            try
            {
                if (copyPaths == null || copyPaths.Count == 0) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_backup_file_was_given"));
                if (kind == "merge" && copyPaths.Count < 2) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.rebuild.two_copies_of_the_same_backup"));
                if (kind == "donor" && (donorPaths == null || donorPaths.Count == 0)) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.rebuild.no_other_backup_of_this_console"));
                if (kind == "supply" && (supplied == null || supplied.Count == 0 || supplied.Any(x => string.IsNullOrEmpty(x.file)))) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.rebuild.no_file_was_chosen_to_supply"));
                if (kind != "supply") supplied = null;
                var all = copyPaths.Concat(donorPaths ?? new string[0]).Select(Path.GetFullPath)
                    .Concat((supplied ?? new List<(string, string)>()).Select(x => Path.GetFullPath(x.file)).Distinct(StringComparer.OrdinalIgnoreCase)).ToList();   // one supplied file may serve two parts with the same bytes
                if (all.Distinct(StringComparer.OrdinalIgnoreCase).Count() != all.Count) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.same_file_was_given_twice"));
                foreach (var p in all) if (!File.Exists(p)) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.file_was_not_found", "file", p));
                if (string.IsNullOrEmpty(outputFolder)) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_folder_was_chosen_for_the"));
                Directory.CreateDirectory(outputFolder);
                foreach (var p in all) { var fi = new FileInfo(p); before[p] = (fi.Length, fi.LastWriteTimeUtc); }
                for (int i = 0; i < copyPaths.Count; i++)
                    files.Add(BackupFile.Open(copyPaths[i], kind == "merge" ? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.copy", "copy", (i + 1).ToString(), "file", Path.GetFileName(copyPaths[i])) : i == 0 ? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.damaged_backup_file") : global::CcsBackup.L10n.Msg.T("workbench.rebuild.its_copy", "file", Path.GetFileName(copyPaths[i]))));
                foreach (var d in donorPaths ?? new string[0]) donors.Add(BackupFile.Open(d, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.another_backup", "file", Path.GetFileName(d))));
                var map = TrustedMap.Build(files, out var problem, out var conflict);
                rep.Original = RepairReport.Identity(files[0], map, global::CcsBackup.L10n.Msg.T("workbench.rebuild.damaged_backup"));
                if (map == null)
                {
                    foreach (var f in files.Skip(1)) rep.Others.Add(RepairReport.Identity(f, null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.copy_of_the_same_backup")));
                    rep.Lost(global::CcsBackup.L10n.Msg.T("workbench.rebuild.whole_backup"), problem);
                    if (kind == "supply") return End("refused", global::CcsBackup.L10n.Msg.T("workbench.rebuild.no_trustworthy_record_of_this_backup", "problem", problem));
                    return End(conflict || files.Any(f => f.Refusals.Count > 0 || f.Foreign != null) ? "refused" : "not-repaired", problem);
                }
                // other backups: only of the same console (and as simulated or real as this one); each with its own trusted records
                var dmaps = new Dictionary<BackupFile, TrustedMap>();
                foreach (var d in donors.ToList())
                {
                    var dm = TrustedMap.Build(new[] { d }, out var dp);
                    if (dm == null) { rep.Skip(d.Label, global::CcsBackup.L10n.Msg.T("workbench.rebuild.its_own_list_of_contents_could", "value", dp)); donors.Remove(d); continue; }
                    if (!map.SameConsole(dm)) { rep.Skip(d.Label, global::CcsBackup.L10n.Msg.T("workbench.rebuild.it_is_a_backup_of_another", "simulated", (dm.Simulated != map.Simulated ? "yes" : "no"))); donors.Remove(d); continue; }
                    d.Label = global::CcsBackup.L10n.Msg.T("workbench.rebuild.backup_made", "backup_id", (dm.BackupId == map.BackupId ? "yes" : "no"), "when", !(dm.BackupId == map.BackupId) ? (object)(When(dm.CompletedUtc)) : null, "file", Path.GetFileName(d.Path));
                    dmaps[d] = dm;
                }
                long total = files.Concat(donors).Sum(f => f.Length), seen = 0;
                foreach (var f in files) { opt.Say("examine", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking", "label", f.Label), seen, total); f.Examine(map, opt.Cancelled, n => { seen += n; opt.Say("examine", "Checking " + f.Label + "...", seen, total); }); }
                foreach (var d in donors) { opt.Say("examine", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking", "label", d.Label), seen, total); d.Examine(dmaps[d], opt.Cancelled, n => { seen += n; opt.Say("examine", "Checking " + d.Label + "...", seen, total); }); }
                rep.Original = RepairReport.Identity(files[0], map, global::CcsBackup.L10n.Msg.T("workbench.rebuild.damaged_backup"));
                foreach (var f in files.Skip(1)) rep.Others.Add(RepairReport.Identity(f, map, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.copy_of_the_same_backup")));
                foreach (var d in donors) rep.Others.Add(RepairReport.Identity(d, dmaps[d], global::CcsBackup.L10n.Msg.T("workbench.rebuild.another_backup_of_the_same_console")));
                rep.Methods.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.backup_s_own_records_were_trusted", "source", map.Source));
                var whole = files.FirstOrDefault(f => f.Complete);
                if (whole != null)
                    return End("not-needed", whole == files[0] && kind != "merge" ? global::CcsBackup.L10n.Msg.T("workbench.rebuild.backup_file_is_not_damaged_its")
                        : global::CcsBackup.L10n.Msg.T("workbench.rebuild.is_complete_its_table_of_contents", "label", whole.Label));
                if (kind == "index") rep.Methods.Add(files[0].IndexIntact ? global::CcsBackup.L10n.Msg.T("workbench.rebuild.table_of_contents_zip_index_is") : global::CcsBackup.L10n.Msg.T("workbench.rebuild.parts_were_found_through_with_every", "files", files[0].LocatedBy));
                if (kind == "merge") rep.Methods.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.each_1_048_576_byte_piece", "pieces", (map.HasPieces ? "yes" : "no")));
                if (kind == "donor") rep.Methods.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.damaged_parts_or_pieces_were_taken"));
                if (kind == "supply")
                {
                    var why = KernelSupply.Admit(map, files, supplied, supplies, rep, opt);
                    if (why != null) return End("refused", global::CcsBackup.L10n.Msg.T("workbench.rebuild.nothing_was_written", "why", why));
                }
                Func<BackupFile, string> source = f => f == files[0] ? (kind == "merge" ? f.Label : global::CcsBackup.L10n.Msg.T("workbench.rebuild.damaged_file_itself")) : f.Label;
                var plan = Rebuild.Plan(map, files, donors.Concat(supplies).ToList(), rep, source);
                foreach (var d in donors) if (!plan.Pieces.Any(p => p.From == d)) rep.Skip(d.Label, global::CcsBackup.L10n.Msg.T("workbench.rebuild.none_of_its_parts_or_pieces"));
                foreach (var d in supplies) if (!plan.Pieces.Any(p => p.From == d)) rep.Skip(d.Label, global::CcsBackup.L10n.Msg.T("workbench.rebuild.not_needed_what_it_holds_was"));
                Report(plan, map, files, rep, source);
                if (!plan.Complete)
                {
                    var data = rep.Unrecoverable.Any(u => ((string)u["what"]).StartsWith("restore/"));
                    if (data) rep.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.part_that_cannot_be_recovered_byte"));
                    rep.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.no_file_was_made_a_backup"));
                    return End("not-repaired", global::CcsBackup.L10n.Msg.T("workbench.rebuild.backup_could_not_be_repaired_pieces", "unrecoverable_count", rep.Unrecoverable.Count.ToString()));
                }
                // write, check, publish
                var stem = Path.GetFileNameWithoutExtension(copyPaths[0]) + " (repaired " + DateTime.Now.ToString("yyyy-MM-dd HHmm", CultureInfo.InvariantCulture) + ")";
                partial = CaptureEngine.Unique(outputFolder, stem, BackupFormat.Partial);
                opt.Say("write", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.writing_the_repaired_backup"), 0, plan.Length);
                Rebuild.Write(plan, map, partial, opt);
                opt.Say("verify", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_the_repaired_backup"));
                var expected = map.Members.Where(m => m.Sha256 != null).ToDictionary(m => m.Path, m => m.Sha256);
                var v = Verifier.VerifyFile(partial, expected, opt.Cancelled, (d, t) => opt.Say("verify", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_the_repaired_backup"), d, t));
                res.OutputCheck = v;
                if (!v.Ok) { rep.Errors.AddRange(v.Problems); return End("failed", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.repaired_file_did_not_pass_the", "problems", v.Problems[0])); }
                if (v.Manifest?.S("backup_id") != map.BackupId) return End("failed", global::CcsBackup.L10n.Msg.T("workbench.rebuild.repaired_file_names_another_backup_it"));
                var final = partial.Substring(0, partial.Length - ".partial".Length);
                Durable.Publish(partial, final); partial = null; res.OutputPath = final; res.RestorePoint = true;
                bool? identical = opt.RecordedSha256 == null ? (bool?)null : v.ArchiveSha256 == opt.RecordedSha256 && (opt.RecordedBytes < 0 || v.Bytes == opt.RecordedBytes);
                var rebuilt = plan.RebuiltHeaders.Count > 0 ? " " + global::CcsBackup.L10n.Msg.T("workbench.rebuild.and_the_headers_of_rebuilt_by", "list", string.Join(", ", plan.RebuiltHeaders)) : "";
                string container = identical == true ? global::CcsBackup.L10n.Msg.T("workbench.rebuild.this_file_is_byte_for_byte")
                    : identical == false ? global::CcsBackup.L10n.Msg.T("workbench.rebuild.every_part_matches_its_recorded_checksum", "rebuilt", rebuilt)
                    : global::CcsBackup.L10n.Msg.T("workbench.rebuild.every_part_matches_its_recorded_checksum_written_again", "recorded_headers", (plan.RecordedHeaders.Count > 0 && plan.RebuiltHeaders.Count == 0 ? "yes" : "no"), "rebuilt", rebuilt);
                rep.Output = new JObj { { "path", final }, { "bytes", v.Bytes }, { "sha256", v.ArchiveSha256 }, { "backup_id", map.BackupId }, { "restore_ready", v.RestoreReady }, { "recovery_baseline", v.RecoveryBaseline }, { "repair_map", v.RepairMap }, { "identical_to_original", identical },
                    { "checked", global::CcsBackup.L10n.Msg.T("workbench.rebuild.it_passed_the_full_backup_check", "form", (v.RepairMap ? "yes" : "no") + "_" + (v.RestoreReady ? "yes" : "no") + "_" + (v.RecoveryBaseline ? "yes" : "no")) }, { "container", container } };
                if (identical == null) rep.Unknowns.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.whether_the_new_file_is_byte"));
                if (plan.RebuiltHeaders.Count > 0) rep.Unknowns.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.whether_the_rebuilt_part_headers_equal"));
                rep.Unknowns.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.what_damaged_the_original_file_a"));
                rep.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.damaged_file_is_unchanged_and_still"));
                return End("repaired", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.repaired_backup_file_was_made_and", "file", Path.GetFileName(final)));
            }
            catch (OperationCanceledException) { rep.Canceled = true; return End("canceled", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.canceled_nothing_was_kept_and_the")); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is RepairException)
            { rep.Errors.Add(ex.Message); return End("failed", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.repair_stopped_nothing_was_kept_and", "error", ex.Message)); }
        }

        /// <summary>what each part needed, in plain words, and the damaged ranges for a later parity layer</summary>
        static void Report(RebuildPlan plan, TrustedMap map, IList<BackupFile> files, RepairReport rep, Func<BackupFile, string> source)
        {
            var primary = files[0];
            foreach (var f in files)
                foreach (var c in f.Checks.Values.Where(x => x.At != null && x.PieceOk != null))
                    for (int i = 0; i < c.PieceOk.Length; i++)
                        if (!c.PieceOk[i]) { long a = c.At.DataOffset + (long)i * RepairMap.ChunkSize; rep.Parity.Add(new JObj { { "file", f.Label }, { "part", c.Path }, { "piece", (long)i }, { "from", a }, { "to", Math.Min(a + RepairMap.ChunkSize, c.At.DataEnd) } }); }
            if (!plan.Complete)
            {
                rep.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.rebuild.every_other_part_and_piece_has"));
                return;
            }
            Rebuild.Regions(plan, rep, source);
            if (!primary.IndexIntact) rep.Repair(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.table_of_contents_zip_index"), global::CcsBackup.L10n.Msg.T("workbench.rebuild.written_again_by_classic_cart_studio", "located_by", primary.LocatedBy ?? global::CcsBackup.L10n.Msg.T("workbench.rebuild.other_copies")));
            foreach (var p in plan.Regenerated)
                rep.Repair(p, global::CcsBackup.L10n.Msg.T("workbench.rebuild.damaged_in_every_file_given_rebuilt"));
            foreach (var r in map.Members)
            {
                var c = primary.Check(r.Path); var mine = plan.Pieces.Where(p => p.Member == r.Path && p.Literal == null).ToList();
                if (c != null && c.Verified && c.HeaderOk) continue;
                var froms = mine.GroupBy(p => source(p.From) + (p.How ?? "")).Select(g => global::CcsBackup.L10n.Msg.T("workbench.rebuild.pieces_from", "form", (g.First().Index < 0 ? "yes" : "no" + "_" + (g.Count() == 1 ? "yes" : "no")), "count", !(g.First().Index < 0) ? (object)((g.Count()).ToString()) : null, "key", g.Key)).ToList();
                if (c != null && c.Verified && !c.HeaderOk) { rep.Repair(r.Path + " (its header)", plan.Pieces.First(p => p.Member == r.Path && p.Literal != null).How); continue; }
                var where = source(primary).Replace(" itself", "");
                if (froms.Count > 0) rep.Repair(r.Path, global::CcsBackup.L10n.Msg.T("workbench.rebuild.damaged_in_taken", "form", (c == null || c.At == null ? "yes" : "no" + "_" + (c.Status == "incomplete" ? "yes" : "no")), "where", where, "list", string.Join("; ", froms)));
            }
        }
    }
}
