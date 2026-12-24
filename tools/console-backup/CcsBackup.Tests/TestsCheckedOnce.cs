// Classic Cart Studio console backup engine tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
//
// Two things a backup's checks rest on, with synthetic data only:
//   1. The digests. CRC-32 taken eight bytes at a time equals the plain method; the hashing sink's SHA-256 (Windows' own implementation),
//      MD5 and CRC-32 equal the framework's; a digest that was not asked for is an error, never a value; a member whose recorded
//      CRC-32 is wrong is still refused by a complete check that no longer computes the CRC a second time.
//   2. One complete check for each file while it is kept open (Evidence.Hold.Verify). The file cannot be written, replaced or deleted
//      while held; the second request gets the first one's check; a check that failed is never kept; a new hold reads again; and
//      Evidence.Recheck decides the same with a hold as without one.
using CcsBackup.Archive;
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        public static void CheckedOnce()
        {
            // ---- 1. the digests
            var known = Encoding.ASCII.GetBytes("123456789"); var kc = new Crc32(); kc.Update(known, 0, known.Length);
            Check(kc.Value == 0xCBF43926 && Crc32.Plain(known, 0, known.Length) == 0xCBF43926, "checked-once CRC-32 of the usual test text is cbf43926, by both methods");
            var rnd = new Random(20261223); var data = new byte[3 * 1024 * 1024 + 13]; rnd.NextBytes(data);
            bool same = true; string where = "";
            foreach (int len in Enumerable.Range(0, 70).Concat(new[] { 255, 256, 257, 4095, 4096, 65537, data.Length - 7 }))
                foreach (int off in new[] { 0, 1, 2, 3, 5, 7 })
                { var c = new Crc32(); c.Update(data, off, len); if (c.Value != Crc32.Plain(data, off, len)) { same = false; where = off + "+" + len; } }
            Check(same, "checked-once CRC-32 eight bytes at a time equals a byte at a time, for every start and length tried " + where);
            var parts = new Crc32(); int at = 0; foreach (int step in new[] { 1, 7, 8, 9, 64, 1000, 65536, 3, 100000 }.Concat(Enumerable.Repeat(77777, 100))) { int nn = Math.Min(step, data.Length - at); parts.Update(data, at, nn); at += nn; if (at == data.Length) break; }
            Check(at == data.Length && parts.Value == Crc32.Plain(data, 0, data.Length), "checked-once CRC-32 taken in uneven pieces equals the whole");

            string refSha, refMd5; using (var h = SHA256.Create()) refSha = Hex.Of(h.ComputeHash(data)); using (var h = MD5.Create()) refMd5 = Hex.Of(h.ComputeHash(data));
            var copy = new MemoryStream(); var sink = new HashingSink(copy);
            for (int p = 0; p < data.Length;) { int nn = Math.Min(1 + rnd.Next(200000), data.Length - p); sink.Write(data, p, nn); p += nn; }
            sink.Finish();
            Check(sink.Sha256 == refSha && sink.Md5 == refMd5 && sink.Crc == Crc32.Plain(data, 0, data.Length) && sink.Count == data.Length && copy.ToArray().SequenceEqual(data),
                "checked-once the hashing sink's SHA-256, MD5, CRC-32 and count equal the framework's, and every byte is passed on");
            var bare = new HashingSink(null, null, null, crc: false, md5: false); bare.Write(data, 0, data.Length); bare.Finish();
            bool crcThrows = false, md5Throws = false;
            try { var _ = bare.Crc; } catch (InvalidOperationException) { crcThrows = true; }
            try { var _ = bare.Md5; } catch (InvalidOperationException) { md5Throws = true; }
            Check(bare.Sha256 == refSha && bare.Count == data.Length && crcThrows && md5Throws, "checked-once a sink asked for SHA-256 alone gives the same SHA-256, and asking it for the others is an error");
            var empty = new HashingSink(null); empty.Finish(); string emptySha; using (var h = SHA256.Create()) emptySha = Hex.Of(h.ComputeHash(new byte[0]));
            Check(empty.Sha256 == emptySha && empty.Count == 0, "checked-once nothing written: the SHA-256 of nothing");
            var dir = NewDir("checked-once"); var plain = Path.Combine(dir, "bytes.bin"); File.WriteAllBytes(plain, data);
            var hf = Durable.HashFile(plain);
            Check(hf.sha256 == refSha && hf.bytes == data.Length, "checked-once a file's hash is its SHA-256 and its length");

            // ---- a real backup file of a small simulated console
            var console = Console_("modified-noorig", HwidA, Path.Combine(Fx, "data-modern.img"), SmallDataLayout);
            var s = SettingsIn(NewDir("checked-once-backups"), false);
            var o = Backup(console, s);
            Check(o.State == "complete-one-copy" && File.Exists(o.PrimaryPath), "checked-once a backup of a simulated console to check (" + o.State + " " + o.Problem + ")");
            if (o.PrimaryPath == null) return;
            var file = o.PrimaryPath; var v0 = Verifier.VerifyFile(file);
            string fileSha; using (var h = SHA256.Create()) using (var f = File.OpenRead(file)) fileSha = Hex.Of(h.ComputeHash(f));
            Check(v0.Ok && v0.ArchiveSha256 == fileSha && v0.Bytes == new FileInfo(file).Length, "checked-once the complete check's SHA-256 of the file equals the framework's");
            bool membersSame = true; int counted = 0;
            using (var z = ZipReader.Open(file, BackupFormat.Allowed))
                foreach (var e in z.Entries.Where(x => x.Name != BackupFormat.ManifestName))
                {
                    using (var st = z.OpenMember(e)) using (var sh = SHA256.Create()) using (var md = MD5.Create())
                    {
                        var b = new byte[1 << 16]; int nn; while ((nn = st.Read(b, 0, b.Length)) > 0) { sh.TransformBlock(b, 0, nn, null, 0); md.TransformBlock(b, 0, nn, null, 0); }
                        sh.TransformFinalBlock(b, 0, 0); md.TransformFinalBlock(b, 0, 0);
                        if (!v0.Members.TryGetValue(e.Name, out var m) || m.sha256 != Hex.Of(sh.Hash) || m.md5 != Hex.Of(md.Hash) || m.size != e.Size) membersSame = false;
                        counted++;
                    }
                }
            Check(membersSame && counted == v0.Members.Count && counted > 5, "checked-once every member's SHA-256, MD5 and size in the complete check equal the framework's (" + counted + " members)");

            // a member's recorded CRC-32 changed (its bytes are intact): the complete check still refuses the file
            var wrongCrc = Path.Combine(dir, "wrong-crc.zip"); File.Copy(file, wrongCrc);
            long crcAt = -1;
            using (var f = File.OpenRead(wrongCrc))
            {
                long tail = Math.Min(f.Length, 1 << 20); var b = new byte[tail]; f.Position = f.Length - tail; int got = 0; while (got < b.Length) { int r = f.Read(b, got, b.Length - got); if (r <= 0) break; got += r; }
                for (int i = 0; i + 46 < b.Length; i++)   // the first central directory entry of a member that is not empty
                    if (b[i] == 0x50 && b[i + 1] == 0x4B && b[i + 2] == 1 && b[i + 3] == 2 && BitConverter.ToUInt32(b, i + 24) != 0 && BitConverter.ToUInt32(b, i + 24) != 0xFFFFFFFF) { crcAt = f.Length - tail + i + 16; break; }
            }
            if (crcAt >= 0) using (var f = new FileStream(wrongCrc, FileMode.Open, FileAccess.ReadWrite)) { f.Position = crcAt; int x = f.ReadByte(); f.Position = crcAt; f.WriteByte((byte)(x ^ 0x01)); }
            var vc = crcAt >= 0 ? Verifier.VerifyFile(wrongCrc) : null;
            Check(vc != null && !vc.Ok, "checked-once a member whose recorded CRC-32 is wrong is refused by the complete check (" + (vc?.Problems.FirstOrDefault() ?? "no entry found") + ")");

            // ---- 2. one complete check for each file while it is kept open
            Verification first, second; int passes, reused; bool writeRefused = false, deleteRefused = false, renameRefused = false, holds;
            using (var hold = new Evidence.Hold())
            {
                first = hold.Verify(file); second = hold.Verify(file); passes = hold.Passes; reused = hold.Reused; holds = hold.Holds(file) && hold.Bytes == new FileInfo(file).Length;
                try { using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { } } catch (IOException) { writeRefused = true; }
                try { File.Delete(file); } catch (IOException) { deleteRefused = true; } catch (UnauthorizedAccessException) { deleteRefused = true; }
                try { File.Move(file, file + ".moved"); File.Move(file + ".moved", file); } catch (IOException) { renameRefused = true; } catch (UnauthorizedAccessException) { renameRefused = true; }
            }
            Check(first.Ok && ReferenceEquals(first, second) && passes == 1 && reused == 1 && holds, "checked-once under one hold the file is read completely once: the second request gets the first one's check (" + passes + " read, " + reused + " reused)");
            Check(first.ArchiveSha256 == fileSha && first.Bytes == v0.Bytes && BoundArchive.CoverageOf(first) == BoundArchive.CoverageOf(v0), "checked-once the held check is the file's own complete check (the same SHA-256, size and members)");
            Check(writeRefused && deleteRefused && renameRefused && File.Exists(file), "checked-once while held, the file cannot be opened for writing, deleted or renamed");
            bool free = false; try { using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { free = true; } } catch (IOException) { }
            Check(free, "checked-once the hold's end releases the file");
            using (var hold = new Evidence.Hold())
            {
                var again = hold.Verify(file);
                Check(again.Ok && hold.Passes == 1 && hold.Reused == 0 && !ReferenceEquals(again, first), "checked-once a new hold reads the file again (nothing is kept from an earlier hold)");
            }
            var damaged = Path.Combine(dir, "damaged.zip"); File.Copy(file, damaged);
            using (var f = new FileStream(damaged, FileMode.Open, FileAccess.ReadWrite)) { f.Position = f.Length / 2; int x = f.ReadByte(); f.Position = f.Length / 2; f.WriteByte((byte)(x ^ 0x40)); }
            using (var hold = new Evidence.Hold())
            {
                var d1 = hold.Verify(damaged); var d2 = hold.Verify(damaged);
                Check(!d1.Ok && !d2.Ok && hold.Passes == 2 && hold.Reused == 0, "checked-once a check that failed is never kept: the damaged file is read again each time and refused each time");
                var gone = hold.Verify(Path.Combine(dir, "not-there.zip"));
                Check(!gone.Ok && !hold.Holds(Path.Combine(dir, "not-there.zip")), "checked-once a file that is not there is refused and not held");
            }
            using (var hold = new Evidence.Hold())
            {
                bool canceled = false; try { hold.Verify(file, () => true); } catch (OperationCanceledException) { canceled = true; }
                var after = hold.Verify(file);
                Check(canceled && after.Ok && hold.Reused == 0, "checked-once a canceled check keeps nothing: the next request reads the file completely");
            }

            // Evidence.Recheck: the same decisions with a hold as without one
            var bound = BoundArchive.From("current-state backup", file, v0);
            var other = BoundArchive.From("current-state backup", file, v0); other.Sha256 = Other(other.Sha256);
            var earlier = BoundArchive.From("current-state backup", file, v0, "session-a");
            var missing = BoundArchive.From("current-state backup", Path.Combine(dir, "not-there.zip"), v0);
            var hurt = BoundArchive.From("current-state backup", damaged, v0);
            var cases = new (string what, BoundArchive b, string hwid, bool simulated, string session, bool passes)[]
            {
                ("the bound file, unchanged", bound, v0.Hwid, true, null, true), ("another SHA-256 than the plan's", other, v0.Hwid, true, null, false),
                ("another console", bound, HwidB, true, null, false), ("a real console's plan", bound, v0.Hwid, false, null, false),
                ("made in an earlier connection", earlier, v0.Hwid, true, "session-b", false), ("made in this connection", earlier, v0.Hwid, true, "session-a", true),
                ("a file that is gone", missing, v0.Hwid, true, null, false), ("a damaged file", hurt, v0.Hwid, true, null, false),
            };
            bool equal = true, asExpected = true; var notes = new List<string>(); int held = 0, heldReused = 0;
            using (var hold = Evidence.Hold.Open(file, damaged))
            {
                foreach (var c in cases)
                {
                    var without = Evidence.Recheck(c.b, c.hwid, c.simulated, c.session, null);
                    var with = Evidence.Recheck(c.b, c.hwid, c.simulated, c.session, null, out _, hold);
                    if (without != with) { equal = false; notes.Add(c.what + ": " + without + " / " + with); }
                    if ((with == null) != c.passes) { asExpected = false; notes.Add(c.what + ": " + (with ?? "accepted")); }
                }
                held = hold.Passes; heldReused = hold.Reused;
            }
            Check(equal && asExpected, "checked-once Evidence.Recheck decides every case the same with a hold as without one, and refuses what it must (" + cases.Length + " cases) " + string.Join("; ", notes));
            Check(held == 2 && heldReused == 5, "checked-once those rechecks read the good file completely once and the damaged one each time it was asked for (" + held + " read, " + heldReused + " reused)");

            // a file replaced between two holds: the later hold's check is of the file as it is then
            var swapped = Path.Combine(dir, "swapped.zip"); File.Copy(file, swapped);
            var sb = BoundArchive.From("current-state backup", swapped, v0); string before, afterSwap;
            using (var hold = Evidence.Hold.Open(swapped)) before = Evidence.Recheck(sb, v0.Hwid, true, null, null, out _, hold);
            File.Copy(damaged, swapped, true);
            using (var hold = Evidence.Hold.Open(swapped)) afterSwap = Evidence.Recheck(sb, v0.Hwid, true, null, null, out _, hold);
            Check(before == null && afterSwap != null, "checked-once a file replaced after one hold ended is refused under the next one (" + afterSwap + ")");
        }
    }
}
