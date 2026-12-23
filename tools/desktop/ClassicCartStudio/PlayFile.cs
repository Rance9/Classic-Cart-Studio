// Classic Cart Studio for Windows — ClassicCartStudio.exe --play "C:\Games\My Game.nes": one game file in the game player, by itself.
// Copyright (C) 2026 Rance9. GPL-3.0-or-later.
//
//   ClassicCartStudio.exe --play FILE [--quiet]
//
// FILE is one game file (.nes with its header, or a file without one whose content a record knows); a relative path is read from the folder
// the command runs in; quote a path with spaces. The game opens in Classic Cart Studio's own game player window and nothing else: no
// Classic Cart Studio window (an open one is left as it is: not brought forward, not used), no HOME, nothing added to the Game Library or a
// collection. The file is read as it is at that moment, every time (a file rebuilt under the same name runs its new bytes) and is never
// written, moved, copied or held open. The game's saves are kept by its content in the app's data folder (CCS_STUDIO_DATA when set), in the
// saved-games format every player of Classic Cart Studio shares; its game and controller settings are the ones the app keeps there. The
// command waits until the player window closes and then exits with:
//   0  the player closed normally (also at its start choice) 3  the file cannot be played (not there, not readable, not an NES game file)
//   1  the player ended with an error                        4  a game is already open in the player (it is left as it is)
//   2  the command was not used as above                     5  the player could not start (a missing or damaged installation)
// A failure is also shown in a message window, unless --quiet is given, and written to the command window when there is one. This program is
// a Windows program: in a command window, `start "" /wait ClassicCartStudio.exe --play FILE` waits for it and sets ERRORLEVEL; in PowerShell,
// `(Start-Process ClassicCartStudio.exe -ArgumentList '--play','"FILE"' -Wait -PassThru).ExitCode`.
//
// How: the backend program (ClassicCartStudioBackend.exe --play-session, companion_app.py / play.py) reads and checks the file once, holds the
// app's saved games for this game's whole run (one writer) and answers this window's save requests over its pipes. This window plays the game
// in the shared game player (ccs-play.js and ccs-player.wasm, the same files as the website and the fixed-game apps) in WebView2: the page and
// the player files come from the installed player folder, the game file's bytes from memory, all on one address only this window serves
// (https://ccs-player.local/); no network server is started and no other address is loaded.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace ClassicCartStudio
{
    internal static class PlayFile
    {
        public const int Ok = 0, Error = 1, Usage = 2, FileProblem = 3, Busy = 4, StartProblem = 5;
        /// <summary>the game player's own lock: one game at a time in the player (the Studio's Play on PC and its native player ask it too)</summary>
        public const string PlayerMutex = @"Local\ClassicCartStudio.Player";

        /// <summary>the whole --play command: true when these arguments ask for it (then code is its exit code)</summary>
        public static bool Wanted(string[] args) => Array.IndexOf(args, "--play") >= 0;

        public static int Run(string[] args)
        {
            bool quiet = Array.IndexOf(args, "--quiet") >= 0;
            var rest = Array.FindAll(args, a => a != "--quiet");
            if (rest.Length != 2 || rest[0] != "--play" || string.IsNullOrWhiteSpace(rest[1]) || rest[1].StartsWith("--"))
                return Fail(Usage, L10n.Msg.T("studio.play_file.use_classiccartstudio_exe_play_c_games_game_nes"), quiet);
            string file;
            try { file = Path.GetFullPath(rest[1].Trim()); }
            catch (Exception) { return Fail(Usage, L10n.Msg.T("studio.play_file.not_file_path", "rest", rest[1]), quiet); }
            if (!File.Exists(file)) return Fail(FileProblem, L10n.Msg.T("studio.play_file.no_game_file", "file", file), quiet);

            var psi = new ProcessStartInfo { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = App.AppDir, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                                             StandardOutputEncoding = new UTF8Encoding(false) };
            var exe = Path.Combine(App.AppDir, Backend.CompanionExe);
            if (File.Exists(exe)) { psi.FileName = exe; psi.Arguments = "--play-session \"" + file + "\""; }
            else if (App.Dev && Environment.GetEnvironmentVariable("CCS_BACKEND_SOURCE") is string src && File.Exists(Path.Combine(src, "companion_app.py")))
            { psi.FileName = "python"; psi.Arguments = "-u \"" + Path.Combine(src, "companion_app.py") + "\" --play-session \"" + file + "\""; psi.WorkingDirectory = src; }
            else return Fail(StartProblem, L10n.Msg.T("studio.play_file.program_file_classic_cart_studio_missing"), quiet);
            psi.Environment["CCS_HOST_PID"] = Process.GetCurrentProcess().Id.ToString();   // the backend ends when this command is ended
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CCS_STUDIO_DATA"))) psi.Environment["CCS_STUDIO_DATA"] = App.DataRoot;   // as a full path
            psi.Environment.Remove("CCS_HOST_TOKEN");
            App.Log("play file: " + Path.GetFileName(file));
            Process p;
            try { p = Process.Start(psi); }
            catch (Exception e) { return Fail(StartProblem, L10n.Msg.T("studio.play_file.game_player_could_not_start", "error", e.Message), quiet); }
            using (p)
            {
                p.ErrorDataReceived += (s, e) => { }; p.BeginErrorReadLine();
                p.StandardInput.AutoFlush = true;
                var js = new JavaScriptSerializer { MaxJsonLength = 128 * 1024 * 1024 };
                // the backend's first line: the game (its identity and the bytes it read now) or why it cannot be played
                string first = null;
                try { first = p.StandardOutput.ReadLine(); } catch (Exception) { }
                Dictionary<string, object> hello = null;
                try { if (first != null) hello = js.Deserialize<Dictionary<string, object>>(first); } catch (Exception) { }
                if (hello == null || !hello.ContainsKey("ready"))
                {
                    EndBackend(p);
                    int code = hello != null && hello.TryGetValue("exit", out var x) && x is int xi && xi >= 1 && xi <= 5 ? xi : StartProblem;
                    var msg = hello != null && hello.TryGetValue("message", out var m) ? m as string : null;
                    App.Log("play file: exit " + code);
                    return Fail(code, string.IsNullOrEmpty(msg) ? L10n.Msg.T("studio.play_file.game_player_could_not_start_2") : msg, quiet);
                }
                // one game at a time in the player: the native player and the Studio's Play on PC ask the same lock
                bool created; var mutex = new Mutex(true, PlayerMutex, out created);
                if (!created) { mutex.Dispose(); EndBackend(p); return Fail(Busy, L10n.Msg.T("studio.play_file.game_already_open_classic_cart_studios_player"), quiet); }
                try
                {
                    var game = hello["game"] as Dictionary<string, object>; var rom = Convert.FromBase64String((string)hello["rom"]); var page = (string)hello["page"];
                    var w = new PlayWindow(p, game, rom, page, js);
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    app.Run(w);
                    EndBackend(p);
                    App.Log("play file: exit " + w.ExitCode);
                    return w.ExitCode == Ok ? Ok : Fail(w.ExitCode, w.ExitMessage ?? L10n.Msg.T("studio.play_file.game_player_ended_error"), quiet);
                }
                catch (Exception e) { App.Log("play file: " + e); EndBackend(p); return Fail(StartProblem, L10n.Msg.T("studio.play_file.game_player_could_not_start", "error", e.Message), quiet); }
                finally { try { mutex.ReleaseMutex(); } catch (Exception) { } mutex.Dispose(); }
            }
        }

        static void EndBackend(Process p)
        {
            try { p.StandardInput.WriteLine("{\"op\":\"end\"}"); p.StandardInput.Close(); } catch (Exception) { }
            try { if (!p.WaitForExit(8000)) p.Kill(); } catch (Exception) { }
        }

        /// <summary>the command refused before it starts (exit code 2): nothing runs, and nothing is written (not even the log: the data folder
        /// is not known)</summary>
        public static int Refuse(string[] args, string message) => Fail(Usage, message, Array.IndexOf(args, "--quiet") >= 0, false);

        static int Fail(int code, string message, bool quiet, bool log = true)
        {
            if (log) App.Log("play file: " + message);
            if (AttachConsole(-1)) { try { using (var e = new StreamWriter(Console.OpenStandardError())) e.WriteLine("Classic Cart Studio: " + message); } catch (Exception) { } }
            if (!quiet) MessageBox.Show(message, Program.ProductName, MessageBoxButton.OK, code == Busy ? MessageBoxImage.Information : MessageBoxImage.Warning);
            return code;
        }

        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
    }

    /// <summary>the --play window: the shared game player's page in WebView2, the game file from memory, the saved games through the backend</summary>
    internal sealed class PlayWindow : Window
    {
        const string Origin = "https://ccs-player.local/";
        static readonly Regex Seg = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,80}$");
        static readonly HashSet<string> Ops = new HashSet<string> { "list", "limits", "get", "apply", "lockState", "exchangeExport", "exchangeList", "exchangeRead" };
        static readonly Dictionary<string, string> Types = new Dictionary<string, string> { [".html"] = "text/html", [".js"] = "text/javascript", [".css"] = "text/css", [".wasm"] = "application/wasm",
            [".json"] = "application/json", [".png"] = "image/png", [".ccsf"] = "application/octet-stream", [".txt"] = "text/plain; charset=utf-8", [".md"] = "text/plain; charset=utf-8" };
        readonly Process backend; readonly Dictionary<string, object> game; readonly byte[] rom; readonly string page; readonly JavaScriptSerializer js;
        readonly WebView2 web = new WebView2(); CoreWebView2 core; bool ended;
        // the window's X asked of the game: when it was first sent, and whether the page answered (the game's own menu is asking). Kept
        // playing ("close-kept") clears it: the next X asks again. Only a page that never answered is closed by an X 15 seconds later
        bool closeSent, closeAnswered; DateTime closeSentAt;
        public int ExitCode = PlayFile.Error; public string ExitMessage;

        public PlayWindow(Process backend, Dictionary<string, object> game, byte[] rom, string page, JavaScriptSerializer js)
        {
            this.backend = backend; this.game = game; this.rom = rom; this.page = Path.GetFullPath(page); this.js = js;
            Title = (game.TryGetValue("title", out var t) ? t as string : null) ?? "Classic Cart Studio";
            Width = 1280; Height = 800; MinWidth = 640; MinHeight = 400; Background = System.Windows.Media.Brushes.Black; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            try { Icon = App.IconFrame(32, 1); } catch (Exception) { }
            Content = web;
            Loaded += (s, e) => Native.ApplyTaskbarIcon(this);   // this program's only window: the taskbar's and the small picture at their own sizes
            Loaded += async (s, e) => await Start();
            Closing += OnClosing;
            new Thread(ReadBackend) { IsBackground = true, Name = "play backend" }.Start();
        }

        async System.Threading.Tasks.Task Start()
        {
            try
            {
                var rt = Runtime.Find();
                if (rt.Kind != "default" && rt.Kind != "folder") { Finish(PlayFile.StartProblem, L10n.Msg.T("studio.play_file.game_player_needs_microsoft_edge_webview2")); return; }
                var extra = App.Dev ? (Environment.GetEnvironmentVariable("CCS_BROWSER_ARGS") ?? "") : "";   // development experiments only, as the main window
                var opts = new CoreWebView2EnvironmentOptions(("--autoplay-policy=no-user-gesture-required " + extra).Trim());
                var env = await CoreWebView2Environment.CreateAsync(rt.Kind == "folder" ? rt.Folder : null, Path.Combine(App.DataRoot, "webview2-player"), opts);
                await web.EnsureCoreWebView2Async(env);
                core = web.CoreWebView2;
                var st = core.Settings; st.IsStatusBarEnabled = false; st.AreDevToolsEnabled = App.Dev; st.AreDefaultContextMenusEnabled = false; st.IsZoomControlEnabled = false;
                st.IsPasswordAutosaveEnabled = false; st.IsGeneralAutofillEnabled = false; st.AreBrowserAcceleratorKeysEnabled = false; st.IsSwipeNavigationEnabled = false;
                core.AddWebResourceRequestedFilter(Origin + "*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, e) => Serve(env, e);
                core.NavigationStarting += (s, e) => { if (!e.Uri.StartsWith(Origin, StringComparison.Ordinal)) e.Cancel = true; };
                core.NewWindowRequested += (s, e) => e.Handled = true;
                core.DownloadStarting += (s, e) => e.Cancel = true;
                core.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny;
                core.WebMessageReceived += OnMessage;
                core.ContainsFullScreenElementChanged += (s, e) => { if (core.ContainsFullScreenElement) { WindowStyle = WindowStyle.None; WindowState = WindowState.Maximized; } else { WindowStyle = WindowStyle.SingleBorderWindow; WindowState = WindowState.Normal; } };
                core.ProcessFailed += (s, e) => { App.Log("play file: webview process failed: " + e.ProcessFailedKind); Finish(PlayFile.Error, L10n.Msg.T("studio.play_file.game_player_stopped_unexpectedly_last_saved")); };
                core.Navigate(Origin + "play-file.html");
            }
            catch (Exception e) { App.Log("play file: webview: " + e); Finish(PlayFile.StartProblem, L10n.Msg.T("studio.play_file.game_player_could_not_start_window", "error", e.Message)); }
        }

        // the page's files from the installed player folder (plain names, no link), the game and its bytes from memory; nothing else
        void Serve(CoreWebView2Environment env, CoreWebView2WebResourceRequestedEventArgs e)
        {
            try
            {
                var u = new Uri(e.Request.Uri); byte[] body = null; string type = "application/octet-stream";
                if (e.Request.Method != "GET" || !u.AbsoluteUri.StartsWith(Origin, StringComparison.Ordinal)) { e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", ""); return; }
                var path = Uri.UnescapeDataString(u.AbsolutePath);
                if (path == "/run/game.json") { body = Encoding.UTF8.GetBytes(js.Serialize(game)); type = "application/json"; }
                else if (path == "/run/rom") body = rom;
                else
                {
                    var segs = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                    if (segs.Length == 0 || segs.Length > 3 || Array.Exists(segs, x => !Seg.IsMatch(x))) { e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", ""); return; }
                    var f = Path.Combine(page, Path.Combine(segs)); var dir = page;
                    foreach (var x in segs) { var q = Path.Combine(dir, x); var a = File.GetAttributes(q); if ((a & FileAttributes.ReparsePoint) != 0) throw new IOException("a link"); dir = q; }   // no link below the folder
                    if (!File.Exists(f)) { e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", ""); return; }
                    body = File.ReadAllBytes(f); Types.TryGetValue(Path.GetExtension(f).ToLowerInvariant(), out var tt); if (tt != null) type = tt;
                }
                e.Response = env.CreateWebResourceResponse(new MemoryStream(body), 200, "OK", "Content-Type: " + type + "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
            }
            catch (Exception x) { App.Log("play file: page file refused: " + x.Message); e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", ""); }
        }

        // the page's save requests go to the backend as they are (a fixed list of kinds; the backend checks every path); its answers come back
        void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            Dictionary<string, object> m;
            try { m = js.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson); } catch (Exception) { return; }
            if (m == null || !m.TryGetValue("kind", out var k)) return;
            if ((k as string) == "store" && m.TryGetValue("op", out var op) && op is string o && Ops.Contains(o) && m.TryGetValue("id", out var id) && id is int)
            { m.Remove("kind"); try { backend.StandardInput.WriteLine(js.Serialize(m)); } catch (Exception) { Finish(PlayFile.Error, L10n.Msg.T("studio.play_file.game_player_lost_saved_games_backend_ended")); } return; }
            if ((k as string) == "ready") { if (closeSent) { try { core.PostWebMessageAsJson("{\"kind\":\"close\"}"); } catch (Exception) { } } return; }
            if ((k as string) == "close-asked") { if (closeSent) closeAnswered = true; return; }
            if ((k as string) == "close-kept") { closeSent = false; closeAnswered = false; App.Log("play file: the close was answered: keep playing"); return; }
            if ((k as string) == "end")
            {
                var r = m.TryGetValue("result", out var rr) ? rr as Dictionary<string, object> : null;
                var normal = r != null && r.TryGetValue("exit", out var ex) && (ex as string) == "normal";
                Finish(normal ? PlayFile.Ok : PlayFile.Error, normal ? null : (r != null && r.TryGetValue("error", out var er) ? er as string : null));
            }
        }

        void ReadBackend()
        {
            try
            {
                string l;
                while ((l = backend.StandardOutput.ReadLine()) != null)
                {
                    if (!l.StartsWith("{\"id\":")) continue;
                    var line = "{\"kind\":\"store\"," + l.Substring(1);
                    Dispatcher.BeginInvoke(new Action(() => { try { core?.PostWebMessageAsJson(line); } catch (Exception) { } }));
                }
            }
            catch (Exception) { }
            Dispatcher.BeginInvoke(new Action(() => { if (!ended) Finish(PlayFile.Error, L10n.Msg.T("studio.play_file.game_player_lost_saved_games_backend_ended")); }));
        }

        // the window's X: the game asks first, as the player's own Exit does (its own save written, never a slot). The page answers at once
        // ("close-asked": the game's menu is asking; however long the person takes, or plays on, is not an unanswered page). A page that has
        // not answered 15 seconds after the first X (stopped, or still loading) is closed by the next X, with exit code 1
        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (ended) return;
            if (core == null) { ended = true; ExitCode = PlayFile.Ok; return; }   // the page never started: there is nothing to ask
            if (closeSent && !closeAnswered && (DateTime.UtcNow - closeSentAt).TotalSeconds > 15)
            {
                ended = true; ExitCode = PlayFile.Error; ExitMessage = L10n.Msg.T("studio.play_file.game_player_did_not_answer_window_closed");
                App.Log("play file: closed: the page did not answer the close"); return;
            }
            e.Cancel = true;
            if (!closeSent) { closeSent = true; closeAnswered = false; closeSentAt = DateTime.UtcNow; }
            try { core.PostWebMessageAsJson("{\"kind\":\"close\"}"); } catch (Exception) { }   // also asked again when the page says it is ready (a close while it loaded)
        }

        void Finish(int code, string message)
        {
            if (ended) return; ended = true; ExitCode = code; ExitMessage = message;
            Dispatcher.BeginInvoke(new Action(() => { try { Close(); } catch (Exception) { } }));
        }
    }
}
