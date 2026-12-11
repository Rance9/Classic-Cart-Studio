// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// HOME Designer's preview: the actual HOME, drawn on this PC by the console HOME's own program (in the standalone Workbench the one linked
// into it, otherwise Classic Cart Studio's ccs-sim-core.exe) with real games. The design is compiled by the one compiler for a CCS HOME
// package, and the HOME starts with it the way the console starts (HomeBoot): its first screen is the large preview, drawn again within
// moments of each accepted change. On Text & Colors the large preview is the screen the colors are for (WB-UX-25): the START menu at first,
// or Browse, Game Details or the HOME screen as the person chooses, set up after the start through the HOME's own controls by the same
// program (HomeBoot.Draw with a screen); the HOME's first screen uses the menu colors hardly at all. A little later the full render check
// draws every other screen of the design's theme in the background (the same check Check and Apply runs), and the wizard shows the screens
// that matter for its step under the large one, with that check's findings in short sentences. Any of these pictures opens larger in one
// viewer that steps through the pictures drawn for the same design and games (WB-UX-24). By default the HOME is drawn with the sample
// games this program carries (the NES Classic's 30 built-in games as the theme examples show them: names, details, box art and game
// screens, never a game file; build_home_package.py's sample.json), so a new design shows a full shelf with no console and no backup; the
// caption says so, and nothing is drawn over the picture (WB-UX-23). The sample is only pictures for this preview: it never becomes a
// collection, part of a design or a console's package, and nothing in it can be played. The Included Games (the CCS HOME this program carries), Classic Cart Studio's prepared
// HOME menu (the person's own games) and the CCS HOME in a backup are choices under "Preview with"; a chosen source stays chosen. The last pictures stay, marked, while new ones are drawn; a picture
// that does not show the latest changes says so. A preview that cannot be drawn says why, with Retry where trying again can help: never a
// sketch or an imitation in its place. Nothing is written anywhere but this window's own folder under the PC's temporary folder (removed
// when the window closes), and nothing on a console changes.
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
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CcsBackup.Ui
{
    public sealed partial class BackupWorkspace
    {
        const string EmbeddedHome = "embedded:mod";   // the release-built CCS HOME this program carries (HomePackage.Embedded)
        const string SampleHome = "embedded:sample";  // the sample games: a preview-only HOME this program carries (ram/ccs-home/sample.json)

        /// <summary>a HOME package a preview can be drawn with</summary>
        sealed class PreviewSource { public string Key, Label, Short, Path; public bool Backup, Sample; }

        /// <summary>the sample games' list (sample.json: each file's SHA-256 and size; the files are the engine's HOME blobs); null when this
        /// build does not carry it</summary>
        static readonly Lazy<Dictionary<string, object>> sampleIndex = new Lazy<Dictionary<string, object>>(() =>
        {
            var b = CcsBackup.Device.RecoveryImages.HomeResource("sample.json"); if (b == null) return null;
            try { var m = Json.Parse(Encoding.UTF8.GetString(b)); return m.S("schema") == "ccs-home-preview-sample/1" && m.O("files") != null ? m : null; }
            catch (FormatException) { return null; }
        });
        readonly HashSet<string> pvEmpty = new HashSet<string>();   // sources whose HOME has no games (the preview then offers the sample games)

        string pvWork;                 // this window's preview folder (created when first needed)
        string pvPick;                 // the chosen source's key (null: the first one available)
        List<PreviewSource> pvBackupSources;   // backups listed once "Preview with" is opened
        readonly Dictionary<string, (string dir, List<ConsoleGame> games)> pvPacks = new Dictionary<string, (string, List<ConsoleGame>)>();
        BitmapSource pvImage; string pvImageKey;          // the large picture as last drawn, and the design, source and screen it shows
        string pvScreenPick = "menu";                     // Text & Colors: the screen the large preview shows (the START menu at first)
        /// <summary>the last few large pictures by design, source and screen: going back to a screen or step already drawn shows it at once</summary>
        readonly List<KeyValuePair<string, BitmapSource>> pvRecent = new List<KeyValuePair<string, BitmapSource>>();
        bool pvBusy, pvFailed; string pvFailDetail;       // drawing now; the last try failed (Retry)
        string pvBlocked, pvBlockedDetail;               // why the design cannot be drawn as it is (the person can change that)
        int pvRound;
        // the other screens (the full render check), drawn after the first screen
        Dictionary<string, BitmapSource> pvShots; string pvShotsKey; RenderCheckResult pvShotsCheck;
        bool pvShotsBusy, pvShotsFailed; string pvShotsFailDetail; CancellationTokenSource pvShotsCancel; DispatcherTimer pvShotsTimer;
        bool designGuides;
        Action pvRefresh;
        /// <summary>a test can make the drawings fail (returns the exception to throw, or null)</summary>
#pragma warning disable CS0649
        internal static Func<string, Exception> PreviewFault;
#pragma warning restore CS0649

        /// <summary>the render check's screens, in the order the HOME is used, with the names the wizard gives them</summary>
        static readonly Dictionary<string, string> StateNames = new Dictionary<string, string>
        {
            ["all-games"] = L10n.Msg.T("workbench.designer_preview.all_games"), ["long-title"] = L10n.Msg.T("workbench.designer_preview.longest_title"), ["last-game"] = L10n.Msg.T("workbench.designer_preview.last_game"), ["details"] = L10n.Msg.T("workbench.designer_preview.game_details"), ["details-long-title"] = L10n.Msg.T("workbench.designer_preview.game_details_long_title"),
            ["menu"] = L10n.Msg.T("workbench.designer_preview.start_menu"), ["menu-focus"] = L10n.Msg.T("workbench.designer_preview.start_menu_another_row"), ["theme-picker"] = L10n.Msg.T("workbench.designer_preview.theme_picker"), ["browse"] = L10n.Msg.T("workbench.designer_preview.browse"), ["browse-focus"] = L10n.Msg.T("workbench.designer_preview.browse_tile_focus"),
            ["folder"] = L10n.Msg.T("workbench.designer_preview.folder"), ["folder-empty"] = L10n.Msg.T("workbench.designer_preview.empty_folder"), ["navigation-focus"] = L10n.Msg.T("workbench.designer_preview.navigation_focus"), ["notice"] = L10n.Msg.T("workbench.designer_preview.notice"), ["startup"] = L10n.Msg.T("workbench.designer_preview.startup_picture"),
        };
        static int StateOrder(string s) { int i = 0; foreach (var k in StateNames.Keys) { if (k == s) return i; i++; } return i; }

        /// <summary>the HOME packages a preview can be drawn with: the CCS HOME this program carries, Classic Cart Studio's prepared HOME menu,
        /// and (when asked) the CCS HOME in each recent backup</summary>
        List<PreviewSource> PreviewSources(bool withBackups)
        {
            var l = new List<PreviewSource>();
            if (sampleIndex.Value != null) l.Add(new PreviewSource { Key = SampleHome, Label = L10n.Msg.T("workbench.designer_preview.sample_games_nes_classics_30_built_games"), Short = L10n.Msg.T("workbench.designer_preview.sample_games"), Sample = true });
            try { if (HomePackage.Embedded("mod") != null) l.Add(new PreviewSource { Key = EmbeddedHome, Label = L10n.Msg.T("workbench.designer_preview.included_games_ccs_home_comes_workbench"), Short = L10n.Msg.T("workbench.designer_preview.included_games") }); }
            catch (HomePackageException) { }
            var app = opt.PreparedHomePackage;
            if (app != null && File.Exists(System.IO.Path.Combine(app, "pack.json")) && File.Exists(System.IO.Path.Combine(app, "games.json")))
                l.Add(new PreviewSource { Key = "prepared", Label = L10n.Msg.T("workbench.designer_preview.collections_games_home_menu_classic_cart_studio"), Short = L10n.Msg.T("workbench.designer_preview.collections_games"), Path = app });
            if (withBackups)
            {
                if (pvBackupSources == null)
                {
                    pvBackupSources = new List<PreviewSource>();
                    try { foreach (var e in History.List(settings).Where(x => x.Status == BackupStatus.Verified || x.Status == BackupStatus.NeedsVerification).Take(12)) pvBackupSources.Add(new PreviewSource { Key = "backup:" + e.PrimaryPath, Label = L10n.Msg.T("workbench.designer_preview.ccs_home_console_backup", "console_tag", e.ConsoleTag, "when", e.When), Short = L10n.Msg.T("workbench.designer_preview.games_backup_console", "console_tag", e.ConsoleTag), Path = e.PrimaryPath, Backup = true }); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException) { }
                }
                l.AddRange(pvBackupSources);
            }
            else if (pvPick != null && pvBackupSources != null) l.AddRange(pvBackupSources.Where(x => x.Key == pvPick));
            return l;
        }
        PreviewSource PreviewSourceNow() { var l = PreviewSources(false); return l.FirstOrDefault(x => x.Key == pvPick) ?? l.FirstOrDefault(); }
        static IHomeRenderer PreviewRenderer() => HomeRenderers.Find(AppHomeRenderer());

        /// <summary>a new or another design: nothing drawn for the earlier one is shown for it</summary>
        void PreviewForget()
        {
            pvImage = null; pvImageKey = null; pvFailed = false; pvFailDetail = pvBlocked = pvBlockedDetail = null; pvRecent.Clear(); pvScreenPick = "menu";
            pvShotsCancel?.Cancel(); pvShots = null; pvShotsKey = null; pvShotsCheck = null; pvShotsFailed = false; pvShotsFailDetail = null;
        }

        /// <summary>the design and the games it is drawn with (what the other screens are drawn for)</summary>
        string DesignSourceKey() { var h = design; var s = PreviewSourceNow(); return h == null || s == null ? null : h.ContentSha256 + "|" + s.Key; }
        /// <summary>the screen the large preview shows now: on Text &amp; Colors the chosen one, on every other step the HOME's first screen</summary>
        string PreviewScreen() => designStep == StepText ? pvScreenPick : "start";
        /// <summary>the design, the games and the screen of the large picture</summary>
        string PreviewKey() { var k = DesignSourceKey(); return k == null ? null : k + "|" + PreviewScreen(); }

        /// <summary>the screens Text &amp; Colors can show large, with what the colors do on each (the console HOME's own use of them)</summary>
        static readonly (string id, string name, string colors)[] ColorScreens =
        {
            ("menu", L10n.Msg.T("workbench.designer_preview.start_menu"), L10n.Msg.T("workbench.designer_preview.text_color_words_panel_color_behind_them")),
            ("browse", L10n.Msg.T("workbench.designer_preview.browse"), L10n.Msg.T("workbench.designer_preview.panel_color_behind_folders_categories_highlight")),
            ("details", L10n.Msg.T("workbench.designer_preview.game_details"), L10n.Msg.T("workbench.designer_preview.highlight_color_button_focus_button_hints_other")),
            ("start", L10n.Msg.T("workbench.designer_preview.home_screen"), L10n.Msg.T("workbench.designer_preview.highlight_color_button_hints_focus_themes_own")),
        };
        static string ScreenName(string id) => id == "start" ? L10n.Msg.T("workbench.designer_preview.first_screen") : ColorScreens.FirstOrDefault(x => x.id == id).name ?? (StateNames.TryGetValue(id, out var n) ? n : id);
        void RememberPicture(string key, BitmapSource b)
        {
            pvRecent.RemoveAll(x => x.Key == key); pvRecent.Add(new KeyValuePair<string, BitmapSource>(key, b));
            while (pvRecent.Count > 8) pvRecent.RemoveAt(0);
        }

        /// <summary>why the open design cannot be drawn now (null: it can), in a short sentence and the model's words</summary>
        (string text, string detail)? PreviewCannot(HomeDesign h)
        {
            if (h.InspectOnly) return (L10n.Msg.T("workbench.designer_preview.design_newer_version_classic_cart_studio_cannot"), string.Join("; ", h.Unsupported));
            if (!h.CanApply) { var p = PlainIssues(h.Unsupported); return (p.FirstOrDefault() ?? L10n.Msg.T("workbench.designer_preview.design_cannot_drawn"), L10n.Msg.T("workbench.designer_preview.check", "join", string.Join("; ", h.Unsupported))); }
            return null;
        }

        /// <summary>after a change (or when the wizard opens): draws the design's first screen as it is now, unless that picture is already
        /// shown or being drawn (a drawing under way picks up the latest design when it ends); a check of the other screens under way for an
        /// earlier design stops, and starts again shortly after</summary>
        void RequestPreview()
        {
            if (design == null) return;
            if (pvShotsBusy && pvShotsCancel != null && !pvShotsCancel.IsCancellationRequested && DesignSourceKey() != pvShotsKeyDrawing) pvShotsCancel.Cancel();
            if (!pvBusy) DrawPreview(); else pvRefresh?.Invoke();
        }

        async void DrawPreview()
        {
            if (pvBusy) return;
            pvBusy = true; pvFailed = false; pvFailDetail = null; pvRefresh?.Invoke();
            try
            {
                for (int guard = 0; guard < 100; guard++)
                {
                    var h = design; if (h == null) break;
                    var cannot = PreviewCannot(h);
                    if (cannot != null) { pvBlocked = cannot.Value.text; pvBlockedDetail = cannot.Value.detail; break; }
                    var src = PreviewSourceNow(); var renderer = PreviewRenderer();
                    if (src == null || renderer == null) { pvBlocked = null; break; }   // the panel says what is missing
                    var screen = PreviewScreen(); var key = h.ContentSha256 + "|" + src.Key + "|" + screen;
                    if (key == pvImageKey) { pvBlocked = null; break; }   // already shown
                    var known = pvRecent.FirstOrDefault(x => x.Key == key).Value;
                    if (known != null) { pvImage = known; pvImageKey = key; pvBlocked = pvBlockedDetail = null; pvRefresh?.Invoke(); continue; }   // drawn a moment ago: shown at once
                    var work = PreviewFolder();
                    var pack = await Task.Run(() => PreviewPack(src, work));
                    if (design != h || PreviewKey() != key) continue;   // changed meanwhile: the newest is drawn
                    CompiledDesign compiled;
                    try { compiled = DesignCompiler.Compile(h, pack.games); }   // here, on the window's thread: the design exactly as it is now
                    catch (ComposeException ex) { var (t, d) = Plain(ex); pvBlocked = t; pvBlockedDetail = d ?? ex.Message; break; }
                    int n = ++pvRound; var fault = PreviewFault;
                    var (res, bmp) = await Task.Run(() =>
                    {
                        var f = fault?.Invoke(key); if (f != null) throw f;
                        var root = System.IO.Path.Combine(work, "design-root"); HomeBoot.Place(compiled, root);
                        var w = System.IO.Path.Combine(work, "start-" + n);
                        try { var r = HomeBoot.Draw(renderer, pack.dir, root, w, screen); return (r, r.UsedDesign ? Bitmap(r.Frame) : null); }
                        finally { try { Directory.Delete(w, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
                    });
                    if (design != h) continue;
                    if (bmp == null && res.Ok == false && res.Source == "current" && screen != "start") { pvBlocked = L10n.Msg.T("workbench.designer_preview.home_no_screen_show", "screen_name", ScreenName(screen)); pvBlockedDetail = res.Why ?? res.Report; break; }
                    if (bmp == null) { pvBlocked = L10n.Msg.T("workbench.designer_preview.home_could_not_use_design"); pvBlockedDetail = res.Why ?? res.Report; break; }
                    pvImage = bmp; pvImageKey = key; pvBlocked = pvBlockedDetail = null; RememberPicture(key, bmp);
                    pvRefresh?.Invoke();
                }
            }
            catch (Exception ex)
            {
                var b = ex is AggregateException ae ? ae.GetBaseException() : ex;
                pvFailed = true; pvFailDetail = b.GetType().Name + ": " + b.Message;
            }
            finally { pvBusy = false; pvRefresh?.Invoke(); ScheduleShots(); }
        }

        static BitmapSource Bitmap(RenderFrame f) { var b = BitmapSource.Create(f.Width, f.Height, 96, 96, PixelFormats.Rgb24, null, f.Rgb, f.Width * 3); b.Freeze(); return b; }
        static BitmapSource Scaled(RenderFrame f, double scale) { var b = new TransformedBitmap(Bitmap(f), new ScaleTransform(scale, scale)); b.Freeze(); return b; }

        // ------------------------------------------------------------------ the other screens: the full render check, in the background
        string pvShotsKeyDrawing;
        void ScheduleShots()
        {
            if (design == null || pvBlocked != null || pvFailed || pvImageKey == null || PreviewKey() != pvImageKey || pvShotsKey == DesignSourceKey() && !pvShotsFailed) return;
            if (pvShotsTimer == null) { pvShotsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) }; pvShotsTimer.Tick += (s, e) => { pvShotsTimer.Stop(); DrawShots(); }; }
            pvShotsTimer.Stop(); pvShotsTimer.Start();
        }

        async void DrawShots()
        {
            if (pvShotsBusy || pvBusy) { ScheduleShots(); return; }
            var h = design; if (h == null || PreviewCannot(h) != null) return;
            var src = PreviewSourceNow(); var renderer = PreviewRenderer(); if (src == null || renderer == null) return;
            var key = h.ContentSha256 + "|" + src.Key; if (key == pvShotsKey && !pvShotsFailed) return;
            pvShotsBusy = true; pvShotsFailed = false; pvShotsFailDetail = null; pvShotsKeyDrawing = key; var cts = pvShotsCancel = new CancellationTokenSource(); pvRefresh?.Invoke();
            try
            {
                var work = PreviewFolder();
                var pack = await Task.Run(() => PreviewPack(src, work));
                if (design != h || h.ContentSha256 + "|" + src.Key != key || cts.IsCancellationRequested) return;
                var compiled = DesignCompiler.Compile(h, pack.games);
                var (r, shots) = await RunCheck(renderer, pack.dir, compiled, key, work, cts.Token, 1);   // whole size: each opens larger, sharp
                if (cts.IsCancellationRequested || design != h) return;
                pvShots = shots; pvShotsCheck = r; pvShotsKey = key;
            }
            catch (Exception ex) when (ex is OperationCanceledException || cts.IsCancellationRequested) { }
            catch (Exception ex) { var b = ex is AggregateException ae ? ae.GetBaseException() : ex; if (!(b is OperationCanceledException)) { pvShotsFailed = true; pvShotsFailDetail = b.GetType().Name + ": " + b.Message; } }
            finally
            {
                pvShotsBusy = false; pvShotsKeyDrawing = null; pvRefresh?.Invoke();
                if (design != null && DesignSourceKey() != pvShotsKey && !pvShotsFailed) ScheduleShots();
            }
        }

        /// <summary>the full render check of a compiled design, keeping the design theme's screens and the startup picture as pictures at
        /// scale (on a background thread); the check's report stays whole</summary>
        Task<(RenderCheckResult, Dictionary<string, BitmapSource>)> RunCheck(IHomeRenderer renderer, string pack, CompiledDesign compiled, string key, string work, CancellationToken cancel, double scale)
        {
            var fault = PreviewFault;
            return Task.Run(() =>
            {
                var f = fault?.Invoke(key); if (f != null) throw f;
                var dir = System.IO.Path.Combine(work, "screens-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    compiled.WriteTo(System.IO.Path.Combine(dir, "design"));
                    var res = renderer.Check(pack, System.IO.Path.Combine(dir, "design"), new RenderCheckOptions { WorkDir = System.IO.Path.Combine(dir, "check"), Frames = true, Cancel = cancel, KeepFrame = (th, st, with) => with && (th == compiled.Theme || th == "startup") });
                    cancel.ThrowIfCancellationRequested();
                    var shots = new Dictionary<string, BitmapSource>();
                    foreach (var fr in res.Frames.Where(x => x.WithDesign && (x.Theme == res.DesignTheme || x.Theme == "startup"))) shots[fr.State] = Scaled(fr, scale);
                    res.Frames.Clear();
                    return (res, shots);
                }
                finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }, cancel);
        }

        /// <summary>this window's preview folder under the PC's temporary folder (HOME package data, compiled designs and drawn frames, never
        /// a program); removed when the window closes, and folders older than a day left by an earlier window are removed when it is made</summary>
        string PreviewFolder()
        {
            if (pvWork != null) return pvWork;
            var top = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CCS Workbench HOME Preview");
            try { if (Directory.Exists(top)) foreach (var d in Directory.GetDirectories(top)) if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-1)) try { Directory.Delete(d, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            pvWork = System.IO.Path.Combine(top, System.Diagnostics.Process.GetCurrentProcess().Id.ToString(En) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(pvWork);
            Closed += (s, e) => { pvShotsCancel?.Cancel(); var w = pvWork; pvWork = null; try { if (w != null) Directory.Delete(w, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } };
            return pvWork;
        }

        /// <summary>a source's HOME package folder and its games, made once per window (the carried package and a backup's are written out,
        /// every file checked against the package's own list; Classic Cart Studio's prepared folder is only read)</summary>
        (string dir, List<ConsoleGame> games) PreviewPack(PreviewSource src, string work)
        {
            lock (pvPacks)
            {
                if (pvPacks.TryGetValue(src.Key, out var have) && Directory.Exists(have.dir)) return have;
                string dir;
                if (src.Key == SampleHome) dir = SampleHomeFolder(System.IO.Path.Combine(work, "pack-sample-" + Guid.NewGuid().ToString("N").Substring(0, 6)));
                else if (src.Key == EmbeddedHome) dir = EmbeddedHomeFolder(System.IO.Path.Combine(work, "pack-included-" + Guid.NewGuid().ToString("N").Substring(0, 6)));
                else if (src.Backup) { var st = DesignApplyEngine.ReadState(src.Path); dir = DesignApplyEngine.HomePackage(src.Path, st, null, System.IO.Path.Combine(work, "pack-" + Guid.NewGuid().ToString("N").Substring(0, 8))); }
                else dir = src.Path;
                var games = Json.Parse(File.ReadAllText(System.IO.Path.Combine(dir, "games.json"), Encoding.UTF8)).A("games").OfType<Dictionary<string, object>>().Select(g => new ConsoleGame { Id = g.S("id"), Title = g.S("title"), CatalogId = g.S("catalog") }).ToList();
                pvPacks[src.Key] = (dir, games);
                lock (pvEmpty) { if (games.Count == 0 && !src.Sample) pvEmpty.Add(src.Key); else pvEmpty.Remove(src.Key); }
                return (dir, games);
            }
        }

        /// <summary>the carried package's HOME folder written out for the HOME program, every file checked against the package's own list</summary>
        static string EmbeddedHomeFolder(string outDir)
        {
            var p = HomePackage.Embedded("mod") ?? throw new InvalidDataException(L10n.Msg.T("workbench.designer_preview.copy_does_not_carry_ccs_home"));
            foreach (var f in p.Files.Where(x => x.Rel.StartsWith("home/", StringComparison.Ordinal)))
            {
                var dst = System.IO.Path.Combine(outDir, f.Rel.Substring(5).Replace('/', System.IO.Path.DirectorySeparatorChar)); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dst));
                try { File.WriteAllBytes(dst, p.Read(f.Rel)); } catch (HomePackageException ex) { throw new InvalidDataException(ex.Message); }
            }
            return outDir;
        }

        /// <summary>the sample games' HOME folder written out for the HOME program, every file checked against sample.json (size and SHA-256)</summary>
        static string SampleHomeFolder(string outDir)
        {
            var files = sampleIndex.Value?.O("files") ?? throw new InvalidDataException(L10n.Msg.T("workbench.designer_preview.copy_does_not_carry_sample_games"));
            var full = System.IO.Path.GetFullPath(outDir);
            foreach (var kv in files)
            {
                var info = kv.Value as Dictionary<string, object>; var sha = info?.S("sha256"); long size = info?.L("size", -1) ?? -1;
                var dst = System.IO.Path.GetFullPath(System.IO.Path.Combine(full, kv.Key.Replace('/', System.IO.Path.DirectorySeparatorChar)));
                if (!dst.StartsWith(full + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !CcsBackup.Hex.IsHex(sha, 64)) throw new InvalidDataException(L10n.Msg.T("workbench.designer_preview.sample_games_list_file_they_may_not_carry", "key", kv.Key));
                var b = CcsBackup.Device.RecoveryImages.HomeResource(sha + ".blob");
                if (b == null || b.LongLength != size) throw new InvalidDataException(L10n.Msg.T("workbench.designer_preview.missing_sample_games", "key", kv.Key));
                using (var h = System.Security.Cryptography.SHA256.Create()) if (CcsBackup.Hex.Of(h.ComputeHash(b)) != sha) throw new InvalidDataException(L10n.Msg.T("workbench.designer_preview.differs_sample_games_list", "key", kv.Key));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dst)); File.WriteAllBytes(dst, b);
            }
            return outDir;
        }

        // ------------------------------------------------------------------ the preview panel
        /// <summary>the screens each step shows under the large first screen (only those the check drew for this design)</summary>
        static string[] StepScreens(int step) =>
            step == StepPictures ? new[] { "details", "startup", "menu" } : step == StepText ? new[] { "menu-focus", "theme-picker", "notice" } : step == StepLayout ? new[] { "browse", "folder", "details" } : new[] { "details", "menu", "browse" };

        /// <summary>the preview as the wizard shows it: the HOME's first screen, a status line (with Retry when drawing failed), more of the
        /// HOME's screens for the step, the optional placement guides (Layout &amp; Folders) and, closed, the choice of games it is drawn with</summary>
        FrameworkElement PreviewPanel(int step)
        {
            bool layoutStep = step == StepLayout;
            var sp = new StackPanel();
            var img = new Image { Width = 1280, Height = 720, Stretch = Stretch.Fill }; RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var waitText = new TextBlock { FontSize = 40, Foreground = new SolidColorBrush(Color.FromRgb(0xb0, 0xb0, 0xb8)), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(120, 0, 120, 0) };
            var placeholder = new Border { Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x1c)), Child = waitText };
            var guides = new Canvas { Width = 1280, Height = 720, IsHitTestVisible = false };
            var pill = new Border { Background = new SolidColorBrush(Color.FromArgb(0xe0, 0x10, 0x10, 0x14)), CornerRadius = new CornerRadius(26), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 26, 26, 0), Visibility = Visibility.Collapsed,
                                    Child = new TextBlock { Text = L10n.Msg.T("workbench.designer_preview.updating"), FontSize = 30, Foreground = Brushes.White, Margin = new Thickness(22, 8, 22, 10) } };
            // WB-UX-23: nothing is drawn over the picture (the "Updating…" note only while a new one is drawn); what it shows is said under it
            var stage = new Grid { Width = 1280, Height = 720 }; stage.Children.Add(placeholder); stage.Children.Add(img); stage.Children.Add(guides); stage.Children.Add(pill);
            var frame = new Border { BorderBrush = Res<Brush>("B.Line2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Background = Brushes.Black, Padding = new Thickness(1), Child = new Viewbox { Child = stage, Stretch = Stretch.Uniform } };
            var open = new Button { Style = Res<Style>("Wb.Plain"), Content = frame, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(0) };
            open.Click += (s, e) => { if (pvImage != null) { ShowPreviewGallery(null); open.Focus(); } };

            // WB-UX-25: on Text & Colors, the screen the colors are for, chosen here; each is drawn by the HOME's own program with the design
            if (step == StepText)
            {
                var pick = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
                pick.Children.Add(new TextBlock { Text = L10n.Msg.T("workbench.designer_preview.show"), FontSize = Ty.Small, Foreground = Res<Brush>("B.Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 0) });
                foreach (var (id, name, _) in ColorScreens)
                {
                    var sid = id;
                    var b = new RadioButton { Content = name, GroupName = "preview-screen", IsChecked = pvScreenPick == id, Margin = new Thickness(0, 4, 16, 0), VerticalAlignment = VerticalAlignment.Center };
                    AutomationProperties.SetName(b, L10n.Msg.T("workbench.designer_preview.show_2", "name", name)); AutomationProperties.SetHelpText(b, L10n.Msg.T("workbench.designer_preview.shows_homes_large_preview_colors", "name", name));
                    b.Checked += (s, e) => { if (pvScreenPick != sid) { pvScreenPick = sid; RequestPreview(); pvRefresh?.Invoke(); } };
                    pick.Children.Add(b);
                }
                sp.Children.Add(pick);
            }
            sp.Children.Add(open);

            var status = PictureCaption(null); status.VerticalAlignment = VerticalAlignment.Center; status.Margin = new Thickness(2, 6, 10, 0);   // the preview's caption: what it shows, or why it is not up to date
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            var retry = Small(L10n.Msg.T("workbench.designer_preview.retry"), () => { pvFailed = false; pvShotsFailed = false; RequestPreview(); }, true, L10n.Msg.T("workbench.designer_preview.retry_preview")); retry.Visibility = Visibility.Collapsed;
            var useSample = Small(L10n.Msg.T("workbench.designer_preview.preview_sample_games"), () => { pvPick = SampleHome; pvFailed = false; pvBlocked = null; RequestPreview(); ShowDesigner(); }, true, L10n.Msg.T("workbench.designer_preview.preview_sample_games_2")); useSample.Visibility = Visibility.Collapsed;
            var line = new DockPanel(); DockPanel.SetDock(retry, Dock.Right); line.Children.Add(retry); DockPanel.SetDock(useSample, Dock.Right); line.Children.Add(useSample); line.Children.Add(status);
            sp.Children.Add(line);
            var tech = new ContentControl { Focusable = false }; sp.Children.Add(tech);

            // more of the HOME's screens for this step, from the full check
            var more = new UniformGrid { Rows = 1, Columns = 3, Margin = new Thickness(-4, 10, -4, 0) };
            var cells = new List<(string state, Image im, TextBlock cap, Button b)>();
            foreach (var st0 in StepScreens(step))
            {
                var st = st0; var name = StateNames[st];
                var im = new Image { Stretch = Stretch.Uniform }; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                var box = new Border { BorderBrush = Res<Brush>("B.Line2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x1c)), Child = new Viewbox { Child = new Grid { Width = 640, Height = 360, Children = { im } }, Stretch = Stretch.Uniform } };
                var cap = PictureCaption(name); cap.Margin = new Thickness(2, 3, 0, 0);
                var cell = new StackPanel(); cell.Children.Add(box); cell.Children.Add(cap);
                var b = new Button { Style = Res<Style>("Wb.Plain"), Content = cell, Margin = new Thickness(4, 0, 4, 0), Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                b.Click += (s, e) => { if (pvShots != null && pvShots.ContainsKey(st)) { ShowPreviewGallery(st); b.Focus(); } };
                cells.Add((st, im, cap, b)); more.Children.Add(b);
            }
            sp.Children.Add(more);
            var moreStatus = new TextBlock { FontSize = Ty.Small, Foreground = Res<Brush>("B.Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            AutomationProperties.SetLiveSetting(moreStatus, AutomationLiveSetting.Polite);
            sp.Children.Add(moreStatus);
            var findings = new ContentControl { Focusable = false }; sp.Children.Add(findings);

            if (layoutStep)
            {
                var g = new CheckBox { Content = L10n.Msg.T("workbench.designer_preview.show_where_homes_controls"), IsChecked = designGuides, Margin = new Thickness(0, 10, 0, 0) };
                g.Click += (s, e) => { designGuides = g.IsChecked == true; pvRefresh?.Invoke(); };
                sp.Children.Add(g);
            }
            var with = PreviewWith(); sp.Children.Add(with);

            string lastStatus = null, lastTech = null, lastFindings = null;
            void Refresh()
            {
                var h = design; if (h == null) return;
                var renderer = PreviewRenderer(); var src = PreviewSourceNow(); var key = PreviewKey();
                bool current = pvImage != null && pvImageKey == key;
                string say, techText = null; bool showRetry = false, stale = pvImage != null && !current;
                if (renderer == null) { say = L10n.Msg.T("workbench.designer_preview.home_preview_not_available_copy_workbench_does"); stale = pvImage != null; }
                else if (src == null) say = L10n.Msg.T("workbench.designer_preview.home_preview_needs_ccs_home_comes_workbench_copy");
                else if (pvBusy) say = pvImage == null ? L10n.Msg.T("workbench.designer_preview.drawing_home") : L10n.Msg.T("workbench.designer_preview.updating");
                else if (pvFailed) { say = L10n.Msg.T("workbench.designer_preview.preview_could_not_drawn_picture_shows_design", "pv_image", (pvImage != null) ? "picture_shows" : "empty"); showRetry = true; techText = pvFailDetail; }
                else if (pvBlocked != null) { say = L10n.Msg.T("workbench.designer_preview.picture_shows_design_before_latest_change", "pv_image", (pvImage != null) ? "picture_shows" : "empty", "pv_blocked", pvBlocked); techText = pvBlockedDetail; }
                else if (current) say = PreviewCaption();
                else say = L10n.Msg.T("workbench.designer_preview.updating");
                bool empty = src != null && !src.Sample && current && IsEmptySource(src.Key);
                if (empty) say = L10n.Msg.T("workbench.designer_preview.no_games_home_drawn_empty_sample_games_show_how", "when", (sampleIndex.Value != null) ? "sample_games" : "empty", "short", src.Short);
                useSample.Visibility = empty && sampleIndex.Value != null ? Visibility.Visible : Visibility.Collapsed;
                waitText.Text = pvImage != null ? "" : renderer == null || src == null ? L10n.Msg.T("workbench.designer_preview.no_preview_copy") : pvBusy ? L10n.Msg.T("workbench.designer_preview.drawing_home") : pvFailed ? L10n.Msg.T("workbench.designer_preview.preview_could_not_drawn") : pvBlocked != null ? L10n.Msg.T("workbench.designer_preview.not_drawn") : L10n.Msg.T("workbench.designer_preview.drawing_home");
                img.Source = pvImage; img.Opacity = stale ? 0.4 : 1;
                pill.Visibility = pvBusy && pvImage != null ? Visibility.Visible : Visibility.Collapsed;
                status.Text = say;
                if (techText != lastTech) { tech.Content = string.IsNullOrEmpty(techText) ? null : Details(L10n.Msg.T("workbench.window_shared.technical_details"), techText); lastTech = techText; }
                open.IsEnabled = pvImage != null;
                AutomationProperties.SetName(open, pvImage == null ? L10n.Msg.T("workbench.designer_preview.preview_home", "text", waitText.Text) : L10n.Msg.T("workbench.designer_preview.preview_homes_console_home_draws_select_see", "current", (current) ? "yes" : "no", "screen_name", (current) ? (object)(ScreenName(PreviewScreen())) : ""));
                DrawGuides(guides, h, layoutStep && designGuides);

                // the other screens
                bool shotsCurrent = pvShots != null && pvShotsKey == DesignSourceKey();
                bool anyShown = false;
                foreach (var (st, im, cap, b) in cells)
                {
                    BitmapSource pic = null; bool has = pvShots != null && pvShots.TryGetValue(st, out pic);
                    var ok = pvShotsCheck?.States.FirstOrDefault(x => x.Theme == pvShotsCheck.DesignTheme && x.State == st)?.Ok ?? true;
                    b.Visibility = has || pvShots == null ? Visibility.Visible : Visibility.Collapsed; if (has) anyShown = true;
                    im.Source = pic; im.Opacity = shotsCurrent ? 1 : 0.4; b.IsEnabled = has;
                    cap.Text = L10n.Msg.T("workbench.designer_preview.hard_read", "ok", (has && shotsCurrent && !ok) ? "hard_read" : "empty", "value", StateNames[st]);
                    AutomationProperties.SetName(b, L10n.Msg.T("workbench.designer_preview.screen_spoken", "state", !has ? "not_drawn" : !shotsCurrent ? "before_change" : !ok ? "hard_to_read" : "drawn", "screen", StateNames[st]));
                }
                more.Visibility = renderer == null || src == null || pvBlocked != null && pvShots == null ? Visibility.Collapsed : Visibility.Visible;
                more.Columns = Math.Max(1, cells.Count(c => c.b.Visibility == Visibility.Visible));
                string moreSay = null, find = null;
                if (renderer == null || src == null || PreviewCannot(h) != null) moreSay = null;
                else if (pvShotsBusy || (!shotsCurrent && !pvShotsFailed && (pvBusy || current))) moreSay = L10n.Msg.T("workbench.designer_preview.more_screens_updating", "any_shown", (anyShown) ? "updating" : "drawing");
                else if (pvShotsFailed) { moreSay = L10n.Msg.T("workbench.designer_preview.other_screens_could_not_drawn_retry_draws_them"); showRetry = true; techText = pvShotsFailDetail; }
                else if (shotsCurrent) { moreSay = L10n.Msg.T("workbench.designer_preview.more_homes_screens_review_save_show_every_screen"); if (!pvShotsCheck.Ok) find = string.Join("\n", PlainCheck(pvShotsCheck)); }
                moreStatus.Text = moreSay ?? ""; moreStatus.Visibility = moreSay == null ? Visibility.Collapsed : Visibility.Visible;
                if (find != lastFindings) { findings.Content = find == null ? null : Note(find, "warn"); lastFindings = find; }
                retry.Visibility = showRetry ? Visibility.Visible : Visibility.Collapsed;
                if (pvShotsFailed && techText != lastTech) { tech.Content = string.IsNullOrEmpty(techText) ? null : Details(L10n.Msg.T("workbench.window_shared.technical_details"), techText); lastTech = techText; }
                with.Visibility = PreviewCannot(h) != null || renderer == null ? Visibility.Collapsed : Visibility.Visible;
                if (say != lastStatus) { lastStatus = say; try { System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged); } catch (Exception) { } }
            }
            pvRefresh = () => { if (Within(page, sp)) Refresh(); };
            Refresh();
            return sp;
        }

        string PreviewCaption() => PreviewCaption(PreviewScreen());
        string PreviewCaption(string screen)
        {
            var s = PreviewSourceNow();
            var what = screen == "start" ? L10n.Msg.T("workbench.designer_preview.first_screen") : ScreenName(screen);
            var colors = designStep == StepText ? ColorScreens.FirstOrDefault(x => x.id == screen).colors : null;
            var lead = colors != null ? L10n.Msg.T("workbench.designer_preview.colors_homes", "what", what, "colors", colors) : "";
            if (s != null && s.Sample) return L10n.Msg.T("workbench.designer_preview.sample_games_homes_nes_classics_30_built_games", "lead", lead, "what", what);
            return L10n.Msg.T("workbench.designer_preview.homes_drawn_console_homes_own_program_pc", "short_case", (s?.Short != null) ? "value" : "games", "lead", lead, "what", what, "short", (s?.Short != null) ? (object)(s?.Short) : "");
        }

        /// <summary>WB-UX-24: the preview's pictures larger, in one viewer: the large picture, then the other screens drawn for the same design
        /// and games (none from another drawing or another theme), in the order the HOME is used; it opens at the picture chosen (state null:
        /// the large one) and steps through them with Previous and Next</summary>
        void ShowPreviewGallery(string state)
        {
            var items = new List<GalleryPicture>(); int start = 0;
            string note = L10n.Msg.T("workbench.designer_preview.drawn_pc_console_homes_own_program_nothing");
            var bigScreen = pvImageKey != null ? pvImageKey.Substring(pvImageKey.LastIndexOf('|') + 1) : null;
            // the pictures shown together are the drawing of the picture chosen. A screen chosen opens itself among the screens drawn
            // with it; the large picture joins them only when it was drawn from the same design and games. The large picture chosen opens
            // with the screens of its own drawing. The pictures are taken now (each is a frozen picture), so a drawing that finishes while
            // the viewer is open changes nothing in it, and another picture never stands in for the one chosen.
            var gen = pvImageKey != null ? pvImageKey.Substring(0, pvImageKey.LastIndexOf('|')) : null;
            bool fromShot = state != null;
            if (fromShot && (pvShots == null || pvShotsKey == null || !pvShots.ContainsKey(state))) return;   // nothing drawn for it: nothing opens
            bool bigInGroup = pvImage != null && (!fromShot || gen != null && gen == pvShotsKey);
            bool shotsInGroup = pvShots != null && pvShotsKey != null && (fromShot || gen == null || pvShotsKey == gen);
            if (bigInGroup)
            {
                bool current = pvImageKey == PreviewKey();
                items.Add(new GalleryPicture { Source = pvImage, Title = current ? L10n.Msg.T("workbench.designer_preview.home_first_screen", "start", (bigScreen == "start") ? "first_screen" : "value", "screen_name", !(bigScreen == "start") ? (object)(ScreenName(bigScreen)) : "") : L10n.Msg.T("workbench.designer_preview.home_before_latest_change"), Caption = current ? PreviewCaption(bigScreen) : L10n.Msg.T("workbench.designer_preview.design_before_latest_change_new_picture_being") });
            }
            if (shotsInGroup)
            {
                bool older = pvShotsKey != DesignSourceKey();
                foreach (var kv in pvShots.OrderBy(x => StateOrder(x.Key)))
                {
                    if (bigInGroup && (kv.Key == bigScreen || bigScreen == "start" && kv.Key == "all-games")) continue;   // the large picture already shows it
                    var name = StateNames.TryGetValue(kv.Key, out var nm) ? nm : kv.Key;
                    if (kv.Key == state) start = items.Count;
                    items.Add(new GalleryPicture { Source = kv.Value, Title = L10n.Msg.T("workbench.designer_preview.before_latest_change", "older", (older) ? "before_your" : "empty", "name", name), Caption = L10n.Msg.T("workbench.designer_preview.design_homes_screen_before_latest_change", "older", (older) ? "before_your" : "empty", "name", name) });
                }
            }
            if (items.Count > 0) ShowGallery(items, start, note);
        }

        bool IsEmptySource(string key) { lock (pvEmpty) return pvEmpty.Contains(key); }

        /// <summary>"Preview with": the games the preview is drawn with, closed at first (the sample games unless the person chooses other games)</summary>
        UIElement PreviewWith()
        {
            var body = new StackPanel();
            var pick = new ComboBox { MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left }; AutomationProperties.SetName(pick, L10n.Msg.T("workbench.designer_preview.games_preview"));
            body.Children.Add(T(L10n.Msg.T("workbench.designer_preview.home_drawn_these_games_changes_only_preview"), Ty.Small, false, true, new Thickness(0, 0, 0, 6)));
            body.Children.Add(pick);
            bool filled = false;
            void Fill()
            {
                if (filled) return; filled = true;
                var now = PreviewSourceNow();
                foreach (var s in PreviewSources(true)) pick.Items.Add(new ComboBoxItem { Content = s.Label, Tag = s.Key, IsSelected = s.Key == now?.Key });
                pick.SelectionChanged += (s, e) =>
                {
                    var k = (pick.SelectedItem as ComboBoxItem)?.Tag as string; if (k == null || k == PreviewSourceNow()?.Key) return;
                    pvPick = k; pvFailed = false; pvBlocked = null; RequestPreview(); pvRefresh?.Invoke();
                };
            }
            var d = Disclosure(L10n.Msg.T("workbench.designer_preview.preview", "short_case", (PreviewSourceNow()?.Short != null) ? "value" : "no_games", "short", (PreviewSourceNow()?.Short != null) ? (object)(PreviewSourceNow()?.Short) : ""), body, false);
            if (d is StackPanel sp && sp.Children[0] is ToggleButton tb) tb.Checked += (s, e) => Fill();
            return d;
        }

        /// <summary>placement guides over the actual HOME (Layout &amp; Folders, when asked): the screen's safe area, the theme's controls that
        /// stay, and each group of controls where the design puts it; never the preview itself</summary>
        void DrawGuides(Canvas cv, HomeDesign h, bool on)
        {
            cv.Children.Clear(); if (!on) return;
            void Put(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); cv.Children.Add(e); }
            Put(new Rectangle { Width = 1280 - 2 * DesignProfile.Margin, Height = 720 - 2 * DesignProfile.Margin, Stroke = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), StrokeDashArray = new DoubleCollection { 6, 6 }, StrokeThickness = 2 }, DesignProfile.Margin, DesignProfile.Margin);
            Border Box(double w, double hh, Brush line, string text) => new Border { Width = w, Height = hh, BorderBrush = line, BorderThickness = new Thickness(3), Background = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)),
                Child = new Border { Background = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 17, Margin = new Thickness(6, 0, 6, 1) } } };
            foreach (var f in DesignProfile.FixedControls(h.BaseTheme)) Put(Box(f.box[2] - f.box[0], f.box[3] - f.box[1], Brushes.Gray, L10n.Msg.T("workbench.designer_preview.control_stays", "control", Cap(f.name))), f.box[0], f.box[1]);
            var placed = h.ControlRegions; var ap = h.Document["appearance"] as JObj ?? new JObj();
            foreach (var ui in DesignProfile.UiOrder)
            {
                var b = DesignProfile.RegionBox(h.BaseTheme, ui); if (b == null) continue;
                double x = b[0], y = b[1]; if (placed.TryGetValue(ui, out var r) && r["x"] is long rx && r["y"] is long ry) { x = rx; y = ry; }
                Put(Box(b[2] - b[0], b[3] - b[1], Hex(ap["accent_color"] as string ?? "#e4000f"), Cap(DesignProfile.UiName(ui))), x, y);
            }
        }

        // ------------------------------------------------------------------ every screen (Review & Save)
        async void ShowEveryScreen()
        {
            var h = design; if (h == null) { ShowDesigner(); return; }
            var cannot = PreviewCannot(h); if (cannot != null) { Tell(L10n.Msg.T("workbench.designer_preview.every_screen_cannot_shown_yet"), cannot.Value.text); return; }
            var renderer = PreviewRenderer(); var src = PreviewSourceNow();
            if (renderer == null || src == null) { Tell(L10n.Msg.T("workbench.designer_preview.every_screen_cannot_shown_here"), renderer == null ? L10n.Msg.T("workbench.designer_preview.copy_workbench_does_not_console_homes_program") : L10n.Msg.T("workbench.designer_preview.copy_workbench_does_not_ccs_home_draw")); return; }
            var key = h.ContentSha256 + "|" + src.Key;
            if (pvShots != null && pvShotsKey == key && pvShotsCheck != null) { EveryScreenPage(h, src, pvShotsCheck, pvShots); return; }
            pvShotsCancel?.Cancel();
            var cts = new CancellationTokenSource(); bool canceled = false;
            var pv = new ProgressView(this, L10n.Msg.T("workbench.designer_preview.drawing_every_screen"), L10n.Msg.T("workbench.designer_preview.design_drawn_every_screen_home_here_pc_nothing", "short", src.Short), L10n.Msg.T("workbench.window_shared.cancel"), () => { canceled = true; cts.Cancel(); ShowDesignEditor(); });
            Show(pv.Panel, "progress");
            RenderCheckResult r; Dictionary<string, BitmapSource> shots;
            try
            {
                var work = PreviewFolder();
                var pack = await Task.Run(() => PreviewPack(src, work));
                if (canceled || design != h) return;
                var compiled = DesignCompiler.Compile(h, pack.games);
                (r, shots) = await RunCheck(renderer, pack.dir, compiled, key, work, cts.Token, 1);
            }
            catch (Exception ex) when (ex is OperationCanceledException || canceled) { return; }
            catch (Exception ex)
            {
                if (canceled) return;
                var b = ex is AggregateException ae ? ae.GetBaseException() : ex;
                var ep = SectionHead(L10n.Msg.T("workbench.designer_preview.every_screen_could_not_drawn"), L10n.Msg.T("workbench.designer_preview.nothing_changed_design"));
                ep.Children.Add(Note(b is ComposeException ce ? Plain(ce).text : L10n.Msg.T("workbench.designer_preview.something_went_wrong_while_screens_being_drawn"), "bad"));
                ep.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), b.GetType().Name + ": " + b.Message));
                ep.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.try_again"), "Btn", ShowEveryScreen), B(L10n.Msg.T("workbench.window_shared.back_design"), "Btn.Ghost", () => ShowDesignEditor())));
                Show(ep, "design-screens"); return;
            }
            if (canceled || design != h) return;
            if (h.ContentSha256 + "|" + src.Key == key) { pvShots = shots; pvShotsCheck = r; pvShotsKey = key; }
            EveryScreenPage(h, src, r, shots);
        }

        void EveryScreenPage(HomeDesign h, PreviewSource src, RenderCheckResult r, Dictionary<string, BitmapSource> shots)
        {
            var sp = SectionHead(L10n.Msg.T("workbench.designer_preview.every_screen"), r.Ok ? L10n.Msg.T("workbench.designer_preview.every_screen_design_drawn_pc_console_homes_own", "theme_name", ThemeName(r.DesignTheme ?? h.BaseTheme)) : L10n.Msg.T("workbench.designer_preview.some_screens_need_change_before_design_go"));
            if (!r.Ok) sp.Children.Add(Note(string.Join("\n", PlainCheck(r).Select(x => "• " + x)), "warn"));
            var grid = new CardPanel { MinItemWidth = 240, MaxColumns = 3, Gap = 12 };
            var all = new List<GalleryPicture>();   // every screen here, in this order, in one viewer (WB-UX-24)
            foreach (var kv in shots.OrderBy(x => StateOrder(x.Key)))
            {
                var st = r.States.FirstOrDefault(s => s.Theme == r.DesignTheme && s.State == kv.Key); bool ok = st == null || st.Ok;
                var name = StateNames.TryGetValue(kv.Key, out var nm) ? nm : kv.Key; var pic = kv.Value;
                var cell = new StackPanel();
                var im = new Image { Source = pic, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 4) }; RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                var b = new Button { Style = Res<Style>("Wb.Plain"), Content = im, Padding = new Thickness(0) };
                AutomationProperties.SetName(b, L10n.Msg.T("workbench.designer_preview.select_see_larger", "ok", (ok) ? "empty" : "hard_read", "name", name));
                var at = all.Count; all.Add(new GalleryPicture { Source = pic, Title = name, Caption = L10n.Msg.T("workbench.designer_preview.design_homes_screen", "name", name) });
                b.Click += (s, e) => { ShowGallery(all, at, L10n.Msg.T("workbench.designer_preview.drawn_pc_console_homes_own_program_nothing")); b.Focus(); };
                cell.Children.Add(b);
                cell.Children.Add(PictureCaption(L10n.Msg.T("workbench.designer_preview.text", "ok", (ok) ? "empty" : "hard_read", "name", name)));   // the cell is as wide as its picture
                grid.Children.Add(cell);
            }
            if (grid.Children.Count > 0) sp.Children.Add(Card(grid, 12));
            sp.Children.Add(Details(L10n.Msg.T("workbench.window_shared.technical_details"), L10n.Msg.T("workbench.designer_preview.drawn", "renderer", r.Renderer, "label", src.Label),
                r.AddedPeakBytes > 0 ? L10n.Msg.T("workbench.designer_preview.picture_memory_design_adds_worst_moment_measured", "added_peak_bytes", CcsBackup.Engine.Units.Gb(r.AddedPeakBytes), "budget", CcsBackup.Engine.Units.Gb(r.Budget)) : null,
                r.Problems.Count > 0 ? L10n.Msg.T("workbench.window_shared.problems", "join", string.Join("; ", r.Problems)) : null, r.ReportSha256 != null ? L10n.Msg.T("workbench.window_shared.check_report_sha_256", "report_sha256", r.ReportSha256) : null));
            sp.Children.Add(Buttons(B(L10n.Msg.T("workbench.window_shared.back_design"), "Btn.Primary", () => ShowDesignEditor())));
            Show(sp, "design-screens");
        }

        /// <summary>the render check's findings in short sentences (its own words stay in Technical details)</summary>
        internal static List<string> PlainCheck(RenderCheckResult r)
        {
            var l = new List<string>(); void Add(string s) { if (!l.Contains(s)) l.Add(s); }
            var hard = r.States.Where(s => !s.Ok && (r.DesignTheme == null || s.Theme == r.DesignTheme)).OrderBy(s => StateOrder(s.State)).Select(s => StateNames.TryGetValue(s.State, out var n) ? n : s.State).Distinct().ToList();
            foreach (var p in r.Problems)
            {
                if (p.Contains("hard to read")) Add(hard.Count > 0 ? L10n.Msg.T("workbench.designer_preview.some_text_hard_read_over_pictures", "join", string.Join(", ", hard.Take(6))) : L10n.Msg.T("workbench.designer_preview.some_text_hard_read_over_pictures_2"));
                else if (p.Contains("decoded pictures") || p.Contains("memory budget") || p.Contains("decoded memory")) Add(L10n.Msg.T("workbench.designer_preview.these_pictures_too_large_choose_smaller_pictures"));
                else if (p.Contains("has no character")) Add(L10n.Msg.T("workbench.designer_preview.label_uses_letter_font_does_not_change_labels"));
                else if (p.Contains("does not fit its panel") || p.Contains("panel reaches the screen's edge")) Add(L10n.Msg.T("workbench.designer_preview.some_menu_text_does_not_fit_these_fonts_choose"));
                else if (p.Contains("startup picture")) Add(L10n.Msg.T("workbench.designer_preview.startup_picture_cannot_shown_choose_another"));
                else if (p.Contains("set the design aside") || p.Contains("does not check out")) Add(L10n.Msg.T("workbench.designer_preview.home_could_not_use_design"));
                else Add(L10n.Msg.T("workbench.designer_preview.some_screens_did_not_pass_homes_checks"));
            }
            if (l.Count == 0 && !r.Ok) Add(L10n.Msg.T("workbench.designer_preview.some_screens_did_not_pass_homes_checks"));
            return l;
        }
    }
}
