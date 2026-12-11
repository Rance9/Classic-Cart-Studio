// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// HOME Designer on the console: the design compiled for one console's games (from that console's installed HOME package, read from its
// latest backup), then checked with the native HOME renderer (in the single-file Workbench: the one linked into it; in Classic Cart Studio
// for Windows: its own ccs-sim-core.exe) on every screen it draws, with the preview frames shown here. Applying and Revert Design run in
// the controlled worker under the strict policy (a backup of the console in that session first; the same render check on the console's
// own HOME package before anything is admitted). Nothing on a console changes here until the plan is confirmed.
using CcsBackup.Compose;
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        string designCompiledDir, designCheckBackup; RenderCheckResult designCheck;
        /// <summary>what the open apply or revert review named: its kind and the console it changes (for the result)</summary>
        string designPlanKind, designTag;

        static string AppHomeRenderer()
        {
            var p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "_internal", "native", "ccs-sim-core.exe");
            return File.Exists(p) ? p : null;
        }

        void ShowDesignOnConsole()
        {
            var h = design; if (h == null) { ShowDesigner(); return; }
            var sp = SectionHead(L10n.Msg.T("workbench.designer_console.check_apply_my_console"), L10n.Msg.T("workbench.designer_console.see_design_games_drawn_consoles_own_home_program", "console", Con));
            if (!h.CanApply) { sp.Children.Add(Note(L10n.Msg.T("workbench.designer_console.design_cannot_applied", "join", string.Join("; ", h.Unsupported)), "bad")); sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_design"), "Btn.Ghost", () => ShowDesignEditor()))); Show(sp, "design-console"); return; }
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.designer_console.n1_check_design"), Ty.Heading, true, false, new Thickness(0, 0, 0, 6)));
            c.Children.Add(T(L10n.Msg.T("workbench.designer_console.consoles_ccs_home_games_read_backup_console"), Ty.Small, false, true, new Thickness(0, 0, 0, 10)));
            var list = new ComboBox(); System.Windows.Automation.AutomationProperties.SetName(list, L10n.Msg.T("workbench.designer_console.backup_console"));
            string readProblem = null;
            try
            {
                foreach (var e in History.List(settings).Where(x => x.Status == BackupStatus.Verified || x.Status == BackupStatus.NeedsVerification))
                    list.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.window_shared.console", "when", e.When, "console_tag", e.ConsoleTag), Tag = e.PrimaryPath, IsSelected = list.Items.Count == 0 });
            }
            catch (Exception ex) { readProblem = ex.Message; }
            c.Children.Add(Field(L10n.Msg.T("workbench.designer_console.backup_console_newest_best"), list));
            if (readProblem != null) c.Children.Add(Note(L10n.Msg.T("workbench.designer_console.backup_location_could_not_read_connect_drive", "read_problem", readProblem), "bad"));
            else if (list.Items.Count == 0) c.Children.Add(Note(L10n.Msg.T("workbench.designer_console.no_complete_backups_backup_location_yet_back_up"), "info"));
            if (designCheck != null && designCheckBackup != null) c.Children.Add(Note(L10n.Msg.T("workbench.designer_console.last_check_passed", "ok", (designCheck.Ok) ? "passed" : "did_not", "get_file_name", System.IO.Path.GetFileName(designCheckBackup)), designCheck.Ok ? "ok" : "warn"));
            var renderer = HomeRenderers.Find(AppHomeRenderer());
            if (renderer == null) c.Children.Add(Note(L10n.Msg.T("workbench.designer_console.consoles_home_program_not_available_copy_design"), "bad"));
            bool can = renderer != null && list.Items.Count > 0;
            c.Children.Add(Buttons(B(L10n.Msg.T("workbench.designer_console.check_design"), "Btn.Primary", () => RunDesignCheck((list.SelectedItem as ComboBoxItem)?.Tag as string, renderer), can),
                                   list.Items.Count == 0 && readProblem == null ? B(L10n.Msg.T("workbench.window_shared.back_up_console"), "Btn", () => { if (LeaveOk()) { Enter("Console Backup"); ShowBackup(); } }) : null));
            c.Children.Add(T(L10n.Msg.T("workbench.designer_console.n2_apply"), Ty.Heading, true, false, new Thickness(0, 14, 0, 6)));
            c.Children.Add(T(L10n.Msg.T("workbench.designer_console.design_passed_check_applied_console_backed_up"), Ty.Small, false, true));
            sp.Children.Add(Card(c));
            sp.Children.Add(Group(L10n.Msg.T("workbench.designer_console.revert_design"), 18));
            var rv = new StackPanel();
            rv.Children.Add(T(L10n.Msg.T("workbench.designer_console.puts_consoles_home_back_previous_design_themes"), 13, false, true));
            rv.Children.Add(Buttons(B(L10n.Msg.T("workbench.designer_console.back_previous_design"), "Btn.Ghost", () => StartDesignOp("revert", "previous")), B(L10n.Msg.T("workbench.designer_console.back_themes_own_look"), "Btn.Ghost", () => StartDesignOp("revert", "defaults"))));
            sp.Children.Add(Card(rv));
            if (string.IsNullOrEmpty(opt.SimulatedConsole) || !profile.ConsoleTasks) sp.Children.Add(ConnectSteps(L10n.Msg.T("workbench.designer_console.applying_reverting_backs_up_console_first"), "home-design"));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_design"), "Btn.Ghost", () => ShowDesignEditor())));
            Show(sp, "design-console");
        }

        void RunDesignCheck(string backup, IHomeRenderer renderer)
        {
            if (backup == null) { Tell(L10n.Msg.T("workbench.designer_console.choose_backup"), L10n.Msg.T("workbench.designer_console.choose_backup_console_first_check_reads_consoles")); return; }
            var h = design; var cts = new CancellationTokenSource();
            var pv = new ProgressView(this, L10n.Msg.T("workbench.designer_console.checking_design"), L10n.Msg.T("workbench.designer_console.consoles_home_games_read_backup_pc_design_fitted"), L10n.Msg.T("workbench.window_shared.cancel"), () => cts.Cancel());
            Show(pv.Panel, "progress");
            var work = System.IO.Path.Combine(settings.RecordsFolder, "home-design", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
            Task.Run(() =>
            {
                Directory.CreateDirectory(work);
                var st = DesignApplyEngine.ReadState(backup);
                var pack = DesignApplyEngine.HomePackage(backup, st, null, System.IO.Path.Combine(work, "pack"));
                var games = Json.Parse(File.ReadAllText(System.IO.Path.Combine(pack, "games.json"), Encoding.UTF8)).A("games").OfType<Dictionary<string, object>>().Select(g => new ConsoleGame { Id = g.S("id"), Title = g.S("title"), CatalogId = g.S("catalog") }).ToList();
                var compiled = DesignCompiler.Compile(h, games); var cdir = System.IO.Path.Combine(work, "design"); compiled.WriteTo(cdir);
                var older = DesignApplyEngine.PackageRefuses(pack, compiled); if (older != null) throw new ComposeException("design.package", older);   // an earlier CCS HOME would set a moved layout aside
                var r = renderer.Check(pack, cdir, new RenderCheckOptions { WorkDir = System.IO.Path.Combine(work, "check"), Frames = true, Cancel = cts.Token });
                return (compiled, cdir, r, (string)null);
            }).ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    var ex = t.Exception.GetBaseException(); bool plain = ex is ComposeException || ex is IOException || ex is InvalidDataException;
                    var ep = SectionHead(L10n.Msg.T("workbench.designer_console.design_could_not_checked"), L10n.Msg.T("workbench.designer_console.nothing_console_changed_design"));
                    ep.Children.Add(Note(plain ? ex.Message : L10n.Msg.T("workbench.designer_console.something_went_wrong_while_design_being_checked"), "bad"));
                    ep.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), ex.GetType().Name + ": " + ex.Message, L10n.Msg.T("workbench.designer_console.backup", "backup", backup)));
                    ep.Children.Add(Buttons(B(L10n.Msg.T("workbench.designer_console.back_check_apply"), "Btn", () => ShowDesignOnConsole()), B(L10n.Msg.T("workbench.window_shared.back_design"), "Btn.Ghost", () => ShowDesignEditor())));
                    Show(ep, "msg"); return;
                }
                var (compiled, cdir, r, _) = t.Result;
                designCompiledDir = cdir; designCheckBackup = backup; designCheck = r;
                ShowDesignCheck(compiled, r);
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ShowDesignCheck(CompiledDesign compiled, RenderCheckResult r)
        {
            var sp = SectionHead(r.Ok ? L10n.Msg.T("workbench.designer_console.design_passed_check") : L10n.Msg.T("workbench.designer_console.design_did_not_pass_check"), L10n.Msg.T("workbench.designer_console.design_fitted_games_backup_drawn_screens", "count", (r.States.Count).ToString()));
            var c = new StackPanel();
            if (!r.Ok) c.Children.Add(Note(string.Join("\n", PlainCheck(r).Select(x => "• " + x)), "warn"));
            foreach (var x in compiled.LeftOut.Take(20)) c.Children.Add(T(L10n.Msg.T("workbench.designer_console.left_out", "value", x), 12.5, false, true));
            foreach (var x in compiled.NotShown.Take(10)) c.Children.Add(T(L10n.Msg.T("workbench.designer_console.not_shown", "value", x), 12.5, false, true));
            if (r.Ok && r.Problems.Count == 0) c.Children.Add(Note(L10n.Msg.T("workbench.designer_console.every_screen_readable_within_consoles_memory"), "ok"));
            if (!r.Ok) c.Children.Add(T(L10n.Msg.T("workbench.designer_console.design_did_not_pass_cannot_applied_change_editor"), Ty.Text));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.designer_console.drawn", "renderer", r.Renderer), r.DesignId != null ? L10n.Msg.T("workbench.designer_console.compiled_design", "design_id", r.DesignId, "design_theme", r.DesignTheme) : null,
                r.Problems.Count > 0 ? L10n.Msg.T("workbench.window_shared.problems", "join", string.Join("; ", r.Problems.Take(30))) : null,
                r.AddedPeakBytes > 0 ? L10n.Msg.T("workbench.designer_console.memory_design_adds_worst_moment_measured_most", "added_peak_bytes", CcsBackup.Engine.Units.Gb(r.AddedPeakBytes), "budget", CcsBackup.Engine.Units.Gb(r.Budget)) : null,
                r.ReportSha256 != null ? L10n.Msg.T("workbench.window_shared.check_report_sha_256", "report_sha256", r.ReportSha256) : null, designCheckBackup != null ? L10n.Msg.T("workbench.designer_console.backup_2", "design_check_backup", designCheckBackup) : null));
            sp.Children.Add(Card(c));
            var shots = new CardPanel { MinItemWidth = 240, MaxColumns = 3, Gap = 12 };
            foreach (var f in r.Frames.Where(x => x.WithDesign).Take(24))
            {
                var cell = new StackPanel();
                try { var bi = new BitmapImage(); bi.BeginInit(); bi.StreamSource = new MemoryStream(f.Png()); bi.DecodePixelWidth = 480; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); bi.Freeze(); cell.Children.Add(new Image { Source = bi, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 4) }); }
                catch (Exception) { cell.Children.Add(T(L10n.Msg.T("workbench.designer_console.frame_cannot_shown"), 12, false, true)); }
                var st = r.States.FirstOrDefault(s => s.Theme == f.Theme && s.State == f.State);
                cell.Children.Add(PictureCaption(L10n.Msg.T("workbench.designer_console.hard_read", "case", (f.Theme == "startup") ? (st != null && !st.Ok) ? "empty_hard_read" : "empty_empty" : (st != null && !st.Ok) ? "value_hard_read" : "value_empty", "theme_name", !(f.Theme == "startup") ? (object)(DesignProfile.ThemeName(f.Theme)) : "", "state", StateNames.TryGetValue(f.State, out var sn) ? sn : f.State)));
                shots.Children.Add(cell);
            }
            if (shots.Children.Count > 0) sp.Children.Add(Card(shots, 12));
            sp.Children.Add(Buttons(r.Ok ? B(L10n.Msg.T("workbench.designer_console.apply_console"), "Btn.Primary", () => StartDesignOp("apply", null)) : null, B(L10n.Msg.T("workbench.window_shared.back_design"), "Btn.Ghost", () => ShowDesignEditor())));
            Show(sp, "design-check");
        }

        void StartDesignOp(string action, string to)
        {
            var r = ConsoleReq("home-design"); r.Add("action", action);
            if (action == "apply")
            {
                if (designCompiledDir == null || designCheck == null || !designCheck.Ok) { Tell(L10n.Msg.T("workbench.designer_console.check_design_first"), L10n.Msg.T("workbench.designer_console.design_applied_only_after_passed_check_backup")); return; }
                r.Add("design", designCompiledDir); var exe = AppHomeRenderer(); if (exe != null) r.Add("renderer", exe);
            }
            else r.Add("to", to);
            designPlanKind = designTag = null;
            StartOp("home-design", L10n.Msg.T("workbench.window_shared.preparing_review"), L10n.Msg.T("workbench.designer_console.connected_console_identified_backed_up_design"), r);
        }

        void ShowDesignPlan(Dictionary<string, object> p)
        {
            designPlanKind = p.S("kind"); designTag = p.S("console_tag"); bool revert = (designPlanKind ?? "").EndsWith("revert", StringComparison.Ordinal);   // the engine names it "design-revert"
            var sp = SectionHead(revert ? L10n.Msg.T("workbench.designer_console.review_revert_design") : L10n.Msg.T("workbench.designer_console.review_apply_design"), L10n.Msg.T("workbench.designer_console.would_change_console_console_connected_pc_now", "console", Con, "design_tag", designTag));
            var originalNote = OriginalUnavailableNote(designTag); if (originalNote != null) sp.Children.Add(originalNote);
            var ev = (p.A("evidence") ?? new List<object>()).OfType<Dictionary<string, object>>().FirstOrDefault();
            var d = new StackPanel();
            d.Children.Add(KeyValues((L10n.Msg.T("workbench.window_shared.console_2"), L10n.Msg.T("workbench.designer_console.console_connected_pc_now", "design_tag", designTag)),
                                     (revert ? L10n.Msg.T("workbench.designer_console.goes_back") : L10n.Msg.T("workbench.designer_console.design"), revert ? (p.S("revert_to") == "defaults" ? L10n.Msg.T("workbench.designer_console.themes_own_look") : L10n.Msg.T("workbench.designer_console.previous_design")) : p.S("design_name")),
                                     (L10n.Msg.T("workbench.window_shared.backed_up_first"), ev?.S("path") != null ? L10n.Msg.T("workbench.window_shared.made_session", "file_name", Path.GetFileName(ev.S("path"))) : null)));
            d.Children.Add(Note(L10n.Msg.T("workbench.designer_console.only_homes_appearance_changes_games_saves_stay"), "info"));
            sp.Children.Add(Card(d));
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.window_shared.changes_console"), Ty.Heading, true, false, new Thickness(0, 0, 0, 6)));
            c.Children.Add(ChangeTable((p.A("changes") ?? new List<object>()).OfType<Dictionary<string, object>>().Select(x => (x.S("op") == "del" ? L10n.Msg.T("workbench.window_shared.remove_2") : x.S("old") == "absent" ? L10n.Msg.T("workbench.window_shared.add") : L10n.Msg.T("workbench.window_shared.replace"), x.S("path"), x.L("bytes") > 0 ? CcsBackup.Engine.Units.Gb(x.L("bytes")) : ""))));
            foreach (var n in (p.A("notes") ?? new List<object>()).OfType<string>()) c.Children.Add(T("• " + n, 13, false, true));
            foreach (var n in (p.A("left_out") ?? new List<object>()).OfType<string>().Take(10)) c.Children.Add(T(L10n.Msg.T("workbench.designer_console.left_out", "value", n), 12.5, false, true));
            if (p.S("refusal") != null) c.Children.Add(Note(L10n.Msg.Reason(p.S("refusal")), "bad"));
            var tech = new List<object>();
            if (p.S("design") != null) tech.Add(L10n.Msg.T("workbench.designer_console.compiled_design_2", "design", p.S("design")));
            if (p.S("render_check_sha256") != null) tech.Add(L10n.Msg.T("workbench.designer_console.render_check_report_sha_256", "render_check_sha256", p.S("render_check_sha256")));
            if (p.S("home_package_manifest_sha256") != null) tech.Add(L10n.Msg.T("workbench.designer_console.consoles_ccs_home_package_manifest_sha_256", "home_package_manifest_sha256", p.S("home_package_manifest_sha256")));
            if (p.O("before") is Dictionary<string, object> b && p.O("after") is Dictionary<string, object> a) tech.Add(L10n.Msg.T("workbench.designer_console.design_in_use_line", "before", b.S("current") ?? L10n.Msg.T("workbench.designer_console.none"), "after", a.S("current") ?? L10n.Msg.T("workbench.designer_console.none"), "fallback_before", b.S("known_good") ?? L10n.Msg.T("workbench.designer_console.none"), "fallback_after", a.S("known_good") ?? L10n.Msg.T("workbench.designer_console.none")));
            foreach (var x in (p.A("changes") ?? new List<object>()).OfType<Dictionary<string, object>>()) if (x.S("new_sha256") != null) tech.Add(L10n.Msg.T("workbench.designer_console.new_sha_256", "path", x.S("path"), "new_sha256", x.S("new_sha256")));
            if (ev != null) tech.Add(L10n.Msg.T("workbench.designer_console.backup_made_just_now_sha_256", "path", ev.S("path"), "sha256", ev.S("sha256")));
            tech.Add(L10n.Msg.T("workbench.window_shared.review_digest_confirmation_good_until_utc_once", "expires_utc_case", (p.S("expires_utc") != null) ? "value" : "unknown", "digest", p.S("digest"), "expires_utc", (p.S("expires_utc") != null) ? (object)(p.S("expires_utc")) : ""));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), tech.ToArray()));
            sp.Children.Add(Card(c));
            // Cancel quits the session without writing and comes back to Check and Apply, with the design still open
            void Back() { Leave("Console Composer"); ShowDesignOnConsole(); }
            if (p.S("refusal") != null || p.S("nonce") == null) { sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.done"), "Btn", Back))); Show(sp, "design-plan"); return; }
            sp.Children.Add(Buttons(B(revert ? L10n.Msg.T("workbench.designer_console.revert_now") : L10n.Msg.T("workbench.designer_console.apply_now"), "Btn.Primary", () =>
            {
                progress = new ProgressView(this, revert ? L10n.Msg.T("workbench.designer_console.reverting_design") : L10n.Msg.T("workbench.designer_console.applying_design"), L10n.Msg.T("workbench.window_shared.do_not_unplug_console_each_file_written_once"), L10n.Msg.T("workbench.window_shared.stop_after_file"), () => { worker?.Cancel(); progress.Say(L10n.Msg.T("workbench.window_shared.stopping_after_file")); });
                Show(progress.Panel, "progress");
                worker?.Send(new JObj { { "cmd", "home-design-confirm" }, { "digest", p.S("digest") }, { "nonce", p.S("nonce") } });
            }), B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", Back)));
            Show(sp, "design-plan");
        }

        void DesignResult(Dictionary<string, object> r)
        {
            var st = r.S("state"); var sp = new StackPanel(); bool revert = (designPlanKind ?? "").EndsWith("revert", StringComparison.Ordinal);
            var done = (r.A("done") ?? new List<object>()).OfType<string>().ToList();
            var (failTitle, failText) = NotDone(st, done.Count, "file");
            string title = st == "changed" ? (revert ? L10n.Msg.T("workbench.designer_console.design_reverted_checked") : L10n.Msg.T("workbench.designer_console.design_applied_checked")) : failTitle;
            sp.Children.Add(PageHead(title, st == "changed" ? L10n.Msg.T("workbench.designer_console.written_console_read_back", "design_tag_case", (designTag != null) ? "console" : "empty", "console", Con, "design_tag", (designTag != null) ? (object)(designTag) : "") : failText));
            sp.Children.Add(Note(st == "changed" ? L10n.Msg.T("workbench.designer_console.console_shows_homes_new_appearance_next_start") : L10n.Msg.Reason(r.S("problem")) ?? "", st == "changed" ? "ok" : st == "nothing-to-do" ? "info" : st == "canceled" ? "warn" : "bad"));
            if (r.S("protective") != null) { sp.Children.Add(T(L10n.Msg.T("workbench.window_shared.backup_console_made_just_before_kept"), Ty.Small, false, true)); sp.Children.Add(PathText(r.S("protective"))); }
            sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), done.Count > 0 ? L10n.Msg.T("workbench.window_shared.written", "join", string.Join(", ", done)) : null, r.S("record") != null ? L10n.Msg.T("workbench.window_shared.record", "record", r.S("record")) : null, L10n.Msg.T("workbench.window_shared.result", "value", st)));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.restart_console"), st == "changed" ? "Btn.Primary" : "Btn.Ghost", () => worker?.Send(new JObj { { "cmd", "finish" } })),
                                    design != null ? B(L10n.Msg.T("workbench.window_shared.back_design"), "Btn.Ghost", () => { worker?.Send(new JObj { { "cmd", "quit" } }); ShowDesignEditor(); }) : null,
                                    B(L10n.Msg.T("workbench.window_shared.done"), st == "changed" ? "Btn.Ghost" : "Btn", () => { worker?.Send(new JObj { { "cmd", "quit" } }); Go("Console Composer"); })));
            Show(sp, "result");
        }
    }
}
