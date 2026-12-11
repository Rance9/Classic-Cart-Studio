// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The earlier CCS HOME versions in a review that places CCS HOME (Add-ons and Startup, Review the Preparation), in four groups: the copy in
// use now, the update (sent first beside it, checked before the switch), the copies kept as earlier versions after the update and the ones
// removed then (each checked against its record on the console first), each with its collection name, games, date, size and the space its
// files take; and Change… (Settings > CCS HOME > Earlier HOME versions).
// A change of the setting applies when the change is reviewed again.
using CcsBackup.Engine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        /// <summary>the review's earlier-versions block from the plan's "earlier_home" (EarlierPlan.ToJson), in four groups: the copy in use now,
        /// the update (sent first beside it and checked before the switch), the copies kept as earlier versions after the switch and the
        /// ones removed then; null when the plan places no HOME. newSize: the new copy's size as the plan's "home" gives it</summary>
        UIElement EarlierHomeReview(Dictionary<string, object> e, Action back, string backLabel, string newSize = null)
        {
            if (e == null) return null;
            var ret = e.O("retention"); var remove = new HashSet<string>((ret?.A("remove") ?? new List<object>()).OfType<string>(), StringComparer.Ordinal);
            var why = ret?.O("why") ?? new Dictionary<string, object>(); var cur = e.S("current"); var prior = e.S("prior"); long keep = e.L("keep", 1);
            var copies = (e.A("copies") ?? new List<object>()).OfType<Dictionary<string, object>>().Where(x => x.S("copy") != cur).ToList();
            var c = new StackPanel { Margin = new Thickness(0, 6, 0, 0) }; System.Windows.Automation.AutomationProperties.SetName(c, L10n.Msg.T("workbench.window_shared.earlier_home_versions"));
            c.Children.Add(T(L10n.Msg.T("workbench.window_shared.earlier_home_versions"), Ty.Body, true, false, new Thickness(0, 0, 0, 4)));
            c.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.console_keeps_no_earlier_version_when_ccs_home", "case", (keep == 0) ? (keep == 1) ? "no_earlier_one_earlier" : "no_earlier_earlier_versions" : (keep == 1) ? "one_earlier_one_earlier" : "one_earlier_earlier_versions", "keep", !(keep == 0) && !(keep == 1) ? (object)(keep.ToString(CultureInfo.InvariantCulture)) : ""), Ty.Text, false, true));
            void Group(string title, IEnumerable<string> rows)
            {
                c.Children.Add(T(title, Ty.Text, true, false, new Thickness(0, 8, 0, 2)));
                var list = rows.ToList(); if (list.Count == 0) list.Add(L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.none"));
                foreach (var r in list) c.Children.Add(T("• " + r, Ty.Text));
            }
            void Change() => c.Children.Add(LinkRow((L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.change"), () => { settingsBack = back; settingsBackLabel = backLabel; try { Go("Settings"); } finally { settingsBack = null; settingsBackLabel = null; } })));
            if (prior == null && copies.Count == 0)   // a first installation: nothing earlier to keep or remove
            {
                c.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.console_no_ccs_home_yet_no_earlier_version_keep"), Ty.Text, false, true, new Thickness(0, 4, 0, 0)));
                Change(); return c;
            }
            var pc = copies.FirstOrDefault(x => x.S("copy") == prior);
            Group(L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.use_now"), pc != null ? new[] { EarlierRow(pc) } : new[] { prior == null ? L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.no_ccs_home_yet") : L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.copy_whose_details_not_known", "prior", prior) });
            Group(L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.update_sent_first_beside_copy_use_checked_before"), new[] { L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.new_ccs_home_copy_use_after_switch", "new_size_case", (newSize != null) ? "value" : "empty", "new_size", (newSize != null) ? (object)(newSize) : "", "cur", cur) });
            Group(L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.kept_console_earlier_versions_after_update"), copies.Where(x => !remove.Contains(x.S("copy"))).Select(x =>
            {
                var w = why.TryGetValue(x.S("copy"), out var o) ? o as string : null;
                var head = x.S("copy") == prior ? L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.copy_use_now", "label_case", (x.S("label") != null) ? "value" : "name_not", "label", (x.S("label") != null) ? (object)(x.S("label")) : "") : EarlierRow(x);
                return w == null || w == L10n.Msg.T("workbench.storage_spec.earlier_version_kept") ? head : L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.kept_because", "row", head, "reason", w);
            }));
            Group(L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.removed_after_new_copy_use_read_back"), copies.Where(x => remove.Contains(x.S("copy"))).Select(x => x.S("copy") == prior ? L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.copy_use_now_after_switch", "label_case", (x.S("label") != null) ? "value" : "name_not", "label", (x.S("label") != null) ? (object)(x.S("label")) : "") : EarlierRow(x)));
            Change();
            c.Children.Add(T(L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.change_applies_when_review_again_each_version"), Ty.Small, false, true));
            if (remove.Count > 0) c.Children.Add(T(EarlierHome.RestoreText, Ty.Small, false, true));
            return c;
        }

        /// <summary>one copy in the review: its collection name and games, when it was installed, its size and the space it takes</summary>
        static string EarlierRow(Dictionary<string, object> x)
        {
            long b = x.L("bytes"), al = x.L("allocated_bytes"), g = x.L("games");
            var name = g >= 0 ? L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.copy_with_games", "name", x.S("label") ?? L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.copy_name_not_known"), "count", g.ToString(CultureInfo.InvariantCulture))
                : x.S("label") ?? L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.copy_name_not_known");
            var when = DateTime.TryParseExact(x.S("installed_utc") ?? "", "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
                ? L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.installed", "to_local_time", t.ToLocalTime().ToString("MMMM d, yyyy 'at' h:mm tt", CultureInfo.InvariantCulture)) : L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.date_not_known");
            var size = b >= 0 ? L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.storage", "al_case", (al >= 0) ? "storage" : "space_storage", "size", Units.Gb(b), "al", (al >= 0) ? (object)(Units.Gb(al)) : "") : L10n.Msg.T("workbench.ccs_backup_ui_earlier_home.size_not_known");
            return name + " · " + when + " · " + size;
        }
    }
}
