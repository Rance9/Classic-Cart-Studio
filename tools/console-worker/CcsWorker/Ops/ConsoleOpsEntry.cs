// Classic Cart Studio console transport worker. GPL-3.0-or-later.
// Back Up Console's automatic start on a console prepared with hakchi, reached in its normal mode: the same read-only backup program the
// manual start loads through the console's boot ROM (RESET held at power-on) is loaded here into the console's memory by hakchi's own
// online memory boot. Hakchi2 CE 3.9.3 (GPL-3.0) does the same for its own NAND dumps when the console's shell answers and /proc/atags
// exists (Tasks/MembootTasks.cs: Memboot, then the shell's restart); its console function memboot (etc/preinit.d/b0050_boot) checks the
// image (sntool check), loads it with the image's own command line and the running kernel's ATAGS (kexec -l -t zImage --atags), then
// stops the menu (uistop), syncs, unmounts every file system or remounts it read-only, switches the USB port off and starts the image
// (kexec -e). The console's own sntool and kexec (hakchi's installation) do it; this program adds no tool.
// Nothing is written to the console's storage to enter: the image is staged in the console's memory (/tmp, a RAM file system) and checked
// there, the menu is paused by the operation's own request (MenuPause, the console's automatic demo included), and every step runs under
// the operation's request guard (Guard), whose lock the memory boot keeps until the console restarts.
using System;
using System.Collections.Generic;
using System.Linq;

namespace CcsWorker.Ops
{
    public sealed partial class ConsoleOps
    {
        /// <summary>the console's memory needs room for the image beside what it runs (kexec copies the image into the kernel again)</summary>
        public const long EntryMinFreeBytes = 16L * 1000 * 1000;
        /// <summary>how long hakchi's memory boot may take to load the image (checked every 50 ms)</summary>
        public const int EntryLoadSteps = 600;
        /// <summary>the menu awaited while it starts or changes screens (as Install on Console's pause: MENU_READY_WAIT), and a program on the
        /// screen checked this many times in a row before the start is refused (MENU_SCREEN_CHECKS)</summary>
        public const int EntryReadyWaitSeconds = 60, EntryScreenChecks = 4;

        /// <summary>read only: whether hakchi's online memory boot can run on this console now. facts: atags (/proc/atags, which memboot's
        /// --atags needs), kexec, sntool and hakchi's console functions (/etc/preinit), the USB port in device mode (the PC's own link), no
        /// image loaded already (/sys/kernel/kexec_loaded 0), and the free space of the console's memory file system (/tmp). Programs are
        /// looked up with type: the console's BusyBox 1.24.1 sh has no command builtin</summary>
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
            d["ready"] = (bool)d["atags"] && (bool)d["kexec"] && (bool)d["sntool"] && (bool)d["functions"] && (bool)d["usb_device"] && t[6] == "0" && (bool)d["tmp_ram"] && freeK * 1024 >= EntryMinFreeBytes;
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

        /// <summary>the image put into a new folder of the console's memory (/tmp/ccs/entry-RANDOM/boot.img) and its SHA-256 read back there;
        /// returns the file's path. Under the request guard; nothing outside that new folder is touched</summary>
        public string EntryStage(string fence, byte[] image, string sha)
        {
            Fence(fence);
            if (image == null || image.Length == 0 || !Hex64(sha) || Sha(image) != sha) throw new OpException("source-mismatch", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_mismatch"));
            CheckCancel();
            var dir = "/tmp/ccs/entry-" + Rand8(); var file = dir + "/boot.img";
            var input = new SourceStream(image, cancelled, progress);
            var r = Exec(Guard(fence, false) + "q=" + Q(dir) + "; i=" + Q(file) + "; [ -L '/tmp/ccs' ] && exit 3; mkdir -p '/tmp/ccs' && mkdir \"$q\" || exit 3; cat > \"$i\" || exit 5; c=$(sha256sum < \"$i\") || exit 5; echo \"staged ${c%% *}\"", input, 4096, CommandTimeoutMs);
            Guarded(r);
            if (input.Stopped) { EntryUnstage(fence, file); throw new OperationCanceledException(global::CcsBackup.L10n.Msg.T("workbench.console_ops.cancelled_between_commands")); }
            var l = (LastLine(r) ?? "").Split(' ');
            if (r.Code != 0 || l.Length != 2 || l[0] != "staged" || l[1] != sha) { EntryUnstage(fence, file); throw new OpException("entry-stage", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_not_staged")); }
            return file;
        }

        /// <summary>the staged image and its folder removed again (only that file, a log beside it and the folder made for it)</summary>
        public void EntryUnstage(string fence, string file)
        {
            if (file == null || !System.Text.RegularExpressions.Regex.IsMatch(file, "^/tmp/ccs/entry-[0-9a-f]{8}/boot\\.img\\z")) return;
            try { Exec(Guard(fence, false) + "i=" + Q(file) + "; rm -f \"$i\" \"${i%/*}/memboot.log\"; rmdir \"${i%/*}\" 2>/dev/null; true", null, 4096); } catch (Exception ex) when (!(ex is OperationCanceledException)) { }
        }

        /// <summary>hakchi's own memory boot of the staged image, started in the background with the request's lock (memboot "file"
        /// hakchi-clovershell, from hakchi's console functions; its HUP and TERM ignored, as memboot itself does), then awaited until the
        /// kernel holds the image (/sys/kernel/kexec_loaded 1: "loaded"). memboot then ends hakchi's network shell (its inetd stop ends
        /// dropbear, this connection's own server), stops the menu, unmounts and switches the USB port off: this answer can be lost on the
        /// way, so a connection that ends after this request was sent is the restart under way, never a refusal. "failed": memboot ended
        /// before loading it (the image refused: nothing was stopped by it; detail: the first words of its own output). "unknown": not
        /// loaded in time and still running. The image is checked again right before</summary>
        public Dictionary<string, object> EntryGo(string fence, string file, string sha)
        {
            Fence(fence);
            if (file == null || !System.Text.RegularExpressions.Regex.IsMatch(file, "^/tmp/ccs/entry-[0-9a-f]{8}/boot\\.img\\z") || !Hex64(sha)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_mismatch"));
            CheckCancel();
            var r = Exec(Guard(fence, false) + "i=" + Q(file) + "; [ -f \"$i\" ] && [ ! -L \"$i\" ] || exit 3; c=$(sha256sum < \"$i\") || exit 3; [ \"${c%% *}\" = '" + sha + "' ] || exit 4; " +
                         "l=''; { read -r l < '/sys/kernel/kexec_loaded'; } 2>/dev/null; [ \"$l\" = 0 ] || exit 5; " +
                         "( trap '' HUP; . '/etc/preinit' && script_init && memboot \"$i\" hakchi-clovershell ) < /dev/null > \"${i%/*}/memboot.log\" 2>&1 & j=$!; " +
                         "n=0; while [ $n -lt " + EntryLoadSteps + " ]; do l=''; { read -r l < '/sys/kernel/kexec_loaded'; } 2>/dev/null; if [ \"$l\" = 1 ]; then echo 'loaded'; exit 0; fi; " +
                         "if ! kill -0 $j 2>/dev/null; then echo \"ended $(head -c 160 \"${i%/*}/memboot.log\" | tr -c 'A-Za-z0-9 ._:/-' ' ')\"; exit 6; fi; usleep 50000; n=$((n+1)); done; echo 'slow'; exit 7", null, 4096, 60000);
            Guarded(r);
            if (r.Code == 3 || r.Code == 4) throw new OpException("entry-stage", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_not_staged"));
            if (r.Code == 5) throw new OpException("entry-loaded", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_already_loaded"));
            var l = LastLine(r) ?? "";
            if (r.Code == 0 && l == "loaded") return new Dictionary<string, object> { ["state"] = "loaded" };
            if (r.Code == 6 && l.StartsWith("ended", StringComparison.Ordinal)) return new Dictionary<string, object> { ["state"] = "failed", ["detail"] = l.Length > 6 ? l.Substring(6).Trim() : "" };
            return new Dictionary<string, object> { ["state"] = "unknown" };
        }

        /// <summary>Back Up Console's automatic start, on the console this connection identified (the client checked it: "check"): the operation
        /// begins (RequestBegin), the menu is paused (EntryQuiet: the console's automatic demo ended for it, a menu that is starting awaited, a
        /// game or another program refused), nothing may then hold the screen, the image is staged in the console's memory and hakchi's memory
        /// boot started (EntryGo). stage(name, facts) tells each step before it runs ("begin", "menu-wait", "demo-end", "stage", "go").
        /// state: "loaded" (or the connection ends after "go": the console restarts into the image), "unknown" (memboot still running),
        /// "failed" (memboot refused the image, or it could not be staged: the menu this request paused is started again and the staged copy
        /// removed), "refused" (why: game, home, chooser, program, unclear, starting, running; nothing was stopped or written, or what this
        /// request paused was started again: "menu")</summary>
        public Dictionary<string, object> EntryRun(string owner, string fence, byte[] image, string sha, Action<string, Dictionary<string, object>> stage)
        {
            Owner(owner); Fence(fence);
            if (image == null || image.Length == 0 || !Hex64(sha) || Sha(image) != sha) throw new OpException("source-mismatch", global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_image_mismatch"));
            stage = stage ?? ((n, f) => { });
            stage("begin", null);
            RequestBegin(fence);
            var q = EntryQuiet(owner, fence, stage);
            if (q.TryGetValue("state", out var qs) && qs as string == "refused") return q;   // a pause's own answer has no state
            bool paused = q.TryGetValue("paused", out var qp) && qp is bool pb && pb;
            if (!paused)
            {
                // the menu was not running (CCS HOME or CCS Nucleus's chooser opened at power-on, a menu paused before): the memory boot would
                // end whatever holds the screen, and a program the menu did not start is never ended here
                var s = ScreenNow();
                var held = s["screen_count"] is int sc ? sc : -1;
                if (held != 0 || s["restart_pending"] is bool rp && rp || s["menu_switch"] is bool ms && ms)
                    return EntryRefused(held == 0 ? "starting" : s["state"] as string == "demo" ? "unclear" : WhyOf(s["kind"] as string), q, null);
            }
            string file = null;
            try
            {
                stage("stage", new Dictionary<string, object> { ["bytes"] = (long)image.Length });
                file = EntryStage(fence, image, sha);
                stage("go", null);
                var g = EntryGo(fence, file, sha);
                g["paused"] = paused; g["waited"] = q["waited"]; g["checks"] = q["checks"];
                if (g["state"] as string == "failed") { g["menu"] = paused ? EntryResume(owner, fence) : null; EntryUnstage(fence, file); }
                return g;
            }
            catch (OpException ex) when (ex.Code == "source-mismatch" || ex.Code == "entry-stage" || ex.Code == "entry-loaded")
            {
                // nothing was started: the staged copy goes, and the menu this request paused starts again
                var menu = paused ? EntryResume(owner, fence) : null;
                if (file != null) EntryUnstage(fence, file);
                return new Dictionary<string, object> { ["state"] = "failed", ["code"] = ex.Code, ["problem"] = ex.Message, ["paused"] = paused, ["menu"] = menu, ["waited"] = q["waited"], ["checks"] = q["checks"] };
            }
            catch (OperationCanceledException)
            {
                if (file != null) EntryUnstage(fence, file);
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
