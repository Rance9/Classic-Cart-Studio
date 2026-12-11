// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Pictures for the Sega Mini menu (Console Composer, and the Storage view's row): the optional clean-up of the pictures Hakchi2 CE made for
// the Sega Mini menu (CcsBackup.Engine.SegaCleanup). Nothing happens unless the person reviews the exact list and confirms it: the console
// is backed up first, the list comes from that backup by the shared rule (CcsBackup.Browse.SegaPictures), and Put Them Back puts exactly
// those files back from it. Workbench never writes these pictures otherwise, and has no setting to include them.
using CcsBackup.Browse;
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        string segaOp;            // "remove" or "put-back": the clean-up running in this session
        string segaProtective;    // the backup made in this session before the change

        /// <summary>the removals recorded on this PC for the clean-up, newest first (the record files in the records folder)</summary>
        List<(string file, string made, int files, string console)> SegaRemovals()
        {
            var list = new List<(string, string, int, string)>();
            try
            {
                if (!Directory.Exists(settings.RecordsFolder)) return list;
                foreach (var f in Directory.GetFiles(settings.RecordsFolder, SegaCleanup.RemoveKind + "-*.json"))
                {
                    try
                    {
                        var d = Json.Parse(File.ReadAllText(f));
                        if (d.S("kind") != SegaCleanup.RemoveKind) continue;
                        int n = (d.A("changes") ?? new List<object>()).OfType<Dictionary<string, object>>().Count(x => x.S("state") == "removed-tombstone");
                        if (n > 0) list.Add((f, d.S("created_utc"), n, d.S("console_tag")));
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException) { }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return list.OrderByDescending(x => x.Item2, StringComparer.Ordinal).ToList();
        }

        void ShowSegaPictures()
        {
            var sp = SectionHead(SegaPictures.Title, SegaPictures.Explanation);
            var c = new System.Windows.Controls.StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.sega.removing_them_optional_when_start_workbench", "console", Con), Ty.Text, false, true));
            c.Children.Add(T(L10n.Msg.T("workbench.sega.workbench_lists_only_pictures_hakchi2_ce_made"), Ty.Text, false, true, new Thickness(0, 8, 0, 0)));
            c.Children.Add(Note(SegaPictures.Recreated, "info"));
            c.Children.Add(Buttons(B(L10n.Msg.T("workbench.sega.review_removed"), "Btn.Primary", () => StartSegaRemove())));
            sp.Children.Add(Card(c));
            var removals = SegaRemovals();
            var pb = new System.Windows.Controls.StackPanel();
            pb.Children.Add(T(L10n.Msg.T("workbench.sega.put_back_pictures_removed_earlier"), Ty.Heading, true, false, new Thickness(0, 0, 0, 6)));
            if (removals.Count == 0) pb.Children.Add(T(L10n.Msg.T("workbench.sega.no_removal_recorded_pc"), Ty.Text, false, true));
            foreach (var x in removals.Take(10))
                pb.Children.Add(ActionRow(L10n.Msg.T("workbench.sega.console", "console_case", (x.console != null) ? "console" : "empty", "when", When(x.made), "console", (x.console != null) ? (object)(x.console) : "", "files", L10n.Msg.T("workbench.sega.pictures", "count", x.files)), L10n.Msg.T("workbench.sega.put_them_back"), () => StartSegaPutBack(x.file)));
            sp.Children.Add(Card(pb));
            Show(sp, "sega-pictures");
        }

        System.Windows.Controls.Grid ActionRow(string text, string button, Action go)
        {
            var g = new System.Windows.Controls.Grid { Margin = new Thickness(0, 4, 0, 4) };
            g.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });
            var t = T(text, Ty.Text, false, true); t.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(t);
            var b = B(button, "Btn", go); System.Windows.Controls.Grid.SetColumn(b, 1); g.Children.Add(b);
            return g;
        }

        void StartSegaRemove()
        {
            segaOp = "remove"; segaProtective = null;
            var r = ConsoleReq("sega-pictures"); r.Add("op", "remove");
            StartOp("sega-pictures", L10n.Msg.T("workbench.window_shared.preparing_review"), L10n.Msg.T("workbench.sega.connected_console_identified_backed_up_pictures"), r);
        }

        void StartSegaPutBack(string record)
        {
            segaOp = "put-back"; segaProtective = null;
            var r = ConsoleReq("sega-pictures"); r.Add("op", "put-back"); r.Add("record", record);
            StartOp("sega-pictures", L10n.Msg.T("workbench.window_shared.preparing_review"), L10n.Msg.T("workbench.sega.connected_console_identified_backup_made_before"), r);
        }

        void ShowSegaPlan(Dictionary<string, object> p)
        {
            bool remove = p.S("kind") == SegaCleanup.RemoveKind;
            var changes = (p.A("changes") ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
            var ev = (p.A("evidence") ?? new List<object>()).OfType<Dictionary<string, object>>().ToList();
            segaProtective = ev.LastOrDefault(x => (x.S("role") ?? "").StartsWith("backup made just now", StringComparison.Ordinal))?.S("path");
            var sp = new System.Windows.Controls.StackPanel();
            sp.Children.Add(PageHead(remove ? L10n.Msg.T("workbench.sega.review_remove_pictures_sega_mini_menu") : L10n.Msg.T("workbench.sega.review_put_back_pictures_sega_mini_menu"), SegaPictures.Explanation));
            var c = new System.Windows.Controls.StackPanel();
            c.Children.Add(T(remove ? L10n.Msg.T("workbench.sega.removed_console") : L10n.Msg.T("workbench.sega.put_back_console"), Ty.Heading, true, false, new Thickness(0, 0, 0, 6)));
            if (changes.Count > 0) c.Children.Add(T(L10n.Msg.T("workbench.sega.pictures_all", "size", Units.Gb(p.L("bytes")), "count", changes.Count), Ty.Text, false, true));
            var table = ChangeTable(changes.Select(x => (remove ? L10n.Msg.T("workbench.window_shared.remove_2") : L10n.Msg.T("workbench.sega.put_back"), x.S("path"), Units.Gb(x.L("bytes"))))); SetNoTerms(table, true); c.Children.Add(table);
            if (remove && p.O("account") is Dictionary<string, object> a && a.L("removed_bytes") > 0)
            {
                long? av = a.TryGetValue("available_bytes", out var avo) && avo != null ? a.L("available_bytes") : (long?)null;
                c.Children.Add(Figures((L10n.Msg.T("workbench.sega.space_they_take_storage_each_file_once"), a.L("removed_bytes"), null),
                                       (L10n.Msg.T("workbench.sega.available_storage_now_outside_reserve"), av, null),
                                       (L10n.Msg.T("workbench.sega.available_after_removing_them"), av + a.L("removed_bytes"), null)));
            }
            var kept = (p.A("kept") ?? new List<object>()).OfType<string>().ToList();
            if (kept.Count > 0) { var kd = Details(L10n.Msg.T("workbench.sega.pictures_kind_stay", "remove", (remove) ? "pictures_kind" : "files_not", "count", (kept.Count).ToString()), kept.Cast<object>().ToArray()); SetNoTerms(kd, true); c.Children.Add(kd); }
            foreach (var n in (p.A("notes") ?? new List<object>()).OfType<string>().Where(n => n != SegaPictures.Explanation)) c.Children.Add(T("• " + n, Ty.Text, false, true));
            if (p.S("refusal") != null) c.Children.Add(Note(L10n.Msg.Reason(p.S("refusal")), "info"));
            var tech = new List<object>();
            foreach (var x in ev) tech.Add(L10n.Msg.T("workbench.sega.source_backup_line", "role", x.S("role") != null ? Cap(x.S("role")) : L10n.Msg.T("workbench.sega.role_backup"), "path", x.S("path"), "sha256", x.S("sha256"), "made", x.S("completed_utc") ?? L10n.Msg.T("workbench.sega.unknown"), "console", x.S("console") ?? L10n.Msg.T("workbench.sega.unknown")));
            foreach (var x in changes) tech.Add(L10n.Msg.T("workbench.sega.remove_sha_256_bytes", "remove", (remove) ? "remove" : "put_back", "path", x.S("path"), "sha256", x.S("sha256"), "bytes", x.L("bytes")));
            tech.Add(remove ? L10n.Msg.T("workbench.sega.each_file_checked_exactly_one_backup_holds")
                            : L10n.Msg.T("workbench.sega.each_file_written_only_where_console_no_file"));
            if (p.S("digest") != null) tech.Add(L10n.Msg.T("workbench.window_shared.review_digest_confirmation_good_until_utc_once", "expires_utc_case", (p.S("expires_utc") != null) ? "value" : "unknown", "digest", p.S("digest"), "expires_utc", (p.S("expires_utc") != null) ? (object)(p.S("expires_utc")) : ""));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), tech.ToArray()));
            sp.Children.Add(Card(c));
            if (p.S("refusal") != null || p.S("nonce") == null) { sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.done"), "Btn", () => { worker?.Send(new JObj { { "cmd", "quit" } }); ShowSegaPictures(); }))); Show(sp, "sega-plan"); return; }
            sp.Children.Add(Buttons(B(remove ? L10n.Msg.T("workbench.sega.remove_these_pictures") : L10n.Msg.T("workbench.sega.put_these_back"), "Btn.Primary", () =>
            {
                progress = new ProgressView(this, remove ? L10n.Msg.T("workbench.sega.removing_pictures") : L10n.Msg.T("workbench.sega.putting_pictures_back"), L10n.Msg.T("workbench.sega.do_not_unplug_console_each_file_changed_once"), L10n.Msg.T("workbench.window_shared.stop_after_file"), () => { worker?.Cancel(); progress.Say(L10n.Msg.T("workbench.window_shared.stopping_after_file")); });
                Show(progress.Panel, "progress");
                worker?.Send(new JObj { { "cmd", "sega-pictures-confirm" }, { "digest", p.S("digest") }, { "nonce", p.S("nonce") } });
            }), B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => { worker?.Send(new JObj { { "cmd", "quit" } }); ShowSegaPictures(); })));
            Show(sp, "sega-plan");
        }

        void SegaResult(Dictionary<string, object> r)
        {
            var st = r.S("state"); bool remove = segaOp != "put-back"; var sp = new System.Windows.Controls.StackPanel();
            var done = (r.A("done") ?? new List<object>()).OfType<string>().ToList();
            var (failTitle, failText) = NotDone(st, done.Count, "file");
            sp.Children.Add(PageHead(st == "changed" ? (remove ? L10n.Msg.T("workbench.sega.pictures_removed_checked") : L10n.Msg.T("workbench.sega.pictures_put_back_checked")) : failTitle,
                st == "changed" ? (remove ? L10n.Msg.T("workbench.sega.pictures_removed_result", "count", done.Count, "console", Con) : L10n.Msg.T("workbench.sega.pictures_put_back_result", "count", done.Count, "console", Con)) : failText));
            if (st != "changed") sp.Children.Add(Note(L10n.Msg.Reason(r.S("problem")) ?? "", st == "nothing-to-do" ? "info" : st == "canceled" ? "warn" : "bad"));
            else if (remove) sp.Children.Add(Note(L10n.Msg.T("workbench.sega.put_them_back_puts_exactly_these_files_back", "recreated", SegaPictures.Recreated), "info"));
            if (segaProtective != null && st != "refused") { sp.Children.Add(T(L10n.Msg.T("workbench.window_shared.backup_console_made_just_before_kept"), Ty.Small, false, true)); sp.Children.Add(PathText(segaProtective)); }
            sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), done.Count > 0 ? L10n.Msg.T("workbench.sega.removed", "remove", (remove) ? "removed" : "put_back", "join", string.Join(", ", done)) : null, r.S("record") != null ? L10n.Msg.T("workbench.window_shared.record", "record", r.S("record")) : null, L10n.Msg.T("workbench.window_shared.result", "value", st)));
            var rec = r.S("record");
            var buttons = new List<UIElement>();
            if (remove && rec != null && done.Count > 0) buttons.Add(B(L10n.Msg.T("workbench.sega.put_them_back"), "Btn", () => { worker?.Send(new JObj { { "cmd", "quit" } }); StartSegaPutBack(rec); }));
            buttons.Add(B(L10n.Msg.T("workbench.window_shared.done"), st == "changed" ? "Btn.Primary" : "Btn", () => { worker?.Send(new JObj { { "cmd", "quit" } }); ShowSegaPictures(); }));
            sp.Children.Add(Buttons(buttons.ToArray()));
            Show(sp, "result");
        }
    }
}
