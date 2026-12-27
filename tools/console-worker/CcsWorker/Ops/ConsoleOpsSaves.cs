// Classic Cart Studio console transport worker. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The cartridge saves of Classic Cart Studio's game player in its shared data folder on the console (SavesDir/KEY/cart.sav, KEY the
// game's content SHA-256): read (SaveState) and sent (SaveWrite). Only these fixed places, never a path from a request. Stock BusyBox
// 1.24.1 applets: its ls has -i, -l, -n and -d (the file number, the access, the owner's numbers and the size of the entry itself);
// its mv -f replaces a regular file with one rename on the same storage; its ln without -f makes a second name only where nothing is;
// flock is the console's /usr/bin/flock. A sent save's mark (SaveMark) is set and read with chattr -v and lsattr -v, the applets of
// BusyBox 1.29 that Hakchi2 CE's installation puts in its root file system, which a running hakchi console mounts over the system
// (every shell there finds them, as CCS Nucleus's scripts find its sed); without them, or on storage without generation numbers, no
// save is sent.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace CcsWorker.Ops
{
    public sealed partial class ConsoleOps
    {
        public const string SavesRoot = "/var/lib/ccs", SavesData = "/var/lib/ccs/data", SavesDir = "/var/lib/ccs/data/saves";
        /// <summary>save folders one save-state reads (its command stays well under MaxCommandBytes)</summary>
        public const int SaveKeysMax = 48;
        /// <summary>the largest save one save-write sends: its base64 fits one request line (WorkerServer.MaxLine). Every layout the game
        /// player keeps is smaller (Mapper 30 flash: 524,800 bytes)</summary>
        public const int SaveSendMax = 600000;
        public const long SaveSpare = 65536;   // free space kept beyond the new save while the old one is still there
        public static readonly Regex SaveKey = new Regex("^[0-9a-f]{64}\\z"), SaveAttempt = new Regex("^[0-9a-f]{8}\\z");
        /// <summary>the sync's mark of a cartridge save sent to this game's folder: the first 32 bits of the SHA-256 of "ccs-cart-sync/1\n"
        /// KEY "\n" SHA "\n" (SHA: the save's own SHA-256), never 0, as a decimal number. SaveWrite sets it as the generation number of the
        /// very file it sends, before that file takes the name cart.sav; the console's game player (gp_session.c cs_mark) takes a cart.sav
        /// as a synced save only when it carries exactly this. It names no device, console or time</summary>
        public static string SaveMark(string key, string sha)
        {
            using (var h = System.Security.Cryptography.SHA256.Create())
            {
                var d = h.ComputeHash(System.Text.Encoding.ASCII.GetBytes("ccs-cart-sync/1\n" + key + "\n" + sha + "\n"));
                uint m = (uint)d[0] << 24 | (uint)d[1] << 16 | (uint)d[2] << 8 | d[3];
                return (m == 0 ? 1u : m).ToString(CultureInfo.InvariantCulture);
            }
        }
        static readonly Regex LsFile = new Regex("^-([r-][w-][xsS-])([r-][w-][xsS-])([r-][w-][xtT-])\\z");
        static readonly Regex Digits = new Regex("^[0-9]{1,19}\\z");

        // the game players that run (Classic Cart Studio's player; /proc keeps the first 15 characters of a program's name)
        const string ScanPlayers = "p=0; for c in '/proc'/[0-9]*/comm; do n=''; { read -r n < \"$c\"; } 2>/dev/null || continue; case \"$n\" in ccs-player*) p=$((p+1));; esac; done; ";
        // own PATH: a folder owned by root that only its owner can change (ls's spelling: d, then neither group nor others may write)
        const string OwnFn = "own(){ set -- $(ls -lnid \"$1\" 2>/dev/null); [ \"$4\" = 0 ] || return 1; case \"$2\" in d????-??-?) return 0;; esac; return 1; }; ";
        // /var/lib/ccs, its data folder and its saves folder: "ok" when each is a real folder of root's that only root can change, else what
        // the first other one is ("owner": a real folder of another owner, or one others can change)
        static readonly string ScanChain = OwnFn + "c=ok; for q in " + Q(SavesRoot) + " " + Q(SavesData) + " " + Q(SavesDir) + "; do if [ -L \"$q\" ]; then c=link; elif [ -d \"$q\" ]; then own \"$q\" && continue; c=owner; elif [ -e \"$q\" ]; then c=other; else c=none; fi; break; done; ";
        // one save folder: "key KEY link|none|other" (the folder), or "key KEY dir DIRNUMBER DIRUID DIRACCESS link|none|other", or
        // "key KEY dir DIRNUMBER DIRUID DIRACCESS file NUMBER ACCESS UID GID SIZE SHA-256 LINKS" ("-" for what could not be read). The
        // file's SHA-256 counts only when the file is exactly the same entry after it was read as before (else "-"). Nothing is followed
        // through a link, nothing is locked and nothing is changed
        static readonly string SaveEntry = "se(){ k=$1; d=" + Q(SavesDir) + "/$k; f=$d/cart.sav; if [ -L \"$d\" ]; then echo \"key $k link\"; return; elif [ ! -e \"$d\" ]; then echo \"key $k none\"; return; elif [ ! -d \"$d\" ]; then echo \"key $k other\"; return; fi; " +
            "set -- $(ls -lnid \"$d\" 2>/dev/null); dd=\"${1:--} ${4:--} ${2:--}\"; if [ -L \"$f\" ]; then echo \"key $k dir $dd link\"; elif [ ! -e \"$f\" ]; then echo \"key $k dir $dd none\"; elif [ ! -f \"$f\" ]; then echo \"key $k dir $dd other\"; " +
            "else b=$(ls -lnid \"$f\" 2>/dev/null); h=$(sha256sum < \"$f\" 2>/dev/null); h=${h%% *}; [ -n \"$b\" ] && [ \"$(ls -lnid \"$f\" 2>/dev/null)\" = \"$b\" ] || h=-; set -- $b; echo \"key $k dir $dd file ${1:--} ${2:--} ${4:--} ${5:--} ${6:--} ${h:--} ${3:--}\"; fi; }; ";

        static List<string> SaveKeys(IList<object> keys)
        {
            var l = (keys ?? new List<object>()).Select(k => k as string).ToList();
            if (l.Count > SaveKeysMax || l.Any(k => k == null || !SaveKey.IsMatch(k)) || l.Distinct().Count() != l.Count) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_keys_arguments", "max", SaveKeysMax.ToString(CultureInfo.InvariantCulture)));
            return l;
        }

        /// <summary>"-rw-r--r--" as "0644"; null for anything but a plain file's access without set-id bits</summary>
        static string OctalOf(string ls)
        {
            var m = LsFile.Match(ls ?? ""); if (!m.Success) return null;
            int v = 0;
            foreach (var g in new[] { m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value })
            {
                if (g[2] != 'x' && g[2] != '-') return null;
                v = v * 8 + (g[0] == 'r' ? 4 : 0) + (g[1] == 'w' ? 2 : 0) + (g[2] == 'x' ? 1 : 0);
            }
            return "0" + Convert.ToString(v, 8).PadLeft(3, '0');
        }
        /// <summary>"0644" as "-rw-r--r--" (ls's spelling, compared on the console); null when not three octal digits after the 0</summary>
        static string LsOf(string octal)
        {
            if (octal == null || !Regex.IsMatch(octal, "^0[0-7]{3}\\z")) return null;
            return "-" + string.Concat(octal.Substring(1).Select(ch => { int d = ch - '0'; return ((d & 4) != 0 ? "r" : "-") + ((d & 2) != 0 ? "w" : "-") + ((d & 1) != 0 ? "x" : "-"); }));
        }

        static readonly Regex OwnDir = new Regex("^d.{4}-.{2}-.\\z");
        static Dictionary<string, object> SaveEntryOf(string[] t)
        {
            // t: "key", KEY, then the folder's state and, for a folder, its number, owner and access and the file's state
            var e = new Dictionary<string, object> { ["dir"] = t[2], ["file"] = "none" };
            if (t[2] != "dir") return e;
            if (t.Length < 7) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_state_could_not_be_read"));
            e["dir_id"] = Digits.IsMatch(t[3]) ? t[3] : null;
            e["dir_uid"] = Digits.IsMatch(t[4]) ? (object)long.Parse(t[4], CultureInfo.InvariantCulture) : null;
            // the save folder's own: root's, and only root can change it (as each folder on the way to it)
            e["dir_safe"] = e["dir_id"] != null && t[4] == "0" && OwnDir.IsMatch(t[5]);
            e["file"] = t[6];
            if (t[6] != "file") return e;
            if (t.Length != 14) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_state_could_not_be_read"));
            e["file_id"] = Digits.IsMatch(t[7]) ? t[7] : null;
            e["mode"] = OctalOf(t[8]);
            e["uid"] = Digits.IsMatch(t[9]) ? (object)long.Parse(t[9], CultureInfo.InvariantCulture) : null;
            e["gid"] = Digits.IsMatch(t[10]) ? (object)long.Parse(t[10], CultureInfo.InvariantCulture) : null;
            e["size"] = Digits.IsMatch(t[11]) ? (object)long.Parse(t[11], CultureInfo.InvariantCulture) : null;
            e["sha256"] = Hex64(t[12]) ? t[12] : null;
            e["nlink"] = Digits.IsMatch(t[13]) ? (object)long.Parse(t[13], CultureInfo.InvariantCulture) : null;
            return e;
        }

        // the menu, the game players and what holds the screen, as one read: "players P", "menu M U", "emu X", ScanScreen's lines
        static readonly string ScanUse = ScanPlayers + "echo \"players $p\"; " + ScanMenu + "echo \"menu $m $u\"; echo \"emu $x\"; " + ScanScreen;

        static Dictionary<string, object> UseOf(List<string> lines)
        {
            int Num(string head) { var l = lines.LastOrDefault(x => x.StartsWith(head + " ", StringComparison.Ordinal)); return l != null && int.TryParse(l.Substring(head.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1; }
            var mc = MenuCounts(lines.LastOrDefault(x => x.StartsWith("menu ", StringComparison.Ordinal)));
            var st = lines.LastOrDefault(x => x.StartsWith("start ", StringComparison.Ordinal))?.Split(' ');
            int players = Num("players"), emu = Num("emu");
            if (mc == null || st == null || st.Length != 4 || players < 0 || emu < 0 || !int.TryParse(st[1], out var rq) || !int.TryParse(st[2], out var sw) || !int.TryParse(st[3], out var held) || held < 0)
                throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_state_could_not_be_read"));
            var names = lines.Where(x => x.StartsWith("screen ", StringComparison.Ordinal)).Select(x => ScreenName(x.Substring(7))).Take(ScreenNamesMax).ToList();
            bool menu = (bool)mc["menu"], manager = (bool)mc["manager"];
            // the console's usual menu: the menu and its manager run, nothing else holds the screen, no game player, no Nintendo emulator
            // (a game or the automatic demo), and no menu start or folder switch under way
            var usual = menu && manager && held == 0 && players == 0 && emu == 0 && rq == 0 && sw == 0;
            string kind = players > 0 ? "ccs-home" : emu > 0 ? "game" : held > 0 ? ScreenKind(names) : null;
            return new Dictionary<string, object>
            {
                ["players"] = players, ["menu"] = menu, ["manager"] = manager, ["held"] = held, ["kind"] = kind, ["emulators"] = emu,
                ["restart_pending"] = rq > 0, ["menu_switch"] = sw > 0, ["usual"] = usual, ["screen"] = names,
            };
        }

        /// <summary>read only: the cartridge saves of Classic Cart Studio's game player in its shared saves folder for these save folder
        /// names (KEY: 64 lowercase hex, at most SaveKeysMax): {"chain": "ok" when /var/lib/ccs, its data folder and saves folder are real
        /// folders of root's that only root can change (else link, owner, other or none, and no key is read), "players": how many game players
        /// run, "screen": the menu, its manager, what holds the screen ("usual": the console shows its usual menu and nothing else runs),
        /// "keys": {KEY: {"dir": dir, none, link or other, "dir_id" (the folder's number), "dir_uid", "dir_safe" (root's, and only root can
        /// change it), "file": file, none, link or other, and for a file "file_id" (its number), "mode" (its access, "0644"; null for anything
        /// but a plain file's), "uid", "gid", "size", "sha256" (null unless the file stayed exactly the same while it was read), "nlink"}}}.
        /// Nothing is followed through a link, nothing is locked (a game that starts meanwhile is never kept from starting) and nothing is
        /// changed</summary>
        public Dictionary<string, object> SaveState(IList<object> keys)
        {
            var l = SaveKeys(keys); CheckCancel();
            var cmd = ScanChain + "ch=$c; echo \"chain $c\"; " + ScanUse + SaveEntry + (l.Count > 0 ? "if [ $ch = ok ]; then for k in " + string.Join(" ", l) + "; do se \"$k\"; done; fi" : "true");
            var r = Exec(cmd, null, 262144);
            if (r.Code != 0 || r.Overflow) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_state_could_not_be_read"));
            var lines = r.Text.Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var chain = lines.FirstOrDefault(x => x.StartsWith("chain ", StringComparison.Ordinal))?.Substring(6);
            if (chain != "ok" && chain != "link" && chain != "owner" && chain != "other" && chain != "none") throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_state_could_not_be_read"));
            var use = UseOf(lines);
            var got = new Dictionary<string, object>();
            foreach (var x in lines.Where(x => x.StartsWith("key ", StringComparison.Ordinal)))
            {
                var t = x.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (t.Length < 3 || !l.Contains(t[1]) || got.ContainsKey(t[1]) || !new[] { "dir", "none", "link", "other" }.Contains(t[2])) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_state_could_not_be_read"));
                if (t[2] == "dir" && (t.Length < 7 || !new[] { "file", "none", "link", "other" }.Contains(t[6]))) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_state_could_not_be_read"));
                got[t[1]] = SaveEntryOf(t);
            }
            if (chain == "ok" && got.Count != l.Count) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_state_could_not_be_read"));
            return new Dictionary<string, object> { ["chain"] = chain, ["players"] = use["players"], ["screen"] = use, ["keys"] = got };
        }

        /// <summary>one cartridge save sent: data becomes SavesDir/KEY/cart.sav. In one command, under the request guard of the operation
        /// that began with fence (Guard): the saves folder's chain real folders of root's that only root can change; no game player, no
        /// Nintendo emulator and nothing else on the screen, and either the console's usual menu on the TV, or (owner) the menu paused by that
        /// operation (this program's mark names it) with nothing running in its place. The game's save folder: the one save-state read
        /// (expect "dir_id"; "none": there was none, so only a new one is made, the only folder this makes), root's and only root's to change,
        /// entered (every name after this is in that very folder), and held with the game player's own locks the way it takes them
        /// (gp_save.c gp_lib_open: the folder itself, then its session.lock when there is one; never made, never removed): a game player that
        /// has the game open, or one that starts now, keeps it from being sent and is never ended. No game player runs. The file there now
        /// exactly expect (its SHA-256, size, file number, access and owner, as save-state read it, and its one name) or nothing there
        /// (expect "absent"). Then
        /// the bytes written beside it (.ccs-sync-ATTEMPT.tmp, made only where nothing is), counted and hashed, given the old file's owner and
        /// access (a new save: root's, 0644), given the sync's mark (SaveMark: the file's generation number, set with chattr -v and read back
        /// with lsattr -v; a console that cannot set it gets no save) and flushed. Just before the rename everything is checked again: every
        /// folder on the way is still a real folder of root's that only root can change, the save folder is still the one at its place, no
        /// game player runs, the old file is as expected (with one name). The file is
        /// replaced in one rename (no file there: a second name made where nothing is, then the staging name removed). Never truncated or
        /// removed first. Flushed again, the console's caches dropped (the file's contents and entry are read from its storage again) and
        /// the file read back: in the same folder at its place, the very file staged (its number, one name), its mark, SHA-256, size, access
        /// and owner. A game that may have started meanwhile (session.lock made since, or a game player running) leaves the result unknown.
        /// Any refusal before the rename leaves the save as it was (the staging file removed, a folder made for it removed again while
        /// empty); the free space is checked first (SaveSpare beyond the new save). Its answer: {"result": "committed", "sha256", "size",
        /// "file_id", "mode", "uid", "gid", "mark", "players_after": game players that run after it, "made_dir"}</summary>
        public Dictionary<string, object> SaveWrite(Dictionary<string, object> a)
        {
            string S(string k) => a.TryGetValue(k, out var v) ? v as string : null;
            var key = S("key"); var attempt = S("attempt"); var want = S("sha256"); var fence = Fence(S("fence"));
            var owner = S("owner"); if (owner != null) Owner(owner);
            if (key == null || !SaveKey.IsMatch(key) || attempt == null || !SaveAttempt.IsMatch(attempt) || !Hex64(want)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
            if (!(a.TryGetValue("size", out var so) && so is int size0)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
            // clean: earlier attempts of this program on this save folder whose staging copy may still be there (their names were kept on
            // this computer before they were sent); only such a copy, a plain file, is removed
            var clean = new List<string>();
            if (a.TryGetValue("clean", out var co) && co != null)
            {
                if (!(co is List<object> cl) || cl.Count > 8) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
                foreach (var x in cl)
                {
                    if (!(x is string cs) || !SaveAttempt.IsMatch(cs) || cs == attempt || clean.Contains(cs)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
                    clean.Add(cs);
                }
            }
            long size = size0;
            if (!(a.TryGetValue("b64", out var bo) && bo is string b64)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
            byte[] data;
            try { data = Convert.FromBase64String(b64); } catch (FormatException) { throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.b64_is_not_base64")); }
            if (data.Length != size || size < 1 || size > SaveSendMax) throw new OpException("too-large", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
            if (Sha(data) != want) throw new OpException("source-mismatch", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_not_the_expected_bytes_its", "what", "data"));
            // what must be there now
            var ex = a.TryGetValue("expect", out var eo) ? eo as Dictionary<string, object> : null;
            if (ex == null) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
            bool absent = ex.TryGetValue("absent", out var ab) && ab is bool abb && abb;
            // the save folder save-state read: its number, or "none" (there was none); not given: whichever there is now
            string dirId = ex.TryGetValue("dir_id", out var dio) && dio != null ? Convert.ToString(dio, CultureInfo.InvariantCulture) : null;
            if (dirId != null && dirId != "none" && !Digits.IsMatch(dirId)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
            if (dirId == "none" && !absent) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
            string check, ownerOf, accessOf;
            if (absent)
            {
                if (ex.Count != (dirId != null ? 2 : 1)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
                check = "ck(){ [ ! -e \"$f\" ] && [ ! -L \"$f\" ]; }; ";
                ownerOf = "0:0"; accessOf = "644";
            }
            else
            {
                string E(string k) => ex.TryGetValue(k, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
                var esha = E("sha256"); var esize = E("size"); var eid = E("file_id"); var els = LsOf(E("mode")); var euid = E("uid"); var egid = E("gid");
                if (!Hex64(esha) || esize == null || !Digits.IsMatch(esize) || eid == null || !Digits.IsMatch(eid) || els == null || euid == null || !Digits.IsMatch(euid) || egid == null || !Digits.IsMatch(egid))
                    throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_write_arguments"));
                check = "ck(){ [ ! -L \"$f\" ] && [ -f \"$f\" ] || return 1; set -- $(ls -lnid \"$f\" 2>/dev/null); [ \"$1\" = '" + eid + "' ] && [ \"$2\" = '" + els + "' ] && [ \"$3\" = 1 ] && [ \"$4\" = '" + euid + "' ] && [ \"$5\" = '" + egid + "' ] && [ \"$6\" = '" + esize + "' ] || return 1; " +
                        "h=$(sha256sum < \"$f\" 2>/dev/null); [ \"${h%% *}\" = '" + esha + "' ]; }; ";
                ownerOf = euid + ":" + egid; accessOf = E("mode").Substring(1);
            }
            CheckCancel();
            // room for the new save while the old one is still there (the command itself also stops at a full storage)
            var free = Df(SavesData);
            if (free["free_bytes"] is long fb && fb < size + SaveSpare) throw new OpException("no-space", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_no_space"));
            var gate = owner == null
                ? "if [ $p -gt 0 ] || [ $m -eq 0 ] || [ $u -eq 0 ] || [ $x -gt 0 ] || [ $s -gt 0 ] || [ $r -gt 0 ] || [ $k -gt 0 ]; then echo \"busy $p $m $u $x $s $r $k\"; exit 30; fi; "
                : "if [ $p -gt 0 ] || [ $m -gt 0 ] || [ $u -gt 0 ] || [ $x -gt 0 ] || [ $s -gt 0 ] || [ $r -gt 0 ] || [ $k -gt 0 ]; then echo \"busy $p $m $u $x $s $r $k\"; exit 30; fi; " +
                  "pm=" + Q(ConsolePath.MenuPausedMark) + "; o=''; if [ -f \"$pm\" ] && [ ! -L \"$pm\" ]; then { read -r o < \"$pm\"; } 2>/dev/null; fi; [ \"$o\" = '" + owner + "' ] || { echo 'busy paused-other'; exit 30; }; ";
            var mark = SaveMark(key, want);
            // ScanScreen leaves x as its own loop's name: the emulators are counted again into x just before the check
            var cmd = Guard(fence, false) + ScanChain + "[ $c = ok ] || exit 31; " + ScanPlayers + ScanMenu + "e=$x; " + ScanScreen + "x=$e; " + gate +
                      "d=" + Q(SavesDir) + "/" + key + "; md=0; sl=0; t=''; " +
                      // a refusal before the rename: the staging file removed, a folder made for it removed again while empty
                      "no(){ [ -n \"$t\" ] && rm -f \"$t\"; [ $md = 1 ] && rmdir \"$d\" 2>/dev/null; exit $1; }; " +
                      "if [ -L \"$d\" ] || { [ -e \"$d\" ] && [ ! -d \"$d\" ]; }; then exit 31; fi; " +
                      (dirId == "none" ? "if [ -e \"$d\" ]; then exit 32; fi; " : dirId != null ? "[ -d \"$d\" ] || exit 32; " : "") +
                      (absent ? "if [ ! -e \"$d\" ]; then mkdir -m 755 \"$d\" || exit 34; md=1; fi; " : "[ -d \"$d\" ] || exit 32; ") +
                      // in the folder itself from here: the folder at its place is the one entered, root's and only root's to change
                      "cd \"$d\" || no 31; set -- $(ls -lnid . 2>/dev/null); di=$1; dp(){ [ ! -L \"$d\" ] && set -- $(ls -lnid \"$d\" 2>/dev/null) && [ -n \"$di\" ] && [ \"$1\" = \"$di\" ]; }; " +
                      "own . && dp || no 31; " + (dirId != null && dirId != "none" ? "[ \"$di\" = '" + dirId + "' ] || no 32; " : "") +
                      // the game player's own locks, as it takes them: the folder, then session.lock when there is one
                      "exec 6< . || no 31; flock -x -n 6 || { echo 'busy lock'; no 30; }; " +
                      "if [ -e session.lock ] || [ -L session.lock ]; then [ -f session.lock ] && [ ! -L session.lock ] || no 31; exec 7< session.lock || no 31; flock -x -n 7 || { echo 'busy lock'; no 30; }; sl=1; fi; " +
                      ScanPlayers + "[ $p -eq 0 ] || { echo 'busy player'; no 30; }; " +
                      "f=cart.sav; " + check + "ck || no 32; " +
                      (clean.Count > 0 ? "for o in " + string.Join(" ", clean) + "; do o=.ccs-sync-$o.tmp; if [ -f \"$o\" ] && [ ! -L \"$o\" ]; then rm -f \"$o\"; fi; done; " : "") +
                      "if [ -e .ccs-sync-" + attempt + ".tmp ] || [ -L .ccs-sync-" + attempt + ".tmp ]; then no 33; fi; t=.ccs-sync-" + attempt + ".tmp; " +
                      "set -C; cat > \"$t\" || no 35; set +C; " +
                      "n=$(wc -c < \"$t\"); n=$((n+0)); [ \"$n\" -eq " + size + " ] || no 36; h=$(sha256sum < \"$t\"); [ \"${h%% *}\" = '" + want + "' ] || no 36; " +
                      "chown " + ownerOf + " \"$t\" && chmod " + accessOf + " \"$t\" || no 35; " +
                      // the sync's mark on this very file, read back
                      "chattr -v " + mark + " \"$t\" 2>/dev/null; set -- $(lsattr -v \"$t\" 2>/dev/null); [ \"$1\" = '" + mark + "' ] || no 38; " +
                      "[ -f \"$t\" ] && [ ! -L \"$t\" ] || no 35; set -- $(ls -lnid \"$t\" 2>/dev/null); ti=$1; [ \"$3\" = 1 ] && [ -n \"$ti\" ] || no 35; sync; " +
                      // just before the rename: every folder on the way as at the start, the same folder, no game player, the file as
                      // expected (also its one name: a second name for the earlier file would keep it outside the reviewed replacement)
                      ScanChain + "[ $c = ok ] || no 31; own . && dp || no 31; " + ScanPlayers + "[ $p -eq 0 ] || { echo 'busy player'; no 30; }; ck || no 32; " +
                      (absent ? "ln \"$t\" \"$f\" || { if [ -e \"$f\" ] || [ -L \"$f\" ]; then no 32; fi; no 37; }; rm -f \"$t\" || exit 39; "
                              : "mv -f \"$t\" \"$f\" || no 37; ") +
                      "t=''; sync; echo 3 > /proc/sys/vm/drop_caches 2>/dev/null; " +
                      // read back: the folder at its place, the very file staged, its mark; a game that may have started since leaves it unknown
                      "dp && [ -f \"$f\" ] && [ ! -L \"$f\" ] && [ ! -e .ccs-sync-" + attempt + ".tmp ] || exit 39; " +
                      "if [ $sl = 0 ] && { [ -e session.lock ] || [ -L session.lock ]; }; then exit 39; fi; " +
                      "set -- $(lsattr -v \"$f\" 2>/dev/null); mk=${1:--}; set -- $(ls -lnid \"$f\" 2>/dev/null); h=$(sha256sum < \"$f\" 2>/dev/null); h=${h%% *}; " +
                      "i=${1:--}; a=${2:--}; l=${3:--}; v=${4:--}; g=${5:--}; z=${6:--}; " + ScanPlayers + "echo \"committed $i $a $v $g $z ${h:--} $p $md $l $ti $mk\"";
            var input = new SourceStream(data, cancelled, progress);
            var res = Exec(cmd, input, 131072, CommandTimeoutMs);
            Guarded(res);
            var lines = res.Text.Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            if (res.Code == 30)
            {
                var b = lines.LastOrDefault(x => x.StartsWith("busy ", StringComparison.Ordinal))?.Split(' ');
                string why = "not-ready";
                if (b != null && b.Length == 2 && b[1] == "paused-other") why = "paused-other";
                else if (b != null && b.Length == 2 && (b[1] == "lock" || b[1] == "player")) why = "home";   // the game is open in a game player, or one started
                else if (b != null && b.Length == 8)
                {
                    int N(int i) => int.TryParse(b[i], out var n) ? n : 1;
                    var names = lines.Where(x => x.StartsWith("screen ", StringComparison.Ordinal)).Select(x => ScreenName(x.Substring(7))).ToList();
                    why = N(1) > 0 ? "home" : N(4) > 0 ? "game" : N(5) > 0 ? ScreenKind(names) switch { "ccs-home" => "home", "chooser" => "chooser", "game" => "game", _ => "program" }
                        : N(6) > 0 || N(7) > 0 ? "not-ready" : owner != null ? "menu-running" : "not-ready";
                }
                throw new OpException("save-busy", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_console_busy"), why);
            }
            if (res.Code == 31) throw new OpException("save-folder", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_folder_not_plain"));
            if (res.Code == 32) throw new OpException("save-changed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_changed"));
            if (res.Code == 33) throw new OpException("save-staging", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_staging_exists"));
            if (res.Code == 36 && input.Stopped) throw new OpException("cancelled", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_cancelled"));
            // the console could not give the file the sync's mark (its game player would not know the save as one a sync put there):
            // nothing was changed, and nothing is sent until it can
            if (res.Code == 38) throw new OpException("save-unmarked", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_not_written", "err", "no"));
            if (res.Code >= 34 && res.Code <= 37)
            {
                if (res.Err.IndexOf("No space", StringComparison.OrdinalIgnoreCase) >= 0) throw new OpException("no-space", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_no_space"));
                throw new OpException("write-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_not_written", "err", res.Err.Length > 0 ? "yes" : "no", "error", res.Err.Length > 0 ? (object)Bound(res.Err, 400) : null));
            }
            var last = lines.LastOrDefault();
            var t = last?.Split(' ');
            // committed NUMBER ACCESS UID GID SIZE SHA-256 PLAYERS MADE LINKS STAGED MARK: the file read back is the very file staged (its
            // number), with one name, the mark, the bytes sent and the access and owner it was given
            if (res.Code != 0 || t == null || t.Length != 12 || t[0] != "committed")
                throw new OpException("save-unconfirmed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_unconfirmed"));
            var mode = OctalOf(t[2]);
            long.TryParse(t[5], NumberStyles.None, CultureInfo.InvariantCulture, out var gotSize);
            if (t[6] != want || gotSize != size || mode == null || mode.Substring(1) != accessOf.PadLeft(3, '0') || t[3] + ":" + t[4] != ownerOf
                || !Digits.IsMatch(t[1]) || !Digits.IsMatch(t[3]) || !Digits.IsMatch(t[4]) || t[9] != "1" || t[10] != t[1] || t[11] != mark)
                throw new OpException("save-unconfirmed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.save_unconfirmed"));
            int.TryParse(t[7], out var after);
            return new Dictionary<string, object>
            {
                ["result"] = "committed", ["sha256"] = t[6], ["size"] = gotSize, ["file_id"] = t[1], ["mode"] = mode,
                ["uid"] = long.Parse(t[3], CultureInfo.InvariantCulture), ["gid"] = long.Parse(t[4], CultureInfo.InvariantCulture),
                ["mark"] = mark, ["players_after"] = after, ["made_dir"] = t[8] == "1",
            };
        }
    }
}
