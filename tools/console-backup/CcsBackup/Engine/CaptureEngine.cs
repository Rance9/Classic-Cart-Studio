// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Back Up Console: reads every supported part of the console's built-in storage from the recovery image and writes ONE backup file.
// The order of what is written to the PC is what makes an interruption safe (the Windows program closed, crashing or ended at any point;
// the console is only ever read):
//   1. the operation record (state "reading") and a new, uniquely named <name>.zip.partial (never an existing file)
//   2. each member streamed into the partial file and hashed on the way, checked against the console's own count and MD5, the record
//      updated after each member
//   3. the data partition described (inventory), the convenience .ccs export, README, the repair map (its chunk map, then its early
//      descriptor filled in at the place reserved for it first in the file) and the manifest; the file closed and flushed (record: "checking")
//   4. the closed file verified from scratch (Verifier), compared with what was received (record: "checked", with the file's SHA-256)
//   5. the file renamed to <name>.zip (never over a file) (record: "published")
//   6. the second copy written as its own .zip.partial, flushed, read back in full and compared, renamed (record: "copying" then
//      "complete", or "complete-one-copy" with the reason)
// A file that stops at any step keeps a .partial name or a record that is not "complete"; the history shows it as Incomplete or
// Needs Verification, and no admission ever accepts a file without verifying it again (Admission, RestoreEngine).
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Ext4;
using CcsBackup.Library;
using RepairMap = CcsBackup.Repair.RepairMap;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CcsBackup.Engine
{
    public sealed class EngineProgress { public string Phase, Text; public long Done, Total; }

    /// <summary>the person's answer to Back Up Console's backup name: a name (cleaned by BackupNames), the usual name (Name null, Stop null),
    /// or no backup at all (Stop: why, in the window's words; nothing is read)</summary>
    public sealed class BackupNameAnswer { public string Name, Stop; }

    public sealed class EngineContext
    {
        public Settings Settings; public string Entry = "workbench"; public string ToolName = "CCS Console Workbench"; public string ToolVersion = EngineInfo.Version;
        public Action<EngineProgress> Progress = _ => { }; public Func<bool> Cancelled = () => false;
        /// <summary>called at each durable boundary; the worker sets it only for a simulated console whose faults.json asks for a crash
        /// there (the tests' deterministic termination points). Never set for a real console.</summary>
        public Action<string> Boundary;
        public string RecoveryImageId, RecoveryImageSha256;
        /// <summary>told the console's identity as soon as this session has checked it (its hardware ID, model and storage layout), before
        /// anything is read from its storage; the worker sends it to the window at once (WorkerHostIdentity.cs). Never called for an identity
        /// that was refused.</summary>
        public Action<ConsoleIdentity> Identified;
        /// <summary>Back Up Console's backup name, when the window asked for one: called once the console is identified and the backup folders
        /// are checked, before anything is read; given the identity and the usual file name, it returns the person's answer (BackupNameAnswer).
        /// null: no name is asked (the usual name, as for every backup a task makes first).</summary>
        public Func<ConsoleIdentity, string, BackupNameAnswer> NameBackup;
        /// <summary>Prepare Console's question before it makes a new backup because no earlier one can stand for the console now (given the
        /// reason in the person's words): true to make the backup, false to stop with nothing changed. null: the backup is made without
        /// asking (the window already said a backup is made first).</summary>
        public Func<string, bool> AskSafety;
        /// <summary>the console this backup is for, when the program that asked for it has already checked one: its key (ConsoleNameBook.KeyOf
        /// of the hardware ID) and model ID. A console that answers with another key or model, or with no identity, is refused before any
        /// folder is made or anything is read (state "wrong-console"). null: any supported console.</summary>
        public string ExpectedConsoleKey, ExpectedModel;
        /// <summary>the backup's file once it has passed its complete check and has its final name, given with that name and the check: the
        /// file stays open for reading only (others may read it, never write it) from just before that check, and the caller then owns
        /// that open file (WorkerHost: Install on Console's first backup, whose check the preparation that follows uses; Evidence.Hold.Seed).
        /// null: the file is not kept open.</summary>
        public Action<FileStream, string, Verification> KeepVerified;
        /// <summary>tests only (internal): wraps the file the engine writes ("primary" or "copy") to inject a disk-full or write error</summary>
        internal Func<string, Stream, Stream> WrapFile;
        internal Stream Wrap(string which, Stream s) => WrapFile == null ? s : WrapFile(which, s);
        /// <summary>tests only (internal): a backup without repair information, exactly as versions before it wrote them</summary>
        internal bool LegacyFormat;
        public void At(string b) => Boundary?.Invoke(b);
        public void Say(string phase, string text, long done = 0, long total = 0) => Progress?.Invoke(new EngineProgress { Phase = phase, Text = text, Done = done, Total = total });
    }

    public static class EngineInfo
    {
        /// <summary>the product version this engine was built as (the build's -p:Version, the repository's VERSION in release builds), as
        /// export records and the window's About show it; never a fixed number of its own</summary>
        public static string Version => typeof(EngineInfo).Assembly.GetName().Version.ToString(3);
        public static string Engine => global::CcsBackup.L10n.Msg.T("workbench.capture_engine.ccsbackup", "typeof", typeof(EngineInfo).Assembly.GetName().Version);
    }

    public sealed class BackupOutcome
    {
        public string State, Problem, Id, PrimaryPath, ArchivePath, PartialPath, CopyProblem, RecordFile;
        public bool TwoCopies, SameDisk, Simulated;
        public ConsoleIdentity Identity; public Classification Classification; public InventoryResult Inventory; public Verification Verification;
        public long Bytes;
        public bool Ok => State == "complete" || State == "complete-one-copy";
    }

    /// <summary>Console Rescue's protective capture only: boot stages known to be damaged (from the session's read-only diagnosis). A damaged
    /// stage that the console still reads (the PC and the console agree on its bytes) is kept as read and marked damaged; one that cannot be
    /// read at all is recorded as unreadable. Such a backup protects everything else, says what it could not preserve, and is never a recovery
    /// baseline. Every other part must read cleanly, as in any backup.</summary>
    public sealed class CaptureOptions { public HashSet<string> DamagedStages = new HashSet<string>(); }

    public static class CaptureEngine
    {
        public const long Reserve = 64L * 1000 * 1000;

        public static long EstimateBytes(IEnumerable<PartitionEntry> parts) => parts.Sum(p => p.Bytes) + Support.PhysicalBytes + 16L * 1024 * 1024 + Reserve;

        /// <summary>why this console is not the one the context expects (ExpectedConsoleKey/ExpectedModel), in the person's words, or null</summary>
        public static string WrongConsole(EngineContext ctx, ConsoleIdentity id)
        {
            if (ctx.ExpectedConsoleKey == null) return null;   // (a model is only ever expected together with a console key)
            var key = ConsoleNameBook.KeyOf(id?.Hwid);
            if (key == null) return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.console_identity_unknown_nothing_read");
            if (key == ctx.ExpectedConsoleKey && (ctx.ExpectedModel == null || id.Model?.Id == ctx.ExpectedModel)) return null;
            return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.different_console_nothing_read", "expected_tag", ctx.ExpectedConsoleKey.Substring(0, 8), "seen_tag", id.ShortTag);
        }

        public static BackupOutcome Run(RecoveryConsole con, EngineContext ctx, CaptureOptions opt = null)
        {
            var damaged = new List<object>();
            var o = new BackupOutcome { Simulated = con.Simulated };
            var started = DateTime.Now;
            ctx.Say("identify", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_the_console"));
            ConsoleIdentity id; List<PartitionEntry> parts;
            try { id = con.Identify(); parts = Support.CheckForBackup(id, ctx.RecoveryImageId); }
            catch (ConsoleRefusedException ex) { o.State = "refused"; o.Problem = ex.Message; return o; }
            o.Identity = id;
            var wrong = WrongConsole(ctx, id);
            if (wrong != null) { o.State = "wrong-console"; o.Problem = wrong; return o; }   // nothing made, nothing read
            ctx.Identified?.Invoke(id);   // the window shows the console now, before anything is read
            var s = ctx.Settings; long need = EstimateBytes(parts);
            try { Directory.CreateDirectory(s.PrimaryFolder); }
            catch (Exception ex) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.capture_engine.backup_folder_could_not_be_created", "error", ex.Message); return o; }
            long free = Durable.FreeBytes(s.PrimaryFolder);
            if (free >= 0 && free < need) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.capture_engine.there_is_not_enough_free_space", "size", Units.Gb(need), "size_2", Units.Gb(free)); return o; }
            bool second = !string.IsNullOrEmpty(s.ArchiveFolder);
            if (second)
            {
                try { Directory.CreateDirectory(s.ArchiveFolder); } catch (Exception ex) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.capture_engine.second_copy_folder_could_not_be", "error", ex.Message); return o; }
                long f2 = Durable.FreeBytes(s.ArchiveFolder);
                bool sameVol = Durable.VolumeId(s.ArchiveFolder) == Durable.VolumeId(s.PrimaryFolder);
                if (f2 >= 0 && f2 < (sameVol ? need * 2 : need)) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.capture_engine.there_is_not_enough_free_space_for_the", "size", Units.Gb(sameVol ? need * 2 : need), "size_2", Units.Gb(f2)); return o; }
            }
            var stem = BackupFormat.FileStem(started, id.ShortTag, con.Simulated, id.Model);
            if (ctx.NameBackup != null)
            {   // Back Up Console's backup name: asked in this same session, before anything is read (the console waits in its memory program)
                var answer = ctx.NameBackup(id, stem);
                if (answer == null || answer.Stop != null || ctx.Cancelled()) { o.State = "canceled"; o.Problem = answer?.Stop ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.canceled_before_anything_was_read_nothing"); return o; }
                if (answer.Name != null) stem = BackupNames.Stem(answer.Name, con.Simulated, s.PrimaryFolder) ?? stem;
                started = DateTime.Now;   // the backup starts now, after the person's answer
            }
            o.Id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            // the unfinished file's name is taken by creating it: a file another program made under the same name a moment ago is never
            // written over; the next free name is used instead
            FileStream reserved = null;
            try
            {
                for (int tries = 0; reserved == null; tries++)
                {
                    o.PartialPath = Unique(s.PrimaryFolder, stem, BackupFormat.Partial);
                    try { reserved = Durable.CreateNew(o.PartialPath); }
                    catch (IOException) when (tries < 20 && File.Exists(o.PartialPath)) { }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.capture_engine.backup_folder_cannot_be_written_choose", "error", ex.Message); o.PartialPath = null; return o; }
            var finalPath = o.PartialPath.Substring(0, o.PartialPath.Length - ".partial".Length);
            Record rec;
            try
            {
                rec = Record.Start(s.RecordsFolder, o.Id, "backup", new JObj { { "entry", ctx.Entry }, { "console_tag", id.ShortTag }, { "simulated", con.Simulated }, { "primary", new JObj { { "partial", o.PartialPath }, { "final", finalPath } } } });
            }
            catch (Exception ex)
            {   // nothing was read: the empty file made just now to take the name goes again
                reserved.Dispose(); try { File.Delete(o.PartialPath); } catch (Exception) { } o.PartialPath = null;
                o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.capture_engine.backup_folder_cannot_be_written_choose", "error", ex.Message); return o;
            }
            o.RecordFile = rec.File;
            rec.State("reading"); ctx.At("record-started");
            var expected = new Dictionary<string, string>();
            var memberRows = new List<object>();
            byte[] active = null, slot68 = null;
            Classification cls = null; InventoryResult inv = null; JObj export = null; JObj rel = null;
            string activeSha = null, slotSha = null;
            try
            {
                using (var fs = reserved)
                {
                    var z = new ZipWriter(ctx.Wrap("primary", fs), started) { ChunkSize = ctx.LegacyFormat ? 0 : RepairMap.ChunkSize };
                    // the repair map's early descriptor: placed first now, filled when everything else is written (Repair/RepairMap.cs)
                    var desc = ctx.LegacyFormat ? null : z.Reserve(BackupFormat.DescriptorName, RepairMap.DescriptorReserve);
                    var order = new List<string> { "boot2" };
                    if (id.Slot68Valid) order.Add("boot2-68");
                    order.AddRange(new[] { "boot0", "boot1", "parttable" });
                    order.AddRange(parts.Select(p => p.Device).OrderBy(d => d == parts.FirstOrDefault(x => x.Label == "data" || x.Label == "rootfs_data")?.Device ? 1 : 0).ThenBy(d => d));   // the data storage last, found by its label
                    if (id.KernelKiB.ContainsKey("nand")) order.Add("nand");
                    order.Add("phy");
                    long totalBytes = parts.Sum(p => p.Bytes) + Support.PhysicalBytes + (id.KernelKiB.TryGetValue("nand", out var nk) ? nk * 1024 : 0) + Math.Max(0, id.ActiveSize) * 2;
                    long doneBytes = 0;
                    con.Card("reading");
                    foreach (var t in order)
                    {
                        if (ctx.Cancelled()) throw new OperationCanceledException();
                        bool tolerate = opt != null && (t == "boot0" || t == "boot1") && opt.DamagedStages.Contains(t);
                        if (tolerate)
                        {   // a damaged stage: read once into memory; kept only when the PC's and the console's checks of the same bytes agree
                            var ms = new MemoryStream(); var dr = con.Read(t, ms, -1, null, ctx.Cancelled);
                            bool consistent = dr.Bytes > 0 && dr.ConsoleBytes == dr.Bytes && dr.ConsoleMd5 == dr.Md5 && dr.TeeStatus == 0;
                            if (dr.Ok) tolerate = false;   // it reads cleanly now: stored as usual below (read again)
                            else if (!consistent) { damaged.Add(new JObj { { "component", t }, { "state", "unreadable" }, { "detail", dr.Problem } }); ctx.At("member-" + t); continue; }
                            else
                            {
                                var (dn, drole) = BackupFormat.MemberFor(t); var bytes = ms.ToArray();
                                var dres = z.Add(dn, false, st => st.Write(bytes, 0, bytes.Length), false, null, ctx.Cancelled);
                                expected[dn] = dres.sha256;
                                memberRows.Add(new JObj { { "path", dn }, { "role", drole }, { "target", t }, { "size", (long)bytes.Length }, { "sha256", dres.sha256 }, { "md5", dres.md5 }, { "console_md5", dr.ConsoleMd5 }, { "console_bytes", dr.ConsoleBytes }, { "source", Units.SourceText(t) }, { "state", "damaged-as-read" } });
                                damaged.Add(new JObj { { "component", t }, { "state", "invalid" }, { "detail", dr.Problem }, { "md5", dr.Md5 } });
                                rec.Set("members", memberRows.ToList()).Save(); ctx.At("member-" + t); continue;
                            }
                        }
                        var (name, role) = BackupFormat.MemberFor(t);
                        long exp = t == "boot2" ? id.ActiveSize : t == "boot2-68" ? id.Slot68Size : t == "phy" ? Support.PhysicalBytes : t == "nand" ? nk * 1024 : parts.Where(p => p.Device == t).Select(p => p.Bytes).DefaultIfEmpty(-1).First();
                        var label = Units.TargetLabel(t, parts);
                        ReadResult rr = null; MemoryStream keep = (t == "boot2" || t == "boot2-68") ? new MemoryStream() : null;
                        long before = doneBytes;
                        var res = z.Add(name, t == "parttable", st =>
                        {
                            Stream sink = keep == null ? st : new TeeStream(st, keep);
                            rr = con.Read(t, sink, exp, n => ctx.Say("read", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.reading", "label", label), before + n, totalBytes), ctx.Cancelled);
                            if (!rr.Ok) throw new CaptureException(rr.Problem);
                        }, false, null, ctx.Cancelled);
                        if (res.sha256 != rr.Sha256) throw new CaptureException(global::CcsBackup.L10n.Msg.T("workbench.capture_engine.pc_s_two_checks_of_disagree", "value", t));
                        doneBytes += rr.Bytes;
                        expected[name] = res.sha256;
                        memberRows.Add(new JObj { { "path", name }, { "role", role }, { "target", t }, { "size", rr.Bytes }, { "sha256", res.sha256 }, { "md5", res.md5 }, { "console_md5", rr.ConsoleMd5 }, { "console_bytes", rr.ConsoleBytes }, { "source", Units.SourceText(t) } });
                        if (t == "boot2") { active = keep.ToArray(); activeSha = rr.Sha256; }
                        if (t == "boot2-68") { slot68 = keep.ToArray(); slotSha = rr.Sha256; }
                        rec.Set("members", memberRows.ToList()).Save();
                        ctx.At("member-" + t);
                    }
                    cls = Support.Classify(id, activeSha, slotSha);
                    fs.Flush();
                    // the original kernel on its own, from the member it came from
                    if (cls.OriginalKnown)
                    {
                        var src = cls.OriginalSource == "active" ? active : slot68;
                        var res = z.Add(BackupFormat.OriginalKernelName, false, st => st.Write(src, 0, src.Length));
                        expected[BackupFormat.OriginalKernelName] = res.sha256;
                        memberRows.Add(new JObj { { "path", BackupFormat.OriginalKernelName }, { "role", "recovery" }, { "target", cls.OriginalSource == "active" ? "boot2" : "boot2-68" }, { "size", (long)src.Length }, { "sha256", res.sha256 }, { "md5", res.md5 }, { "source", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.genuine_original_nintendo_kernel_the_same", "original_source", (cls.OriginalSource == "active" ? "yes" : "no"), "original_release", cls.OriginalRelease) } });
                    }
                    fs.Flush();
                    ctx.Say("check", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.checking_what_was_read"));
                    using (var rd = new FileStream(o.PartialPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        var pe = z.Entries.First(e => e.Name == "reference/nand-physical.bin");
                        var phy = new SubStream(rd, pe.DataOffset, pe.Size);
                        long ab = Verifier.FindInPhysical(phy, active.Take((int)Math.Min(Verifier.BootImageSize(active), active.Length)).ToArray(), 0x30);
                        long sb = slot68 == null ? -2 : Verifier.FindInPhysical(phy, slot68.Take((int)Math.Min(Verifier.BootImageSize(slot68), slot68.Length)).ToArray(), 0x68);
                        rel = new JObj { { "active_block", ab }, { "slot68_block", sb == -2 ? (object)null : sb }, { "confirmed", ab >= 0 && sb != -1 } };
                        var dataDev = parts.FirstOrDefault(p => p.Label == "data" || p.Label == "rootfs_data")?.Device;
                        if (dataDev != null)
                        {
                            var de = z.Entries.First(e => e.Name == "restore/" + dataDev + ".img");
                            ctx.Say("check", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.listing_the_files_on_the_console"));
                            inv = Inventory.Build(new SubStream(rd, de.DataOffset, de.Size), dataDev, ctx.Cancelled);
                            if (inv.Problem == null)
                            {
                                export = TryExport(z, rd, de, expected, memberRows, ctx);
                            }
                            else export = new JObj { { "status", "unavailable" }, { "reason", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.data_storage_could_not_be_read", "problem", inv.Problem) } };
                        }
                    }
                    if (inv != null)
                    {
                        var ir = z.Add(BackupFormat.InventoryName, true, st => { var b = Json.Bytes(inv.Document); st.Write(b, 0, b.Length); });
                        expected[BackupFormat.InventoryName] = ir.sha256;
                        memberRows.Add(new JObj { { "path", BackupFormat.InventoryName }, { "role", "inventory" }, { "size", ir.info.Size }, { "sha256", ir.sha256 }, { "md5", ir.md5 }, { "source", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.data_storage_s_file_list_read") } });
                    }
                    var completed = DateTime.UtcNow;
                    var man = Manifest(o, ctx, con, id, parts, cls, rel, inv, export, memberRows, started, completed, damaged);
                    var rm = z.Add(BackupFormat.ReadmeName, true, st => { var b = System.Text.Encoding.UTF8.GetBytes(BackupFormat.Readme(Json.Parse(Json.Write(man)), desc != null)); st.Write(b, 0, b.Length); });
                    memberRows.Add(new JObj { { "path", BackupFormat.ReadmeName }, { "role", "text" }, { "size", rm.info.Size }, { "sha256", rm.sha256 }, { "md5", rm.md5 } });
                    expected[BackupFormat.ReadmeName] = rm.sha256;
                    if (desc != null)
                    {
                        // the piece checksums near the end, then the early descriptor filled in (it lists the chunk map too); the manifest lists both
                        var mj = Json.Parse(Json.Write(man));
                        var hashes = memberRows.OfType<JObj>().ToDictionary(r => (string)r["path"], r => ((string)r["sha256"], (string)r["md5"]));
                        var cmap = RepairMap.Build("chunk-map", mj, z, z.Entries.Where(e => e != desc), hashes).Bytes();
                        var cr = z.Add(BackupFormat.ChunkMapName, true, st => st.Write(cmap, 0, cmap.Length));
                        expected[BackupFormat.ChunkMapName] = cr.sha256; hashes[BackupFormat.ChunkMapName] = (cr.sha256, cr.md5);
                        memberRows.Add(new JObj { { "path", BackupFormat.ChunkMapName }, { "role", "repair" }, { "size", cr.info.Size }, { "sha256", cr.sha256 }, { "md5", cr.md5 }, { "source", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.second_copy_of_the_checksums_of") } });
                        var dmap = RepairMap.Build("descriptor", mj, z, z.Entries.Where(e => e != desc), hashes).Bytes(RepairMap.DescriptorReserve);
                        var dr = z.Fill(desc, dmap);
                        expected[BackupFormat.DescriptorName] = dr.sha256;
                        memberRows.Insert(0, new JObj { { "path", BackupFormat.DescriptorName }, { "role", "repair" }, { "size", (long)dmap.Length }, { "sha256", dr.sha256 }, { "md5", dr.md5 }, { "source", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.early_copy_of_this_member_list") } });
                    }
                    man.Set("members", memberRows.ToList());
                    z.Add(BackupFormat.ManifestName, true, st => { var b = Json.Bytes(man); st.Write(b, 0, b.Length); });
                    z.Finish();
                    Durable.Flush(fs);
                    o.Classification = cls; o.Inventory = inv;
                    rec.Set("state_text", cls.Text).Set("restore_ready", true).Set("recovery_baseline", cls.OriginalKnown && (bool)rel["confirmed"]);
                }
                rec.State("checking"); ctx.At("captured");
            }
            catch (OperationCanceledException) { rec.State("canceled", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.canceled_while_reading_the_console_nothing")); o.State = "canceled"; o.Problem = rec.Data["problem"] as string; return o; }
            catch (CaptureException ex) { rec.State("stopped", ex.Message); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.capture_engine.backup_stopped_nothing_was_written_to", "error", ex.Message); return o; }
            catch (Exception ex) when (ex is IOException || ex is CcsWorker.Shell.ShellException || ex is UnauthorizedAccessException)
            { rec.State("stopped", ex.Message); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.capture_engine.backup_stopped_nothing_was_written_to", "error", ex.Message); return o; }

            // 4. the closed file, verified from scratch (kept open for reading only from just before its check when the caller keeps it:
            // nothing can write it while it is checked, named and copied; it can still be renamed, as its publication below does)
            FileStream kept = null;
            if (ctx.KeepVerified != null)
                try { kept = new FileStream(o.PartialPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.None); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { kept = null; }
            try
            {
            ctx.Say("verify", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.verifying_the_backup_file"));
            Verification v;
            try { v = Verifier.VerifyFile(o.PartialPath, expected, ctx.Cancelled, (d, t) => ctx.Say("verify", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.verifying_the_backup_file"), d, t)); }
            catch (OperationCanceledException) { rec.State("canceled", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.canceled_while_the_backup_file_was")); o.State = "canceled"; o.Problem = rec.Data["problem"] as string; return o; }
            o.Verification = v;
            if (!v.Ok) { rec.State("damaged", string.Join(" ", v.Problems)); o.State = "damaged"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.capture_engine.backup_file_did_not_pass_its", "problems", v.Problems[0]); return o; }
            rec.Set("primary", new JObj { { "partial", o.PartialPath }, { "final", finalPath }, { "sha256", v.ArchiveSha256 }, { "bytes", v.Bytes }, { "verified_utc", Record.Now() } })
               .Set("restore_ready", v.RestoreReady).Set("recovery_baseline", v.RecoveryBaseline);
            rec.State("checked"); ctx.At("checked");
            // 5. its final name
            try { Durable.Publish(o.PartialPath, finalPath); }
            catch (IOException ex) { rec.State("stopped", ex.Message); o.State = "stopped"; o.Problem = ex.Message; return o; }
            o.PrimaryPath = finalPath; o.Bytes = v.Bytes;
            var prim = (JObj)rec.Data["primary"]; prim.Set("mtime_utc", File.GetLastWriteTimeUtc(finalPath).ToString("o", CultureInfo.InvariantCulture));
            rec.State("published"); ctx.At("published");
            if (kept != null) { var k = kept; kept = null; ctx.KeepVerified(k, finalPath, v); }   // the caller owns it now
            // 6. the second copy
            if (!second) { rec.Set("archive", null).State("complete-one-copy", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.no_second_copy_is_set_up")); o.State = "complete-one-copy"; o.CopyProblem = global::CcsBackup.L10n.Msg.T("workbench.capture_engine.no_second_copy_is_set_up"); ctx.At("complete"); return Done(o, con); }
            var copyPartial = Unique(s.ArchiveFolder, Path.GetFileNameWithoutExtension(finalPath), BackupFormat.Partial);
            var copyFinal = copyPartial.Substring(0, copyPartial.Length - ".partial".Length);
            rec.Set("archive", new JObj { { "partial", copyPartial } }).State("copying");   // recorded before it exists: an unfinished copy always belongs to this backup
            try
            {
                ctx.Say("copy", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.making_the_second_copy"));
                using (var src = new FileStream(finalPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan))
                using (var dst = Durable.CreateNew(copyPartial))
                { Streams.Copy(src, new ProgressSink(ctx.Wrap("copy", dst), n => ctx.Say("copy", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.making_the_second_copy"), n, v.Bytes), ctx.Cancelled), -1, ctx.Cancelled); Durable.Flush(dst); }
                ctx.At("copy-written");
                ctx.Say("copy", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.checking_the_second_copy"));
                var h = Durable.HashFile(copyPartial, ctx.Cancelled);
                if (h.sha256 != v.ArchiveSha256 || h.bytes != v.Bytes) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.capture_engine.second_copy_does_not_match_the"));
                ctx.At("copy-checked");
                Durable.Publish(copyPartial, copyFinal);
                o.ArchivePath = copyFinal; o.TwoCopies = true; var drive = Repair.Drives.Compare(s.ArchiveFolder, s.PrimaryFolder, out _);   // the physical drives; the volume when they cannot be told
                o.SameDisk = drive == "same" || drive == "unknown" && Durable.VolumeId(s.ArchiveFolder) == Durable.VolumeId(s.PrimaryFolder);
                rec.Set("archive", new JObj { { "final", copyFinal }, { "sha256", h.sha256 }, { "bytes", h.bytes }, { "verified_utc", Record.Now() }, { "same_disk", o.SameDisk } });
                rec.State("complete"); o.State = "complete";
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is OperationCanceledException)
            {
                o.CopyProblem = ex is OperationCanceledException ? global::CcsBackup.L10n.Msg.T("workbench.capture_engine.second_copy_was_canceled") : global::CcsBackup.L10n.Msg.T("workbench.capture_engine.second_copy_could_not_be_made", "error", ex.Message);
                rec.Set("archive", new JObj { { "partial", copyPartial }, { "problem", o.CopyProblem } }).State("complete-one-copy", o.CopyProblem);
                o.State = "complete-one-copy";
            }
            ctx.At("complete");
            return Done(o, con);
            }
            finally { kept?.Dispose(); }   // (not handed over: the check failed, was canceled or the file could not be named)
        }

        static BackupOutcome Done(BackupOutcome o, RecoveryConsole con) { con.Card("done"); return o; }

        static JObj TryExport(ZipWriter z, FileStream rd, ZipEntryInfo dataEntry, Dictionary<string, string> expected, List<object> rows, EngineContext ctx)
        {
            try
            {
                var fs = new Ext4Reader(new SubStream(rd, dataEntry.DataOffset, dataEntry.Size));
                var plan = CcsExport.Plan(fs);
                if (plan.Status != "included") return plan.Describe();
                ctx.Say("check", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.packaging_the_console_s_classic_cart"));
                var res = z.Add(BackupFormat.ExportName, false, st => CcsExport.Write(fs, plan, st), false, null, ctx.Cancelled);
                expected[BackupFormat.ExportName] = res.sha256;
                rows.Add(new JObj { { "path", BackupFormat.ExportName }, { "role", "export" }, { "size", res.info.Size }, { "sha256", res.sha256 }, { "md5", res.md5 }, { "source", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.convenience_copy_of_the_console_s") } });
                return plan.Describe().Set("path", BackupFormat.ExportName).Set("size", res.info.Size);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { return new JObj { { "status", "unavailable" }, { "reason", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.ccs_export_could_not_be_made", "error", ex.Message) } }; }
        }

        static JObj Manifest(BackupOutcome o, EngineContext ctx, RecoveryConsole con, ConsoleIdentity id, List<PartitionEntry> parts, Classification cls, JObj rel, InventoryResult inv, JObj export, List<object> rows, DateTime started, DateTime completed, List<object> damaged)
        {
            var notes = inv?.ExternalNotes ?? new List<string> { global::CcsBackup.L10n.Msg.T("workbench.capture_engine.data_storage_could_not_be_listed") };
            bool baseline = cls.OriginalKnown && (bool)rel["confirmed"] && damaged.Count == 0;
            var reasons = new List<object>();
            if (!cls.OriginalKnown) reasons.Add(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.original_nintendo_kernel_was_not_on"));
            if (!(bool)rel["confirmed"]) reasons.Add(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.startup_software_could_not_be_found"));
            if (damaged.Count > 0) reasons.Add(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.startup_stage_was_damaged_when_this"));
            long kernelPhy = rows.OfType<JObj>().Where(r => (string)r["role"] == "restore" || (string)r["role"] == "recovery").Sum(r => (long)r["size"]);
            var manifest = new JObj
            {
                { "format", BackupFormat.Format }, { "schema", BackupFormat.Schema }, { "backup_id", o.Id }, { "simulated", con.Simulated },
                { "created_utc", started.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) },
                { "completed_utc", completed.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) },
                { "scope", new JObj { { "kind", "internal" }, { "label", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.internal_console_backup") }, { "text", BackupFormat.ScopeText }, { "external_storage", notes },
                    { "not_included", new[] { global::CcsBackup.L10n.Msg.T("workbench.capture_engine.usb_or_sd_storage_connected_to"), global::CcsBackup.L10n.Msg.T("workbench.capture_engine.console_s_memory_ram_and_other"), global::CcsBackup.L10n.Msg.T("workbench.capture_engine.nand_wear_flash_translation_tables_and") } } } },
                { "tool", new JObj { { "name", ctx.ToolName }, { "version", ctx.ToolVersion }, { "engine", EngineInfo.Engine }, { "entry", ctx.Entry }, { "recovery_image", new JObj { { "id", ctx.RecoveryImageId }, { "sha256", ctx.RecoveryImageSha256 } } }, { "transport", con.Kind } } },
                { "console", new JObj { { "model", (id.Model ?? ConsoleModels.Nes).Name }, { "physical_model", (id.Model ?? ConsoleModels.Nes).Id }, { "board", id.Board }, { "region", id.Region }, { "oem_version", id.OemVersion }, { "hwid", id.Hwid }, { "tag", id.ShortTag } } },
                { Compose.Capabilities.TargetKey, (id.Model ?? ConsoleModels.Nes).TargetJson() },   // the physical model, its software and storage layout, stated
                { "layout", new JObj { { "nandinfo", id.NandInfo }, { "partition_table", id.Get("parttable") }, { "partitions", parts.Select(p => (object)new JObj { { "device", p.Device }, { "label", p.Label }, { "bytes", p.Bytes } }).ToList() }, { "kernel_view_kib", id.Get("partitions") } } },
                { "state", new JObj { { "kind", cls.Kind }, { "text", cls.Text }, { "active_md5", id.ActiveMd5 }, { "active_size", id.ActiveSize }, { "active_hakchi_entries", (long)id.ActiveHakchiEntries },
                    { "slot68", new JObj { { "present", id.Slot68Valid }, { "md5", id.Slot68Md5 }, { "size", id.Slot68Valid ? id.Slot68Size : 0 } } },
                    { "original_kernel", cls.OriginalKnown }, { "original_source", cls.OriginalSource }, { "original_release", cls.OriginalRelease },
                    { "relationship_confirmed", (bool)rel["confirmed"] }, { "relationship", rel } } },
                { "data_partition", inv == null ? null : new JObj { { "summary", inv.Summary }, { "condition", inv.Condition }, { "hakchi", inv.HakchiPresent }, { "classic_cart_studio", inv.CcsPresent } } },
                { "export", export ?? new JObj { { "status", "none" }, { "reason", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.no_data_storage_was_captured") } } },
                { "restore_ready", true }, { "recovery_baseline", baseline }, { "recovery_baseline_missing", reasons },
                { "duplication", new JObj { { "note", global::CcsBackup.L10n.Msg.T("workbench.capture_engine.reference_nand_physical_bin_holds_the") }, { "restore_and_recovery_bytes", kernelPhy }, { "physical_reference_bytes", Support.PhysicalBytes } } },
                { "members", rows },
            };
            if (damaged.Count > 0) manifest.Add("damaged_components", damaged);
            return manifest;
        }

        public static string Unique(string folder, string stem, string ext)
        {
            for (int i = 1; i < 1000; i++)
            {
                var name = stem + (i == 1 ? "" : " (" + i + ")");
                var p = Path.Combine(folder, name + ext); var fin = Path.Combine(folder, name + BackupFormat.Extension);
                if (!File.Exists(p) && !File.Exists(fin)) return p;
            }
            throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.capture_engine.too_many_backups_with_the_same", "folder", folder));
        }

        sealed class TeeStream : Stream
        {
            readonly Stream a, b; public TeeStream(Stream a, Stream b) { this.a = a; this.b = b; }
            public override void Write(byte[] x, int o, int c) { a.Write(x, o, c); b.Write(x, o, c); }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { a.Flush(); b.Flush(); }
            public override int Read(byte[] x, int o, int c) => throw new NotSupportedException();
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
        }

        sealed class ProgressSink : Stream
        {
            readonly Stream inner; readonly Action<long> p; readonly Func<bool> c; long n;
            public ProgressSink(Stream i, Action<long> p, Func<bool> c) { inner = i; this.p = p; this.c = c; }
            public override void Write(byte[] x, int o, int k) { if (c != null && c()) throw new OperationCanceledException(); inner.Write(x, o, k); n += k; p?.Invoke(n); }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
            public override long Length => n; public override long Position { get => n; set => throw new NotSupportedException(); }
            public override void Flush() => inner.Flush();
            public override int Read(byte[] x, int o, int k) => throw new NotSupportedException();
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
        }
    }

    public sealed class CaptureException : Exception { public CaptureException(string m) : base(m) { } }

    public static class Units
    {
        /// <summary>decimal units from bytes (1 GB = 1,000,000,000 bytes), as everywhere in Classic Cart Studio; under 1,000 bytes the bytes themselves (never "0 KB")</summary>
        /// <summary>a count in words: "1 file", "3 files", "1,873 files"</summary>
        public static string Count(long n, string one, string many = null) => n.ToString("N0", CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many ?? one + "s");
        /// <summary>a size for people in the person's language: the same shared rule as Compose.Units.Size</summary>
        public static string Gb(long b) => global::CcsBackup.L10n.Msg.Size(global::CcsBackup.L10n.Msg.Locale, Math.Max(0, b));
        public static string TargetLabel(string t, List<PartitionEntry> parts)
        {
            switch (t)
            {
                case "boot2": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.startup_software"); case "boot2-68": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.spare_startup_slot"); case "boot0": case "boot1": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.bootloader");
                case "parttable": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.storage_table"); case "nand": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.start_of_the_storage"); case "phy": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.whole_raw_storage_reference_copy");
            }
            var p = parts.FirstOrDefault(x => x.Device == t);
            switch (p?.Label) { case "data": case "rootfs_data": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.data_storage_games_saves_settings"); case "rootfs": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.system_storage"); case "boot": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.boot_storage"); case "private": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.console_s_private_storage"); case "UDISK": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.user_storage"); }
            return t;
        }
        public static string SourceText(string t)
        {
            switch (t)
            {
                case "boot2": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.sunxi_flash_read_boot2_the_startup");
                case "boot2-68": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.sunxi_flash_read_boot2_68_hakchi");
                case "boot0": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.sunxi_flash_read_boot0_reference_only"); case "boot1": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.sunxi_flash_read_boot1_reference_only");
                case "parttable": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.sunxi_part_the_storage_table_as");
                case "nand": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.read_of_the_logical_device_dev");
                case "phy": return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.sntool_sunxi_flash_phy_read_0");
            }
            return global::CcsBackup.L10n.Msg.T("workbench.capture_engine.read_of_the_logical_partition_dev", "value", t);
        }
    }
}
