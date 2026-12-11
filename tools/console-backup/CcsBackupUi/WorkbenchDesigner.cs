// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// HOME Designer (inside Console Composer; the same window in the standalone Workbench and when Classic Cart Studio for Windows opens it): a
// guided wizard with five steps (Theme, Pictures & Startup, Text & Colors, Layout & Folders, Review & Save), Back and Next, the controls of
// the current step only, and the actual HOME beside them, drawn by the console HOME's own program on this PC (WorkbenchDesignerPreview.cs).
// Every change goes through the one design model (CcsBackup.Compose.HomeDesign), which validates a copy before it replaces the design and
// keeps what a newer version added; the wizard shows the model's findings in short, plain sentences and keeps the model's own words in
// Technical details. A design this version can only inspect is shown, never changed, and its original file can be exported as it was
// received. The open design and its step stay while the person visits other pages; questions are the Workbench's own (Ask, Tell).
using CcsBackup.Compose;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CUnits = CcsBackup.Compose.Units;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        HomeDesign design, designOpened; string designPath; bool designDirty;
        /// <summary>the open wizard's short message (null: none) and the model's own words for its Technical details</summary>
        string designProblem, designProblemDetail;
        /// <summary>the wizard's step (0 to 4): kept with the design while the person visits other pages</summary>
        int designStep;
        /// <summary>the person's own picture files chosen in this window, per picture place, so a picture's fit can change without choosing
        /// it again; never saved (a design keeps only the fitted picture)</summary>
        readonly Dictionary<string, byte[]> designSources = new Dictionary<string, byte[]>();
        readonly Dictionary<string, string> designFits = new Dictionary<string, string>();
        /// <summary>the open wizard page's parts that change in place</summary>
        Border designNote; TextBlock designState; ScrollViewer designControls;
        /// <summary>what is typed but not added yet (a label's text, a folder's name, a credit), by its box's name, and the new folder's place
        /// (its parent folder's id; null: at the top). Kept with the open wizard, never in the design, so a step change, the page drawn again
        /// after a change, or a visit to Share or See Every Screen keeps it. Let go only by the Add that used it, by the person's own
        /// answer when leaving the page or closing the design, or when another design starts.</summary>
        readonly Dictionary<string, string> designDrafts = new Dictionary<string, string>();
        string designDraftParent;
        /// <summary>a box for text that its own Add button adds: it shows its kept draft, and what is typed in it is kept</summary>
        TextBox Pending(string name, bool ro)
        {
            var t = new TextBox { IsReadOnly = ro }; AutomationProperties.SetName(t, name);
            if (designDrafts.TryGetValue(name, out var was)) t.Text = was;
            t.TextChanged += (s, e) => { if (t.Text.Length > 0) designDrafts[name] = t.Text; else designDrafts.Remove(name); };
            return t;
        }
        /// <summary>the leave question's and the close review's words for typed text not added yet (null: none)</summary>
        internal string DesignDraftWords() => designDrafts.Values.Any(v => v.Trim().Length > 0) ? L10n.Msg.T("workbench.designer.typed_home_designer_but_did_not_add_label_folder") : null;
        void ForgetDesignDrafts() { designDrafts.Clear(); designDraftParent = null; }
        static string DesignFilter => L10n.Msg.T("workbench.designer.shared_home_designs_ccshome") + "|*.ccshome";
        static string PictureFilter => L10n.Msg.T("workbench.designer.pictures_png_jpeg") + "|*.png;*.jpg;*.jpeg";
        /// <summary>the theme a new design starts from (by its stable id, never by its place in a list): Featured Shelf</summary>
        internal const string DefaultTheme = "featured-shelf";
        static readonly string[] StepNames = { L10n.Msg.T("workbench.designer.theme"), L10n.Msg.T("workbench.designer.pictures_startup"), L10n.Msg.T("workbench.designer.text_colors_2"), L10n.Msg.T("workbench.designer.layout_folders"), L10n.Msg.T("workbench.designer.review_save") };
        const int StepTheme = 0, StepPictures = 1, StepText = 2, StepLayout = 3, StepReview = 4;

        // ------------------------------------------------------------------ the start page
        void ShowDesigner()
        {
            if (design != null) { ShowDesignEditor(); return; }
            var sp = SectionHead("HOME Designer", L10n.Msg.T("workbench.designer.design_how_ccs_home_looks_own_pictures_colors", "console", Con));
            if (designProblem != null) sp.Children.Add(ProblemNote(designProblem, designProblemDetail));
            sp.Children.Add(CardGrid(280, 2,
                ActionCard(L10n.Msg.T("workbench.designer.new_design"), L10n.Msg.T("workbench.designer.start_featured_shelf_choose_theme_like_best"), "Btn.Primary", NewDesign),
                ActionCard(L10n.Msg.T("workbench.designer.open_shared_home_design"), L10n.Msg.T("workbench.designer.keep_working_shared_home_design_file_ccshome_pc"), "Btn", OpenDesign, L10n.Msg.T("workbench.designer.open_shared_home_design_2"))));
            sp.Children.Add(T(L10n.Msg.T("workbench.designer.shared_home_design_holds_pictures_appearance"), Ty.Small, false, true, new Thickness(0, 0, 0, 10)));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back"), "Btn.Ghost", BackToSection)));
            Show(sp, "designer");
        }

        void NewDesign()
        {
            design = HomeDesign.New(L10n.Msg.T("workbench.designer.my_home"), DefaultTheme); designOpened = null; designPath = null; designDirty = false; designStep = StepTheme;
            DesignStarted();
        }

        /// <summary>a design was started or opened: its wizard opens on the first step, with nothing carried over from another design</summary>
        void DesignStarted()
        {
            designProblem = designProblemDetail = null; designSources.Clear(); designFits.Clear(); PreviewForget(); ForgetDesignDrafts();
            ShowDesignEditor();
        }

        void OpenDesign()
        {
            if (!DesignLeaveOk(L10n.Msg.T("workbench.designer.save_first"), L10n.Msg.T("workbench.designer.open_without_saving"), L10n.Msg.T("workbench.designer.open_without"))) return;
            var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.designer.open_shared_home_design"), null, DesignFilter, "home-design");
            if (chosenFile == null) return;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                var len = new FileInfo(chosenFile).Length;
                if (len > DesignProfile.MaxArchiveBytes) throw new ComposeException("design.size", L10n.Msg.T("workbench.designer.file_larger_shared_home_design", "size", CUnits.Size(DesignProfile.MaxArchiveBytes)));
                var opened = HomeDesign.Open(chosenFile);
                design = opened; designOpened = HomeDesign.Open(chosenFile); designPath = chosenFile; designDirty = false; designStep = StepTheme;
            }
            catch (Exception ex) when (ex is ComposeException || ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                design = null; designProblem = L10n.Msg.T("workbench.designer.file_could_not_opened_home_design"); designProblemDetail = ex.Message; ShowDesigner(); return;
            }
            finally { Mouse.OverrideCursor = null; }
            DesignStarted();
        }

        // ------------------------------------------------------------------ leaving and closing a design
        /// <summary>before the open design with changes that are not saved is closed or replaced on its own page (Close Design, Open a Shared
        /// HOME Design…): the Workbench's own question with Save (Save As when it has no file yet), leave without saving, or Cancel. True: go
        /// on. Closing the window asks in its one close review instead (BackupWorkspace.CloseReview, with DesignUnsavedName). Text typed but
        /// not added is named in the same one question, never in a second one: it is not part of the design, so saving does not keep
        /// it; with only such text, the question offers Keep Designing or leaving without it.</summary>
        bool DesignLeaveOk(string saveAnd, string without, string withoutTyped)
        {
            var name = DesignUnsavedName(); bool typed = DesignDraftWords() != null;
            if (name == null && !typed) return true;
            if (name == null) return Ask(L10n.Msg.T("workbench.designer.let_go_typed"), L10n.Msg.T("workbench.designer.typed_label_folder_credit_but_did_not_add_design"), new[] { L10n.Msg.T("workbench.designer.keep_designing"), withoutTyped }, 0, 0) == 1;
            var k = Ask(L10n.Msg.T("workbench.designer.save_design"), L10n.Msg.T("workbench.designer.changes_not_saved_typed_but_did_not_add_label", "typed", (typed) ? "what_you" : "empty", "name", name),
                        new[] { saveAnd, without, L10n.Msg.T("workbench.window_shared.cancel") }, 0, 2);
            if (k == 0) return SaveDesign(false);
            return k == 1;
        }

        /// <summary>the window's close review (WB-UX-20): the open design's name when it has changes that are not saved, else null</summary>
        internal string DesignUnsavedName() => design != null && designDirty && !design.InspectOnly ? (string.IsNullOrWhiteSpace(design.Name) ? L10n.Msg.T("workbench.designer.my_home") : design.Name) : null;
        /// <summary>the close review's Save &amp; Close for the design: Save (Save As when it has no file yet), without opening any page; false
        /// when the person canceled the file choice (designProblem null) or it could not be saved (designProblem says why, for the review's
        /// notice), with the design kept as it was</summary>
        internal bool SaveDesignForClose() { designProblem = designProblemDetail = null; return SaveDesign(false, true) && !designDirty; }
        /// <summary>the close review's Close Without Saving, for the design it named</summary>
        internal void DiscardDesignForClose() { designDirty = false; }

        void CloseDesign()
        {
            if (!DesignLeaveOk(L10n.Msg.T("workbench.designer.save_close"), L10n.Msg.T("workbench.designer.close_without_saving"), L10n.Msg.T("workbench.designer.close_without"))) return;
            design = designOpened = null; designPath = null; designDirty = false; designProblem = designProblemDetail = null; designStep = StepTheme;
            designSources.Clear(); designFits.Clear(); PreviewForget(); ForgetDesignDrafts();
            ShowDesigner();
        }

        /// <summary>Save, or Save As (also when the design has no file yet). A canceled file choice changes nothing. atClose (the window's close
        /// review): no page is drawn or opened and a failure is only kept in designProblem for the review's own notice; otherwise a failure
        /// is shown on the wizard's page.</summary>
        bool SaveDesign(bool saveAs, bool atClose = false)
        {
            var h = design; if (h == null || h.InspectOnly) return false;
            var path = designPath;
            if (saveAs || path == null)
            {
                var chosenFile = CcsFileDialog.SaveFile(this, L10n.Msg.T("workbench.designer.save_shared_home_design"), null, SafeFileName(h.Name ?? L10n.Msg.T("workbench.designer.my_home")) + DesignProfile.Extension, DesignFilter, true, "home-design");
                if (chosenFile == null) return false; path = chosenFile;
            }
            return SaveDesignTo(path, atClose);
        }

        /// <summary>the save itself, to the file chosen (written, read back the same, then put in place by the model)</summary>
        bool SaveDesignTo(string path, bool atClose = false)
        {
            var h = design; if (h == null || h.InspectOnly) return false;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                if (designOpened != null && h.ContentSha256 != designOpened.ContentSha256) h.NextRevision();
                h.Save(path, overwrite: true); designPath = path; designOpened = HomeDesign.Open(path); designDirty = false;
                designProblem = designProblemDetail = null;
            }
            catch (Exception ex) when (ex is ComposeException || ex is IOException || ex is UnauthorizedAccessException)
            {
                var (text, detail) = ex is ComposeException ce ? Plain(ce) : (L10n.Msg.T("workbench.designer.design_could_not_saved_choose_another_folder_try"), ex.Message);
                if (atClose) { designProblem = text; designProblemDetail = detail; }
                else SetDesignProblem(text, detail);
                return false;
            }
            finally { Mouse.OverrideCursor = null; }
            if (IsDesignPage() && !atClose) RefreshDesigner(); else UpdateDesignState();
            return true;
        }

        static string SafeFileName(string s) { foreach (var ch in System.IO.Path.GetInvalidFileNameChars()) s = s.Replace(ch, '-'); s = s.Trim().TrimEnd('.'); return s.Length == 0 ? L10n.Msg.T("workbench.designer.my_home") : s.Length > 60 ? s.Substring(0, 60) : s; }

        // ------------------------------------------------------------------ changes
        /// <summary>one change to the open design: the model validates it on a copy first. Accepted: the design is marked changed, the
        /// page follows (rebuilt, keeping the focus, or only its status) and the preview draws again. Refused: nothing changes and a short
        /// message says what to do.</summary>
        bool DesignEdit(Action change, bool rebuild = true)
        {
            if (design == null || design.InspectOnly) return false;
            try { Mouse.OverrideCursor = Cursors.Wait; change(); designDirty = true; designProblem = designProblemDetail = null; }
            catch (ComposeException ex) { var (t, d) = Plain(ex); SetDesignProblem(t, d); return false; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { SetDesignProblem(L10n.Msg.T("workbench.designer.file_could_not_used_choose_another_one"), ex.Message); return false; }
            finally { Mouse.OverrideCursor = null; }
            if (rebuild) RefreshDesigner(); else { SetDesignProblem(null, null); UpdateDesignState(); }
            RequestPreview();
            return true;
        }

        bool IsDesignPage() => (page.Content as FrameworkElement)?.Tag as string == "design-editor";

        /// <summary>the wizard again, as it is now: the same step, the focus on the control that had it and the step's controls scrolled as
        /// before (typed text not added yet comes back from designDrafts, as on every drawing of the wizard)</summary>
        void RefreshDesigner()
        {
            if (!IsDesignPage()) return;
            string focus = null;
            if (Keyboard.FocusedElement is DependencyObject f && Within(page, f)) focus = AutomationProperties.GetName(f);
            double off = designControls?.VerticalOffset ?? 0;
            ShowDesignEditor();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                designControls?.ScrollToVerticalOffset(off);
                if (!string.IsNullOrEmpty(focus)) FocusNamed(focus);
            }), DispatcherPriority.Loaded);
        }

        /// <summary>is d inside root (by the visual tree, or the logical tree for a part not laid out yet)</summary>
        static bool Within(DependencyObject root, DependencyObject d)
        {
            for (var p = d; p != null; p = (p is Visual || p is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(p) : null) ?? LogicalTreeHelper.GetParent(p)) if (p == root) return true;
            return false;
        }
        /// <summary>moves the keyboard focus to the page's control with this accessible name (the first that can take it)</summary>
        bool FocusNamed(string name)
        {
            var q = new Queue<DependencyObject>(); q.Enqueue(page);
            while (q.Count > 0)
            {
                var d = q.Dequeue();
                if (d is UIElement u && u.Focusable && u.IsEnabled && u.IsVisible && AutomationProperties.GetName(d) == name) { u.Focus(); return true; }
                int n = d is Visual ? VisualTreeHelper.GetChildrenCount(d) : 0; for (int i = 0; i < n; i++) q.Enqueue(VisualTreeHelper.GetChild(d, i));
            }
            return false;
        }

        void GoStep(int k, string focus = null)
        {
            designStep = Math.Max(0, Math.Min(StepNames.Length - 1, k)); designProblem = designProblemDetail = null;
            ShowDesignEditor();
            Dispatcher.BeginInvoke(new Action(() => { if (focus == null || !FocusNamed(focus)) FocusNamed(StepTitle(designStep)); }), DispatcherPriority.Loaded);
        }
        static string StepTitle(int i) => L10n.Msg.T("workbench.designer.step_3", "value", ((i + 1)).ToString(), "count", (StepNames.Length).ToString(), "step_names", StepNames[i]);

        // ------------------------------------------------------------------ plain words for the model's findings
        /// <summary>a refused change or file in a short sentence for the page, and the model's own words for Technical details (null when the
        /// sentence already is them)</summary>
        internal static (string text, string detail) Plain(ComposeException ex)
        {
            var c = ex.Code ?? ""; var m = ex.Message;
            switch (c)
            {
                case "image.size": case "image.dimensions": case "design.slot-bytes": case "design.slot-size": return (L10n.Msg.T("workbench.designer.picture_too_large_choose_smaller_picture"), m);
                case "image.type": return (L10n.Msg.T("workbench.designer.choose_png_jpeg_picture"), m);
                case "image.animated": return (L10n.Msg.T("workbench.designer.choose_still_picture_moving_pictures_cannot_used"), m);
                case "design.contrast": return (L10n.Msg.T("workbench.designer.text_color_too_close_panel_color_read_choose"), m);
                case "design.layout-place": return (m.StartsWith("That place cannot be used: ", StringComparison.Ordinal) ? L10n.Msg.T("workbench.designer.cannot_go", "substring", m.Substring(27)) : m, null);
                case "design.folder-parent": return (m.StartsWith("Move or remove", StringComparison.Ordinal) ? m : L10n.Msg.T("workbench.designer.folder_not_design"), m.StartsWith("Move or remove", StringComparison.Ordinal) ? null : m);
                case "design.inspect-only": return (L10n.Msg.T("workbench.designer.design_made_newer_version_classic_cart_studio_3"), null);
                case "design.length": return (L10n.Msg.T("workbench.designer.text_too_long_use_fewer_words"), m);
                case "design.url": return (L10n.Msg.T("workbench.designer.text_cannot_hold_web_file_link"), m);
                case "design.path": return (L10n.Msg.T("workbench.designer.text_cannot_hold_file_folder_location"), m);
                case "design.markup": return (L10n.Msg.T("workbench.designer.use_plain_text_only"), m);
                case "design.console-id": case "design.fingerprint": return (L10n.Msg.T("workbench.designer.text_looks_like_consoles_identity_files_code_use"), m);
                case "design.control": case "design.encoding": return (L10n.Msg.T("workbench.designer.text_character_cannot_used"), m);
                case "design.bounds": return (L10n.Msg.T("workbench.designer.design_cannot_hold_more_these"), m);
                case "design.exists": return (L10n.Msg.T("workbench.designer.file_name_already_choose_another_name"), null);
                case "design.size": case "zip.too-large": return (L10n.Msg.T("workbench.designer.file_too_large_home_design"), m);
            }
            if (c.StartsWith("image.", StringComparison.Ordinal)) return (L10n.Msg.T("workbench.designer.picture_could_not_read_choose_another_picture"), m);
            if (c.StartsWith("design.layout", StringComparison.Ordinal)) return (L10n.Msg.T("workbench.designer.does_not_fit_screen_make_smaller_move"), m);
            if (c == "design.type" && m.EndsWith(" is empty.", StringComparison.Ordinal)) return (L10n.Msg.T("workbench.designer.give_name"), m);
            if (c == "design.type" && !m.StartsWith("This HOME design", StringComparison.Ordinal)) return (m, null);   // the wizard's own (Use whole numbers ...)
            return (L10n.Msg.T("workbench.designer.change_could_not_made"), m);
        }

        /// <summary>why a design cannot go on a console (HomeDesign.Unsupported), each in a short sentence; the model's words go in Technical details</summary>
        internal static List<string> PlainIssues(IEnumerable<string> unsupported)
        {
            var l = new List<string>();
            foreach (var u in unsupported ?? Enumerable.Empty<string>())
            {
                string s;
                if (u.StartsWith("Memory:", StringComparison.Ordinal) || u.Contains("decoding")) s = L10n.Msg.T("workbench.designer.these_pictures_too_large_choose_smaller_pictures");
                else if (u.Contains("accent_color") && u.Contains("too light")) s = L10n.Msg.T("workbench.designer.highlight_color_too_light_homes_white_lettering");
                else if (u.StartsWith("appearance.title_font", StringComparison.Ordinal)) s = L10n.Msg.T("workbench.designer.title_font_too_large_homes_menus_choose_smaller");
                else if (u.StartsWith("appearance.text_font", StringComparison.Ordinal)) s = L10n.Msg.T("workbench.designer.text_font_does_not_fit_homes_menus_choose");
                else if (u.StartsWith("layout: moving the HOME's controls needs", StringComparison.Ordinal)) s = L10n.Msg.T("workbench.designer.move_homes_controls_choose_own_home_background");
                else if (u.StartsWith("layout:", StringComparison.Ordinal)) s = L10n.Msg.T("workbench.designer.some_homes_controls_places_theme_cannot_show_put");
                else if (u.Contains("newer HOME design format") || u.Contains("capability this version does not have")) s = L10n.Msg.T("workbench.designer.design_made_newer_version_classic_cart_studio");
                else if (u.Contains("another screen profile")) s = L10n.Msg.T("workbench.designer.design_made_different_screen");
                else s = L10n.Msg.T("workbench.designer.design_uses_something_version_workbench_does_not");
                if (!l.Contains(s)) l.Add(s);
            }
            return l;
        }

        /// <summary>a short message with the model's own words in Technical details under it</summary>
        StackPanel ProblemContent(string text, string detail)
        {
            var sp = new StackPanel(); sp.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 19 });
            if (!string.IsNullOrEmpty(detail)) { var d = Details(L10n.Msg.T("workbench.window_shared.technical_details"), detail); if (d != null) { d.Margin = new Thickness(-6, 4, 0, -6); sp.Children.Add(d); } }
            return sp;
        }
        Border ProblemNote(string text, string detail) { var n = Note("", "bad"); n.Child = ProblemContent(text, detail); return n; }

        /// <summary>the wizard's message in place (null: none), without rebuilding the page</summary>
        void SetDesignProblem(string text, string detail)
        {
            designProblem = text; designProblemDetail = detail;
            if (designNote == null || !IsDesignPage()) { if (IsDesignPage()) RefreshDesigner(); return; }
            if (text == null) { designNote.Visibility = Visibility.Collapsed; designNote.Child = null; return; }
            designNote.Child = ProblemContent(text, detail); designNote.Visibility = Visibility.Visible;
            AutomationProperties.SetName(designNote, text);
            try { System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(designNote)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged); } catch (Exception) { }
        }

        string DesignStateText()
        {
            var h = design; if (h == null) return "";
            var name = string.IsNullOrWhiteSpace(h.Name) ? L10n.Msg.T("workbench.designer.my_home") : h.Name;
            if (h.InspectOnly) return L10n.Msg.T("workbench.designer.looked_not_changed", "name", name);
            return L10n.Msg.T("workbench.designer.design_state_line", "state", designPath == null ? (designDirty ? "not_saved" : "new") : designDirty ? "changed" : "saved", "name", name, "file", designPath == null ? "" : Path.GetFileName(designPath));
        }
        void UpdateDesignState() { if (designState != null) designState.Text = DesignStateText(); }

        // ------------------------------------------------------------------ the wizard page
        void ShowDesignEditor()
        {
            var h = design; if (h == null) { ShowDesigner(); return; }
            bool ro = h.InspectOnly;
            designStep = Math.Max(0, Math.Min(StepNames.Length - 1, designStep));

            // the head: title, the design's name and state, the steps, a message
            var head = new StackPanel();
            var top = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 2) };
            designState = NoTerms(new TextBlock { Text = DesignStateText(), FontSize = Ty.Small, Foreground = Res<Brush>("B.Muted"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 4, 0, 0) });
            DockPanel.SetDock(designState, Dock.Right); designState.HorizontalAlignment = HorizontalAlignment.Right; designState.MaxWidth = 420;
            top.Children.Add(designState);
            var title = PageTitle("HOME Designer"); title.Margin = new Thickness(0, 0, 0, 4); top.Children.Add(title);
            head.Children.Add(top);
            head.Children.Add(StepBar());
            if (ro) head.Children.Add(Note(L10n.Msg.T("workbench.designer.design_made_newer_version_classic_cart_studio_2"), "warn"));
            designNote = Note("", "bad"); designNote.Child = null; designNote.Visibility = Visibility.Collapsed; designNote.Margin = new Thickness(0, 0, 0, 8);
            AutomationProperties.SetLiveSetting(designNote, AutomationLiveSetting.Polite);
            if (designProblem != null) { designNote.Child = ProblemContent(designProblem, designProblemDetail); designNote.Visibility = Visibility.Visible; }
            head.Children.Add(designNote);

            // the step's own controls, and the preview
            var controls = new StackPanel { Margin = new Thickness(0, 0, 12, 12) };
            switch (designStep)
            {
                case StepTheme: ThemeStep(controls, h, ro); break;
                case StepPictures: PicturesStep(controls, h, ro); break;
                case StepText: TextStep(controls, h, ro); break;
                case StepLayout: LayoutStep(controls, h, ro); break;
                default: ReviewStep(controls, h, ro); break;
            }
            var preview = PreviewPanel(designStep);

            // the foot: Back, Next and Close Design
            var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
            var back = B(L10n.Msg.T("workbench.window_shared.back"), "Btn", () => GoStep(designStep - 1, L10n.Msg.T("workbench.window_shared.back")), designStep > 0); back.Margin = new Thickness(0, 0, 10, 0); foot.Children.Add(back);
            if (designStep < StepNames.Length - 1) { var next = B(L10n.Msg.T("workbench.designer.next", "design_step", StepNames[designStep + 1]), "Btn.Primary", () => GoStep(designStep + 1, L10n.Msg.T("workbench.designer.next", "design_step", StepNames[Math.Min(StepNames.Length - 1, designStep + 2)]))); next.Margin = new Thickness(0); foot.Children.Add(next); }
            var close = B(L10n.Msg.T("workbench.designer.close_design"), "Btn.Ghost", CloseDesign); close.Margin = new Thickness(0, 0, 0, 0); DockPanel.SetDock(close, Dock.Right); close.HorizontalAlignment = HorizontalAlignment.Right; foot.Children.Add(close);
            var footLine = new StackPanel(); footLine.Children.Add(new Border { Height = 1, Background = Res<Brush>("B.Line") }); footLine.Children.Add(foot);

            // wide: the controls and the preview side by side, the preview always in view; narrow: the preview above the controls
            var root = new Grid(); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition()); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.Children.Add(head);
            bool wide = DesignWide();
            designControls = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            FrameworkElement body;
            if (wide)
            {
                var g = new Grid { Margin = new Thickness(0, 4, 0, 0) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star), MaxWidth = 760 });
                designControls.Content = controls; g.Children.Add(designControls);
                var pv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = preview, Margin = new Thickness(12, 0, 0, 0) };
                Grid.SetColumn(pv, 1); g.Children.Add(pv);
                body = g;
            }
            else
            {
                var sp = new StackPanel(); preview.Margin = new Thickness(0, 0, 0, 16); sp.Children.Add(preview); sp.Children.Add(controls);
                designControls.Content = sp; body = designControls;
            }
            Grid.SetRow(body, 1); root.Children.Add(body);
            Grid.SetRow(footLine, 2); root.Children.Add(footLine);
            Show(root, "design-editor");
            // another page may be opened: the design stays open with its changes (the close review names it); only typed text that was not
            // added yet is let go by leaving, so leaving asks about that alone, and Leave Without It lets it go (Stay keeps it)
            LeaveGuard(DesignDraftWords,
                       L10n.Msg.T("workbench.designer.typed_label_folder_credit_home_designer_but_did"),
                       ForgetDesignDrafts, L10n.Msg.T("workbench.designer.leave_without_adding"));
            PinToViewport(root, wide);
            RequestPreview();
        }

        /// <summary>side by side when the page is wide enough for both (the window's default size and larger)</summary>
        bool DesignWide() { double w = page.ActualWidth > 0 ? page.ActualWidth : scroller?.ViewportWidth ?? 0; return w <= 0 || w >= 760; }

        /// <summary>the wizard fills the page column's height, so its head, its foot and (when wide) the preview stay in view while the step's
        /// controls scroll; at a very low window height the whole page scrolls instead. Crossing the wide/narrow width rebuilds it.</summary>
        void PinToViewport(Grid root, bool wide)
        {
            if (scroller == null) return;
            void Fit() { if (page.Content != root) return; var vh = scroller.ViewportHeight; root.Height = vh >= 300 ? Math.Floor(vh) : double.NaN; }
            ScrollChangedEventHandler handler = null;
            handler = (s, e) =>
            {
                if (page.Content != root) { scroller.ScrollChanged -= handler; return; }
                if (e.ViewportHeightChange != 0) Fit();
                if (e.ViewportWidthChange != 0 && DesignWide() != wide) { scroller.ScrollChanged -= handler; Dispatcher.BeginInvoke(new Action(RefreshDesigner), DispatcherPriority.Background); }
            };
            scroller.ScrollChanged += handler;
            Fit(); root.Loaded += (s, e) => Fit();
        }

        UIElement StepBar()
        {
            var wp = new WrapPanel { Margin = new Thickness(-6, 2, 0, 8) };
            AutomationProperties.SetName(wp, L10n.Msg.T("workbench.designer.steps"));
            for (int i = 0; i < StepNames.Length; i++)
            {
                int k = i; bool cur = i == designStep;
                var num = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), BorderBrush = Res<Brush>(cur ? "B.Red" : "B.Line2"), Background = cur ? Res<Brush>("B.Red") : Brushes.Transparent,
                                       Child = new TextBlock { Text = (i + 1).ToString(En), FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = cur ? Brushes.White : Res<Brush>("B.Ink2") } };
                var label = new TextBlock { Text = StepNames[i], FontSize = Ty.Text, FontWeight = cur ? FontWeights.SemiBold : FontWeights.Normal, Foreground = Res<Brush>(cur ? "B.Ink" : "B.Ink2"), Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
                var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(num); row.Children.Add(label);
                if (i >= StepPictures && i <= StepLayout) row.Children.Add(new TextBlock { Text = L10n.Msg.T("workbench.designer.optional"), FontSize = Ty.Fine, Foreground = Res<Brush>("B.Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 2, 0) });
                var b = new Button { Style = Res<Style>("Wb.Row"), Content = row, Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(0) };
                AutomationProperties.SetName(b, L10n.Msg.T("workbench.designer.step", "cur", (cur) ? "step" : "empty", "step_title", StepTitle(i)));
                if (cur) AutomationProperties.SetItemStatus(b, L10n.Msg.T("workbench.designer.step_2"));
                b.Click += (s, e) => GoStep(k);
                wp.Children.Add(b);
            }
            return wp;
        }

        /// <summary>a step's heading and its one short sentence; the heading is named for the step so the keyboard focus can land on it</summary>
        void StepHead(StackPanel sp, string title, string text, bool first = true)
        {
            var t = new TextBlock { Text = title, FontSize = Ty.Heading, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, first ? 2 : 18, 0, text == null ? 8 : 3) };
            if (first) { t.Focusable = true; t.FocusVisualStyle = null; AutomationProperties.SetName(t, StepTitle(designStep)); KeyboardNavigation.SetIsTabStop(t, false); }
            sp.Children.Add(t);
            if (text != null) sp.Children.Add(T(text, Ty.Small, false, true, new Thickness(0, 0, 0, 10)));
        }

        // ------------------------------------------------------------------ step 1: theme
        void ThemeStep(StackPanel sp, HomeDesign h, bool ro)
        {
            StepHead(sp, L10n.Msg.T("workbench.designer.choose_theme"), L10n.Msg.T("workbench.designer.each_theme_arranges_home_own_way_pictures_colors"));
            var grid = new CardPanel { MinItemWidth = 150, MaxColumns = 2, Gap = 12, Margin = new Thickness(0, 0, 0, 8) };
            foreach (var t in new[] { DefaultTheme }.Concat(DesignProfile.Themes.Where(x => x != DefaultTheme)))
            {
                var ex = ThemeExamples().FirstOrDefault(x => x.Theme == t); var pic = ThemePicture(ex, true);
                var body = new StackPanel();
                body.Children.Add(new TextBlock { Text = ThemeName(t), FontSize = Ty.Body, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
                if (pic != null) { var im = new Image { Source = pic, Stretch = Stretch.Uniform, MaxHeight = 140, HorizontalAlignment = HorizontalAlignment.Left }; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality); body.Children.Add(new Border { CornerRadius = new CornerRadius(4), ClipToBounds = true, Child = im }); }
                var rb = new RadioButton { GroupName = "design-theme", Content = body, IsChecked = t == h.BaseTheme, IsEnabled = !ro, VerticalContentAlignment = VerticalAlignment.Top };
                AutomationProperties.SetName(rb, ThemeName(t));
                var card = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Padding = new Thickness(10), Background = Res<Brush>("B.Surface"), BorderBrush = Res<Brush>(t == h.BaseTheme ? "B.Red" : "B.Line"), Child = rb };
                var tt = t; rb.Checked += (s, e) => { if (design != null && design.BaseTheme != tt) DesignEdit(() => design.SetBaseTheme(tt)); };
                grid.Children.Add(card);
            }
            sp.Children.Add(grid);
            sp.Children.Add(T(L10n.Msg.T("workbench.designer.small_pictures_examples_each_theme_filled_games"), Ty.Small, false, true));
        }

        // ------------------------------------------------------------------ step 2: pictures and startup
        static readonly Dictionary<string, (string title, string what)> PictureText = new Dictionary<string, (string, string)>
        {
            ["scene"] = (L10n.Msg.T("workbench.designer.home_background"), L10n.Msg.T("workbench.designer.fills_screen_behind_home")),
            ["details-backdrop"] = (L10n.Msg.T("workbench.designer.game_details_background"), L10n.Msg.T("workbench.designer.behind_games_details_game_details_screen")),
            ["plate"] = (L10n.Msg.T("workbench.designer.frame"), L10n.Msg.T("workbench.designer.drawn_over_background_under_homes_controls_clear")),
            ["icon-games"] = (L10n.Msg.T("workbench.designer.all_games_icon"), null), ["icon-folder"] = (L10n.Msg.T("workbench.designer.folder_icon"), null), ["icon-star"] = (L10n.Msg.T("workbench.designer.favorites_icon"), null), ["icon-clock"] = (L10n.Msg.T("workbench.designer.recently_played_icon"), null), ["icon-gear"] = (L10n.Msg.T("workbench.designer.settings_icon"), null),
        };
        static string PictureTitle(string slot) => PictureText.TryGetValue(slot, out var p) ? p.title : Cap(DesignProfile.Slots.TryGetValue(slot, out var r) ? r.Text : slot);

        void PicturesStep(StackPanel sp, HomeDesign h, bool ro)
        {
            StepHead(sp, L10n.Msg.T("workbench.designer.pictures"), L10n.Msg.T("workbench.designer.use_pictures_own_keep_themes_each_picture_fitted"));
            var theme = h.BaseTheme;
            foreach (var slot in new[] { "scene", "details-backdrop", "plate" }.Where(s => DesignProfile.ThemeDraws(theme, s) || h.ImageFor(s) != null)) sp.Children.Add(PictureRow(h, slot, ro));
            var icons = DesignProfile.SlotIds.Where(s => s.StartsWith("icon-", StringComparison.Ordinal) && (DesignProfile.ThemeDraws(theme, s) || h.ImageFor(s) != null)).ToList();
            if (icons.Count > 0)
            {
                var ip = new StackPanel(); foreach (var s in icons) ip.Children.Add(PictureRow(h, s, ro));
                sp.Children.Add(Disclosure(L10n.Msg.T("workbench.designer.icons", "count", (icons.Count).ToString()), ip, icons.Any(s => h.ImageFor(s) != null)));
            }

            StepHead(sp, L10n.Msg.T("workbench.designer.startup_picture"), L10n.Msg.T("workbench.designer.console_shows_while_ccs_home_starts"), false);
            var st = h.Document["startup"] as JObj; var mode = st?["mode"] as string ?? "random";
            var random = new RadioButton { GroupName = "design-startup", Content = L10n.Msg.T("workbench.designer.different_built_picture_each_time"), IsChecked = mode == "random", IsEnabled = !ro, Margin = new Thickness(0, 2, 0, 6) };
            random.Checked += (s, e) => { if (mode != "random") DesignEdit(() => design.SetStartup("random")); };
            sp.Children.Add(random);
            var same = new RadioButton { GroupName = "design-startup", Content = L10n.Msg.T("workbench.designer.same_built_picture_every_time"), IsChecked = mode == "builtin", IsEnabled = !ro, Margin = new Thickness(0, 2, 0, 4) };
            var builtin = new ComboBox { IsEnabled = !ro, MaxWidth = 280, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(26, 0, 0, 8) };
            foreach (var b0 in DesignProfile.StartupBuiltins) builtin.Items.Add(new ComboBoxItem { Content = StartupName(b0), Tag = b0, IsSelected = b0 == st?["builtin"] as string });
            if (builtin.SelectedIndex < 0) builtin.SelectedIndex = 0;
            AutomationProperties.SetName(builtin, L10n.Msg.T("workbench.designer.built_startup_picture"));
            same.Checked += (s, e) => { if (mode != "builtin") DesignEdit(() => design.SetStartup("builtin", (string)((ComboBoxItem)builtin.SelectedItem).Tag)); };
            builtin.SelectionChanged += (s, e) => { var id = (builtin.SelectedItem as ComboBoxItem)?.Tag as string; if (id != null && (mode != "builtin" || id != st?["builtin"] as string)) DesignEdit(() => design.SetStartup("builtin", id)); };
            sp.Children.Add(same); sp.Children.Add(builtin);
            var own = new RadioButton { GroupName = "design-startup", Content = L10n.Msg.T("workbench.designer.picture_own"), IsChecked = mode == "image", IsEnabled = !ro, Margin = new Thickness(0, 2, 0, 4) };
            own.Checked += (s, e) => { if (mode != "image") { if (!PickPicture("startup", DesignProfile.Slots["startup"], bytes => design.SetStartup("image", null, bytes))) RefreshDesigner(); } };
            sp.Children.Add(own);
            if (mode == "image")
            {
                var g = new StackPanel { Margin = new Thickness(26, 0, 0, 6) };
                if (st["image"] is string ss && h.Images.TryGetValue(ss, out var sb)) g.Children.Add(PictureFrame(Thumb(sb, 240, 135)));
                var row = new WrapPanel(); row.Children.Add(Small(L10n.Msg.T("workbench.designer.choose_another"), () => PickPicture("startup", DesignProfile.Slots["startup"], bytes => design.SetStartup("image", null, bytes)), !ro, L10n.Msg.T("workbench.designer.choose_another_startup_picture")));
                g.Children.Add(row); var fit = FitChoice("startup", DesignProfile.Slots["startup"], bytes => design.SetStartup("image", null, bytes), ro); if (fit != null) g.Children.Add(fit);
                sp.Children.Add(g);
            }
        }

        UIElement PictureRow(HomeDesign h, string slot, bool ro)
        {
            var rule = DesignProfile.Slots[slot]; var title = PictureTitle(slot); var what = PictureText.TryGetValue(slot, out var pt) ? pt.what : null;
            var sha = h.ImageFor(slot); bool mine = sha != null && h.Images.ContainsKey(sha);
            var g = new Grid { Margin = new Thickness(0, 0, 0, 12) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            bool icon = slot.StartsWith("icon-", StringComparison.Ordinal);
            UIElement pic = mine ? PictureFrame(Thumb(h.Images[sha], icon ? 56 : 128, icon ? 56 : 72))
                                 : new Border { Width = icon ? 56 : 128, Height = icon ? 56 : 72, CornerRadius = new CornerRadius(6), BorderBrush = Res<Brush>("B.Line2"), BorderThickness = new Thickness(1), Background = Res<Brush>("B.Surface2"),
                                                Child = new TextBlock { Text = L10n.Msg.T("workbench.designer.themes_own"), FontSize = Ty.Fine, Foreground = Res<Brush>("B.Muted"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6) } };
            ((FrameworkElement)pic).VerticalAlignment = VerticalAlignment.Top; ((FrameworkElement)pic).Margin = new Thickness(0, 2, 14, 0); g.Children.Add(pic);
            var info = new StackPanel(); Grid.SetColumn(info, 1); g.Children.Add(info);
            info.Children.Add(new TextBlock { Text = title, FontSize = Ty.Body, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (what != null) info.Children.Add(T(what, Ty.Small, false, true, new Thickness(0, 2, 0, 2)));
            if (!DesignProfile.ThemeDraws(h.BaseTheme, slot)) info.Children.Add(T(L10n.Msg.T("workbench.designer.does_not_show_picture", "theme_name", ThemeName(h.BaseTheme)), Ty.Small, false, true, new Thickness(0, 2, 0, 2)));
            var row = new WrapPanel();
            row.Children.Add(Small(mine ? L10n.Msg.T("workbench.designer.choose_another") : L10n.Msg.T("workbench.designer.choose"), () => PickPicture(slot, rule, bytes => design.SetSlot(slot, bytes)), !ro, L10n.Msg.T("workbench.designer.choose_picture", "title", title)));
            if (mine) row.Children.Add(Small(L10n.Msg.T("workbench.designer.use_themes_own"), () => DesignEdit(() => { design.SetSlot(slot, null); designSources.Remove(slot); }), !ro, L10n.Msg.T("workbench.designer.use_themes_own_2", "title", title)));
            var orig = designOpened?.ImageFor(slot);
            if (designOpened != null && orig != sha) row.Children.Add(Small(L10n.Msg.T("workbench.designer.undo_my_change"), () => DesignEdit(() => { design.SetSlot(slot, orig == null ? null : designOpened.Images[orig]); designSources.Remove(slot); }), !ro,L10n.Msg.T("workbench.designer.undo_my_change_2", "title", title)));
            info.Children.Add(row);
            if (mine) { var fit = FitChoice(slot, rule, bytes => design.SetSlot(slot, bytes), ro); if (fit != null) info.Children.Add(fit); }
            return g;
        }

        /// <summary>how a picture fills a place of an exact size: the whole place (its edges trimmed when the shapes differ) or all of the
        /// picture (with bars). Offered for a picture chosen in this window (its file is still at hand).</summary>
        UIElement FitChoice(string key, ImageSlotRule rule, Action<byte[]> use, bool ro)
        {
            if (!rule.Exact || !designSources.TryGetValue(key, out var src)) return null;
            var cur = designFits.TryGetValue(key, out var f) ? f : "cover";
            var sp = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            sp.Children.Add(T(L10n.Msg.T("workbench.designer.fit"), Ty.Small, true, true, new Thickness(0, 0, 0, 2)));
            foreach (var (id, text) in new[] { ("cover", L10n.Msg.T("workbench.designer.fill_space_edges_may_trimmed")), ("contain", L10n.Msg.T("workbench.designer.show_all_picture_bars_where_needed")) })
            {
                var rb = new RadioButton { GroupName = "fit-" + key, Content = text, IsChecked = cur == id, IsEnabled = !ro, Margin = new Thickness(0, 1, 0, 1) };
                AutomationProperties.SetName(rb, text + ", " + PictureTitleFor(key));
                var fid = id; rb.Checked += (s, e) => { if (designFits.TryGetValue(key, out var was) ? was == fid : fid == "cover") return; if (DesignEdit(() => use(ImageNormalizer.Normalize(src, rule, fid)))) designFits[key] = fid; };
                sp.Children.Add(rb);
            }
            return sp;
        }
        static string PictureTitleFor(string key) => key == "startup" ? L10n.Msg.T("workbench.designer.startup_picture_2") : PictureTitle(key);

        /// <summary>a picture of the person's own for a place: Workbench's file dialog, then the picture is fitted (filling the place first;
        /// the Fit choice beside it can show all of it instead). False when nothing was chosen or the picture was refused.</summary>
        bool PickPicture(string key, ImageSlotRule rule, Action<byte[]> use)
        {
            var chosenFile = CcsFileDialog.OpenFile(this, L10n.Msg.T("workbench.designer.choose_picture_png_jpeg", "picture_title_for", PictureTitleFor(key)), null, PictureFilter, "home-picture");
            if (chosenFile == null) return false;
            byte[] src;
            try { var fi = new FileInfo(chosenFile); if (fi.Length > ImageRules.ImportMaxBytes) { SetDesignProblem(L10n.Msg.T("workbench.designer.picture_too_large_choose_smaller_picture"), L10n.Msg.T("workbench.designer.file_most_used", "size", CUnits.Size(fi.Length), "size_2", CUnits.Size(ImageRules.ImportMaxBytes))); return false; } src = File.ReadAllBytes(chosenFile); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { SetDesignProblem(L10n.Msg.T("workbench.designer.file_could_not_read_choose_another_one"), ex.Message); return false; }
            if (!DesignEdit(() => use(ImageNormalizer.Normalize(src, rule, "cover")), false)) return false;
            if (rule.Exact) { designSources[key] = src; designFits[key] = "cover"; }
            RefreshDesigner();
            return true;
        }

        // ------------------------------------------------------------------ step 3: text and colors
        static readonly (string hex, string name)[] TextColors = { ("#e9e7e1", L10n.Msg.T("workbench.designer.warm_white")), ("#ffffff", L10n.Msg.T("workbench.designer.white")), ("#fde68a", L10n.Msg.T("workbench.designer.pale_gold")), ("#bfdbfe", L10n.Msg.T("workbench.designer.pale_blue")), ("#bbf7d0", L10n.Msg.T("workbench.designer.pale_green")), ("#fbcfe8", L10n.Msg.T("workbench.designer.pale_pink")) };
        static readonly (string hex, string name)[] AccentColors = { ("#e4000f", L10n.Msg.T("workbench.designer.red")), ("#b3001b", L10n.Msg.T("workbench.designer.dark_red")), ("#c2410c", L10n.Msg.T("workbench.designer.orange")), ("#a16207", L10n.Msg.T("workbench.designer.gold")), ("#15803d", L10n.Msg.T("workbench.designer.green")), ("#0f766e", L10n.Msg.T("workbench.designer.teal")), ("#1d4ed8", L10n.Msg.T("workbench.designer.blue")), ("#6d28d9", L10n.Msg.T("workbench.designer.purple")), ("#be185d", L10n.Msg.T("workbench.designer.pink")), ("#374151", L10n.Msg.T("workbench.designer.gray")) };
        static readonly (string hex, string name)[] PanelColors = { ("#111115", L10n.Msg.T("workbench.designer.near_black")), ("#000000", L10n.Msg.T("workbench.designer.black")), ("#1e293b", L10n.Msg.T("workbench.designer.slate")), ("#3b0a0a", L10n.Msg.T("workbench.designer.dark_red")), ("#052e16", L10n.Msg.T("workbench.designer.dark_green")), ("#2e1065", L10n.Msg.T("workbench.designer.dark_purple")), ("#334155", L10n.Msg.T("workbench.designer.gray")) };
        DispatcherTimer opacityTimer;

        void TextStep(StackPanel sp, HomeDesign h, bool ro)
        {
            StepHead(sp, L10n.Msg.T("workbench.designer.colors"), L10n.Msg.T("workbench.designer.colors_homes_menus_panels_start_menu_settings"));
            var ap = h.Document["appearance"] as JObj ?? new JObj();
            sp.Children.Add(ColorRow(L10n.Msg.T("workbench.designer.text_color_2"), "text_color", TextColors, ap, ro));
            sp.Children.Add(ColorRow(L10n.Msg.T("workbench.designer.highlight_color_2"), "accent_color", AccentColors, ap, ro, L10n.Msg.T("workbench.designer.behind_chosen_menu_row_buttons_under_white")));
            sp.Children.Add(ColorRow(L10n.Msg.T("workbench.designer.panel_color_2"), "panel_color", PanelColors, ap, ro));
            var op = new Slider { Minimum = 0, Maximum = 100, Value = ap["panel_opacity"] is long o ? o : 100, IsSnapToTickEnabled = true, TickFrequency = 5, SmallChange = 5, LargeChange = 10, IsEnabled = !ro, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 320 };
            AutomationProperties.SetName(op, L10n.Msg.T("workbench.designer.how_solid_panels"));
            var opText = T(((int)op.Value) + "%", 13, false, false, new Thickness(10, 0, 0, 0)); opText.VerticalAlignment = VerticalAlignment.Center;
            op.ValueChanged += (s, e) =>
            {
                opText.Text = ((int)op.Value) + "%";
                if (opacityTimer == null) { opacityTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }; opacityTimer.Tick += (s2, e2) => { opacityTimer.Stop(); (opacityTimer.Tag as Action)?.Invoke(); }; }
                opacityTimer.Stop(); var v = (int)op.Value; opacityTimer.Tag = (Action)(() => { var a2 = design?.Document["appearance"] as JObj; if (design != null && (a2?["panel_opacity"] is long cur ? cur : -1) != v) DesignEdit(() => design.SetAppearance("panel_opacity", v), false); }); opacityTimer.Start();
            };
            var opRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) }; DockPanel.SetDock(opText, Dock.Right); opRow.Children.Add(opText); opRow.Children.Add(op);
            sp.Children.Add(T(L10n.Msg.T("workbench.designer.how_solid_panels"), Ty.Small, false, true, new Thickness(0, 6, 0, 2))); sp.Children.Add(new Border { MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left, Child = opRow });

            StepHead(sp, L10n.Msg.T("workbench.designer.lettering"), L10n.Msg.T("workbench.designer.homes_own_fonts_menu_titles_menu_text"), false);
            foreach (var (k, label) in new[] { ("title_font", L10n.Msg.T("workbench.designer.title_font_2")), ("text_font", L10n.Msg.T("workbench.designer.text_font_2")) })
            {
                var cb = new ComboBox { IsEnabled = !ro, MaxWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
                foreach (var f in DesignProfile.Fonts.Where(f => k == "title_font" ? DesignProfile.FontPx(f) <= DesignProfile.MaxMenuTitlePx : DesignProfile.FontPx(f) >= DesignProfile.MinMenuTextPx && DesignProfile.FontPx(f) <= DesignProfile.MaxMenuTextPx))
                    cb.Items.Add(new ComboBoxItem { Content = FontName(f), Tag = f, IsSelected = f == ap[k] as string });
                var kk = k; cb.SelectionChanged += (s, e) => { var v = (cb.SelectedItem as ComboBoxItem)?.Tag as string; if (v != null && v != (design?.Document["appearance"] as JObj)?[kk] as string) DesignEdit(() => design.SetAppearance(kk, v), false); };
                sp.Children.Add(Field(label, cb, null, 340));
            }

            StepHead(sp, L10n.Msg.T("workbench.designer.home_settings"), null, false);
            var se = h.Document["settings"] as JObj ?? new JObj();
            foreach (var (k, label) in new[] { ("music", L10n.Msg.T("workbench.designer.play_home_music")), ("hints", L10n.Msg.T("workbench.designer.show_button_hints")), ("reduced_motion", L10n.Msg.T("workbench.designer.less_motion")) })
            {
                var cb = new CheckBox { Content = label, IsChecked = se[k] is bool bv && bv, IsEnabled = !ro, Margin = new Thickness(0, 2, 0, 4) };
                var kk = k; cb.Click += (s0, e0) => DesignEdit(() => design.SetSetting(kk, cb.IsChecked == true), false); sp.Children.Add(cb);
            }
        }

        /// <summary>a color's name for messages: the preset's name and code, or "your color #rrggbb"</summary>
        static string ColorName(string key, string hex)
        {
            var list = key == "text_color" ? TextColors : key == "accent_color" ? AccentColors : PanelColors;
            var p = list.FirstOrDefault(x => x.hex == hex);
            return p.name != null ? p.name + " (" + hex + ")" : L10n.Msg.T("workbench.designer.color", "hex", hex);
        }

        /// <summary>WB-UX-25: a color chosen for text, highlight or panels is used when the console HOME can show it readably (the design's
        /// own contrast rules, checked here first so the message can say which color stays); otherwise nothing changes, and the message says
        /// why and which color is still in use. True when it was used.</summary>
        bool UseColor(string label, string key, string v)
        {
            var a = design?.Document["appearance"] as JObj; string Cur(string k) => (a?[k] as string ?? "").ToLowerInvariant();
            string why = null; double c = 0;
            if (key == "accent_color" && (c = HomeDesign.Contrast(v, "#ffffff")) < 4.5) why = L10n.Msg.T("workbench.designer.highlight_color_too_light_white_lettering_home");
            else if (key == "text_color" && Cur("panel_color").Length == 7 && (c = HomeDesign.Contrast(v, Cur("panel_color"))) < 4.5) why = L10n.Msg.T("workbench.designer.text_color_too_close_panel_color_read");
            else if (key == "panel_color" && Cur("text_color").Length == 7 && (c = HomeDesign.Contrast(Cur("text_color"), v)) < 4.5) why = L10n.Msg.T("workbench.designer.panel_color_too_close_text_color_read");
            if (why != null)
            {
                SetDesignProblem(L10n.Msg.T("workbench.designer.not_used_still", "why", why, "label", label.ToLowerInvariant(), "color_name", ColorName(key, Cur(key))), L10n.Msg.T("workbench.designer.not_used_contrast_1_least_4_5_1", "value", v, "value_2", c.ToString("0.0", En)));
                return false;
            }
            return DesignEdit(() => design.SetAppearance(key, v));
        }

        UIElement ColorRow(string label, string key, (string hex, string name)[] presets, JObj ap, bool ro, string what = null)
        {
            var cur = (ap[key] as string ?? "").ToLowerInvariant();
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(new TextBlock { Text = label, FontSize = Ty.Text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, what == null ? 4 : 1) });
            if (what != null) sp.Children.Add(T(what, Ty.Small, false, true, new Thickness(0, 0, 0, 4)));
            var row = new WrapPanel();
            var all = presets.ToList(); if (cur.Length == 7 && !all.Any(p => p.hex == cur)) all.Add((cur, L10n.Msg.T("workbench.designer.color_2", "cur", cur)));
            foreach (var (hex, name) in all)
            {
                bool on = hex == cur;
                var sw = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(4), Background = Hex(hex), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
                var ring = new Border { Padding = new Thickness(2), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2), BorderBrush = on ? Res<Brush>("B.Ink") : Brushes.Transparent, Child = sw };
                var b = new Button { Style = Res<Style>("Wb.Plain"), Content = ring, Margin = new Thickness(0, 0, 4, 4), IsEnabled = !ro, ToolTip = name };
                AutomationProperties.SetName(b, L10n.Msg.T("workbench.designer.chosen", "on", (on) ? "chosen" : "empty", "label", label, "name", name));
                var hx = hex; b.Click += (s, e) => { if (hx != ((design?.Document["appearance"] as JObj)?[key] as string ?? "").ToLowerInvariant()) UseColor(label, key, hx); };
                row.Children.Add(b);
            }
            sp.Children.Add(row);
            var custom = new TextBox { Text = cur, IsReadOnly = ro, Width = 110, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) };
            AutomationProperties.SetName(custom, L10n.Msg.T("workbench.designer.rrggbb", "label", label));
            // only a code the person typed here is ever used, and only from a box still on the page: a box left behind when the page was
            // drawn again for another change (a swatch chosen through UI Automation while the box kept the keyboard focus) never puts its
            // older code back (before, two such boxes could undo each other's change without end)
            bool edited = false; custom.TextChanged += (s, e) => edited = true;
            void Commit()
            {
                if (!edited) return; edited = false;
                var v = custom.Text.Trim().ToLowerInvariant(); if (v.Length > 0 && v[0] != '#') v = "#" + v;
                if (v == ((design?.Document["appearance"] as JObj)?[key] as string ?? "").ToLowerInvariant()) return;
                var keep = ((design?.Document["appearance"] as JObj)?[key] as string ?? "").ToLowerInvariant();
                if (!System.Text.RegularExpressions.Regex.IsMatch(v, "^#[0-9a-f]{6}$")) { SetDesignProblem(L10n.Msg.T("workbench.designer.write_color_six_letters_digits_example_e4000f", "label", label.ToLowerInvariant(), "color_name", ColorName(key, keep)), null); custom.Text = keep; edited = false; return; }
                if (!UseColor(label, key, v)) { custom.Text = keep; edited = false; }   // what is in the box is always the color in use
            }
            custom.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
            custom.LostKeyboardFocus += (s, e) => { if (!ro && IsDesignPage()) Dispatcher.BeginInvoke(new Action(() => { if (IsDesignPage() && Within(page, custom)) Commit(); }), DispatcherPriority.Input); };
            var cr = new StackPanel { Orientation = Orientation.Horizontal }; cr.Children.Add(new TextBlock { Text = L10n.Msg.T("workbench.designer.color_code"), FontSize = Ty.Small, Foreground = Res<Brush>("B.Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 0) }); cr.Children.Add(custom);
            sp.Children.Add(cr);
            return sp;
        }
        static Brush Hex(string s) { try { return (Brush)new BrushConverter().ConvertFromInvariantString(s); } catch (FormatException) { return Brushes.Transparent; } }

        // ------------------------------------------------------------------ step 4: layout and folders
        void LayoutStep(StackPanel sp, HomeDesign h, bool ro)
        {
            StepHead(sp, L10n.Msg.T("workbench.designer.homes_controls"), L10n.Msg.T("workbench.designer.move_group_homes_controls_each_group_moves_whole"));
            if (h.ImageFor("scene") == null)
            {
                sp.Children.Add(Note(L10n.Msg.T("workbench.designer.move_homes_controls_first_choose_own_home"), "info"));
                sp.Children.Add(Buttons(Small(L10n.Msg.T("workbench.designer.choose_home_background"), () => GoStep(StepPictures, L10n.Msg.T("workbench.designer.choose_picture", "title", PictureTitle("scene"))), !ro)));
            }
            var placed = h.ControlRegions; bool can = h.ImageFor("scene") != null && !ro;
            foreach (var ui in DesignProfile.UiOrder)
            {
                var box = DesignProfile.RegionBox(h.BaseTheme, ui);
                if (box == null)
                {
                    if (placed.TryGetValue(ui, out var gone)) { var gid = gone["id"] as string; var gr = new StackPanel { Margin = new Thickness(0, 6, 0, 6) }; gr.Children.Add(T(L10n.Msg.T("workbench.designer.cannot_move_place_had_another_theme_kept_design", "cap", Cap(DesignProfile.UiName(ui)), "theme_name", ThemeName(h.BaseTheme)), Ty.Small, false, true)); gr.Children.Add(Buttons(Small(L10n.Msg.T("workbench.designer.remove"), () => DesignEdit(() => design.RemoveRegion(gid)), !ro, L10n.Msg.T("workbench.designer.remove_kept_place", "ui_name", DesignProfile.UiName(ui))))); sp.Children.Add(gr); }
                    continue;
                }
                sp.Children.Add(ControlRow(h, ui, box, placed.TryGetValue(ui, out var r) ? r : null, can, ro));
            }

            StepHead(sp, L10n.Msg.T("workbench.designer.panels_labels_pictures_2"), L10n.Msg.T("workbench.designer.drawn_under_homes_controls_inside_safe_area"), false);
            var regs = h.Regions; int pn = 0, ln = 0, imn = 0;
            foreach (var r in regs.Where(x => x["kind"] as string != "ui"))
            {
                var k = r["kind"] as string; var id = r["id"] as string;
                var name = k == "panel" ? L10n.Msg.T("workbench.designer.panel", "value", ((++pn)).ToString()) : k == "label" ? L10n.Msg.T("workbench.designer.label", "value", ((++ln)).ToString(), "text", Display.Line(r["text"] as string, 30)) : k == "image" ? L10n.Msg.T("workbench.designer.picture_2", "imn", ((++imn)).ToString()) : L10n.Msg.T("workbench.designer.something_newer_version_kept");
                var box = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                var line = new DockPanel();
                if (k == "panel" || k == "label" || k == "image") { var rm = Small(L10n.Msg.T("workbench.designer.remove"), () => DesignEdit(() => design.RemoveRegion(id)), !ro, L10n.Msg.T("workbench.designer.remove_2", "name", name)); rm.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(rm, Dock.Right); line.Children.Add(rm); }
                line.Children.Add(NoTerms(new TextBlock { Text = name, FontSize = Ty.Text, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }));
                box.Children.Add(line);
                if (k == "panel" || k == "label" || k == "image") box.Children.Add(Disclosure(L10n.Msg.T("workbench.designer.place_size"), RegionFields(r, name, ro), false));
                sp.Children.Add(box);
            }
            string NewId(string kind) { int n = 1; while (regs.Any(x => x["id"] as string == kind + "-" + n)) n++; return kind + "-" + n; }
            var lt = Pending(L10n.Msg.T("workbench.designer.new_labels_text"), ro);
            var add = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            add.Children.Add(Small(L10n.Msg.T("workbench.designer.add_panel"), () => DesignEdit(() => design.UpsertRegion(NewId("panel"), x => { x["kind"] = "panel"; x["x"] = 40L; x["y"] = 40L; x["w"] = 300L; x["h"] = 120L; x["layer"] = 1L; x["opacity"] = 80L; x["color"] = "#101018"; })), !ro));
            add.Children.Add(Small(L10n.Msg.T("workbench.designer.add_picture"), () => PickPicture("decoration", DesignProfile.Slots["decoration"], bytes => { var sha = design.AddImage(bytes); design.UpsertRegion(NewId("picture"), x => { x["kind"] = "image"; x["x"] = 40L; x["y"] = 40L; x["w"] = 300L; x["h"] = 200L; x["layer"] = 1L; x["image"] = sha; }); }), !ro));
            sp.Children.Add(add);
            var labelRow = new Grid { MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) }; labelRow.ColumnDefinitions.Add(new ColumnDefinition()); labelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            labelRow.Children.Add(lt);
            var addLabel = Small(L10n.Msg.T("workbench.designer.add_label"), () => { var text = lt.Text.Trim(); if (text.Length == 0) { SetDesignProblem(L10n.Msg.T("workbench.designer.type_labels_text_first"), null); return; } DesignEdit(() => { design.UpsertRegion(NewId("label"), x => { x["kind"] = "label"; x["x"] = 40L; x["y"] = 40L; x["w"] = 400L; x["h"] = 40L; x["layer"] = 2L; x["text"] = text; x["font"] = "sans700_20"; }); lt.Text = ""; }); }, !ro);
            addLabel.Margin = new Thickness(8, 0, 0, 0); Grid.SetColumn(addLabel, 1); labelRow.Children.Add(addLabel);
            sp.Children.Add(T(L10n.Msg.T("workbench.designer.new_labels_text"), Ty.Small, false, true, new Thickness(0, 6, 0, 3))); sp.Children.Add(labelRow);

            StepHead(sp, L10n.Msg.T("workbench.designer.folders_2"), L10n.Msg.T("workbench.designer.group_games_into_folders_each_picture_own_like"), false);
            FolderEditor(sp, h, ro);
            StepHead(sp, L10n.Msg.T("workbench.designer.game_order"), null, false);
            OrderEditor(sp, h, ro);
        }

        const int Nudge = 16;
        UIElement ControlRow(HomeDesign h, string ui, int[] box, JObj mine, bool can, bool ro)
        {
            var name = Cap(DesignProfile.UiName(ui)); int w = box[2] - box[0], hh = box[3] - box[1];
            long x = mine?["x"] is long mx ? mx : box[0], y = mine?["y"] is long my ? my : box[1]; bool moved = mine != null && (x != box[0] || y != box[1]);
            var sp = new StackPanel { Margin = new Thickness(0, 4, 0, 10) };
            var line = new WrapPanel(); line.Children.Add(new TextBlock { Text = name, FontSize = Ty.Text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            line.Children.Add(Pill(moved ? L10n.Msg.T("workbench.designer.moved") : L10n.Msg.T("workbench.designer.themes_place"), moved ? "B.Warn" : "B.Muted")); sp.Children.Add(line);
            var row = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var (label, dx, dy) in new[] { (L10n.Msg.T("workbench.designer.left"), -Nudge, 0), (L10n.Msg.T("workbench.designer.right"), Nudge, 0), (L10n.Msg.T("workbench.designer.up"), 0, -Nudge), (L10n.Msg.T("workbench.designer.down"), 0, Nudge) })
            {
                long nx = Math.Max(DesignProfile.Margin, Math.Min(DesignProfile.StageW - DesignProfile.Margin - w, x + dx)), ny = Math.Max(DesignProfile.Margin, Math.Min(DesignProfile.StageH - DesignProfile.Margin - hh, y + dy));
                row.Children.Add(Small(label, () => DesignEdit(() => design.PlaceRegion(ui, nx, ny)), can && (nx != x || ny != y), L10n.Msg.T("workbench.designer.move", "ui_name", DesignProfile.UiName(ui), "label", label.ToLowerInvariant())));
            }
            if (mine != null) { var id = mine["id"] as string; row.Children.Add(Small(L10n.Msg.T("workbench.designer.back_themes_place"), () => DesignEdit(() => design.RemoveRegion(id)), !ro, L10n.Msg.T("workbench.designer.put_back_themes_place", "ui_name", DesignProfile.UiName(ui)))); }
            sp.Children.Add(row);
            var exact = new StackPanel();
            exact.Children.Add(T(L10n.Msg.T("workbench.designer.top_left_corner_screen_pixels_x_y_theme_puts", "margin", (DesignProfile.Margin).ToString(), "value", ((DesignProfile.StageW - DesignProfile.Margin - w)).ToString(), "value_2", ((DesignProfile.StageH - DesignProfile.Margin - hh)).ToString(), "box", (box[0]).ToString(), "box_2", (box[1]).ToString()), Ty.Small, false, true));
            var xb = new TextBox { Text = x.ToString(En), IsReadOnly = !can }; var yb = new TextBox { Text = y.ToString(En), IsReadOnly = !can };
            AutomationProperties.SetName(xb, name + ", x"); AutomationProperties.SetName(yb, name + ", y");
            var fr = FieldRow((L10n.Msg.T("workbench.designer.x_left"), xb, 100), (L10n.Msg.T("workbench.designer.y_top"), yb, 100));
            fr.Children.Add(BottomAligned(Small(L10n.Msg.T("workbench.designer.move_2"), () => DesignEdit(() =>
            {
                if (!long.TryParse(xb.Text.Trim(), System.Globalization.NumberStyles.Integer, En, out var nx) || !long.TryParse(yb.Text.Trim(), System.Globalization.NumberStyles.Integer, En, out var ny)) throw new ComposeException("design.type", L10n.Msg.T("workbench.designer.use_whole_numbers_place"));
                design.PlaceRegion(ui, nx, ny);
            }), can, L10n.Msg.T("workbench.designer.move_3", "ui_name", DesignProfile.UiName(ui)))));
            exact.Children.Add(fr);
            sp.Children.Add(Disclosure(L10n.Msg.T("workbench.designer.exact_place"), exact, false));
            return sp;
        }

        UIElement RegionFields(JObj r, string name, bool ro)
        {
            var id = r["id"] as string; var f = new Dictionary<string, TextBox>(); var sp = new StackPanel();
            var fields = new List<(string, FrameworkElement, double)>();
            foreach (var (k, label) in new[] { ("x", L10n.Msg.T("workbench.designer.x_left")), ("y", L10n.Msg.T("workbench.designer.y_top")), ("w", L10n.Msg.T("workbench.designer.width")), ("h", L10n.Msg.T("workbench.designer.height")) })
            { var tb = new TextBox { Text = (r[k] is long v ? v : 0).ToString(En), IsReadOnly = ro }; AutomationProperties.SetName(tb, name + ", " + label); f[k] = tb; fields.Add((label, tb, 84)); }
            var row = FieldRow(fields.ToArray());
            TextBox text = null;
            if (r["kind"] as string == "label") { text = new TextBox { Text = r["text"] as string ?? "", IsReadOnly = ro }; AutomationProperties.SetName(text, L10n.Msg.T("workbench.designer.text", "name", name)); sp.Children.Add(Field(L10n.Msg.T("workbench.designer.text_2"), text, null, 360)); }
            row.Children.Add(BottomAligned(Small(L10n.Msg.T("workbench.designer.apply"), () => DesignEdit(() =>
            {
                var vals = new Dictionary<string, long>();
                foreach (var kv in f) { if (!long.TryParse(kv.Value.Text.Trim(), System.Globalization.NumberStyles.Integer, En, out var n)) throw new ComposeException("design.type", L10n.Msg.T("workbench.designer.use_whole_numbers_place_size")); vals[kv.Key] = n; }
                var t = text?.Text.Trim();
                design.UpsertRegion(id, x => { foreach (var kv in vals) x[kv.Key] = kv.Value; if (t != null) x["text"] = t; });
            }), !ro, L10n.Msg.T("workbench.designer.apply_place_size", "name", name))));
            sp.Children.Add(row);
            return sp;
        }

        void FolderEditor(StackPanel sp, HomeDesign h, bool ro)
        {
            var folders = h.Folders;
            var byParent = folders.GroupBy(f => f["parent"] as string ?? "").ToDictionary(x => x.Key, x => x.OrderBy(f => f["pos"] is long p ? p : 0).ThenBy(f => f["name"] as string, StringComparer.CurrentCultureIgnoreCase).ToList());
            void Level(string parent, int depth)
            {
                if (!byParent.TryGetValue(parent, out var list)) return;
                foreach (var f in list)
                {
                    var id = f["id"] as string; var box = new StackPanel { Margin = new Thickness(depth * 22, 4, 0, 8) };
                    var games = (f["games"] as List<object> ?? new List<object>()).Count; var fname = Display.Line(f["name"] as string, 40);
                    var line = new DockPanel();
                    if (f["art"] is string art && h.Images.TryGetValue(art, out var ab)) { var th = Thumb(ab, 110, 30); DockPanel.SetDock(th, Dock.Right); line.Children.Add(th); }
                    line.Children.Add(NoTerms(new TextBlock { Text = L10n.Msg.T("workbench.designer.folder_with_games", "folder", fname, "count", games), FontSize = Ty.Text, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }));
                    box.Children.Add(line);
                    var row = new WrapPanel();
                    var nm = new TextBox { Text = f["name"] as string, Width = 180, IsReadOnly = ro, Margin = new Thickness(0, 4, 6, 0) }; AutomationProperties.SetName(nm, L10n.Msg.T("workbench.designer.name_folder", "fname", fname));
                    row.Children.Add(nm); row.Children.Add(Small(L10n.Msg.T("workbench.designer.rename"), () => DesignEdit(() => design.UpsertFolder(id, x => x["name"] = nm.Text.Trim())), !ro, L10n.Msg.T("workbench.designer.rename_folder", "fname", fname)));
                    row.Children.Add(Small(L10n.Msg.T("workbench.designer.picture"), () => PickPicture("folder-art", DesignProfile.Slots["folder-art"], bytes => { var sha = design.AddImage(bytes); design.UpsertFolder(id, x => x["art"] = sha); }), !ro, L10n.Msg.T("workbench.designer.choose_picture_folder", "fname", fname)));
                    row.Children.Add(Small(L10n.Msg.T("workbench.designer.remove"), () => DesignEdit(() => design.RemoveFolder(id)), !ro && !byParent.ContainsKey(id), L10n.Msg.T("workbench.designer.remove_folder", "fname", fname)));
                    box.Children.Add(row); sp.Children.Add(box);
                    Level(id, depth + 1);
                }
            }
            Level("", 0);
            if (folders.Count == 0) sp.Children.Add(T(L10n.Msg.T("workbench.designer.no_folders_yet_games_listed_game_order"), Ty.Small, false, true));
            var nameBox = Pending(L10n.Msg.T("workbench.designer.new_folders_name"), ro);
            var parentBox = new ComboBox { IsEnabled = !ro }; parentBox.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.designer.top"), Tag = null });
            foreach (var f in folders) parentBox.Items.Add(new ComboBoxItem { Content = L10n.Msg.T("workbench.designer.inside", "name", Display.Line(f["name"] as string, 40)), Tag = f["id"] as string });
            // the place chosen for a folder not added yet is kept with its name (a folder removed since: at the top)
            parentBox.SelectedItem = parentBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == designDraftParent) ?? parentBox.Items[0];
            designDraftParent = (parentBox.SelectedItem as ComboBoxItem)?.Tag as string;
            parentBox.SelectionChanged += (s, e) => designDraftParent = (parentBox.SelectedItem as ComboBoxItem)?.Tag as string;
            AutomationProperties.SetName(parentBox, L10n.Msg.T("workbench.designer.where_new_folder_goes"));
            var addRow = FieldRow((L10n.Msg.T("workbench.designer.new_folder"), nameBox, 200), (L10n.Msg.T("workbench.designer.where"), parentBox, 200));
            addRow.Children.Add(BottomAligned(Small(L10n.Msg.T("workbench.designer.add_folder"), () => DesignEdit(() =>
            {
                var n = nameBox.Text.Trim(); if (n.Length == 0) throw new ComposeException("design.type", L10n.Msg.T("workbench.designer.give_folder_name"));
                var slug = new string(n.ToLowerInvariant().Select(ch => ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9' ? ch : '-').ToArray()).Trim('-'); if (slug.Length == 0) slug = "folder"; if (slug.Length > 32) slug = slug.Substring(0, 32).Trim('-');
                var fid = slug; int k = 2; while (folders.Any(f => f["id"] as string == fid)) fid = slug + "-" + k++;
                var parent = (parentBox.SelectedItem as ComboBoxItem)?.Tag as string;
                design.UpsertFolder(fid, x => { x["name"] = n; if (parent != null) x["parent"] = parent; x["pos"] = (long)folders.Count(f => (f["parent"] as string) == parent); x["games"] = new List<object>(); }); nameBox.Text = ""; designDraftParent = null;
            }), !ro)));
            sp.Children.Add(addRow);
        }

        void OrderEditor(StackPanel sp, HomeDesign h, bool ro)
        {
            // games are named by their public catalog entries or as numbered placeholders; no game files
            var order = h.Order;
            if (order.Count == 0) { sp.Children.Add(T(L10n.Msg.T("workbench.designer.homes_own_order_design_opened_file_carry_own"), Ty.Small, false, true)); return; }
            var list = new StackPanel();
            for (int i = 0; i < Math.Min(order.Count, 300); i++)
            {
                var line = new Grid { Margin = new Thickness(0, 0, 0, 2) }; line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var gname = Display.Line(order[i].DisplayName, 60);
                line.Children.Add(NoTerms(new TextBlock { Text = (i + 1) + ". " + gname, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 0) }));
                var row = new StackPanel { Orientation = Orientation.Horizontal }; Grid.SetColumn(row, 1); line.Children.Add(row); int at = i;
                row.Children.Add(Small(L10n.Msg.T("workbench.designer.up"), () => DesignEdit(() => { var l = design.Order; var x = l[at]; l.RemoveAt(at); l.Insert(at - 1, x); design.SetOrder(l); }), !ro && i > 0, L10n.Msg.T("workbench.designer.move_up", "gname", gname)));
                row.Children.Add(Small(L10n.Msg.T("workbench.designer.down"), () => DesignEdit(() => { var l = design.Order; var x = l[at]; l.RemoveAt(at); l.Insert(at + 1, x); design.SetOrder(l); }), !ro && i < order.Count - 1, L10n.Msg.T("workbench.designer.move_down", "gname", gname)));
                row.Children.Add(Small(L10n.Msg.T("workbench.designer.take_out"), () => DesignEdit(() => { var l = design.Order; l.RemoveAt(at); design.SetOrder(l); }), !ro, L10n.Msg.T("workbench.designer.take_out_order", "gname", gname)));
                list.Children.Add(line);
            }
            if (order.Count > 300) list.Children.Add(T(L10n.Msg.T("workbench.window_shared.more", "count", ((order.Count - 300)).ToString()), 12.5, false, true));
            sp.Children.Add(Disclosure(L10n.Msg.T("workbench.designer.game_order_games", "count", order.Count), list, false));
        }

        // ------------------------------------------------------------------ step 5: review and save
        void ReviewStep(StackPanel sp, HomeDesign h, bool ro)
        {
            StepHead(sp, L10n.Msg.T("workbench.designer.name_design"), null);
            var name = new TextBox { Text = h.Name ?? "", IsReadOnly = ro }; var author = new TextBox { Text = (h.Document["design"] as JObj)?["author"] as string ?? "", IsReadOnly = ro };
            AutomationProperties.SetName(name, L10n.Msg.T("workbench.designer.design_name")); AutomationProperties.SetName(author, L10n.Msg.T("workbench.designer.made_optional"));
            void CommitName() { var v = name.Text.Trim(); if (design != null && v != (design.Name ?? "")) DesignEdit(() => design.SetName(v), false); }
            void CommitAuthor() { var v = author.Text.Trim(); if (design != null && v != ((design.Document["design"] as JObj)?["author"] as string ?? "")) DesignEdit(() => design.SetAuthor(v), false); }
            name.KeyDown += (s, e) => { if (e.Key == Key.Enter) { CommitName(); e.Handled = true; } }; name.LostKeyboardFocus += (s, e) => { if (!ro && IsDesignPage()) CommitName(); };
            author.KeyDown += (s, e) => { if (e.Key == Key.Enter) { CommitAuthor(); e.Handled = true; } }; author.LostKeyboardFocus += (s, e) => { if (!ro && IsDesignPage()) CommitAuthor(); };
            // typing pauses also keep the words (so nothing typed is lost when the window closes from here)
            var typing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            typing.Tick += (s, e) => { typing.Stop(); if (ro || !IsDesignPage() || !Within(page, name)) return; if (name.Text.Trim().Length > 0) CommitName(); CommitAuthor(); };
            name.TextChanged += (s, e) => { typing.Stop(); typing.Start(); }; author.TextChanged += (s, e) => { typing.Stop(); typing.Start(); };
            sp.Children.Add(FieldRow((L10n.Msg.T("workbench.designer.design_name"), name, 260), (L10n.Msg.T("workbench.designer.made_optional"), author, 220)));

            StepHead(sp, L10n.Msg.T("workbench.designer.design_changes"), null, false);
            sp.Children.Add(ChangeSummary(h));
            var issues = PlainIssues(h.Unsupported);
            if (!ro && issues.Count > 0) sp.Children.Add(Note(L10n.Msg.T("workbench.designer.before_go_console", "join", string.Join("\n", issues.Select(x => "• " + x))), "warn"));
            var bud = h.Budget();
            if (!ro && bud.Ok && bud.PeakEstimateOver) sp.Children.Add(Note(L10n.Msg.T("workbench.designer.pictures_may_need_more_memory_home_see_every"), "info"));

            StepHead(sp, L10n.Msg.T("workbench.designer.save"), L10n.Msg.T("workbench.designer.design_saved_shared_home_design_file_ccshome_pc"), false);
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.designer.save"), "Btn.Primary", () => SaveDesign(false), !ro), B(L10n.Msg.T("workbench.designer.save_2"), "Btn", () => SaveDesign(true), !ro), B(L10n.Msg.T("workbench.designer.share"), "Btn", ShareDesign, !ro),
                                    h.InspectOnly && h.OriginalFile != null ? B(L10n.Msg.T("workbench.designer.export_original_file"), "Btn.Ghost", ExportOriginal) : null));

            StepHead(sp, L10n.Msg.T("workbench.designer.see_every_screen"), L10n.Msg.T("workbench.designer.preview_shows_homes_first_screen_see_others_too"), false);
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.designer.see_every_screen_2"), "Btn", ShowEveryScreen, h.CanApply && !ro)));

            StepHead(sp, L10n.Msg.T("workbench.designer.put_console"), L10n.Msg.T("workbench.designer.check_design_games_apply_console_backed_up_first", "console", Con), false);
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.designer.check_apply_my_console"), "Btn", () => ShowDesignOnConsole(), h.CanApply && !ro)));

            var cr = new StackPanel();
            var credits = (h.Document["credits"] as List<object> ?? new List<object>()).OfType<JObj>().ToList();
            if (credits.Count == 0) cr.Children.Add(T(L10n.Msg.T("workbench.designer.no_credits_yet_credit_says_who_made_pictures"), Ty.Small, false, true));
            foreach (var c0 in credits) cr.Children.Add(NoTerms(T("• " + Display.Line(c0["by"] as string, 60) + (c0["title"] is string ct ? ": " + Display.Line(ct, 80) : "") + (c0["license"] is string cl ? " (" + Display.Line(cl, 60) + ")" : ""), 13)));
            var by = Pending(L10n.Msg.T("workbench.designer.credit_made"), ro); var ti = Pending(L10n.Msg.T("workbench.designer.credit_title_optional"), ro); var li = Pending(L10n.Msg.T("workbench.designer.credit_license_optional"), ro);
            cr.Children.Add(FieldRow((L10n.Msg.T("workbench.designer.made"), by, 200), (L10n.Msg.T("workbench.designer.title_optional"), ti, 200), (L10n.Msg.T("workbench.designer.license_optional"), li, 160)));
            cr.Children.Add(Buttons(Small(L10n.Msg.T("workbench.designer.add_credit"), () => { if (by.Text.Trim().Length == 0) { SetDesignProblem(L10n.Msg.T("workbench.designer.type_who_made_first"), null); return; } DesignEdit(() => { design.AddCredit(by.Text.Trim(), Null(ti.Text), Null(li.Text)); by.Text = ti.Text = li.Text = ""; }); }, !ro)));
            // open when it holds a credit typed but not added yet, so the kept text is in view
            sp.Children.Add(Disclosure(L10n.Msg.T("workbench.designer.credits", "count", (credits.Count).ToString()), cr, new[] { by, ti, li }.Any(t => t.Text.Trim().Length > 0)));

            var tech = new List<object>();
            tech.Add(L10n.Msg.T("workbench.designer.pictures_decode_when_home_starts_program_works", "size", CUnits.Size(bud.DecodeWorkBytes), "size_2", CUnits.Size(bud.WorkLimit)));
            tech.Add(L10n.Msg.T("workbench.designer.most_picture_memory_home_may_need_once_estimate", "size", CUnits.Size(bud.PeakDecodedBytes), "size_2", CUnits.Size(bud.Limit)));
            if (bud.StartupDecodedBytes > 0) tech.Add(L10n.Msg.T("workbench.designer.startup_picture_itself", "size", CUnits.Size(bud.StartupDecodedBytes)));
            foreach (var u in h.Unsupported) tech.Add(L10n.Msg.T("workbench.designer.check", "value", u));
            tech.Add(L10n.Msg.T("workbench.designer.design_revision", "id", h.Id, "revision", h.Revision.ToString(En), "schema", h.Schema));
            sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), tech.ToArray()));
        }

        void ExportOriginal()
        {
            var h = design; if (h?.OriginalFile == null) return;
            var chosenFile = CcsFileDialog.SaveFile(this, L10n.Msg.T("workbench.designer.export_original_file_shared_home_design"), null, Path.GetFileName(designPath ?? "design.ccshome"), DesignFilter, false, "home-design");
            if (chosenFile == null) return;
            try { h.ExportOriginal(chosenFile); Tell(L10n.Msg.T("workbench.designer.original_file_exported"), L10n.Msg.T("workbench.designer.design_saved_exactly_received", "chosen_file", chosenFile)); }
            catch (Exception ex) when (ex is ComposeException || ex is IOException || ex is UnauthorizedAccessException) { SetDesignProblem(ex is IOException && File.Exists(chosenFile) ? L10n.Msg.T("workbench.designer.file_name_already_choose_another_name") : L10n.Msg.T("workbench.designer.original_file_could_not_exported"), ex.Message); }
        }

        /// <summary>what the design changes, compared with where it started (the file it was opened from, or the theme's own look)</summary>
        UIElement ChangeSummary(HomeDesign h)
        {
            var b = designOpened ?? HomeDesign.New(h.Name ?? L10n.Msg.T("workbench.designer.my_home"), h.BaseTheme);
            var rows = new List<(string key, string value, bool changed)>();
            rows.Add((L10n.Msg.T("workbench.designer.theme"), ThemeName(h.BaseTheme), designOpened == null ? h.BaseTheme != DefaultTheme : h.BaseTheme != b.BaseTheme));
            string Pics(HomeDesign d) { var mine = DesignProfile.SlotIds.Where(s => d.ImageFor(s) != null).Select(PictureTitle).ToList(); return mine.Count == 0 ? L10n.Msg.T("workbench.designer.themes_own") : L10n.Msg.T("workbench.designer.yours", "join", string.Join(", ", mine)); }
            rows.Add((L10n.Msg.T("workbench.designer.pictures"), Pics(h), Pics(h) != Pics(b)));
            string Start(HomeDesign d) { var st = d.Document["startup"] as JObj; var m = st?["mode"] as string ?? "random"; return m == "image" ? L10n.Msg.T("workbench.designer.own_picture") : m == "builtin" ? L10n.Msg.T("workbench.designer.always", "builtin", StartupName(st["builtin"] as string)) : L10n.Msg.T("workbench.designer.different_built_picture_each_time"); }
            rows.Add((L10n.Msg.T("workbench.designer.startup_picture"), Start(h), Start(h) != Start(b) || (h.Document["startup"] as JObj)?["image"] as string != (b.Document["startup"] as JObj)?["image"] as string));
            var ah = h.Document["appearance"] as JObj ?? new JObj(); var ab = b.Document["appearance"] as JObj ?? new JObj();
            var changedLook = new[] { ("text_color", L10n.Msg.T("workbench.designer.text_color")), ("accent_color", L10n.Msg.T("workbench.designer.highlight_color")), ("panel_color", L10n.Msg.T("workbench.designer.panel_color")), ("panel_opacity", "panels"), ("title_font", L10n.Msg.T("workbench.designer.title_font")), ("text_font", L10n.Msg.T("workbench.designer.text_font")) }.Where(x => !Equals(ah[x.Item1], ab[x.Item1])).Select(x => x.Item2).ToList();
            rows.Add((L10n.Msg.T("workbench.designer.text_colors"), changedLook.Count == 0 ? (designOpened == null ? L10n.Msg.T("workbench.designer.homes_own") : L10n.Msg.T("workbench.designer.file")) : L10n.Msg.T("workbench.designer.changed", "join", string.Join(", ", changedLook)), changedLook.Count > 0));
            var moved = h.ControlRegions.Keys.Select(DesignProfile.UiName).ToList(); var own = h.Regions.Count(r => r["kind"] as string != "ui");
            string lay = L10n.Msg.T("workbench.designer.themes_places_own", "case", (moved.Count == 0) ? (own > 0) ? "theme_places_your_own" : "theme_places_empty" : (own > 0) ? "moved_your_own" : "moved_empty", "join", !(moved.Count == 0) ? (object)(string.Join(", ", moved)) : "", "own", (own > 0) ? (object)(L10n.Msg.T("workbench.designer.panels_labels_pictures", "count", own)) : "");
            string Lay(HomeDesign d) => string.Join(";", d.Regions.Select(r => Json.Write(r)));
            rows.Add((L10n.Msg.T("workbench.designer.layout"), lay, Lay(h) != Lay(b)));
            string Fold(HomeDesign d) => Json.Write(new JObj { { "f", d.Document["folders"] }, { "o", d.Document["order"] } });
            rows.Add((L10n.Msg.T("workbench.designer.folders_game_order"), L10n.Msg.T("workbench.designer.no_folders_homes_own_order", "case", (h.Folders.Count == 0) ? (h.Order.Count == 0) ? "no_folders_home_own" : "no_folders_order" : (h.Order.Count == 0) ? "value_home_own" : "value_order", "count", !(h.Folders.Count == 0) ? (object)(L10n.Msg.T("workbench.designer.folders", "count", h.Folders.Count)) : "", "count_2", !(h.Order.Count == 0) ? (object)(L10n.Msg.T("workbench.designer.games", "count", h.Order.Count)) : ""), Fold(h) != Fold(b)));
            var se = h.Document["settings"] as JObj ?? new JObj(); var sb = b.Document["settings"] as JObj ?? new JObj();
            string Set(JObj s) => (s["music"] is bool m && m ? L10n.Msg.T("workbench.designer.summary_music_on") : L10n.Msg.T("workbench.designer.summary_music_off")) + ", " + (s["hints"] is bool hi && hi ? L10n.Msg.T("workbench.designer.summary_hints_shown") : L10n.Msg.T("workbench.designer.summary_no_hints")) + (s["reduced_motion"] is bool rm && rm ? ", " + L10n.Msg.T("workbench.designer.summary_less_motion") : "");
            rows.Add((L10n.Msg.T("workbench.designer.home_settings"), Set(se), Set(se) != Set(sb)));
            var g = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var (key, value, changed) in rows)
            {
                var head = new WrapPanel { Margin = new Thickness(0, 6, 0, 1) };
                head.Children.Add(new TextBlock { Text = key, FontSize = Ty.Text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
                if (changed) head.Children.Add(Pill(L10n.Msg.T("workbench.designer.changed_2"), "B.Ok"));
                g.Children.Add(head);
                g.Children.Add(NoTerms(new TextBlock { Text = value, FontSize = 13, Foreground = Res<Brush>("B.Ink2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) }));
            }
            return g;
        }

        // ------------------------------------------------------------------ share
        void ShareDesign() => ShowShare(null);

        void ShowShare(string savedTo)
        {
            var h = design; if (h == null) { ShowDesigner(); return; }
            var titles = new Dictionary<string, string>();
            foreach (var r in h.Order.Concat(h.Folders.SelectMany(f => (f["games"] as List<object> ?? new List<object>()).OfType<JObj>().Select(GameRef.Of))))
                if (!r.IsPlaceholder && r.Title != null) titles[r.Catalog] = r.Title;
            var priv = new List<string> { Environment.UserName, Environment.MachineName, settings.PrimaryFolder, settings.ArchiveFolder };
            try { priv.AddRange(History.List(settings).Select(e => e.ConsoleTag)); } catch (Exception) { }
            var p = h.PrepareShare(id => titles.TryGetValue(id, out var t) ? t : null, priv.Where(x => !string.IsNullOrEmpty(x)));
            var sp = SectionHead(L10n.Msg.T("workbench.designer.share_design"), L10n.Msg.T("workbench.designer.save_copy_design_give_someone_else_own_design"));
            if (savedTo != null) { sp.Children.Add(Note(L10n.Msg.T("workbench.designer.shared_copy_saved_checked_ready_give_someone"), "ok")); sp.Children.Add(PathText(savedTo)); }
            var c = new StackPanel();
            c.Children.Add(T(L10n.Msg.T("workbench.designer.shared_copy_holds"), Ty.Body, true, false, new Thickness(0, 0, 0, 4))); foreach (var x in p.Included) c.Children.Add(NoTerms(T("• " + x, Ty.Text)));
            if (p.Removed.Count > 0) { c.Children.Add(T(L10n.Msg.T("workbench.designer.left_out_shared_copy"), Ty.Body, true, false, new Thickness(0, 8, 0, 4))); foreach (var x in p.Removed) c.Children.Add(NoTerms(T("• " + x, Ty.Text))); }
            var plainRefusals = p.Refusals.Select(x => x.StartsWith("This HOME design was refused", StringComparison.Ordinal) ? L10n.Msg.T("workbench.designer.something_design_cannot_shared_yet") : x).Distinct().ToList();
            foreach (var x in plainRefusals) c.Children.Add(Note(x, "bad"));
            if (p.Refusals.Any(x => x.StartsWith("This HOME design was refused", StringComparison.Ordinal))) c.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), p.Refusals.Cast<object>().ToArray()));
            c.Children.Add(Note(L10n.Msg.T("workbench.designer.share_only_pictures_right_share"), "warn"));
            sp.Children.Add(Card(c));
            sp.Children.Add(Buttons(p.CanShare ? B(savedTo == null ? L10n.Msg.T("workbench.designer.save_shared_copy") : L10n.Msg.T("workbench.designer.save_another_shared_copy"), savedTo == null ? "Btn.Primary" : "Btn", () =>
            {
                var chosenFile = CcsFileDialog.SaveFile(this, L10n.Msg.T("workbench.designer.save_shared_copy_shared_home_design"), null, L10n.Msg.T("workbench.designer.shared_copy_file_name", "name", SafeFileName(h.Name ?? L10n.Msg.T("workbench.designer.my_home"))) + DesignProfile.Extension, DesignFilter, true, "home-design");
                if (chosenFile == null) return;
                if (SaveSharedCopy(p, chosenFile)) ShowShare(chosenFile);
            }) : null, B(L10n.Msg.T("workbench.window_shared.back_design"), savedTo == null ? "Btn.Ghost" : "Btn.Primary", () => ShowDesignEditor())));
            if (!p.CanShare) sp.Children.Add(T(L10n.Msg.T("workbench.designer.shared_copy_saved_once_problems_above_fixed"), Ty.Small, false, true));
            Show(sp, "design-share");
        }

        /// <summary>the shared copy written to the file chosen, then checked as a received file would be (ShareGuard); a copy that does not
        /// pass is not kept. False: a notice said why.</summary>
        bool SaveSharedCopy(DesignSharePreview p, string file)
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                p.Shared.Save(file, overwrite: true);
                try { ShareGuard.RequireShareable(file); } catch (ComposeException) { File.Delete(file); throw; }
                return true;
            }
            catch (Exception ex) when (ex is ComposeException || ex is IOException || ex is UnauthorizedAccessException)
            {
                Mouse.OverrideCursor = null;
                Tell(L10n.Msg.T("workbench.designer.shared_copy_not_saved"), L10n.Msg.T("workbench.designer.did_not_pass_check_sharing_not_kept", "compose_exception", (ex is ComposeException) ? "did_not" : "could_not", "error", ex.Message));
                return false;
            }
            finally { Mouse.OverrideCursor = null; }
        }

        // ------------------------------------------------------------------ small parts
        /// <summary>a built-in startup picture's display name ("forgotten-keep" → "Forgotten Keep")</summary>
        static string StartupName(string id) => string.Join(" ", (id ?? "").Split('-').Where(w => w.Length > 0).Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
        /// <summary>a baked HOME font's name and size ("sans400_20" → "Barlow, 20 px"; the families as native_home/derive.py FAMILY_LABEL names them)</summary>
        static string FontName(string id)
        {
            var m = System.Text.RegularExpressions.Regex.Match(id ?? "", @"^([a-z]+?)(\d{3})?_?(\d+)(b?)$");
            if (!m.Success) return id;
            string fam = m.Groups[1].Value, w = m.Groups[2].Value, px = m.Groups[3].Value, alt = m.Groups[4].Value;
            string name = fam == "silk" ? "Silkscreen" : fam == "silkh" || fam == "silkt" ? L10n.Msg.T("workbench.designer.silkscreen_capitals") : fam == "sans" ? "Barlow" : fam == "cin" ? "Cinzel" : fam == "vt" ? "VT323" : fam == "px" ? "Press Start 2P" : fam == "mono" ? "Space Mono" : fam;
            string weight = w == "600" ? L10n.Msg.T("workbench.designer.semibold") : w == "700" ? L10n.Msg.T("workbench.designer.bold") : w == "800" ? L10n.Msg.T("workbench.designer.extra_bold") : "";
            return L10n.Msg.T("workbench.designer.px_second_style", "b", (alt == "b") ? "second_style" : "empty", "name", name, "weight", weight, "value", px);
        }
        static string ThemeName(string t) => DesignProfile.ThemeName(t);
        static string Null(string s) { s = s?.Trim(); return string.IsNullOrEmpty(s) ? null : s; }
        static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
        /// <summary>a button beside fields, level with their inputs (not stretched to the labels' height)</summary>
        static Button BottomAligned(Button b) { b.VerticalAlignment = VerticalAlignment.Bottom; b.Margin = new Thickness(0, 0, 0, 10); b.MinHeight = 34; return b; }
        Button Small(string text, Action click, bool enabled = true, string name = null)
        {
            var b = B(text, "Btn.Ghost", click, enabled); b.MinWidth = 0; b.MinHeight = 30; b.Padding = new Thickness(10, 4, 10, 4); b.Margin = new Thickness(0, 4, 6, 0);
            if (name != null) AutomationProperties.SetName(b, name);
            return b;
        }
        /// <summary>a short heading that opens and closes the controls under it (closed at first unless open)</summary>
        FrameworkElement Disclosure(string title, UIElement body, bool open)
        {
            var host = new Border { Child = body, Margin = new Thickness(24, 2, 0, 6), Visibility = open ? Visibility.Visible : Visibility.Collapsed };
            var glyph = new TextBlock { Text = open ? "" : "", FontFamily = Res<FontFamily>("F.Icons"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 10, 0), Foreground = Res<Brush>("B.Muted") };
            var head = new ToggleButton { Style = Res<Style>("Wb.Disclosure"), IsChecked = open, Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { glyph, new TextBlock { Text = title, FontSize = Ty.Text, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center } } } };
            AutomationProperties.SetName(head, title);
            head.Checked += (s, e) => { host.Visibility = Visibility.Visible; glyph.Text = ""; };
            head.Unchecked += (s, e) => { host.Visibility = Visibility.Collapsed; glyph.Text = ""; };
            var sp = new StackPanel { Margin = new Thickness(-6, 2, 0, 2) }; sp.Children.Add(head); sp.Children.Add(host);
            return sp;
        }
        UIElement PictureFrame(UIElement pic) => new Border { BorderBrush = Res<Brush>("B.Line2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left, Child = pic };
        static UIElement Thumb(byte[] b, int w, int h)
        {
            try { var bi = new BitmapImage(); bi.BeginInit(); bi.StreamSource = new MemoryStream(b); bi.DecodePixelWidth = w * 2; bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); bi.Freeze(); return new Image { Source = bi, MaxWidth = w, MaxHeight = h, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left }; }
            catch (Exception) { return new TextBlock { Text = L10n.Msg.T("workbench.designer.picture_cannot_shown") }; }
        }
    }
}
