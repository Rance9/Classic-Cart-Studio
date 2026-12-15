// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The add-ons (Engine/MethodEngine, Engine/FirmwareEngine; tools/console-nucleus): CCS Mod (CCS HOME, opened from its tile in Original Menu)
// and CCS Nucleus (what opens at power-on: a menu straight away, or the startup chooser), chosen on two pages, the same when preparing a
// console (Prepare Console, which only adds) and in Console Restore's Add-ons and Startup (adding, removing, and changing what opens first).
// The worker first reads what the console has (its event addon-state) and the pages start from that: a suggestion never removes anything
// installed, and an explicit choice stays when the person goes back and forth. Then the console is backed up in the same session, the
// change is reviewed and confirmed once, and it takes effect at the console's next normal start through hakchi's own package folder. An
// owner's own system image as a startup choice is Console Composer's Your System Images. Package names, step codes and checksums are in
// each page's Technical details. The console's own Auto-Shutdown (Off or On, as on its own Settings screen) is chosen on the second page,
// starting from what the review would propose (Off the first time Classic Cart Studio sets up the console, or when its file has gone since
// Off was chosen here; otherwise its own setting kept).
using CcsBackup.Engine;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        /// <summary>the console the open method or system image review names (for the result)</summary>
        string methodTag;

        /// <summary>one console session's add-on pages: what the console has (from the worker) and what the person chooses</summary>
        sealed class AddonSession
        {
            public string Op, Situation, Tag, StartNow; public int OwnImages, OtherPackages;
            public HashSet<string> Installed = new HashSet<string>();
            /// <summary>the add-ons the console has in an earlier version than this Workbench's</summary>
            public List<string> Earlier = new List<string>();
            public AddonChoice Current, Choice;
            /// <summary>Original Menu took CCS HOME's place as what opens first, because CCS HOME is not chosen (said once on the page)</summary>
            public bool StartReplaced;
            /// <summary>the person turned CCS Nucleus on here (its first suggestion was applied then)</summary>
            public bool NucleusTouched;
            /// <summary>the kind of what opens first now when it is neither Original Menu nor CCS HOME (owner-root or community; null otherwise)</summary>
            public string StartKind;
            /// <summary>Original Menu took the place of the console's own system image as what opens first, because the chooser is not chosen</summary>
            public bool KeptReplaced;
            /// <summary>the console's own Auto-Shutdown as the worker read it, and what Classic Cart Studio's default does there (AutoShutdownSetting.Review)</summary>
            public Dictionary<string, object> Asd;
            public bool Prepare => Op == "prepare";
            public bool Has(string package) => Installed.Contains(package);
            /// <summary>the console has the setting and it could be read (the page offers Off and On)</summary>
            public bool AsdOffered => Asd != null && Asd.B("setting") && (Asd.S("now") == "on" || Asd.S("now") == "off");
            /// <summary>the person's Auto-Shutdown choice changes something on the console: its setting, the note of the choice (also a choice
            /// the console already has) or the menu's own save (AutoShutdownSetting.ForPages)</summary>
            public bool AsdChanges => AsdOffered && (Choice.AutoShutdown == "on" || Choice.AutoShutdown == "off")
                && (Asd.O("changes_with") is Dictionary<string, object> cw ? cw.B(Choice.AutoShutdown) : Choice.AutoShutdown != Asd.S("now"));
        }
        AddonSession addons;
        /// <summary>what the Add-ons and Startup page's action asked for: manage (both pages), startup (the second page), remove-mod or
        /// remove-nucleus (straight to their review; removing CCS Mod while CCS Nucleus opens CCS HOME first asks for another menu first)</summary>
        string addonIntent = "manage";

        static string ModName => L10n.Msg.T("workbench.methods.ccs_mod_ccs_home");
        static string NucleusQuestion => L10n.Msg.T("workbench.methods.choose_opens_first_ccs_nucleus");
        static string MenuName(string id) => id == "ccs-home" ? "CCS HOME" : L10n.Msg.T("workbench.methods.original_menu");

        // ------------------------------------------------------------------ the worker's report: what the console has now
        void OnAddonState(Dictionary<string, object> ev)
        {
            var cur = ev.O("current") ?? new Dictionary<string, object>();
            var a = new AddonSession
            {
                Op = ev.S("operation"), Situation = ev.S("situation"), Tag = ev.S("console_tag"), StartNow = ev.S("start_text"),
                OwnImages = (int)ev.L("own_images", 0), OtherPackages = (int)ev.L("other_packages", 0),
                Current = AddonChoice.FromJson(cur), StartKind = ev.S("start_kind"),
            };
            foreach (var p in (ev.A("installed") ?? new List<object>()).OfType<string>()) a.Installed.Add(p);
            foreach (var e in (ev.A("earlier") ?? new List<object>()).OfType<Dictionary<string, object>>()) if (e.S("name") != null) a.Earlier.Add(e.S("name"));
            a.Asd = ev.O("auto_shutdown");
            a.Choice = Suggested(a, !Standalone);
            // the console's Auto-Shutdown starts from what the review would propose (Off the first time); a removal asks nothing about it
            a.Choice.AutoShutdown = a.Prepare || addonIntent == "manage" || addonIntent == "startup" ? (a.AsdOffered ? a.Asd.S("want") ?? a.Asd.S("now") : "default") : "keep";
            addons = a;
            // a console this version does not prepare: no pages; the review says why
            if (a.Prepare && a.Situation == "other") { SendAddons(new AddonChoice()); return; }
            if (a.Prepare || addonIntent == "manage") { ShowAddons(); return; }
            if (addonIntent == "startup") { ShowStartup(); return; }
            var package = addonIntent == "remove-mod" ? Methods.Mod : Methods.Nucleus;
            if (!a.Has(package))
            {
                addons = null; Leave("Console Restore");
                Show(Message(L10n.Msg.T("workbench.methods.not_console", "label", Methods.Label(package)), L10n.Msg.T("workbench.methods.nothing_changed_console_does_not_nothing_remove", "tag", a.Tag, "label", Methods.Label(package)), "info"), "msg");
                return;
            }
            if (package == Methods.Mod)
            {   // CCS HOME cannot stay what opens first without CCS Mod: the second page shows Original Menu in its place first
                a.Choice.Mod = false;
                if (a.Choice.Nucleus != "none" && a.Choice.Start == "ccs-home") { ShowStartup(); return; }
            }
            else a.Choice.Nucleus = "none";
            SendAddons(a.Choice);
        }

        /// <summary>the pages' first suggestion. Console Restore: exactly what the console has. Preparing: the original software from Classic
        /// Cart Studio gets CCS Mod and CCS Nucleus opening CCS HOME straight away; a console already running Hakchi keeps its startup, with
        /// CCS Mod suggested from Classic Cart Studio; a console with more than one system (an owner's system image among CCS Nucleus's
        /// choices) gets the startup chooser shown, first offering CCS HOME from Classic Cart Studio and the console's own menu from the
        /// standalone Workbench; otherwise the standalone Workbench suggests nothing new. Never a removal.</summary>
        static AddonChoice Suggested(AddonSession a, bool studio)
        {
            var c = a.Current.Copy(); c.Update = false;   // every part of the console's own start setting, as it is
            if (!a.Prepare) return c;
            if (a.Situation == "original") { if (studio) { c.Mod = true; c.Nucleus = "direct"; c.Start = "ccs-home"; c.Auto = "menu"; } return c; }
            if (studio) c.Mod = true;
            if (a.OwnImages > 0 && c.Nucleus != "chooser") { c.Nucleus = "chooser"; c.Start = studio ? "ccs-home" : (c.Start ?? "native"); }
            return c;
        }

        void SendAddons(AddonChoice c)
        {
            var op = addons?.Op ?? "method";
            progress = new ProgressView(this, L10n.Msg.T("workbench.window_shared.backing_up_console"), L10n.Msg.T("workbench.methods.console_backed_up_now_change_shown_review"), L10n.Msg.T("workbench.window_shared.cancel"), () => { worker?.Cancel(); progress.Say(L10n.Msg.T("workbench.window_shared.canceling")); });
            Show(progress.Panel, "progress");
            var q = c.ToJson(); q["cmd"] = op + "-target"; worker?.Send(q);
        }

        void CancelAddons()
        {
            var prep = addons?.Prepare == true; addons = null;
            if (prep) { Leave("Console Composer"); ShowPrepare(); } else { Leave("Console Restore"); ShowMethods(); }
        }

        // ------------------------------------------------------------------ page 1: Choose your add-ons
        void ShowAddons()
        {
            var a = addons; if (a == null) return;
            var sp = SectionHead(L10n.Msg.T("workbench.methods.choose_add_ons"), L10n.Msg.T("workbench.methods.choose_want_add_consoles_startup_next_page"));
            sp.Children.Add(ModCard(a));
            CommunityCards(sp, a);   // the community catalog's cards, when it lists any (WorkbenchCommunity.cs)
            var back = B(L10n.Msg.T("workbench.window_shared.back"), "Btn", CancelAddons); var next = B(L10n.Msg.T("workbench.methods.next_startup"), "Btn.Primary", ShowStartup);
            sp.Children.Add(Buttons(back, next));
            Show(sp, "addons");
        }

        /// <summary>CCS Mod's card, the first and featured one: selected from Classic Cart Studio for a new setup, not from the standalone
        /// Workbench; installed and kept when preparing (removing it is in Console Restore)</summary>
        UIElement ModCard(AddonSession a)
        {
            bool installed = a.Has(Methods.Mod), locked = a.Prepare && installed;
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            var cb = new CheckBox { IsChecked = a.Choice.Mod, IsEnabled = !locked, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 8),
                Content = new TextBlock { Text = ModName, FontSize = Ty.CardTitle, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap } };
            System.Windows.Automation.AutomationProperties.SetName(cb, ModName);
            left.Children.Add(cb);
            left.Children.Add(T(L10n.Msg.T("workbench.methods.menu_game_collections"), Ty.Body, true, false, new Thickness(0, 0, 0, 4)));
            left.Children.Add(T(L10n.Msg.T("workbench.methods.browse_games_four_themes_arrange_folders_choose"), Ty.Text));
            var opens = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = Ty.Text, Margin = new Thickness(0, 2, 0, 4) };
            opens.Inlines.Add(new Run(L10n.Msg.T("workbench.methods.opens")) { FontWeight = FontWeights.SemiBold }); opens.Inlines.Add(new Run(L10n.Msg.T("workbench.methods.original_menu_ccs_nucleus_open_too")));
            left.Children.Add(opens);
            left.Children.Add(LinkNames(T(L10n.Msg.T("workbench.methods.rance9_included_classic_cart_studio"), Ty.Text, true, false, new Thickness(0, 0, 0, 8))));
            var status = new StackPanel();
            void Status()
            {
                status.Children.Clear();
                if (installed) status.Children.Add(Pill(L10n.Msg.T("workbench.window_shared.installed_console"), "B.Ok"));
                if (locked) status.Children.Add(T(L10n.Msg.T("workbench.methods.stays_removing_console_restore_add_ons_startup"), Ty.Small, false, true, new Thickness(0, 6, 0, 0)));
                else if (installed && !a.Choice.Mod) status.Children.Add(Note(L10n.Msg.T("workbench.methods.ccs_mod_removed_ccs_home_tile_leaves_original", "home", (a.Choice.Nucleus != "none" && a.Choice.Start == "ccs-home") ? "what_opens" : "empty"), "warn"));
            }
            Status();
            cb.Checked += (s, e) => { a.Choice.Mod = true; Status(); };
            cb.Unchecked += (s, e) => { a.Choice.Mod = false; Status(); };
            left.Children.Add(status);
            left.Children.Add(Buttons(B(L10n.Msg.T("workbench.methods.see_ccs_home"), "Btn.Ghost", SeeHome)));
            g.Children.Add(left);
            // the featured card's picture: CCS HOME as the console draws it (Featured Shelf), which opens the four themes larger
            var ex = ThemeExamples().FirstOrDefault(x => x.Theme == "featured-shelf"); var pic = ThemePicture(ex, true);
            if (pic != null)
            {
                var img = new Image { Source = pic, Width = 240, Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                var frame = new Border { BorderBrush = Res<Brush>("B.Line2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = img, Background = Res<Brush>("B.Surface2") };
                var pb = new Button { Content = frame, Style = Res<Style>("Wb.Plain"), VerticalAlignment = VerticalAlignment.Top };
                System.Windows.Automation.AutomationProperties.SetName(pb, L10n.Msg.T("workbench.methods.ccs_home_featured_shelf_theme_select_see_four"));
                pb.Click += (s, e) => { SeeHome(); pb.Focus(); };
                Grid.SetColumn(pb, 1); g.Children.Add(pb);
            }
            return new Border { Background = Res<Brush>("B.Surface"), BorderBrush = Res<Brush>("B.Red"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), Padding = new Thickness(20), Margin = new Thickness(0, 0, 0, 16), Child = g };
        }

        /// <summary>See CCS HOME: its four themes, as the console HOME draws them, in one picture viewer</summary>
        void SeeHome()
        {
            var items = ThemeExamples().Select(x => new { x, src = ThemePicture(x, false) }).Where(p => p.src != null)
                .Select(p => new GalleryPicture { Source = p.src, Title = L10n.Msg.T("workbench.methods.ccs_home_2", "name", p.x.Name), Caption = p.x.Description }).ToList();
            if (items.Count == 0) { Show(Message(L10n.Msg.T("workbench.methods.no_pictures_ccs_home_copy"), L10n.Msg.T("workbench.methods.copy_workbench_carries_no_example_pictures_ccs"), "info"), "msg"); return; }
            ShowGallery(items, 0, L10n.Msg.T("workbench.methods.examples_ccs_homes_four_themes_nes_classics_30"));
        }

        // ------------------------------------------------------------------ page 2: What should open when you turn on the console?
        void ShowStartup()
        {
            var a = addons; if (a == null) return;
            var c = a.Choice; bool studio = !Standalone;
            bool nucleusInstalled = a.Has(Methods.Nucleus), lockNucleus = a.Prepare && nucleusInstalled, lockChooser = a.Prepare && a.Has(Methods.Chooser);
            // CCS HOME is never what opens first without CCS Mod: Original Menu takes its place, visibly
            if (!c.Mod && c.Start == "ccs-home") { c.Start = "native"; a.StartReplaced = true; }
            else if (c.Mod && a.StartReplaced) { c.Start = "ccs-home"; a.StartReplaced = false; }   // CCS Mod chosen again: what was replaced comes back
            var sp = SectionHead(L10n.Msg.T("workbench.methods.should_open_when_turn_console"), null);
            var card = new StackPanel();
            var on = new CheckBox { IsChecked = c.Nucleus != "none", IsEnabled = !lockNucleus, Margin = new Thickness(0, 0, 0, 6),
                Content = new TextBlock { Text = NucleusQuestion, FontSize = Ty.Heading, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap } };
            System.Windows.Automation.AutomationProperties.SetName(on, NucleusQuestion);
            card.Children.Add(on);
            card.Children.Add(T(L10n.Msg.T("workbench.methods.ccs_nucleus_open_menu_straight_away_show_startup"), Ty.Text, false, true));
            if (lockNucleus) card.Children.Add(T(L10n.Msg.T("workbench.methods.ccs_nucleus_installed_console_stays_removing"), Ty.Small, false, true));
            if (a.StartReplaced) card.Children.Add(Note(L10n.Msg.T("workbench.methods.ccs_home_not_chosen_original_menu_opens_first"), "info"));

            // off: the console's startup as it is (or, with CCS Nucleus installed, as it will be without it)
            var off = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            if (!nucleusInstalled)
            {
                off.Children.Add(T(L10n.Msg.T("workbench.methods.keep_consoles_current_startup"), Ty.Body, true));
                off.Children.Add(T(a.Situation == "original" ? L10n.Msg.T("workbench.methods.now_nintendos_own_menu_opens_when_console_turned")
                    : a.OtherPackages > 0 ? L10n.Msg.T("workbench.methods.now_original_menu_opens_when_console_turned") : L10n.Msg.T("workbench.methods.now_original_menu_opens_when_console_turned_2"), Ty.Text, false, true));
            }
            else off.Children.Add(Note(L10n.Msg.T("workbench.methods.nucleus_removed_then", "case", (a.Has(Methods.Chooser) ? "chooser" : "plain") + (a.OtherPackages > 0 ? "_others" : "")) + (a.OwnImages > 0 ? " " + L10n.Msg.T("workbench.methods.own_images_stay_not_start") : ""), "warn"));

            // on: straight away, or the startup chooser
            var onPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            onPanel.Children.Add(T(L10n.Msg.T("workbench.methods.when_console_turns"), Ty.Body, true));
            var direct = new RadioButton { GroupName = "nucleus-start", Content = L10n.Msg.T("workbench.methods.open_menu_straight_away"), IsChecked = c.Nucleus != "chooser", IsEnabled = !lockChooser, Margin = new Thickness(0, 4, 0, 4) };
            var chooser = new RadioButton { GroupName = "nucleus-start", Content = L10n.Msg.T("workbench.methods.show_startup_chooser"), IsChecked = c.Nucleus == "chooser", Margin = new Thickness(0, 10, 0, 4) };
            System.Windows.Automation.AutomationProperties.SetName(direct, L10n.Msg.T("workbench.methods.open_menu_straight_away")); System.Windows.Automation.AutomationProperties.SetName(chooser, L10n.Msg.T("workbench.methods.show_startup_chooser"));
            var menus = new List<string> { "native" }; if (c.Mod) menus.Add("ccs-home");
            // what opens first on the console now when it is another of its choices (set on the console): shown as it is, kept unless changed
            string kept = a.Current.Nucleus != "none" && !AddonChoice.Standard(a.Current.Start) ? a.Current.Start : null;
            ComboBox MenuList(bool withChooser)
            {
                var list = new ComboBox();
                foreach (var m in menus) list.Items.Add(new ComboBoxItem { Content = MenuName(m), Tag = m });
                if (kept != null && (withChooser || a.StartKind != "owner-root")) list.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.methods.set_now", "start_menu_name", a.Current.StartMenuName), Tag = kept });
                list.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.methods.last_menu_used"), Tag = "last" });
                if (withChooser) list.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.methods.wait_me_choose"), Tag = "wait" });
                return list;
            }
            // a list shown to match the choice (never a choice by itself: its handler ignores it)
            bool syncing = false;
            void Select(ComboBox list, string tag)
            {
                syncing = true;
                try { foreach (ComboBoxItem it in list.Items) if ((string)it.Tag == tag) { list.SelectedItem = it; return; } list.SelectedIndex = 0; }
                finally { syncing = false; }
            }
            var firstList = MenuList(false); Select(firstList, c.Auto == "last" ? "last" : c.Start);
            var autoList = MenuList(true); Select(autoList, c.Auto == "menu" ? c.Start : c.Auto);
            var directBox = new StackPanel { Margin = new Thickness(26, 0, 0, 0) };
            directBox.Children.Add(Field(L10n.Msg.T("workbench.methods.open_first"), firstList, null, 320));
            var directText = T("", Ty.Small, false, true); directBox.Children.Add(directText);
            var keptNote = Note(L10n.Msg.T("workbench.methods.opens_first_only_startup_chooser_original_menu", "start_menu_name", a.Current.StartMenuName), "info");
            keptNote.Visibility = Visibility.Collapsed; directBox.Children.Add(keptNote);
            if (lockChooser) directBox.Children.Add(T(L10n.Msg.T("workbench.methods.startup_chooser_installed_console_stays_turning"), Ty.Small, false, true));
            var chooserBox = new StackPanel { Margin = new Thickness(26, 0, 0, 0) };
            chooserBox.Children.Add(Field(L10n.Msg.T("workbench.methods.start_automatically"), autoList, null, 320));
            var autoText = T("", Ty.Small, false, true); chooserBox.Children.Add(autoText);
            // the console's own countdown (set on its startup chooser) is kept: said, never rewritten unless the person changes what starts
            var countdownText = T("", Ty.Small, false, true); chooserBox.Children.Add(countdownText);
            // the startup chooser set on the console not to show at start: shown as it is, kept unless the person changes it here
            CheckBox atStart = null;
            if (a.Has(Methods.Chooser) && !a.Current.AtStart)
            {
                atStart = new CheckBox { IsChecked = c.AtStart, Margin = new Thickness(0, 8, 0, 2), Foreground = Res<Brush>("B.Ink"), Content = new TextBlock { Text = L10n.Msg.T("workbench.methods.show_startup_chooser_every_start"), TextWrapping = TextWrapping.Wrap } };
                System.Windows.Automation.AutomationProperties.SetName(atStart, L10n.Msg.T("workbench.methods.show_startup_chooser_every_start"));
                chooserBox.Children.Add(atStart);
                chooserBox.Children.Add(T(L10n.Msg.T("workbench.methods.set_console_now_startup_chooser_does_not_show"), Ty.Small, false, true));
            }
            if (a.OwnImages > 0) chooserBox.Children.Add(T(L10n.Msg.T("workbench.methods.own_system_images_choices_startup_chooser_too"), Ty.Small, false, true));
            onPanel.Children.Add(direct); onPanel.Children.Add(directBox); onPanel.Children.Add(chooser); onPanel.Children.Add(chooserBox);

            void Refresh()
            {
                bool isOn = c.Nucleus != "none";
                off.Visibility = isOn ? Visibility.Collapsed : Visibility.Visible; onPanel.Visibility = isOn ? Visibility.Visible : Visibility.Collapsed;
                directBox.IsEnabled = c.Nucleus != "chooser"; chooserBox.IsEnabled = c.Nucleus == "chooser";
                // the console's own system image opens first only from the chooser: Original Menu takes its place without it, visibly
                if (c.Nucleus == "direct" && kept != null && a.StartKind == "owner-root" && c.Start == kept) { c.Start = "native"; a.KeptReplaced = true; Select(firstList, c.Auto == "last" ? "last" : "native"); if (c.Auto == "menu") Select(autoList, "native"); }
                else if (c.Nucleus == "chooser" && a.KeptReplaced) { c.Start = kept; a.KeptReplaced = false; if (c.Auto == "menu") Select(autoList, kept); }
                keptNote.Visibility = a.KeptReplaced && c.Nucleus == "direct" ? Visibility.Visible : Visibility.Collapsed;
                directText.Text = L10n.Msg.T("workbench.methods.menu_used_last_opens_immediately_until_used_one", "last", (c.Auto == "last") ? "menu_you" : "menu_opens", "start_menu_name", (c.Auto == "last") ? (object)(c.StartMenuName) : "");
                autoText.Text = c.AutoText;
                countdownText.Text = c.Auto == "wait" || c.Seconds != a.Current.Seconds || a.Current.Nucleus == "none" ? ""
                    : c.Seconds == 0 ? L10n.Msg.T("workbench.methods.countdown_off_set_consoles_startup_chooser")
                    : c.Seconds != AddonChoice.Countdown ? L10n.Msg.T("workbench.methods.countdown_one_set_consoles_startup_chooser", "seconds_text", AddonChoice.SecondsText(c.Seconds)) : "";
                countdownText.Visibility = countdownText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            }
            on.Checked += (s, e) =>
            {
                c.Nucleus = chooser.IsChecked == true ? "chooser" : "direct";
                // its first suggestion when it is turned on here: CCS HOME from Classic Cart Studio when it is chosen, else the console's own menu
                if (!a.NucleusTouched && a.Current.Nucleus == "none") { c.Start = studio && c.Mod ? "ccs-home" : "native"; Select(firstList, c.Start); Select(autoList, c.Start); }
                a.NucleusTouched = true; Refresh();
            };
            on.Unchecked += (s, e) => { c.Nucleus = "none"; a.NucleusTouched = true; Refresh(); };
            direct.Checked += (s, e) => { if (c.Nucleus != "none") c.Nucleus = "direct"; Refresh(); };
            chooser.Checked += (s, e) => { if (c.Nucleus != "none") c.Nucleus = "chooser"; Refresh(); };
            firstList.SelectionChanged += (s, e) =>
            {
                if (syncing || !((firstList.SelectedItem as ComboBoxItem)?.Tag is string t)) return;
                if (t == "last") { c.Auto = "last"; Select(autoList, "last"); }
                else { c.Start = t; a.StartReplaced = false; a.KeptReplaced = false; if (c.Auto == "last") c.Auto = c.Seconds == 0 ? "wait" : "menu"; Select(autoList, c.Auto == "menu" ? t : c.Auto); }
                Refresh();
            };
            autoList.SelectionChanged += (s, e) =>
            {
                if (syncing || !((autoList.SelectedItem as ComboBoxItem)?.Tag is string t)) return;
                if (t == "last" || t == "wait") { c.Auto = t; Select(firstList, t == "last" ? "last" : c.Start); }
                else { c.Auto = "menu"; c.Start = t; if (c.Seconds == 0) c.Seconds = AddonChoice.Countdown; a.StartReplaced = false; a.KeptReplaced = false; Select(firstList, t); }
                Refresh();
            };
            if (atStart != null) { atStart.Checked += (s, e) => { c.AtStart = true; Refresh(); }; atStart.Unchecked += (s, e) => { c.AtStart = false; Refresh(); }; }
            card.Children.Add(off); card.Children.Add(onPanel);
            card.Children.Add(Details(TechNes, L10n.Msg.T("workbench.methods.ccs_nucleus_hakchi_package_ccs_nucleus_startup"),
                L10n.Msg.T("workbench.methods.opens_first_ccs_nucleuss_own_setting_consoles"),
                a.StartNow != null ? L10n.Msg.T("workbench.methods.now", "start_now", a.StartNow) : null));
            sp.Children.Add(Card(card));
            // an add-on in an earlier version: updating it to this version is offered, never done unasked
            CheckBox update = null;
            if (!a.Prepare && a.Earlier.Count > 0)
            {
                var names = string.Join(" and ", a.Earlier.Select(Methods.Label)); var u = new StackPanel();
                u.Children.Add(Note(L10n.Msg.T("workbench.methods.console_earlier_version_workbenchs_community", "names", names, "count", a.Earlier.Count), "warn"));
                update = new CheckBox { IsChecked = c.Update, Margin = new Thickness(0, 8, 0, 4), Foreground = Res<Brush>("B.Ink"),
                    Content = new TextBlock { Text = L10n.Msg.T("workbench.methods.update_version", "names", names), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap } };
                System.Windows.Automation.AutomationProperties.SetName(update, L10n.Msg.T("workbench.methods.update_version", "names", names));
                u.Children.Add(update);
                u.Children.Add(T(L10n.Msg.T("workbench.methods.hakchi_installs_version_over_earlier_one"), Ty.Text, false, true));
                update.Checked += (s, e) => c.Update = true; update.Unchecked += (s, e) => c.Update = false;
                sp.Children.Add(Card(u));
            }
            // the console's own Auto-Shutdown, on its own card
            Action asdChanged = null;
            if (AutoShutdownCard(a, () => asdChanged?.Invoke()) is UIElement asdCard) sp.Children.Add(asdCard);
            Refresh();
            var review = B(L10n.Msg.T("workbench.methods.review_changes"), "Btn.Primary", () =>
            {
                var why = c.Problem(); if (why != null) { Show(Message(L10n.Msg.T("workbench.methods.choice_cannot_made"), why, "bad"), "msg"); return; }
                SendAddons(c);
            });
            var nothing = T(L10n.Msg.T("workbench.methods.console_now_change_something_review"), Ty.Small, false, true);
            if (!a.Prepare)
            {   // Console Restore: a review needs a change
                void Same() { bool same = c.SameAs(a.Current) && !(c.Update && a.Earlier.Count > 0) && !a.AsdChanges; review.IsEnabled = !same; nothing.Visibility = same ? Visibility.Visible : Visibility.Collapsed; }
                asdChanged = Same;
                on.Checked += (s, e) => Same(); on.Unchecked += (s, e) => Same(); direct.Checked += (s, e) => Same(); chooser.Checked += (s, e) => Same();
                if (update != null) { update.Checked += (s, e) => Same(); update.Unchecked += (s, e) => Same(); }
                firstList.SelectionChanged += (s, e) => Same(); autoList.SelectionChanged += (s, e) => Same();
                if (atStart != null) { atStart.Checked += (s, e) => Same(); atStart.Unchecked += (s, e) => Same(); }
                Same();
            }
            else nothing.Visibility = Visibility.Collapsed;
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.methods.back_add_ons"), "Btn", ShowAddons), review));
            sp.Children.Add(nothing);
            Show(sp, "startup");
        }

        /// <summary>the console's own Auto-Shutdown: Off (recommended) or On, what it is now, and that it is the console's setting and not this
        /// computer's. A model without it, or a setting that could not be read, is only said (it is left as it is)</summary>
        UIElement AutoShutdownCard(AddonSession a, Action changed)
        {
            var s = a.Asd; if (s == null || a.Choice.AutoShutdown == "keep") return null;
            var card = new StackPanel();
            var heading = L10n.Msg.T("workbench.methods.auto_shutdown_heading");
            card.Children.Add(T(heading, Ty.Heading, true, false, new Thickness(0, 0, 0, 8)));
            if (!a.AsdOffered)
            {
                card.Children.Add(T(s.S("now") == "unknown" ? L10n.Msg.T("workbench.methods.auto_shutdown_current", "now", s.S("now_text")) : s.S("now_text"), Ty.Text, false, true));
                return Card(card);
            }
            long secs = s.L("seconds", 0); bool own = s.S("now") == "on" && secs > 0 && secs != AutoShutdownSetting.On;
            var offText = L10n.Msg.T("workbench.methods.auto_shutdown_off");
            var onText = L10n.Msg.T("workbench.methods.auto_shutdown_on", "time", own ? "minutes" : "hour", "minutes", own ? AutoShutdownSetting.Minutes(secs) : null);
            var off = new RadioButton { GroupName = "auto-shutdown", IsChecked = a.Choice.AutoShutdown == "off", Margin = new Thickness(0, 2, 0, 4), Content = new TextBlock { Text = offText, TextWrapping = TextWrapping.Wrap } };
            var on = new RadioButton { GroupName = "auto-shutdown", IsChecked = a.Choice.AutoShutdown == "on", Margin = new Thickness(0, 4, 0, 6), Content = new TextBlock { Text = onText, TextWrapping = TextWrapping.Wrap } };
            System.Windows.Automation.AutomationProperties.SetName(off, offText); System.Windows.Automation.AutomationProperties.SetName(on, onText);
            // Off on a console whose menu's own save cannot take its first-Settings flag: said under the choice (the review says it again)
            var lasting = s.S("off_lasting_text") is string lt ? T(lt, Ty.Small, false, true, new Thickness(0, 0, 0, 6)) : null;
            void Lasting() { if (lasting != null) lasting.Visibility = a.Choice.AutoShutdown == "off" ? Visibility.Visible : Visibility.Collapsed; }
            off.Checked += (x, e) => { a.Choice.AutoShutdown = "off"; Lasting(); changed?.Invoke(); };
            on.Checked += (x, e) => { a.Choice.AutoShutdown = "on"; Lasting(); changed?.Invoke(); };
            card.Children.Add(off); card.Children.Add(on); if (lasting != null) { card.Children.Add(lasting); Lasting(); }
            card.Children.Add(T(L10n.Msg.T("workbench.methods.auto_shutdown_current", "now", s.S("now_text")), Ty.Small, false, true));
            card.Children.Add(T(L10n.Msg.T("workbench.methods.auto_shutdown_what"), Ty.Small, false, true));
            return Card(card);
        }

        /// <summary>the review's Auto-Shutdown row: what it will be and what it is now when it changes, otherwise what it is (null: no row)</summary>
        static string AutoShutdownRow(Dictionary<string, object> x) => x == null ? null
            : x.S("change") == "value" ? L10n.Msg.T("workbench.methods.auto_shutdown_row", "after", x.S("want_text"), "now", x.S("now_text")) : x.S("now_text");

        // ------------------------------------------------------------------ Console Restore: Add-ons and Startup
        void ShowMethods()
        {
            var sp = SectionHead(L10n.Msg.T("workbench.methods.add_ons_startup"), L10n.Msg.T("workbench.methods.add_remove_ccs_mod_ccs_nucleus_choose_opens_when", "console", Con));
            var what = new StackPanel();
            what.Children.Add(T(L10n.Msg.T("workbench.methods.two_add_ons"), Ty.Heading, true, false, new Thickness(0, 0, 0, 8)));
            what.Children.Add(KeyValues((L10n.Msg.T("workbench.methods.ccs_mod_ccs_home"), L10n.Msg.T("workbench.methods.menu_game_collections_opened_tile_original_menu")),
                                        ("CCS Nucleus", L10n.Msg.T("workbench.methods.opens_when_console_turned_menu_straight_away"))));
            what.Children.Add(T(L10n.Msg.T("workbench.methods.each_added_removed_own_review_every_change_first"), Ty.Text));
            what.Children.Add(T(L10n.Msg.T("workbench.methods.console_must_run_hakchi2_ce_3_9_3_any_other"), Ty.Small, false, true, new Thickness(0)));
            what.Children.Add(Details(TechNes, L10n.Msg.T("workbench.methods.ccs_mod_hakchi_package_ccs_mod_ccs_mod_hmod_ccs"),
                L10n.Msg.T("workbench.methods.adding_places_package_hakchis_transfer_folder"),
                L10n.Msg.T("workbench.methods.only_files_consoles_data_storage_written_hakchis")));
            sp.Children.Add(Card(what));
            if (string.IsNullOrEmpty(opt.SimulatedConsole) || !profile.ConsoleTasks) sp.Children.Add(ConnectSteps(L10n.Msg.T("workbench.methods.nothing_changes_until_confirm_change_takes"), "method-plan"));
            // each action first reads the console's add-ons (nothing is written then), then opens its page or its review
            void Check(string intent)
            {
                methodTag = null; addons = null; addonIntent = intent; var q = ConsoleReq("method-plan"); q.Add("choose", true);
                StartOp("method", L10n.Msg.T("workbench.window_shared.checking_console"), L10n.Msg.T("workbench.methods.workbench_reads_add_ons_console_nothing_written"), q);
            }
            var acts = CardGrid(240, 4,
                ActionCard(L10n.Msg.T("workbench.methods.manage_add_ons"), L10n.Msg.T("workbench.methods.add_remove_ccs_mod_ccs_nucleus_choose_opens"), "Btn.Primary", () => Check("manage"), L10n.Msg.T("workbench.methods.manage_add_ons_2")),
                ActionCard(L10n.Msg.T("workbench.methods.change_startup"), L10n.Msg.T("workbench.methods.choose_opens_when_console_turned_menu_straight"), "Btn", () => Check("startup"), L10n.Msg.T("workbench.methods.change_startup_2")),
                ActionCard(L10n.Msg.T("workbench.methods.remove_ccs_mod"), L10n.Msg.T("workbench.methods.ccs_home_tile_leaves_original_menu_games_saves"), "Btn", () => Check("remove-mod"), L10n.Msg.T("workbench.methods.remove_ccs_mod_2")),
                ActionCard(L10n.Msg.T("workbench.methods.remove_ccs_nucleus"), L10n.Msg.T("workbench.methods.original_menu_opens_when_console_turned_ccs_home"), "Btn", () => Check("remove-nucleus"), L10n.Msg.T("workbench.methods.remove_ccs_nucleus_2")));
            sp.Children.Add(acts);
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", BackToSection)));
            Show(sp, "methods");
        }

        // ------------------------------------------------------------------ Console Composer: an owner's system image as a CCS Nucleus choice
        void ShowFirmware()
        {
            var sp = SectionHead(L10n.Msg.T("workbench.methods.system_images"), L10n.Msg.T("workbench.methods.add_system_image_file_own_pc_start_choice_ccs", "console", Con));
            var how = new StackPanel();
            how.Children.Add(T(L10n.Msg.T("workbench.window_shared.how_works"), Ty.Heading, true, false, new Thickness(0, 0, 0, 8)));
            how.Children.Add(Numbered(L10n.Msg.T("workbench.methods.choose_system_image_file_pc_workbench_does_not"),
                                      L10n.Msg.T("workbench.methods.workbench_checks_file_tells_system_holds_review"),
                                      L10n.Msg.T("workbench.methods.image_becomes_choice_ccs_nucleuss_chooser_starts")));
            how.Children.Add(T(L10n.Msg.T("workbench.methods.ccs_nucleus_must_installed_console_console"), Ty.Small, false, true, new Thickness(0, 4, 0, 0)));
            how.Children.Add(Details(TechNes, L10n.Msg.T("workbench.methods.system_image_squashfs_file_hsqs_holding_console"),
                L10n.Msg.T("workbench.methods.goes_ccs_nucleuss_own_folder_consoles_data"),
                L10n.Msg.T("workbench.methods.console_must_run_hakchi2_ce_3_9_3s_hakchi_ccs")));
            sp.Children.Add(Card(how));
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.methods.add_image"), Ty.Heading, true, false, new Thickness(0, 0, 0, 10)));
            var label = new TextBox(); System.Windows.Automation.AutomationProperties.SetName(label, L10n.Msg.T("workbench.methods.name_shown_chooser_optional"));
            c.Children.Add(Field(L10n.Msg.T("workbench.methods.name_shown_chooser_optional"), label, null, 420));
            c.Children.Add(T(L10n.Msg.T("workbench.methods.left_empty_name_follows_system_image_holds"), Ty.Small, false, true, new Thickness(0, 0, 0, 8)));
            c.Children.Add(Buttons(B(L10n.Msg.T("workbench.methods.choose_image_file_review"), "Btn.Primary", () =>
            {
                var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.methods.choose_system_image_file_hsqs"), null, L10n.Msg.T("workbench.methods.system_images_hsqs") + "|*.hsqs", "system-image"); if (chosenFile == null) return;
                methodTag = null; var q = ConsoleReq("firmware-plan"); q.Add("op", "add"); q.Add("file", chosenFile); q.Add("label", label.Text.Trim());
                StartOp("firmware", L10n.Msg.T("workbench.window_shared.preparing_review"), L10n.Msg.T("workbench.methods.image_file_checked_pc_connected_console"), q);
            })));
            var id = new TextBox(); System.Windows.Automation.AutomationProperties.SetName(id, L10n.Msg.T("workbench.methods.image_remove_id"));
            c.Children.Add(new Border { Height = 1, Background = Res<System.Windows.Media.Brush>("B.Line"), Margin = new Thickness(0, 10, 0, 16) });
            c.Children.Add(T(L10n.Msg.T("workbench.methods.remove_image"), Ty.Heading, true, false, new Thickness(0, 0, 0, 10)));
            c.Children.Add(Field(L10n.Msg.T("workbench.methods.images_id_shown_when_added"), id, null, 420));
            var remove = B(L10n.Msg.T("workbench.methods.review_removing"), "Btn", () =>
            {
                if (string.IsNullOrWhiteSpace(id.Text)) return;
                methodTag = null; var q = ConsoleReq("firmware-plan"); q.Add("op", "remove"); q.Add("id", id.Text.Trim());
                StartOp("firmware", L10n.Msg.T("workbench.window_shared.preparing_review"), L10n.Msg.T("workbench.methods.connected_console_identified_backed_up_first"), q);
            }, false);
            var need = T(L10n.Msg.T("workbench.methods.type_id_image_remove"), Ty.Small, false, true, new Thickness(0, 0, 0, 0));
            id.TextChanged += (s, e) => { remove.IsEnabled = !string.IsNullOrWhiteSpace(id.Text); need.Visibility = remove.IsEnabled ? Visibility.Collapsed : Visibility.Visible; };
            c.Children.Add(Buttons(remove)); c.Children.Add(need);
            sp.Children.Add(Card(c));
            if (string.IsNullOrEmpty(opt.SimulatedConsole) || !profile.ConsoleTasks) sp.Children.Add(ConnectSteps(L10n.Msg.T("workbench.methods.nothing_changes_until_confirm"), "firmware-plan"));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", () => { if (LeaveOk()) BackToSection(); })));
            Show(sp, "firmware");
            LeaveGuard(() => label.Text.Trim().Length == 0 && id.Text.Trim().Length == 0 ? null : L10n.Msg.T("workbench.methods.typed_system_images"),
                       L10n.Msg.T("workbench.methods.name_id_typed_system_image_not_kept_leave_setup"), null, L10n.Msg.T("workbench.window_shared.leave_setup"));
        }

        /// <summary>an add-on step in plain words (the plan's own removal list named)</summary>
        static string AddonStep(string s, Dictionary<string, object> p)
        {
            if (s == "unlist")
            {
                var names = (p.O("removal_list")?.S("names") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(Methods.Label);
                return L10n.Msg.T("workbench.methods.removal_list_placed_hakchi", "join", string.Join(", ", names));
            }
            if (s.StartsWith("method:", StringComparison.Ordinal) && (p.A("update") ?? new List<object>()).OfType<Dictionary<string, object>>().Any(x => x.S("name") == s.Substring(7)))
                return L10n.Msg.T("workbench.methods.package_version_placed_hakchi_install_over", "label", Methods.Label(s.Substring(7)));
            return MethodEngine.StepLabel(s);
        }

        /// <summary>the review's plain summary of the add-ons after the change (target) beside what the console has (current): CCS HOME,
        /// Original Menu, the startup and, with CCS Nucleus, the chooser or what starts if nobody chooses</summary>
        UIElement AddonSummary(AddonChoice target, AddonChoice current)
        {
            target = target ?? new AddonChoice(); current = current ?? new AddonChoice();
            var rows = new List<(string, string)>();
            rows.Add(("CCS HOME", target.Mod ? (current.Mod ? L10n.Msg.T("workbench.methods.keep_ccs_mod") : L10n.Msg.T("workbench.methods.add_ccs_mod")) : current.Mod ? L10n.Msg.T("workbench.methods.remove_ccs_mod_files_stay_console") : L10n.Msg.T("workbench.methods.not_selected")));
            if (target.Mod || current.Mod) rows.Add((L10n.Msg.T("workbench.methods.original_menu"), target.Mod ? L10n.Msg.T("workbench.methods.keep_ccs_home_tile") : L10n.Msg.T("workbench.methods.keep_without_ccs_home_tile")));
            if (target.Nucleus == "none") rows.Add((L10n.Msg.T("workbench.methods.startup"), current.Nucleus != "none" ? L10n.Msg.T("workbench.methods.remove_ccs_nucleus_original_menu_opens") : L10n.Msg.T("workbench.methods.keep_current_startup")));
            else
            {
                var menu = target.StartMenuName; var first = target.Auto == "last" ? L10n.Msg.T("workbench.methods.menu_used_last_until_used_one", "menu", menu) : menu;
                rows.Add((L10n.Msg.T("workbench.methods.startup"), L10n.Msg.T("workbench.methods.ccs_nucleus_show_startup_chooser", "shown", (target.Shown) ? "show_startup" : "open_immediately", "first", !(target.Shown) ? (object)(first) : "")));
                if (target.Nucleus == "direct") rows.Add((L10n.Msg.T("workbench.methods.startup_chooser"), current.Nucleus == "chooser" ? L10n.Msg.T("workbench.methods.off_removed") : L10n.Msg.T("workbench.methods.off")));
                else if (!target.AtStart) rows.Add((L10n.Msg.T("workbench.methods.startup_chooser"), L10n.Msg.T("workbench.methods.does_not_show_start_opens_ccs_nucleus_original")));
                else rows.Add((L10n.Msg.T("workbench.methods.do_nothing"), target.Timeout == 0 ? (target.Auto == "last" ? L10n.Msg.T("workbench.methods.nothing_starts_until_choose_menu_used_last") : L10n.Msg.T("workbench.methods.nothing_starts_until_choose"))
                    : target.Auto == "last" ? L10n.Msg.T("workbench.methods.menu_used_last_starts_after_until_used_one", "seconds_text", AddonChoice.SecondsText(target.Seconds), "menu", menu)
                    : L10n.Msg.T("workbench.methods.starts_after", "menu", menu, "seconds_text", AddonChoice.SecondsText(target.Seconds))));
            }
            return KeyValues(rows.ToArray());
        }

        static AddonChoice ChoiceOf(Dictionary<string, object> j) => AddonChoice.FromJson(j);
        static List<string> StepsOf(Dictionary<string, object> p) => (p.A("steps") ?? new List<object>()).OfType<string>().ToList();

        // the plans and results of both (worker events method-plan / firmware-plan; result operation method / firmware)
        void ShowMethodOrFirmwarePlan(string kind, Dictionary<string, object> p)
        {
            bool fw = kind == "firmware"; string op = p.S("operation"); methodTag = p.S("console_tag");
            var target = fw ? null : ChoiceOf(p.O("target"));
            var adds = fw ? new List<string>() : (p.A("add") ?? new List<object>()).OfType<Dictionary<string, object>>().Select(x => x.S("name")).ToList();
            var updates = fw ? new List<string>() : (p.A("update") ?? new List<object>()).OfType<Dictionary<string, object>>().Select(x => x.S("name")).ToList();
            var removes = fw ? new List<string>() : (p.O("removal_list")?.S("names") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var title = fw ? (op == "remove" ? L10n.Msg.T("workbench.methods.review_remove_system_image") : L10n.Msg.T("workbench.methods.review_add_system_image")) : L10n.Msg.T("workbench.methods.review_add_ons_startup");
            var sp = SectionHead(title, L10n.Msg.T("workbench.methods.would_change_console_console_connected_pc_now", "console", Con, "method_tag", methodTag));
            var originalNote = OriginalUnavailableNote(methodTag); if (originalNote != null) sp.Children.Add(originalNote);
            var c = new StackPanel();
            if (!fw) c.Children.Add(AddonSummary(target, ChoiceOf(p.O("current"))));
            if (p.S("text") != null) c.Children.Add(T(L10n.Msg.Reason(p.S("text")), fw ? Ty.Heading : Ty.Text, fw, false, new Thickness(0, fw ? 0 : 4, 0, 8)));
            var img = p.O("image"); var sys = p.O("system");
            bool asdOnly = StepsOf(p).Count > 0 && StepsOf(p).All(x => x == "ashut");
            c.Children.Add(KeyValues((L10n.Msg.T("workbench.window_shared.console_2"), L10n.Msg.T("workbench.methods.console_connected_pc_now", "method_tag", methodTag)),
                                     (L10n.Msg.T("workbench.methods.image_file"), fw && op != "remove" && img != null ? Path.GetFileName(img.S("file") ?? "") + ", " + (img.S("size") ?? Size(img.L("bytes"))) : null),
                                     (L10n.Msg.T("workbench.methods.system_file"), fw && sys != null ? L10n.Msg.Reason(sys.S("text")) : null),
                                     (L10n.Msg.T("workbench.methods.adds"), fw || adds.Count == 0 ? null : string.Join(", ", adds.Select(Methods.Label))),
                                     (L10n.Msg.T("workbench.methods.updates_version"), fw || updates.Count == 0 ? null : L10n.Msg.T("workbench.methods.settings_choices_kept", "join", string.Join(", ", updates.Select(Methods.Label)))),
                                     (L10n.Msg.T("workbench.methods.removes"), fw || removes.Count == 0 ? null : string.Join(", ", removes.Select(Methods.Label))),
                                     (L10n.Msg.T("workbench.methods.auto_shutdown_heading"), fw ? null : AutoShutdownRow(p.O("auto_shutdown"))),
                                     (L10n.Msg.T("workbench.methods.takes_effect"), fw || asdOnly ? null : L10n.Msg.T("workbench.methods.next_time_console_starts_normally_restarts_once")),
                                     (L10n.Msg.T("workbench.window_shared.backed_up_first"), p.S("protective_backup") != null ? L10n.Msg.T("workbench.window_shared.made_session", "file_name", Path.GetFileName(p.S("protective_backup"))) : null)));
            if (!fw) c.Children.Add(Note(L10n.Msg.T("workbench.methods.games_saves_stay_only_files_consoles_data"), "info"));
            var steps = (p.A("steps") ?? new List<object>()).OfType<string>().ToList();
            string Label(string s) => fw ? (FirmwareEngine.Steps.Contains(s) ? FirmwareEngine.StepLabel(s) : s) : AddonStep(s, p);
            c.Children.Add(T(L10n.Msg.T("workbench.methods.written_order"), Ty.Body, true, false, new Thickness(0, 6, 0, 6)));
            // the plan names its steps by code (the engine's step list); the page shows the engine's own words for them
            c.Children.Add(Numbered(steps.Select(s => Cap(Label(s))).ToArray()));
            var notes = (p.A("notes") ?? new List<object>()).OfType<string>().ToList();
            if (notes.Count > 0) { c.Children.Add(T(L10n.Msg.T("workbench.methods.notes"), Ty.Body, true, false, new Thickness(0, 6, 0, 6))); foreach (var n in notes) c.Children.Add(T("• " + n, Ty.Text)); }
            if (!fw && EarlierHomeReview(p.O("earlier_home"), () => { Enter("Console Restore"); ShowAddons(); }, L10n.Msg.T("workbench.methods.back_add_ons_startup"), p.O("home")?.S("size")) is UIElement eh) c.Children.Add(eh);
            if (p.S("refusal") != null) c.Children.Add(Note(L10n.Msg.Reason(p.S("refusal")), "bad"));
            var tech = new List<object> { L10n.Msg.T("workbench.methods.steps", "join", string.Join(", ", steps)) };
            if (p.O("package") is Dictionary<string, object> pk) tech.Add(L10n.Msg.T("workbench.methods.package_hmod_sha_256", "name", pk.S("name"), "sha256", pk.S("sha256")));
            foreach (var a in (p.A("add") ?? new List<object>()).OfType<Dictionary<string, object>>().Concat((p.A("update") ?? new List<object>()).OfType<Dictionary<string, object>>())) tech.Add(L10n.Msg.T("workbench.methods.package_hmod_sha_256", "name", a.S("name"), "sha256", a.S("sha256")));
            if (p.O("removal_list") is Dictionary<string, object> rl) tech.Add(L10n.Msg.T("workbench.methods.removal_list_sha_256", "names", rl.S("names"), "sha256", rl.S("sha256")));
            if (p.S("start") != null) tech.Add(L10n.Msg.T("workbench.methods.ccs_nucleuss_start_setting_default_chooser_ccs", "start", p.S("start")));
            if (p.O("home") is Dictionary<string, object> hm) tech.Add(L10n.Msg.T("workbench.methods.ccs_homes_package_copy_replaces", "case", (hm.S("size") != null) ? (hm.S("replaces") != null) ? "value_replaces" : "value_empty" : (hm.S("replaces") != null) ? "empty_replaces" : "empty_empty", "copy", hm.S("copy"), "size", (hm.S("size") != null) ? (object)(hm.S("size")) : "", "replaces", (hm.S("replaces") != null) ? (object)(hm.S("replaces")) : ""));
            if (img != null && fw && op != "remove") tech.Add(L10n.Msg.T("workbench.methods.image_sha_256_bytes", "file", img.S("file"), "sha256", img.S("sha256"), "bytes", img.L("bytes")));
            if (fw && p.S("id") != null) tech.Add(L10n.Msg.T("workbench.methods.choice_id_name_chooser", "label_case", (p.S("label") != null) ? "name_chooser" : "empty", "id", p.S("id"), "label", (p.S("label") != null) ? (object)(p.S("label")) : ""));
            if (sys != null) tech.Add(L10n.Msg.T("workbench.methods.system_platform_region_board_compression_version", "version_case", (sys.S("version") != null) ? "version" : "empty", "platform", sys.S("platform"), "region", sys.S("region"), "board", sys.S("board"), "compression", sys.S("compression"), "version", (sys.S("version") != null) ? (object)(sys.S("version")) : ""));
            if (p.O("console_state") is Dictionary<string, object> cs) tech.Add(L10n.Msg.T("workbench.methods.console_now_hakchi_packages_start", "hakchi", cs.S("hakchi"), "of_type", string.Join(", ", (cs.A("packages") ?? new List<object>()).OfType<string>()), "start", cs.S("start")));
            if (p.S("protective_backup") != null) tech.Add(L10n.Msg.T("workbench.methods.backup_made_just_now", "protective_backup", p.S("protective_backup")));
            tech.Add(L10n.Msg.T("workbench.window_shared.review_digest_confirmation_good_until_utc_once", "expires_utc_case", (p.S("expires_utc") != null) ? "value" : "unknown", "digest", p.S("digest"), "expires_utc", (p.S("expires_utc") != null) ? (object)(p.S("expires_utc")) : ""));
            c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), tech.ToArray()));
            sp.Children.Add(Card(c));
            var section = fw ? "Console Composer" : "Console Restore";
            if (p.S("refusal") != null || p.S("nonce") == null) { sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.done"), "Btn", () => Leave(section)))); Show(sp, "method-plan"); return; }
            var go = fw ? (op == "remove" ? L10n.Msg.T("workbench.methods.remove_now") : L10n.Msg.T("workbench.methods.add_now")) : L10n.Msg.T("workbench.methods.apply_changes");
            sp.Children.Add(Buttons(B(go, "Btn.Primary", () =>
            {
                progress = new ProgressView(this, fw ? (op == "remove" ? L10n.Msg.T("workbench.methods.removing_system_image") : L10n.Msg.T("workbench.methods.adding_system_image")) : L10n.Msg.T("workbench.methods.changing_add_ons"),
                    L10n.Msg.T("workbench.methods.do_not_unplug_console_each_step_written_once"), L10n.Msg.T("workbench.window_shared.stop_after_step"), () => { worker?.Cancel(); progress.Say(L10n.Msg.T("workbench.window_shared.stopping_after_step")); });
                Show(progress.Panel, "progress");
                worker?.Send(new JObj { { "cmd", fw ? "firmware-confirm" : "method-confirm" }, { "digest", p.S("digest") }, { "nonce", p.S("nonce") } });
            }), B(L10n.Msg.T("workbench.window_shared.cancel"), "Btn.Ghost", () => Leave(section))));
            Show(sp, "method-plan");
        }

        /// <summary>the title and first sentence of a console change's result that did not complete (states from the engine: nothing-to-do,
        /// canceled, stopped, refused). A refusal after a step was written reads as stopped.</summary>
        static (string title, string text) NotDone(string st, int doneCount, string unit) =>
            st == "nothing-to-do" ? (L10n.Msg.T("workbench.methods.nothing_needed_change"), L10n.Msg.T("workbench.methods.nothing_written_console"))
            : st == "canceled" ? (L10n.Msg.T("workbench.methods.canceled_nothing_changed"), null)
            : st == "stopped" || doneCount > 0 ? (L10n.Msg.T("workbench.methods.stopped_before_every_written", "unit", unit), L10n.Msg.T("workbench.methods.first_problem_stopped_every_later_nothing", "unit", unit))
            : (L10n.Msg.T("workbench.methods.nothing_changed"), L10n.Msg.T("workbench.methods.console_not_changed_reason_below"));

        void MethodOrFirmwareResult(string kind, Dictionary<string, object> r)
        {
            bool fw = kind == "firmware"; var st = r.S("state"); bool ok = st == "scheduled" || st == "added" || st == "removed" || st == "setting-set";
            var (failTitle, failText) = NotDone(st, (r.A("done") ?? new List<object>()).Count, "step");
            var title = st == "scheduled" ? L10n.Msg.T("workbench.methods.change_scheduled_next_start") : st == "setting-set" ? L10n.Msg.T("workbench.methods.auto_shutdown_set_title") : st == "added" ? L10n.Msg.T("workbench.methods.system_image_added") : st == "removed" ? L10n.Msg.T("workbench.methods.system_image_removed") : failTitle;
            var sp = SectionHead(title, ok ? L10n.Msg.T("workbench.methods.written_console_read_back", "method_tag_case", (methodTag != null) ? "console" : "empty", "console", Con, "method_tag", (methodTag != null) ? (object)(methodTag) : "") : failText);
            var text = st == "scheduled" ? L10n.Msg.T("workbench.methods.consoles_next_normal_start_hakchi_makes_change")
                : st == "setting-set" ? L10n.Msg.T("workbench.methods.auto_shutdown_set_text")
                : st == "added" ? L10n.Msg.T("workbench.methods.choice_ccs_nucleuss_chooser_starts_only_when", "id_case", (r.S("id") != null) ? "its_id" : "empty", "id", (r.S("id") != null) ? (object)(r.S("id")) : "")
                : st == "removed" ? L10n.Msg.T("workbench.methods.choice_image_file_gone_console_consoles_own")
                : L10n.Msg.Reason(r.S("problem")) ?? st ?? "";
            sp.Children.Add(Note(text, ok ? "ok" : st == "canceled" ? "warn" : "bad"));
            if (ok && st == "scheduled" && r.S("auto_shutdown") != null) sp.Children.Add(T(r.S("auto_shutdown"), Ty.Text, false, false, new Thickness(0, 0, 0, 8)));
            if (r.S("protective") != null) { sp.Children.Add(T(L10n.Msg.T("workbench.window_shared.backup_console_made_just_before_kept"), Ty.Small, false, true)); sp.Children.Add(PathText(r.S("protective"))); }
            var done = (r.A("done") ?? new List<object>()).OfType<string>().ToList();
            sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), done.Count > 0 ? L10n.Msg.T("workbench.methods.steps_done", "join", string.Join(", ", done)) : null, r.S("id") != null ? L10n.Msg.T("workbench.methods.choice_id", "id", r.S("id")) : null, r.S("record") != null ? L10n.Msg.T("workbench.window_shared.record", "record", r.S("record")) : null, L10n.Msg.T("workbench.window_shared.result", "value", st)));
            var section = fw ? "Console Composer" : "Console Restore";
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.restart_console"), ok ? "Btn.Primary" : "Btn.Ghost", () => worker?.Send(new JObj { { "cmd", "finish" } })),
                                    B(L10n.Msg.T("workbench.window_shared.done"), ok ? "Btn.Ghost" : "Btn", () => { worker?.Send(new JObj { { "cmd", "quit" } }); Go(section); })));
            Show(sp, "result");
        }
    }
}
