// About: compact, branded, with the version, the links that matter and the independent-project disclaimer.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClassicCartStudio
{
    internal class AboutWindow : DialogWindow
    {
        public AboutWindow(MainWindow owner) : base(owner, L10n.Msg.T("studio.about_window.about_classic_cart_studio"), 520, 430)
        {
            ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.Height;
            var stack = new StackPanel();
            var head = new Grid(); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); head.ColumnDefinitions.Add(new ColumnDefinition());
            var icon = new Image { Width = 56, Height = 56, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top };
            try { icon.Source = App.IconFrame(56, VisualTreeHelper.GetDpi(owner).DpiScaleX); RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality); } catch { }   // the frame that fits (App.IconFrame)
            Loaded += (s, e) => { try { icon.Source = App.IconFrame(56, VisualTreeHelper.GetDpi(this).DpiScaleX); } catch { } };
            head.Children.Add(icon);
            var titles = new StackPanel(); Grid.SetColumn(titles, 1);
            var t = new TextBlock { Style = (Style)Application.Current.FindResource("T.Title"), Margin = new Thickness(0, 2, 0, 0) };
            t.Inlines.Add(new System.Windows.Documents.Run("Classic Cart "));
            t.Inlines.Add(new System.Windows.Documents.Run("Studio") { Foreground = (Brush)Application.Current.FindResource("B.Red3") });
            titles.Children.Add(t);
            titles.Children.Add(Text(L10n.Msg.T("studio.about_window.windows_version", "version_label", App.VersionLabel), "T.Muted", 13, new Thickness(0, 2, 0, 0)));
            // the developer's and the publisher's names open Rance9.com in the web browser (the same words as before)
            var by = Text("", "T.Muted", 12, new Thickness(0, 2, 0, 0)); by.Inlines.Clear();
            Hyperlink Name(string n) { var h = new Hyperlink(new Run(n)) { ToolTip = L10n.Msg.T("studio.about_window.rance9_com") }; h.Click += (s, e) => App.OpenExternal("https://Rance9.com"); System.Windows.Automation.AutomationProperties.SetName(h, n); System.Windows.Automation.AutomationProperties.SetHelpText(h, L10n.Msg.T("studio.about_window.opens_rance9_com_web_browser")); return h; }
            foreach (var part in System.Text.RegularExpressions.Regex.Split(L10n.Msg.T("studio.about_window.by_developer_publisher"), "(<a[12]>.*?</a[12]>)"))
            {
                var link = System.Text.RegularExpressions.Regex.Match(part, "^<a([12])>(.*)</a\\1>$");
                if (link.Success) by.Inlines.Add(Name(link.Groups[2].Value)); else if (part.Length > 0) by.Inlines.Add(new Run(part));
            }
            titles.Children.Add(by);
            head.Children.Add(titles);
            stack.Children.Add(head);
            stack.Children.Add(Text(L10n.Msg.T("studio.about_window.independent_game_collection_manager_nes_classic"), null, 13, new Thickness(0, 16, 0, 0)));

            var links = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            links.Children.Add(Row(L10n.Msg.T("studio.about_window.website"), Link(L10n.Msg.T("studio.about_window.classiccartstudio_com"), "https://ClassicCartStudio.com/")));
            links.Children.Add(Row(L10n.Msg.T("studio.about_window.download"), Link(L10n.Msg.T("studio.about_window.classiccartstudio_com_app"), App.UpdateUrl)));
            links.Children.Add(Row(L10n.Msg.T("studio.about_window.source_code"), Link(L10n.Msg.T("studio.about_window.classiccartstudio_com_source"), "https://classiccartstudio.com/source/")));
            links.Children.Add(Row(L10n.Msg.T("studio.about_window.license"), Link(L10n.Msg.T("studio.about_window.gpl_3_0_open_source_credits_licenses"), "https://classiccartstudio.com/source/")));
            stack.Children.Add(links);

            stack.Children.Add(Text(L10n.Msg.T("studio.about_window.classic_cart_studio_independent_open_source"), "T.Muted", 11.5, new Thickness(0, 16, 0, 0)));

            var acts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            acts.Children.Add(Btn(L10n.Msg.T("studio.about_window.all_releases"), "Btn.Ghost", (s, e) => App.OpenExternal(App.RepoUrl + "/releases")));
            var close = Btn(L10n.Msg.T("studio.window_shared.close"), "Btn", (s, e) => Close()); close.IsDefault = true; acts.Children.Add(close);
            stack.Children.Add(acts);
            Body.Children.Add(stack);
            Loaded += (s, e) => close.Focus();
        }

        static Grid Row(string label, UIElement value)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 6) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            var l = Text(label, "T.Label"); g.Children.Add(l); Grid.SetColumn(value, 1); g.Children.Add(value); return g;
        }
    }
}
