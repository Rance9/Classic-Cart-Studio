// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// USB and SD Backup's whole-drive pages (the engine: CcsBackup/External/RawDisk*.cs). Files and Folders stays the default way to back up a
// USB drive or SD card; Whole Drive Image is the advanced choice, for a drive with a drive letter or one without (a card Windows cannot
// read, such as one formatted on a console). Reading or writing a drive whole needs administrator permission: Windows asks once for each
// operation, and the rest of the window never has it.
//   storage-disk-targets   the USB drives and SD cards connected now, each named as Windows reports it (maker and model, size, serial
//                          number, how it is connected, its volumes), to write a whole drive image onto
//   storage-disk-review    the destructive restore reviewed: the drive, exactly what is replaced and lost (nothing is backed up first),
//                          whether it looks like the drive the backup was made from; then a checkbox AND the word REPLACE typed in a box
//                          before Write the Drive Image is available. The drive is checked again by Workbench's administrator step right
//                          before it writes.
//   storage-disk-result    what happened, exactly: written and read back; nothing written (a refused prompt, a refused drive, canceled
//                          before the go-ahead); or the drive incomplete (canceled part way, stopped, interrupted, read back differently)
// On USB and SD Backup's first page, a whole-drive restore that did not finish is named until that drive is restored completely.
using CcsBackup.Engine;
using CcsBackup.External;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        /// <summary>the one sentence about Windows' permission prompt for a whole-drive operation, for this person's account</summary>
        static string DiskAdminSentence()
        {
            switch (CcsBackup.Driver.Elevation.Current())
            {
                case CcsBackup.Driver.ElevationState.Elevated: return L10n.Msg.T("workbench.storage_disk.workbench_already_administrator_permission");
                case CcsBackup.Driver.ElevationState.StandardUser: return L10n.Msg.T("workbench.storage_disk.windows_asks_administrators_name_password_once");
                default: return L10n.Msg.T("workbench.storage_disk.windows_asks_administrator_permission_once");
            }
        }

        /// <summary>what Whole Drive Image means for a connected drive, under its choice (disk: the drive a chosen volume is on, named with every
        /// volume on it, since all of them are read)</summary>
        FrameworkElement DiskModeNote(int disk = -1)
        {
            string which = "";
            if (disk >= 0)
            {
                DiskIdentity d = null;
                try { d = ConnectedDisks().FirstOrDefault(x => x.Number == disk); } catch (Exception) { }
                if (d != null) which = L10n.Msg.T("workbench.storage_disk.whole_drive_read_serial_number_every_volume", "serial_case", (d.Serial != null) ? "serial_number" : "empty", "display", d.Display, "serial", (d.Serial != null) ? (object)(d.Serial) : "", "last", DiskFacts(d).Split(new[] { "  ·  " }, StringSplitOptions.None).Last());
            }
            return T(L10n.Msg.T("workbench.storage_disk.whole_drive_read_sector_sector_close_other", "which_case", (which.Length == 0) ? "whole_drive" : "empty", "which", which, "disk_admin_sentence", DiskAdminSentence()), Ty.Small, false, true, new Thickness(22, 0, 0, 6));
        }

        /// <summary>USB drives and SD cards connected now that have no drive letter (Windows does not read their file system, or they have
        /// none): offered as Whole Drive Image only</summary>
        void AddUnletteredDrives(StackPanel sp, List<SourceIdentity> lettered)
        {
            List<DiskIdentity> disks;
            try { disks = ConnectedDisks(); } catch (Exception) { return; }
            var withLetter = new HashSet<int>(lettered.Where(x => x.DiskNumber >= 0).Select(x => x.DiskNumber));
            var rest = disks.Where(d => !withLetter.Contains(d.Number)).ToList();
            if (rest.Count == 0) return;
            sp.Children.Add(Group(L10n.Msg.T("workbench.storage_disk.usb_drives_sd_cards_without_drive_letter")));
            sp.Children.Add(T(L10n.Msg.T("workbench.storage_disk.windows_shows_no_drive_letter_these_example_card"), Ty.Text, false, true, new Thickness(0, 0, 0, 8)));
            foreach (var d in rest)
            {
                var dd = d; var c = new StackPanel(); var ch = storageSel.FirstOrDefault(x => x.Req.DiskNumber == dd.Number && x.Req.Mode == "image");
                var cb = new CheckBox { Content = new TextBlock { Text = L10n.Msg.T("workbench.storage_disk.whole_drive_image", "display", dd.Display), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }, IsChecked = ch != null, Foreground = Res<Brush>("B.Ink") };
                c.Children.Add(cb);
                c.Children.Add(T(DiskFacts(dd), Ty.Small, false, true, new Thickness(26, 2, 0, 4)));
                c.Children.Add(DiskModeNote());
                cb.Checked += (s, e) => { if (!storageSel.Any(x => x.Req.DiskNumber == dd.Number && x.Req.Mode == "image")) storageSel.Add(new StorageChoice { Req = new StorageRequest { Mode = "image", DiskNumber = dd.Number, Disk = dd, Path = dd.Path }, Id = dd.ToSource(), Connected = true }); storageEst = null; };
                cb.Unchecked += (s, e) => { storageSel.RemoveAll(x => x.Req.DiskNumber == dd.Number && x.Req.Mode == "image"); storageEst = null; };
                var card = Card(c, 16); card.Margin = new Thickness(0, 0, 0, 10); sp.Children.Add(card);
            }
        }

        /// <summary>the USB drives and SD cards Windows lists now, as it describes them (nothing on them is read)</summary>
        static List<DiskIdentity> ConnectedDisks()
        {
            var q = StorageBackup.DiskQueries; var sys = q.SystemDisk();
            return q.Disks().Select(e => { try { return q.Describe(e); } catch (Exception) { return null; } })
                .Where(d => d != null && d.Number != sys && RawDiskPolicy.UsbAndSd.Allows(d.Bus)).OrderBy(d => d.Number).ToList();
        }

        /// <summary>a drive's facts in one line: size, serial number, how it is connected, its volumes</summary>
        static string DiskFacts(DiskIdentity d, List<DiskVolume> vols = null)
        {
            vols = vols ?? SafeVolumes(d.Number);
            return (d.Bytes > 0 ? Units.Gb(d.Bytes) : L10n.Msg.T("workbench.storage_disk.no_card")) + "  ·  " + (d.Serial != null ? L10n.Msg.T("workbench.storage_disk.serial_number_line", "serial", d.Serial) : L10n.Msg.T("workbench.storage_disk.no_serial_number")) + "  ·  " + L10n.Msg.T("workbench.storage_disk.connected_by", "bus", d.BusText)
                + "  ·  " + (vols.Count > 0 ? string.Join("; ", vols.Select(v => v.Display)) : L10n.Msg.T("workbench.storage_disk.no_volume"));
        }

        static List<DiskVolume> SafeVolumes(int n) { try { return StorageBackup.DiskQueries.VolumesOn(n) ?? new List<DiskVolume>(); } catch (Exception) { return new List<DiskVolume>(); } }

        // ------------------------------------------------------------------ a whole drive image written onto a connected drive
        void ShowDiskTargets(string path, string source)
        {
            var sp = PageHead(L10n.Msg.T("workbench.storage_disk.choose_drive_write"), L10n.Msg.T("workbench.storage_disk.choose_usb_drive_sd_card_write_whole_drive_image"));
            List<DiskIdentity> disks;
            try { disks = ConnectedDisks(); } catch (Exception ex) { disks = new List<DiskIdentity>(); sp.Children.Add(Note(L10n.Msg.T("workbench.storage_disk.windows_list_drives_could_not_read", "error", ex.Message), "bad")); }
            if (disks.Count == 0) sp.Children.Add(Note(L10n.Msg.T("workbench.storage_disk.no_usb_drive_sd_card_connected_connect_one"), "info"));
            foreach (var d in disks)
            {
                var dd = d; var c = new StackPanel();
                c.Children.Add(T(dd.Display, Ty.Heading, true, false, new Thickness(0, 0, 0, 4)));
                c.Children.Add(T(DiskFacts(dd), Ty.Small, false, true, new Thickness(0, 0, 0, 8)));
                c.Children.Add(Buttons(B(L10n.Msg.T("workbench.storage_disk.review_writing_drive"), "Btn", () => PlanStorageImage(path, source, new DiskTarget { DiskNumber = dd.Number, Disk = dd }))));
                var card = Card(c, 16); card.Margin = new Thickness(0, 0, 0, 10); sp.Children.Add(card);
            }
            sp.Children.Add(T(L10n.Msg.T("workbench.storage_disk.only_usb_drives_sd_cards_listed_drive_windows"), Ty.Small, false, true, new Thickness(0, 4, 0, 0)));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.look_again"), "Btn.Ghost", () => ShowDiskTargets(path, source)), B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", () => ShowStorageRestore(path))));
            Show(sp, "storage-disk-targets");
        }

        /// <summary>the destructive restore onto a connected drive, reviewed: the drive, what is lost, the deliberate confirmation</summary>
        void ReviewDiskRestore(ImageRestorePlan p, string path)
        {
            var d = p.TargetDisk;
            var sp = PageHead(L10n.Msg.T("workbench.storage_disk.review_writing_drive_image"), L10n.Msg.T("workbench.storage_disk.nothing_been_written_yet_replaces_drive_below"));
            sp.Children.Add(Card(KeyValues((L10n.Msg.T("workbench.window_shared.from"), p.SourceLabel + ", " + Size(p.ImageBytes)), (L10n.Msg.T("workbench.window_shared.onto"), d.Display), (L10n.Msg.T("workbench.storage_disk.maker_model"), string.IsNullOrWhiteSpace(d.Name) ? L10n.Msg.T("workbench.storage_disk.not_reported") : d.Name),
                (L10n.Msg.T("workbench.window_shared.size"), Size(d.Bytes)), (L10n.Msg.T("workbench.storage_disk.serial_number"), d.Serial ?? L10n.Msg.T("workbench.storage_disk.not_reported")), (L10n.Msg.T("workbench.storage_disk.connected"), d.BusText),
                (L10n.Msg.T("workbench.storage_disk.now"), p.TargetVolumes.Count == 0 ? L10n.Msg.T("workbench.storage_disk.no_volume_windows_shows") : string.Join("; ", p.TargetVolumes.Select(v => v.Display))))));
            foreach (var r in p.Review) sp.Children.Add(Note(r, r.Contains("lost") || r.Contains("replace") || r.Contains("looks like") ? "warn" : "info"));
            var c = new StackPanel();
            var cb = new CheckBox { Content = new TextBlock { Text = L10n.Msg.T("workbench.storage_disk.i_understand_everything_start_up_replaced_now", "display", d.Display, "size", Size(p.ImageBytes)), TextWrapping = TextWrapping.Wrap }, Foreground = Res<Brush>("B.Ink") };
            c.Children.Add(cb);
            c.Children.Add(T(L10n.Msg.T("workbench.storage_disk.confirm_type_replace"), Ty.Text, false, false, new Thickness(0, 12, 0, 4)));
            var typed = new TextBox { MaxWidth = 260, HorizontalAlignment = HorizontalAlignment.Left }; System.Windows.Automation.AutomationProperties.SetName(typed, L10n.Msg.T("workbench.storage_disk.type_replace_confirm"));
            c.Children.Add(typed);
            sp.Children.Add(Card(c));
            var go = B(L10n.Msg.T("workbench.window_shared.write_drive_image"), "Btn.Primary", () => RunDiskRestore(p, path), false);
            void Update() => go.IsEnabled = cb.IsChecked == true && string.Equals(typed.Text.Trim(), "REPLACE", StringComparison.OrdinalIgnoreCase);
            cb.Checked += (s, e) => Update(); cb.Unchecked += (s, e) => Update(); typed.TextChanged += (s, e) => Update();
            sp.Children.Add(Buttons(go, B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => ShowStorageRestore(path))));
            Show(sp, "storage-disk-review");
        }

        void RunDiskRestore(ImageRestorePlan p, string path)
        {
            var cts = new CancellationTokenSource();
            var pv = new ProgressView(this, L10n.Msg.T("workbench.storage_disk.writing_drive_image"), L10n.Msg.T("workbench.storage_disk.drive_checked_again_written_read_back_cancel", "disk_admin_sentence", DiskAdminSentence()), L10n.Msg.T("workbench.window_shared.cancel"), () => cts.Cancel());
            Show(pv.Panel, "progress");
            Task.Run(() => StorageRestore.RestoreImage(p, p.Digest, p.Nonce, Reload(), () => cts.IsCancellationRequested, x => Dispatcher.BeginInvoke(new Action(() => pv.Update(x.Text, x.Done, x.Total))))).ContinueWith(t =>
            {
                var r = t.IsFaulted ? new StorageRestoreResult { Text = L10n.Msg.T("workbench.storage_disk.restore_stopped_problem_workbench_did_not_expect", "error", t.Exception.GetBaseException().Message), DiskState = "interrupted" } : t.Result;
                if (page.Content != pv.Panel) { UpdateStatus(r.Ok ? L10n.Msg.T("workbench.storage_disk.drive_image_written_read_back") : L10n.Msg.T("workbench.storage_disk.drive_image_restore_did_not_finish", "text", r.Text)); return; }
                ShowDiskResult(r, path);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ShowDiskResult(StorageRestoreResult r, string path)
        {
            string head; string kind;
            switch (r.DiskState)
            {
                case "complete": head = L10n.Msg.T("workbench.storage_disk.written_read_back"); kind = "ok"; break;
                case "declined": head = L10n.Msg.T("workbench.storage_disk.windows_did_not_give_permission"); kind = "info"; break;
                case "canceled": head = L10n.Msg.T("workbench.storage_disk.canceled_nothing_written"); kind = "info"; break;
                case "refused": head = L10n.Msg.T("workbench.storage_disk.nothing_written"); kind = "bad"; break;
                case "read-back-differs": head = L10n.Msg.T("workbench.storage_disk.drive_does_not_read_back_same"); kind = "bad"; break;
                case "written-not-checked": head = L10n.Msg.T("workbench.storage_disk.written_but_not_checked"); kind = "bad"; break;
                default: head = r.NothingWritten ? L10n.Msg.T("workbench.storage_disk.nothing_written") : L10n.Msg.T("workbench.storage_disk.drive_incomplete"); kind = "bad"; break;
            }
            var sp = PageHead(head, null);
            sp.Children.Add(Note(r.Text ?? "", kind));
            if (r.Problems.Count > 0) sp.Children.Add(Details(L10n.Msg.T("workbench.storage_disk.did_not_match", "count", (r.Problems.Count).ToString()), r.Problems.Take(100).Cast<object>().ToArray()));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_usb_sd_backup"), "Btn", () => Go("USB and SD Backup")), r.Ok ? null : B(L10n.Msg.T("workbench.window_shared.back_backup"), "Btn.Ghost", () => ShowStorageRestore(path))));
            Show(sp, "storage-disk-result");
        }

        /// <summary>on the first page: whole-drive restores that did not finish (until that drive is restored completely)</summary>
        void AddUnfinishedDiskNotes(StackPanel sp)
        {
            List<(DateTime? when, string target, string state, string text)> u;
            try { u = StorageRestore.UnfinishedDiskRestores(settings); } catch (Exception) { return; }
            foreach (var x in u.Take(3))
                sp.Children.Add(Note(L10n.Msg.T("workbench.storage_disk.whole_drive_image_restore_onto_did_not_finish", "case", (x.when.HasValue) ? (x.state == "writing") ? "on_workbench_closed" : "on_empty" : (x.state == "writing") ? "empty_workbench_closed" : "empty_empty", "target", x.target, "to_local_time", (x.when.HasValue) ? (object)(x.when.Value.ToLocalTime().ToString("MMMM d, yyyy 'at' h:mm tt", En)) : ""), "warn"));
        }
    }
}
