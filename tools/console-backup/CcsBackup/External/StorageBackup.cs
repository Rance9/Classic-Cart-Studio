// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Back Up USB or SD Storage: one storage backup file (ExternalFormat.cs) of one or more USB drives, SD cards, folders on them or drive image
// files, without any console and without a console backup. The order of what is written makes an interruption safe (the source is only
// read; a Windows program that is closed, crashes or is ended at any point leaves a .partial file or a record that is not complete, and no
// such file is ever offered as a backup):
//   1. the selection checked: each source exists; the backup location is not inside a selected folder, and a whole drive is never backed up
//      onto itself; the files and folders sources listed (the actual selected bytes); enough free space for the file, its additional copy
//      and its recovery data. A connected drive copied whole (one per backup) is described as Windows reports it, needs to be a USB drive
//      or SD card, and must hold neither the backup location nor the additional-copy location; then, before anything is written, Windows
//      is asked once for administrator permission and Workbench's administrator step checks the drive again and locks its volumes
//      (RawDiskClient.OpenRead). A refused permission prompt or a refused drive ends the backup with nothing written.
//   2. the operation record (state "reading") and a new, uniquely named "<name>.zip.partial"
//   3. README, then each source in turn (FileCapture / ImageCapture), maps as the records fill, then every map's copy and the manifest;
//      the file closed and flushed (record: "checking")
//   4. the closed file verified from scratch (StorageVerifier), every member compared with what was computed while it was written
//      (record: "checked", with the file's SHA-256)
//   5. renamed to "<name>.zip", never over a file (record: "published")
//   6. the additional copy (in the additional-copy location's "USB and SD Backups" folder): written as its own .partial, read back in full
//      and compared, renamed (record: "copying", then "complete", or "complete-one-copy" with the reason)
//   7. recovery data (PAR2) when asked for, made for the checked file and checked (StorageRepair.Protect)
// A backup whose scope is incomplete (a file that could not be read or changed while it was read, a folder that could not be listed, a
// source that changed) is still a verified FILE, but it says so everywhere: its manifest, the record and the result. It is never called
// complete storage protection (StorageOutcome.Protected).
//   BackUpVolumesNow   the entry point another task uses before it changes USB or SD storage ("back up these volumes now, verified"):
//                      the same run, and Protected only when EVERY requested volume was captured completely and the file verified.
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CcsBackup.External
{
    public sealed class StorageRefusedException : Exception { public StorageRefusedException(string m) : base(m) { } }

    /// <summary>One source to back up.</summary>
    public sealed class StorageRequest
    {
        /// <summary>files mode: a drive's root ("E:\") or a folder; image mode: a drive image file</summary>
        public string Path;
        /// <summary>"files" (Files and folders, the default) or "image" (Whole drive image)</summary>
        public string Mode = "files";
        /// <summary>files mode: the folders to include, relative to Path ("/saves", "/hakchi/games"); null or empty: everything</summary>
        public List<string> Folders;
        /// <summary>files mode at a drive's root: include Windows' own folders (System Volume Information, $RECYCLE.BIN)</summary>
        public bool IncludeSystemFolders;
        /// <summary>image mode of a connected drive by its number (-1: Path is an image file)</summary>
        public int DiskNumber = -1;
        /// <summary>image mode of a connected drive: its identity when it was chosen (the drive must still be exactly that one), or null</summary>
        public DiskIdentity Disk;
    }

    public sealed class StorageOptions
    {
        public Settings Settings; public string Destination;
        /// <summary>null: make the additional copy when the settings name an additional-copy location</summary>
        public bool? SecondCopy;
        /// <summary>recovery data (PAR2) as a percentage of the file (0: none)</summary>
        public int ParityPercent;
        public string Purpose, Entry = "workbench", ToolName = "CCS Console Workbench", ToolVersion = EngineInfo.Version;
        public Func<bool> Cancelled = () => false;
        public Action<EngineProgress> Progress = _ => { };
        /// <summary>tests only: called after the first block of each file (or after each region) is read, to change the source meanwhile</summary>
        internal Action<string> DuringFile;
        /// <summary>tests only: called at each durable boundary (a crash there leaves what that step left)</summary>
        internal Action<string> Boundary;
        internal void Say(string phase, string text, long done = 0, long total = 0) => Progress?.Invoke(new EngineProgress { Phase = phase, Text = text, Done = done, Total = total });
        internal void At(string b) => Boundary?.Invoke(b);
    }

    public sealed class StorageSourceResult
    {
        public string Id, Mode, Label; public SourceIdentity Identity; public bool Complete;
        /// <summary>files mode: the folders chosen (relative to the source, "/" for everything); null in image mode</summary>
        public List<string> Selected;
        public long Files, Folders, Links, Bytes, Unreadable, Changed;
        public readonly List<(string path, string why)> Omitted = new List<(string, string)>();
        public readonly List<string> Problems = new List<string>();
        public DateTime StartedUtc, FinishedUtc; public JObj Summary = new JObj();
    }

    public sealed class StorageOutcome
    {
        /// <summary>complete | complete-one-copy | refused | canceled | failed</summary>
        public string State, Problem, Id, PrimaryPath, ArchivePath, PartialPath, RecordFile, Sha256, CopyProblem, ParityText, ConsistencyText;
        public long Bytes; public bool ScopeComplete, ParityOk, SameDisk, ElevationDeclined; public string SameDrive;
        public readonly List<StorageSourceResult> Sources = new List<StorageSourceResult>();
        public StorageVerification Verification;
        public bool Ok => State == "complete" || State == "complete-one-copy";
        /// <summary>a verified backup file of every requested source, each captured completely: the only state another task may treat as
        /// its protective backup of that storage</summary>
        public bool Protected => Ok && ScopeComplete && Sources.All(s => s.Complete);
    }

    public sealed class StorageEstimate
    {
        public string Problem; public long DataBytes, Files, Folders, ImageBytes, BackupBytes, CopyBytes, ParityBytes, WorkspaceBytes, TotalBytes, FreeBytes = -1;
        public readonly List<(StorageRequest req, SourceIdentity id, ScanPlan plan)> Sources = new List<(StorageRequest, SourceIdentity, ScanPlan)>();
        public bool Fits => FreeBytes < 0 || TotalBytes <= FreeBytes;
        /// <summary>why a backup of used files is smaller than the drive and a whole drive image is not (from the actual numbers)</summary>
        public string SizeNote;
    }

    public static class StorageBackup
    {
        /// <summary>what Windows reports about this PC's drives (tests: stand-in drives)</summary>
        public static IDiskQueries DiskQueries { get; internal set; } = WindowsDiskQueries.Instance;
        /// <summary>which drives the window lets through to the administrator step (the step decides again with its own policy); the product's
        /// is UsbAndSd, and only a test program on a disposable test machine sets another</summary>
        internal static RawDiskPolicy WindowPolicy = RawDiskPolicy.UsbAndSd;
        public static string Folder(Settings s) => Path.Combine(s.PrimaryFolder, ExternalFormat.FolderName);
        public static string SecondFolder(Settings s) => string.IsNullOrEmpty(s.ArchiveFolder) ? null : Path.Combine(s.ArchiveFolder, ExternalFormat.FolderName);

        static string Root(string p) { try { return Path.GetPathRoot(Path.GetFullPath(p)); } catch (Exception) { return null; } }
        static bool Inside(string path, string folder)
        {
            var a = Path.GetFullPath(path).TrimEnd('\\') + "\\"; var b = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>the selection checked and the files and folders sources listed: the actual selected bytes, the size of the backup, its
        /// additional copy, its recovery data and room to repair it later; throws StorageRefusedException when the selection cannot be used</summary>
        public static StorageEstimate Estimate(IList<StorageRequest> reqs, string destination, bool secondCopy, int parityPercent, Func<bool> cancelled = null)
        {
            var e = new StorageEstimate();
            if (reqs == null || reqs.Count == 0) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.choose_at_least_one_usb_drive"));
            if (reqs.Count > ExternalFormat.MaxSources) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.one_backup_can_hold_at_most", "max_sources", ExternalFormat.MaxSources.ToString()));
            foreach (var r in reqs)
            {
                if (r.Mode != "files" && r.Mode != "image") throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.choose_files_and_folders_or_whole"));
                if (r.Mode == "image" && r.DiskNumber >= 0)
                {
                    if (!Gate.StorageRawReads) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.back_up_its_files_and_folders", "storage_raw_text", Gate.StorageRawText));
                    if (reqs.Count(x => x.Mode == "image" && x.DiskNumber >= 0) > 1) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.one_backup_can_copy_one_connected"));
                    var entry = DiskQueries.Disks().FirstOrDefault(d => d.Number == r.DiskNumber); var did = entry == null ? null : DiskQueries.Describe(entry);
                    if (did == null) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.that_drive_is_no_longer_connected"));
                    if (did.Bytes <= 0) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.that_drive_reports_no_size_there"));
                    if (r.Disk != null && r.Disk.Differs(did) != null) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.drive_connected_now_is_not_the", "differs", r.Disk.Differs(did)));
                    if (!WindowPolicy.Allows(did.Bus)) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.that_drive_is_not_a_usb", "bus_text", did.BusText));
                    if (did.Number == DiskQueries.SystemDisk()) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.that_is_the_drive_windows_runs"));
                    if (destination != null)
                    {
                        var dd = DiskQueries.DisksOf(destination);
                        if (dd == null) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.which_drive_holds_the_backup_location"));
                        if (dd.Contains(did.Number)) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.backup_location_is_on_the_drive"));
                    }
                    r.Disk = did;
                    var sid = did.ToSource(); e.Sources.Add((r, sid, null)); e.ImageBytes += did.Bytes;
                    continue;
                }
                if (r.Mode == "image")
                {
                    if (string.IsNullOrEmpty(r.Path) || !File.Exists(r.Path)) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.drive_image_file_was_not_found", "path", r.Path));
                    var id = Devices.ForImage(r.Path); e.Sources.Add((r, id, null)); e.ImageBytes += id.TotalBytes;
                    if (destination != null && string.Equals(Path.GetDirectoryName(Path.GetFullPath(r.Path)).TrimEnd('\\'), Path.GetFullPath(destination).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && Path.GetFileName(r.Path).StartsWith("USB and SD Backup", StringComparison.OrdinalIgnoreCase))
                        throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.that_file_is_a_storage_backup"));
                    continue;
                }
                if (string.IsNullOrEmpty(r.Path) || !Directory.Exists(r.Path)) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.drive_or_folder_was_not_found", "path", r.Path));
                var plan = FileCapture.Scan(r.Path, r.Folders, r.IncludeSystemFolders, cancelled);
                if (destination != null)
                {
                    foreach (var f in plan.Folders)
                    {
                        var abs = Path.Combine(Path.GetFullPath(r.Path), f.TrimStart('/').Replace('/', '\\'));
                        if (Inside(destination, abs)) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.backup_location_is_inside_a_folder"));
                    }
                    if (plan.Identity.Kind == SourceKind.Volume && plan.Folders.Contains("/") && string.Equals(Root(destination), Root(r.Path), StringComparison.OrdinalIgnoreCase))
                        throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.backup_location_is_on_the_drive_being_backed"));
                }
                e.Sources.Add((r, plan.Identity, plan)); e.DataBytes += plan.Bytes; e.Files += plan.Files; e.Folders += plan.FolderCount;
            }
            if (e.Sources.Select(x => x.id.Key + "|" + x.req.Mode).Distinct().Count() != e.Sources.Count) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.same_source_is_chosen_twice"));
            long entries = e.Sources.Sum(x => x.plan?.Items.Count ?? 0);
            long payload = e.DataBytes + e.ImageBytes;
            long pieces = payload / ExternalFormat.ChunkSize + entries / 2000 + 16;
            e.BackupBytes = payload + entries * 160 + pieces * 150 + 2_000_000;   // payload once, the lists, two copies of the maps, the ZIP structure
            e.CopyBytes = secondCopy ? e.BackupBytes : 0;
            e.ParityBytes = parityPercent > 0 ? e.BackupBytes * parityPercent / 100 + 1_000_000 : 0;
            e.WorkspaceBytes = e.BackupBytes;   // a repair writes a new file of the same size beside it (only when one is needed)
            e.TotalBytes = e.BackupBytes + e.ParityBytes + CaptureEngine.Reserve;
            if (destination != null) { try { Directory.CreateDirectory(destination); } catch (Exception) { } e.FreeBytes = Durable.FreeBytes(destination); }
            var used = e.Sources.Where(x => x.plan != null).ToList();
            e.SizeNote = global::CcsBackup.L10n.Msg.T("workbench.storage_backup.additional_copy_needs_the_same_space", "form", (used.Count > 0 ? "yes" + "_" + (used.Any(x => x.id.Kind == SourceKind.Volume && x.id.TotalBytes > 0) ? "yes" : "no") : "no") + "_" + (e.ImageBytes > 0 ? "yes" : "no"), "size", (used.Count > 0) ? (object)(Units.Gb(e.DataBytes)) : null, "list", (used.Count > 0) && (used.Any(x => x.id.Kind == SourceKind.Volume && x.id.TotalBytes > 0)) ? (object)(string.Join(" and ", used.Where(x => x.id.Kind == SourceKind.Volume && x.id.TotalBytes > 0).Select(x => "a " + Units.Gb(x.id.TotalBytes) + " drive"))) : null, "size_2", (e.ImageBytes > 0) ? (object)(Units.Gb(e.ImageBytes)) : null);
            return e;
        }

        /// <summary>"back up these volumes now, verified": one new storage backup of exactly these sources in the backup location (additional
        /// copy as the settings say, no recovery data unless asked); check Protected before changing any of that storage</summary>
        /// <summary>tests only: false writes files backups as versions before the "selected" field did (without the folders chosen)</summary>
        internal static bool RecordSelected = true;

        public static StorageOutcome BackUpVolumesNow(IList<StorageRequest> volumes, Settings settings, string purpose, Func<bool> cancelled = null, Action<EngineProgress> progress = null)
            => Run(volumes, new StorageOptions { Settings = settings, Purpose = purpose, Cancelled = cancelled ?? (() => false), Progress = progress ?? (_ => { }) });

        public static StorageOutcome Run(IList<StorageRequest> reqs, StorageOptions opt)
        {
            var o = new StorageOutcome(); var s = opt.Settings ?? throw new ArgumentException("settings are needed");
            var dest = opt.Destination ?? Folder(s);
            bool second = opt.SecondCopy ?? !string.IsNullOrEmpty(s.ArchiveFolder);
            var secondDir = second ? SecondFolder(s) : null;   // null when no additional-copy location is set
            StorageEstimate est;
            opt.Say("scan", global::CcsBackup.L10n.Msg.T("workbench.storage_backup.listing_the_files_to_back_up"));
            try
            {
                try { Directory.CreateDirectory(dest); } catch (Exception ex) { throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.backup_location_could_not_be_created", "error", ex.Message)); }
                est = Estimate(reqs, dest, secondDir != null, opt.ParityPercent, opt.Cancelled);
                if (!est.Fits) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.there_is_not_enough_free_space", "size", Units.Gb(est.TotalBytes), "size_2", Units.Gb(est.FreeBytes)));
                if (secondDir != null)
                {
                    try { Directory.CreateDirectory(secondDir); } catch (Exception ex) { throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.additional_copy_location_could_not_be", "error", ex.Message)); }
                    foreach (var x in est.Sources.Where(x => x.req.Mode == "image" && x.req.DiskNumber >= 0))
                    {
                        var dd = DiskQueries.DisksOf(secondDir);
                        if (dd == null || dd.Contains(x.req.DiskNumber)) throw new StorageRefusedException(dd == null ? global::CcsBackup.L10n.Msg.T("workbench.storage_backup.which_drive_holds_the_additional_copy") : global::CcsBackup.L10n.Msg.T("workbench.storage_backup.additional_copy_location_is_on_the"));
                    }
                    long f2 = Durable.FreeBytes(secondDir); bool sameVol = Durable.VolumeId(secondDir) == Durable.VolumeId(dest);
                    long need2 = sameVol ? est.TotalBytes + est.CopyBytes : est.CopyBytes + CaptureEngine.Reserve;
                    if (f2 >= 0 && f2 < need2) throw new StorageRefusedException(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.there_is_not_enough_free_space_for_the", "size", Units.Gb(need2), "size_2", Units.Gb(f2)));
                }
            }
            catch (StorageRefusedException ex) { o.State = "refused"; o.Problem = ex.Message; return o; }
            catch (OperationCanceledException) { o.State = "canceled"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_backup.canceled_before_anything_was_copied"); return o; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_backup.source_could_not_be_read_nothing", "error", ex.Message); return o; }
            // a connected drive copied whole: Windows' permission asked for once, the drive checked again and its volumes locked by the
            // administrator step, all before anything is written here
            RawDiskSession raw = null;
            var whole = est.Sources.FirstOrDefault(x => x.req.Mode == "image" && x.req.DiskNumber >= 0);
            if (whole.req != null)
            {
                opt.Say("elevate", global::CcsBackup.L10n.Msg.T("workbench.storage_backup.asking_windows_for_administrator_permission_to"));
                var protect = new List<ProtectedPath> { new ProtectedPath(dest, global::CcsBackup.L10n.Msg.T("workbench.storage_backup.your_backup_location")), new ProtectedPath(s.RecordsFolder, global::CcsBackup.L10n.Msg.T("workbench.storage_backup.workbench_s_records")) };
                if (secondDir != null) protect.Add(new ProtectedPath(secondDir, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.your_additional_copy_location")));
                raw = RawDiskClient.OpenRead(whole.req.Disk, ExternalFormat.RegionSizeFor(whole.req.Disk.Bytes), protect, opt.Cancelled);
                if (raw.Refusal != null)
                {
                    o.State = raw.Canceled ? "canceled" : "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_backup.nothing_was_copied", "refusal", raw.Refusal); o.ElevationDeclined = raw.Declined;
                    raw.Dispose(); return o;
                }
            }
            try { return RunOpened(reqs, opt, o, s, dest, secondDir, est, raw); }
            finally { raw?.Dispose(); }
        }

        static StorageOutcome RunOpened(IList<StorageRequest> reqs, StorageOptions opt, StorageOutcome o, Settings s, string dest, string secondDir, StorageEstimate est, RawDiskSession raw)
        {

            var started = DateTime.Now; var startedUtc = DateTime.UtcNow;
            o.Id = startedUtc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var label = est.Sources.Count == 1 ? est.Sources[0].id.Display : est.Sources.Count + " sources";
            o.PartialPath = CaptureEngine.Unique(dest, ExternalFormat.FileStem(started, label), ExternalFormat.Partial);
            var finalPath = o.PartialPath.Substring(0, o.PartialPath.Length - ".partial".Length);
            Record rec;
            try { rec = Record.Start(s.RecordsFolder, o.Id, "storage", new JObj { { "entry", opt.Entry }, { "purpose", opt.Purpose }, { "label", label }, { "sources", est.Sources.Select(x => (object)new JObj { { "display", x.id.Display }, { "key", x.id.Key }, { "mode", x.req.Mode } }).ToList() }, { "primary", new JObj { { "partial", o.PartialPath }, { "final", finalPath } } } }); }
            catch (Exception ex) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_backup.backup_location_cannot_be_written_choose", "error", ex.Message); return o; }
            o.RecordFile = rec.File; rec.State("reading"); opt.At("record-started");
            var counters = new FileCapture.Counters { Total = est.DataBytes + est.ImageBytes };
            StorageWriter w = null;
            try
            {
                using (var fs = Durable.CreateNew(o.PartialPath))
                {
                    w = new StorageWriter(fs, o.Id, started);
                    var srcJson = new List<object>();
                    for (int i = 0; i < est.Sources.Count; i++)
                    {
                        var (r, id, _) = est.Sources[i];
                        srcJson.Add(new JObj { { "id", ExternalFormat.SourceId(i + 1) }, { "mode", r.Mode }, { "label", id.Display } });
                    }
                    var readme = Encoding.UTF8.GetBytes(ExternalFormat.Readme(Json.Parse(Json.Write(new JObj { { "created_utc", Words.Utc(startedUtc) }, { "tool", new JObj { { "name", opt.ToolName }, { "version", opt.ToolVersion } } }, { "sources", srcJson } }))));
                    w.Add(ExternalFormat.ReadmeName, true, st => st.Write(readme, 0, readme.Length));
                    for (int i = 0; i < est.Sources.Count; i++)
                    {
                        var (r, id, plan) = est.Sources[i]; var src = ExternalFormat.SourceId(i + 1);
                        var sr = new StorageSourceResult { Id = src, Mode = r.Mode, Identity = id, Label = id.Display, StartedUtc = DateTime.UtcNow };
                        o.Sources.Add(sr);
                        var c = new FileCapture.Counters { Done = counters.Done, Total = counters.Total };
                        bool clean;
                        if (r.Mode == "files")
                        {
                            foreach (var om in plan.Omitted) sr.Omitted.Add(om);
                            sr.Selected = RecordSelected ? plan.Folders.ToList() : null;
                            clean = FileCapture.Write(w, src, plan, opt, c);
                            var after = Devices.ForFolder(r.Path);
                            if (after.Key != id.Key) { clean = false; c.Problems.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.drive_s_identity_changed_while_it")); }
                            sr.Summary.Set("files", plan.Files); sr.Summary.Set("folders", plan.FolderCount); sr.Summary.Set("links", plan.Links); sr.Summary.Set("bytes", plan.Bytes);
                        }
                        else if (r.DiskNumber >= 0) clean = ImageCapture.WriteDisk(w, src, raw, opt, c, sr.Summary);
                        else clean = ImageCapture.Write(w, src, r.Path, opt, c, sr.Summary);
                        counters.Done = c.Done;
                        sr.FinishedUtc = DateTime.UtcNow; sr.Complete = clean;
                        sr.Files = c.Files; sr.Folders = c.Folders; sr.Links = c.Links; sr.Bytes = c.Bytes; sr.Unreadable = c.Unreadable; sr.Changed = c.Changed; sr.Problems.AddRange(c.Problems);
                        rec.Set("progress", src + " " + r.Mode).Save(); opt.At("source-done");
                    }
                    o.ScopeComplete = o.Sources.All(x => x.Complete);
                    o.ConsistencyText = Consistency(o.Sources);
                    rec.State("finishing"); opt.At("before-manifest");
                    w.Finish(maps => Manifest(o, opt, startedUtc, w, maps));
                }
                opt.At("partial-closed");
                rec.State("checking");
                opt.Say("verify", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_the_backup_file"));
                var v = StorageVerifier.Verify(o.PartialPath, w.Expected, opt.Cancelled, (d, t) => opt.Say("verify", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_the_backup_file"), d, t));
                o.Verification = v;
                if (!v.Ok) { rec.Set("problem", v.Problems[0]); rec.State("damaged"); o.State = "failed"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_backup.backup_file_did_not_pass_its", "problems", v.Problems[0]); return o; }
                o.Sha256 = v.ArchiveSha256; o.Bytes = v.Bytes;
                rec.Set("primary", new JObj { { "partial", o.PartialPath }, { "final", finalPath }, { "sha256", v.ArchiveSha256 }, { "bytes", v.Bytes } }).Set("scope_complete", o.ScopeComplete); rec.State("checked"); opt.At("checked");
                Durable.Publish(o.PartialPath, finalPath); o.PrimaryPath = finalPath; o.PartialPath = null;
                var fi = new FileInfo(finalPath);
                rec.Set("primary", new JObj { { "final", finalPath }, { "sha256", v.ArchiveSha256 }, { "bytes", v.Bytes }, { "mtime_utc", fi.LastWriteTimeUtc.ToString("o", CultureInfo.InvariantCulture) }, { "verified_utc", Record.Now() } });
                rec.State("published"); opt.At("published");
            }
            catch (OperationCanceledException) { rec.State("canceled"); o.State = "canceled"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_backup.canceled_the_unfinished_file_is_not"); TryDelete(o.PartialPath); return o; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.ComponentModel.Win32Exception || ex is StorageRefusedException)
            { rec.Set("problem", ex.Message); rec.State("stopped"); o.State = "failed"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.storage_backup.backup_stopped_the_unfinished_file_is", "error", ex.Message); TryDelete(o.PartialPath); return o; }
            // the additional copy
            o.State = "complete-one-copy";
            if (secondDir != null)
            {
                rec.State("copying");
                var r2 = Repair.SecondCopy.Make(o.PrimaryPath, secondDir, new Repair.RepairOptions { Cancelled = opt.Cancelled, SaveReport = false, Progress = p => opt.Say("copy", global::CcsBackup.L10n.Msg.T("workbench.storage_backup.making_the_additional_copy"), p.Done, p.Total) });
                if (r2.Outcome == "copied") { o.ArchivePath = r2.OutputPath; o.SameDrive = r2.SameDrive; o.SameDisk = r2.SameDrive == "same"; rec.Set("archive", new JObj { { "final", r2.OutputPath }, { "same_disk", o.SameDisk }, { "verified_utc", Record.Now() } }); o.State = "complete"; }
                else { o.CopyProblem = r2.Text; rec.Set("archive", new JObj { { "problem", r2.Text } }); }
            }
            if (opt.ParityPercent > 0)
            {
                var p = StorageRepair.Protect(o.PrimaryPath, opt.ParityPercent, (t, d, n) => opt.Say("parity", t, d, n), opt.Cancelled);
                o.ParityOk = p.Ok; o.ParityText = p.Text; rec.Set("parity", new JObj { { "ok", p.Ok }, { "text", p.Text } });
            }
            rec.State(o.State); opt.At("complete");
            return o;
        }

        static void TryDelete(string p) { try { if (p != null && File.Exists(p)) File.Delete(p); } catch (Exception) { } }

        /// <summary>when each source was read, in plain words: never one snapshot when there are several</summary>
        public static string Consistency(IList<StorageSourceResult> src)
        {
            string W(DateTime t) => t.ToLocalTime().ToString("h:mm:ss tt", CultureInfo.GetCultureInfo("en-US"));
            string Day(DateTime t) => t.ToLocalTime().ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
            if (src.Count == 1)
            {
                var x = src[0];
                return global::CcsBackup.L10n.Msg.T("workbench.storage_backup.was_read_on_from_to_each", "form", (x.Mode == "image" && x.Identity?.Kind == SourceKind.Disk ? "yes" + "_" + (x.Complete ? "yes" : "no") : "no" + "_" + (x.Mode == "image" ? "yes" : "no")), "label", x.Label, "day", Day(x.StartedUtc), "w", W(x.StartedUtc), "w_2", W(x.FinishedUtc));
            }
            return global::CcsBackup.L10n.Msg.T("workbench.storage_backup.sources_were_read_one_after_another", "src_count", src.Count.ToString(), "list", string.Join("; ", src.Select(x => x.Label + " from " + W(x.StartedUtc) + " to " + W(x.FinishedUtc))), "day", Day(src[0].StartedUtc));
        }

        static JObj Manifest(StorageOutcome o, StorageOptions opt, DateTime startedUtc, StorageWriter w, List<MapListing> maps)
        {
            var content = w.Entries.Where(e => !ExternalFormat.IsMap(e.Name)).Select(e => e.Name).ToList();
            string namesSha; using (var h = SHA256.Create()) namesSha = Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", content))));
            var notIncluded = new List<object> { global::CcsBackup.L10n.Msg.T("workbench.storage_backup.console_s_built_in_storage_that") };
            foreach (var x in o.Sources)
            {
                foreach (var om in x.Omitted) notIncluded.Add(x.Label + ": " + om.path + " (" + om.why + ")");
                if (x.Unreadable > 0) notIncluded.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.files_could_not_be_read", "label", x.Label, "count", x.Unreadable));
                if (x.Changed > 0) notIncluded.Add(global::CcsBackup.L10n.Msg.T("workbench.storage_backup.files_changed_while_they_were_copied", "label", x.Label, "count", x.Changed));
            }
            return new JObj
            {
                { "format", ExternalFormat.Format }, { "schema", ExternalFormat.Schema }, { "backup_id", o.Id },
                { "created_utc", Words.Utc(startedUtc) }, { "completed_utc", Words.Utc(DateTime.UtcNow) },
                { "tool", new JObj { { "name", opt.ToolName }, { "version", opt.ToolVersion }, { "engine", EngineInfo.Engine }, { "entry", opt.Entry } } },
                { "purpose", opt.Purpose },
                { "scope", new JObj
                    {
                        { "complete", o.ScopeComplete },
                        { "text", o.ScopeComplete ? global::CcsBackup.L10n.Msg.T("workbench.storage_backup.everything_selected_was_copied_and_every") : global::CcsBackup.L10n.Msg.T("workbench.storage_backup.not_everything_selected_was_copied_as") },
                        { "consistency", o.ConsistencyText }, { "not_included", notIncluded },
                    } },
                { "sources", o.Sources.Select(x => (object)new JObj
                    {
                        { "id", x.Id }, { "mode", x.Mode }, { "label", x.Label }, { "identity", x.Identity.ToJson() }, { "complete", x.Complete },
                        { "selected", x.Selected == null ? null : x.Selected.Cast<object>().ToList() },
                        { "started_utc", Words.Utc(x.StartedUtc) }, { "finished_utc", Words.Utc(x.FinishedUtc) },
                        { "omitted", x.Omitted.Select(om => (object)new JObj { { "path", om.path }, { "why", om.why } }).ToList() },
                        { "problems", x.Problems.Take(500).Cast<object>().ToList() }, { "problem_count", (long)x.Problems.Count },
                        { "summary", x.Summary },
                        { "metadata", x.Mode == "files"
                            ? new JObj { { "kept", new List<object> { global::CcsBackup.L10n.Msg.T("workbench.storage_backup.file_contents_and_sizes"), global::CcsBackup.L10n.Msg.T("workbench.storage_backup.folder_tree_empty_folders_included"), global::CcsBackup.L10n.Msg.T("workbench.storage_backup.creation_last_write_and_last_access"), global::CcsBackup.L10n.Msg.T("workbench.storage_backup.read_only_hidden_system_and_archive") } },
                                         { "not_kept", new List<object> { global::CcsBackup.L10n.Msg.T("workbench.storage_backup.permissions_and_owners_windows_security_settings"), global::CcsBackup.L10n.Msg.T("workbench.storage_backup.alternate_data_streams"), global::CcsBackup.L10n.Msg.T("workbench.storage_backup.extended_attributes_their_size_is_recorded"), global::CcsBackup.L10n.Msg.T("workbench.storage_backup.short_8_3_names"), global::CcsBackup.L10n.Msg.T("workbench.storage_backup.links_listed_not_followed_or_copied") } } }
                            : new JObj { { "kept", new List<object> { global::CcsBackup.L10n.Msg.T("workbench.storage_backup.every_byte_of_the_drive_its") } },
                                         { "not_kept", new List<object> { global::CcsBackup.L10n.Msg.T("workbench.storage_backup.nothing_on_the_drive_is_left") } } } },
                    }).ToList() },
                { "maps", maps.Select(m => (object)StorageWriter.ListingJson(m)).ToList() },
                { "members", (long)content.Count }, { "member_names_sha256", namesSha },
                { "payload_bytes", w.Entries.Where(e => ExternalFormat.IsPayload(e.Name)).Sum(e => e.Size) },
            };
        }
    }
}
