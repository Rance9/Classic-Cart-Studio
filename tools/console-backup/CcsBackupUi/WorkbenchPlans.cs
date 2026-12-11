// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Console Composer's Shared Composition Plans (.ccsplan): a plan is choices and public references only (CcsBackup.Compose.Composition).
// Saving one shows exactly what is included and removed first; opening one shows a checklist of what the receiver supplies, what is ready
// and what this version cannot use. A plan never authorizes a write and is never a restore point: the receiver chooses their own backups
// and files, and every change is reviewed on the console like any other composition.
using CcsBackup.Compose;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CcsBackup.Ui
{
    /// <summary>what this program can confirm as public. The standalone carries no game catalog, so every game is the receiver's own
    /// choice; a host with the catalog can supply its own registry.</summary>
    public sealed class LocalRegistry : IPublicRegistry
    {
        public string GameTitle(string catalogId) => null;
        public bool IsPublicGameHash(string catalogId, string contentSha256) => false;
        public bool IsPublicBuild(string kind, string name, string version, string sha256) => false;
    }

    public sealed partial class BackupWorkspace
    {
        public IPublicRegistry PublicRegistry { get; set; } = new LocalRegistry();
        static string PlanFilter => L10n.Msg.T("workbench.plans.shared_composition_plans_ccsplan") + "|*.ccsplan";

        PrivateValues KnownPrivate()
        {
            var pv = new PrivateValues().Add(Environment.UserName, Environment.MachineName, settings.PrimaryFolder, settings.ArchiveFolder);
            try { pv.Add(History.List(settings).Select(e => e.ConsoleTag).ToArray()); } catch (Exception) { }
            return pv;
        }

        /// <summary>the private draft behind a shareable plan, from Composer's chosen backup and files (nothing is read beyond the backup's
        /// own description; game files are the person's own, so they become placeholders in the shared copy)</summary>
        CompositionDraft DraftFrom(string startingPoint, string policy, string title, string backup, IList<string> paths)
        {
            var m = backup == null ? null : History.Peek(backup);
            var model = m != null ? CcsBackup.Device.ConsoleModels.OfManifest(m) : CcsBackup.Device.ConsoleModels.ById(profile.PhysicalModel);
            var d = new CompositionDraft { Title = title, StartingPoint = startingPoint, InstallPolicy = policy, Platform = Composition.PlatformOf(model) };
            var gameFiles = model == CcsBackup.Device.ConsoleModels.Snes ? new[] { ".sfrom", ".sfc", ".smc" } : new[] { ".nes" };
            d.SourceConsoleHwid = m?.O("console")?.S("hwid"); d.SourceConsoleTag = m?.O("console")?.S("tag");
            bool hakchi = paths.Any(p => p.StartsWith("hakchi/", StringComparison.Ordinal)), ccs = paths.Any(p => p.StartsWith("ccs/", StringComparison.Ordinal));
            d.Environments.Add(new DraftEnvironment { Id = "nintendo", Kind = "nintendo-original", Default = !ccs });
            if (hakchi) d.Environments.Add(new DraftEnvironment { Id = "hakchi", Kind = "hakchi-ce" });
            if (ccs) d.Environments.Add(new DraftEnvironment { Id = "ccs", Kind = "ccs-home", Default = true });
            foreach (var p in paths.Where(p => p.StartsWith("hakchi/games/", StringComparison.Ordinal) && gameFiles.Any(x => p.EndsWith(x, StringComparison.OrdinalIgnoreCase))))
            {
                var parts = p.Split('/'); var code = parts.Length >= 2 ? parts[parts.Length - 2] : p;
                d.Games.Add(new DraftGame { PersonalId = code, FileName = parts[parts.Length - 1], Environment = "hakchi" });
            }
            if (backup != null)
            {
                d.Inputs.Add(new DraftInput { Role = "console-system", SourceBackupId = m?.S("backup_id"), LocalPath = backup, Environment = "nintendo" });
                if (paths.Any(p => p.StartsWith("clover/", StringComparison.Ordinal))) d.Inputs.Add(new DraftInput { Role = "console-saves", SourceBackupId = m?.S("backup_id"), Environment = "nintendo" });
            }
            return d;
        }

        void ShowSharePlan(CompositionDraft d, Action back)
        {
            var p = CompositionShare.Prepare(d, PublicRegistry, KnownPrivate());
            var sp = SectionHead(L10n.Msg.T("workbench.plans.save_shared_composition_plan"), L10n.Msg.T("workbench.plans.save_choices_shared_composition_plan_pc_give"));
            var c = new StackPanel(); c.Children.Add(T(Composition.Label, Ty.Small, false, true));
            c.Children.Add(T(L10n.Msg.T("workbench.plans.included"), Ty.Body, true, false, new Thickness(0, 8, 0, 4))); foreach (var x in p.Included) c.Children.Add(T("• " + x, Ty.Text));
            if (p.Removed.Count > 0) { c.Children.Add(T(L10n.Msg.T("workbench.plans.removed_shared_copy"), Ty.Body, true, false, new Thickness(0, 8, 0, 4))); foreach (var x in p.Removed) c.Children.Add(T("• " + x, Ty.Text)); }
            foreach (var x in p.Refusals) c.Children.Add(Note(x, "bad"));
            c.Children.Add(T(L10n.Msg.T("workbench.plans.plan_never_changes_console_itself_never_restore"), Ty.Small, false, true, new Thickness(0, 8, 0, 0)));
            sp.Children.Add(Card(c));
            var problem = new ContentControl();
            sp.Children.Add(Buttons(p.CanShare ? B(L10n.Msg.T("workbench.plans.save_shared_plan"), "Btn.Primary", () =>
            {
                var chosenFile = CcsFileDialog.SaveFile(this, L10n.Msg.T("workbench.plans.save_shared_composition_plan"), null, SafeFileName(string.IsNullOrWhiteSpace(d.Title) ? L10n.Msg.T("workbench.plans.my_plan") : d.Title) + Composition.Extension, PlanFilter, false, "composition-plan");
                if (chosenFile == null) return;
                try { CompositionShare.Write(p, chosenFile); }
                catch (Exception ex) when (ex is ComposeException || ex is IOException || ex is UnauthorizedAccessException) { problem.Content = Note(L10n.Msg.T("workbench.plans.plan_not_saved", "error", ex.Message), "bad"); return; }
                var r = SectionHead(L10n.Msg.T("workbench.plans.shared_composition_plan_saved"), L10n.Msg.T("workbench.plans.written_checked_holds_only_choices_public"));
                r.Children.Add(Card(new StackPanel { Children = { T(L10n.Msg.T("workbench.window_shared.saved"), Ty.Small, false, true, new Thickness(0, 0, 0, 2)), PathText(chosenFile, 13) } }));
                r.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.open_folder"), "Btn", () => OpenFolder(chosenFile)), B(L10n.Msg.T("workbench.plans.back_choices"), "Btn.Ghost", back), B(L10n.Msg.T("workbench.window_shared.done"), "Btn.Ghost", () => Go("Console Composer"))));
                Show(r, "plan-saved");
            }) : null, B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", back)));
            if (!p.CanShare) sp.Children.Add(T(L10n.Msg.T("workbench.plans.plan_cannot_saved_sharing_until_problems_above"), Ty.Small, false, true));
            sp.Children.Add(problem);
            Show(sp, "plan-share");
        }

        void OpenPlan()
        {
            var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.plans.open_shared_composition_plan"), null, PlanFilter, "composition-plan");
            if (chosenFile == null) return;
            Composition plan; string why = null;
            try
            {
                if (new FileInfo(chosenFile).Length > Composition.MaxBytes) throw new ComposeException("composition.size", L10n.Msg.T("workbench.plans.file_larger_shared_plan"));
                var role = ShareGuard.Classify(chosenFile);
                if (role != FileRole.SharedComposition) throw new ComposeException("composition.role", L10n.Msg.T("workbench.plans.not_shared_plan", "describe", ShareGuard.Describe(role)));
                plan = Composition.Parse(File.ReadAllBytes(chosenFile));
            }
            catch (Exception ex) when (ex is ComposeException || ex is IOException || ex is UnauthorizedAccessException) { plan = null; why = ex.Message; }
            if (plan == null)
            {
                var ep = SectionHead(L10n.Msg.T("workbench.plans.plan_could_not_opened"), L10n.Msg.T("workbench.plans.not_shared_composition_plan_version_read_nothing"));
                ep.Children.Add(Note(why ?? "", "bad")); ep.Children.Add(PathText(chosenFile));
                ep.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.choose_another_file"), "Btn", OpenPlan), B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", BackToSection)));
                Show(ep, "msg"); return;
            }
            ShowPlanChecklist(plan, System.IO.Path.GetFileName(chosenFile));
        }

        static string StartingPointName(string s) => s == "fresh-ccs" ? L10n.Msg.T("workbench.plans.start_fresh_classic_cart_studio") : s == "like-my-other-console" ? L10n.Msg.T("workbench.plans.set_up_like_my_other_console") : s == "rebuild-from-backups" ? L10n.Msg.T("workbench.plans.rebuild_my_backups") : null;

        void ShowPlanChecklist(Composition plan, string file)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.plans.shared_plan", "line", Display.Line(plan.Title, 80)), L10n.Msg.T("workbench.plans.shared_composition_plan_asks_would_supply"));
            var c = new StackPanel();
            c.Children.Add(KeyValues((L10n.Msg.T("workbench.plans.file"), file), (L10n.Msg.T("workbench.plans.starting_point"), StartingPointName(plan.StartingPoint) ?? Display.Line(plan.StartingPoint, 40)),
                                     (L10n.Msg.T("workbench.plans.add_ons"), Composition.InstallPolicies.Contains(plan.InstallPolicy) ? Composition.PolicyName(plan.InstallPolicy) : Display.Line(plan.InstallPolicy, 40))));
            var items = plan.Checklist(PublicRegistry, id => false, (kind, name, version) => false, (id, sha) => false);
            string Label(string s) => s == "ready" ? L10n.Msg.T("workbench.plans.ready") : s == "supply-your-own" ? L10n.Msg.T("workbench.plans.own") : s == "missing" ? L10n.Msg.T("workbench.plans.missing") : s == "mismatched" ? L10n.Msg.T("workbench.plans.does_not_match") : s == "unknown-build" ? L10n.Msg.T("workbench.plans.not_confirmed") : s == "unsupported" ? L10n.Msg.T("workbench.plans.cannot_used") : s;
            c.Children.Add(T(L10n.Msg.T("workbench.plans.asks"), Ty.Heading, true, false, new Thickness(0, 10, 0, 4)));
            foreach (var i in items)
                c.Children.Add(Note(Label(i.Status) + ": " + Display.Line(i.What, 80) + (i.Text != null ? ". " + Display.Line(i.Text, 240) : ""), i.Status == "ready" ? "ok" : i.Status == "supply-your-own" ? "info" : "warn"));
            if (items.Count == 0) c.Children.Add(T(L10n.Msg.T("workbench.plans.plan_asks_nothing_beyond_choices"), Ty.Text, false, true));
            c.Children.Add(T(L10n.Msg.T("workbench.plans.plan_never_restore_point_use_choose_own_backups"), Ty.Small, false, true, new Thickness(0, 8, 0, 0)));
            if (!plan.CanApply) c.Children.Add(Note(L10n.Msg.T("workbench.plans.plan_uses_something_version_does_not_know_read", "join", string.Join("; ", plan.Unsupported)), "warn"));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), Composition.Label, plan.Id != null ? L10n.Msg.T("workbench.plans.plan_id", "id", plan.Id) : null, L10n.Msg.T("workbench.plans.starting_point_add_ons", "starting_point", plan.StartingPoint, "install_policy", plan.InstallPolicy)));
            sp.Children.Add(Card(c));
            var go = plan.CanApply ? StartingPointName(plan.StartingPoint) : null;
            sp.Children.Add(Buttons(go != null ? B(go, "Btn.Primary", () => { if (plan.StartingPoint == "fresh-ccs") ShowPrepare(); else ShowComposerPlan(plan.StartingPoint, null, null, plan.InstallPolicy); }) : null,
                                    B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", BackToSection)));
            Show(sp, "plan-checklist");
        }
    }
}
