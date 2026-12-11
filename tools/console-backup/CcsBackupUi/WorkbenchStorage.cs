// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// USB and SD Backup (side column, Backup Files): backups of USB drives, SD cards, folders and drive image files on this PC, without a
// console (the engine: CcsBackup/External). The pages:
//   storage-home      the two tasks and the list of USB and SD backups, each with Check the File, Browse (the Backup Browser's own views),
//                     Repair… and Restore…
//   storage-select    what to back up: the console's built-in storage (a console backup is a separate file: Back Up Console), each USB drive
//                     and SD card connected now with Files and Folders (the default) or Whole Drive Image (advanced; also for a drive without
//                     a drive letter: WorkbenchStorageDisk.cs), chosen folders, what is left out, a folder or a drive image file; the space
//                     needed worked out from the actual selected bytes (the backup, its additional copy, recovery data and room to repair
//                     it), with why used files and a whole image differ in size
//   storage-result    what was copied, what was not and why, when each source was read, the file and its additional copy
//   storage-repair    the file checked, then: a second copy, recovery data (make, check, rebuild), repair from other copies or backups of the
//                     same storage, and Save What Can Be Saved; each makes something new and checks it, the backup never changes
//   storage-restore   files into a folder or onto a drive (merge or replace, reviewed), or a whole drive image onto a drive image file or
//                     a connected USB drive or SD card (reviewed, destructive: WorkbenchStorageDisk.cs)
// Every task here runs on this PC only: no console, no USB driver, no worker. Reading or writing a connected drive whole is done by
// Workbench's administrator step, one Windows permission prompt per operation (CcsBackup/External/RawDiskClient.cs).
using CcsBackup.Engine;
using CcsBackup.External;
using CcsBackup.Repair;
using System;
using System.Collections.Generic;
using System.IO;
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
        sealed class StorageChoice { public StorageRequest Req; public SourceIdentity Id; public bool Connected; }
        readonly List<StorageChoice> storageSel = new List<StorageChoice>();
        int storageParity = 0; bool storageSecond = true;
        StorageEstimate storageEst;

        static string StorageIntro => L10n.Msg.T("workbench.storage.back_up_usb_drives_sd_cards_use_console_any");
        static string StorageSizeNote => L10n.Msg.T("workbench.storage.files_folders_backup_about_large_files_choose");

        // ------------------------------------------------------------------ the first page
        void ShowStorageHome()
        {
            settings = Reload();
            var sp = SectionHead(L10n.Msg.T("workbench.storage.usb_sd_backup"), StorageIntro);
            AddUnfinishedDiskNotes(sp);
            sp.Children.Add(CardGrid(300, 2,
                ActionCard(L10n.Msg.T("workbench.storage.back_up_usb_sd_storage"), L10n.Msg.T("workbench.storage.choose_drives_folders_drive_image_file_see_how"), "Btn.Primary", () => { storageSel.Clear(); storageEst = null; ShowStorageSelect(); }),
                ActionCard(L10n.Msg.T("workbench.storage.restore_usb_sd_backup_2"), L10n.Msg.T("workbench.storage.put_files_back_into_folder_onto_drive_write"), "Btn", () => { var f = PickStorageBackup(); if (f != null) ShowStorageRestore(f); }, L10n.Msg.T("workbench.storage.choose_backup"))));
            sp.Children.Add(Group(L10n.Msg.T("workbench.storage.usb_sd_backups")));
            List<StorageBackupRow> rows;
            try { rows = StorageLibrary.List(settings); }
            catch (Exception ex) { sp.Children.Add(Note(L10n.Msg.T("workbench.window_shared.backup_location_could_not_read", "error", ex.Message), "bad")); Show(sp, "storage-home"); return; }
            if (rows.Count == 0)
            {
                var c = new StackPanel(); c.Children.Add(T(L10n.Msg.T("workbench.storage.no_usb_sd_backups_yet_back_up_usb_sd_storage"), Ty.Body, false, true)); c.Children.Add(PathText(StorageBackup.Folder(settings)));
                sp.Children.Add(Card(c));
            }
            foreach (var r in rows)
            {
                var x = r; var row = new StackPanel();
                var top = new Grid(); top.ColumnDefinitions.Add(new ColumnDefinition()); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var who = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                who.Children.Add(T(r.MadeUtc?.ToLocalTime().ToString("dddd, MMMM d, yyyy 'at' h:mm tt", En) ?? L10n.Msg.T("workbench.window_shared.date_not_known"), Ty.Body, true, false, new Thickness(0, 0, 0, 2)));
                var bits = new List<string>(); if (r.Label != null) bits.Add(r.Label); if (r.Bytes > 0) bits.Add(Size(r.Bytes)); if (r.Copy == L10n.Msg.T("workbench.storage_library.additional_copy")) bits.Add(L10n.Msg.T("workbench.storage.additional_copy_3"));
                if (r.Sources.Count > 0) bits.Add(string.Join(", ", r.Sources.Select(s => s.mode == "image" ? L10n.Msg.T("workbench.storage.whole_drive_image_2") : L10n.Msg.T("workbench.storage.files_folders")).Distinct()));
                who.Children.Add(T(string.Join("  ·  ", bits), Ty.Small, false, true, new Thickness(0)));
                if (r.Purpose != null) who.Children.Add(T(L10n.Msg.T("workbench.storage.made_2", "substring", r.Purpose.Substring(0, 1).ToLowerInvariant(), "substring_2", r.Purpose.Substring(1).TrimEnd('.')), Ty.Small, false, true, new Thickness(0, 2, 0, 0)));
                if (r.Detail != null) who.Children.Add(T(r.Detail, Ty.Small, false, true, new Thickness(0, 2, 0, 0)));
                top.Children.Add(who);
                var pill = Pill(r.StatusText, r.Status == "complete" ? "B.Ok" : r.Status == "not-checked" || r.Status == "changed" || r.Status == "incomplete-scope" ? "B.Warn" : "B.Red3"); pill.VerticalAlignment = VerticalAlignment.Top; Grid.SetColumn(pill, 1); top.Children.Add(pill);
                row.Children.Add(top);
                var path = PathText(r.Path, 12); path.Margin = new Thickness(0, 6, 0, 0); row.Children.Add(path);
                bool exists = File.Exists(r.Path) && r.Status != "unfinished";
                var acts = Buttons(exists ? B(L10n.Msg.T("workbench.window_shared.check_file"), "Btn.Ghost", () => CheckStorage(x.Path)) : null, r.CanOpen ? B(L10n.Msg.T("workbench.window_shared.browse_2"), "Btn", () => OpenBrowse(x.Path, false)) : null,
                    exists ? B(L10n.Msg.T("workbench.storage.repair"), "Btn.Ghost", () => ShowStorageRepair(x.Path)) : null, r.CanOpen ? B(L10n.Msg.T("workbench.storage.restore"), "Btn.Ghost", () => ShowStorageRestore(x.Path)) : null, B(L10n.Msg.T("workbench.window_shared.open_folder"), "Btn.Ghost", () => OpenFolder(x.Path)));
                acts.Margin = new Thickness(0, 10, 0, -10); row.Children.Add(acts);
                var card = Card(row, 16); card.Margin = new Thickness(0, 0, 0, 10); sp.Children.Add(card);
            }
            sp.Children.Add(T(L10n.Msg.T("workbench.storage.files_folders_backup_about_large_files_choose_2"), Ty.Fine, false, true, new Thickness(0, 2, 0, 0)));
            Show(sp, "storage-home");
        }

        string PickStorageBackup()
        {
            var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.storage.choose_usb_sd_backup"), Directory.Exists(StorageBackup.Folder(settings)) ? StorageBackup.Folder(settings) : null, L10n.Msg.T("workbench.window_shared.usb_sd_backups_zip") + "|*.zip", "storage-backup");
            if (chosenFile == null) return null;
            if (!ExternalFormat.Is(chosenFile)) { Tell(L10n.Msg.T("workbench.storage.not_usb_sd_backup"), L10n.Msg.T("workbench.storage.file_not_usb_sd_backup_made_workbench_console")); return null; }
            return chosenFile;
        }

        void CheckStorage(string path)
        {
            var cts = new CancellationTokenSource();
            var pv = new ProgressView(this, L10n.Msg.T("workbench.window_shared.checking_backup_file"), L10n.Msg.T("workbench.storage.every_part_file_read_compared_recorded_checksums"), L10n.Msg.T("workbench.window_shared.cancel"), () => cts.Cancel()); Show(pv.Panel, "progress");
            Task.Run(() => StorageLibrary.Check(Reload(), path, () => cts.IsCancellationRequested, (d, t) => Dispatcher.BeginInvoke(new Action(() => pv.Update(L10n.Msg.T("workbench.window_shared.checking"), d, t))))).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) return;
                if (t.IsFaulted) { Show(Message(L10n.Msg.T("workbench.window_shared.file_could_not_checked"), t.Exception.GetBaseException().Message, "bad"), "msg"); return; }
                var v = t.Result;
                if (cts.IsCancellationRequested) { ShowStorageHome(); UpdateStatus(L10n.Msg.T("workbench.storage.check_canceled_nothing_recorded")); return; }
                var sp = PageHead(v.Ok ? L10n.Msg.T("workbench.storage.backup_file_passed_check") : L10n.Msg.T("workbench.storage.backup_file_did_not_pass_check"), null);
                sp.Children.Add(PathText(path, 13));
                sp.Children.Add(Note(v.Ok ? L10n.Msg.T("workbench.storage.every_part_every_piece_every_file_list_matches", "scope_complete", (v.ScopeComplete) ? "empty" : "says_itself") : L10n.Msg.T("workbench.storage.part_file_no_longer_matches_recorded_when_backup"), v.Ok ? "ok" : "bad"));
                sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), v.ArchiveSha256 != null ? L10n.Msg.T("workbench.window_shared.sha_256_file", "archive_sha256", v.ArchiveSha256) : null, v.BackupId != null ? L10n.Msg.T("workbench.window_shared.backup_id", "backup_id", v.BackupId) : null, v.Ok ? L10n.Msg.T("workbench.storage.files_checked_against_lists", "files_checked", (v.FilesChecked).ToString()) : string.Join(Environment.NewLine, v.Problems.Take(20))));
                sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_usb_sd_backup"), "Btn", () => Go("USB and SD Backup")), v.Ok ? null : B(L10n.Msg.T("workbench.storage.repair"), "Btn.Ghost", () => ShowStorageRepair(path))));
                Show(sp, "storage-result");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ------------------------------------------------------------------ choosing what to back up
        void ShowStorageSelect()
        {
            settings = Reload();
            var sp = PageHead(L10n.Msg.T("workbench.storage.back_up_usb_sd_storage"), L10n.Msg.T("workbench.storage.choose_back_up_drives_folders_only_read_nothing"));
            // the console's own storage: a separate file, made by Back Up Console
            var inner = new StackPanel();
            inner.Children.Add(T(L10n.Msg.T("workbench.storage.consoles_built_storage"), Ty.Heading, true));
            inner.Children.Add(T(L10n.Msg.T("workbench.storage.backed_up_back_up_console_console_backup"), Ty.Text, false, true));
            inner.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_up_console"), "Btn.Ghost", () => { if (LeaveOk()) { Enter("Console Backup"); ShowBackup(); } })));
            sp.Children.Add(Card(inner));
            // USB drives and SD cards connected now
            sp.Children.Add(Group(L10n.Msg.T("workbench.storage.usb_drives_sd_cards_connected_now")));
            List<SourceIdentity> connected;
            try { connected = Devices.Connected(); } catch (Exception) { connected = new List<SourceIdentity>(); }
            if (connected.Count == 0) sp.Children.Add(Note(L10n.Msg.T("workbench.storage.no_usb_drive_sd_card_connected_windows_shows"), "info"));
            foreach (var id in connected)
            {
                var ch = storageSel.FirstOrDefault(x => x.Connected && x.Id.Key == id.Key);
                var c = new StackPanel();
                var cb = new CheckBox { Content = new TextBlock { Text = id.Display, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }, IsChecked = ch != null, Foreground = Res<Brush>("B.Ink") };
                c.Children.Add(cb);
                c.Children.Add(T((id.FileSystem ?? L10n.Msg.T("workbench.storage.file_system_not_known")) + "  ·  " + (id.TotalBytes > 0 ? L10n.Msg.T("workbench.storage.used_of_total", "used", Size(id.TotalBytes - Math.Max(0, id.FreeBytes)), "total", Size(id.TotalBytes)) : L10n.Msg.T("workbench.storage.size_not_known")) + (id.Vendor != null ? "  ·  " + (id.Vendor + " " + id.Product).Trim() : ""), Ty.Small, false, true, new Thickness(26, 2, 0, 4)));
                var opts = new StackPanel { Margin = new Thickness(26, 4, 0, 0), Visibility = ch != null ? Visibility.Visible : Visibility.Collapsed };
                bool isImage = ch?.Req.Mode == "image";
                var files = new RadioButton { GroupName = "mode-" + id.Key, Content = L10n.Msg.T("workbench.storage.files_folders_recommended_files_dates"), IsChecked = !isImage, Margin = new Thickness(0, 2, 0, 2) };
                var image = new RadioButton { GroupName = "mode-" + id.Key, Content = L10n.Msg.T("workbench.storage.whole_drive_image_advanced_every_byte_drive_free"), IsChecked = isImage, IsEnabled = Gate.StorageRawReads && id.DiskNumber >= 0, Margin = new Thickness(0, 2, 0, 2) };
                opts.Children.Add(files); opts.Children.Add(image);
                var imageNote = DiskModeNote(id.DiskNumber); imageNote.Visibility = isImage ? Visibility.Visible : Visibility.Collapsed; opts.Children.Add(imageNote);
                if (!Gate.StorageRawReads) opts.Children.Add(T(L10n.Msg.T("workbench.storage.keep_whole_image_drive_make_one_another_program", "storage_raw_text", Gate.StorageRawText), Ty.Small, false, true, new Thickness(22, 0, 0, 6)));
                var folders = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
                void ShowFolders()
                {
                    folders.Children.Clear(); var cur = storageSel.FirstOrDefault(x => x.Connected && x.Id.Key == id.Key);
                    var list = cur?.Req.Folders;
                    folders.Children.Add(T(list == null || list.Count == 0 ? L10n.Msg.T("workbench.storage.everything_drive") : L10n.Msg.T("workbench.storage.only_these_folders", "join", string.Join(", ", list)), Ty.Small, false, false, new Thickness(0, 0, 0, 2)));
                    folders.Children.Add(T(L10n.Msg.T("workbench.storage.left_out_system_volume_information_recycle_bin"), Ty.Small, false, true, new Thickness(0, 0, 0, 4)));
                    folders.Children.Add(Buttons(B(L10n.Msg.T("workbench.storage.choose_folders"), "Btn.Ghost", () => { var f = PickFolderIn(id.Root); if (f != null && cur != null) { cur.Req.Folders = (cur.Req.Folders ?? new List<string>()).Concat(new[] { f }).Distinct().ToList(); storageEst = null; ShowFolders(); } }),
                        list != null && list.Count > 0 ? B(L10n.Msg.T("workbench.storage.everything_drive_2"), "Btn.Ghost", () => { cur.Req.Folders = null; storageEst = null; ShowFolders(); }) : null));
                }
                opts.Children.Add(folders); folders.Visibility = isImage ? Visibility.Collapsed : Visibility.Visible;
                c.Children.Add(opts);
                StorageChoice Cur() => storageSel.FirstOrDefault(x => x.Connected && x.Id.Key == id.Key);
                // Whole Drive Image copies the drive this volume is on, every volume of it; Files and Folders this volume's files
                files.Checked += (s, e) => { var cur = Cur(); if (cur != null) { cur.Req.Mode = "files"; cur.Req.DiskNumber = -1; cur.Req.Disk = null; cur.Req.Path = id.Root; } folders.Visibility = Visibility.Visible; imageNote.Visibility = Visibility.Collapsed; storageEst = null; };
                image.Checked += (s, e) => { var cur = Cur(); if (cur != null) { cur.Req.Mode = "image"; cur.Req.DiskNumber = id.DiskNumber; cur.Req.Disk = null; cur.Req.Folders = null; } folders.Visibility = Visibility.Collapsed; imageNote.Visibility = Visibility.Visible; storageEst = null; };
                cb.Checked += (s, e) => { if (!storageSel.Any(x => x.Connected && x.Id.Key == id.Key)) storageSel.Add(new StorageChoice { Req = image.IsChecked == true ? new StorageRequest { Path = id.Root, Mode = "image", DiskNumber = id.DiskNumber } : new StorageRequest { Path = id.Root }, Id = id, Connected = true }); opts.Visibility = Visibility.Visible; storageEst = null; ShowFolders(); };
                cb.Unchecked += (s, e) => { storageSel.RemoveAll(x => x.Connected && x.Id.Key == id.Key); opts.Visibility = Visibility.Collapsed; storageEst = null; };
                if (ch != null) ShowFolders();
                var card = Card(c, 16); card.Margin = new Thickness(0, 0, 0, 10); sp.Children.Add(card);
            }
            AddUnletteredDrives(sp, connected);
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.look_again"), "Btn.Ghost", ShowStorageSelect), B(L10n.Msg.T("workbench.storage.add_folder"), "Btn.Ghost", () => { var f = PickFolderIn(null); if (f != null) { storageSel.Add(new StorageChoice { Req = new StorageRequest { Path = f }, Id = Devices.ForFolder(f) }); storageEst = null; ShowStorageSelect(); } }),
                B(L10n.Msg.T("workbench.storage.add_drive_image_file"), "Btn.Ghost", () => { var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.storage.choose_drive_image_file_copy_whole_usb_drive_sd"), null, L10n.Msg.T("workbench.storage.drive_images_img_bin_raw_iso") + "|*.img;*.bin;*.raw;*.iso" + "|" + L10n.Msg.T("workbench.window_shared.all_files") + "|*.*", "drive-image"); if (chosenFile != null) { try { storageSel.Add(new StorageChoice { Req = new StorageRequest { Path = chosenFile, Mode = "image" }, Id = Devices.ForImage(chosenFile) }); storageEst = null; } catch (Exception ex) { Tell(L10n.Msg.T("workbench.storage.file_cannot_used"), ex.Message); } ShowStorageSelect(); } })));
            var others = storageSel.Where(x => !x.Connected).ToList();
            if (others.Count > 0)
            {
                var c = new StackPanel(); c.Children.Add(T(L10n.Msg.T("workbench.storage.also_chosen"), Ty.Heading, true));
                foreach (var o in others) { var oo = o; c.Children.Add(Inline(L10n.Msg.T("workbench.storage.whole_drive_image_3", "image", (oo.Req.Mode == "image") ? "whole_drive" : "empty", "display", oo.Id.Display, "path", oo.Req.Path), B(L10n.Msg.T("workbench.storage.remove"), "Btn.Ghost", () => { storageSel.Remove(oo); storageEst = null; ShowStorageSelect(); }))); }
                sp.Children.Add(Card(c));
            }
            // the space needed, from the actual selected bytes
            sp.Children.Add(Group(L10n.Msg.T("workbench.storage.space_needed")));
            var space = new StackPanel();
            var parity = new ComboBox();
            foreach (var (pct, label) in new[] { (0, L10n.Msg.T("workbench.storage.no_recovery_data")), (5, L10n.Msg.T("workbench.storage.recovery_data_5_file")), (10, L10n.Msg.T("workbench.storage.recovery_data_10_file")) }) parity.Items.Add(new ComboBoxItem { Content = label, Tag = pct, IsSelected = pct == storageParity });
            parity.SelectionChanged += (s, e) => { storageParity = (int)((ComboBoxItem)parity.SelectedItem).Tag; storageEst = null; };
            space.Children.Add(Field(L10n.Msg.T("workbench.storage.recovery_data_lets_workbench_rebuild_file_later"), parity, null, 420));
            bool hasSecond = !string.IsNullOrEmpty(settings.ArchiveFolder);
            var second = new CheckBox { Content = new TextBlock { Text = hasSecond ? L10n.Msg.T("workbench.storage.make_additional_copy_additional_copy_location") : L10n.Msg.T("workbench.storage.make_additional_copy_set_additional_copy"), TextWrapping = TextWrapping.Wrap }, IsChecked = hasSecond && storageSecond, IsEnabled = hasSecond, Foreground = Res<Brush>("B.Ink"), Margin = new Thickness(0, 0, 0, 10) };
            second.Checked += (s, e) => { storageSecond = true; storageEst = null; }; second.Unchecked += (s, e) => { storageSecond = false; storageEst = null; };
            space.Children.Add(second);
            if (storageEst != null)
            {
                var e = storageEst; bool withCopy = hasSecond && storageSecond;
                space.Children.Add(KeyValues((L10n.Msg.T("workbench.storage.files_chosen"), e.Files > 0 || e.DataBytes > 0 ? L10n.Msg.T("workbench.storage.files", "count", e.Files) + ", " + Size(e.DataBytes) : null), (L10n.Msg.T("workbench.storage.drive_images"), e.ImageBytes > 0 ? Size(e.ImageBytes) : null),
                    (L10n.Msg.T("workbench.storage.backup_file"), L10n.Msg.T("workbench.storage.about", "size", Size(e.BackupBytes))), (L10n.Msg.T("workbench.storage.additional_copy_4"), withCopy ? L10n.Msg.T("workbench.storage.about_additional_copy_location", "size", Size(e.BackupBytes)) : hasSecond ? L10n.Msg.T("workbench.storage.none_not_chosen") : L10n.Msg.T("workbench.storage.none_no_additional_copy_location_set")),
                    (L10n.Msg.T("workbench.storage.recovery_data"), e.ParityBytes > 0 ? L10n.Msg.T("workbench.storage.about", "size", Size(e.ParityBytes)) : L10n.Msg.T("workbench.window_shared.none")), (L10n.Msg.T("workbench.storage.room_repair_later"), L10n.Msg.T("workbench.storage.about_repair_writes_new_file_beside", "size", Size(e.WorkspaceBytes))),
                    (L10n.Msg.T("workbench.storage.free_backup_location"), e.FreeBytes >= 0 ? Size(e.FreeBytes) : L10n.Msg.T("workbench.window_shared.not_known"))));
                space.Children.Add(Note(e.SizeNote, "info"));
                if (!e.Fits) space.Children.Add(Note(L10n.Msg.T("workbench.storage.not_enough_free_space_backup_location_backup"), "bad"));
            }
            else space.Children.Add(T(L10n.Msg.T("workbench.storage.files_folders_backup_about_large_files_choose_3"), Ty.Text, false, true));
            space.Children.Add(T(L10n.Msg.T("workbench.storage.saved_2"), Ty.Small, false, true, new Thickness(0, 6, 0, 2))); space.Children.Add(PathText(StorageBackup.Folder(settings)));
            sp.Children.Add(Card(space));
            var go = B(L10n.Msg.T("workbench.storage.back_up"), "Btn.Primary", StartStorageBackup, storageSel.Count > 0 && (storageEst == null || storageEst.Fits));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.storage.work_out_space"), "Btn", WorkOutStorageSpace, storageSel.Count > 0), go, B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => Go("USB and SD Backup"))));
            Show(sp, "storage-select");
        }

        /// <summary>a folder chosen by the person (inside root when given); returned relative to root ("/hakchi"), or the full path when root is null</summary>
        string PickFolderIn(string root)
        {
            var chosen = CcsFileDialog.ChooseFolder(this, root == null ? L10n.Msg.T("workbench.storage.choose_folder_back_up") : L10n.Msg.T("workbench.storage.choose_folder_back_up_2", "root", root), root, "storage-source", newFolder: false);
            if (chosen == null) return null;
            if (root == null) return chosen;
            var full = Path.GetFullPath(chosen); var r = Path.GetFullPath(root).TrimEnd('\\');
            if (!full.StartsWith(r, StringComparison.OrdinalIgnoreCase)) { Tell(L10n.Msg.T("workbench.storage.choose_folder_drive"), L10n.Msg.T("workbench.storage.folder_must", "root", root)); return null; }
            var rel = full.Substring(r.Length).Replace('\\', '/'); return rel.Length == 0 ? "/" : rel;
        }

        void WorkOutStorageSpace()
        {
            var reqs = storageSel.Select(x => x.Req).ToList(); var cts = new CancellationTokenSource(); var s = Reload();
            var pv = new ProgressView(this, L10n.Msg.T("workbench.storage.working_out_space"), L10n.Msg.T("workbench.storage.chosen_folders_listed_files_added_up_nothing"), L10n.Msg.T("workbench.window_shared.cancel"), () => cts.Cancel()); Show(pv.Panel, "progress");
            Task.Run(() => StorageBackup.Estimate(reqs, StorageBackup.Folder(s), !string.IsNullOrEmpty(s.ArchiveFolder) && storageSecond, storageParity, () => cts.IsCancellationRequested)).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) return;
                if (t.IsFaulted) { var ex = t.Exception.GetBaseException(); if (ex is OperationCanceledException) { ShowStorageSelect(); return; } Show(Message(L10n.Msg.T("workbench.storage.space_could_not_worked_out"), ex is StorageRefusedException ? ex.Message : L10n.Msg.T("workbench.storage.drive_folder_could_not_read", "error", ex.Message), "bad"), "msg"); return; }
                storageEst = t.Result; ShowStorageSelect();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void StartStorageBackup()
        {
            var reqs = storageSel.Select(x => x.Req).ToList(); var cts = new CancellationTokenSource(); var s = Reload(); int pct = storageParity;
            var pv = new ProgressView(this, L10n.Msg.T("workbench.storage.backing_up_usb_sd_storage"), L10n.Msg.T("workbench.storage.drives_only_read_keep_them_connected_until"), L10n.Msg.T("workbench.window_shared.cancel"), () => cts.Cancel()); Show(pv.Panel, "progress");
            Task.Run(() => StorageBackup.Run(reqs, new StorageOptions { Settings = s, ParityPercent = pct, SecondCopy = storageSecond && !string.IsNullOrEmpty(s.ArchiveFolder), Entry = opt.HostedInFullApp ? "studio" : "workbench", Cancelled = () => cts.IsCancellationRequested, Progress = p => Dispatcher.BeginInvoke(new Action(() => pv.Update(p.Text, p.Done, p.Total))) })).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) { UpdateStatus(t.IsFaulted ? L10n.Msg.T("workbench.storage.usb_sd_backup_stopped_problem") : t.Result.Ok ? L10n.Msg.T("workbench.storage.usb_sd_backup_finished") : L10n.Msg.T("workbench.storage.usb_sd_backup_did_not_finish", "problem", t.Result.Problem)); return; }
                if (t.IsFaulted) { Show(Message(L10n.Msg.T("workbench.storage.backup_stopped"), L10n.Msg.T("workbench.storage.nothing_drives_changed_unfinished_file_never"), "bad", t.Exception.GetBaseException().Message), "msg"); return; }
                ShowStorageResult(t.Result);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ShowStorageResult(StorageOutcome o)
        {
            var sp = new StackPanel();
            if (!o.Ok)
            {
                sp.Children.Add(PageHead(o.State == "refused" ? L10n.Msg.T("workbench.storage.backup_not_started") : o.State == "canceled" ? L10n.Msg.T("workbench.storage.backup_canceled") : L10n.Msg.T("workbench.storage.backup_did_not_finish"), null));
                sp.Children.Add(Note(L10n.Msg.T("workbench.storage.nothing_drives_changed", "problem", o.Problem), o.State == "canceled" ? "info" : "bad"));
                sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.storage.back_choosing"), "Btn", ShowStorageSelect), B(L10n.Msg.T("workbench.window_shared.back_usb_sd_backup"), "Btn.Ghost", () => Go("USB and SD Backup"))));
                Show(sp, "storage-result"); return;
            }
            sp.Children.Add(PageHead(o.ScopeComplete ? L10n.Msg.T("workbench.storage.backup_complete_checked") : L10n.Msg.T("workbench.storage.backup_checked_but_not_everything_copied"), null));
            sp.Children.Add(Note(o.ScopeComplete ? L10n.Msg.T("workbench.storage.everything_chose_copied_file_passed_full_check") : L10n.Msg.T("workbench.storage.file_passed_full_check_but_some_files_could_not"), o.ScopeComplete ? "ok" : "warn"));
            var facts = new StackPanel();
            facts.Children.Add(KeyValues((L10n.Msg.T("workbench.storage.saved"), Path.GetFileName(o.PrimaryPath)), (L10n.Msg.T("workbench.window_shared.size"), Size(o.Bytes)), (L10n.Msg.T("workbench.storage.additional_copy"), o.ArchivePath != null ? L10n.Msg.T("workbench.storage.made_checked_same_drive_protects_against_damaged", "same_disk", (o.SameDisk) ? "same_drive" : "empty") : o.CopyProblem ?? L10n.Msg.T("workbench.window_shared.none")),
                (L10n.Msg.T("workbench.storage.recovery_data"), o.ParityText == null ? null : (o.ParityOk ? L10n.Msg.T("workbench.storage.made_checked") : L10n.Msg.T("workbench.storage.not_made", "parity_text", o.ParityText)))));
            foreach (var x in o.Sources)
            {
                facts.Children.Add(T(L10n.Msg.T("workbench.storage.whole_drive_image", "image", (x.Mode == "image") ? "whole_drive" : "empty", "label", x.Label), Ty.Heading, true, false, new Thickness(0, 10, 0, 2)));
                facts.Children.Add(KeyValues((L10n.Msg.T("workbench.storage.copied"), x.Mode == "image" ? L10n.Msg.T("workbench.storage.whole_drive_listed_browsing", "files_case", (x.Files > 0) ? "listed_browsing" : "empty", "size", Size(x.Bytes), "files", (x.Files > 0) ? (object)(L10n.Msg.T("workbench.storage.files", "count", x.Files)) : "") : L10n.Msg.T("workbench.storage.files", "count", x.Files) + ", " + Size(x.Bytes)),
                    (L10n.Msg.T("workbench.storage.not_read"), x.Unreadable > 0 ? L10n.Msg.T("workbench.storage.files", "count", x.Unreadable) : null), (L10n.Msg.T("workbench.storage.changed_while_copied"), x.Changed > 0 ? L10n.Msg.T("workbench.storage.files", "count", x.Changed) : null),
                    (L10n.Msg.T("workbench.storage.left_out"), x.Omitted.Count > 0 ? string.Join(", ", x.Omitted.Select(om => om.path)) : null)));
                if (x.Problems.Count > 0) facts.Children.Add(Details(L10n.Msg.T("workbench.storage.could_not_copied", "count", (x.Problems.Count).ToString()), x.Problems.Take(200).Cast<object>().ToArray()));
            }
            facts.Children.Add(T(o.ConsistencyText, Ty.Small, false, true, new Thickness(0, 8, 0, 0)));
            sp.Children.Add(Card(facts));
            sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.storage.file", "primary_path", o.PrimaryPath), o.ArchivePath != null ? L10n.Msg.T("workbench.storage.additional_copy_2", "archive_path", o.ArchivePath) : null, L10n.Msg.T("workbench.storage.sha_256_file", "sha256", o.Sha256), L10n.Msg.T("workbench.storage.backup_id", "id", o.Id)));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.storage.browse_backup"), "Btn", () => OpenBrowse(o.PrimaryPath, false)), B(L10n.Msg.T("workbench.window_shared.back_usb_sd_backup"), "Btn.Ghost", () => Go("USB and SD Backup"))));
            Show(sp, "storage-result");
        }

        // ------------------------------------------------------------------ repair
        void ShowStorageRepair(string path)
        {
            var sp = PageHead(L10n.Msg.T("workbench.storage.repair_usb_sd_backup"), L10n.Msg.T("workbench.storage.each_way_here_reads_backup_makes_something_new"));
            sp.Children.Add(PathText(path, 13));
            bool parity = Parity.FilesOf(path).Count > 0;
            sp.Children.Add(CardGrid(300, 2,
                ActionCard(L10n.Msg.T("workbench.storage.make_second_copy"), L10n.Msg.T("workbench.storage.checked_copy_good_backup_another_folder"), "Btn", () => { var f = PickFolder(); if (f != null) StorageRepairRun(L10n.Msg.T("workbench.storage.making_second_copy"), o => StorageRepair.MakeSecondCopy(path, f, o)); }, L10n.Msg.T("workbench.storage.make_second_copy_2")),
                parity ? ActionCard(L10n.Msg.T("workbench.storage.recovery_data_2"), L10n.Msg.T("workbench.storage.check_backup_against_recovery_data_rebuild"), "Btn", () => StorageParityRun(path, true), L10n.Msg.T("workbench.storage.check_rebuild"))
                       : ActionCard(L10n.Msg.T("workbench.storage.make_recovery_data"), L10n.Msg.T("workbench.storage.extra_data_saved_beside_backup_10_size_rebuild"), "Btn", () => StorageParityRun(path, false)),
                ActionCard(L10n.Msg.T("workbench.storage.repair_other_copies_backups"), L10n.Msg.T("workbench.storage.new_repaired_file_each_damaged_piece_taken"), "Btn", () =>
                {
                    var chosenFiles = CcsFileDialog.OpenFiles(this, L10n.Msg.T("workbench.storage.choose_other_copies_backup_other_backups_same"), null, L10n.Msg.T("workbench.window_shared.usb_sd_backups_zip") + "|*.zip", true, "storage-backup");
                    if (chosenFiles == null) return; var donors = chosenFiles.Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)).ToList(); var outF = PickFolder(); if (outF == null) return;
                    StorageRepairRun(L10n.Msg.T("workbench.storage.repairing_backup"), o => StorageRepair.Rebuild(new[] { path }, donors, outF, o));
                }, L10n.Msg.T("workbench.storage.choose_files")),
                ActionCard(L10n.Msg.T("workbench.storage.save_saved"), L10n.Msg.T("workbench.storage.when_backup_cannot_repaired_every_file_still"), "Btn", () => { var outF = PickFolder(); if (outF != null) StorageRepairRun(L10n.Msg.T("workbench.storage.saving_saved"), o => StorageRepair.Salvage(new[] { path }, outF, o)); }, L10n.Msg.T("workbench.storage.choose_folder"))));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_usb_sd_backup"), "Btn.Ghost", () => Go("USB and SD Backup"))));
            Show(sp, "storage-repair");
        }

        void StorageRepairRun(string title, Func<RepairOptions, RepairResult> run)
        {
            var cts = new CancellationTokenSource();
            var pv = new ProgressView(this, title, L10n.Msg.T("workbench.storage.files_only_read_anything_new_checked_full_before"), L10n.Msg.T("workbench.window_shared.cancel"), () => cts.Cancel()); Show(pv.Panel, "progress");
            Task.Run(() => run(new RepairOptions { Cancelled = () => cts.IsCancellationRequested, Progress = p => Dispatcher.BeginInvoke(new Action(() => pv.Update(p.Text, p.Done, p.Total))) })).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) return;
                if (t.IsFaulted) { Show(Message(L10n.Msg.T("workbench.storage.stopped_problem"), L10n.Msg.T("workbench.storage.nothing_changed_backup"), "bad", t.Exception.GetBaseException().Message), "msg"); return; }
                var r = t.Result; var sp = PageHead(r.Outcome == "repaired" ? L10n.Msg.T("workbench.storage.repaired_backup_made") : r.Outcome == "copied" ? L10n.Msg.T("workbench.storage.second_copy_made") : r.Outcome == "salvaged" ? L10n.Msg.T("workbench.storage.files_saved") : r.Outcome == "not-needed" ? L10n.Msg.T("workbench.storage.nothing_needed_repairing") : r.Outcome == "canceled" ? L10n.Msg.T("workbench.storage.canceled") : L10n.Msg.T("workbench.storage.could_not_done"), null);
                sp.Children.Add(Note(r.Text ?? r.Outcome, r.Outcome == "repaired" || r.Outcome == "copied" || r.Outcome == "salvaged" || r.Outcome == "not-needed" ? "ok" : "bad"));
                if (r.OutputPath != null) { sp.Children.Add(T(L10n.Msg.T("workbench.storage.made"), Ty.Small, false, true, new Thickness(0, 4, 0, 2))); sp.Children.Add(PathText(r.OutputPath)); }
                sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), r.ReportText != null ? L10n.Msg.T("workbench.storage.report", "report_text", r.ReportText) : null, string.Join(Environment.NewLine, r.Report?.Unrecoverable.Take(30).Select(u => u["what"] + ": " + u["why"]) ?? new string[0])));
                sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_usb_sd_backup"), "Btn", () => Go("USB and SD Backup")), r.OutputPath != null ? B(L10n.Msg.T("workbench.window_shared.open_folder"), "Btn.Ghost", () => OpenFolder(r.OutputPath)) : null));
                Show(sp, "storage-result");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void StorageParityRun(string path, bool exists)
        {
            var pv = new ProgressView(this, exists ? L10n.Msg.T("workbench.storage.checking_against_recovery_data") : L10n.Msg.T("workbench.storage.making_recovery_data"), L10n.Msg.T("workbench.storage.backup_only_read"), null, null); Show(pv.Panel, "progress");
            Task.Run(() =>
            {
                Action<string, long, long> prog = (t, d, n) => Dispatcher.BeginInvoke(new Action(() => pv.Update(t, d, n)));
                if (!exists) return StorageRepair.Protect(path, 10, prog);
                var k = StorageRepair.CheckParity(path, prog);
                return k.Report?.Status == Par2Status.DamagedRepairable ? StorageRepair.RebuildFromParity(path, prog) : k;
            }).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) return;
                var r = t.IsFaulted ? new ParityResult { Text = t.Exception.GetBaseException().Message } : t.Result;
                var sp = PageHead(r.Ok ? L10n.Msg.T("workbench.storage.done") : L10n.Msg.T("workbench.storage.could_not_done"), null); sp.Children.Add(Note(r.Text ?? "", r.Ok ? "ok" : "bad"));
                if (r.OutputPath != null) { sp.Children.Add(T(L10n.Msg.T("workbench.storage.rebuilt_file"), Ty.Small, false, true, new Thickness(0, 4, 0, 2))); sp.Children.Add(PathText(r.OutputPath)); }
                sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_usb_sd_backup"), "Btn", () => Go("USB and SD Backup"))));
                Show(sp, "storage-result");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        // ------------------------------------------------------------------ restore
        void ShowStorageRestore(string path)
        {
            var pv = new ProgressView(this, L10n.Msg.T("workbench.window_shared.opening_backup"), L10n.Msg.T("workbench.storage.backup_checked_scratch_before_anything_restored"), null, null); Show(pv.Panel, "progress");
            Task.Run(() => StorageVerifier.Verify(path, null, null, (d, t) => Dispatcher.BeginInvoke(new Action(() => pv.Update(L10n.Msg.T("workbench.window_shared.checking"), d, t))))).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) return;
                var v = t.IsFaulted ? null : t.Result;
                if (v == null || !v.Ok) { Show(Message(L10n.Msg.T("workbench.storage.nothing_restored_file"), L10n.Msg.T("workbench.storage.did_not_pass_check_repair_make_repaired_copy", "problems_case", (v?.Problems.Count > 0) ? "value" : "empty", "problems", (v?.Problems.Count > 0) ? (object)(v.Problems[0]) : ""), "bad"), "msg"); return; }
                var sp = PageHead(L10n.Msg.T("workbench.storage.restore_usb_sd_backup"), L10n.Msg.T("workbench.storage.choose_restore_where_review_exactly_changes"));
                sp.Children.Add(PathText(path, 13));
                foreach (var s in v.SourceList)
                {
                    var id = s.S("id"); var c = new StackPanel();
                    c.Children.Add(T(L10n.Msg.T("workbench.storage.whole_drive_image", "image", (s.S("mode") == "image") ? "whole_drive" : "empty", "label", s.S("label")), Ty.Heading, true));
                    var merge = new RadioButton { GroupName = "restore-mode-" + id, Content = L10n.Msg.T("workbench.storage.keep_files_already_differ_merge"), IsChecked = true, Margin = new Thickness(0, 4, 0, 2) };
                    var replace = new RadioButton { GroupName = "restore-mode-" + id, Content = L10n.Msg.T("workbench.storage.replace_files_differ_ones_now_moved_into"), Margin = new Thickness(0, 2, 0, 6) };
                    c.Children.Add(T(L10n.Msg.T("workbench.storage.restore_files_into_folder_onto_drive"), Ty.Text, false, true)); c.Children.Add(merge); c.Children.Add(replace);
                    var acts = new List<UIElement> { B(L10n.Msg.T("workbench.storage.choose_where_review"), "Btn", () => { var tgt = PickFolder(); if (tgt != null) PlanStorageFiles(path, id, tgt, replace.IsChecked == true ? "replace" : "merge"); }) };
                    if (s.S("mode") == "image")
                    {
                        acts.Add(B(L10n.Msg.T("workbench.storage.write_whole_drive_image_file"), "Btn.Ghost", () => { var chosenFile = CcsFileDialog.SaveFile(this, L10n.Msg.T("workbench.storage.choose_drive_image_file_write_new_file_one"), null, null, L10n.Msg.T("workbench.storage.drive_images_img") + "|*.img" + "|" + L10n.Msg.T("workbench.window_shared.all_files") + "|*.*", false, "drive-image"); if (chosenFile != null) PlanStorageImage(path, id, new DiskTarget { ImageFile = chosenFile }); }));
                        if (Gate.StorageDiskWrites) acts.Insert(1, B(L10n.Msg.T("workbench.storage.write_whole_drive_image_usb_drive_sd_card"), "Btn", () => ShowDiskTargets(path, id)));
                        c.Children.Add(T(Gate.StorageDiskWrites ? L10n.Msg.T("workbench.storage.whole_drive_image_written_back_onto_usb_drive_sd") : L10n.Msg.T("workbench.storage.whole_drive_image_written_drive_image_file_other", "storage_disk_text", Gate.StorageDiskText), Ty.Small, false, true, new Thickness(0, 0, 0, 6)));
                    }
                    c.Children.Add(Buttons(acts.ToArray()));
                    sp.Children.Add(Card(c));
                }
                sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_usb_sd_backup"), "Btn.Ghost", () => Go("USB and SD Backup"))));
                Show(sp, "storage-restore");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void PlanStorageFiles(string path, string source, string target, string mode)
        {
            var pv = new ProgressView(this, L10n.Msg.T("workbench.storage.reviewing_restore"), L10n.Msg.T("workbench.storage.backup_checked_folder_compared_nothing_written"), null, null); Show(pv.Panel, "progress");
            Task.Run(() => StorageRestore.PlanFiles(path, source, null, target, mode)).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) return;
                var p = t.IsFaulted ? new FileRestorePlan { Problem = t.Exception.GetBaseException().Message } : t.Result;
                if (p.Problem != null) { Show(Message(L10n.Msg.T("workbench.storage.restore_cannot_done"), p.Problem, "bad"), "msg"); return; }
                var sp = PageHead(L10n.Msg.T("workbench.window_shared.review_restore"), L10n.Msg.T("workbench.storage.nothing_been_written_yet_exactly_happens", "target", target));
                int Files(string a) => p.Items.Count(i => i.Kind == "file" && i.Action == a);
                sp.Children.Add(Card(KeyValues((L10n.Msg.T("workbench.window_shared.from"), p.SourceLabel), (L10n.Msg.T("workbench.storage.into"), target + (p.TargetFileSystem != null ? " (" + p.TargetFileSystem + ")" : "")), (L10n.Msg.T("workbench.storage.written"), L10n.Msg.T("workbench.storage.new_files", "count", Files("create")) + ", " + Size(p.Bytes)),
                    (L10n.Msg.T("workbench.storage.replaced"), p.Mode == "replace" ? L10n.Msg.T("workbench.storage.files_moved_first_into_replaced_restore_folder", "count", Files("replace")) : null), (L10n.Msg.T("workbench.storage.already_same"), L10n.Msg.T("workbench.storage.files", "count", Files("same"))),
                    (L10n.Msg.T("workbench.storage.kept_they"), Files("keep") > 0 ? L10n.Msg.T("workbench.storage.files_differ_merge", "count", Files("keep")) : null), (L10n.Msg.T("workbench.storage.not_restored"), p.Count("not-restored") > 0 ? L10n.Msg.T("workbench.storage.items", "count", p.Count("not-restored")) : null),
                    (L10n.Msg.T("workbench.storage.space_needed"), L10n.Msg.T("workbench.storage.free", "free_bytes_case", (p.FreeBytes >= 0) ? "free" : "empty", "size", Size(p.NeedBytes), "free_bytes", (p.FreeBytes >= 0) ? (object)(Size(p.FreeBytes)) : "")))));
                sp.Children.Add(Note(p.MetadataText, "info"));
                foreach (var n in p.Notes.Take(20)) sp.Children.Add(T(n, Ty.Small, false, true));
                sp.Children.Add(ChangeTable(p.Items.Where(i => i.Kind == "file" && i.Action != "same").Take(300).Select(i => (i.Action == "create" ? L10n.Msg.T("workbench.window_shared.add") : i.Action == "replace" ? L10n.Msg.T("workbench.window_shared.replace") : i.Action == "keep" ? L10n.Msg.T("workbench.storage.keep") : L10n.Msg.T("workbench.storage.skip"), i.Path + (i.Why != null ? " (" + i.Why + ")" : ""), Size(i.Size)))));
                var cb = new CheckBox { Content = new TextBlock { Text = L10n.Msg.T("workbench.storage.i_understand_files_written_into_listed_ones_they", "replace", (p.Mode == "replace") ? "ones_they" : "empty", "target", target), TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 8, 0, 0), Foreground = Res<Brush>("B.Ink") };
                sp.Children.Add(cb);
                var go = B(L10n.Msg.T("workbench.storage.restore_these_files"), "Btn.Primary", () => RunStorageRestore(L10n.Msg.T("workbench.storage.restoring_files"), () => StorageRestore.RestoreFiles(p, p.Digest, p.Nonce)), false);
                cb.Checked += (s, e) => go.IsEnabled = true; cb.Unchecked += (s, e) => go.IsEnabled = false;
                sp.Children.Add(Buttons(go, B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => ShowStorageRestore(path))));
                Show(sp, "storage-plan");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void PlanStorageImage(string path, string source, DiskTarget target)
        {
            var pv = new ProgressView(this, L10n.Msg.T("workbench.storage.reviewing_drive_image_restore"), L10n.Msg.T("workbench.storage.backup_checked_target_examined_nothing_written"), null, null); Show(pv.Panel, "progress");
            var protect = StorageRestore.Protected(Reload());
            Task.Run(() => StorageRestore.PlanImage(path, source, target, null, null, protect)).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) return;
                var p = t.IsFaulted ? new ImageRestorePlan { Refusal = t.Exception.GetBaseException().Message } : t.Result;
                if (p.Refusal != null) { Show(Message(L10n.Msg.T("workbench.storage.target_cannot_used"), p.Refusal, "bad"), "msg"); return; }
                if (p.TargetDisk != null) { ReviewDiskRestore(p, path); return; }
                var sp = PageHead(L10n.Msg.T("workbench.storage.review_drive_image_restore"), L10n.Msg.T("workbench.storage.nothing_been_written_yet_replaces_target"));
                sp.Children.Add(Card(KeyValues((L10n.Msg.T("workbench.window_shared.from"), p.SourceLabel + ", " + Size(p.ImageBytes)), (L10n.Msg.T("workbench.window_shared.onto"), p.TargetText))));
                foreach (var r in p.Review) sp.Children.Add(Note(r, r.Contains("lost") || r.Contains("replaced") ? "warn" : "info"));
                var cb = new CheckBox { Content = new TextBlock { Text = L10n.Msg.T("workbench.storage.i_understand_everything_target_start_up_replaced", "size", Size(p.ImageBytes)), TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 8, 0, 0), Foreground = Res<Brush>("B.Ink") };
                sp.Children.Add(cb);
                var go = B(L10n.Msg.T("workbench.window_shared.write_drive_image"), "Btn.Primary", () => RunStorageRestore(L10n.Msg.T("workbench.storage.writing_drive_image"), () => StorageRestore.RestoreImage(p, p.Digest, p.Nonce, Reload())), false);
                cb.Checked += (s, e) => go.IsEnabled = true; cb.Unchecked += (s, e) => go.IsEnabled = false;
                sp.Children.Add(Buttons(go, B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => ShowStorageRestore(path))));
                Show(sp, "storage-plan");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void RunStorageRestore(string title, Func<StorageRestoreResult> run)
        {
            var pv = new ProgressView(this, title, L10n.Msg.T("workbench.storage.each_file_checked_against_recorded_checksum"), null, null); Show(pv.Panel, "progress");
            Task.Run(run).ContinueWith(t =>
            {
                if (page.Content != pv.Panel) return;
                var r = t.IsFaulted ? new StorageRestoreResult { Text = t.Exception.GetBaseException().Message } : t.Result;
                var sp = PageHead(r.Ok ? L10n.Msg.T("workbench.storage.restored") : L10n.Msg.T("workbench.storage.restore_did_not_finish_planned"), null);
                sp.Children.Add(Note(r.Text, r.Ok ? "ok" : "bad"));
                if (r.ProtectionBackup != null) { sp.Children.Add(T(L10n.Msg.T("workbench.storage.target_before_backup"), Ty.Small, false, true, new Thickness(0, 4, 0, 2))); sp.Children.Add(PathText(r.ProtectionBackup)); }
                if (r.Problems.Count > 0) sp.Children.Add(Details(L10n.Msg.T("workbench.storage.did_not_work", "count", (r.Problems.Count).ToString()), r.Problems.Take(100).Cast<object>().ToArray()));
                sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_usb_sd_backup"), "Btn", () => Go("USB and SD Backup"))));
                Show(sp, "storage-result");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
