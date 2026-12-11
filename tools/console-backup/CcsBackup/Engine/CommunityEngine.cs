// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Community Mods: installing, updating and removing listed authors' packages through hakchi's own route, on a console Hakchi2 CE 3.9.3
// prepared, in the preparation image's session (ram/ccscomm), behind its own boundary Gate.CommunityWrites. Like MethodEngine for CCS Mod
// and CCS Nucleus: the console's next normal start runs hakchi's p7080_hmods, which runs each listed package's own uninstall (the names in
// transfer/uninstall, in that order), then installs transfer/*.hmod in sorted order, then transfer/hmod/*.hmod.
//   1 check     the console identified and its model, region and Hakchi build matched against each record; hakchi's packages, what waits
//               in its transfer folder and the free space (ccsprep mstate) and each mod's state (ccscomm cstate); the change resolved in one
//               plan (CommunityResolver: dependencies, variant, conflicts, bases kept under what needs them, the author's own automatic
//               removals); each package file admitted by its exact pin and checked as an archive (CommunityAdmission)
//   2 protect   a mod that writes a USB drive or SD card: the USB and SD backup of that storage the person chose, verified from scratch,
//               holding every place the mod's record names, bound (CommunityStorage.cs); then a complete, verified backup of the console as
//               it is now, in this session
//   3 plan      a community menu CCS Nucleus's startup chooser starts (CommunityRecord.ChooserMenu) is a choice there: when the chooser is
//               not on the console, the same change adds it first (method:ccs-nucleus when CCS Nucleus is not there either, then
//               method:ccs-nucleus-chooser, their packages placed in hakchi's transfer folder; nstart, the chooser shown at start with
//               everything else of the start setting kept, or Original Menu when nothing is chosen where CCS Nucleus arrives now). A CCS
//               Nucleus (or chooser) installed in an earlier version is updated in the same change (this build's package placed over it,
//               installed by hakchi before CCS Nucleus starts anything; its settings and choices kept), named in the review.
//               ckeep (a mod's settings and favorites copied to Classic Cart Studio's own folder before its own removal deletes them, unless
//               the person chose to remove them too), cforget (that copy removed, only when chosen), nmdrop (a removed menu's choice taken
//               out of CCS Nucleus's list), cunlist (one removal list, a package that needs another before it), nmadd (a menu's choice
//               added to CCS Nucleus's list, or changed to its new package or program), cput (each package, its dependencies first: a
//               package whose dependency arrives in the same change waits in hmod/), crestore (kept settings put back where nothing is).
//               The review names every piece added. A one-time confirmation for exactly this plan
//   4 recheck   at the confirmation: the protective backup, the USB and SD backup and every package file held open and checked again
//               (the person must also confirm the USB and SD backup is of the storage the console uses: Workbench cannot read that storage
//               through the console), the console's state read again and unchanged, the recovery set of both backups and the record
//               saved before the first write
//   5 write     each step once; each is read back; the first failure stops every later step; nothing is retried or undone automatically
//   6 verify    what waits for the next start is exactly this plan's files; kept copies read back
// The PC keeps a ledger of what Workbench installed on each console (the record as it was listed, the pin, the payload's files, the backup
// made before), so a mod stays manageable after it is delisted, and the next connection reconciles it: hakchi listing a package is not
// enough; its files are read back and compared (ccscomm cverify). Hmods run with full control of the console: the pin proves the file is
// the approved one, it does not make the author's code safe or limit what it does.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.External;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsBackup.Engine
{
    /// <summary>what a person asked for: entries to install, update or remove, kept settings to put back; files: the approved package file
    /// on this PC for each installed or updated entry (id -> file)</summary>
    public sealed class CommunityChange
    {
        public List<string> Install = new List<string>(), Update = new List<string>(), Remove = new List<string>(), RestoreSettings = new List<string>();
        /// <summary>with Remove: also remove the mod's settings and favorites (normal removal keeps them)</summary>
        public bool RemoveSettings;
        public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>a mod that writes a USB drive or SD card: the USB and SD backup of that storage the person chose on this PC</summary>
        public string StorageBackup;
        public bool Empty => Install.Count + Update.Count + Remove.Count + RestoreSettings.Count == 0;
        public JObj ToJson() => new JObj { { "install", Install.Cast<object>().ToList() }, { "update", Update.Cast<object>().ToList() }, { "remove", Remove.Cast<object>().ToList() }, { "restore_settings", RestoreSettings.Cast<object>().ToList() }, { "remove_settings", RemoveSettings }, { "storage_backup", StorageBackup } };
    }

    /// <summary>a community menu as a choice in CCS Nucleus's startup chooser (its registry option of kind "community"): the menu's hakchi
    /// package, its program as a console path and the label the chooser shows</summary>
    public sealed class CommunityMenuChoice
    {
        public string Id, RecordId, Name, Package, Program, Label;
        public string Label64 => Convert.ToBase64String(Encoding.ASCII.GetBytes(Label ?? ""));
        public JObj ToJson() => new JObj { { "id", Id }, { "entry", RecordId }, { "name", Name }, { "package", Package }, { "program", Program }, { "label", Label } };
    }

    public static class CommunityMenus
    {
        /// <summary>the ccsprep steps that add (or change) and remove a menu's choice in CCS Nucleus's list</summary>
        public static readonly string[] Steps = { "nmadd", "nmdrop" };
        /// <summary>the choice's id in CCS Nucleus's list, from the entry's stable id</summary>
        public static string ChoiceId(string recordId) { using (var h = SHA256.Create()) return "cm-" + Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes(recordId ?? ""))).Substring(0, 12); }
        /// <summary>the label the chooser shows: the entry's name in the characters the chooser draws (others become spaces), at most 60</summary>
        public static string LabelOf(string name)
        {
            var t = new string((name ?? "").Select(ch => ch < 128 && (char.IsLetterOrDigit(ch) || " .,'!&()+:-".IndexOf(ch) >= 0) ? ch : ' ').ToArray());
            t = Regex.Replace(t, " {2,}", " ").Trim(); if (t.Length > 60) t = t.Substring(0, 60).TrimEnd();
            return t.Length == 0 ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.community_menu") : t;
        }
        public static string ProgramOf(string relative) => "/var/lib/hakchi/rootfs/" + relative;
        public static CommunityMenuChoice For(CommunityRecord r, CommunityVariant v) => new CommunityMenuChoice { Id = ChoiceId(r.Id), RecordId = r.Id, Name = r.Name, Package = v.Package, Program = ProgramOf(r.LaunchProgram), Label = LabelOf(r.Name) };
        public static string Label64Text(string b64) { try { return b64 == null ? null : Encoding.ASCII.GetString(Convert.FromBase64String(b64)); } catch (FormatException) { return null; } }
    }

    /// <summary>one entry's part in a change. op: install, update, switch (to the variant the new combination needs), remove, restore-settings</summary>
    public sealed class CommunityItem
    {
        public CommunityRecord Record; public CommunityVariant Variant; public string Op, OldPackage, Reason; public int Tier; public bool KeepSettings;
        public bool Places => Op == "install" || Op == "update" || Op == "switch";
        public bool Unlists => Op == "remove" || Op == "switch" || Op == "update" && Record.UpdateMethod == "uninstall-first";
        public JObj ToJson() => new JObj { { "id", Record.Id }, { "name", Record.Name }, { "version", Record.Version }, { "op", Op }, { "variant", Variant?.Variant }, { "package", Variant?.Package }, { "old_package", OldPackage },
            { "tier", Tier }, { "reason", Reason }, { "keep_settings", KeepSettings }, { "alpha", Record.Alpha } };
    }

    public sealed class CommunityResolution
    {
        public readonly List<CommunityItem> Items = new List<CommunityItem>();
        /// <summary>dependency and variant feedback in plain words ("… needs …, so … has been selected too.")</summary>
        public readonly List<string> Feedback = new List<string>(), UpstreamRemovals = new List<string>(), External = new List<string>();
        public string Refusal;
        public bool Ok => Refusal == null;
        public IEnumerable<CommunityItem> Placed => Items.Where(i => i.Places).OrderBy(i => i.Tier).ThenBy(i => i.Variant.Package, StringComparer.Ordinal);
        /// <summary>hakchi's removal list, in its order: a package that needs another is removed before it</summary>
        public List<string> Unlist = new List<string>();
    }

    /// <summary>a package Workbench installed on a console, as the PC's ledger keeps it</summary>
    public sealed class CommunityInstalled
    {
        public string Id, Name, Version, Variant, Package, Sha256, State, Check, PlanRecord, ChangedUtc;
        public Dictionary<string, object> Record;   // the record as it was listed
        public Dictionary<string, string> Payload = new Dictionary<string, string>(StringComparer.Ordinal);   // path -> SHA-256
        public string BackupPath, BackupSha256, BackupCompletedUtc;
        /// <summary>a mod that writes a USB drive or SD card: the USB and SD backup of that storage bound to the change, and the recovery set
        /// that names it with the console's backup</summary>
        public string StorageBackupPath, StorageBackupSha256, StorageBackupMade, StorageName, RecoverySetRecord;
        /// <summary>its choice in CCS Nucleus's startup chooser (a community menu), or null</summary>
        public string ChoiceId;
        public JObj ToJson() => new JObj { { "id", Id }, { "name", Name }, { "version", Version }, { "variant", Variant }, { "package", Package }, { "sha256", Sha256 }, { "state", State }, { "check", Check },
            { "plan_record", PlanRecord }, { "changed_utc", ChangedUtc }, { "record", CommunityCatalog.ToJObj(Record) }, { "chooser_choice", ChoiceId },
            { "payload", Payload.Select(kv => (object)new JObj { { "path", kv.Key }, { "sha256", kv.Value } }).ToList() },
            { "pre_install_backup", BackupPath == null ? null : new JObj { { "path", BackupPath }, { "sha256", BackupSha256 }, { "completed_utc", BackupCompletedUtc } } },
            { "pre_install_storage_backup", StorageBackupPath == null ? null : new JObj { { "path", StorageBackupPath }, { "sha256", StorageBackupSha256 }, { "made", StorageBackupMade }, { "storage", StorageName }, { "recovery_set", RecoverySetRecord } } } };
        public static CommunityInstalled From(Dictionary<string, object> d)
        {
            var c = new CommunityInstalled { Id = d.S("id"), Name = d.S("name"), Version = d.S("version"), Variant = d.S("variant"), Package = d.S("package"), Sha256 = d.S("sha256"), State = d.S("state"), Check = d.S("check"),
                PlanRecord = d.S("plan_record"), ChangedUtc = d.S("changed_utc"), Record = d.O("record"), ChoiceId = d.S("chooser_choice") };
            foreach (var p in (d.A("payload") ?? new List<object>()).OfType<Dictionary<string, object>>()) if (p.S("path") != null) c.Payload[p.S("path")] = p.S("sha256");
            var b = d.O("pre_install_backup"); if (b != null) { c.BackupPath = b.S("path"); c.BackupSha256 = b.S("sha256"); c.BackupCompletedUtc = b.S("completed_utc"); }
            var sb = d.O("pre_install_storage_backup"); if (sb != null) { c.StorageBackupPath = sb.S("path"); c.StorageBackupSha256 = sb.S("sha256"); c.StorageBackupMade = sb.S("made"); c.StorageName = sb.S("storage"); c.RecoverySetRecord = sb.S("recovery_set"); }
            return c;
        }
        /// <summary>the record it was installed from (kept after delisting)</summary>
        public CommunityRecord ParsedRecord() { try { return Record == null ? null : CommunityCatalog.ParseRecord(Record); } catch (CommunityCatalogException) { return null; } }
    }

    /// <summary>the PC's ledger of the community mods Workbench installed on one console: a file in the records folder, written atomically</summary>
    public static class CommunityLedger
    {
        public const string Waiting = "waiting-install", Installed = "installed", Removing = "waiting-removal", Incomplete = "incomplete";
        static string Safe(string tag) => Regex.Replace(tag ?? "unknown", "[^A-Za-z0-9-]", "-");
        public static string FileOf(Settings s, string consoleTag) => Path.Combine(s.RecordsFolder, "community-ledger-" + Safe(consoleTag) + ".json");
        public static List<CommunityInstalled> Load(Settings s, string consoleTag)
        {
            var f = FileOf(s, consoleTag); if (!File.Exists(f)) return new List<CommunityInstalled>();
            var d = Record.Load(f); if (d == null || d.S("schema") != "ccs-community-ledger/1") return new List<CommunityInstalled>();
            return (d.A("mods") ?? new List<object>()).OfType<Dictionary<string, object>>().Select(CommunityInstalled.From).Where(x => x.Id != null && x.Package != null).ToList();
        }
        /// <summary>every console's ledger in this records folder: console tag -> its mods (Installed and Updates without a console connected)</summary>
        public static SortedDictionary<string, List<CommunityInstalled>> All(Settings s)
        {
            var r = new SortedDictionary<string, List<CommunityInstalled>>(StringComparer.Ordinal);
            if (!Directory.Exists(s.RecordsFolder)) return r;
            foreach (var f in Directory.GetFiles(s.RecordsFolder, "community-ledger-*.json"))
            {
                var d = Record.Load(f); var tag = d?.S("console_tag"); if (tag == null || d.S("schema") != "ccs-community-ledger/1") continue;
                var mods = Load(s, tag); if (mods.Count > 0) r[tag] = mods;
            }
            return r;
        }
        public static void Save(Settings s, string consoleTag, IEnumerable<CommunityInstalled> mods)
        {
            Directory.CreateDirectory(s.RecordsFolder);
            Durable.WriteAtomic(FileOf(s, consoleTag), Json.Write(new JObj { { "schema", "ccs-community-ledger/1" }, { "console_tag", consoleTag }, { "updated_utc", Record.Now() }, { "mods", mods.Select(m => (object)m.ToJson()).ToList() } }));
        }
    }

    public static class CommunityResolver
    {
        /// <summary>the entries known for this console: the catalog's, and (for mods Workbench installed that were since delisted) the
        /// records the ledger kept</summary>
        public static Dictionary<string, CommunityRecord> Known(CommunityCatalog cat, IEnumerable<CommunityInstalled> ledger)
        {
            var k = new Dictionary<string, CommunityRecord>(StringComparer.Ordinal);
            foreach (var e in cat?.Entries ?? new List<CommunityRecord>()) k[e.Id] = e;
            foreach (var l in ledger ?? Enumerable.Empty<CommunityInstalled>()) if (!k.ContainsKey(l.Id)) { var r = l.ParsedRecord(); if (r != null) k[r.Id] = r; }
            return k;
        }

        /// <summary>which variant of a record hakchi has installed now (null: none)</summary>
        public static CommunityVariant InstalledVariant(CommunityRecord r, ICollection<string> packages) => r.Variants.FirstOrDefault(v => packages.Contains(v.Package));

        /// <summary>the variant to use: the first whose condition names an entry or package in the combination, else the default</summary>
        public static CommunityVariant VariantFor(CommunityRecord r, ICollection<string> ids, ICollection<string> packages) =>
            r.Variants.FirstOrDefault(v => !v.IsDefault && v.UseWhen.Any(w => ids.Contains(w) || packages.Contains(w))) ?? r.DefaultVariant;

        /// <summary>an approved newer pin for an installed mod: the catalog's current record lists the installed file's SHA-256 among the
        /// versions it updates</summary>
        public static bool UpdateAvailable(CommunityCatalog cat, CommunityInstalled m)
        {
            var r = cat?.Find(m.Id); if (r == null || m.Sha256 == null) return false;
            if (r.Variants.Any(v => v.Sha256 == m.Sha256)) return false;
            return r.UpdatesFrom.Any(u => u.sha256 == m.Sha256);
        }

        static string Names(IEnumerable<string> n) { var l = n.ToList(); return l.Count <= 1 ? string.Join("", l) : string.Join(", ", l.Take(l.Count - 1)) + " and " + l.Last(); }

        /// <summary>the change in one plan, or why it cannot be made (Refusal). packages: hakchi's packages on the console now.</summary>
        public static CommunityResolution Resolve(CommunityCatalog cat, IEnumerable<CommunityInstalled> ledger, ICollection<string> packages, CommunityChange ch)
        {
            var res = new CommunityResolution();
            CommunityResolution No(string why) { res.Refusal = why; return res; }
            var ledgerList = (ledger ?? Enumerable.Empty<CommunityInstalled>()).ToList();
            var known = Known(cat, ledgerList);
            var installed = known.Values.Where(r => InstalledVariant(r, packages) != null).ToDictionary(r => r.Id, r => r);
            string NameOf(string id) => known.TryGetValue(id, out var r) ? r.Name : id;
            var install = new List<string>(); var reasons = new Dictionary<string, string>();
            foreach (var id in ch.Install.Distinct())
            {
                var r = cat?.Find(id);
                if (r == null) return No(known.ContainsKey(id) ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.is_no_longer_listed_so_it", "name_of", NameOf(id)) : global::CcsBackup.L10n.Msg.T("workbench.community_engine.there_is_no_listed_mod", "mod", id));
                if (installed.ContainsKey(id)) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.is_already_installed_on_this_console", "name", r.Name));
                install.Add(id);
            }
            foreach (var id in ch.Remove.Distinct()) if (!installed.ContainsKey(id)) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.is_not_installed_on_this_console", "contains_key", known.ContainsKey(id) ? NameOf(id) : id));
            foreach (var id in ch.Update.Distinct())
            {
                if (!installed.ContainsKey(id)) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.is_not_installed_on_this_console_so_it", "name_of", NameOf(id)));
                var m = ledgerList.FirstOrDefault(x => x.Id == id);
                if (m == null || !UpdateAvailable(cat, m)) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.no_approved_update_of_is_available", "name_of", NameOf(id)));
            }
            foreach (var id in ch.RestoreSettings.Distinct()) if (!installed.ContainsKey(id)) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.is_not_installed_now_its_kept", "name_of", NameOf(id)));
            if (install.Intersect(ch.Remove).Any() || ch.Update.Intersect(ch.Remove).Any()) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.mod_cannot_be_installed_or_updated"));
            // dependencies: selected with their reason (only listed entries can be added)
            var removing = new HashSet<string>(ch.Remove);
            for (int i = 0; i < install.Count + ch.Update.Count; i++)
            {
                var id = i < install.Count ? install[i] : ch.Update[i - install.Count];
                var r = cat.Find(id);
                foreach (var d in r.Depends)
                {
                    if (removing.Contains(d)) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.needs_keep_or_do_not_add", "name", r.Name, "name_of", NameOf(d)));
                    if (installed.ContainsKey(d) || install.Contains(d)) continue;
                    var dr = cat.Find(d);
                    if (dr == null) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.needs_which_workbench_cannot_install_so", "contains_key", (known.ContainsKey(d) ? "yes" : "no"), "name", r.Name, "name_of", NameOf(d)));
                    install.Add(d); reasons[d] = global::CcsBackup.L10n.Msg.T("workbench.community_engine.needs_so_has_been_selected_too", "name", r.Name, "name_2", dr.Name);
                    res.Feedback.Add(reasons[d]);
                }
            }
            // a base never goes while something staying needs it
            foreach (var id in ch.Remove)
            {
                var needs = installed.Values.Concat(install.Select(x => cat.Find(x))).Where(r => !removing.Contains(r.Id) && r.Depends.Contains(id)).Select(r => r.Name).Distinct().ToList();
                if (needs.Count > 0) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.need_remove_too_or_keep", "names", Names(needs), "name_of", NameOf(id), "count", needs.Count));
            }
            // the combination afterwards: conflicts refused with the record's own words
            var after = installed.Keys.Where(k => !removing.Contains(k)).Concat(install).Distinct().ToList();
            foreach (var a in after) foreach (var b in after)
                {
                    if (string.CompareOrdinal(a, b) >= 0) continue;
                    var ra = known[a]; var rb = known[b];
                    var c = ra.Conflicts.FirstOrDefault(x => x.id == b); if (c.id == null) c = rb.Conflicts.FirstOrDefault(x => x.id == a);
                    if (c.id != null) return No(c.text + " (" + ra.Name + ", " + rb.Name + ")");
                }
            var afterPackages = new HashSet<string>(packages.Where(p => !ch.Remove.Any(id => known[id].Packages.Contains(p))), StringComparer.Ordinal);
            // each item, with the variant for the combination afterwards
            foreach (var id in install)
            {
                var r = cat.Find(id); var v = VariantFor(r, after, afterPackages);
                res.Items.Add(new CommunityItem { Record = r, Variant = v, Op = "install", Reason = reasons.TryGetValue(id, out var why) ? why : null });
                if (!v.IsDefault) res.Feedback.Add(r.Name + ": " + v.Reason);
            }
            foreach (var id in ch.Update.Distinct())
            {
                var r = cat.Find(id); var v = VariantFor(r, after, afterPackages); var old = InstalledVariant(installed[id], packages);
                res.Items.Add(new CommunityItem { Record = r, Variant = v, Op = "update", OldPackage = old.Package, KeepSettings = r.Settings.Count > 0 });
            }
            // an installed mod whose variant the new combination changes (Options Menu's compat version beside a RetroArch that replaces a library)
            foreach (var id in installed.Keys.Where(k => !removing.Contains(k) && !ch.Update.Contains(k)))
            {
                var r = installed[id]; var now = InstalledVariant(r, packages); var want = VariantFor(r, after, afterPackages);
                if (now.Package == want.Package) continue;
                if (cat?.Find(id) == null) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.would_need_its_version_for_this", "name", r.Name, "variant", want.Variant));
                res.Items.Add(new CommunityItem { Record = r, Variant = want, Op = "switch", OldPackage = now.Package, KeepSettings = r.Settings.Count > 0, Reason = global::CcsBackup.L10n.Msg.T("workbench.community_engine.changes_to_its_version", "default", (want.IsDefault ? "yes" : "no"), "name", r.Name, "variant", want.Variant, "variant_2", (want.IsDefault) ? (object)(now.Variant) : null, "reason", !(want.IsDefault) ? (object)(want.Reason) : null) });
                res.Feedback.Add(res.Items.Last().Reason);
            }
            foreach (var id in ch.Remove)
            {
                var r = installed[id];
                res.Items.Add(new CommunityItem { Record = r, Variant = InstalledVariant(r, packages), Op = "remove", OldPackage = InstalledVariant(r, packages).Package, KeepSettings = !ch.RemoveSettings && r.Settings.Count > 0 });
            }
            foreach (var id in ch.RestoreSettings.Distinct()) res.Items.Add(new CommunityItem { Record = installed[id], Variant = InstalledVariant(installed[id], packages), Op = "restore-settings" });
            // where each placed package waits: hakchi installs transfer/ (sorted) before transfer/hmod/; a package whose dependency arrives in
            // this change waits in hmod/; a chain deeper than that needs two starts
            foreach (var it in res.Items.Where(i => i.Places))
            {
                var deps = it.Record.Depends.Where(d => res.Items.Any(o => o.Places && o.Record.Id == d)).ToList();
                if (deps.Count == 0) continue;
                if (deps.Any(d => res.Items.First(o => o.Places && o.Record.Id == d).Record.Depends.Any(dd => res.Items.Any(o => o.Places && o.Record.Id == dd))))
                    return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.needs_a_mod_that_itself_needs", "name", it.Record.Name, "names", Names(deps.Select(NameOf))));
                it.Tier = 1;
            }
            // hakchi's removal list: dependents before what they need
            var un = res.Items.Where(i => i.Unlists).ToList();
            foreach (var it in un.OrderByDescending(i => un.Count(o => o.Record.Depends.Contains(i.Record.Id)) == 0 ? 1 : 0).ThenBy(i => i.Record.Id, StringComparer.Ordinal))
                if (!res.Unlist.Contains(it.OldPackage)) res.Unlist.Add(it.OldPackage);
            if (res.Unlist.Count > 8) return No(global::CcsBackup.L10n.Msg.T("workbench.community_engine.at_most_eight_mods_can_be"));
            // what the author's own install removes by itself (listed before confirmation)
            foreach (var it in res.Items.Where(i => i.Places))
            {
                var gone = it.Record.RemovesOnInstall.Where(x => packages.Contains(x.package)).Select(x => x.name).ToList();
                var all = it.Record.RemovesOnInstall.Select(x => x.name).ToList();
                if (all.Count > 0) res.UpstreamRemovals.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.installing_removes_if_they_are_installed", "form", (all.Count == 1 ? "yes" : "no") + "_" + (gone.Count > 0 ? "yes" : "no"), "name", it.Record.Name, "names", Names(all), "names_2", (gone.Count > 0) ? (object)(Names(gone)) : null));
            }
            foreach (var it in res.Items.Where(i => i.Op != "restore-settings" && i.Record.WritesExternal)) res.External.AddRange(it.Record.ExternalLocations.Where(x => !res.External.Contains(x)));
            return res;
        }
    }

    public sealed class CommunityPlan
    {
        public string Hwid, ConsoleTag, Session, Digest, Nonce, Text, CatalogSha; public int CatalogGeneration; public DateTime ExpiresUtc;
        public CommunityChange Change; public CommunityResolution Resolution;
        public List<AdmittedPackage> Packages = new List<AdmittedPackage>();
        public MethodState Before; public Dictionary<string, CommunityPackageState> BeforeMods; public string BeforeModsDigest;
        public BoundArchive ProtectiveArchive;
        /// <summary>a mod that writes a USB drive or SD card: the USB and SD backup of that storage, bound</summary>
        public CommunityStorageBinding Storage;
        public string ProtectivePath => ProtectiveArchive?.Path;
        public string UnlistSha;
        /// <summary>Classic Cart Studio's add-ons this change places because a community menu needs the startup chooser (ccs-nucleus,
        /// ccs-nucleus-chooser), CCS Nucleus's start setting it writes ("DEFAULT always HOME SELECTION TIMEOUT") or null, and the menus' choices
        /// added (or changed) and removed in CCS Nucleus's list</summary>
        public List<string> Addons = new List<string>(); public string StartLine;
        /// <summary>CCS Nucleus or its chooser installed in an earlier version, which this build's packages are placed over (an earlier CCS Nucleus
        /// cannot read a community menu's choice)</summary>
        public List<string> Updated = new List<string>();
        public List<CommunityMenuChoice> MenusAdded = new List<CommunityMenuChoice>(), MenusDropped = new List<CommunityMenuChoice>();
        /// <summary>the heading and words of the review's notice when the change turns on the startup chooser (null otherwise)</summary>
        public string ChooserTitle, ChooserText;
        /// <summary>the steps in order: "method:PKG", "nstart", "ckeep:PKG", "cforget:PKG", "nmdrop:ID", "cunlist", "nmadd:ID", "cput:PKG", "crestore:PKG"</summary>
        public List<string> Steps = new List<string>(), Notes = new List<string>();
        public AdmittedPackage PackageFor(string pkg) => Packages.FirstOrDefault(p => p.Variant.Package == pkg);
        /// <summary>the item a step's package names: the package it places, or else the one it removes or replaces</summary>
        public CommunityItem ItemFor(string pkg) => Resolution.Items.FirstOrDefault(i => i.Variant?.Package == pkg) ?? Resolution.Items.FirstOrDefault(i => i.OldPackage == pkg);
        public CommunityMenuChoice MenuFor(string id) => MenusAdded.FirstOrDefault(m => m.Id == id) ?? MenusDropped.FirstOrDefault(m => m.Id == id);
        public JObj ToJson() => new JObj
        {
            { "operation", "community" }, { "console_tag", ConsoleTag }, { "text", Text }, { "change", Change?.ToJson() }, { "items", Resolution.Items.Select(i => (object)i.ToJson()).ToList() },
            { "feedback", Resolution.Feedback.Cast<object>().ToList() }, { "upstream_removals", Resolution.UpstreamRemovals.Cast<object>().ToList() }, { "steps", Steps }, { "notes", Notes },
            { "packages", Packages.Select(p => (object)p.ToJson()).ToList() }, { "removal_list", Resolution.Unlist.Count == 0 ? null : new JObj { { "names", string.Join(" ", Resolution.Unlist) }, { "sha256", UnlistSha } } },
            { "addons", Addons.Select(a => (object)new JObj { { "name", a }, { "label", Methods.Label(a) }, { "sha256", Methods.Sha256(a) } }).ToList() }, { "start", StartLine },
            { "updates", Updated.Select(a => (object)new JObj { { "name", a }, { "label", Methods.Label(a) }, { "sha256", Methods.Sha256(a) } }).ToList() },
            { "chooser", ChooserTitle == null ? null : new JObj { { "title", ChooserTitle }, { "text", ChooserText } } },
            { "menus_added", MenusAdded.Select(m => (object)m.ToJson()).ToList() }, { "menus_removed", MenusDropped.Select(m => (object)m.ToJson()).ToList() },
            { "storage", Storage?.ToJson() }, { "storage_confirm", Storage == null ? null : CommunityStorage.ConfirmText },
            { "catalog", new JObj { { "generation", CatalogGeneration }, { "sha256", CatalogSha } } }, { "console_state", Before?.ToJson() },
            { "mods_state", BeforeMods?.Values.Select(m => (object)m.Line).ToList() }, { "protective_backup", ProtectivePath }, { "evidence", new List<object> { ProtectiveArchive?.ToJson(), Storage?.ToJson() } },
            { "digest", Digest }, { "nonce", Nonce }, { "expires_utc", ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) },
        };
    }

    public sealed class CommunityOutcome { public string State, Problem, RecordFile, RecoverySetRecord; public List<string> Done = new List<string>(); public CommunityPlan Plan; public bool Ok => State == "scheduled"; }

    /// <summary>what Workbench read from a console about its community mods (nothing written): the reconciled ledger and the catalog's
    /// entries with each one's state</summary>
    public sealed class CommunityReading
    {
        public string Refusal, ConsoleTag, Family, Region; public MethodState State; public List<CommunityInstalled> Ledger = new List<CommunityInstalled>();
        public Dictionary<string, CommunityPackageState> Mods = new Dictionary<string, CommunityPackageState>(StringComparer.Ordinal);
        public JObj ToJson(CommunityCatalog cat) => new JObj
        {
            { "event", "community-state" }, { "console_tag", ConsoleTag }, { "family", Family }, { "region", Region }, { "refusal", Refusal },
            { "packages", State?.Packages.Cast<object>().ToList() }, { "ledger", Ledger.Select(m => (object)m.ToJson().Set("update_available", CommunityResolver.UpdateAvailable(cat, m)).Set("listed", cat?.Find(m.Id) != null)).ToList() },
            { "mods", Mods.Values.Select(m => (object)new JObj { { "package", m.Package }, { "listed", m.Listed }, { "kept", m.KeptCount } }).ToList() },
        };
    }

    public static class CommunityEngine
    {
        public static readonly string[] Steps = { "ckeep", "cforget", "cunlist", "cput", "crestore", "method", "nstart", "nmadd", "nmdrop" };
        public static string PrivilegeNote => global::CcsBackup.L10n.Msg.T("workbench.community_engine.mod_s_own_scripts_run_on");

        /// <summary>the console's family as the records name it (from its board)</summary>
        public static string FamilyOf(ConsoleIdentity id)
        {
            var b = (id?.Board ?? "").ToLowerInvariant();
            return b == "dp-nes" ? "nes-classic" : b == "dp-shvc" ? "snes-classic" : b == "dp-hvc" ? "famicom-mini" : b == "dp-shvcj" || b == "dp-sfc" ? "super-famicom-mini" : "unknown";
        }
        static bool RegionFits(CommunityRecord r, ConsoleIdentity id) => r.Regions.Count == 0 || (id?.Region ?? "").Split('_').Any(x => r.Regions.Contains(x));

        public static string StepLabel(string s, CommunityPlan p = null)
        {
            var i = s.IndexOf(':'); var k = i < 0 ? s : s.Substring(0, i); var pkg = i < 0 ? null : s.Substring(i + 1);
            if (k == "method" || k == "nstart") return MethodEngine.StepLabel(s);
            if (k == "nmadd" || k == "nmdrop")
            {
                var m = p?.MenuFor(pkg); var mn = m?.Name ?? pkg;
                return k == "nmadd" ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.added_to_ccs_nucleus_s_startup", "value", mn) : global::CcsBackup.L10n.Msg.T("workbench.community_engine.s_choice_removed_from_ccs_nucleus", "value", mn);
            }
            var name = pkg == null || p == null ? pkg : p.ItemFor(pkg)?.Record.Name ?? pkg;
            switch (k)
            {
                case "ckeep": return global::CcsBackup.L10n.Msg.T("workbench.community_engine.s_settings_and_favorites_copied_to", "name", name);
                case "cforget": return global::CcsBackup.L10n.Msg.T("workbench.community_engine.settings_workbench_kept_earlier_for_removed", "name", name);
                case "cunlist": return global::CcsBackup.L10n.Msg.T("workbench.community_engine.removal_list_placed_for_hakchi", "form", (p == null ? "yes" : "no"), "list", !(p == null) ? (object)(string.Join(", ", p.Resolution.Unlist.Select(x => p.ItemFor(x)?.Record.Name ?? x))) : null);
                case "cput": return global::CcsBackup.L10n.Msg.T("workbench.community_engine.s_package_placed_for_hakchi_to", "name", name);
                case "crestore": return global::CcsBackup.L10n.Msg.T("workbench.community_engine.s_kept_settings_and_favorites_put", "name", name);
            }
            return s;
        }

        static string ListSha(IEnumerable<string> names) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.ASCII.GetBytes(string.Join(" ", names) + "\n"))); }
        static string ModsDigest(Dictionary<string, CommunityPackageState> m) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", (m ?? new Dictionary<string, CommunityPackageState>()).Values.OrderBy(x => x.Package, StringComparer.Ordinal).Select(x => x.Line))))); }

        /// <summary>the packages a reading or plan asks the console about: every known record's</summary>
        static List<string> AskAbout(Dictionary<string, CommunityRecord> known) => known.Values.SelectMany(r => r.Packages).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).Take(32).ToList();

        /// <summary>Phase 1 only (no write, no backup): the console's mods, with the PC's ledger reconciled against what the console reads
        /// back (saved). Every Community Mods session starts with it.</summary>
        public static CommunityReading Read(RecoveryConsole con, EngineContext ctx, CommunityCatalog cat)
        {
            var rd = new CommunityReading();
            if (con.Profile != SessionProfile.Prepare) { rd.Refusal = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_preparation"); return rd; }
            ConsoleIdentity id;
            try { id = con.Identify(); Support.CheckForBackup(id, ctx.RecoveryImageId, "community"); }
            catch (ConsoleRefusedException ex) { rd.Refusal = ex.Message; return rd; }
            var dw = ConsoleData.Refusal(id); if (dw != null) { rd.Refusal = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", dw); return rd; }
            rd.ConsoleTag = id.ShortTag; rd.Family = FamilyOf(id); rd.Region = id.Region;
            var st = con.PrepState(); rd.State = st;
            if (!st.Ok) { rd.Refusal = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_s_hakchi_packages_could_not", "problem", st.Problem); return rd; }
            if (st.Hakchi != Preparation.PinnedHakchiVersion) { rd.Refusal = HakchiRequirement.Refusal(HakchiRequirement.Detected(st.Hakchi)); return rd; }
            rd.Ledger = CommunityLedger.Load(ctx.Settings, id.ShortTag);
            var known = CommunityResolver.Known(cat, rd.Ledger);
            var mods = con.CommunityState(AskAbout(known));
            if (mods == null) { rd.Refusal = global::CcsBackup.L10n.Msg.T("workbench.community_engine.console_s_community_mods_could_not"); return rd; }
            rd.Mods = mods;
            Reconcile(con, st, mods, rd.Ledger);
            CommunityLedger.Save(ctx.Settings, id.ShortTag, rd.Ledger);
            return rd;
        }

        /// <summary>what each ledger entry really is now: still waiting for the next start, installed (its files read back and compared with
        /// the approved package's), removed, or not as planned (the next start did not install or remove it)</summary>
        internal static void Reconcile(RecoveryConsole con, MethodState st, Dictionary<string, CommunityPackageState> mods, List<CommunityInstalled> ledger)
        {
            foreach (var m in ledger.ToList())
            {
                bool listed = st.Installed(m.Package);
                bool waits = st.Waiting.Keys.Any(w => w == m.Package + ".hmod" || w == "hmod/" + m.Package + ".hmod");
                bool unlisted = st.Waiting.ContainsKey("uninstall");
                if (m.State == CommunityLedger.Waiting || m.State == CommunityLedger.Installed || m.State == CommunityLedger.Incomplete && listed)
                {
                    if (waits) { m.State = CommunityLedger.Waiting; m.Check = global::CcsBackup.L10n.Msg.T("workbench.community_engine.waits_for_the_console_s_next"); continue; }
                    if (!listed) { m.State = CommunityLedger.Incomplete; m.Check = global::CcsBackup.L10n.Msg.T("workbench.community_engine.console_started_but_hakchi_does_not", "name", m.Name); continue; }
                    var files = con.CommunityVerify(m.Package);
                    if (files == null) { m.State = CommunityLedger.Incomplete; m.Check = global::CcsBackup.L10n.Msg.T("workbench.community_engine.hakchi_lists_but_its_files_could", "name", m.Name); continue; }
                    var have = files.Where(f => f.path != "uninstall").ToDictionary(f => f.path, f => f.state, StringComparer.Ordinal);
                    int same = m.Payload.Count(p => have.TryGetValue(p.Key, out var s) && s == p.Value), missing = m.Payload.Count(p => !have.TryGetValue(p.Key, out var s) || s == "absent");
                    int changed = m.Payload.Count - same - missing;
                    m.State = missing == 0 ? CommunityLedger.Installed : CommunityLedger.Incomplete;
                    m.Check = global::CcsBackup.L10n.Msg.T("workbench.community_engine.installed_only_in_part_of_files", "form", (missing == 0 ? "yes" : "no") + "_" + (changed > 0 ? "yes" : "no") + "_" + (missing > 0 ? "yes" : "no"), "same", same, "payload_count", m.Payload.Count, "changed", (changed > 0) ? (object)(changed) : null, "missing", (missing > 0) ? (object)(missing) : null);
                }
                else if (m.State == CommunityLedger.Removing)
                {
                    if (!listed) { ledger.Remove(m); continue; }
                    if (unlisted) { m.Check = global::CcsBackup.L10n.Msg.T("workbench.community_engine.waits_for_the_console_s_next_normal_start"); continue; }
                    m.State = CommunityLedger.Incomplete; m.Check = global::CcsBackup.L10n.Msg.T("workbench.community_engine.console_started_but_hakchi_still_lists", "name", m.Name);
                }
            }
        }

        /// <summary>Phases 1 to 3 (nothing written to the console; the protective backup made on the PC)</summary>
        public static (CommunityPlan plan, CommunityOutcome refused) Prepare(RecoveryConsole con, EngineContext ctx, CommunityCatalog cat, CommunityChange change)
        {
            var o = new CommunityOutcome();
            CommunityOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (con.Profile != SessionProfile.Prepare) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_preparation")));
            if (change == null || change.Empty) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.choose_the_mods_to_install_update")));
            if (cat == null) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.community_catalog_cannot_be_read_so")));
            var rd = Read(con, ctx, cat);
            if (rd.Refusal != null) return (null, Refuse(rd.Refusal));
            var st = rd.State;
            var res = CommunityResolver.Resolve(cat, rd.Ledger, st.Packages, change);
            if (!res.Ok) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.nothing_was_changed", "ends_with", (res.Refusal.EndsWith(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3")) ? "yes" : "no"), "refusal", res.Refusal)));
            var id = con.Identify();
            var p = new CommunityPlan { Hwid = id.Hwid, ConsoleTag = id.ShortTag, Session = con.SessionId, Change = change, Resolution = res, Before = st, BeforeMods = rd.Mods, BeforeModsDigest = ModsDigest(rd.Mods), CatalogSha = cat.Sha256, CatalogGeneration = cat.Generation };
            // each placed package: for this console, and exactly the approved file
            long need = 0;
            foreach (var it in res.Items.Where(i => i.Places))
            {
                var r = it.Record;
                if (!r.Consoles.Contains(rd.Family)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.is_not_for_this_console_s", "name", r.Name)));
                if (!RegionFits(r, id)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.is_not_for_this_console_s_region_nothing", "name", r.Name, "region", id.Region)));
                change.Files.TryGetValue(r.Id, out var file);
                var (pkg, why) = CommunityAdmission.Admit(r, it.Variant, file);
                if (pkg == null) return (null, Refuse(file == null ? r.Name + " " + r.Version + ": " + CommunityAdmission.NoFileText : why));
                if (r.ChooserMenu && !pkg.Inventory.Payload.Any(m => m.Type == "file" && m.Path == r.LaunchProgram)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.approved_file_does_not_hold_the", "name", r.Name, "launch_program", r.LaunchProgram)));
                p.Packages.Add(pkg); need += it.Variant.Bytes + pkg.Inventory.UnpackedBytes;
            }
            if (p.Packages.Count > 0)
            {
                if (st.Free < 0) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_s_free_space_could_not")));
                var room = StorageSpec.Account(new Dictionary<string, object>
                {
                    ["profile"] = id.Model?.Id ?? StorageSpec.NesModel, ["storage"] = new Dictionary<string, object> { ["source"] = "measured", ["available_bytes"] = st.Free },
                    ["items"] = new object[] { new Dictionary<string, object> { ["category"] = "mods", ["label"] = global::CcsBackup.L10n.Msg.T("workbench.community_engine.mods_packages_and_their_unpacked_files"), ["estimated"] = true, ["files"] = new object[] { new Dictionary<string, object> { ["bytes"] = need } } } },
                });
                if (!(bool)room["write_ok"]) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_2", "why", Capacity.Why(room, out _, out _))));
            }
            // kept settings: never overwritten, never silently discarded (ckeep itself answers "ok already" for the same copy, as when an
            // interrupted change is finished, and refuses a different earlier copy before anything else is written)
            foreach (var it in res.Items)
            {
                rd.Mods.TryGetValue(it.OldPackage ?? it.Variant.Package, out var ms);
                if (it.Op == "restore-settings" && (ms == null || !ms.Kept)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.no_settings_kept_for_are_on", "name", it.Record.Name)));
                if (it.KeepSettings && ms != null && ms.Kept) p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.settings_workbench_kept_earlier_for_are", "name", it.Record.Name));
            }
            // a community menu the startup chooser starts is a choice there: its choice added (or changed to the new package or program)
            // with its package; a removed menu's choice taken out. The chooser itself comes in the same change when it is not on the console
            var menusIn = res.Items.Where(i => i.Places && i.Record.ChooserMenu).ToList();
            foreach (var it in menusIn)
            {
                var mc = CommunityMenus.For(it.Record, it.Variant);
                if (st.Options.TryGetValue(mc.Id, out var have) && have.kind != "community") return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.another_choice_in_ccs_nucleus_already", "id", mc.Id, "name", it.Record.Name)));
                bool same = have.kind == "community" && st.Menus.TryGetValue(mc.Id, out var m0) && m0.package == mc.Package && m0.program == mc.Program && m0.label64 == mc.Label64;
                if (!same) p.MenusAdded.Add(mc);
            }
            foreach (var it in res.Items.Where(i => i.Op == "remove" && i.Record.IsMenu))
            {
                var cid = CommunityMenus.ChoiceId(it.Record.Id);
                if (st.Menus.TryGetValue(cid, out var m1)) p.MenusDropped.Add(new CommunityMenuChoice { Id = cid, RecordId = it.Record.Id, Name = it.Record.Name, Package = m1.package, Program = m1.program, Label = CommunityMenus.Label64Text(m1.label64) });
            }
            if (menusIn.Count > 0)
            {
                bool nucleus = st.Installed(Methods.Nucleus), chooser = st.Installed(Methods.Chooser);
                if (st.Registry == "invalid" || st.Start == "invalid") return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.ccs_nucleus_s_list_of_choices")));
                if (nucleus && st.NucleusProgram == null || chooser && st.AddonVersion(Methods.Chooser) == null) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.workbench_cannot_tell_which_version_of")));
                if (!nucleus) p.Addons.Add(Methods.Nucleus); else if (st.NucleusProgram == "earlier") p.Updated.Add(Methods.Nucleus);
                if (!chooser) p.Addons.Add(Methods.Chooser); else if (st.AddonVersion(Methods.Chooser) == "earlier") p.Updated.Add(Methods.Chooser);
                foreach (var a in p.Addons.Concat(p.Updated)) if (!Hex.IsHex(Methods.Sha256(a), 64)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.this_build_does_not_carry_s", "label", Methods.Label(a))));
                var names = string.Join(" and ", menusIn.Select(i => i.Record.Name));
                if (!chooser)
                {
                    // the chooser shown at start; what opens when nothing is chosen stays as it is (the console's own menu where CCS Nucleus arrives now)
                    var sp = st.StartParts;
                    if (sp == null && st.Start != "none") return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.ccs_nucleus_s_start_setting_cannot")));
                    var line = sp == null ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.native_always_off_default", "installed", (st.Installed(Methods.Mod) ? "yes" : "no"), "countdown", AddonChoice.Countdown.ToString(CultureInfo.InvariantCulture)) : sp[0] + " always " + sp[2] + " " + sp[3] + " " + sp[4];
                    if (st.Start != line) p.StartLine = line;
                    var after = line.Split(' ');
                    // what opens first and the countdown stay exactly as the console has them (also a setting its own screen made)
                    var dflt = after[0] == "ccs-home" ? "CCS HOME" : after[0] == "native" ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.original_menu") : st.OptionName(after[0]) ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.menu_set_on_the_console");
                    var secs = AddonChoice.SecondsText(int.Parse(after[4], CultureInfo.InvariantCulture));
                    p.ChooserTitle = global::CcsBackup.L10n.Msg.T("workbench.community_engine.this_addition_uses_the_startup_chooser");
                    p.ChooserText = global::CcsBackup.L10n.Msg.T("workbench.community_engine.adding_will_turn_on_ccs_nucleus", "names", names);
                    p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.added_in_this_change_so_that", "names", names, "list", string.Join(" and ", p.Addons.Select(Methods.Label)), "count", p.Addons.Count));
                    p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.at_power_on_the_startup_chooser", "form", (after[4] == "0" ? "yes" + "_" + (after[3] == "last" ? "yes" : "no") : "no" + "_" + (after[3] == "last" ? "yes" : "no")), "secs", !(after[4] == "0") && !(after[3] == "last") || !(after[4] == "0") && (after[3] == "last") ? (object)(secs) : null, "dflt", !(after[4] == "0") && !(after[3] == "last") ? (object)(dflt) : null));
                }
                else if (st.StartParts != null && st.StartParts[1] == "never")
                    p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.startup_chooser_is_set_not_to", "names", names, "count", menusIn.Count));
                if (p.Updated.Count > 0)
                    p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.on_this_console_are_an_earlier", "list", string.Join(" and ", p.Updated.Select(Methods.Label)), "update_text", MethodEngine.UpdateText(p.Updated), "count", p.Updated.Count));
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.become_choices_in_the_startup_chooser", "names", names, "list", string.Join(" ", menusIn.Select(i => i.Record.Name + ": " + i.Record.LaunchReturn)), "count", menusIn.Count));
            }
            if (p.MenusDropped.Count > 0)
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.removing_also_removes_their_choices_from", "list", string.Join(" and ", p.MenusDropped.Select(m => m.Name)), "count", p.MenusDropped.Count));
            // the steps: the add-ons the chooser needs and its start, keep, forget, the removed menus' choices, one removal list, the added
            // menus' choices, place (dependencies first), put back
            foreach (var a in Methods.Packages.Where(x => p.Addons.Contains(x) || p.Updated.Contains(x))) p.Steps.Add("method:" + a);
            if (p.StartLine != null) p.Steps.Add("nstart");
            foreach (var it in res.Items.Where(i => i.KeepSettings)) p.Steps.Add("ckeep:" + (it.OldPackage ?? it.Variant.Package));
            if (change.RemoveSettings) foreach (var it in res.Items.Where(i => i.Op == "remove")) if (rd.Mods.TryGetValue(it.OldPackage, out var ms) && ms.Kept) p.Steps.Add("cforget:" + it.OldPackage);
            foreach (var m in p.MenusDropped) p.Steps.Add("nmdrop:" + m.Id);
            if (res.Unlist.Count > 0) { p.UnlistSha = ListSha(res.Unlist); p.Steps.Add("cunlist"); }
            foreach (var m in p.MenusAdded) p.Steps.Add("nmadd:" + m.Id);
            foreach (var it in res.Placed) p.Steps.Add("cput:" + it.Variant.Package);
            foreach (var it in res.Items.Where(i => i.Op == "restore-settings")) p.Steps.Add("crestore:" + it.Variant.Package);
            // what already waits for the next start may be only this plan's own files (an interrupted earlier run is finished, never written twice)
            var wp = MethodEngine.WaitingProblem(st, Mine(p));
            if (wp != null) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.changing_the_community_mods_is_refused", "value", wp)));
            p.Text = string.Join(" ", new[] {
                p.Addons.Count > 0 ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.add_so_the_startup_chooser_can", "list", string.Join(" and ", p.Addons.Select(Methods.Label)), "list_2", string.Join(" and ", menusIn.Select(i => i.Record.Name))) : null,
                p.Updated.Count > 0 ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.update_to_this_version_so_the", "list", string.Join(" and ", p.Updated.Select(Methods.Label)), "list_2", string.Join(" and ", menusIn.Select(i => i.Record.Name))) : null,
                res.Items.Any(i => i.Op == "install") ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.install", "list", string.Join(", ", res.Items.Where(i => i.Op == "install").Select(i => i.Record.Name + " " + i.Record.Version))) : null,
                res.Items.Any(i => i.Op == "update") ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.update", "list", string.Join(", ", res.Items.Where(i => i.Op == "update").Select(i => i.Record.Name + " to " + i.Record.Version))) : null,
                res.Items.Any(i => i.Op == "switch") ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.change", "list", string.Join(", ", res.Items.Where(i => i.Op == "switch").Select(i => global::CcsBackup.L10n.Msg.T("workbench.community_engine.to_its_version", "name", i.Record.Name, "variant", i.Variant.Variant)))) : null,
                res.Items.Any(i => i.Op == "remove") ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.remove_their_settings_and_favorites_are", "remove_settings", (change.RemoveSettings ? "yes" : "no"), "list", string.Join(", ", res.Items.Where(i => i.Op == "remove").Select(i => i.Record.Name))) : null,
                res.Items.Any(i => i.Op == "restore-settings") ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.put_back_the_kept_settings_and", "list", string.Join(", ", res.Items.Where(i => i.Op == "restore-settings").Select(i => i.Record.Name))) : null,
                res.Items.Any(i => i.Places || i.Unlists) || p.Addons.Count + p.Updated.Count > 0 ? global::CcsBackup.L10n.Msg.T("workbench.community_engine.hakchi_applies_this_at_the_console") : null }.Where(x => x != null));
            // phase 2: a mod that writes a USB drive or SD card: the USB and SD backup of that storage the person chose, checked and bound;
            // then the console backed up in this session
            if (res.External.Count > 0)
            {
                ctx.Say("protect", global::CcsBackup.L10n.Msg.T("workbench.community_engine.checking_the_usb_and_sd_backup"));
                var (sb, why) = CommunityStorage.Bind(change.StorageBackup, res.External, ctx.Cancelled);
                if (sb == null) return (null, Refuse(why));
                p.Storage = sb;
            }
            ctx.Say("protect", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backing_up_the_console_as_it"));
            var prot = CaptureEngine.Run(con, ctx);
            if (!prot.Ok || prot.Verification == null || !prot.Verification.Ok) { o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_of_the_console_as_it", "problem", prot.Problem ?? prot.State); return (null, o); }
            if (!ConsoleIdentity.SameConsole(prot.Verification.Hwid, id.Hwid) || prot.Verification.Simulated != con.Simulated || !prot.Verification.RestoreReady) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_made_just_now_is_not")));
            p.ProtectiveArchive = BoundArchive.From(global::CcsBackup.L10n.Msg.T("workbench.community_engine.backup_made_just_now_before_changing"), prot.PrimaryPath, prot.Verification, con.SessionId);
            foreach (var s in res.Feedback) p.Notes.Add(s);
            foreach (var s in res.UpstreamRemovals) p.Notes.Add(s);
            foreach (var it in res.Items.Where(i => i.Places && i.Record.Alpha)) p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.is_an_alpha_release", "warnings", (it.Record.Warnings.Count > 0 ? "yes" : "no"), "name", it.Record.Name, "list", (it.Record.Warnings.Count > 0) ? (object)(string.Join(" ", it.Record.Warnings)) : null));
            foreach (var it in res.Items.Where(i => i.Op == "remove" && !i.KeepSettings && i.Record.Settings.Count > 0)) p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.s_settings_and_favorites_are_removed", "name", it.Record.Name));
            foreach (var it in res.Items.Where(i => i.KeepSettings)) p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.s_own_removal_deletes_its_settings", "name", it.Record.Name));
            if (p.Storage != null)
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.workbench_does_not_write_that_storage", "list", string.Join(" ", res.Items.Where(i => i.Op != "restore-settings" && i.Record.WritesExternal).Select(i => i.Record.Name + ": " + i.Record.ExternalText).Distinct())));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.only_files_on_the_console_s", "form", (p.Steps.Any(s => s.StartsWith("ckeep") || s.StartsWith("cforget") || s.StartsWith("crestore")) ? "yes" : "no") + "_" + (p.Steps.Any(s => s.StartsWith("crestore")) ? "yes" : "no") + "_" + (p.StartLine != null || p.MenusAdded.Count + p.MenusDropped.Count > 0 ? "yes" : "no")));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.games_saves_other_mods_system_images", "addons", (p.Addons.Count + p.Updated.Count > 0 ? "yes" : "no")));
            p.Notes.Add(PrivilegeNote);
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.community_engine.backup_just_made_and_the_package", "storage", (p.Storage != null ? "yes" : "no")));
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow;
            p.Digest = DigestOf(p);
            return (p, null);
        }

        /// <summary>what this plan puts in hakchi's transfer folder: transfer-folder name -> SHA-256</summary>
        static Dictionary<string, string> Mine(CommunityPlan p)
        {
            var mine = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var a in p.Addons.Concat(p.Updated)) mine[Methods.Waiting(a)] = Methods.Sha256(a);
            foreach (var it in p.Resolution.Placed) mine[(it.Tier == 1 ? "hmod/" : "") + it.Variant.Package + ".hmod"] = it.Variant.Sha256;
            if (p.UnlistSha != null) mine["uninstall"] = p.UnlistSha;
            return mine;
        }

        static string DigestOf(CommunityPlan p)
        {
            using (var h = SHA256.Create())
                return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes("ccs-community-plan/2\n" + ConsoleIdentity.NormalizeHwid(p.Hwid) + "\n" + p.Session + "\n" + Json.Write(p.Change.ToJson())
                    + string.Join(",", p.Resolution.Items.Select(i => i.Op + " " + i.Record.Id + " " + i.Variant?.Package + " " + i.Variant?.Sha256 + " " + i.OldPackage + " " + i.Tier + " " + i.KeepSettings)) + "\n"
                    + string.Join(",", p.Packages.Select(x => x.Variant.Package + " " + x.Variant.Sha256 + " " + x.File + " " + x.Inventory.PayloadDigest())) + "\n" + string.Join(" ", p.Resolution.Unlist) + " " + p.UnlistSha + "\n"
                    + string.Join(",", p.Addons.Select(a => a + " " + Methods.Sha256(a))) + "|" + string.Join(",", p.Updated.Select(a => a + " " + Methods.Sha256(a))) + "\n" + p.StartLine + "\n"
                    + string.Join(",", p.MenusAdded.Select(m => "+" + m.Id + " " + m.Package + " " + m.Program + " " + m.Label64)) + string.Join(",", p.MenusDropped.Select(m => "-" + m.Id + " " + m.Package)) + "\n"
                    + p.Before?.Digest() + "\n" + p.BeforeModsDigest + "\n" + p.CatalogSha + "\n" + p.ProtectiveArchive?.DigestLine() + "\n" + p.Storage?.DigestLine() + "\n" + string.Join(",", p.Steps) + "\n" + p.Nonce + "\n" + p.ExpiresUtc.Ticks)));
        }

        /// <summary>Phases 4 to 6: only with the plan's own digest and nonce, in its session, before it expires, once. Every check that can
        /// refuse runs before the confirmation is used up and before the first write.</summary>
        public static CommunityOutcome Execute(RecoveryConsole con, CommunityPlan plan, string digest, string nonce, EngineContext ctx) => Execute(con, plan, digest, nonce, ctx, false);

        /// <summary>storageConfirmed: the person confirmed that the USB and SD backup in the plan is of the storage the console uses (required
        /// when the plan has one: Workbench cannot check it through the console)</summary>
        public static CommunityOutcome Execute(RecoveryConsole con, CommunityPlan plan, string digest, string nonce, EngineContext ctx, bool storageConfirmed)
        {
            var o = new CommunityOutcome { Plan = plan };
            CommunityOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_does_not_match_the_reviewed"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_is_more_than_10_minutes"));
            if (con.SessionId != plan.Session || plan.ProtectiveArchive?.Session != plan.Session) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_was_connected_again_after_the"));
            if (plan.Storage != null && !storageConfirmed) return Refuse(CommunityStorage.NeedConfirm);
            var id = con.Identify();
            if (!ConsoleIdentity.SameConsole(id.Hwid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.different_console_is_connected_now_nothing"));
            using (var hold = Evidence.Hold.Open(new[] { plan.ProtectivePath, plan.Storage?.Path }.Concat(plan.Packages.Select(x => x.File)).ToArray()))
            {
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.file_the_change_relies_on_cannot", "problem", hold.Problem));
                ctx.Say("validate", global::CcsBackup.L10n.Msg.T("workbench.community_engine.checking_the_backup_and_the_package", "storage", (plan.Storage != null ? "yes" : "no")));
                var why = Evidence.Recheck(plan.ProtectiveArchive, plan.Hwid, con.Simulated, con.SessionId, ctx.Cancelled, out var cv);
                if (why != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_review_the_change", "why", why));
                StorageVerification sv = null;
                if (plan.Storage != null)
                {
                    var sw = CommunityStorage.Recheck(plan.Storage, ctx.Cancelled, out sv);
                    if (sw != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.nothing_was_changed_review_the_change", "value", sw));
                }
                foreach (var pk in plan.Packages) { var bad = CommunityAdmission.Recheck(pk); if (bad != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.nothing_was_changed_review_the_change_again", "name", pk.Record.Name, "bad", bad)); }
                var now = con.PrepState();
                if (!now.Ok || now.Digest() != plan.Before.Digest()) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.console_s_hakchi_packages_ccs_nucleus"));
                var mods = con.CommunityState(plan.BeforeMods.Keys);
                if (mods == null || ModsDigest(mods) != plan.BeforeModsDigest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.console_s_community_mods_changed_since"));
                // the console's backup and the USB and SD backup named together as this change's recovery set, before the first write
                RecoverySetResult set = null;
                if (plan.Storage != null)
                {
                    set = RecoverySet.Make(ctx.Settings, plan.ProtectivePath, cv, plan.Storage.Path, sv, global::CcsBackup.L10n.Msg.T("workbench.community_engine.before_changing_the_community_mods_on", "console_tag", plan.ConsoleTag, "list", string.Join(", ", plan.Resolution.Items.Where(i => i.Record.WritesExternal).Select(i => i.Record.Name).Distinct())));
                    if (!set.Ok) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.community_engine.recovery_set_of_the_two_backups", "problem", set.Problem));
                    o.RecoverySetRecord = set.RecordFile;
                }
                Record rec;
                try { rec = Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), "community", new JObj { { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", con.Simulated },
                    { "storage_confirmed", plan.Storage == null ? null : (object)CommunityStorage.ConfirmText }, { "recovery_set", set?.RecordFile }, { "recovery_set_text", set?.ConsistencyText } }); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.change_s_record_could_not_be", "records_folder", ctx.Settings.RecordsFolder, "error", ex.Message)); }
                plan.Nonce = null;   // used up only now
                o.RecordFile = rec.File; var phases = new List<object>();
                bool addons = plan.Addons.Count + plan.Updated.Count > 0 || plan.StartLine != null;
                var auth = new WriteAuthority(plan.Digest, plan.Hwid, plan.Steps.Select(s => s.Split(':')[0]).Distinct().ToArray(), () => con.Simulated || Gate.CommunityWrites && (!addons || Gate.MethodWrites), Gate.CommunityText);
                rec.State("writing"); con.Card("writing");
                var kept = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var s in plan.Steps)
                {
                    if (ctx.Cancelled()) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.community_engine.canceled_between_steps")); o.State = "stopped"; o.Problem = Failure(plan, global::CcsBackup.L10n.Msg.T("workbench.community_engine.canceled_steps_done", "done", Done(o, plan)), global::CcsBackup.L10n.Msg.T("workbench.community_engine.nothing_more_was_written_review_the")); return o; }
                    ctx.Say("community", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.do_not_unplug_the_console", "step_label", StepLabel(s, plan)));
                    phases.Add(new JObj { { "step", s }, { "state", "began" }, { "at", Record.Now() } }); rec.Set("phases", phases).Save();
                    var k = s.Split(':')[0]; var pkgName = s.Contains(":") ? s.Substring(s.IndexOf(':') + 1) : null;
                    WriteResult r; bool ok;
                    try
                    {
                        if (k == "cput")
                        {
                            var pk = plan.PackageFor(pkgName); var it = plan.ItemFor(pkgName);
                            using (var f = new FileStream(pk.File, FileMode.Open, FileAccess.Read, FileShare.Read))
                                r = con.CommunityStep("cput", auth, new[] { pkgName, it.Tier.ToString(CultureInfo.InvariantCulture), pk.Variant.Bytes.ToString(CultureInfo.InvariantCulture), pk.Variant.Sha256, Math.Max(1, pk.Inventory.UnpackedBytes).ToString(CultureInfo.InvariantCulture) }, f, pk.Variant.Bytes);
                            ok = r.Ok && Regex.IsMatch(r.Line ?? "", "^result cput ok( already)? " + pk.Variant.Sha256 + "$");
                        }
                        else if (k == "cunlist") { r = con.CommunityStep("cunlist", auth, plan.Resolution.Unlist.ToArray()); ok = r.Ok && Regex.IsMatch(r.Line ?? "", "^result cunlist ok( already)? " + plan.UnlistSha + "$"); }
                        else if (k == "ckeep")
                        {
                            var it = plan.ItemFor(pkgName);
                            r = con.CommunityStep("ckeep", auth, new[] { pkgName }.Concat(it.Record.Settings.Select(x => x.Path)).ToArray());
                            var m = Regex.Match(r.Line ?? "", "^result ckeep ok(?: already)? (none|[0-9a-f]{64}) ([0-9]{1,4})$"); ok = r.Ok && m.Success;
                            if (ok) kept[pkgName] = m.Groups[1].Value;
                        }
                        else if (k == "method") { r = con.PrepStep("method", auth, new[] { pkgName, Methods.Sha256(pkgName) }); ok = MethodEngine.Answer(r, "method", Methods.Sha256(pkgName)); }
                        else if (k == "nstart") { r = con.PrepStep("nstart", auth, plan.StartLine.Split(' ')); ok = MethodEngine.StartAnswer(r, plan.StartLine); }
                        else if (k == "nmadd") { var m = plan.MenuFor(pkgName); r = con.PrepStep("nmadd", auth, new[] { m.Id, m.Package, m.Program, m.Label64 }); ok = r.Ok && Regex.IsMatch(r.Line ?? "", "^result nmadd ok( already)? " + Regex.Escape(m.Id) + "$"); }
                        else if (k == "nmdrop") { var m = plan.MenuFor(pkgName); r = con.PrepStep("nmdrop", auth, new[] { m.Id, m.Package }); ok = r.Ok && Regex.IsMatch(r.Line ?? "", "^result nmdrop ok( already)? " + Regex.Escape(m.Id) + "$"); }
                        else { r = con.CommunityStep(k, auth, new[] { pkgName }); ok = r.Ok; }
                    }
                    catch (GateClosedException ex) { rec.State("refused", ex.Message); o.State = "refused"; o.Problem = ex.Message; return o; }
                    phases.Add(new JObj { { "step", s }, { "state", ok ? ((r.Line ?? "").Contains(" ok already") ? "already-done" : "done-and-read-back") : "failed" }, { "detail", r.Line ?? r.Problem }, { "at", Record.Now() } }); rec.Set("phases", phases).Save();
                    ctx.At("community-" + k);
                    if (!ok)
                    {
                        auth.Revoke(s + ": " + (r.Problem ?? r.Line)); rec.State("stopped", r.Problem ?? r.Line); con.Card("stopped"); o.State = "stopped";
                        o.Problem = Failure(plan, global::CcsBackup.L10n.Msg.T("workbench.community_engine.it_stopped_at_steps_done_before", "step_label", StepLabel(s, plan), "problem", global::CcsBackup.L10n.Msg.Reason(r.Problem ?? r.Line), "done", Done(o, plan)),
                            global::CcsBackup.L10n.Msg.T("workbench.community_engine.connect_again_and_review_the_change"));
                        return o;
                    }
                    o.Done.Add(s);
                }
                // verify: what waits is exactly this plan's own; CCS Nucleus's start and the menus' choices read back; kept copies read back
                var after = con.PrepState();
                var want = Mine(plan);
                bool waits = after.Ok && want.All(w => after.Waiting.TryGetValue(w.Key, out var sha) && sha == w.Value) && MethodEngine.WaitingProblem(after, want) == null;
                bool chooserOk = after.Ok && (plan.StartLine == null || after.Start == plan.StartLine)
                    && plan.MenusAdded.All(m => after.Options.TryGetValue(m.Id, out var x) && x.kind == "community" && after.Menus.TryGetValue(m.Id, out var y) && y.package == m.Package && y.program == m.Program && y.label64 == m.Label64)
                    && plan.MenusDropped.All(m => !after.Options.ContainsKey(m.Id));
                var modsAfter = con.CommunityState(plan.BeforeMods.Keys);
                bool keptOk = modsAfter != null && kept.All(kv => kv.Value == "none" ? !modsAfter[kv.Key].Kept : modsAfter[kv.Key].KeptSha == kv.Value)
                              && plan.Steps.Where(x => x.StartsWith("cforget:")).All(x => !modsAfter[x.Substring(8)].Kept);
                if (!waits || !chooserOk || !keptOk)
                {
                    rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.community_engine.console_does_not_read_back_as")); o.State = "stopped";
                    o.Problem = Failure(plan, global::CcsBackup.L10n.Msg.T("workbench.community_engine.every_step_reported_success_but_the", "form", (!waits ? "yes" : "no" + "_" + (!chooserOk ? "yes" : "no"))), global::CcsBackup.L10n.Msg.T("workbench.community_engine.check_the_console_again_before_its"));
                    return o;
                }
                rec.Set("after", new JObj { { "console_state", after.ToJson() }, { "mods_state", modsAfter.Values.Select(m => (object)m.Line).ToList() }, { "applies", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.at_the_console_s_next_normal") } });
                rec.State("scheduled"); con.Card("done"); o.State = "scheduled";
                WriteLedger(ctx.Settings, plan, rec.File, set?.RecordFile);
                return o;
            }
        }

        /// <summary>the failure copy: "The mod could not be installed. [What is now true.] [Safe next action.]"</summary>
        public static string Failure(CommunityPlan p, string now, string next)
        {
            var ops = p?.Resolution.Items.Select(i => i.Op).ToList() ?? new List<string>();
            var what = ops.Any(o => o == "install") ? "installed" : ops.Any(o => o == "update" || o == "switch") ? "updated" : ops.Any(o => o == "remove") ? "removed" : "changed";
            return global::CcsBackup.L10n.Msg.T("workbench.community_engine.could_not_be", "form", (ops.Count(o => o != "restore-settings") > 1 ? "many" : "one") + "_" + what, "now", now, "next", next);
        }
        static string Done(CommunityOutcome o, CommunityPlan p) => o.Done.Count == 0 ? "none" : string.Join("; ", o.Done.Select(x => StepLabel(x, p)));

        /// <summary>the ledger after a scheduled change: placed packages wait for the next start (with their payload's files and the backup
        /// made before); removed ones wait for their removal</summary>
        static void WriteLedger(Settings s, CommunityPlan p, string recordFile, string recoverySet)
        {
            var mods = CommunityLedger.Load(s, p.ConsoleTag);
            foreach (var it in p.Resolution.Items)
            {
                if (it.Op == "restore-settings") continue;
                if (it.Op == "remove")
                {
                    var m = mods.FirstOrDefault(x => x.Id == it.Record.Id);
                    if (m == null) { m = new CommunityInstalled { Id = it.Record.Id, Name = it.Record.Name, Version = it.Record.Version, Variant = it.Variant?.Variant, Package = it.OldPackage, Record = it.Record.Raw }; mods.Add(m); }
                    m.State = CommunityLedger.Removing; m.Check = global::CcsBackup.L10n.Msg.T("workbench.community_engine.waits_for_the_console_s_next_normal_start"); m.PlanRecord = recordFile; m.ChangedUtc = Record.Now();
                    if (p.Storage != null && it.Record.WritesExternal) { m.StorageBackupPath = p.Storage.Path; m.StorageBackupSha256 = p.Storage.Sha256; m.StorageBackupMade = p.Storage.When; m.StorageName = p.Storage.Display; m.RecoverySetRecord = recoverySet; }
                    continue;
                }
                var pk = p.PackageFor(it.Variant.Package);
                mods.RemoveAll(x => x.Id == it.Record.Id);
                var n = new CommunityInstalled
                {
                    Id = it.Record.Id, Name = it.Record.Name, Version = it.Record.Version, Variant = it.Variant.Variant, Package = it.Variant.Package, Sha256 = it.Variant.Sha256, Record = it.Record.Raw,
                    State = CommunityLedger.Waiting, Check = global::CcsBackup.L10n.Msg.T("workbench.community_engine.waits_for_the_console_s_next"), PlanRecord = recordFile, ChangedUtc = Record.Now(),
                    BackupPath = p.ProtectiveArchive.Path, BackupSha256 = p.ProtectiveArchive.Sha256, BackupCompletedUtc = p.ProtectiveArchive.CompletedUtc,
                    ChoiceId = it.Record.ChooserMenu ? CommunityMenus.ChoiceId(it.Record.Id) : null,
                };
                if (p.Storage != null && it.Record.WritesExternal) { n.StorageBackupPath = p.Storage.Path; n.StorageBackupSha256 = p.Storage.Sha256; n.StorageBackupMade = p.Storage.When; n.StorageName = p.Storage.Display; n.RecoverySetRecord = recoverySet; }
                foreach (var m in pk.Inventory.Payload.Where(x => x.Type == "file")) n.Payload[m.Path] = m.Sha256;
                mods.Add(n);
            }
            CommunityLedger.Save(s, p.ConsoleTag, mods);
        }
    }

    /// <summary>Restore the pre-install backup: a full rollback of the console to the backup made before a mod was installed (Console Restore
    /// does the restore itself, with its own review and a backup of the console as it is then). This only finds that backup and checks it,
    /// with the plain warning that everything returns to that time.</summary>
    public static class CommunityRollback
    {
        public static (string backup, string warning, string problem) Check(Settings s, string consoleTag, CommunityInstalled m)
        {
            if (m == null) return (null, null, global::CcsBackup.L10n.Msg.T("workbench.community_engine.choose_an_installed_mod"));
            if (string.IsNullOrEmpty(m.BackupPath)) return (null, null, global::CcsBackup.L10n.Msg.T("workbench.community_engine.workbench_has_no_record_of_a", "name", m.Name));
            if (!File.Exists(m.BackupPath)) return (null, null, global::CcsBackup.L10n.Msg.T("workbench.community_engine.backup_made_before_was_installed_is", "name", m.Name, "backup_path", m.BackupPath));
            var v = Verifier.VerifyFile(m.BackupPath);
            if (!v.Ok) return (null, null, global::CcsBackup.L10n.Msg.T("workbench.community_engine.backup_made_before_was_installed_no", "name", m.Name, "problems", v.Problems[0]));
            if (v.ArchiveSha256 != m.BackupSha256) return (null, null, global::CcsBackup.L10n.Msg.T("workbench.community_engine.backup_file_at_that_place_is", "name", m.Name));
            if (ConsoleIdentity.HwidTag(v.Hwid) != consoleTag) return (null, null, global::CcsBackup.L10n.Msg.T("workbench.community_engine.that_backup_is_of_a_different"));
            if (!v.RestoreReady) return (null, null, global::CcsBackup.L10n.Msg.T("workbench.community_engine.that_backup_does_not_hold_everything"));
            var when = DateTime.TryParse(m.BackupCompletedUtc ?? v.Manifest?.S("completed_utc"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)
                ? t.ToLocalTime().ToString("dddd, MMMM d, yyyy 'at' h:mm tt", CultureInfo.GetCultureInfo("en-US")) : global::CcsBackup.L10n.Msg.T("workbench.community_engine.time_it_was_made");
            var warn = global::CcsBackup.L10n.Msg.T("workbench.community_engine.restore_the_pre_install_backup_puts", "when", when, "name", m.Name);
            return (m.BackupPath, warn, null);
        }
    }
}
