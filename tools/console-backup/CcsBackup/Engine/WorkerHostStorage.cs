// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The controlled worker's USB and SD storage requests (WorkerHost.cs has the rest of the worker): Classic Cart Studio's Back Up Console offers
// to back up the console's own USB drives and SD cards too. The console is switched off, the drive or card is connected to this PC, and the
// same storage backup as Workbench's Back Up USB or SD Storage (StorageBackup) saves it in the backup folder's "USB and SD Backups". No
// console takes part, and the console lock is not taken: nothing here reads or writes a console.
//   {"cmd":"storage-list"}
//             the USB drives and SD cards connected now (Devices.Connected: removable volumes, or volumes on a USB, SD or MMC drive; never
//             the drive Windows runs from): {"event":"result","operation":"storage-list","state":"listed","drives":[SourceIdentity…],"image":…}
//   {"cmd":"storage-check","sources":[{"key":…,"mode":"files"|"image"}]}
//             the chosen drives checked as the backup checks them (StorageBackup.Estimate: still connected as they were, the backup location
//             not on them, enough free space): {"event":"result","operation":"storage-check","state":"estimated",…} or "refused"
//   {"cmd":"storage-backup","sources":[…]}
//             the backup itself (StorageBackup.Run): progress events, then {"event":"result","operation":"storage-backup","state":…}
// A drive is named by its key (SourceIdentity.Key, from what Windows reports about it: drive serial, model, size, volume serial, file system):
// each request lists the drives again, and a key that is not connected now is refused before anything is read. Image mode of a connected
// drive asks Windows for administrator permission (RawDiskClient), only where Gate.StorageRawReads allows it.
// Tests only: CCS_TEST_STORAGE_DRIVES names a JSON file whose folders stand in for connected drives ({"drives":[{"root","label",
// "file_system","total_bytes","bus"}]}); nothing else changes.
using CcsBackup.External;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CcsBackup.Engine
{
    public static partial class WorkerHost
    {
        internal const string StorageStandInVar = "CCS_TEST_STORAGE_DRIVES";

        /// <summary>the drives connected now (or the tests' stand-in folders)</summary>
        static List<SourceIdentity> ConnectedDrives()
        {
            var f = Environment.GetEnvironmentVariable(StorageStandInVar);
            if (string.IsNullOrEmpty(f)) return Devices.Connected();
            var list = new List<SourceIdentity>();
            foreach (var d in (Json.Parse(File.ReadAllText(f)).A("drives") ?? new List<object>()).OfType<Dictionary<string, object>>())
            {
                var root = d.S("root"); if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                var id = Devices.ForFolder(root);
                id.Kind = SourceKind.Volume; id.RelativePath = "\\"; id.Root = root; id.Removable = true; id.DiskNumber = -1;
                id.Label = d.S("label"); id.FileSystem = d.S("file_system"); id.BusType = d.S("bus") ?? "USB";
                if (d.L("total_bytes") > 0) id.TotalBytes = d.L("total_bytes");
                id.MakeKey(); list.Add(id);
            }
            return list;
        }

        sealed partial class Session
        {
            static bool IsStorageCmd(string cmd) => cmd == "storage-list" || cmd == "storage-check" || cmd == "storage-backup";

            int StorageOp(Dictionary<string, object> req)
            {
                var cmd = req.S("cmd");
                List<SourceIdentity> now;
                try { now = ConnectedDrives(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException)
                { Send(new JObj { { "event", "result" }, { "operation", cmd }, { "state", "failed" }, { "problem", ex.Message } }); return 1; }
                if (cmd == "storage-list")
                {
                    Send(new JObj { { "event", "result" }, { "operation", cmd }, { "state", "listed" }, { "image", Gate.StorageRawReads },
                                    { "drives", now.Select(x => { var j = x.ToJson(); j.Set("kind", x.BusType == "SD" || x.BusType == "MMC" ? "sd" : "usb"); return (object)j; }).ToList() } });
                    return 0;
                }
                // the chosen drives, each by its key: connected now exactly as it was listed, or refused before anything is read
                var reqs = new List<StorageRequest>();
                foreach (var s in (req.A("sources") ?? new List<object>()).OfType<Dictionary<string, object>>())
                {
                    var id = now.FirstOrDefault(x => x.Key == s.S("key"));
                    if (id == null) return StorageRefused(cmd, global::CcsBackup.L10n.Msg.T("workbench.worker_host_storage.drive_not_connected"));
                    var mode = s.S("mode") == "image" ? "image" : "files";
                    if (mode == "image" && id.DiskNumber < 0) return StorageRefused(cmd, global::CcsBackup.L10n.Msg.T("workbench.worker_host_storage.drive_not_connected"));
                    reqs.Add(mode == "image" ? new StorageRequest { Path = id.Root, Mode = "image", DiskNumber = id.DiskNumber } : new StorageRequest { Path = id.Root });
                }
                if (reqs.Count == 0) return StorageRefused(cmd, global::CcsBackup.L10n.Msg.T("workbench.storage_backup.choose_at_least_one_usb_drive"));
                var settings = loadSettings();
                if (cmd == "storage-check")
                {
                    try
                    {
                        var e = StorageBackup.Estimate(reqs, StorageBackup.Folder(settings), !string.IsNullOrEmpty(settings.ArchiveFolder), 0, () => cancel);
                        Send(new JObj { { "event", "result" }, { "operation", cmd }, { "state", "estimated" }, { "data_bytes", e.DataBytes }, { "image_bytes", e.ImageBytes }, { "backup_bytes", e.BackupBytes },
                                        { "copy_bytes", e.CopyBytes }, { "total_bytes", e.TotalBytes }, { "free_bytes", e.FreeBytes }, { "fits", e.Fits }, { "files", e.Files }, { "size_note", e.SizeNote } });
                        return 0;
                    }
                    catch (StorageRefusedException ex) { return StorageRefused(cmd, ex.Message); }
                    catch (OperationCanceledException) { return StorageRefused(cmd, global::CcsBackup.L10n.Msg.T("workbench.storage_backup.canceled_before_anything_was_copied")); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return StorageRefused(cmd, ex.Message); }
                }
                long last = 0;
                var o = StorageBackup.Run(reqs, new StorageOptions
                {
                    Settings = settings, Entry = entry, ToolName = toolName, ToolVersion = toolVersion, Purpose = "console-storage", Cancelled = () => cancel,
                    Progress = p =>
                    {
                        var t = Environment.TickCount;
                        if (p.Total > 0 && p.Done < p.Total && t - last < 200) return;
                        last = t;
                        Send(new JObj { { "event", "progress" }, { "phase", p.Phase }, { "text", p.Text }, { "done", p.Done }, { "total", p.Total } });
                    },
                });
                Send(new JObj
                {
                    { "event", "result" }, { "operation", cmd }, { "state", o.State }, { "problem", o.Problem }, { "primary", o.PrimaryPath }, { "archive", o.ArchivePath },
                    { "copy_problem", o.CopyProblem }, { "two_copies", o.ArchivePath != null }, { "bytes", o.Bytes }, { "scope_complete", o.ScopeComplete }, { "protected", o.Protected },
                    { "sources", o.Sources.Select(x => (object)new JObj { { "label", x.Label }, { "mode", x.Mode }, { "complete", x.Complete }, { "files", x.Files }, { "bytes", x.Bytes },
                                                                          { "unreadable", x.Unreadable }, { "changed", x.Changed }, { "omitted", (long)x.Omitted.Count }, { "problems", x.Problems.Take(5).Cast<object>().ToList() } }).ToList() },
                });
                return o.Ok ? 0 : 1;
            }

            int StorageRefused(string cmd, string why) { Send(new JObj { { "event", "result" }, { "operation", cmd }, { "state", "refused" }, { "problem", why } }); return 4; }
        }
    }
}
