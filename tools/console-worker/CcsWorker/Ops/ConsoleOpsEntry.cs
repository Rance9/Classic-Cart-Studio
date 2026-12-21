// Classic Cart Studio console transport worker. GPL-3.0-or-later.
// Back Up Console's automatic start on a console prepared with hakchi, reached in its normal mode: the same read-only backup program the
// manual start loads through the console's boot ROM (RESET held at power-on) is loaded here into the console's memory by hakchi's online
// memory boot, the way Hakchi2 CE 3.9.3 (GPL-3.0) does it for its own NAND dumps when the console's shell answers and /proc/atags exists
// (Tasks/MembootTasks.cs: Memboot). Hakchi2 CE puts three files side by side in the console's memory: the image, its console helper
// detached-fallback (tools/arm, GPL-3.0) and the static loader kexec.static (tools/arm, kexec-tools 2.0.15, GPL-2.0) under the name kexec,
// then runs the helper with /bin/sh from that folder. The helper detaches itself, reads hakchi's console functions (/etc/preinit), puts its
// own folder first on the PATH (so its kexec is the one used) and runs its memboot: the image checked (sntool check), loaded with the
// image's own command line and the running kernel's ATAGS (kexec -l -t zImage --atags), then the menu stopped (uistop), every file system
// synced and unmounted or remounted read-only, the USB port switched off and the image started (kexec -e).
// This program sends exactly those two files from the same pinned Hakchi2 CE 3.9.3 package (RecoveryImages.EntryTools: the build carries
// them beside the backup image) and calls the helper's memboot directly, never its recovery command, which would boot another image when
// the staged one is missing.
// Nothing is written to the console's storage to enter: the three files are staged in a new folder of the console's memory (/tmp, a RAM
// file system), each checked there by size and SHA-256, the loader is checked to start, the menu is paused by the operation's own request
// (MenuPause, the console's automatic demo included), and every step runs under the operation's request guard (Guard), whose lock the memory
// boot keeps until the console restarts. What each step found is kept ("entry": no game names, command lines or console identities), read
// before the staged files are removed.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CcsWorker.Ops
{
    /// <summary>the three files Back Up Console's automatic start stages: the backup image and the pinned Hakchi2 CE 3.9.3 helper and loader
    /// (RecoveryImages.EntryTools)</summary>
    public sealed class EntryPayload
    {
        public byte[] Image, Helper, Loader;
        public string ImageSha;
        public long Bytes => (Image?.LongLength ?? 0) + (Helper?.LongLength ?? 0) + (Loader?.LongLength ?? 0);
    }

    public sealed partial class ConsoleOps
    {
        /// <summary>the console's memory needs room for the image beside what it runs (kexec copies the image into the kernel again)</summary>
        public const long EntryMinFreeBytes = 16L * 1000 * 1000;
        /// <summary>how long hakchi's memory boot may take to load the image (checked every 50 ms)</summary>
        public const int EntryLoadSteps = 600;
        /// <summary>the menu awaited while it starts or changes screens (as Install on Console's pause: MENU_READY_WAIT), and a program on the
        /// screen checked this many times in a row before the start is refused (MENU_SCREEN_CHECKS)</summary>
        public const int EntryReadyWaitSeconds = 60, EntryScreenChecks = 4;
        /// <summary>the names Hakchi2 CE's Memboot gives the three files in their folder (the helper finds the loader by this name beside it)</summary>
        public const string EntryImageName = "boot.img", EntryHelperName = "detached-fallback", EntryLoaderName = "kexec", EntryLogName = "memboot.log";
        /// <summary>at most this many lines of the helper's own output are kept, each at most this long</summary>
        public const int EntryLogLines = 6, EntryLogChars = 160;
        static readonly Regex EntryDir = new Regex("^/tmp/ccs/entry-[0-9a-f]{8}\\z");
        /// <summary>the helper's output for the answer: its memboot line (the image's command line) and kexec's segment listing (printed after
        /// its own error line) left out on the console, the last 8 other lines, each cut to 200 characters of a plain set</summary>
        const string EntryLogTail = "while read -r x; do case \"$x\" in 'memboot '*|'segment['*|'entry '*|'nr_segments'*) ;; *) echo \"$x\";; esac; done < \"$g\" | tail -n 8 | cut -c1-200 | tr -c 'A-Za-z0-9 ._:/=()\\n-' ' '";

        /// <summary>tests only: the helper's and loader's pins (the shipped worker always uses the pinned Hakchi2 CE 3.9.3 files)</summary>
        internal string EntryHelperPin = global::CcsBackup.Device.RecoveryImages.EntryHelperSha256, EntryLoaderPin = global::CcsBackup.Device.RecoveryImages.EntryLoaderSha256;

        /// <summary>read only: whether hakchi's online memory boot can run on this console now. facts: atags (/proc/atags, which memboot's
        /// --atags needs), the console's own kexec (reported only: the staged loader is used), sntool and hakchi's console functions
        /// (/etc/preinit), the USB port in device mode (the PC's own link), no image loaded already (/sys/kernel/kexec_loaded 0), and the
        /// free space of the console's memory file system (/tmp). Programs are looked up with type: the console's BusyBox 1.24.1 sh has no
        /// command builtin</summary>
        public Dictionary<string, object> EntryFacts()
        {
            var r = Exec("a=0; [ -f '/proc'/atags ] && a=1; k=0; type kexec >/dev/null 2>&1 && k=1; s=0; type sntool >/dev/null 2>&1 && s=1; p=0; [ -f '/etc/preinit' ] && p=1; " +
                         "u=-; [ -f '/sys/devices/sunxi_usb/usb_role' ] && { read -r u < '/sys/devices/sunxi_usb/usb_role'; } 2>/dev/null; l=-; [ -f '/sys/kernel/kexec_loaded' ] && { read -r l < '/sys/kernel/kexec_loaded'; } 2>/dev/null; " +
                         "t=-; f=-; while read -r d m y o x; do [ \"$m\" = /tmp ] && t=$y; done < '/proc/mounts'; set -- $(df -k '/tmp' 2>/dev/null | tail -n 1); [ $# -ge 4 ] && f=$4; " +
                         "echo \"facts $a $k $s $p ${u:--} ${l:--} ${t:--} ${f:--}\"", null, 4096);
            var t = (LastLine(r) ?? "").Split(' ');
            if (r.Code != 0 || t.Length != 9 || t[0] != "facts") throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_facts_unreadable"));
            long.TryParse(t[8], out var freeK);
            var d = new Dictionary<string, object>
            {
                ["atags"] = t[1] == "1", ["kexec"] = t[2] == "1", ["sntool"] = t[3] == "1", ["functions"] = t[4] == "1",
                ["usb_device"] = t[5] == "2", ["kexec_loaded"] = t[6] == "-" ? null : (object)(t[6] == "1"), ["tmp_ram"] = t[7] == "tmpfs", ["tmp_free_bytes"] = freeK * 1024,
            };
            d["ready"] = (bool)d["atags"] && (bool)d["sntool"] && (bool)d["functions"] && (bool)d["usb_device"] && t[6] == "0" && (bool)d["tmp_ram"] && freeK * 1024 >= EntryMinFreeBytes;
            return d;
        }

        /// <summary>a quick read-only look at what holds the screen now (NotShown's answer, also when the menu runs): for the entry, after a
        /// pause that found nothing to stop, nothing may hold the screen, since the memory boot ends whatever does</summary>
        public Dictionary<string, object> ScreenNow()
        {
            var r = Exec(ScanMenu + ScanScreen + "echo \"menu $m $u\"", null, 131072);
            if (r.Code != 0) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_state_could_not_be_read"));
            return NotShown(r);
        }

        /// <summary>the three files are the ones this build carries: the image named by its SHA-256, the helper and the loader by their pins</summary>
        void EntryCheck(EntryPayload p)
        {
            if (p == null || p.Image == null || p.Image.Length == 0 || !Hex64(p.ImageSha) || Sha(p.Image) != p.ImageSha
                || p.Helper == null || Sha(p.Helper) != EntryHelperPin || p.Loader == null || Sha(p.Loader) != EntryLoaderPin)
                throw new OpException("source-mismatch", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_mismatch"));
        }

        /// <summary>the three files put into a new folder of the console's memory (/tmp/ccs/entry-RANDOM), in Hakchi2 CE's order (loader,
        /// helper, image), each read back there: its size and SHA-256 (diag "staged": file, bytes, expected, sha256_ok, copy_exit). Returns the
        /// folder. Under the request guard; nothing outside that new folder is touched, and on any failure what was staged is removed</summary>
        public string EntryStage(string fence, EntryPayload p, Dictionary<string, object> diag = null)
        {
            Fence(fence); EntryCheck(p); CheckCancel();
            var dir = "/tmp/ccs/entry-" + Rand8();
            var staged = new List<object>(); if (diag != null) diag["staged"] = staged;
            var files = new[] { (EntryLoaderName, p.Loader, EntryLoaderPin, "700"), (EntryHelperName, p.Helper, EntryHelperPin, "700"), (EntryImageName, p.Image, p.ImageSha, "600") };
            long done = 0, total = p.Bytes;
            try
            {
                for (int n = 0; n < files.Length; n++)
                {
                    var (name, bytes, sha, mode) = files[n];
                    CheckCancel();
                    var before = done;
                    var input = new SourceStream(bytes, cancelled, (s, t) => progress(before + s, total));
                    var r = Exec(Guard(fence, false) + "q=" + Q(dir) + "; f=\"$q/" + name + "\"; " +
                                 (n == 0 ? "[ -L '/tmp/ccs' ] && exit 3; mkdir -p '/tmp/ccs' && mkdir \"$q\" || exit 3; "
                                         : "[ -d \"$q\" ] && [ ! -L \"$q\" ] && [ ! -e \"$f\" ] || exit 3; ") +
                                 "cat > \"$f\"; w=$?; chmod " + mode + " \"$f\" 2>/dev/null; set -- $(wc -c < \"$f\" 2>/dev/null) -; c=$(sha256sum < \"$f\" 2>/dev/null); echo \"staged $w $1 ${c%% *}\"",
                                 input, 4096, CommandTimeoutMs);
                    Guarded(r);
                    if (input.Stopped) throw new OperationCanceledException(global::CcsBackup.L10n.Msg.T("workbench.console_ops.cancelled_between_commands"));
                    var l = (LastLine(r) ?? "").Split(' ');
                    bool line = r.Code == 0 && l.Length >= 3 && l[0] == "staged";
                    long.TryParse(line ? l[2] : "", out var got);
                    var item = new Dictionary<string, object>
                    {
                        ["file"] = name, ["bytes"] = line ? (object)got : null, ["expected"] = (long)bytes.Length,
                        ["sha256_ok"] = line && l.Length >= 4 && l[3] == sha, ["copy_exit"] = line && int.TryParse(l[1], out var w) ? (object)w : null, ["exit"] = r.Code,
                    };
                    staged.Add(item);
                    if (!line || l[1] != "0" || got != bytes.Length || !(bool)item["sha256_ok"])
                        throw new OpException("entry-stage", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_not_staged"));
                    done += bytes.Length;
                }
                return dir;
            }
            catch
            {
                EntryUnstage(fence, dir);
                throw;
            }
        }

        /// <summary>the staged files and their folder removed again (only those three files, the helper's log beside them and the folder made
        /// for them)</summary>
        public void EntryUnstage(string fence, string dir)
        {
            if (dir == null || !EntryDir.IsMatch(dir)) return;
            try
            {
                Exec(Guard(fence, false) + "q=" + Q(dir) + "; rm -f \"$q/" + EntryImageName + "\" \"$q/" + EntryHelperName + "\" \"$q/" + EntryLoaderName + "\" \"$q/" + EntryLogName + "\"; rmdir \"$q\" 2>/dev/null; true", null, 4096);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { }
        }

        /// <summary>the helper's memory boot of the staged image: the three files checked again (plain files, the image's SHA-256, the helper's
        /// and loader's pins) and no image loaded yet; the staged loader started once (kexec --version: it runs on this console; diag
        /// "loader": exit, version); then, in the background with the request's lock, /bin/sh detached-fallback memboot boot.img
        /// hakchi-clovershell from the staged folder (HUP ignored: the helper detaches itself, and its memboot ignores HUP and TERM), awaited
        /// until the kernel holds the image (/sys/kernel/kexec_loaded 1: "loaded"). memboot then ends hakchi's network shell (its inetd stop
        /// ends dropbear, this connection's own server), stops the menu, unmounts and switches the USB port off: this answer can be lost on the
        /// way, so a connection that ends after this request was sent is the restart under way, never a refusal. "failed": the loader did not
        /// start, or the helper ended before the image was loaded (diag "helper": exit, stage init/validate/load, and the last lines of its
        /// own output without its command line). "unknown": not loaded in time and still running</summary>
        public Dictionary<string, object> EntryGo(string fence, string dir, EntryPayload p, Dictionary<string, object> diag = null)
        {
            Fence(fence);
            if (dir == null || !EntryDir.IsMatch(dir) || p == null || !Hex64(p.ImageSha)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_mismatch"));
            diag = diag ?? new Dictionary<string, object>();
            CheckCancel();
            var r = Exec(Guard(fence, false) + "d=" + Q(dir) + "; i=\"$d/" + EntryImageName + "\"; h=\"$d/" + EntryHelperName + "\"; k=\"$d/" + EntryLoaderName + "\"; g=\"$d/" + EntryLogName + "\"; " +
                         "[ -d \"$d\" ] && [ ! -L \"$d\" ] || exit 3; for x in \"$i\" \"$h\" \"$k\"; do [ -f \"$x\" ] && [ ! -L \"$x\" ] || exit 3; done; " +
                         "c=$(sha256sum < \"$i\") || exit 3; [ \"${c%% *}\" = '" + p.ImageSha + "' ] || exit 4; " +
                         "c=$(sha256sum < \"$h\") || exit 3; [ \"${c%% *}\" = '" + EntryHelperPin + "' ] || exit 4; " +
                         "c=$(sha256sum < \"$k\") || exit 3; [ \"${c%% *}\" = '" + EntryLoaderPin + "' ] || exit 4; " +
                         "l=''; { read -r l < '/sys/kernel/kexec_loaded'; } 2>/dev/null; [ \"$l\" = 0 ] || exit 5; " +
                         "v=$(\"$k\" --version < /dev/null 2>&1); e=$?; echo \"loader $e $(echo \"$v\" | head -n 1 | cut -c1-60 | tr -c 'A-Za-z0-9 ._:/=()-' ' ')\"; [ $e = 0 ] || exit 8; " +
                         "( trap '' HUP; cd \"$d\" && exec /bin/sh \"$h\" memboot \"$i\" hakchi-clovershell ) < /dev/null > \"$g\" 2>&1 & j=$!; " +
                         "n=0; while [ $n -lt " + EntryLoadSteps + " ]; do l=''; { read -r l < '/sys/kernel/kexec_loaded'; } 2>/dev/null; if [ \"$l\" = 1 ]; then echo 'loaded'; exit 0; fi; " +
                         "if ! kill -0 $j 2>/dev/null; then wait $j; e=$?; s=init; while read -r x; do case \"$x\" in 'invalid image:'*) s=validate;; 'memboot '*) s=load;; esac; done < \"$g\"; " +
                         "echo \"ended $e $s\"; " + EntryLogTail + "; exit 6; fi; usleep 50000; n=$((n+1)); done; " +
                         "echo 'slow'; " + EntryLogTail + "; exit 7", null, 8192, 60000);
            Guarded(r);
            var lines = r.Text.Replace("\r", "").Split('\n').Select(x => x.Trim()).ToList();
            var ld = lines.FirstOrDefault(x => x.StartsWith("loader ", StringComparison.Ordinal));
            if (ld != null)
            {
                var a = ld.Split(new[] { ' ' }, 3);
                diag["loader"] = new Dictionary<string, object> { ["exit"] = int.TryParse(a[1], out var le) ? (object)le : null, ["version"] = EntryText(a.Length > 2 ? a[2] : "", dir) };
            }
            if (r.Code == 3 || r.Code == 4) { diag["stage"] = "verify"; throw new OpException("entry-stage", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_not_staged")); }
            if (r.Code == 5) { diag["stage"] = "already"; throw new OpException("entry-loaded", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_already_loaded")); }
            if (r.Code == 8) { diag["stage"] = "loader"; return new Dictionary<string, object> { ["state"] = "failed", ["stage"] = "loader" }; }
            var last = lines.LastOrDefault(x => x.Length > 0) ?? "";
            if (r.Code == 0 && last == "loaded") { diag["stage"] = "loaded"; return new Dictionary<string, object> { ["state"] = "loaded" }; }
            int at = lines.FindIndex(x => x.StartsWith("ended ", StringComparison.Ordinal) || x == "slow");
            if (at >= 0) diag["helper_log"] = EntryLog(lines.Skip(at + 1), dir);
            if (r.Code == 6 && at >= 0 && lines[at].StartsWith("ended ", StringComparison.Ordinal))
            {
                var e = lines[at].Split(' ');
                var st = e.Length > 2 && (e[2] == "init" || e[2] == "validate" || e[2] == "load") ? e[2] : "init";
                diag["stage"] = st; diag["helper_exit"] = e.Length > 1 && int.TryParse(e[1], out var he) ? (object)he : null;
                var log = (List<string>)diag["helper_log"];
                return new Dictionary<string, object> { ["state"] = "failed", ["stage"] = st, ["detail"] = log.Count > 0 ? log[log.Count - 1] : "" };
            }
            diag["stage"] = r.Code == 7 ? "slow" : "unknown";
            return new Dictionary<string, object> { ["state"] = "unknown" };
        }

        /// <summary>the helper's own output, kept for Technical Details: its "memboot" line (the image's command line) left out, the staged
        /// folder named "(staged)", long hexadecimal runs (identifiers) replaced, at most EntryLogLines lines of EntryLogChars characters</summary>
        internal static List<string> EntryLog(IEnumerable<string> lines, string dir)
        {
            var o = new List<string>();
            foreach (var x in lines)
            {
                if (x.StartsWith("memboot ", StringComparison.Ordinal)) continue;
                var t = EntryText(x, dir);
                if (t.Length > 0) o.Add(t);
            }
            return o.Skip(Math.Max(0, o.Count - EntryLogLines)).ToList();
        }

        static string EntryText(string s, string dir)
        {
            s = s ?? "";
            if (!string.IsNullOrEmpty(dir)) s = s.Replace(dir, "(staged)");
            s = Regex.Replace(s, "[0-9A-Fa-f]{16,}", "(hex)");
            s = Regex.Replace(s, "[^A-Za-z0-9 ._:/=()-]", " ");
            s = Regex.Replace(s, " {2,}", " ").Trim();
            return s.Length > EntryLogChars ? s.Substring(0, EntryLogChars) : s;
        }

        /// <summary>Back Up Console's automatic start, on the console this connection identified (the client checked it: "check"): the operation
        /// begins (RequestBegin), the menu is paused (EntryQuiet: the console's automatic demo ended for it, a menu that is starting awaited, a
        /// game or another program refused), nothing may then hold the screen, the three files are staged in the console's memory and the
        /// helper's memory boot started (EntryGo). stage(name, facts) tells each step before it runs ("begin", "menu-wait", "demo-end", "stage",
        /// "go"). state: "loaded" (or the connection ends after "go": the console restarts into the image), "unknown" (memboot still running),
        /// "failed" (the loader did not start, the helper ended before loading the image, or the files could not be staged: the menu this
        /// request paused is started again and the staged copies removed, after what was found was read), "refused" (why: game, home, chooser,
        /// program, unclear, starting, running; nothing was stopped or written, or what this request paused was started again: "menu"). Every
        /// answer carries "entry": the step reached and what each step found</summary>
        public Dictionary<string, object> EntryRun(string owner, string fence, EntryPayload p, Action<string, Dictionary<string, object>> stage)
        {
            Owner(owner); Fence(fence);
            EntryCheck(p);
            stage = stage ?? ((n, f) => { });
            var diag = new Dictionary<string, object> { ["stage"] = "menu" };
            stage("begin", null);
            RequestBegin(fence);
            var q = EntryQuiet(owner, fence, stage);
            if (q.TryGetValue("state", out var qs) && qs as string == "refused") { q["entry"] = diag; return q; }   // a pause's own answer has no state
            bool paused = q.TryGetValue("paused", out var qp) && qp is bool pb && pb;
            if (!paused)
            {
                // the menu was not running (CCS HOME or CCS Nucleus's chooser opened at power-on, a menu paused before): the memory boot would
                // end whatever holds the screen, and a program the menu did not start is never ended here
                var s = ScreenNow();
                var held = s["screen_count"] is int sc ? sc : -1;
                if (held != 0 || s["restart_pending"] is bool rp && rp || s["menu_switch"] is bool ms && ms)
                {
                    var refused = EntryRefused(held == 0 ? "starting" : s["state"] as string == "demo" ? "unclear" : WhyOf(s["kind"] as string), q, null);
                    refused["entry"] = diag; return refused;
                }
            }
            string dir = null;
            try
            {
                diag["stage"] = "stage";
                stage("stage", new Dictionary<string, object> { ["bytes"] = p.Bytes });
                dir = EntryStage(fence, p, diag);
                diag["stage"] = "go";
                stage("go", null);
                var g = EntryGo(fence, dir, p, diag);
                g["paused"] = paused; g["waited"] = q["waited"]; g["checks"] = q["checks"];
                if (g["state"] as string == "failed")
                {
                    // what the helper said was read above; the menu this request paused starts again, then the staged copies go
                    g["menu"] = paused ? EntryResume(owner, fence) : null; diag["menu"] = g["menu"];
                    EntryUnstage(fence, dir); diag["removed"] = true;
                }
                g["entry"] = diag;
                return g;
            }
            catch (OpException ex) when (ex.Code == "source-mismatch" || ex.Code == "entry-stage" || ex.Code == "entry-loaded")
            {
                // nothing was started: the menu this request paused starts again, and the staged copies go (EntryStage removed its own)
                var menu = paused ? EntryResume(owner, fence) : null; diag["menu"] = menu;
                if (dir != null) EntryUnstage(fence, dir);
                diag["removed"] = true;
                return new Dictionary<string, object> { ["state"] = "failed", ["code"] = ex.Code, ["problem"] = ex.Message, ["paused"] = paused, ["menu"] = menu, ["waited"] = q["waited"], ["checks"] = q["checks"], ["entry"] = diag };
            }
            catch (OperationCanceledException)
            {
                if (dir != null) EntryUnstage(fence, dir);
                if (paused) EntryResume(owner, fence);
                throw;
            }
        }

        static string WhyOf(string kind) => kind == "game" ? "game" : kind == "ccs-home" ? "home" : kind == "chooser" ? "chooser" : kind == "unclear" ? "unclear" : "program";

        Dictionary<string, object> EntryRefused(string why, Dictionary<string, object> q, Dictionary<string, object> menu) =>
            new Dictionary<string, object> { ["state"] = "refused", ["why"] = why, ["menu"] = menu, ["waited"] = q?["waited"], ["checks"] = q?["checks"], ["kind"] = q?["kind"], ["screen_modes"] = q?["screen_modes"] };

        /// <summary>the menu this request paused started again (never raises: what is not known is said)</summary>
        Dictionary<string, object> EntryResume(string owner, string fence)
        {
            try { var r = MenuResume(owner, fence); return new Dictionary<string, object> { ["restarted"] = r["started"], ["already"] = r["already"] }; }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { return new Dictionary<string, object> { ["restarted"] = false, ["why"] = ex is OpException oe ? oe.Code : ex.GetType().Name }; }
        }

        /// <summary>the menu paused for the entry (Install on Console's rules, ccs_install.menu_quiet): a menu that is starting or changing
        /// screens awaited, at most EntryReadyWaitSeconds, checked every second; the console's automatic demo (MenuPause's state "demo") ended
        /// by the demo pause, which checks again that the same demo alone holds the screen (a demo that changed is checked again from the
        /// start); a program on the screen checked until EntryScreenChecks checks in a row find the same kind, then refused (a game or another
        /// program is never ended). Answers MenuPause's own (paused, already) with waited and checks, or state "refused"</summary>
        Dictionary<string, object> EntryQuiet(string owner, string fence, Action<string, Dictionary<string, object>> stage)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); int row = 0, count = 0; string lastKind = null;
            Dictionary<string, object> Facts(Dictionary<string, object> r) => new Dictionary<string, object> { ["waited"] = Math.Round(sw.Elapsed.TotalSeconds, 1), ["checks"] = count, ["kind"] = r?["kind"], ["screen_modes"] = r != null && r.ContainsKey("screen_modes") ? r["screen_modes"] : null };
            while (true)
            {
                CheckCancel();
                Dictionary<string, object> r;
                try
                {
                    r = MenuPause(owner, Rand8() + Rand8(), fence);
                    if (r.TryGetValue("state", out var s0) && s0 as string == "demo")
                    {
                        stage("demo-end", new Dictionary<string, object> { ["elapsed"] = Math.Round(sw.Elapsed.TotalSeconds, 1) });
                        var d = MenuPause(owner, Rand8() + Rand8(), fence, r["demo"] as string);
                        r = d["paused"] is bool dp && dp ? d : new Dictionary<string, object> { ["paused"] = false, ["already"] = false, ["state"] = "not-ready", ["kind"] = null, ["demo_changed"] = true };
                    }
                }
                catch (OpException ex) when (ex.Code == "menu-not-paused")
                {
                    // this request's mark is there and the menu did not stop in time: it is started again, and the start is refused
                    return EntryRefused("running", Facts(null), EntryResume(owner, fence));
                }
                var state = r.TryGetValue("state", out var so) ? so as string : null;
                if (state != "not-ready" && state != "program")
                {
                    var st = MenuState();
                    if (st["manager"] is bool mg && mg || st["menu"] is bool mn && mn) return EntryRefused("running", Facts(null), r["paused"] is bool pp && pp ? EntryResume(owner, fence) : null);
                    var ok = new Dictionary<string, object>(r); foreach (var kv in Facts(null)) ok[kv.Key] = kv.Value;
                    return ok;
                }
                count++;
                var el = sw.Elapsed.TotalSeconds; var kind = r["kind"] as string;
                row = state == "program" ? (kind == lastKind ? row + 1 : 1) : 0; lastKind = state == "program" ? kind : null;
                if (row >= EntryScreenChecks || el >= EntryReadyWaitSeconds) return EntryRefused(state == "program" ? WhyOf(kind) : "starting", Facts(r), null);
                stage("menu-wait", new Dictionary<string, object> { ["state"] = state, ["elapsed"] = Math.Round(el, 1), ["kind"] = state == "program" ? kind : null });
                for (int i = 0; i < 10; i++) { CheckCancel(); System.Threading.Thread.Sleep(100); }
            }
        }
    }
}
