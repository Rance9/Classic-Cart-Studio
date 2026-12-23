// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Manage Consoles (Console Operations): every console this PC has identified, also those not connected now, from the shared console names
// (Library/ConsoleNames.cs, the same list Classic Cart Studio shows): its name, model and short tag, when it was first and last identified,
// what it reported then (always labeled as last known) and a summary of its backups from the backup library's own records. Opening the page
// scans nothing, reads no console and verifies no backup. Rename Console and Forget Console work with no console connected; Forget takes the
// console off this PC's list only (its backups, the console and every backup's admission stay exactly as they are) and its number is never
// given again.
using CcsBackup.Engine;
using CcsBackup.Library;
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
        void ShowManageConsoles()
        {
            settings = Reload();
            settings.RefreshNames();   // changes the other program made since (the file cannot be read now: the window's own list is shown)
            var sp = SectionHead(L10n.Msg.T("workbench.consoles.title"), L10n.Msg.T("workbench.consoles.intro"));
            List<object> list = null;
            try { list = WorkerHost.ConsoleList(settings.ConsoleNames, History.List(settings), History.Peek); }
            catch (Exception) { try { list = WorkerHost.ConsoleList(settings.ConsoleNames, new List<HistoryEntry>(), History.Peek); } catch (Exception) { } }
            if (list == null || list.Count == 0) sp.Children.Add(Card(T(L10n.Msg.T("workbench.consoles.none"), Ty.Text, false, true)));
            foreach (var o in list ?? new List<object>())
            {
                if (!(o is JObj j)) continue;
                var key = j["key"] as string; if (!ConsoleNameBook.IsKey(key)) continue;
                var e = settings.ConsoleNames.Find(key); if (e == null) continue;
                var card = new StackPanel();
                var head = new WrapPanel();
                head.Children.Add(T(j["display"] as string, 15, true, false, new Thickness(0, 0, 10, 4)));
                // connected only when this window's open session identified it (never guessed from a USB device or an earlier session)
                if (seenNow != null && seenNow.Key == key && !seenNow.Simulated && worker != null && worker.Running)
                    head.Children.Add(T(L10n.Msg.T("workbench.consoles.connected"), Ty.Small, true, false, new Thickness(0, 2, 0, 4)));
                card.Children.Add(head);
                card.Children.Add(T(L10n.Msg.T("workbench.consoles.model_line", "model", j["model_name"] as string ?? e.ModelShort, "tag", key.Substring(0, 8)), Ty.Small, false, true));
                card.Children.Add(T(L10n.Msg.T("workbench.consoles.seen_line", "first", SeenWhen(e.FirstSeen), "last", SeenWhen(e.LastSeen)), Ty.Small, false, true));
                card.Children.Add(T(LastKnown(e), Ty.Small, false, true));
                card.Children.Add(T(BackupsLine(j["backups"] as JObj), Ty.Small, false, true, new Thickness(0, 0, 0, 6)));
                var who = new ConsoleSeen { Tag = key.Substring(0, 8), Key = key, Model = e.Model, At = DateTime.Now, Simulated = false };
                var rename = B(L10n.Msg.T("workbench.consoles.rename"), "Btn", () => { Modal(RenameWindow(who)); ShowManageConsoles(); });
                var forget = B(L10n.Msg.T("workbench.consoles.forget"), "Btn.Ghost", () => ForgetConsole(e));
                card.Children.Add(Buttons(rename, forget));
                sp.Children.Add(Card(card));
            }
            sp.Children.Add(T(L10n.Msg.T("workbench.consoles.note"), Ty.Fine, false, true, new Thickness(0, 4, 0, 0)));
            Show(sp, "manage-consoles");
        }

        /// <summary>Forget Console, after the person confirms: only this PC's list changes</summary>
        void ForgetConsole(ConsoleNameBook.Entry e)
        {
            var name = e.Custom ? e.Name + " (" + e.ModelShort + ")" : e.Display;
            var k = Ask(L10n.Msg.T("workbench.consoles.forget_title"), L10n.Msg.T("workbench.consoles.forget_body", "name", name),
                        new[] { L10n.Msg.T("workbench.consoles.forget_confirm"), L10n.Msg.T("workbench.window_shared.cancel") }, 1, 1);
            if (k != 0) return;
            if (settings.ConsoleNames.Forget(e.Key)) { PrefsChanged(); UpdateConsoleStrip(); }
            ShowManageConsoles();
        }

        static string SeenWhen(string utc)
        {
            if (utc == null || !DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)) return L10n.Msg.T("workbench.consoles.unknown");
            return t.ToLocalTime().ToString("MMMM d, yyyy 'at' h:mm tt", CultureInfo.GetCultureInfo("en-US"));
        }

        /// <summary>what the console reported when it was last identified, said as last known (Unknown when nothing was kept)</summary>
        static string LastKnown(ConsoleNameBook.Entry e)
        {
            var st = e.LastState; var parts = new List<string>();
            if (st != null)
            {
                if (st.S("startup") is string s && s.Length > 0) parts.Add(s);
                if (st.S("addons") is string a && a.Length > 0) parts.Add(L10n.Msg.T("workbench.consoles.addons", "addons", a));
                long free = st.L("free_bytes", -1); if (free >= 0) parts.Add(L10n.Msg.T("workbench.consoles.free", "size", L10n.Msg.Size(L10n.Msg.Locale, free)));
            }
            if (parts.Count == 0) return L10n.Msg.T("workbench.consoles.last_known_unknown");
            return L10n.Msg.T("workbench.consoles.last_known", "when", SeenWhen(st.S("at") ?? e.LastSeen), "state", string.Join(" · ", parts));
        }

        static string BackupsLine(JObj b)
        {
            long n = b?["count"] is long c ? c : 0;
            if (n == 0) return L10n.Msg.T("workbench.consoles.backups_none");
            return L10n.Msg.T("workbench.consoles.backups", "count", n.ToString(CultureInfo.InvariantCulture), "when", SeenWhen(b["latest_utc"] as string), "status", b["latest_status"] as string ?? "");
        }
    }
}
