// Diagnostics: plain-language status of the application, the WebView2 runtime, the backend and the website, the data folder and
// log, the raw backend answers (no tokens: the backend never echoes the session token), and the actions that fix common problems.
using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClassicCartStudio
{
    internal class DiagnosticsWindow : DialogWindow
    {
        readonly MainWindow main; readonly StackPanel rows = new StackPanel(); readonly TextBox raw = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        string report = "";

        public DiagnosticsWindow(MainWindow owner) : base(owner, L10n.Msg.T("studio.diagnostics_window.diagnostics"), 760, 600)
        {
            main = owner;
            var grid = new Grid(); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); grid.RowDefinitions.Add(new RowDefinition()); grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.Children.Add(rows);
            var rawBox = new Border { Margin = new Thickness(0, 12, 0, 0), BorderBrush = (Brush)Application.Current.FindResource("B.Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(11, 11, 14)) };
            raw.BorderThickness = new Thickness(0); raw.Background = Brushes.Transparent; rawBox.Child = raw; Grid.SetRow(rawBox, 1); grid.Children.Add(rawBox);
            var acts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) }; Grid.SetRow(acts, 2);
            acts.Children.Add(Btn(L10n.Msg.T("studio.diagnostics_window.restart_background_helper"), "Btn.Ghost", (s, e) => { main.RestartBackend(); Refresh(); }));
            acts.Children.Add(Btn(L10n.Msg.T("studio.diagnostics_window.open_log"), "Btn.Ghost", (s, e) => { try { if (File.Exists(App.LogPath)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(App.LogPath) { UseShellExecute = true }); } catch { } }));
            acts.Children.Add(Btn(L10n.Msg.T("studio.diagnostics_window.open_data_folder"), "Btn.Ghost", (s, e) => { try { Directory.CreateDirectory(App.DataRoot); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + App.DataRoot + "\"") { UseShellExecute = true }); } catch { } }));
            acts.Children.Add(Btn(L10n.Msg.T("studio.diagnostics_window.copy_report"), "Btn.Ghost", (s, e) => { try { Clipboard.SetText(report); } catch { } }));
            acts.Children.Add(Btn(L10n.Msg.T("studio.diagnostics_window.refresh"), "Btn", (s, e) => Refresh()));
            var close = Btn(L10n.Msg.T("studio.window_shared.close"), "Btn.Primary", (s, e) => Close()); close.IsDefault = true; acts.Children.Add(close);
            grid.Children.Add(acts);
            Body.Children.Add(grid);
            Refresh();
        }

        void Refresh()
        {
            rows.Children.Clear();
            var b = main.backend; var ok = b.Ready && b.Process != null && !b.Process.HasExited;
            var ver = ok ? (b.Call("GET", "/api/version", null, 3000) ?? "") : "";
            var st = ok ? (b.Call("GET", "/api/status", null, 8000) ?? "") : "";
            var desktop = ver.Contains("\"desktop\": true") || ver.Contains("\"desktop\":true");
            var proto = Regex.Match(ver, "\"protocol\"\\s*:\\s*(\\d+)"); var caps = Regex.Match(ver, "\"capabilities\"\\s*:\\s*\\[([^\\]]*)\\]");
            var runtime = main.WebViewRuntime(out var rtBad);
            Add(L10n.Msg.T("studio.diagnostics_window.application"), L10n.Msg.T("studio.diagnostics_window.classic_cart_studio", "version", App.Version), Good);
            Add(L10n.Msg.T("studio.diagnostics_window.webview2_runtime"), rtBad ? L10n.Msg.T("studio.diagnostics_window.run_classic_cart_studio_installer_again_adds", "runtime", runtime) : L10n.Msg.T("studio.diagnostics_window.version", "runtime", runtime), rtBad ? Bad : Good);
            Add(L10n.Msg.T("studio.diagnostics_window.interface"), L10n.Msg.T("studio.diagnostics_window.installed_copy_loaded", "website_shown", (main.WebsiteShown) ? "loaded" : "not_loaded", "start_url", App.StartUrl, "last_navigation", main.LastNavigation), main.WebsiteShown ? Good : Warn);
            // the Background Helper is the app's own helper process (not a Windows service); version, port and process id stay in the report below
            Add(L10n.Msg.T("studio.diagnostics_window.background_helper"), ok ? L10n.Msg.T("studio.diagnostics_window.running") : !string.IsNullOrEmpty(b.LastError) ? L10n.Msg.T("studio.diagnostics_window.unavailable", "last_error", b.LastError) : b.Process == null ? L10n.Msg.T("studio.diagnostics_window.stopped") : L10n.Msg.T("studio.diagnostics_window.stopped_choose_restart_background_helper"), ok ? Good : Bad);
            Add(L10n.Msg.T("studio.diagnostics_window.connection"), ok ? (desktop ? L10n.Msg.T("studio.diagnostics_window.connected_window") : L10n.Msg.T("studio.diagnostics_window.not_connected_window_choose_restart_background")) : L10n.Msg.T("studio.diagnostics_window.waiting_background_helper"), ok && desktop ? Good : Warn);
            Add(L10n.Msg.T("studio.diagnostics_window.data_folder"), App.DataRoot, Neutral);
            Add(L10n.Msg.T("studio.diagnostics_window.log_file"), App.LogPath, Neutral);
            var tail = ""; try { if (File.Exists(App.LogPath)) { var lines = File.ReadAllLines(App.LogPath); var n = Math.Max(0, lines.Length - 12); tail = string.Join("\n", lines, n, lines.Length - n); } } catch { }
            raw.Text = L10n.Msg.T("studio.diagnostics_window.api_version_api_status_log_last_lines", "trim", Trim(ver, 1200), "trim_2", Trim(st, 2400), "tail", tail);
            report = L10n.Msg.T("studio.diagnostics_window.report_head", "version", App.Version, "runtime", runtime, "start_url", App.StartUrl, "last_navigation", main.LastNavigation,
                "helper", ok ? L10n.Msg.T("studio.diagnostics_window.report_helper_running", "case", (proto.Success ? "protocol" : "plain") + (caps.Success ? "_capabilities" : ""), "version", b.BackendVersion, "port", b.Port, "protocol", proto.Success ? proto.Groups[1].Value : "", "capabilities", caps.Success ? caps.Groups[1].Value.Replace("\"", "").Replace(" ", "") : "")
                    : L10n.Msg.T("studio.diagnostics_window.report_helper_not_running", "error", b.LastError), "data_root", App.DataRoot) + "\n\n" + raw.Text;
        }

        static readonly Color Good = Color.FromRgb(52, 209, 110), Warn = Color.FromRgb(240, 160, 48), Bad = Color.FromRgb(255, 90, 90), Neutral = Color.FromRgb(156, 154, 149);
        void Add(string label, string value, Color dot)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 7) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(126) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(dot), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 1, 0, 0) });
            var l = Text(label, "T.Label"); Grid.SetColumn(l, 1); l.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(l);
            var v = Text(value, null, 12.5); Grid.SetColumn(v, 2); v.TextWrapping = TextWrapping.Wrap; g.Children.Add(v);
            rows.Children.Add(g);
        }
        static string Trim(string s, int n) { s = s ?? ""; return s.Length > n ? s.Substring(0, n) + "…" : s; }
    }
}
