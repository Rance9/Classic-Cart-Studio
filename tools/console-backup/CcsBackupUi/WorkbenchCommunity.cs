// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Community Mods (in Console Composer): the curated catalog of other authors' mods, and their installation, update and removal through
// Hakchi's own route (the engine's CommunityEngine, one console session per change).
//   Browse     the catalog's sections in their fixed order (Menus, Utilities, Themes, Emulators), each entry in the catalog's own order, as standard
//              cards; Details; the honest empty state when nothing is listed (none is in this version)
//   Installed  what Workbench installed on each console (the PC's ledger, checked again at every connection); Remove (keeping the mod's
//              settings and favorites, or also removing them), Put Back Kept Settings, Restore the Pre-install Backup (a full restore)
//   Updates    an update only when a newer version is approved; never automatic
// A change: the console's mods read (nothing written) → the approved file for each mod to install, downloaded only into a folder the person
// chooses or chosen on this PC → for a mod that changes a USB drive or SD card, the USB and SD backup of that storage chosen with the CCS
// file dialog and checked → the review after a fresh backup (the startup chooser a community menu adds, named; the USB and SD backup's own
// identity, which the person confirms) → the one-time confirmation → the result. The add-ons page shows the
// catalog's cards under CCS Mod's (CommunityCards). With a simulated console only, CCS_COMMUNITY_CATALOG names a private fixture catalog
// for tests and demonstrations; a real console always uses the catalog this build carries.
using CcsBackup.Engine;
using CcsBackup.External;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        public static string CommunityScope => L10n.Msg.T("workbench.community.community_add_ons_designed_original_menu");
        CommunityCatalog commCat; string commCatProblem; bool commCatRead;
        string commView = "browse";
        /// <summary>entries chosen on the add-ons page, offered on the Community Mods page</summary>
        readonly HashSet<string> commPick = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>each admitted package file on this PC, by its SHA-256 (the approved pin)</summary>
        readonly Dictionary<string, string> commFiles = new Dictionary<string, string>(StringComparer.Ordinal);
        CommunityChange commPending; Dictionary<string, object> commState; CommunityResolution commRes;
        /// <summary>the USB and SD backup chosen for a mod that changes a USB drive or SD card, once it passed its check here</summary>
        string commStorage; CommunityStorageBinding commStorageBound;

        string CommFixture => string.IsNullOrEmpty(opt.SimulatedConsole) ? null : Environment.GetEnvironmentVariable("CCS_COMMUNITY_CATALOG");
        CommunityCatalog CommCatalog()
        {
            if (commCatRead) return commCat;
            commCatRead = true;
            var f = CommFixture;
            if (string.IsNullOrEmpty(f)) { (commCat, commCatProblem) = CommunityCatalog.Shipping(); return commCat; }
            try { commCat = CommunityCatalog.Parse(File.ReadAllBytes(f)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is CommunityCatalogException) { commCatProblem = L10n.Msg.T("workbench.community.test_catalog_cannot_used", "error", ex.Message); }
            return commCat;
        }

        // ------------------------------------------------------------------ the page and its three views
        void ShowCommunity(string view = null)
        {
            if (view != null) commView = view;
            var cat = CommCatalog();
            var sp = SectionHead(L10n.Msg.T("workbench.community.community_mods"), L10n.Msg.T("workbench.community.mods_other_authors_make_installed_removed", "console", Con));
            Button View(string text, string v) => B(text, commView == v ? "Btn.Primary" : "Btn.Ghost", () => ShowCommunity(v));
            sp.Children.Add(Buttons(View(L10n.Msg.T("workbench.community.browse"), "browse"), View(L10n.Msg.T("workbench.community.installed"), "installed"), View(L10n.Msg.T("workbench.community.updates"), "updates")));
            sp.Children.Add(new Border { Height = 8 });
            if (commView == "installed") CommInstalledView(sp, cat); else if (commView == "updates") CommUpdatesView(sp, cat); else CommBrowseView(sp, cat);
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", () => Go("Console Composer"))));
            Show(sp, "community");
        }

        void CommBrowseView(StackPanel sp, CommunityCatalog cat)
        {
            if (cat == null) { sp.Children.Add(Note(commCatProblem ?? L10n.Msg.T("workbench.community.community_catalog_cannot_read"), "bad")); return; }
            if (cat.Empty) { sp.Children.Add(CommEmpty()); return; }
            sp.Children.Add(Note(CommunityScope, "info"));
            var picked = commPick.Select(cat.Find).Where(r => r != null).ToList();
            if (picked.Count > 0)
            {
                var c = new StackPanel();
                c.Children.Add(T(L10n.Msg.T("workbench.community.chosen_add_ons_page", "join", string.Join(", ", picked.Select(r => r.Name))), Ty.Body, true));
                c.Children.Add(Buttons(B(L10n.Msg.T("workbench.community.install_these"), "Btn.Primary", () => StartComm(new CommunityChange { Install = picked.Select(r => r.Id).ToList() })), B(L10n.Msg.T("workbench.community.clear"), "Btn.Ghost", () => { commPick.Clear(); ShowCommunity("browse"); })));
                sp.Children.Add(Card(c));
            }
            foreach (var sec in CommunityCatalog.SectionOrder)
            {
                var list = cat.Section(sec); if (list.Count == 0) continue;
                sp.Children.Add(Group(CommunityCatalog.SectionTitle(sec)));
                sp.Children.Add(CardGrid(300, 2, list.Select(r => CommCard(r)).ToArray()));
            }
        }

        UIElement CommEmpty()
        {
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.community.no_community_mods_listed_yet"), Ty.CardTitle, true, false, new Thickness(0, 0, 0, 8)));
            c.Children.Add(T(L10n.Msg.T("workbench.community.mod_appears_here_once_author_agrees_listed_exact"), Ty.Text));
            c.Children.Add(T(L10n.Msg.T("workbench.community.mods_added_other_tools_stay_console_they"), Ty.Text, false, false, new Thickness(0, 8, 0, 0)));
            c.Children.Add(T(L10n.Msg.T("workbench.community.classic_cart_studios_own_add_ons_ccs_mod_ccs"), Ty.Text, false, false, new Thickness(0, 8, 0, 0)));
            c.Children.Add(Buttons(B(L10n.Msg.T("workbench.community.add_ons_startup"), "Btn", () => { Enter("Console Restore"); ShowMethods(); })));
            return Card(c);
        }

        /// <summary>an entry's standard card: name, Alpha, version, author and license, what it does and where it applies, the download and
        /// its size on the console, Details and Install</summary>
        UIElement CommCard(CommunityRecord r, CheckBox pick = null, string consoleTag = null)
        {
            // where Workbench installed it: on the add-ons page, only this console counts (its removal is in Community Mods)
            var on = CommunityLedger.All(settings).Where(kv => kv.Value.Any(m => m.Id == r.Id && m.State != CommunityLedger.Removing)).Select(kv => kv.Key).ToList();
            bool here = consoleTag != null && on.Contains(consoleTag);
            if (pick != null && here) { pick.IsChecked = false; pick.IsEnabled = false; }
            var sp = new StackPanel();
            if (pick != null) { pick.Content = new TextBlock { Text = r.Name, FontSize = Ty.CardTitle, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }; pick.Margin = new Thickness(0, 0, 0, 6); System.Windows.Automation.AutomationProperties.SetName(pick, r.Name); sp.Children.Add(pick); }
            else sp.Children.Add(T(r.Name, Ty.CardTitle, true, false, new Thickness(0, 0, 0, 6)));
            if (r.Alpha) sp.Children.Add(Pill(L10n.Msg.T("workbench.community.alpha_2"), "B.Warn"));
            sp.Children.Add(T(L10n.Msg.T("workbench.community.version", "version", r.Version, "author_name", r.AuthorName, "license_name", r.LicenseName), Ty.Small, false, true, new Thickness(0, 4, 0, 6)));
            sp.Children.Add(T(r.Summary, Ty.Text));
            sp.Children.Add(T(r.Applies, Ty.Text, true, false, new Thickness(0, 6, 0, 0)));
            var v = r.DefaultVariant;
            sp.Children.Add(T(L10n.Msg.T("workbench.community.download_about_console", "size", Units.Gb(v.Bytes), "unpacked_bytes", Units.Gb(v.UnpackedBytes)), Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
            if (pick != null ? here : on.Count > 0) sp.Children.Add(Pill(pick != null ? L10n.Msg.T("workbench.window_shared.installed_console") : L10n.Msg.T("workbench.community.installed_workbench_console", "join", string.Join(", ", on)), "B.Ok"));
            if (pick != null && here) sp.Children.Add(T(L10n.Msg.T("workbench.community.stays_removing_community_mods"), Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.community.details"), "Btn.Ghost", () => ShowCommDetails(r)), pick == null ? B(L10n.Msg.T("workbench.community.install"), "Btn", () => StartComm(new CommunityChange { Install = { r.Id } })) : null));
            var c = Card(sp); c.Margin = new Thickness(0); return c;
        }

        /// <summary>everything the record says, in plain words first and the exact pins under Technical details; the author's links open in
        /// the browser</summary>
        void ShowCommDetails(CommunityRecord r)
        {
            var sp = SectionHead(r.Name, r.Summary);
            var c = new StackPanel();
            var cat = CommCatalog();
            string Names(IEnumerable<string> ids) => string.Join(", ", ids.Select(i => cat?.Find(i)?.Name ?? i));
            c.Children.Add(KeyValues((L10n.Msg.T("workbench.community.version_2"), L10n.Msg.T("workbench.community.alpha_3", "alpha", (r.Alpha) ? "alpha" : "empty", "version", r.Version)), (L10n.Msg.T("workbench.community.where_applies"), r.Applies), (L10n.Msg.T("workbench.community.author"), L10n.Msg.T("workbench.community.also_credited", "credits", (r.Credits.Count > 0) ? "also_credited" : "empty", "author_name", r.AuthorName, "join", (r.Credits.Count > 0) ? (object)(string.Join(", ", r.Credits)) : "")),
                (L10n.Msg.T("workbench.community.license"), r.LicenseName), (L10n.Msg.T("workbench.community.needs"), r.Depends.Count == 0 ? L10n.Msg.T("workbench.community.nothing_else") : Names(r.Depends)), (L10n.Msg.T("workbench.community.cannot_used"), r.Conflicts.Count == 0 ? L10n.Msg.T("workbench.community.nothing_listed") : Names(r.Conflicts.Select(x => x.id))),
                (L10n.Msg.T("workbench.community.install_also_removes"), r.RemovesOnInstall.Count == 0 ? L10n.Msg.T("workbench.community.nothing") : L10n.Msg.T("workbench.community.installed_2", "join", string.Join(", ", r.RemovesOnInstall.Select(x => x.name)))),
                (L10n.Msg.T("workbench.community.usb_drive_sd_card_2"), r.WritesExternal ? L10n.Msg.T("workbench.community.before_installed_removed_choose_usb_sd_backup", "external_text", r.ExternalText) : L10n.Msg.T("workbench.community.not_used")),
                (L10n.Msg.T("workbench.community.how_starts"), r.ChooserMenu ? L10n.Msg.T("workbench.community.ccs_nucleuss_startup_chooser_added_console_does", "launch_return", r.LaunchReturn) : r.IsMenu ? L10n.Msg.T("workbench.community.entry_original_menu", "launch_return", r.LaunchReturn) : r.LaunchReturn ?? L10n.Msg.T("workbench.community.runs_itself")),
                (L10n.Msg.T("workbench.community.removing"), (r.RemovalText ?? L10n.Msg.T("workbench.community.hakchi_runs_own_removal")) + (r.Settings.Count > 0 ? " " + L10n.Msg.T("workbench.community.keeps_settings_unless_removed") : "") + (r.ChooserMenu ? " " + L10n.Msg.T("workbench.community.chooser_choice_goes_with_it") : "")),
                (L10n.Msg.T("workbench.community.download_2"), L10n.Msg.T("workbench.community.about_console", "size", Units.Gb(r.DefaultVariant.Bytes), "unpacked_bytes", Units.Gb(r.DefaultVariant.UnpackedBytes)))));
            if (r.Description != null) c.Children.Add(T(r.Description, Ty.Text, false, false, new Thickness(0, 8, 0, 0)));
            foreach (var w in r.Warnings) c.Children.Add(Note(L10n.Msg.T("workbench.community.author_says", "value", w), "warn"));
            if (r.Conflicts.Count > 0) foreach (var x in r.Conflicts) c.Children.Add(Note(x.text, "info"));
            var links = new List<UIElement> { B(L10n.Msg.T("workbench.community.project_page"), "Btn.Ghost", () => Launch(r.ProjectUrl)), r.SupportUrl == null ? null : B(L10n.Msg.T("workbench.community.support"), "Btn.Ghost", () => Launch(r.SupportUrl)), B(L10n.Msg.T("workbench.community.license"), "Btn.Ghost", () => Launch(r.LicenseUrl)), B(L10n.Msg.T("workbench.community.source"), "Btn.Ghost", () => Launch(r.SourceUrl)) };
            c.Children.Add(Buttons(links.ToArray()));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), new object[] { CommunityEngine.PrivilegeNote }
                .Concat(r.Variants.Select(v => (object)L10n.Msg.T("workbench.community.file_bytes_sha_256_hakchi_package", "is_default", (v.IsDefault) ? "yes" : "no", "variant", !(v.IsDefault) ? (object)(v.Variant) : "", "reason", !(v.IsDefault) ? (object)(v.Reason) : "", "url", v.Url, "bytes", v.Bytes, "sha256", v.Sha256, "package", v.Package)))
                .Concat(new object[] { L10n.Msg.T("workbench.community.installs_into_hakchis_own_files", "join", string.Join(", ", r.PayloadPaths)), r.ScriptWrites.Count > 0 ? L10n.Msg.T("workbench.community.scripts_also_change", "join", string.Join("; ", r.ScriptWrites)) : null,
                    L10n.Msg.T("workbench.community.hakchi2_ce_3_9_3", "regions", (r.Regions.Count > 0) ? "value" : "empty", "join", string.Join(", ", r.Consoles), "join_2", (r.Regions.Count > 0) ? (object)(string.Join(", ", r.Regions)) : "", "hakchi", r.Hakchi),
                    L10n.Msg.T("workbench.community.starts", "launch_return_case", (r.LaunchReturn != null) ? "value" : "empty", "launch_kind", r.LaunchKind, "launch_return", (r.LaunchReturn != null) ? (object)(r.LaunchReturn) : ""), r.CompanionId != null ? L10n.Msg.T("workbench.community.companion", "companion_id", r.CompanionId, "companion_version", r.CompanionVersion) : null,
                    L10n.Msg.T("workbench.community.updates_new_version_installed_over_one_updates", "case", (r.UpdateMethod == "install-over") ? (r.UpdatesFrom.Count > 0) ? "new_version_updates" : "new_version_empty" : (r.UpdatesFrom.Count > 0) ? "one_removed_updates" : "one_removed_empty", "join", (r.UpdatesFrom.Count > 0) ? (object)(string.Join(", ", r.UpdatesFrom.Select(u => u.version))) : "") }).ToArray()));
            sp.Children.Add(Card(c));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.community.install"), "Btn.Primary", () => StartComm(new CommunityChange { Install = { r.Id } })), r.Shots.Count > 0 ? B(L10n.Msg.T("workbench.community.show_pictures"), "Btn", () => CommPictures(r)) : null, B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", () => ShowCommunity())));
            Show(sp, "community-details");
        }

        /// <summary>the permitted pictures, fetched from their approved addresses and shown only when their bytes are the approved ones</summary>
        void CommPictures(CommunityRecord r)
        {
            var pv = new ProgressView(this, L10n.Msg.T("workbench.community.getting_pictures"), L10n.Msg.T("workbench.community.each_picture_shown_only_when_exactly_approved"), L10n.Msg.T("workbench.community.back"), () => ShowCommDetails(r));
            Show(pv.Panel, "progress");
            Task.Run(() =>
            {
                var got = new List<(byte[] b, CommunityShot s)>(); string bad = null;
                foreach (var s in r.Shots)
                {
                    try { using (var src = CommunityDownload.Open(s.Url)) { var m = new MemoryStream(); var buf = new byte[65536]; int n; while ((n = src.Read(buf, 0, buf.Length)) > 0 && m.Length <= s.Bytes) m.Write(buf, 0, n); var b = m.ToArray(); var why = CommunityAsset.Check(b, s); if (why == null) got.Add((b, s)); else bad = s.Caption + ": " + why; } }
                    catch (Exception ex) { bad = L10n.Msg.T("workbench.community.could_not_downloaded", "caption", s.Caption, "error", ex.Message); }
                }
                Dispatcher.Invoke(() =>
                {
                    var items = new List<GalleryPicture>();
                    foreach (var (b, s) in got) { try { var bi = new System.Windows.Media.Imaging.BitmapImage(); bi.BeginInit(); bi.StreamSource = new MemoryStream(b); bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bi.EndInit(); bi.Freeze(); items.Add(new GalleryPicture { Source = bi, Title = r.Name, Caption = s.Caption }); } catch (Exception) { bad = L10n.Msg.T("workbench.community.not_picture", "caption", s.Caption); } }
                    ShowCommDetails(r);
                    if (items.Count > 0) ShowGallery(items, 0, L10n.Msg.T("workbench.community.pictures_shown_permission", "author_name", r.AuthorName));
                    else Show(Message(L10n.Msg.T("workbench.community.no_picture_could_shown"), L10n.Msg.T("workbench.community.picture_shown_only_when_exactly_approved_one", "bad_case", (bad != null) ? "value" : "no_picture", "bad", (bad != null) ? (object)(bad) : ""), "warn"), "msg");
                });
            });
        }

        void CommInstalledView(StackPanel sp, CommunityCatalog cat)
        {
            var all = CommunityLedger.All(settings);
            if (all.Count == 0)
            {
                var c = new StackPanel();
                c.Children.Add(T(L10n.Msg.T("workbench.community.no_mods_installed_workbench"), Ty.CardTitle, true, false, new Thickness(0, 0, 0, 8)));
                c.Children.Add(T(L10n.Msg.T("workbench.community.mods_install_community_mods_listed_here"), Ty.Text));
                sp.Children.Add(Card(c));
            }
            foreach (var kv in all)
            {
                sp.Children.Add(Group(L10n.Msg.T("workbench.community.console_2", "key", kv.Key)));
                var kept = commState != null && commState.S("console_tag") == kv.Key ? (commState.A("mods") ?? new List<object>()).OfType<Dictionary<string, object>>().Where(m => m.L("kept", 0) > 0).Select(m => m.S("package")).ToList() : new List<string>();
                var cards = new List<UIElement>();
                foreach (var m in kv.Value)
                {
                    var c = new StackPanel();
                    c.Children.Add(T(m.Name, Ty.CardTitle, true, false, new Thickness(0, 0, 0, 4)));
                    c.Children.Add(T(L10n.Msg.T("workbench.community.version_3", "standard", (m.Variant != null && m.Variant != "standard") ? "value" : "empty", "version", m.Version, "variant", (m.Variant != null && m.Variant != "standard") ? (object)(m.Variant) : ""), Ty.Small, false, true));
                    c.Children.Add(Pill(m.State == CommunityLedger.Installed ? L10n.Msg.T("workbench.community.installed") : m.State == CommunityLedger.Waiting ? L10n.Msg.T("workbench.community.waits_next_start") : m.State == CommunityLedger.Removing ? L10n.Msg.T("workbench.community.removal_waits_next_start") : L10n.Msg.T("workbench.community.not_planned"), m.State == CommunityLedger.Installed ? "B.Ok" : m.State == CommunityLedger.Incomplete ? "B.Bad" : "B.Warn"));
                    if (m.Check != null) c.Children.Add(T(m.Check, Ty.Text, false, false, new Thickness(0, 6, 0, 0)));
                    if (m.ChoiceId != null && m.State != CommunityLedger.Removing) c.Children.Add(T(L10n.Msg.T("workbench.community.choice_ccs_nucleuss_startup_chooser"), Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
                    if (m.StorageBackupPath != null) c.Children.Add(T(L10n.Msg.T("workbench.community.usb_sd_backup_made_before_usb_sd_backups_restore", "case", (m.StorageName != null) ? (m.StorageBackupMade != null) ? "value_value" : "value_empty" : (m.StorageBackupMade != null) ? "usb_drive_value" : "usb_drive_empty", "storage_name", (m.StorageName != null) ? (object)(m.StorageName) : "", "storage_backup_made", (m.StorageBackupMade != null) ? (object)(m.StorageBackupMade) : ""), Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
                    if (cat?.Find(m.Id) == null) c.Children.Add(T(L10n.Msg.T("workbench.community.no_longer_listed_still_remove"), Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
                    if (CommunityResolver.UpdateAvailable(cat, m)) c.Children.Add(T(L10n.Msg.T("workbench.community.approved_update_available_see_updates"), Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
                    var mm = m; var tag = kv.Key;
                    c.Children.Add(Buttons(m.State == CommunityLedger.Installed || m.State == CommunityLedger.Incomplete ? B(L10n.Msg.T("workbench.window_shared.remove"), "Btn", () => ShowCommRemove(mm)) : null,
                        kept.Contains(m.Package) ? B(L10n.Msg.T("workbench.community.put_back_kept_settings"), "Btn.Ghost", () => StartComm(new CommunityChange { RestoreSettings = { mm.Id } })) : null,
                        m.BackupPath != null ? B(L10n.Msg.T("workbench.community.restore_pre_install_backup_2"), "Btn.Ghost", () => ShowCommRollback(tag, mm)) : null));
                    var card = Card(c); card.Margin = new Thickness(0); cards.Add(card);
                }
                sp.Children.Add(CardGrid(300, 2, cards.ToArray()));
            }
            sp.Children.Add(T(L10n.Msg.T("workbench.community.workbench_checks_each_mods_files_again_whenever"), Ty.Small, false, true, new Thickness(0, 12, 0, 0)));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.check_console"), "Btn", () => StartComm(null))));
        }

        void CommUpdatesView(StackPanel sp, CommunityCatalog cat)
        {
            var ups = CommunityLedger.All(settings).SelectMany(kv => kv.Value.Where(m => CommunityResolver.UpdateAvailable(cat, m)).Select(m => (tag: kv.Key, m))).ToList();
            if (ups.Count == 0)
            {
                var c = new StackPanel();
                c.Children.Add(T(L10n.Msg.T("workbench.community.no_updates"), Ty.CardTitle, true, false, new Thickness(0, 0, 0, 8)));
                c.Children.Add(T(L10n.Msg.T("workbench.community.update_appears_here_only_when_newer_version_mod"), Ty.Text));
                sp.Children.Add(Card(c)); return;
            }
            foreach (var (tag, m) in ups)
            {
                var r = cat.Find(m.Id); var c = new StackPanel();
                c.Children.Add(T(m.Name, Ty.CardTitle, true, false, new Thickness(0, 0, 0, 4)));
                c.Children.Add(T(L10n.Msg.T("workbench.community.console_version_now_version_approved", "tag", tag, "version", m.Version, "version_2", r.Version), Ty.Text));
                foreach (var w in r.Warnings) c.Children.Add(Note(L10n.Msg.T("workbench.community.author_says", "value", w), "warn"));
                c.Children.Add(Buttons(B(L10n.Msg.T("workbench.community.review_update"), "Btn.Primary", () => StartComm(new CommunityChange { Update = { m.Id } })), B(L10n.Msg.T("workbench.community.details"), "Btn.Ghost", () => ShowCommDetails(r))));
                sp.Children.Add(Card(c));
            }
        }

        void ShowCommRemove(CommunityInstalled m)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.community.remove", "name", m.Name), L10n.Msg.T("workbench.community.hakchi_runs_own_removal_consoles_next_normal", "name", m.Name));
            var c = new StackPanel();
            var keep = new RadioButton { IsChecked = true, Margin = new Thickness(0, 0, 0, 8), Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = L10n.Msg.T("workbench.community.remove_mod_settings_favorites_kept_console_they") } };
            var drop = new RadioButton { Margin = new Thickness(0, 0, 0, 8), Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = L10n.Msg.T("workbench.community.also_remove_mods_settings_favorites") } };
            System.Windows.Automation.AutomationProperties.SetName(keep, L10n.Msg.T("workbench.community.remove_mod")); System.Windows.Automation.AutomationProperties.SetName(drop, L10n.Msg.T("workbench.community.also_remove_mods_settings_favorites_2"));
            c.Children.Add(keep); c.Children.Add(drop);
            c.Children.Add(T(L10n.Msg.T("workbench.community.either_way_console_backed_up_first_restore_pre"), Ty.Small, false, true));
            sp.Children.Add(Card(c));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.community.review_removal"), "Btn.Primary", () => StartComm(new CommunityChange { Remove = { m.Id }, RemoveSettings = drop.IsChecked == true })), B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", () => ShowCommunity("installed"))));
            Show(sp, "community-remove");
        }

        /// <summary>Restore the Pre-install Backup: the backup found and checked here, the warning in plain words, then Console Restore's own
        /// review of that backup (which backs up the console as it is then)</summary>
        void ShowCommRollback(string tag, CommunityInstalled m)
        {
            var pv = new ProgressView(this, L10n.Msg.T("workbench.community.checking_pre_install_backup"), L10n.Msg.T("workbench.community.backup_made_before_installed_read_checked", "name", m.Name), L10n.Msg.T("workbench.community.back"), () => ShowCommunity("installed"));
            Show(pv.Panel, "progress");
            Task.Run(() =>
            {
                var (file, warn, why) = CommunityRollback.Check(settings, tag, m);
                Dispatcher.Invoke(() =>
                {
                    var sp = SectionHead(L10n.Msg.T("workbench.community.restore_pre_install_backup"), null);
                    if (why != null) sp.Children.Add(Note(why, "bad"));
                    else
                    {
                        sp.Children.Add(Note(warn, "warn"));
                        if (m.StorageBackupPath != null) sp.Children.Add(Note(L10n.Msg.T("workbench.community.also_changes_usb_drive_sd_card_restore_puts_back", "name", m.Name), "info"));
                        sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.community.backup", "file", file), L10n.Msg.T("workbench.community.sha_256", "backup_sha256", m.BackupSha256), m.StorageBackupPath != null ? L10n.Msg.T("workbench.community.usb_sd_backup_sha_256", "storage_backup_path", m.StorageBackupPath, "storage_backup_sha256", m.StorageBackupSha256) : null, m.RecoverySetRecord != null ? L10n.Msg.T("workbench.community.recovery_set", "recovery_set_record", m.RecoverySetRecord) : null));
                    }
                    sp.Children.Add(Buttons(why == null ? B(L10n.Msg.T("workbench.community.continue_restore"), "Btn.Primary", () => { Enter("Console Restore"); ShowRestoreReview(file); }) : null, B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", () => ShowCommunity("installed"))));
                    Show(sp, "community-rollback");
                });
            });
        }

        // ------------------------------------------------------------------ one change: read, files, review, confirm, result
        void StartComm(CommunityChange ch)
        {
            commPending = ch; commRes = null; commStorage = null; commStorageBound = null;
            var req = ConsoleReq("community");
            if (CommFixture != null) req.Add("catalog", CommFixture);
            StartOp("community", L10n.Msg.T("workbench.window_shared.checking_console"), L10n.Msg.T("workbench.community.workbench_reads_mods_console_nothing_written"), req);
        }

        /// <summary>the worker's Community Mods events; false when the event is not one of them</summary>
        bool OnCommunityEvent(Dictionary<string, object> ev)
        {
            switch (ev.S("event"))
            {
                case "community-state":
                    commState = ev;
                    if (ev.S("refusal") != null) return true;   // the result that follows says why
                    if (commPending == null) { worker?.Send(new JObj { { "cmd", "end" } }); return true; }
                    var cat = CommCatalog(); var pk = (ev.A("packages") ?? new List<object>()).OfType<string>().ToList();
                    var ledger = (ev.A("ledger") ?? new List<object>()).OfType<Dictionary<string, object>>().Select(CommunityInstalled.From).ToList();
                    commRes = CommunityResolver.Resolve(cat, ledger, pk, commPending);
                    if (!commRes.Ok) { CommRefused(commRes.Refusal); return true; }
                    if (commRes.Items.Any(i => i.Places)) ShowCommFiles(); else CommNext();
                    return true;
                case "community-plan": ShowCommPlan(ev.O("plan")); return true;
            }
            return false;
        }

        /// <summary>leaves the session before its result, as Leave does (nothing the worker still sends changes the page), back to Community Mods</summary>
        void CommLeave(string view = null)
        {
            if (worker != null && worker.Running) { quitting = true; worker.Cancel(); worker.Send(new JObj { { "cmd", "quit" } }); }
            ShowCommunity(view);
        }

        void CommRefused(string why)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.community.change_cannot_made"), null);
            sp.Children.Add(Note(L10n.Msg.T("workbench.community.text", "changed", (why.EndsWith(L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3"), StringComparison.Ordinal)) ? "empty" : "nothing_was", "why", why), "warn"));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back"), "Btn", () => CommLeave())));
            Show(sp, "community-files");
        }

        /// <summary>the approved file for each mod to install: already admitted on this PC, downloaded into a folder the person chooses, or
        /// chosen on this PC; every one checked against its pin before the review</summary>
        void ShowCommFiles(string message = null, string kind = "info")
        {
            var res = commRes; if (res == null) return;
            var sp = SectionHead(L10n.Msg.T("workbench.community.mods_files"), L10n.Msg.T("workbench.community.each_mods_file_comes_authors_release_exactly"));
            foreach (var f in res.Feedback) sp.Children.Add(Note(f, "info"));
            bool all = true;
            foreach (var it in res.Placed)
            {
                var r = it.Record; var v = it.Variant; var c = new StackPanel();
                c.Children.Add(T(r.Name + " " + r.Version + (v.IsDefault ? "" : " (" + v.Variant + ")"), Ty.CardTitle, true, false, new Thickness(0, 0, 0, 4)));
                if (commFiles.TryGetValue(v.Sha256, out var have) && CommunityAdmission.Admit(r, v, have).pkg != null) c.Children.Add(Note(L10n.Msg.T("workbench.community.ready_approved_file_pc", "have", have), "ok"));
                else
                {
                    all = false; commFiles.Remove(v.Sha256);
                    c.Children.Add(T(CommunityAdmission.NoFileText, Ty.Text));
                    c.Children.Add(T(L10n.Msg.T("workbench.community.download_file_saved_only_where_choose", "size", Units.Gb(v.Bytes), "host", new Uri(v.Url).Host), Ty.Small, false, true, new Thickness(0, 4, 0, 0)));
                    var rr = r; var vv = v;
                    c.Children.Add(Buttons(B(L10n.Msg.T("workbench.community.download"), "Btn", () => CommDownload(rr, vv)), B(L10n.Msg.T("workbench.community.choose_file"), "Btn.Ghost", () => CommChoose(rr, vv))));
                }
                c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.community.release_file", "url", v.Url), L10n.Msg.T("workbench.community.size_bytes", "bytes", v.Bytes), L10n.Msg.T("workbench.window_shared.sha_256", "sha256", v.Sha256)));
                sp.Children.Add(Card(c));
            }
            if (message != null) sp.Children.Add(Note(message, kind));
            sp.Children.Add(Buttons(B(commRes.External.Count > 0 ? L10n.Msg.T("workbench.community.next") : L10n.Msg.T("workbench.community.review_change"), "Btn.Primary", CommNext, all), B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => CommLeave())));
            Show(sp, "community-files");
        }

        /// <summary>after the files: the USB drive or SD card page when a mod changes one, otherwise the review</summary>
        void CommNext() { if (commRes != null && commRes.External.Count > 0) ShowCommStorage(); else CommSendChange(); }

        /// <summary>a mod that changes a USB drive or SD card: the USB and SD backup of that storage, chosen with the CCS file dialog and checked
        /// here (the engine checks it again from scratch before the review and when you confirm)</summary>
        void ShowCommStorage(string message = null, string kind = "info")
        {
            var res = commRes; if (res == null) return;
            var sp = SectionHead(L10n.Msg.T("workbench.community.usb_drive_sd_card"), L10n.Msg.T("workbench.community.workbench_never_writes_usb_drive_sd_card_mod"));
            var c = new StackPanel();
            var mods = res.Items.Where(i => i.Op != "restore-settings" && i.Record.WritesExternal).Select(i => i.Record).Distinct().ToList();
            foreach (var r in mods) c.Children.Add(T(r.Name + ": " + r.ExternalText, Ty.Text, false, false, new Thickness(0, 0, 0, 6)));
            c.Children.Add(T(L10n.Msg.T("workbench.community.backup_must_hold_these_places_drive"), Ty.Body, true));
            foreach (var l in res.External) c.Children.Add(T(L10n.Msg.T("workbench.community.console", "on_drive", CommunityStorage.OnDrive(l) ?? l, "value_2", l), Ty.Text));
            c.Children.Add(T(L10n.Msg.T("workbench.community.back_up_whole_drive_least_folders_hold_these"), Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
            sp.Children.Add(Card(c));
            var b = commStorageBound;
            if (b != null)
            {
                var k = new StackPanel();
                k.Children.Add(T(L10n.Msg.T("workbench.community.chosen_backup"), Ty.CardTitle, true, false, new Thickness(0, 0, 0, 6)));
                k.Children.Add(T(b.IdentityText, Ty.Text));
                foreach (var cv in b.Cover) k.Children.Add(T(L10n.Msg.T("workbench.community.in", "location", cv.location, "how", cv.how), Ty.Small, false, true));
                k.Children.Add(Note(CommunityStorage.CheckedText, "ok"));
                k.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.window_shared.file", "path", b.Path), L10n.Msg.T("workbench.window_shared.sha_256", "sha256", b.Sha256), L10n.Msg.T("workbench.window_shared.backup_id", "backup_id", b.BackupId)));
                sp.Children.Add(Card(k));
            }
            if (message != null) sp.Children.Add(Note(message, kind));
            sp.Children.Add(Buttons(B(b == null ? L10n.Msg.T("workbench.community.choose_backup") : L10n.Msg.T("workbench.community.choose_another_backup"), b == null ? "Btn" : "Btn.Ghost", CommChooseStorage), B(L10n.Msg.T("workbench.community.make_usb_sd_backup"), "Btn.Ghost", () => { CommLeave(); Go("USB and SD Backup"); })));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.community.review_change"), "Btn.Primary", CommSendChange, b != null), B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => CommLeave())));
            Show(sp, "community-storage");
        }

        void CommChooseStorage()
        {
            var folder = StorageBackup.Folder(settings);
            var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.community.choose_usb_sd_backup_storage"), Directory.Exists(folder) ? folder : null, L10n.Msg.T("workbench.window_shared.usb_sd_backups_zip") + "|*.zip", "storage-backup");
            if (chosenFile == null) return;
            var places = commRes?.External.ToList() ?? new List<string>();
            var pv = new ProgressView(this, L10n.Msg.T("workbench.community.checking_usb_sd_backup"), L10n.Msg.T("workbench.community.whole_file_read_checked_nothing_written"), null, null);
            Show(pv.Panel, "progress");
            Task.Run(() =>
            {
                var (bound, why) = CommunityStorage.Bind(chosenFile, places);
                Dispatcher.Invoke(() =>
                {
                    if (bound != null) { commStorage = chosenFile; commStorageBound = bound; ShowCommStorage(); }
                    else { commStorage = null; commStorageBound = null; ShowCommStorage(why, "bad"); }
                });
            });
        }

        void CommChoose(CommunityRecord r, CommunityVariant v)
        {
            var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.community.choose_approved_file", "name", r.Name, "version", r.Version), null, L10n.Msg.T("workbench.community.hakchi_packages_hmod") + "|*.hmod", "community-package", v.FileName);
            if (chosenFile == null) return;
            var (pkg, why) = CommunityAdmission.Admit(r, v, chosenFile);
            if (pkg != null) commFiles[v.Sha256] = pkg.File;
            ShowCommFiles(pkg != null ? null : why, "bad");
        }

        void CommDownload(CommunityRecord r, CommunityVariant v)
        {
            var chosenFile = CcsFileDialog.SaveFile(this, L10n.Msg.T("workbench.community.choose_where_save_file", "name", r.Name), null, v.FileName, L10n.Msg.T("workbench.community.hakchi_packages_hmod") + "|*.hmod", false, "community-package");
            if (chosenFile == null) return;
            var folder = Path.GetDirectoryName(chosenFile);
            var pv = new ProgressView(this, L10n.Msg.T("workbench.community.downloading", "name", r.Name), L10n.Msg.T("workbench.community.authors_release", "url", v.Url), null, null);
            Show(pv.Panel, "progress");
            Task.Run(() =>
            {
                var (file, why) = CommunityDownload.Fetch(r, v, folder, (n, total) => Dispatcher.BeginInvoke(new Action(() => pv.Update(L10n.Msg.T("workbench.community.downloading_2"), n, total))));
                string bad = why;
                if (file != null) { var (pkg, w2) = CommunityAdmission.Admit(r, v, file); if (pkg != null) commFiles[v.Sha256] = pkg.File; else bad = w2; }
                Dispatcher.Invoke(() => ShowCommFiles(bad, "bad"));
            });
        }

        void CommSendChange()
        {
            var ch = commPending; if (ch == null) return;
            var j = new JObj { { "cmd", "community-change" }, { "install", ch.Install.Cast<object>().ToList() }, { "update", ch.Update.Cast<object>().ToList() }, { "remove", ch.Remove.Cast<object>().ToList() },
                { "restore_settings", ch.RestoreSettings.Cast<object>().ToList() }, { "remove_settings", ch.RemoveSettings } };
            var files = new JObj();
            foreach (var it in commRes?.Placed ?? Enumerable.Empty<CommunityItem>()) if (commFiles.TryGetValue(it.Variant.Sha256, out var f)) files.Add(it.Record.Id, f);
            j.Add("files", files);
            if (commStorage != null) j.Add("storage_backup", commStorage);
            progress.Update(L10n.Msg.T("workbench.community.backing_up_console_now_before_anything_changes"), 0, 0); Show(progress.Panel, "progress");
            worker?.Send(j);
        }

        void ShowCommPlan(Dictionary<string, object> p)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.community.review_change"), L10n.Msg.T("workbench.community.would_change_nothing_been_written_yet", "console", Con));
            var chs = p.O("chooser");
            if (chs != null)
            {
                var nc = new StackPanel();
                nc.Children.Add(T(chs.S("title"), Ty.CardTitle, true, false, new Thickness(0, 0, 0, 6)));
                nc.Children.Add(T(L10n.Msg.Reason(chs.S("text")), Ty.Text));
                sp.Children.Add(Card(nc));
            }
            var c = new StackPanel();
            foreach (var a in (p.A("addons") ?? new List<object>()).OfType<Dictionary<string, object>>())
                c.Children.Add(T(L10n.Msg.T("workbench.community.add_startup_chooser", "chooser", (a.S("name") == "ccs-nucleus-chooser") ? "startup_chooser" : "what_opens", "label", a.S("label")), Ty.Body, true, false, new Thickness(0, 0, 0, 4)));
            foreach (var a in (p.A("updates") ?? new List<object>()).OfType<Dictionary<string, object>>())
                c.Children.Add(T(L10n.Msg.T("workbench.community.update_version_settings_choices_kept", "label", a.S("label")), Ty.Body, true, false, new Thickness(0, 0, 0, 4)));
            if (p.S("start") != null) c.Children.Add(T(L10n.Msg.T("workbench.community.startup_chooser_appears_power"), Ty.Body, true, false, new Thickness(0, 0, 0, 4)));
            foreach (var m in (p.A("menus_added") ?? new List<object>()).OfType<Dictionary<string, object>>()) c.Children.Add(T(L10n.Msg.T("workbench.community.add_startup_chooser_shown", "name", m.S("name"), "label", m.S("label")), Ty.Body, true, false, new Thickness(0, 0, 0, 4)));
            foreach (var m in (p.A("menus_removed") ?? new List<object>()).OfType<Dictionary<string, object>>()) c.Children.Add(T(L10n.Msg.T("workbench.community.remove_startup_chooser", "name", m.S("name")), Ty.Body, true, false, new Thickness(0, 0, 0, 4)));
            foreach (var it in (p.A("items") ?? new List<object>()).OfType<Dictionary<string, object>>())
            {
                var n = it.S("name"); var op = it.S("op");
                var line = op == "install" ? L10n.Msg.T("workbench.community.install_version", "standard", (it.S("variant") != "standard") ? "version" : "empty", "value", n, "version", it.S("version"), "variant", (it.S("variant") != "standard") ? (object)(it.S("variant")) : "")
                    : op == "update" ? L10n.Msg.T("workbench.community.update", "value", n, "version", it.S("version")) : op == "switch" ? L10n.Msg.T("workbench.community.change_version", "value", n, "variant", it.S("variant"))
                    : op == "remove" ? L10n.Msg.T("workbench.community.remove_settings_favorites_kept", "keep_settings", (it.B("keep_settings")) ? "its_settings" : "empty", "value", n) : L10n.Msg.T("workbench.community.put_back_kept_settings_favorites", "value", n);
                c.Children.Add(T(L10n.Msg.T("workbench.community.alpha", "remove", (it.B("alpha") && op != "remove") ? "alpha" : "empty", "line", line), Ty.Body, true, false, new Thickness(0, 0, 0, 4)));
                if (it.S("reason") != null) c.Children.Add(T("   " + L10n.Msg.Reason(it.S("reason")), Ty.Text, false, true));
            }
            foreach (var u in (p.A("upstream_removals") ?? new List<object>()).OfType<string>()) c.Children.Add(Note(u, "warn"));
            c.Children.Add(T(L10n.Msg.Reason(p.S("text")) ?? "", Ty.Text, false, false, new Thickness(0, 8, 0, 6)));
            foreach (var n in (p.A("notes") ?? new List<object>()).OfType<string>().Where(x => !(p.A("upstream_removals") ?? new List<object>()).Contains(x) && !(p.A("feedback") ?? new List<object>()).Contains(x))) c.Children.Add(T(n, Ty.Text, false, true, new Thickness(0, 0, 0, 4)));
            c.Children.Add(T(L10n.Msg.T("workbench.community.backup_made_just_now", "protective_backup", p.S("protective_backup")), Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), new object[] { L10n.Msg.T("workbench.community.steps", "of_type", string.Join(", ", (p.A("steps") ?? new List<object>()).OfType<string>())) }
                .Concat((p.A("packages") ?? new List<object>()).OfType<Dictionary<string, object>>().Select(x => (object)L10n.Msg.T("workbench.community.sha_256_hakchi_package_own_scripts", "name", x.S("name"), "file", x.S("file"), "sha256", x.S("sha256"), "package", x.S("package"), "of_type", string.Join(", ", (x.A("scripts") ?? new List<object>()).OfType<string>()))))
                .Concat(new object[] { p.O("removal_list") == null ? null : L10n.Msg.T("workbench.community.removal_list_sha_256", "removal_list", p.O("removal_list").S("names"), "removal_list_2", p.O("removal_list").S("sha256")), L10n.Msg.T("workbench.community.catalog_generation_sha_256", "catalog", (p.O("catalog")?.L("generation", 0)).ToString(), "catalog_2", p.O("catalog")?.S("sha256")), L10n.Msg.T("workbench.community.plan", "digest", p.S("digest")) }).ToArray()));
            sp.Children.Add(Card(c));
            var stg = p.O("storage"); CheckBox sure = null;
            if (stg != null)
            {
                var k = new StackPanel();
                k.Children.Add(T(L10n.Msg.T("workbench.community.usb_drive_sd_card"), Ty.CardTitle, true, false, new Thickness(0, 0, 0, 6)));
                k.Children.Add(T(L10n.Msg.T("workbench.community.backup_2", "identity_text", stg.S("identity_text")), Ty.Text));
                foreach (var cv in (stg.A("cover") ?? new List<object>()).OfType<Dictionary<string, object>>()) k.Children.Add(T(L10n.Msg.T("workbench.community.in", "location", cv.S("location"), "how", cv.S("how")), Ty.Small, false, true));
                k.Children.Add(Note(stg.S("checked"), "ok"));
                k.Children.Add(Note(stg.S("not_checked"), "warn"));
                sure = new CheckBox { Content = new TextBlock { Text = p.S("storage_confirm"), TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 8, 0, 0), Foreground = Res<Brush>("B.Ink") };
                System.Windows.Automation.AutomationProperties.SetName(sure, p.S("storage_confirm"));
                k.Children.Add(sure);
                k.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.window_shared.file", "path", stg.S("path")), L10n.Msg.T("workbench.window_shared.sha_256", "sha256", stg.S("sha256")), L10n.Msg.T("workbench.window_shared.backup_id", "backup_id", stg.S("backup_id"))));
                sp.Children.Add(Card(k));
            }
            var go = B(L10n.Msg.T("workbench.community.make_change"), "Btn.Primary", () => { progress.Update(L10n.Msg.T("workbench.community.checking_backups_files_again"), 0, 0); Show(progress.Panel, "progress"); worker?.Send(new JObj { { "cmd", "community-confirm" }, { "digest", p.S("digest") }, { "nonce", p.S("nonce") }, { "storage_confirmed", sure?.IsChecked == true } }); }, sure == null);
            if (sure != null) { sure.Checked += (s, e) => go.IsEnabled = true; sure.Unchecked += (s, e) => go.IsEnabled = false; }
            sp.Children.Add(Buttons(go, B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => CommLeave())));
            Show(sp, "community-plan");
        }

        void CommunityResult(Dictionary<string, object> r)
        {
            var st = r.S("state"); commPending = null;
            if (st == "checked") { worker?.Send(new JObj { { "cmd", "quit" } }); ShowCommunity("installed"); return; }
            var sp = new StackPanel();
            if (st == "scheduled")
            {
                sp.Children.Add(PageTitle(L10n.Msg.T("workbench.community.ready_consoles_next_start")));
                sp.Children.Add(Note(L10n.Msg.T("workbench.community.switch_console_off_disconnect_usb_cable_switch"), "ok"));
            }
            else
            {
                sp.Children.Add(PageTitle(st == "canceled" ? L10n.Msg.T("workbench.window_shared.canceled") : st == "unavailable" ? L10n.Msg.T("workbench.window_shared.not_available_version") : st == "refused" ? L10n.Msg.T("workbench.community.nothing_changed") : L10n.Msg.T("workbench.community.change_did_not_finish")));
                sp.Children.Add(Note(L10n.Msg.Reason(r.S("problem")) ?? "", st == "canceled" ? "info" : st == "stopped" ? "bad" : "warn"));
                if (st == "stopped") sp.Children.Add(T(L10n.Msg.T("workbench.community.console_does_not_start_before_console_restore"), Ty.Text, false, true));
            }
            if (st == "scheduled" && r.S("recovery_set") != null) sp.Children.Add(T(L10n.Msg.T("workbench.community.backup_console_made_just_now_usb_sd_backup_chose"), Ty.Text, false, true));
            sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), r.S("record") != null ? L10n.Msg.T("workbench.window_shared.record", "record", r.S("record")) : null, r.S("protective") != null ? L10n.Msg.T("workbench.community.backup_made_just_now_2", "protective", r.S("protective")) : null,
                r.S("storage_backup") != null ? L10n.Msg.T("workbench.community.usb_sd_backup", "storage_backup", r.S("storage_backup")) : null, r.S("recovery_set") != null ? L10n.Msg.T("workbench.community.recovery_set_2", "recovery_set", r.S("recovery_set")) : null,
                (r.A("done") ?? new List<object>()).Count > 0 ? L10n.Msg.T("workbench.community.steps_done", "of_type", string.Join(", ", (r.A("done") ?? new List<object>()).OfType<string>())) : null));
            sp.Children.Add(Buttons(st == "scheduled" ? B(L10n.Msg.T("workbench.window_shared.restart_console"), "Btn.Primary", () => worker?.Send(new JObj { { "cmd", "finish" } })) : null,
                B(L10n.Msg.T("workbench.window_shared.done"), st == "scheduled" ? "Btn.Ghost" : "Btn", () => { worker?.Send(new JObj { { "cmd", "quit" } }); ShowCommunity(st == "scheduled" ? "installed" : null); })));
            Show(sp, "community-result");
        }

        // ------------------------------------------------------------------ the add-ons page: the catalog's cards under CCS Mod's
        /// <summary>the community cards on the add-ons page, only when the catalog lists entries: the scope statement, then each section in its
        /// order with standard cards. A choice selects what it needs (and says why); a conflict is refused with its own words; unselecting what
        /// another choice needs asks first. The chosen entries are installed from Community Mods, each change with its own review and backup.</summary>
        void CommunityCards(StackPanel sp, AddonSession a)
        {
            var cat = CommCatalog(); if (cat == null || cat.Empty) return;
            sp.Children.Add(Note(CommunityScope, "info"));
            var ledger = a?.Tag == null ? new List<CommunityInstalled>() : CommunityLedger.Load(settings, a.Tag);   // what Workbench installed on this console counts as there
            var have = ledger.Where(m => m.State == CommunityLedger.Installed).Select(m => m.Package).ToList();
            var boxes = new Dictionary<string, CheckBox>(StringComparer.Ordinal);
            var feedback = new StackPanel();
            bool quiet = false;
            void Say(string text, string kind, params UIElement[] buttons) { feedback.Children.Clear(); if (text != null) { feedback.Children.Add(Note(text, kind)); if (buttons.Length > 0) feedback.Children.Add(Buttons(buttons)); } }
            void Set(string id, bool on) { quiet = true; if (boxes.TryGetValue(id, out var b)) b.IsChecked = on; quiet = false; if (on) commPick.Add(id); else commPick.Remove(id); }
            foreach (var sec in CommunityCatalog.SectionOrder)
            {
                var list = cat.Section(sec); if (list.Count == 0) continue;
                sp.Children.Add(Group(CommunityCatalog.SectionTitle(sec)));
                var cards = new List<UIElement>();
                foreach (var r in list)
                {
                    var cb = new CheckBox { IsChecked = commPick.Contains(r.Id), VerticalContentAlignment = VerticalAlignment.Center }; boxes[r.Id] = cb; var rec = r;
                    cb.Checked += (s, e) =>
                    {
                        if (quiet) return;
                        var res = CommunityResolver.Resolve(cat, ledger, have, new CommunityChange { Install = commPick.Concat(new[] { rec.Id }).Distinct().ToList() });
                        if (!res.Ok) { Set(rec.Id, false); Say(res.Refusal, "warn"); return; }
                        foreach (var it in res.Items) Set(it.Record.Id, true);
                        Say(res.Feedback.Count > 0 ? string.Join(" ", res.Feedback) : null, "info");
                    };
                    cb.Unchecked += (s, e) =>
                    {
                        if (quiet) return;
                        var needs = commPick.Where(x => x != rec.Id && cat.Find(x)?.Depends.Contains(rec.Id) == true).ToList();
                        if (needs.Count == 0) { commPick.Remove(rec.Id); Say(null, null); return; }
                        Set(rec.Id, true);
                        var names = string.Join(" and ", needs.Select(x => cat.Find(x).Name));
                        Say(L10n.Msg.T("workbench.community.need_unselect_too", "names", names, "name", rec.Name, "count", needs.Count), "warn",
                            B(L10n.Msg.T("workbench.community.unselect_them_too", "count", needs.Count), "Btn", () => { foreach (var x in needs) Set(x, false); Set(rec.Id, false); Say(null, null); }),
                            B(L10n.Msg.T("workbench.community.keep", "name", rec.Name), "Btn.Ghost", () => Say(null, null)));
                    };
                    cards.Add(CommCard(r, cb, a?.Tag));
                }
                sp.Children.Add(CardGrid(300, 2, cards.ToArray()));
            }
            sp.Children.Add(feedback);
            sp.Children.Add(T(L10n.Msg.T("workbench.community.community_add_ons_choose_here_installed"), Ty.Small, false, true, new Thickness(0, 4, 0, 12)));
        }
    }
}
