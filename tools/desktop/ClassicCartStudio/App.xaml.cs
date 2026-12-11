// WPF application object: resources (Theme.xaml) and a safety net for unhandled exceptions (logged, shown once, never a raw dump).
using System;
using System.Windows;

namespace ClassicCartStudio
{
    public partial class StudioApp : Application
    {
        public StudioApp()
        {
            DispatcherUnhandledException += (s, e) =>
            {
                App.Log("unhandled: " + e.Exception);
                e.Handled = true;
                try { MessageDialog.Show(MainWindow, L10n.Msg.T("studio.app_xaml.unexpected_problem"), L10n.Msg.T("studio.app_xaml.classic_cart_studio_hit_unexpected_problem_but"), e.Exception.Message); } catch { }
            };
        }
    }
}
