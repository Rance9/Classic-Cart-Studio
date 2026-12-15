// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// CCS Mod and CCS Nucleus on a console Hakchi2 CE 3.9.3 prepared: independent add-ons, each added or removed through hakchi's own route.
//   CCS Mod             the CCS HOME tile in Original Menu (Nintendo's own menu) and CCS HOME's package; no power-on action of its own
//   CCS Nucleus         what opens at power-on: Original Menu or CCS HOME, started directly (package ccs-nucleus)
//   its chooser         a screen at start to choose, the owner's own system images and the menu entry (package ccs-nucleus-chooser;
//                       needs CCS Nucleus)
// The console's next normal start runs hakchi's p7080_hmods: it first uninstalls the packages named in $installpath/transfer/uninstall (in
// the order named; each with its own uninstall script, which removes only its own unchanged files), then installs transfer/*.hmod in
// sorted order and then transfer/hmod/*.hmod (the chooser waits there, so CCS Nucleus is installed before it), removes the folder and
// restarts. This engine places those files in the preparation image's session (ccsprep "method" and "unlist"), sets CCS Nucleus's start
// directly on the data storage with the image's own pinned CCS Nucleus program ("nstart"), and sends CCS HOME's package when CCS Mod is
// added, all under its own boundary Gate.MethodWrites; it belongs in Console Restore.
//   1 check     the console identified; hakchi 3.9.3 on its data storage; which add-ons are installed (hakchi's own package lists), CCS
//               Nucleus's start setting, and what already waits in the transfer folder (ccsprep mstate, read-only)
//   2 protect   a complete, verified backup of the console as it is now, in this session
//   3 plan      the add-ons to place (method, one per package), CCS Nucleus's start (nstart) when it stays or arrives, CCS HOME's package
//               when CCS Mod arrives (hput, huse; unless that exact package is in use), and one removal list for the add-ons to remove
//               (unlist: the chooser before CCS Nucleus). Anything already waiting must be exactly this plan's own files (an interrupted
//               earlier run is finished, not written twice); anything else waiting there is refused. A one-time confirmation
//   4 recheck   at the confirmation, before anything is used up or written: the protective backup held open read-only and verified again;
//               the console's state read again and still exactly what the plan saw; the operation record saved before the first write
//   5 write     each step once; each is read back from the storage; the first failure stops every later step
//   6 verify    the console's state read again: exactly the plan's files wait for the next start, and the start reads back as planned
// Nothing is retried or undone automatically. hakchi applies the add-ons at the console's next normal start (then restarts once).
// Update: an add-on installed in an earlier version (ccsprep mstate addon=NAME earlier) is brought to this build's package only when the
// person chooses it (AddonChoice.Update) and names it in the review: the same method step places this build's package, and hakchi's own
// pack_install installs it over the earlier one at the next start. Each package's install accepts only its own unchanged files, removes the
// files the new version no longer carries while unchanged, and keeps a valid registry: what opens at power-on, the last-used and countdown
// settings, the owner's system images and community menus in CCS Nucleus's list, games and saves stay as they are.
// The console's own Auto-Shutdown (AutoShutdownSetting) is chosen on the same pages and goes into the same review: written by its own
// step (ccsprep ashut) only when the review shows a change, then read back. The preparation image runs without the console's menu, so
// nothing can switch the console off or write the setting back while it is written.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsBackup.Engine
{
    /// <summary>the add-ons' packages (the preparation image carries them, pinned: its MANIFEST.json "methods")</summary>
    public static class Methods
    {
        public const string Mod = "ccs-mod", Nucleus = "ccs-nucleus", Chooser = "ccs-nucleus-chooser";
        public static readonly string[] Steps = { "method", "nstart", "unlist", "ashut" };
        public static readonly string[] Packages = { Mod, Nucleus, Chooser };
        public static bool IsPackage(string n) => Array.IndexOf(Packages, n) >= 0;
        public static string Label(string package) => package == Mod ? "CCS Mod" : package == Nucleus ? "CCS Nucleus" : package == Chooser ? global::CcsBackup.L10n.Msg.T("workbench.method_engine.ccs_nucleus_s_chooser") : "none";
        /// <summary>the package's SHA-256 as this build's preparation image carries it (null when the image does not carry it)</summary>
        public static string Sha256(string package) => RecoveryImages.MethodSha(package);
        /// <summary>the removal list hakchi reads (the names, in order, on one line), and its SHA-256</summary>
        public static string ListSha256(IEnumerable<string> packages) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.ASCII.GetBytes(string.Join(" ", packages) + "\n"))); }
        /// <summary>where a package waits in hakchi's transfer folder (the chooser in hmod/, installed after CCS Nucleus)</summary>
        public static string Waiting(string package) => (package == Chooser ? "hmod/" : "") + package + ".hmod";
        /// <summary>the add-ons the console has in an earlier version than this build's (ccsprep mstate addon=NAME earlier), in install order</summary>
        public static List<string> Earlier(MethodState st) => Packages.Where(p => st.Installed(p) && st.AddonVersion(p) == "earlier").ToList();
    }

    /// <summary>the add-ons a console has, or should have: CCS Mod (the CCS HOME tile), CCS Nucleus (none, direct, or with its chooser) and
    /// what opens at power-on while CCS Nucleus is there (native: Original Menu; ccs-home: CCS HOME, which needs CCS Mod)</summary>
    public sealed class AddonChoice
    {
        public bool Mod; public string Nucleus = "none";
        /// <summary>with CCS Nucleus: what opens first (its registry's default): native (Original Menu), ccs-home (CCS HOME), or another option
        /// the console already has as its default (an owner's system image or a community menu, set on the console), which is kept as it is</summary>
        public string Start = "native";
        /// <summary>with CCS Nucleus: what starts by itself: "menu" (Start, after the countdown), "last" (the menu used last; with no countdown it is
        /// only selected first) or "wait" (no countdown: nothing starts until a choice)</summary>
        public string Auto = "menu";
        /// <summary>the countdown's seconds (CCS Nucleus's timeout, 1 to 99; 0 only with "last"). New choices count 10; a console's own value,
        /// as its startup chooser's settings set it, is kept unless the person changes that setting</summary>
        public int Seconds = Countdown;
        /// <summary>with its chooser: whether the chooser shows at every start (the chooser's own setting Show This Screen at Start); off, what
        /// opens first opens straight away and the chooser opens from CCS Nucleus in Original Menu or Choose Another Menu in CCS HOME</summary>
        public bool AtStart = true;
        /// <summary>the name of a kept default other than Original Menu and CCS HOME, as the console names it (shown, never written)</summary>
        public string StartName;
        /// <summary>bring the add-ons that stay, installed in an earlier version, to this build's packages (named in the review)</summary>
        public bool Update;
        /// <summary>the console's own Auto-Shutdown (AutoShutdownSetting.Choices): "default" (Off the first time Classic Cart Studio sets up
        /// the console, or when its file has gone since Off was chosen here; otherwise the console's own setting kept), "off", "on" or "keep"
        /// (left as it is)</summary>
        public string AutoShutdown = "default";
        public const int Countdown = 10;
        public static readonly string[] NucleusProfiles = { "none", "direct", "chooser" };
        static readonly Regex IdRe = new Regex("^[a-z0-9][a-z0-9-]{0,30}$");
        /// <summary>Original Menu or CCS HOME (the menus every page offers); anything else is a kept default</summary>
        public static bool Standard(string start) => start == "native" || start == "ccs-home";
        public string Selection => Auto == "last" ? "last" : "default";
        public int Timeout => Auto == "wait" ? 0 : Seconds;
        /// <summary>the startup chooser shows at power-on</summary>
        public bool Shown => Nucleus == "chooser" && AtStart;
        public AddonChoice Copy() => (AddonChoice)MemberwiseClone();
        public static AddonChoice FromState(MethodState st)
        {
            var sp = st.StartParts; bool nucleus = st.Installed(Methods.Nucleus);
            int t = sp == null ? Countdown : int.Parse(sp[4], CultureInfo.InvariantCulture);
            var c = new AddonChoice
            {
                Mod = st.Installed(Methods.Mod),
                Nucleus = !nucleus ? "none" : st.Installed(Methods.Chooser) ? "chooser" : "direct",
                Start = sp == null ? "native" : nucleus || Standard(sp[0]) ? sp[0] : "native",
                Auto = sp == null ? "menu" : sp[3] == "last" ? "last" : t == 0 ? "wait" : "menu",
                AtStart = sp == null || sp[1] == "always",
            };
            c.Seconds = sp == null || c.Auto == "wait" ? Countdown : t;
            if (!Standard(c.Start)) c.StartName = st.OptionName(c.Start);
            return c;
        }
        public static AddonChoice FromJson(Dictionary<string, object> j) => j == null ? null : new AddonChoice
        {
            Mod = j.B("mod"), Nucleus = j.S("nucleus") ?? "none", Start = j.S("start") ?? "native", Auto = j.S("auto") ?? "menu",
            Seconds = (int)Math.Max(-1, Math.Min(100, j.L("countdown", Countdown))), AtStart = !j.ContainsKey("at_start") || j.B("at_start"),
            StartName = j.S("start_name"), Update = j.B("update"), AutoShutdown = j.ContainsKey("auto_shutdown") ? j.S("auto_shutdown") : "default",
        };
        /// <summary>null, or why this choice cannot be made</summary>
        public string Problem()
        {
            if (Array.IndexOf(NucleusProfiles, Nucleus) < 0) return global::CcsBackup.L10n.Msg.T("workbench.method_engine.choose_whether_ccs_nucleus_is_added");
            if (Array.IndexOf(AutoShutdownSetting.Choices, AutoShutdown) < 0) return global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_choose");
            if (Start == null || !IdRe.IsMatch(Start)) return global::CcsBackup.L10n.Msg.T("workbench.method_engine.choose_what_opens_when_the_console");
            if (Auto != "menu" && Auto != "last" && Auto != "wait") return global::CcsBackup.L10n.Msg.T("workbench.method_engine.choose_what_the_startup_chooser_starts");
            if (Seconds < 0 || Seconds > 99 || Seconds == 0 && Auto == "menu") return global::CcsBackup.L10n.Msg.T("workbench.method_engine.choose_how_long_the_startup_chooser");
            if (Nucleus != "none" && Start == "ccs-home" && !Mod) return global::CcsBackup.L10n.Msg.T("workbench.method_engine.ccs_home_opens_at_power_on");
            return null;
        }
        /// <summary>the start setting CCS Nucleus keeps for this choice: "DEFAULT CHOOSER HOME SELECTION TIMEOUT" (ccsprep nstart), null without
        /// CCS Nucleus. Every part comes from the choice, which starts from the console's own setting, so a part the person did not change is
        /// written exactly as the console has it</summary>
        public string StartLine => Nucleus == "none" ? null : Start + " " + (Shown ? "always" : "never") + " " + (Mod ? "on" : "off") + " " + Selection + " " + Timeout.ToString(CultureInfo.InvariantCulture);
        /// <summary>what opens first, by name</summary>
        public string StartMenuName => Start == "ccs-home" ? "CCS HOME" : Start == "native" ? global::CcsBackup.L10n.Msg.T("workbench.method_engine.original_menu") : StartName ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.menu_set_on_the_console");
        public static string SecondsText(int n) => n.ToString(CultureInfo.InvariantCulture) + (n == 1 ? " second" : " seconds");
        /// <summary>with CCS Nucleus: what happens at power-on after the chooser appears, or what opens straight away (the pages' words)</summary>
        public string AutoText
        {
            get
            {
                var name = StartMenuName;
                if (!Shown) return global::CcsBackup.L10n.Msg.T("workbench.method_engine.opens_straight_away", "form", (Auto == "last" ? "yes" : "no") + "_" + (Nucleus == "chooser" ? "yes" : "no"), "name", name);
                if (Timeout == 0) return Auto == "last" ? global::CcsBackup.L10n.Msg.T("workbench.method_engine.nothing_starts_until_you_choose_the", "name", name) : global::CcsBackup.L10n.Msg.T("workbench.method_engine.nothing_starts_until_you_choose");
                return Auto == "last" ? global::CcsBackup.L10n.Msg.T("workbench.method_engine.if_you_do_nothing_the_menu", "seconds_text", SecondsText(Seconds), "name", name)
                    : global::CcsBackup.L10n.Msg.T("workbench.method_engine.if_you_do_nothing_starts_in", "name", name, "seconds_text", SecondsText(Seconds));
            }
        }
        public string StartText
        {
            get
            {
                if (Nucleus == "none") return global::CcsBackup.L10n.Msg.T("workbench.method_engine.when_the_console_is_turned_on", "mod", (Mod ? "yes" : "no"));
                var name = StartMenuName;
                if (!Shown) return global::CcsBackup.L10n.Msg.T("workbench.method_engine.when_the_console_is_turned_on_opens_straight", "form", (Auto == "last" ? "yes" : "no") + "_" + (Nucleus == "chooser" ? "yes" : "no"), "name", name);
                return global::CcsBackup.L10n.Msg.T("workbench.method_engine.when_the_console_is_turned_on_the_startup", "form", (Timeout == 0 ? "yes" + "_" + (Auto == "last" ? "yes" : "no") : "no" + "_" + (Auto == "last" ? "yes" : "no")), "name", !(Timeout == 0) && !(Auto == "last") || !(Timeout == 0) && (Auto == "last") || (Timeout == 0) && (Auto == "last") ? (object)(name) : null, "seconds_text", !(Timeout == 0) && !(Auto == "last") || !(Timeout == 0) && (Auto == "last") ? (object)(SecondsText(Seconds)) : null);
            }
        }
        public JObj ToJson() => new JObj { { "mod", Mod }, { "nucleus", Nucleus }, { "start", Start }, { "auto", Auto }, { "countdown", Seconds }, { "at_start", AtStart }, { "start_name", StartName }, { "update", Update }, { "auto_shutdown", AutoShutdown } };
        /// <summary>the add-on packages this choice keeps on the console</summary>
        public bool Keeps(string package) => package == Methods.Mod ? Mod : package == Methods.Nucleus ? Nucleus != "none" : package == Methods.Chooser && Nucleus == "chooser";
        /// <summary>the same add-ons and, with CCS Nucleus, exactly the same start setting</summary>
        public bool SameAs(AddonChoice o) => o != null && o.Mod == Mod && o.Nucleus == Nucleus && (Nucleus == "none" || o.StartLine == StartLine);
    }

    /// <summary>ccsprep mstate: hakchi's version, the hakchi packages installed, CCS Nucleus's start setting and what waits in hakchi's
    /// transfer folder</summary>
    public sealed class MethodState
    {
        public bool Ok; public string Problem, Hakchi, Registry; public bool TransferLink; public long Free = -1;
        /// <summary>CCS Nucleus's start setting (ccsprep mstate start): "DEFAULT CHOOSER HOME SELECTION TIMEOUT", none or invalid</summary>
        public string Start;
        public string[] StartParts => Start != null && Start.Split(' ').Length == 5 ? Start.Split(' ') : null;
        public string StartDefault => StartParts?[0];
        /// <summary>the registry's default option's label (ccsprep mstate start_label, base64; null when not reported)</summary>
        public string StartLabel64;
        /// <summary>an option's name as the console shows it: a community menu's label, or the default's label; null when unknown</summary>
        public string OptionName(string id)
        {
            if (Menus.TryGetValue(id, out var m)) return CommunityMenus.Label64Text(m.label64);
            if (id == StartDefault && !string.IsNullOrEmpty(StartLabel64))
                try { var l = Encoding.UTF8.GetString(Convert.FromBase64String(StartLabel64)).Trim(); return l.Length == 0 ? null : l; } catch (FormatException) { }
            return null;
        }
        /// <summary>CCS HOME's package on the console (ccsprep mstate home_*): the copy in use ("absent", "other" or a copy name), each recorded
        /// copy (its MANIFEST.json's SHA-256, whether its folder is there), each installation in progress (attempt -> copy), the saves'
        /// identity file, a link on the way (nothing is written through it), and the RAM free for a transfer (-1: not reported)</summary>
        public string HomePointer; public bool HomeLink; public byte[] HomeIdentity; public long Ram = -1;
        public SortedDictionary<string, (string manifest, bool dir)> HomeCopies = new SortedDictionary<string, (string, bool)>(StringComparer.Ordinal);
        public SortedDictionary<string, string> HomeAttempts = new SortedDictionary<string, string>(StringComparer.Ordinal);
        /// <summary>each recorded copy's details (mstate's home_copy_info): the copy in use before it, exact against its record, its files'
        /// bytes, the space it takes on the storage (KB), its collection name and games, and when it was installed (its record's installed_utc,
        /// this PC's time; null: not recorded), and whether an entry of Original Menu names its files (yes, no, unknown); for the
        /// earlier-versions review</summary>
        public SortedDictionary<string, (string previous, string state, long bytes, long kb, string label, long games, string installed, string named)> HomeInfo = new SortedDictionary<string, (string, string, long, long, string, long, string, string)>(StringComparer.Ordinal);
        /// <summary>the copy in use is a recorded copy of exactly this package (its MANIFEST.json's SHA-256)</summary>
        public bool HomeInUse(string manifestSha) => HomePointer != null && HomeCopies.TryGetValue(HomePointer, out var c) && c.manifest == manifestSha && c.dir;
        /// <summary>CCS Nucleus's registry options as the console reads them: id -> (kind, sha256, bytes)</summary>
        public SortedDictionary<string, (string kind, string sha256, long bytes)> Options = new SortedDictionary<string, (string, string, long)>(StringComparer.Ordinal);
        /// <summary>each community menu choice in CCS Nucleus's registry (ccsprep mstate menu=): id -> (its hakchi package, its program on the
        /// console, its label as base64)</summary>
        public SortedDictionary<string, (string package, string program, string label64)> Menus = new SortedDictionary<string, (string, string, string)>(StringComparer.Ordinal);
        /// <summary>each add-on on the console against this build's own package (ccsprep mstate addon=NAME STATE): "current" (its package record,
        /// and CCS Nucleus's program, are this build's), "earlier" (another version), "none" (hakchi does not list it)</summary>
        public SortedDictionary<string, string> AddonVersions = new SortedDictionary<string, string>(StringComparer.Ordinal);
        /// <summary>an add-on's state (null when the console did not say)</summary>
        public string AddonVersion(string package) => AddonVersions.TryGetValue(package, out var v) ? v : null;
        /// <summary>CCS Nucleus's: whether its installed program can read a community menu's choice ("current")</summary>
        public string NucleusProgram => AddonVersion(Methods.Nucleus);
        public List<string> Packages = new List<string>(); public SortedDictionary<string, string> Waiting = new SortedDictionary<string, string>(StringComparer.Ordinal);
        /// <summary>the console's own Auto-Shutdown setting (ccsprep mstate ashut): "absent" (no file: the model's own), "file SECONDS SHA-256"
        /// or "unknown"; and Classic Cart Studio's note of a choice made in it (ashut_record: none, on, off or unknown). Null: not reported</summary>
        public string Ashut, AshutRecord;
        public static readonly Regex AshutRe = new Regex("^(absent|unknown|file (0|[1-9][0-9]{0,5}) [0-9a-f]{64})$");
        /// <summary>the NES Classic menu's own save and its check file (ccsprep mstate ashut_menu): "absent", "unknown" or "file JSONSHA HASHSHA"
        /// (with the save's bytes in AshutMenuBytes). Null: not reported</summary>
        public string AshutMenu; public byte[] AshutMenuBytes;
        static readonly Regex AshutMenuRe = new Regex("^(absent|unknown|file ([0-9a-f]{64}) ([0-9a-f]{64})(?: ([A-Za-z0-9+/]*={0,2}))?)$");
        /// <summary>the earlier save kept by a second name while ccsprep ashut moves the save and its check file (ccsprep mstate ashut_menu_old):
        /// "none", "unknown" or "file SHA" (with its bytes in AshutMenuOldBytes). Null: not reported</summary>
        public string AshutMenuOld; public byte[] AshutMenuOldBytes;
        static readonly Regex AshutMenuOldRe = new Regex("^(none|unknown|file ([0-9a-f]{64}) ([A-Za-z0-9+/]*={0,2}))$");
        /// <summary>the menu's save as MenuSave.State sees it ("set", "unset", "absent", "interrupted" (MenuSave.Interrupted) or "unverified";
        /// null: not reported)</summary>
        public string AshutMenuState => AshutMenu == null ? null : AshutMenu == "absent" ? "absent" : AshutMenu == "unknown" || AshutMenuBytes == null ? "unverified"
            : MenuSave.Interrupted(AshutMenuBytes, AshutMenu.Split(' ')[2], AshutMenuOldBytes) ? "interrupted" : MenuSave.State(AshutMenuBytes, AshutMenu.Split(' ')[2]);
        public bool Installed(string package) => Packages.Contains(package);
        /// <summary>the state as one text (its digest binds a plan to it); withAutoShutdown false: without the Auto-Shutdown lines (to tell
        /// which part changed)</summary>
        public string Canonical(bool withAutoShutdown = true) => (withAutoShutdown ? (Ashut != null ? "ashut=" + Ashut + "\n" : "") + (AshutRecord != null ? "ashut_record=" + AshutRecord + "\n" : "") + (AshutMenu != null ? "ashut_menu=" + AshutMenu + "\n" : "") + (AshutMenuOld != null ? "ashut_menu_old=" + AshutMenuOld + "\n" : "") : "") + "hakchi=" + Hakchi + "\n" + string.Join("", Packages.OrderBy(x => x, StringComparer.Ordinal).Select(p => "package=" + p + "\n")) + "start=" + Start + "\n"
            + string.Join("", Waiting.Select(w => "waiting=" + w.Key + " " + w.Value + "\n")) + (TransferLink ? "transfer=link\n" : "")
            + (StartLabel64 != null ? "start_label=" + StartLabel64 + "\n" : "") + "registry=" + Registry + "\n" + string.Join("", Options.Select(o => "option=" + o.Key + " " + o.Value.kind + " " + o.Value.sha256 + " " + o.Value.bytes.ToString(CultureInfo.InvariantCulture) + "\n"))
            + string.Join("", Menus.Select(m => "menu=" + m.Key + " " + m.Value.package + " " + m.Value.program + " " + m.Value.label64 + "\n")) + string.Join("", AddonVersions.Select(a => "addon=" + a.Key + " " + a.Value + "\n"))
            + (HomeLink ? "home=link\n" : "home_pointer=" + HomePointer + "\n" + string.Join("", HomeCopies.Select(c => "home_copy=" + c.Key + " " + c.Value.manifest + " " + (c.Value.dir ? "dir" : "nodir") + "\n"))
               + string.Join("", HomeInfo.Select(c => "home_copy_info=" + c.Key + " " + (c.Value.previous ?? "-") + " " + c.Value.state + " " + c.Value.bytes + " " + c.Value.kb + " " + (c.Value.label ?? "-") + " " + c.Value.games + " " + (c.Value.installed ?? "-") + " " + c.Value.named + "\n"))
               + string.Join("", HomeAttempts.Select(a => "home_attempt=" + a.Key + " " + a.Value + "\n")) + "home_identity=" + (HomeIdentity == null ? "absent" : Convert.ToBase64String(HomeIdentity)) + "\n");
        public string Digest(bool withAutoShutdown = true) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes(Canonical(withAutoShutdown)))); }
        public JObj ToJson() => new JObj { { "hakchi", Hakchi }, { "packages", Packages.ToList() }, { "addons", Ok ? AddonChoice.FromState(this).ToJson() : null }, { "start", Start },
            { "waiting", Waiting.Select(w => (object)new JObj { { "name", w.Key }, { "sha256", w.Value } }).ToList() },
            { "free_bytes", Free }, { "registry", Registry }, { "options", Options.Select(o => (object)new JObj { { "id", o.Key }, { "kind", o.Value.kind }, { "sha256", o.Value.sha256 }, { "bytes", o.Value.bytes } }).ToList() },
            { "menus", Menus.Select(x => (object)new JObj { { "id", x.Key }, { "package", x.Value.package }, { "program", x.Value.program }, { "label", CommunityMenus.Label64Text(x.Value.label64) } }).ToList() }, { "addon_versions", AddonVersions.Select(a => (object)new JObj { { "name", a.Key }, { "state", a.Value } }).ToList() },
            { "home", new JObj { { "in_use", HomeLink ? "link" : HomePointer }, { "copies", HomeCopies.Select(c => (object)new JObj { { "copy", c.Key }, { "manifest_sha256", c.Value.manifest }, { "folder", c.Value.dir } }).ToList() },
                { "unfinished", HomeAttempts.Select(a => (object)new JObj { { "attempt", a.Key }, { "copy", a.Value } }).ToList() }, { "saves_identity", HomeIdentity != null }, { "ram_free_bytes", Ram } } },
            { "auto_shutdown", new JObj { { "file", Ashut }, { "record", AshutRecord }, { "menu_save", AshutMenu }, { "menu_save_old", AshutMenuOld }, { "menu_save_state", AshutMenuState } } }, { "digest", Digest() } };
        static readonly Regex Name = new Regex("^(hmod/)?[A-Za-z0-9._+-]{1,120}$");
        /// <summary>the console did not read its state because an earlier request to it has not ended there (Problem says so)</summary>
        public bool Outstanding;
        public static MethodState Parse(string text, int code)
        {
            var m = new MethodState(); var lines = (text ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (code != 0 || lines.LastOrDefault() != "result mstate ok")
            {
                var res = lines.LastOrDefault(l => l.StartsWith("result mstate "));
                // an earlier request still runs on the console (ccsprep rlease): nothing was read, and nothing may be decided from an earlier read
                m.Outstanding = res == "result mstate refused request-outstanding";
                m.Problem = m.Outstanding ? global::CcsBackup.L10n.Msg.T("workbench.method_engine.request_outstanding") : res ?? global::CcsBackup.L10n.Msg.T("workbench.method_engine.console_did_not_report_its_hakchi", "code", code.ToString()); return m;
            }
            foreach (var l in lines)
            {
                var i = l.IndexOf('='); if (i <= 0) continue; var k = l.Substring(0, i); var v = l.Substring(i + 1);
                if (k == "hakchi") m.Hakchi = v;
                else if (k == "package") { if (!Name.IsMatch(v) || v.Contains("/")) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_package_name"); return m; } m.Packages.Add(v); }
                else if (k == "start") { if (!Regex.IsMatch(v, "^((native|ccs-home|[a-z0-9][a-z0-9-]{0,31}) (always|never) (on|off) (default|last) ([0-9]{1,2})|none|invalid)$")) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_start_setting"); return m; } m.Start = v; }
                else if (k == "start_label") { if (!Regex.IsMatch(v, "^[A-Za-z0-9+/]{0,160}={0,2}$")) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_start_setting_name"); return m; } m.StartLabel64 = v; }
                else if (k == "transfer" && v == "link") m.TransferLink = true;
                else if (k == "free") { if (!long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out m.Free)) m.Free = -1; }
                else if (k == "registry") m.Registry = v;
                else if (k == "option")
                {
                    var o = v.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (o.Length < 2 || !Regex.IsMatch(o[0], "^[a-z0-9][a-z0-9-]{0,31}$")) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_registry_option"); return m; }
                    long n = 0; if (o.Length > 3) long.TryParse(o[3], NumberStyles.None, CultureInfo.InvariantCulture, out n);
                    m.Options[o[0]] = (o[1], o.Length > 2 && Hex.IsHex(o[2], 64) ? o[2] : null, n);
                }
                else if (k == "waiting") { var s = v.Split(' '); if (s.Length != 2 || !Name.IsMatch(s[0]) || !(Hex.IsHex(s[1], 64) || s[1] == "other")) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_file_in_hakchi_s_transfer"); return m; } m.Waiting[s[0]] = s[1]; }
                else if (k == "menu")
                {
                    var s = v.Split(' ');
                    if (s.Length != 4 || !Regex.IsMatch(s[0], "^[a-z0-9][a-z0-9-]{0,31}$") || !CommunityCatalog.PackageRe.IsMatch(s[1]) || !Regex.IsMatch(s[2], "^/var/lib/hakchi/rootfs/[A-Za-z0-9._/-]{1,170}$") || !Regex.IsMatch(s[3], "^[A-Za-z0-9+/]{4,120}={0,2}$"))
                    { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_community_menu_choice"); return m; }
                    m.Menus[s[0]] = (s[1], s[2], s[3]);
                }
                else if (k == "addon") { var s2 = v.Split(' '); if (s2.Length != 2 || !Methods.IsPackage(s2[0]) || s2[1] != "current" && s2[1] != "earlier" && s2[1] != "none") { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_add_on_version"); return m; } m.AddonVersions[s2[0]] = s2[1]; }
                else if (k == "home" && v == "link") m.HomeLink = true;
                else if (k == "home_pointer") { if (!(v == "absent" || v == "other" || HomePackage.CopyRe.IsMatch(v))) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_home_pointer"); return m; } m.HomePointer = v; }
                else if (k == "home_copy") { var s = v.Split(' '); if (s.Length != 3 || !HomePackage.CopyRe.IsMatch(s[0]) || !(Hex.IsHex(s[1], 64) || s[1] == "-") || s[2] != "dir" && s[2] != "nodir") { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_home_copy_record"); return m; } m.HomeCopies[s[0]] = (s[1] == "-" ? null : s[1], s[2] == "dir"); }
                else if (k == "home_copy_info")
                {
                    var s7 = v.Split(' '); long bb = -1, kk = -1, gg = -1; string lab = null;
                    bool ok7 = s7.Length == 9 && (s7[7] == "-" || HomeArchive.InstalledRe.IsMatch(s7[7])) && (s7[8] == "yes" || s7[8] == "no" || s7[8] == "unknown") && HomePackage.CopyRe.IsMatch(s7[0]) && (s7[1] == "-" || HomePackage.CopyRe.IsMatch(s7[1])) && (s7[2] == "exact" || s7[2] == "differs" || s7[2] == "nodir")
                        && (s7[3] == "-" || long.TryParse(s7[3], NumberStyles.None, CultureInfo.InvariantCulture, out bb)) && (s7[4] == "-" || long.TryParse(s7[4], NumberStyles.None, CultureInfo.InvariantCulture, out kk))
                        && (s7[6] == "-" || long.TryParse(s7[6], NumberStyles.None, CultureInfo.InvariantCulture, out gg));
                    if (!ok7) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_home_copy_detail"); return m; }
                    if (s7[5] != "-") { try { lab = Json.Parse("{\"l\": \"" + Encoding.UTF8.GetString(Convert.FromBase64String(s7[5])) + "\"}").S("l"); } catch (Exception) { lab = null; } }
                    m.HomeInfo[s7[0]] = (s7[1] == "-" ? null : s7[1], s7[2], bb, kk, lab, gg, s7[7] == "-" ? null : s7[7], s7[8]);
                }
                else if (k == "home_attempt") { var s = v.Split(' '); if (s.Length != 2 || !Hex.IsHex(s[0], 8) || !(HomePackage.CopyRe.IsMatch(s[1]) || s[1] == "-")) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_home_installation_record"); return m; } m.HomeAttempts[s[0]] = s[1]; }
                else if (k == "home_identity") { if (v == "absent") m.HomeIdentity = null; else try { m.HomeIdentity = Convert.FromBase64String(v); } catch (FormatException) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unreadable_saves_identity"); return m; } }
                else if (k == "ram") { if (!long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out m.Ram)) m.Ram = -1; }
                else if (k == "ashut") { if (!AshutRe.IsMatch(v)) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_auto_shutdown"); return m; } m.Ashut = v; }
                else if (k == "ashut_record") { if (v != "none" && v != "on" && v != "off" && v != "unknown") { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_auto_shutdown"); return m; } m.AshutRecord = v; }
                else if (k == "ashut_menu")
                {   // the save itself comes as base64 and must be the bytes its SHA-256 names
                    var mm = AshutMenuRe.Match(v); byte[] mb = null;
                    if (mm.Success && mm.Groups[2].Success)
                    {
                        try { mb = Convert.FromBase64String(mm.Groups[4].Success ? mm.Groups[4].Value : ""); } catch (FormatException) { mb = null; }
                        if (mb == null || mb.Length > MenuSave.Max || MenuSave.Sha(mb) != mm.Groups[2].Value) mm = Match.Empty;
                    }
                    if (!mm.Success) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_auto_shutdown"); return m; }
                    m.AshutMenu = mm.Groups[2].Success ? "file " + mm.Groups[2].Value + " " + mm.Groups[3].Value : v; m.AshutMenuBytes = mb;
                }
                else if (k == "ashut_menu_old")
                {   // the same: its bytes must be the ones its SHA-256 names
                    var mo = AshutMenuOldRe.Match(v); byte[] ob = null;
                    if (mo.Success && mo.Groups[2].Success)
                    {
                        try { ob = Convert.FromBase64String(mo.Groups[3].Value); } catch (FormatException) { ob = null; }
                        if (ob == null || ob.Length > MenuSave.Max || MenuSave.Sha(ob) != mo.Groups[2].Value) mo = Match.Empty;
                    }
                    if (!mo.Success) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.unexpected_auto_shutdown"); return m; }
                    m.AshutMenuOld = mo.Groups[2].Success ? "file " + mo.Groups[2].Value : v; m.AshutMenuOldBytes = ob;
                }
            }
            if (m.Hakchi == null || m.Start == null || m.Registry == null || m.HomePointer == null && !m.HomeLink) { m.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.console_s_answer_was_incomplete"); return m; }
            m.Ok = true; return m;
        }
    }

    /// <summary>The console's own Auto-Shutdown, with the same rules as Classic Cart Studio's console engine (tools/companion/console_engine
    /// ccs_install.py auto_shutdown_state and auto_shutdown_review). The console's menu manager switches the console off after a time without
    /// controller input; it reads the time when it starts its menu, from the profile's shutdown.txt (decimal seconds, 0: never; no file: the
    /// model's own). The NES Classic's Settings screen has it (On is 3600, Off 0; without the file it is On). The Super NES Classic has no such
    /// setting (it stays on) and is left as it is. Classic Cart Studio's note of a choice made in it (/var/lib/ccs/auto-shutdown: "on" or
    /// "off") marks that the setting was chosen once: the default proposes Off only on a console without the note, and keeps the console's own
    /// setting after that (an On chosen here or on the console is never reset). No time is ever made up: an On kept keeps its own seconds.</summary>
    public static class AutoShutdownSetting
    {
        public const string FilePath = "/var/lib/clover/profiles/0/shutdown.txt", RecordPath = "/var/lib/ccs/auto-shutdown";
        /// <summary>the NES Classic menu's own On (seconds)</summary>
        public const int On = 3600;
        /// <summary>"keep": left exactly as it is, nothing written (a removal or an update asks nothing about it)</summary>
        public static readonly string[] Choices = { "default", "off", "on", "keep" };
        static readonly Regex FileRe = new Regex("^file (0|[1-9][0-9]{0,5}) ([0-9a-f]{64})$");
        /// <summary>the model shows Auto-Shutdown on its own Settings screen</summary>
        public static bool HasSetting(string model) => model == StorageSpec.NesModel;
        static int? ModelDefault(string model) => model == StorageSpec.NesModel ? On : model == StorageSpec.SnesModel ? 0 : (int?)null;
        /// <summary>the SHA-256 of the setting's file holding exactly these seconds (as ccsprep ashut writes it: the digits, no line end)</summary>
        public static string ValueSha(string value) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.ASCII.GetBytes(value))); }
        public static string Minutes(long seconds) => Math.Max(1, (int)Math.Round(seconds / 60.0)).ToString(CultureInfo.InvariantCulture);

        /// <summary>what a choice does on this console. now: "on", "off", "none" (a model without the setting) or "unknown"; want: "on", "off" or
        /// null (left as it is); change: "value" (the setting changes), "record" (the setting stays; only the note of the choice and/or the
        /// menu's first-Settings flag are written) or null; value: the seconds written (null: the setting stays exactly as it is, a time of the
        /// console's own included); expect: what the write must find there ("absent" or the file's SHA-256; null: no change can be made);
        /// record: the note (null: none yet); recordWant: the note written (null: it already says the choice in force, or cannot be read);
        /// flag: the menu's own first-Settings flag set (Off left in force where Settings has not been opened); lasting: false when Off is
        /// left in force but the menu's own save cannot take the flag; refusal: why the choice cannot be made</summary>
        public sealed class Review
        {
            public bool Setting, Flag, Lasting = true; public string Now = "unknown", Want, Change, Value, Expect, Record = "unknown", RecordWant, NowText, WantText, Text = "", LastingText, Refusal; public int? Seconds;
            /// <summary>the menu's own save as the review read it (MenuSave.State), its SHA-256 and its check file's, and with the flag the new
            /// save and its check value</summary>
            public string Menu, MenuJsonSha, MenuHashSha, NewCheck; public byte[] NewJson;
            public JObj ToJson() => new JObj { { "setting", Setting }, { "now", Now }, { "seconds", Seconds.HasValue ? (object)(long)Seconds.Value : null }, { "want", Want }, { "change", Change }, { "value", Value },
                { "expect", Expect }, { "record", Record }, { "record_want", RecordWant }, { "flag", Flag }, { "menu_save", Menu }, { "lasting", Lasting }, { "lasting_text", LastingText },
                { "now_text", NowText }, { "want_text", WantText }, { "text", Text } };
            /// <summary>the part a plan's digest binds</summary>
            public string DigestLine => "auto-shutdown/2 " + (Change ?? "-") + " " + (Value ?? "-") + " " + (Want ?? "-") + " " + (Expect ?? "-") + " " + (Record ?? "none") + " " + (RecordWant ?? "-")
                + " " + (Flag ? "flag" : "-") + " " + (Menu ?? "-") + " " + (MenuJsonSha ?? "-") + " " + (MenuHashSha ?? "-") + " " + (NewJson == null ? "-" : MenuSave.Sha(NewJson)) + " " + (NewCheck ?? "-");
            /// <summary>the step's arguments (ccsprep ashut VALUE NOTE EXPECT NOTEEXPECT JSONSHA HASHSHA NEWJSONSHA NEWCHECK SIZE)</summary>
            public string[] StepArgs => new[] { Value ?? "keep", RecordWant ?? "keep", Expect, RecordWant == null ? "keep" : Record ?? "none",
                Flag ? MenuJsonSha : "-", Flag ? MenuHashSha : "-", Flag ? MenuSave.Sha(NewJson) : "-", Flag ? NewCheck : "-", Flag ? NewJson.Length.ToString(CultureInfo.InvariantCulture) : "0" };
            /// <summary>the step's input: the new save with the flag (null: none)</summary>
            public byte[] StepInput => Flag ? NewJson : null;
            /// <summary>the step's answer words after "ok" (VALUE NOTE FLAG)</summary>
            public string AnswerWords => (Value ?? "keep") + " " + (RecordWant ?? "keep") + " " + (Flag ? "set" : "keep");
        }

        /// <summary>the setting in plain words (the pages', the review's and the result's)</summary>
        public static string Words(string now, int? seconds) => now == "on" && seconds.HasValue && seconds.Value > 0 && seconds.Value != On
            ? global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_now", "now", "on_time", "minutes", Minutes(seconds.Value))
            : global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_now", "now", now == "on" || now == "off" || now == "none" ? now : "unknown");

        /// <summary>the pages' report: the default's review, whether each explicit choice changes anything on the console (its setting, the
        /// note of the choice or the menu's own save), and the words for Off when it may not last</summary>
        public static JObj ForPages(MethodState st, string model)
        {
            var on = Of(st, model, "on"); var off = Of(st, model, "off");
            return Of(st, model, "default").ToJson().Set("changes_with", new JObj { { "on", on.Refusal == null && on.Change != null }, { "off", off.Refusal == null && off.Change != null } })
                .Set("off_lasting_text", off.Refusal == null && !off.Lasting ? off.LastingText : null);
        }

        /// <summary>the console's setting as ccsprep mstate read it (st null or not read: unknown), and what the choice does there</summary>
        public static Review Of(MethodState st, string model, string choice)
        {
            var r = new Review { Setting = HasSetting(model) }; var def = ModelDefault(model);
            if (st != null && st.Ok && st.Ashut != null)
            {
                var m = FileRe.Match(st.Ashut);
                if (st.Ashut == "absent" && def != null) { r.Seconds = def; r.Expect = "absent"; }
                else if (m.Success) { r.Seconds = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); r.Expect = m.Groups[2].Value; }
                if (r.Seconds.HasValue) r.Now = r.Seconds.Value > 0 ? "on" : r.Setting ? "off" : "none";
                r.Record = st.AshutRecord == "none" ? null : st.AshutRecord == "on" || st.AshutRecord == "off" ? st.AshutRecord : "unknown";
                if (r.Setting) r.Menu = st.AshutMenuState;
            }
            r.NowText = Words(r.Now, r.Seconds);
            if (Array.IndexOf(Choices, choice) < 0) { r.Refusal = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_choose"); return r; }
            // an earlier change of the menu's flag that stopped between its two moves is finished whatever the choice, keep included (only its
            // check file of the save as it is: MenuSave.Interrupted), when the setting itself can be read
            if (choice == "keep" && !(r.Setting && r.Now != "unknown" && r.Menu == "interrupted")) { r.WantText = r.NowText; return r; }
            if (!r.Setting || r.Now == "unknown")
            {
                if (choice != "default") r.Refusal = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_cannot_change", "why", r.Setting ? "unknown" : "none");
                r.WantText = r.NowText; return r;
            }
            // the default: Off the first time Classic Cart Studio sets up the console, and Off again when Off was chosen here and the console's
            // file has gone since (hakchi's network scripts and its download helper delete it, which brings back the model's own one-hour
            // default; the console's own Settings screen writes the file, never deletes it); otherwise the console's own setting is kept
            var want = choice == "keep" ? r.Now : choice == "default" ? (r.Record == null || (r.Record == "off" && r.Expect == "absent") ? "off" : r.Now) : choice;
            bool native = want != r.Now;
            // this program's note of the person's choice: written the first time, and by an explicit choice whenever it says otherwise (also
            // when the console already has that setting, so a later default keeps it); the default never rewrites a note that is there; a note
            // that cannot be read is left as it is
            bool record = choice != "keep" && r.Record != "unknown" && r.Record != want && (choice != "default" || r.Record == null);
            bool flag = want == "off" && r.Menu == "unset" || r.Menu == "interrupted";
            if (native && (r.Expect == null || r.Record == "unknown")) { r.Refusal = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_cannot_change", "why", "unknown"); return r; }
            if (flag && r.Menu == "interrupted")
            {   // the save stays exactly as it is; its own check value is the one written
                r.NewJson = st.AshutMenuBytes; r.NewCheck = MenuSave.Crc(st.AshutMenuBytes); var ms = st.AshutMenu.Split(' '); r.MenuJsonSha = ms[1]; r.MenuHashSha = ms[2];
            }
            else if (flag)
            {
                var ed = MenuSave.Edit(st.AshutMenuBytes);
                if (ed == null) flag = false;   // a save this program cannot change exactly is never written (the review says Off may not last)
                else { r.NewJson = ed.Value.json; r.NewCheck = ed.Value.check; var ms = st.AshutMenu.Split(' '); r.MenuJsonSha = ms[1]; r.MenuHashSha = ms[2]; }
            }
            int value = native ? (want == "off" ? 0 : On) : r.Seconds.Value;
            r.Want = want; r.Flag = flag; r.RecordWant = record ? want : null; r.Value = native ? value.ToString(CultureInfo.InvariantCulture) : null;
            r.Change = native ? "value" : record || flag ? "record" : null; r.WantText = Words(want, value);
            r.Lasting = !(want == "off" && (r.Menu == "absent" || r.Menu == "unverified" || r.Menu == "unset" && !flag));
            if (!r.Lasting) r.LastingText = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_may_not_last");
            if (r.Change != null && choice != "keep") r.Text = global::CcsBackup.L10n.Msg.T("workbench.method_engine.review_auto_shutdown", "how", (native ? "" : "keep_") + want + (want == "on" && value != On ? "_time" : ""), "minutes", want == "on" && value != On ? Minutes(value) : null);
            if (r.Change != null && r.Menu == "interrupted") r.Text = (r.Text + " " + global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_finish_interrupted")).Trim();
            return r;
        }

        /// <summary>the step's expected answer: "ok VALUE NOTE FLAG" or "ok already VALUE NOTE FLAG"</summary>
        public static bool Answer(WriteResult r, Review a) => r.Ok && a != null && (r.Line == "result ashut ok " + a.AnswerWords || r.Line == "result ashut ok already " + a.AnswerWords);
        /// <summary>a failed step that may have left the menu's save between its two moves: it said so, or its answer did not come. Never run
        /// again by itself: the next change's review finds that save and finishes it</summary>
        public static bool MaybeOpen(WriteResult r, Review a) => a != null && a.Flag && (r == null || r.Line == null || (r.Line ?? "").StartsWith("result ashut failed write menu save open", StringComparison.Ordinal));
        /// <summary>the console's state read again shows each part as the review chose it: the setting (or the same file when it stays), the note
        /// when it was written, the menu's save with the flag when it was set</summary>
        public static bool ReadsBack(MethodState after, Review a)
        {
            if (after == null || !after.Ok || a == null || a.Change == null) return false;
            var setting = a.Value != null ? after.Ashut == "file " + a.Value + " " + ValueSha(a.Value) : a.Expect == "absent" ? after.Ashut == "absent" : after.Ashut != null && after.Ashut.StartsWith("file ", StringComparison.Ordinal) && after.Ashut.EndsWith(" " + a.Expect, StringComparison.Ordinal);
            return setting && (a.RecordWant == null || after.AshutRecord == a.RecordWant)
                && (!a.Flag || after.AshutMenu == "file " + MenuSave.Sha(a.NewJson) + " " + MenuSave.Sha(Encoding.ASCII.GetBytes(a.NewCheck)) && after.AshutMenuState == "set");
        }
        /// <summary>what a change record keeps of it</summary>
        public static JObj RecordOf(Review a, MethodState after) => a == null ? null : new JObj { { "change", a.Change }, { "want", a.Want }, { "value", a.Value }, { "record_want", a.RecordWant }, { "flag", a.Flag },
            { "before", a.Now }, { "before_seconds", a.Seconds.HasValue ? (object)(long)a.Seconds.Value : null }, { "file_now", after?.Ashut }, { "record_now", after?.AshutRecord }, { "menu_save_now", after?.AshutMenu } };
    }

    /// <summary>The NES Classic menu's own saved settings (its uisave: home-menu/save/system-save.json in profiles/0, one JSON object) and their
    /// check file (16 capital hexadecimal digits: the CRC-64 of the JSON's bytes, polynomial 0x1B reflected, start 0, no final XOR; found to
    /// match the menu's own saves on both models), with the same rules as Classic Cart Studio's console engine (ccs_install.py menu_save_state
    /// and menu_save_edit). Its Settings screen shows Auto-Shutdown On the first time it opens on an NES Classic (the save's
    /// autoShutdown_initialized not true) and then writes that back: an Off left by this program would be undone by merely opening Settings.
    /// With Off this program sets that one flag (nothing else in the save changes; a save is never created). A save that is absent, larger
    /// than Max, does not check out or cannot be read exactly is never written</summary>
    public static class MenuSave
    {
        public const string Flag = "autoShutdown_initialized"; public const int Max = 65536;
        public const string Path = "/var/lib/clover/profiles/0/home-menu/save/system-save.json";
        static readonly ulong[] Table = MakeTable();
        static ulong[] MakeTable()
        {
            var t = new ulong[256];
            for (int i = 0; i < 256; i++) { ulong h = (ulong)i; for (int j = 0; j < 8; j++) h = (h >> 1) ^ ((h & 1) != 0 ? 0xD800000000000000UL : 0UL); t[i] = h; }
            return t;
        }
        /// <summary>the menu's check of its save: 16 capital hexadecimal digits</summary>
        public static string Crc(byte[] b) { ulong h = 0; foreach (var x in b) h = Table[(h ^ x) & 0xFF] ^ (h >> 8); return h.ToString("X16", CultureInfo.InvariantCulture); }
        public static string Sha(byte[] b) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(b)); }
        static readonly Compose.JsonLimits Limits = new Compose.JsonLimits { MaxBytes = Max, MaxDepth = 64 };
        static JObj Read(byte[] js) { if (js == null || js.Length == 0 || js.Length > Max) return null; try { return Compose.StrictJson.Parse(js, Limits, "save") as JObj; } catch (Compose.ComposeException) { return null; } }
        static bool Unset(JObj d) { var v = d[Flag]; return v == null || v is bool b && !b; }
        /// <summary>the save as read: "set" (its first-Settings flag is set: Settings shows the file's setting), "unset" (Settings would show On the
        /// first time it opens) or "unverified" (anything else: never written); hashSha: its check file's SHA-256</summary>
        public static string State(byte[] js, string hashSha)
        {
            var d = Read(js);
            if (d == null || !d.Any() || hashSha != Sha(Encoding.ASCII.GetBytes(Crc(js)))) return "unverified";
            return Unset(d) ? "unset" : "set";
        }
        /// <summary>a change of the flag by this program that stopped between its two moves: the save is exactly Edit of the earlier save this
        /// program keeps by a second name (old), and the check file (hashSha: its SHA-256) is still exactly that earlier save's, not the save's
        /// own. Finishing it writes only the check value of the save as it is (ccsprep ashut, Classic Cart Studio's worker the same)</summary>
        public static bool Interrupted(byte[] js, string hashSha, byte[] old)
        {
            if (js == null || old == null || old.Length == 0 || old.Length > Max || hashSha == Sha(Encoding.ASCII.GetBytes(Crc(js))) || hashSha != Sha(Encoding.ASCII.GetBytes(Crc(old)))) return false;
            var ed = Edit(old); return ed != null && ed.Value.json.SequenceEqual(js);
        }
        /// <summary>the save with its first-Settings flag set and nothing else changed (the JSON's own bytes kept: the flag added at the end, or a
        /// false or null one made true in place) and its new check value; null when that cannot be done exactly</summary>
        public static (byte[] json, string check)? Edit(byte[] js)
        {
            var d = Read(js); if (d == null || !d.Any() || !Unset(d)) return null;
            string text; try { text = new UTF8Encoding(false, true).GetString(js); } catch (ArgumentException) { return null; }
            const string key = "\"" + Flag + "\"";
            string nt;
            if (d.Has(Flag))
            {
                var hits = Regex.Matches(text, Regex.Escape(key) + "\\s*:\\s*(false|null)");
                if (hits.Count != 1) return null;
                var g = hits[0].Groups[1]; nt = text.Substring(0, g.Index) + "true" + text.Substring(g.Index + g.Length);
            }
            else
            {
                int end = text.TrimEnd().Length;
                if (end == 0 || text[end - 1] != '}') return null;
                nt = text.Substring(0, end - 1) + "," + key + ":true}" + text.Substring(end);
            }
            var nb = new UTF8Encoding(false).GetBytes(nt);
            var nd = Read(nb); if (nd == null) return null;
            // exactly the same members with the same values in the same order, the flag true (added last when it was not there)
            var want = (JObj)Compose.StrictJson.Clone(d); want[Flag] = true;
            if (!Compose.StrictJson.Same(nd, want)) return null;
            return (nb, Crc(nb));
        }
    }

    public sealed class MethodPlan
    {
        public string Hwid, ConsoleTag, Session, Digest, Nonce, Refusal, Text; public DateTime ExpiresUtc;
        public AddonChoice Current, Target;
        /// <summary>the packages placed for hakchi to install (in this order), the removal list (in this order) and its SHA-256, and CCS Nucleus's
        /// start ("DEFAULT CHOOSER HOME") when it is set</summary>
        public List<string> Add = new List<string>(), Remove = new List<string>(); public string ListSha256, StartLine;
        /// <summary>the add-ons installed in an earlier version that this build's packages are placed over (hakchi installs them over the earlier ones)</summary>
        public List<string> Updated = new List<string>();
        public BoundArchive ProtectiveArchive; public MethodState Before;
        /// <summary>CCS HOME's package when CCS Mod is added, sent after the add-ons' files; null when that exact package is already in use</summary>
        public HomeArchive Home; public string HomePrior;
        /// <summary>earlier CCS HOME versions after the switch: the copies the setting keeps and the ones removed (hdrop:COPY steps)</summary>
        public EarlierPlan Earlier;
        /// <summary>the console's own Auto-Shutdown as the review read it and what the choice does there (its step "ashut" only with a change)</summary>
        public AutoShutdownSetting.Review AutoShutdown;
        public string ProtectivePath => ProtectiveArchive?.Path;
        /// <summary>the steps in order: "method:PACKAGE", "nstart", "unlist", then CCS HOME's (hput, huse, hdrop:COPY), then "ashut"</summary>
        public List<string> Steps = new List<string>(), Notes = new List<string>();
        public JObj ToJson() => new JObj
        {
            { "operation", "addons" }, { "current", Current?.ToJson() }, { "target", Target?.ToJson() }, { "console_tag", ConsoleTag }, { "text", Text }, { "steps", Steps }, { "notes", Notes }, { "refusal", Refusal },
            { "add", Add.Select(p => (object)new JObj { { "name", p }, { "sha256", Methods.Sha256(p) } }).ToList() },
            { "update", Updated.Select(p => (object)new JObj { { "name", p }, { "label", Methods.Label(p) }, { "sha256", Methods.Sha256(p) } }).ToList() },
            { "removal_list", Remove.Count == 0 ? null : new JObj { { "names", string.Join(" ", Remove) }, { "sha256", ListSha256 } } }, { "start", StartLine },
            { "home", Home == null ? null : Home.ToJson().Set("replaces", HomePrior) }, { "earlier_home", Earlier?.ToJson() }, { "auto_shutdown", AutoShutdown?.ToJson() },
            { "console_state", Before?.ToJson() }, { "protective_backup", ProtectivePath }, { "evidence", new List<object> { ProtectiveArchive?.ToJson() } },
            { "digest", Digest }, { "nonce", Nonce }, { "expires_utc", ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) },
        };
    }

    /// <summary>State: "scheduled" (hakchi makes the change at the next normal start), "setting-set" (only the console's Auto-Shutdown was
    /// written and read back), stopped, refused</summary>
    public sealed class MethodOutcome { public string State, Problem, RecordFile; public List<string> Done = new List<string>(); public MethodPlan Plan; public bool Ok => State == "scheduled" || State == "setting-set"; }

    public static class MethodEngine
    {
        public const string Subject = "ccs-method";
        /// <summary>a step in plain words</summary>
        public static string StepLabel(string s, MethodPlan p = null)
        {
            if (s.StartsWith("method:", StringComparison.Ordinal)) return global::CcsBackup.L10n.Msg.T("workbench.method_engine.s_package_placed_for_hakchi_to", "label", Methods.Label(s.Substring(7)));
            if (s == "nstart") return global::CcsBackup.L10n.Msg.T("workbench.method_engine.what_opens_at_power_on_set");
            if (s == "ashut") return global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_step");
            if (s == "unlist") return global::CcsBackup.L10n.Msg.T("workbench.method_engine.removal_list_placed_for_hakchi", "form", (p == null ? "yes" : "no"), "list", !(p == null) ? (object)(string.Join(", ", p.Remove.Select(Methods.Label))) : null);
            return HomePackage.StepLabel(s);
        }

        /// <summary>the review's words about the earlier CCS HOME versions: how many the setting keeps and which ones go after the switch</summary>
        public static string EarlierNote(EarlierPlan e)
        {
            var go = e.Remove; var kept = e.Copies.Where(c => c.Copy != e.Current && !go.Contains(c.Copy)).ToList();
            return global::CcsBackup.L10n.Msg.T("workbench.method_engine.earlier_keep", "keep", e.Keep == 0 ? "none" : e.Keep == 1 ? "one" : "other", "count", e.Keep.ToString(System.Globalization.CultureInfo.InvariantCulture)) + " "
                + (kept.Count == 0 ? global::CcsBackup.L10n.Msg.T("workbench.method_engine.earlier_none_stays") : global::CcsBackup.L10n.Msg.T("workbench.method_engine.earlier_stay", "count", kept.Count.ToString()) + " ")
                + (go.Count == 0 ? "" : global::CcsBackup.L10n.Msg.T("workbench.method_engine.earlier_removed", "count", go.Count.ToString()));
        }

        /// <summary>the method steps' expected answers: "ok SHA" or "ok already SHA" (the same bytes were already waiting)</summary>
        internal static bool Answer(WriteResult r, string step, string sha) => r.Ok && Regex.IsMatch(r.Line ?? "", "^result " + step + " ok( already)? " + sha + "$");
        internal static bool StartAnswer(WriteResult r, string line) => r.Ok && (r.Line == "result nstart ok " + line || r.Line == "result nstart ok already " + line);

        /// <summary>what already waits in the transfer folder may be only this plan's own files (an interrupted earlier run): null, or the reason</summary>
        internal static string WaitingProblem(MethodState s, IDictionary<string, string> mine)
        {
            if (s.TransferLink) return global::CcsBackup.L10n.Msg.T("workbench.method_engine.hakchi_s_transfer_folder_is_a");
            var other = s.Waiting.Where(w => !mine.TryGetValue(w.Key, out var sha) || sha != w.Value).Select(w => w.Key).ToList();
            return other.Count == 0 ? null : global::CcsBackup.L10n.Msg.T("workbench.method_engine.something_else_already_waits_in_hakchi", "list", string.Join(", ", other));
        }
        static Dictionary<string, string> Mine(MethodPlan p)
        {
            var mine = p.Add.Concat(p.Updated).ToDictionary(Methods.Waiting, Methods.Sha256, StringComparer.Ordinal);
            if (p.Remove.Count > 0) mine["uninstall"] = p.ListSha256;
            return mine;
        }

        /// <summary>the console's add-ons as they are now, read before anything is chosen (phase 1 only: no write, no backup), so the add-on
        /// pages start from what the console has. refusal: why its add-ons cannot be changed (then st and id may be null)</summary>
        public static (MethodState st, ConsoleIdentity id, string refusal) Current(RecoveryConsole con, EngineContext ctx)
        {
            if (con.Profile != SessionProfile.Prepare) return (null, null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_preparation"));
            ConsoleIdentity id;
            try { id = con.Identify(); Support.CheckForBackup(id, ctx.RecoveryImageId, "addons"); }
            catch (ConsoleRefusedException ex) { return (null, null, ex.Message); }
            var dw = ConsoleData.Refusal(id); if (dw != null) return (null, id, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", dw));
            var st = con.PrepState();
            if (!st.Ok) return (null, id, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_s_hakchi_packages_could_not", "problem", st.Problem));
            if (st.Hakchi != Preparation.PinnedHakchiVersion) return (st, id, HakchiRequirement.Refusal(HakchiRequirement.Detected(st.Hakchi)));
            return (st, id, null);
        }

        /// <summary>the add-on pages' starting point: the console's add-ons and what it starts now (operation "method" or "prepare";
        /// situation "hakchi": Hakchi2 CE 3.9.3's hakchi with these add-ons; "original": the original Nintendo software, no add-ons yet;
        /// "other": anything else, which the plan explains)</summary>
        public static JObj StateEvent(string operation, string situation, ConsoleIdentity id, MethodState st)
        {
            var cur = st != null && st.Ok ? AddonChoice.FromState(st) : new AddonChoice();
            var others = st == null ? new List<string>() : st.Packages.Where(p => !Methods.IsPackage(p)).ToList();
            return new JObj
            {
                { "event", "addon-state" }, { "operation", operation }, { "situation", situation }, { "console_tag", id?.ShortTag },
                { "current", cur.ToJson() }, { "start", st?.Start }, { "start_text", cur.Nucleus == "none" ? null : cur.StartText },
                { "start_kind", st != null && cur.Nucleus != "none" && !AddonChoice.Standard(cur.Start) && st.Options.TryGetValue(cur.Start, out var so) ? so.kind : null },
                { "installed", (st?.Packages ?? new List<string>()).Where(Methods.IsPackage).Cast<object>().ToList() }, { "other_packages", others.Count },
                { "own_images", st == null ? 0 : st.Options.Values.Count(x => x.kind == "owner-root") },
                { "community_menus", st == null ? 0 : st.Options.Values.Count(x => x.kind == "community") },
                { "earlier", (st == null ? new List<string>() : Methods.Earlier(st)).Select(x => (object)new JObj { { "name", x }, { "label", Methods.Label(x) } }).ToList() },
                // the console's own Auto-Shutdown and what the default does there (the pages start from its "want"), and what each choice does
                { "auto_shutdown", AutoShutdownSetting.ForPages(st, id?.Model?.Id) },
            };
        }

        /// <summary>Phases 1 to 3 (no write to the console; the protective backup on the PC). target: the add-ons the console should have;
        /// home: CCS HOME's package when CCS Mod is added (null: the one this build carries)</summary>
        public static (MethodPlan plan, MethodOutcome refused) Prepare(RecoveryConsole con, EngineContext ctx, AddonChoice target, HomePackage home = null)
        {
            var o = new MethodOutcome();
            MethodOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (con.Profile != SessionProfile.Prepare) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_preparation")));
            if (target == null || target.Problem() != null) return (null, Refuse(target?.Problem() ?? global::CcsBackup.L10n.Msg.T("workbench.method_engine.choose_the_add_ons")));
            var (st, id, why0) = Current(con, ctx);
            if (why0 != null) return (null, Refuse(why0));
            var cur = AddonChoice.FromState(st);
            // what opens first other than Original Menu and CCS HOME: only the console's own default, kept as it is (the pages never offer another)
            if (target.Nucleus != "none" && !AddonChoice.Standard(target.Start))
            {
                if (cur.Nucleus == "none" || target.Start != cur.Start || !st.Options.TryGetValue(target.Start, out var ko)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.method_engine.choose_what_opens_when_the_console_is_turned")));
                target.StartName = cur.StartName;
                if (ko.kind == "owner-root" && !target.Shown)
                    return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.method_engine.opens_first_only_from_the_startup", "start_menu_name", target.StartMenuName)));
            }
            var earlier = Methods.Earlier(st).Where(target.Keeps).ToList();
            // the console's own Auto-Shutdown: a choice it cannot take is refused before anything; a change alone is a change to review
            var asd = AutoShutdownSetting.Of(st, id.Model?.Id, target.AutoShutdown);
            if (asd.Refusal != null) return (null, Refuse(asd.Refusal));
            if (cur.SameAs(target) && (target.StartLine == null || st.Start == target.StartLine) && !(target.Update && earlier.Count > 0) && asd.Change == null)
                return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.method_engine.this_console_already_has_exactly_these", "form", (earlier.Count > 0 ? "yes" + "_" + (earlier.Count == 1 ? "yes" : "no") + "_" + (earlier.Count == 1 ? "yes" : "no") : "no"), "list", (earlier.Count > 0) ? (object)(string.Join(" and ", earlier.Select(Methods.Label))) : null)));
            var p = new MethodPlan { Hwid = id.Hwid, ConsoleTag = id.ShortTag, Session = con.SessionId, Before = st, Current = cur, Target = target, AutoShutdown = asd };
            // the add-ons to place, in the order hakchi installs them (CCS Nucleus before its chooser)
            if (target.Mod && !cur.Mod) p.Add.Add(Methods.Mod);
            if (target.Nucleus != "none" && cur.Nucleus == "none") p.Add.Add(Methods.Nucleus);
            if (target.Nucleus == "chooser" && cur.Nucleus != "chooser") p.Add.Add(Methods.Chooser);
            // an update: this build's packages placed over the earlier ones the person chose to update (hakchi installs them over)
            if (target.Update) foreach (var a in earlier) if (!p.Add.Contains(a)) p.Updated.Add(a);
            foreach (var a in p.Add.Concat(p.Updated)) if (!Hex.IsHex(Methods.Sha256(a), 64)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.method_engine.this_build_does_not_carry_s", "label", Methods.Label(a))));
            // the removal list, in the order hakchi runs each package's own removal (the chooser before CCS Nucleus)
            if (cur.Nucleus == "chooser" && target.Nucleus != "chooser") p.Remove.Add(Methods.Chooser);
            if (cur.Nucleus != "none" && target.Nucleus == "none") p.Remove.Add(Methods.Nucleus);
            if (cur.Mod && !target.Mod) p.Remove.Add(Methods.Mod);
            foreach (var a in Methods.Packages.Where(x => p.Add.Contains(x) || p.Updated.Contains(x))) p.Steps.Add("method:" + a);
            if (!target.Update && earlier.Count > 0)
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.method_engine.on_this_console_are_an_earlier", "list", string.Join(" and ", earlier.Select(Methods.Label)), "count", earlier.Count));
            // what opens at power-on, set now in CCS Nucleus's registry (its install keeps it); not when CCS Nucleus is removed
            // (an update alone keeps the start setting exactly as it is: the page's choice cannot express every setting, such as Last Used with no countdown)
            if (target.Nucleus != "none" && st.Start != target.StartLine && !(target.Update && cur.SameAs(target))) { p.StartLine = target.StartLine; p.Steps.Add("nstart"); }
            if (p.Remove.Count > 0) { p.ListSha256 = Methods.ListSha256(p.Remove); p.Steps.Add("unlist"); }
            if (target.Nucleus != "chooser" && cur.Nucleus == "chooser" && st.Options.Values.Any(x => x.kind == "owner-root"))
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.method_engine.your_own_system_images_stay_on"));
            if (target.Nucleus == "direct" && cur.Nucleus == "chooser" && st.Menus.Count > 0)
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.method_engine.your_community_menus_stay_installed_and"));
            if (target.Nucleus == "none" && cur.Nucleus != "none" && st.Menus.Count > 0)
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.method_engine.your_community_menus_stay_installed_but"));
            // CCS HOME's package when CCS Mod arrives, after the add-ons' files (an interruption before it leaves CCS HOME as it was)
            if (target.Mod && !cur.Mod)
            {
                HomeSteps.Decision hd;
                try { hd = HomeSteps.Plan(home ?? HomePackage.Embedded(HomePackage.ModLayout), st, id.Hwid, id.Model?.Id ?? StorageSpec.NesModel); }
                catch (HomePackageException ex) { hd = new HomeSteps.Decision { Refusal = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.ccs_home_s_package_cannot_be", "error", ex.Message) }; }
                if (hd.Refusal != null) return (null, Refuse(hd.Refusal));
                if (hd.Steps.Count > 0) { p.Home = hd.Archive; p.HomePrior = hd.Prior; p.Steps.AddRange(hd.Steps); }
                if (hd.Text != null) p.Notes.Add(hd.Text);
            }
            var wp = WaitingProblem(st, Mine(p));
            if (wp != null) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.method_engine.changing_the_add_ons_is_refused", "value", wp)));
            p.Text = string.Join(" ", new[] {
                p.Add.Count == 0 ? null : global::CcsBackup.L10n.Msg.T("workbench.method_engine.add_hakchi_installs_them_at_the", "list", string.Join(" and ", p.Add.Select(Methods.Label)), "count", p.Add.Count),
                p.Updated.Count == 0 ? null : UpdateText(p.Updated),
                p.Remove.Count == 0 ? null : global::CcsBackup.L10n.Msg.T("workbench.method_engine.remove_hakchi_runs_each_one_s", "list", string.Join(" and ", p.Remove.Select(Methods.Label)), "count", p.Remove.Count),
                target.StartText, asd.Change == null ? null : asd.Text }.Where(x => x != null));
            ctx.Say("protect", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backing_up_the_console_as_it"));
            var prot = CaptureEngine.Run(con, ctx);
            if (!prot.Ok || prot.Verification == null || !prot.Verification.Ok) { o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_of_the_console_as_it", "problem", prot.Problem ?? prot.State); return (null, o); }
            if (!ConsoleIdentity.SameConsole(prot.Verification.Hwid, id.Hwid) || prot.Verification.Simulated != con.Simulated || !prot.Verification.RestoreReady) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_made_just_now_is_not")));
            p.ProtectiveArchive = BoundArchive.From(global::CcsBackup.L10n.Msg.T("workbench.method_engine.backup_made_just_now_before_changing"), prot.PrimaryPath, prot.Verification, con.SessionId);
            if (p.Home != null)   // the earlier versions the setting keeps stay; the others go after the switch, each checked again on the console
            {
                p.Earlier = EarlierHome.Decide(EarlierHome.FromState(st), p.Home.Copy, p.HomePrior == "absent" ? null : p.HomePrior, ctx.Settings?.EarlierHomeKeep ?? StorageSpec.EarlierKeep(null));
                foreach (var c in p.Earlier.Remove) p.Steps.Add("hdrop:" + c);
                p.Notes.Add(EarlierNote(p.Earlier));
            }
            // the console's own Auto-Shutdown last: its own small write, which never holds up the add-ons' files before it
            if (asd.Change != null) { p.Steps.Add("ashut"); p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_where", "file", AutoShutdownSetting.FilePath, "record", AutoShutdownSetting.RecordPath, "flag", asd.Flag ? "yes" : "no", "save", MenuSave.Path)); }
            if (asd.LastingText != null) p.Notes.Add(asd.LastingText);
            if (p.Steps.Any(x => x != "ashut"))
            {   // the add-ons' own notes (a change of the console's Auto-Shutdown alone waits for nothing: the menu reads it when it starts)
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.method_engine.only_files_on_the_console_s", "form", (p.StartLine != null ? "yes" : "no") + "_" + (p.Home != null ? "yes" : "no")));
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.method_engine.nothing_else_changes_until_the_console"));
            }
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.method_engine.games_saves_settings_other_packages_and"));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.method_engine.backup_just_made_is_checked_again"));
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow;
            p.Digest = DigestOf(p);
            return (p, null);
        }

        /// <summary>the review's words for an update of earlier add-ons to this build's packages</summary>
        public static string UpdateText(IList<string> updated) => global::CcsBackup.L10n.Msg.T("workbench.method_engine.update_to_this_version_hakchi_installs", "list", string.Join(" and ", updated.Select(Methods.Label)), "count", updated.Count);

        static string DigestOf(MethodPlan p)
        {
            using (var h = SHA256.Create())
                return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes("ccs-addon-plan/3\n" + ConsoleIdentity.NormalizeHwid(p.Hwid) + "\n" + p.Session + "\n" + Json.Write(p.Target.ToJson()) + "\n" + (p.AutoShutdown?.DigestLine ?? "-") + "\n"
                    + string.Join(",", p.Add.Select(a => a + " " + Methods.Sha256(a))) + "\n" + string.Join(",", p.Updated.Select(a => a + " " + Methods.Sha256(a))) + "\n" + string.Join(" ", p.Remove) + " " + p.ListSha256 + "\n" + p.StartLine + "\n" + p.Before?.Digest() + "\n"
                    + p.ProtectiveArchive?.DigestLine() + "\n" + string.Join(",", p.Steps) + "\n" + (p.Home?.DigestLine() ?? "-") + " " + (p.HomePrior ?? "-") + "\n" + p.Nonce + "\n" + p.ExpiresUtc.Ticks)));
        }

        /// <summary>Phases 4 to 6: only with the plan's own digest and nonce, in its session, before it expires, once. Every check that can
        /// refuse runs before the confirmation is used up and before the first write.</summary>
        public static MethodOutcome Execute(RecoveryConsole con, MethodPlan plan, string digest, string nonce, EngineContext ctx)
        {
            var o = new MethodOutcome { Plan = plan };
            MethodOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null || plan.Refusal != null) return Refuse(plan?.Refusal ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_does_not_match_the_reviewed"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_is_more_than_10_minutes"));
            if (con.SessionId != plan.Session || plan.ProtectiveArchive?.Session != plan.Session) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_was_connected_again_after_the"));
            var id = con.Identify();
            if (!ConsoleIdentity.SameConsole(id.Hwid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.different_console_is_connected_now_nothing"));
            using (var hold = Evidence.Hold.Open(plan.ProtectivePath))
            {
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.method_engine.backup_the_change_relies_on_cannot", "problem", hold.Problem));
                ctx.Say("validate", global::CcsBackup.L10n.Msg.T("workbench.method_engine.checking_the_backup_again"));
                var why = Evidence.Recheck(plan.ProtectiveArchive, plan.Hwid, con.Simulated, con.SessionId, ctx.Cancelled);
                if (why != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_review_the_change", "why", why));
                var now = con.PrepState();
                if (now.Ok && now.Digest() != plan.Before.Digest() && now.Digest(false) == plan.Before.Digest(false)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_changed_since_review"));
                if (!now.Ok || now.Digest() != plan.Before.Digest()) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.method_engine.console_s_hakchi_packages_ccs_nucleus", "form", (now.Ok ? "yes" : "no"), "problem", !(now.Ok) ? (object)(now.Problem) : null));
                Record rec;
                try { rec = Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), "method", new JObj { { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", con.Simulated } }); }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.change_s_record_could_not_be", "records_folder", ctx.Settings.RecordsFolder, "error", ex.Message)); }
                plan.Nonce = null;   // used up only now
                o.RecordFile = rec.File; var phases = new List<object>();
                var targets = plan.Steps.Select(s => s.StartsWith("method:", StringComparison.Ordinal) ? "method" : HomeSteps.Target(s)).Distinct().ToArray();
                var auth = new WriteAuthority(plan.Digest, plan.Hwid, targets, () => con.Simulated || Gate.MethodWrites, Gate.MethodText);
                rec.State("writing"); con.Card("writing");
                foreach (var s in plan.Steps)
                {
                    if (ctx.Cancelled()) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.method_engine.canceled_between_steps")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.canceled_steps_done_nothing_else_was", "done", (o.Done.Count == 0 ? "yes" : "no"), "list", !(o.Done.Count == 0) ? (object)(string.Join("; ", o.Done.Select(x => StepLabel(x, plan)))) : null); return o; }
                    ctx.Say("method", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.do_not_unplug_the_console", "step_label", StepLabel(s, plan)));
                    phases.Add(new JObj { { "step", s }, { "state", "began" }, { "at", Record.Now() } }); rec.Set("phases", phases).Save();
                    WriteResult r; bool ok;
                    try
                    {
                        if (s.StartsWith("method:", StringComparison.Ordinal)) { var pk = s.Substring(7); r = con.PrepStep("method", auth, new[] { pk, Methods.Sha256(pk) }); ok = Answer(r, "method", Methods.Sha256(pk)); }
                        else if (s == "nstart") { r = con.PrepStep("nstart", auth, plan.StartLine.Split(' ')); ok = StartAnswer(r, plan.StartLine); }
                        else if (s == "unlist") { r = con.PrepStep("unlist", auth, plan.Remove.ToArray()); ok = Answer(r, "unlist", plan.ListSha256); }
                        else if (s == "ashut") { r = con.PrepStep("ashut", auth, plan.AutoShutdown.StepArgs, plan.AutoShutdown.StepInput); ok = AutoShutdownSetting.Answer(r, plan.AutoShutdown); }
                        else { r = HomeSteps.Run(con, auth, s, plan.Home, plan.HomePrior); ok = HomeSteps.Answer(r, s, plan.Home); }
                    }
                    catch (GateClosedException ex) { rec.State("refused", ex.Message); o.State = "refused"; o.Problem = ex.Message; return o; }
                    phases.Add(new JObj { { "step", s }, { "state", ok ? ((r.Line ?? "").Contains(" ok already ") ? "already-done" : "done-and-read-back") : "failed" }, { "detail", r.Line ?? r.Problem }, { "at", Record.Now() } }); rec.Set("phases", phases).Save();
                    ctx.At("method-" + s);
                    if (!ok)
                    {
                        auth.Revoke(s + ": " + (r.Problem ?? r.Line)); rec.State("stopped", r.Problem ?? r.Line); con.Card("stopped"); o.State = "stopped";
                        o.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.changing_the_add_ons_stopped_at", "done", (o.Done.Count == 0 ? "yes" : "no"), "step_label", StepLabel(s, plan), "problem", global::CcsBackup.L10n.Msg.Reason(r.Problem ?? r.Line), "list", !(o.Done.Count == 0) ? (object)(string.Join("; ", o.Done.Select(x => StepLabel(x, plan)))) : null);
                        if (s == "ashut" && AutoShutdownSetting.MaybeOpen(r, plan.AutoShutdown)) o.Problem += " " + global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_menu_save_next");
                        return o;
                    }
                    o.Done.Add(s);
                }
                var after = con.PrepState();
                bool waits = after.Ok && plan.Add.Concat(plan.Updated).All(a => after.Waiting.TryGetValue(Methods.Waiting(a), out var sha) && sha == Methods.Sha256(a))
                             && (plan.Remove.Count == 0 || after.Waiting.TryGetValue("uninstall", out var ls) && ls == plan.ListSha256) && WaitingProblem(after, Mine(plan)) == null;
                if (!waits) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.method_engine.transfer_folder_does_not_read_back")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.every_step_reported_success_but_hakchi"); return o; }
                if (plan.StartLine != null && after.Start != plan.StartLine) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.ccs_nucleus_s_start_does_not")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.every_step_reported_success_but_ccs", "start", after.Start); return o; }
                if (plan.Home != null && !HomeSteps.InUse(after, plan.Home)) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.ccs_home_s_package_does_not")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.every_step_reported_success_but_the"); return o; }
                if (plan.Earlier != null && plan.Earlier.Remove.Any(c => after.HomeCopies.ContainsKey(c))) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.earlier_ccs_home_copy_still_reads")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.every_step_reported_success_but_an"); return o; }
                if (plan.AutoShutdown?.Change != null && !AutoShutdownSetting.ReadsBack(after, plan.AutoShutdown)) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_does_not_read_back")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_not_read_back"); return o; }
                // only the console's Auto-Shutdown changed: it is written now (the console's menu reads it when it starts), nothing waits for hakchi
                var st = plan.Steps.All(x => x == "ashut") ? "setting-set" : "scheduled";
                rec.Set("after", new JObj { { "console_state", after.ToJson() }, { "applies", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.at_the_console_s_next_normal") }, { "target", plan.Target.ToJson() },
                    { "earlier_home_removed", plan.Earlier == null ? null : plan.Earlier.Remove.Cast<object>().ToList() }, { "earlier_home_restore", plan.Earlier == null || plan.Earlier.Remove.Count == 0 ? null : EarlierHome.RestoreText },
                    { "auto_shutdown", plan.AutoShutdown?.Change == null ? null : AutoShutdownSetting.RecordOf(plan.AutoShutdown, after) } });
                rec.State(st); con.Card("done"); o.State = st; return o;
            }
        }
    }
}
