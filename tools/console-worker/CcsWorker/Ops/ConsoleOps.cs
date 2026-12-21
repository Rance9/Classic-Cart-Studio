// Classic Cart Studio console transport worker. GPL-3.0-or-later.
// The console operations K3 needs, each one fixed shell text over IConsoleShell with checked, single-quoted paths. Only applets the
// console's own stock BusyBox 1.24.1 has are used (its mv has no -T, and "mv a b" moves a INTO b when b resolves to a folder: no
// operation ever renames onto an existing path, and the pointer's mv -f replaces a regular file it checked in the same command);
// "hakchi" only for identification and hakchi's own module install/uninstall.
// identify follows Hakchi2 CE 3.9.3 hakchi.cs Shell_OnConnected (commit 25bfcfd; GPL-3.0): the same commands, the same version
// minimums and the same CanInteract rule. Modified by Rance9, 2026: the running kernel is read from /proc (the stock BusyBox has no
// uname); nothing is cached or changed on the console.
using CcsWorker.Shell;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsWorker.Ops
{
    public sealed partial class ConsoleOps
    {
        public const int CommandTimeoutMs = 20000;      // the longest silence a command may keep
        public const int SimpleTimeoutMs = 2000;        // upstream ExecuteSimple
        public const int ModuleTimeoutMs = 60000;
        public const int CollectionsTimeoutMs = 600000;   // a collection's entries written and checked one by one
        public const int ProgressStep = 256 * 1000;
        // The longest command text one request sends, in UTF-8 bytes as it goes out. The Dropbear in hakchi's image (2018.76) ends the
        // whole connection when a command is longer than 9,000 bytes (it reads it with buf_getstring, which exits on "String too long"),
        // so every command stays well under that; a clovershell frame (64 KB) is larger still.
        public const int MaxCommandBytes = 8192;

        readonly IConsoleShell sh;
        readonly string packageRoot;
        readonly Func<bool> cancelled;
        readonly Action<long, long> progress;

        public ConsoleOps(IConsoleShell shell, string packageRoot, Func<bool> cancelled = null, Action<long, long> progress = null)
        {
            sh = shell; this.packageRoot = packageRoot; this.cancelled = cancelled ?? (() => false); this.progress = progress ?? ((a, b) => { });
        }

        /// <summary>tests only: the method packages' pins (the shipped worker always uses ConsolePath.MethodPackages)</summary>
        internal IDictionary<string, string> MethodPins = ConsolePath.MethodPackages;

        static string Q(string p) => ConsolePath.Q(p);

        sealed class Run
        {
            public int Code; public byte[] Out; public string Err; public bool Overflow;
            public string Text => Encoding.UTF8.GetString(Out);
        }

        Run Exec(string command, Stream stdin = null, int maxOut = 1 << 20, int timeoutMs = CommandTimeoutMs)
        {
            // never sent: on the console a longer command would end the connection rather than fail alone
            int size = Encoding.UTF8.GetByteCount(command);
            if (size > MaxCommandBytes) throw new InvalidOperationException("a console command of " + size + " bytes is longer than the " + MaxCommandBytes + "-byte limit; it was not sent");
            var o = new BoundedStream(maxOut); var e = new BoundedStream(8192);
            int code = sh.Execute(command, stdin, o, e, timeoutMs);
            return new Run { Code = code, Out = o.ToArray(), Err = Encoding.UTF8.GetString(e.ToArray()).Trim(), Overflow = o.Overflow };
        }

        string Simple(string command) => Encoding.UTF8.GetString(ExecBytes(command)).Trim();
        byte[] ExecBytes(string command) { var r = Exec(command, null, 65536, SimpleTimeoutMs); return r.Out; }
        void CheckCancel() { if (cancelled()) throw new OperationCanceledException(global::CcsBackup.L10n.Msg.T("workbench.console_ops.cancelled_between_commands")); }

        // the real folders from the write root down to the path's parent: none may be a link (writing through one would land elsewhere)
        static string Chain(string path)
        {
            var root = ConsolePath.RootOf(path); var parent = ConsolePath.Parent(path); var list = new List<string>();
            if (root == null || path == root) list.Add(parent);
            else for (var d = parent; ; d = ConsolePath.Parent(d)) { list.Insert(0, d); if (d == root) break; }
            return "for q in " + string.Join(" ", list.Select(Q)) + "; do if [ -L \"$q\" ] || [ ! -d \"$q\" ]; then echo 'parent-not-folder' >&2; exit 4; fi; done; ";
        }

        static OpException Fail(Run r, string code, string what) => new OpException(code, what + (r.Err.Length > 0 ? " (" + r.Err + ")" : ""));
        static bool Hex64(string s) => s != null && s.Length == 64 && s.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f');

        // ---------------------------------------------------------------- identification (hakchi.cs Shell_OnConnected)
        public Dictionary<string, object> Identify()
        {
            var r = new Dictionary<string, object>();
            r["md_partitioning"] = Exec("hakchi ismdPartitioning", null, 65536, SimpleTimeoutMs).Code == 0; CheckCancel();
            bool memboot = Exec("source /hakchi/config; [ \"$cf_memboot\" = \"y\" ]", null, 65536, SimpleTimeoutMs).Code == 0; r["minimal_memboot"] = memboot; CheckCancel();
            r["hwid"] = Simple("hakchi hwid").Replace(" ", ""); CheckCancel();
            r["kernel"] = Simple("cat /proc/sys/kernel/osrelease"); CheckCancel();
            string boot = null, kernelVersion = null, script = null, system = null; bool? custom = null, canInteract = null, versionFile = null;
            if (!memboot)
            {
                versionFile = Simple("[ -f /var/version ] && echo \"yes\"") == "yes"; CheckCancel();
                if (versionFile == true)
                {
                    var v = Exec("source /var/version && echo \"$bootVersion $kernelVersion $hakchiVersion\"", null, 65536, SimpleTimeoutMs);
                    if (v.Code != 0) throw Fail(v, "shell-error", "/var/version could not be read");
                    var parts = v.Text.Trim().Split(' ');
                    if (parts.Length < 3) throw new OpException("shell-error", "/var/version did not give three versions");
                    boot = parts[0]; kernelVersion = parts[1]; script = parts[2];
                }
                else { boot = "1.0.0"; kernelVersion = "3.4.112-00"; script = "v1.0.0-000"; }   // upstream: "severely outdated"
                canInteract = versionFile == true && !(Version(kernelVersion) < new Version(3, 4, 113) || Version(boot) < new Version(1, 0, 2)) && !(Version(script) < new Version(1, 0, 4, 118));
                CheckCancel();
                if (canInteract == true)
                {
                    system = Simple("hakchi eval 'echo \"$sftype-$sfregion\"'"); CheckCancel();
                    custom = Simple("hakchi currentFirmware") != "_nand_";
                }
            }
            // the console's model as its own software names it (Classic Cart Studio tells the NES Classic and the Super NES Classic apart by
            // board and REGION, never by a name on the PC) and where its data storage is mounted (/var/lib: the device and file system)
            string board = null, region = null, dataMount = null;
            if (!memboot && versionFile == true)
            {
                board = Simple("cat /etc/clover/boardtype"); CheckCancel();
                region = Simple("cat /etc/clover/REGION"); CheckCancel();
                dataMount = Simple("while read -r d m t o x; do [ \"$m\" = /var/lib ] && echo \"$d $t\"; done < /proc/mounts"); CheckCancel();
            }
            r["board"] = string.IsNullOrEmpty(board) ? null : board; r["region"] = string.IsNullOrEmpty(region) ? null : region; r["data_mount"] = string.IsNullOrEmpty(dataMount) ? null : dataMount;
            r["system"] = system; r["boot_version"] = boot; r["kernel_version"] = kernelVersion; r["hakchi_version"] = script; r["script_version"] = script;
            r["custom_firmware"] = custom; r["can_interact"] = canInteract; r["version_file"] = versionFile;
            return r;
        }

        public static Version Version(string ver)   // hakchi.cs ConvertVersion
        {
            var m = Regex.Match(ver ?? "", @"(?:\d+[\.-]){2,3}(?:\d+)+");
            return m.Success ? new Version(m.Value.Replace("-", ".")) : new Version(0, 0, 0, 0);
        }

        // ---------------------------------------------------------------- reading
        public Dictionary<string, object> Df(string path)
        {
            path = ConsolePath.Read(path);
            var r = Exec("df -k " + Q(path), null, 65536);
            if (r.Code != 0) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.df_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            var lines = r.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count < 2) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.df_gave_no_figures"));
            var tok = string.Join(" ", lines.Skip(1)).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);   // BusyBox wraps a long device name
            if (tok.Length < 4 || !long.TryParse(tok[1], out var blocks) || !long.TryParse(tok[3], out var avail)) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.df_s_figures_could_not_be"));
            return new Dictionary<string, object> { ["free_bytes"] = avail * 1024, ["total_bytes"] = blocks * 1024 };
        }

        public Dictionary<string, object> Stat(string path)
        {
            path = ConsolePath.Read(path);
            var r = Exec("p=" + Q(path) + "; if [ -L \"$p\" ]; then echo link; readlink \"$p\"; elif [ -d \"$p\" ]; then echo dir; elif [ -f \"$p\" ]; then echo file; wc -c < \"$p\"; elif [ -e \"$p\" ]; then echo other; else echo none; fi", null, 65536);
            var lines = r.Text.Split('\n');
            var type = lines[0].Trim();
            if (r.Code != 0 || !new[] { "link", "dir", "file", "other", "none" }.Contains(type)) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.stat_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            var d = new Dictionary<string, object> { ["type"] = type == "dir" ? "dir" : type };
            if (type == "file" && lines.Length > 1 && long.TryParse(lines[1].Trim(), out var size)) d["size"] = size;
            if (type == "link" && lines.Length > 1) d["target"] = lines[1].TrimEnd('\r');
            return d;
        }

        public Dictionary<string, object> List(string path)
        {
            path = ConsolePath.Read(path);
            var r = Exec("p=" + Q(path) + "; if [ -L \"$p\" ]; then echo not-a-folder; exit 3; elif [ -d \"$p\" ]; then echo folder; ls -1a \"$p\"; elif [ -e \"$p\" ]; then echo not-a-folder; exit 3; else echo none; fi", null, 4 << 20);
            var lines = r.Text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
            if (r.Code == 3) throw new OpException("not-a-folder", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_not_a_folder", "path", path));
            if (r.Code != 0 || r.Overflow) throw new OpException(r.Overflow ? "too-many" : "shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.listing_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            if (lines[0] == "none") return new Dictionary<string, object> { ["names"] = new List<object>(), ["exists"] = false };
            var names = lines.Skip(1).Where(n => n.Length > 0 && n != "." && n != "..").ToList();
            if (names.Count > 4096) throw new OpException("too-many", global::CcsBackup.L10n.Msg.T("workbench.console_ops.more_than_4_096_entries_in", "path", path));
            return new Dictionary<string, object> { ["names"] = names.Cast<object>().ToList(), ["exists"] = true };
        }

        /// <summary>Classic Cart Studio's whole data area as it is now, read only, for the backup prerequisite (Admission.SameCcsData): every
        /// folder, every file's SHA-256 and every link's target under /var/lib/ccs, in the backup inventory's terms ("/ccs/..."). The
        /// stock BusyBox has no find: a shell function walks the folders (links are never followed). Anything that cannot be read or told
        /// apart exactly (a name with a tab or a line break, an unfinished listing) is a Problem, which refuses the change.</summary>
        public CcsBackup.Engine.LiveTree Tree()
        {
            const string root = "/var/lib/ccs", data = "/var/lib";
            var r = Exec("w(){ local d=\"$1\" n; for n in \"$d\"/* \"$d\"/.[!.]* \"$d\"/..?*; do [ -e \"$n\" ] || [ -L \"$n\" ] || continue; " +
                         "if [ -L \"$n\" ]; then printf 'l\\t%s\\t%s\\n' \"$n\" \"$(readlink \"$n\")\"; elif [ -d \"$n\" ]; then printf 'd\\t%s\\n' \"$n\"; w \"$n\" || return 1; " +
                         "elif [ -f \"$n\" ]; then set -- $(sha256sum \"$n\") || return 1; printf 'f\\t%s\\t%s\\n' \"$n\" \"$1\"; else printf 'o\\t%s\\n' \"$n\"; fi; done; }; " +
                         "R=" + Q(root) + "; if [ -L \"$R\" ]; then echo link; elif [ -d \"$R\" ]; then echo tree; printf 'd\\t%s\\n' \"$R\"; w \"$R\" && echo end; else echo none; fi", null, 32 << 20, 600000);
            if (r.Overflow) return CcsBackup.Engine.LiveTree.Unreadable(global::CcsBackup.L10n.Msg.T("workbench.console_ops.more_than_32_mb_of_listing"));
            if (r.Code != 0) return CcsBackup.Engine.LiveTree.Unreadable(global::CcsBackup.L10n.Msg.T("workbench.console_ops.listing_ended_with_status", "code", r.Code.ToString()));
            var lines = r.Text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
            var t = new CcsBackup.Engine.LiveTree();
            if (lines.Count == 0) return CcsBackup.Engine.LiveTree.Unreadable(global::CcsBackup.L10n.Msg.T("workbench.console_ops.no_answer"));
            if (lines[0] == "none" && lines.Count == 1) return t;   // no Classic Cart Studio data on the console (nothing to lose)
            if (lines[0] == "link") return CcsBackup.Engine.LiveTree.Unreadable(root + " is a link");
            if (lines[0] != "tree" || lines[lines.Count - 1] != "end") return CcsBackup.Engine.LiveTree.Unreadable(global::CcsBackup.L10n.Msg.T("workbench.console_ops.listing_did_not_finish"));
            foreach (var l in lines.Skip(1).Take(lines.Count - 2))
            {
                var f = l.Split('\t');
                var p = f.Length > 1 ? f[1] : null;
                if (p == null || !(p == root || p.StartsWith(root + "/", StringComparison.Ordinal))) return CcsBackup.Engine.LiveTree.Unreadable(global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_could_not_be_told_apart", "value", Show(l)));
                var key = p.Substring(data.Length);
                string v = f[0] == "d" && f.Length == 2 ? "d" : f[0] == "o" && f.Length == 2 ? "o" : f[0] == "l" && f.Length == 3 ? "l:" + f[2] : f[0] == "f" && f.Length == 3 && Hex64(f[2]) ? "f:" + f[2] : null;
                if (v == null || t.Entries.ContainsKey(key)) return CcsBackup.Engine.LiveTree.Unreadable(global::CcsBackup.L10n.Msg.T("workbench.console_ops.entry_could_not_be_told_apart", "value", Show(l)));
                t.Entries[key] = v;
            }
            return t;
        }
        static string Show(string l) => l.Length > 80 ? l.Substring(0, 80) + "..." : l;

        public Dictionary<string, object> Sha256(IList<object> paths)
        {
            if (paths == null || paths.Count == 0 || paths.Count > 256) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.paths_1_to_256_console_paths"));
            var list = paths.Select(ConsolePath.Read).ToList();
            var hashes = new Dictionary<string, object>();
            // as many paths in one command as its whole text allows (MaxCommandBytes, counted as sent: the fixed text, each quoted path and
            // the spaces between them); the answers of all the commands together are the one answer
            var batch = new List<string>(); int bytes = HashCommandFixed;
            void Flush()
            {
                if (batch.Count == 0) return; CheckCancel();
                var r = Exec(HashCommand(batch), null, 1 << 20, 120000);
                if (r.Code != 0) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.sha256sum_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
                foreach (var line in r.Text.Split('\n'))
                {
                    var t = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (t.Length < 2) continue;
                    var p = t[t.Length - 1];
                    if (batch.Contains(p)) hashes[p] = Hex64(t[0]) ? t[0] : null;
                }
                foreach (var p in batch) if (!hashes.ContainsKey(p)) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.no_answer_for", "value", p));
                batch.Clear(); bytes = HashCommandFixed;
            }
            foreach (var p in list)
            {
                if (batch.Count > 0 && bytes + 1 + Encoding.UTF8.GetByteCount(Q(p)) > MaxCommandBytes) Flush();
                bytes += (batch.Count > 0 ? 1 : 0) + Encoding.UTF8.GetByteCount(Q(p)); batch.Add(p);
            }
            Flush();
            return new Dictionary<string, object> { ["hashes"] = hashes };
        }

        /// <summary>the one command that hashes these paths (a missing path, a folder or a link answers "- PATH")</summary>
        internal static string HashCommand(IEnumerable<string> batch) => HashHead + string.Join(" ", batch.Select(Q)) + HashTail;
        const string HashHead = "for p in ", HashTail = "; do if [ -f \"$p\" ] && [ ! -L \"$p\" ]; then sha256sum \"$p\" || echo \"- $p\"; else echo \"- $p\"; fi; done";
        static readonly int HashCommandFixed = Encoding.UTF8.GetByteCount(HashHead + HashTail);

        /// <summary>the places the console's menus list games: hakchi's folders on the data storage (its game storage and its overlay of
        /// the system's own games folder) and hakchi's folder on a USB drive or SD card (its findGameStorage looks there first)</summary>
        public static readonly string[] MenuRoots = { "/var/lib/hakchi", "/media/hakchi" };
        static readonly Regex MenuName = new Regex("^(pkg|games)/[0-9a-f]{16}\\.[0-9a-f]{8}$");

        /// <summary>Read only: which menu entries (.desktop files under MenuRoots) name one of Classic Cart Studio's copies, given as
        /// "pkg/COPY" (a CCS HOME copy) or "games/COPY" (a games copy); an entry names it when a line holds "ccs/NAME". The stock BusyBox has
        /// no find or grep: a shell function walks the folders and each entry is read line by line by the shell. A link is never walked: an
        /// entry that is a link is read through it. Any other link matters where the console's menus list games, or on the way there:
        /// games/ under a root (hakchi's game storage) and hakchi's overlay of the console's own games folder (rootfs/usr/share/games). There a
        /// link to a folder is accepted only when its real path is inside a root this walk reads (its folders are read there) or inside the
        /// console's read-only system image (/var/squashfs, mounted read-only: it was made before any copy existed and nothing writes to it),
        /// and is otherwise reported as "linked", as is a link that leads nowhere; a link to a file holds no entries. Links elsewhere (hakchi's
        /// own programs, libraries and settings) are not where the menus list games. complete is false when anything was not read or not
        /// told apart (an unreadable folder or entry,
        /// a reported link, a root that is a link or not a folder, an unfinished or unexpected answer): the caller then cannot know that
        /// nothing names a copy.</summary>
        public Dictionary<string, object> MenuRefs(IList<object> names)
        {
            if (names == null || names.Count == 0 || names.Count > 64) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.names_1_to_64_copies"));
            var list = names.Select(n => n as string).ToList();
            if (list.Any(n => n == null || !MenuName.IsMatch(n)) || list.Distinct().Count() != list.Count) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.names_pkg_copy_or_games_copy"));
            var needles = string.Join(" ", list.Select(n => "'ccs/" + n + "'"));
            var r = Exec("SQ=''; while read -r a m y o x; do [ \"$m\" = '/var/squashfs' ] && case \",$o,\" in *,ro,*) SQ='/var/squashfs';; esac; done < '/proc/mounts'; " +
                         "RC=''; for R in " + string.Join(" ", MenuRoots.Select(Q)) + "; do if [ -d \"$R\" ] && [ ! -L \"$R\" ]; then c=$(realpath \"$R\" 2>/dev/null) && RC=\"$RC $c\"; fi; done; " +
                         "k(){ local n=\"$1\" t c; case \"$n\" in \"$R/games\"|\"$R/games/\"*|\"$R/rootfs\"|\"$R/rootfs/usr\"|\"$R/rootfs/usr/share\"|\"$R/rootfs/usr/share/games\"|\"$R/rootfs/usr/share/games/\"*) ;; *) return 0;; esac; " +
                         "if [ -d \"$n\" ]; then t=$(realpath \"$n\" 2>/dev/null) || { printf 'linked\\t%s\\n' \"$n\"; return 0; }; " +
                         "for c in $RC $SQ; do case \"$t/\" in \"$c\"/*) return 0;; esac; done; printf 'linked\\t%s\\n' \"$n\"; elif [ ! -e \"$n\" ]; then printf 'linked\\t%s\\n' \"$n\"; fi; return 0; }; " +
                         "s(){ local f=\"$1\" l n h=' '; { while IFS= read -r l || [ -n \"$l\" ]; do for n in " + needles + "; do case \"$l\" in *\"$n\"*) case \"$h\" in *\" $n \"*) ;; *) h=\"$h$n \";; esac;; esac; done; done; } < \"$f\" || return 1; " +
                         "for n in $h; do set -- $(sha256sum \"$f\") || return 1; printf 'ref\\t%s\\t%s\\t%s\\n' \"${n#ccs/}\" \"$1\" \"$f\"; done; }; " +
                         "w(){ local d=\"$1\" n; [ -r \"$d\" ] && [ -x \"$d\" ] || { printf 'unreadable\\t%s\\n' \"$d\"; return 0; }; for n in \"$d\"/* \"$d\"/.[!.]* \"$d\"/..?*; do [ -e \"$n\" ] || [ -L \"$n\" ] || continue; " +
                         "if [ -L \"$n\" ]; then case \"$n\" in *.desktop) s \"$n\" || printf 'unreadable\\t%s\\n' \"$n\";; *) k \"$n\";; esac; elif [ -d \"$n\" ]; then w \"$n\"; " +
                         "elif [ -f \"$n\" ]; then case \"$n\" in *.desktop) s \"$n\" || printf 'unreadable\\t%s\\n' \"$n\";; esac; fi; done; }; " +
                         "for R in " + string.Join(" ", MenuRoots.Select(Q)) + "; do if [ -L \"$R\" ]; then printf 'root\\t%s\\tlink\\n' \"$R\"; elif [ -d \"$R\" ]; then printf 'root\\t%s\\tlisted\\n' \"$R\"; w \"$R\"; printf 'end\\t%s\\n' \"$R\"; " +
                         "elif [ -e \"$R\" ]; then printf 'root\\t%s\\tother\\n' \"$R\"; else printf 'root\\t%s\\tabsent\\n' \"$R\"; fi; done; echo done", null, 4 << 20, 600000);
            var roots = new Dictionary<string, object>(); var refs = new List<object>(); var unreadable = new List<object>(); var linked = new List<object>(); bool complete = r.Code == 0 && !r.Overflow, done = false;
            var ended = new HashSet<string>();
            foreach (var l in r.Text.Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0))
            {
                var f = l.Split('\t');
                if (l == "done" && !done) { done = true; continue; }
                if (done) { complete = false; continue; }
                if (f[0] == "root" && f.Length == 3 && MenuRoots.Contains(f[1]) && !roots.ContainsKey(f[1])) { roots[f[1]] = f[2]; if (f[2] == "link" || f[2] == "other") complete = false; }
                else if (f[0] == "end" && f.Length == 2 && MenuRoots.Contains(f[1])) ended.Add(f[1]);
                else if (f[0] == "ref" && f.Length == 4 && list.Contains(f[1]) && Hex64(f[2])) refs.Add(new Dictionary<string, object> { ["name"] = f[1], ["sha256"] = f[2], ["path"] = f[3] });
                else if (f[0] == "unreadable" && f.Length == 2) { unreadable.Add(f[1]); complete = false; }
                else if (f[0] == "linked" && f.Length == 2) { linked.Add(f[1]); complete = false; }   // a folder link whose entries this walk does not read
                else complete = false;   // an answer that cannot be told apart (a name with a tab or a line break)
            }
            if (!done || MenuRoots.Any(x => !roots.ContainsKey(x)) || roots.Any(kv => (string)kv.Value == "listed" && !ended.Contains(kv.Key))) complete = false;
            return new Dictionary<string, object> { ["roots"] = roots, ["refs"] = refs, ["unreadable"] = unreadable, ["linked"] = linked, ["complete"] = complete };
        }

        /// <summary>the most entries menu-list reports (more are counted, not listed, and the answer is not complete)</summary>
        public const int MenuListMax = 4000;

        /// <summary>Read only: every menu entry the console's menus can list (View Connected Console): the .desktop files under MenuRoots'
        /// games folders and hakchi's overlay of the system's games folder, walked as menu-refs walks them (links never walked, an entry that is
        /// a link read through it), and the console's own games in its system image (/var/squashfs/usr/share/games, only while it is mounted
        /// read-only); for each its path, its Code, Name and Exec lines (the first of each). Also the folders of the menu's profile that hold
        /// something (its saves), by name only. Nothing is written; complete is false when anything was not read or not told apart.</summary>
        public Dictionary<string, object> MenuList()
        {
            var r = Exec("SQ=''; while read -r a m y o x; do [ \"$m\" = '/var/squashfs' ] && case \",$o,\" in *,ro,*) SQ='/var/squashfs';; esac; done < '/proc/mounts'; " +
                         "RC=''; for R in " + string.Join(" ", MenuRoots.Select(Q)) + "; do if [ -d \"$R\" ] && [ ! -L \"$R\" ]; then c=$(realpath \"$R\" 2>/dev/null) && RC=\"$RC $c\"; fi; done; " +
                         "k(){ local n=\"$1\" t c; case \"$n\" in \"$R/games\"|\"$R/games/\"*|\"$R/rootfs\"|\"$R/rootfs/usr\"|\"$R/rootfs/usr/share\"|\"$R/rootfs/usr/share/games\"|\"$R/rootfs/usr/share/games/\"*) ;; *) return 0;; esac; " +
                         "if [ -d \"$n\" ]; then t=$(realpath \"$n\" 2>/dev/null) || { printf 'linked\\t%s\\n' \"$n\"; return 0; }; " +
                         "for c in $RC $SQ; do case \"$t/\" in \"$c\"/*) return 0;; esac; done; printf 'linked\\t%s\\n' \"$n\"; elif [ ! -e \"$n\" ]; then printf 'linked\\t%s\\n' \"$n\"; fi; return 0; }; " +
                         "e(){ local f=\"$1\" l n='' c='' x=''; { while IFS= read -r l || [ -n \"$l\" ]; do case \"$l\" in Name=*) [ -n \"$n\" ] || n=\"${l#Name=}\";; Code=*) [ -n \"$c\" ] || c=\"${l#Code=}\";; " +
                         "Exec=*) [ -n \"$x\" ] || x=\"${l#Exec=}\";; esac; done; } < \"$f\" || return 1; printf 'entry\\t%s\\t%s\\t%s\\t%s\\n' \"$f\" \"$c\" \"$n\" \"$x\"; }; " +
                         "w(){ local d=\"$1\" n; [ -r \"$d\" ] && [ -x \"$d\" ] || { printf 'unreadable\\t%s\\n' \"$d\"; return 0; }; for n in \"$d\"/* \"$d\"/.[!.]* \"$d\"/..?*; do [ -e \"$n\" ] || [ -L \"$n\" ] || continue; " +
                         "if [ -L \"$n\" ]; then case \"$n\" in *.desktop) e \"$n\" || printf 'unreadable\\t%s\\n' \"$n\";; *) k \"$n\";; esac; elif [ -d \"$n\" ]; then w \"$n\"; " +
                         "elif [ -f \"$n\" ]; then case \"$n\" in *.desktop) e \"$n\" || printf 'unreadable\\t%s\\n' \"$n\";; esac; fi; done; }; " +
                         "for R in " + string.Join(" ", MenuRoots.Select(Q)) + "; do if [ -L \"$R\" ]; then printf 'root\\t%s\\tlink\\n' \"$R\"; elif [ -d \"$R\" ]; then printf 'root\\t%s\\tlisted\\n' \"$R\"; " +
                         "for g in \"$R/games\" \"$R/rootfs/usr/share/games\"; do if [ -L \"$g\" ]; then k \"$g\"; elif [ -d \"$g\" ]; then w \"$g\"; fi; done; printf 'end\\t%s\\n' \"$R\"; " +
                         "elif [ -e \"$R\" ]; then printf 'root\\t%s\\tother\\n' \"$R\"; else printf 'root\\t%s\\tabsent\\n' \"$R\"; fi; done; " +
                         "R=''; if [ -n \"$SQ\" ] && [ -d \"$SQ/usr/share/games\" ]; then printf 'root\\tsystem\\tlisted\\n'; w \"$SQ/usr/share/games\"; printf 'end\\tsystem\\n'; else printf 'root\\tsystem\\tabsent\\n'; fi; " +
                         "P='/var/lib/clover/profiles/0'; if [ -d \"$P\" ] && [ ! -L \"$P\" ]; then for d in \"$P\"/*; do [ -d \"$d\" ] && [ ! -L \"$d\" ] || continue; set -- \"$d\"/*; " +
                         "[ -e \"$1\" ] && printf 'save\\t%s\\n' \"${d##*/}\"; done; fi; echo done", null, 4 << 20, 600000);
            var roots = new Dictionary<string, object>(); var entries = new List<object>(); var saves = new List<object>(); var unreadable = new List<object>(); var linked = new List<object>();
            bool complete = r.Code == 0 && !r.Overflow, done = false; var ended = new HashSet<string>(); int more = 0;
            var rootNames = MenuRoots.Concat(new[] { "system" }).ToArray();
            string Cut(string s, int n) => s.Length > n ? s.Substring(0, n) : s;
            foreach (var l in r.Text.Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.Length > 0))
            {
                var f = l.Split('\t');
                if (l == "done" && !done) { done = true; continue; }
                if (done) { complete = false; continue; }
                if (f[0] == "root" && f.Length == 3 && rootNames.Contains(f[1]) && !roots.ContainsKey(f[1])) { roots[f[1]] = f[2]; if (f[2] == "link" || f[2] == "other") complete = false; }
                else if (f[0] == "end" && f.Length == 2 && rootNames.Contains(f[1])) ended.Add(f[1]);
                else if (f[0] == "entry" && f.Length == 5 && f[1].StartsWith("/") && f[1].EndsWith(".desktop"))
                {
                    if (entries.Count >= MenuListMax) { more++; complete = false; continue; }
                    entries.Add(new Dictionary<string, object> { ["path"] = Cut(f[1], 512), ["code"] = Cut(f[2], 64), ["name"] = Cut(f[3], 200), ["exec"] = Cut(f[4], 400) });
                }
                else if (f[0] == "save" && f.Length == 2 && f[1].Length > 0 && f[1].Length <= 64) saves.Add(f[1]);
                else if (f[0] == "unreadable" && f.Length == 2) { unreadable.Add(f[1]); complete = false; }
                else if (f[0] == "linked" && f.Length == 2) { linked.Add(f[1]); complete = false; }
                else complete = false;   // an answer that cannot be told apart (a name with a tab, say)
            }
            if (!done || rootNames.Any(x => !roots.ContainsKey(x)) || roots.Any(kv => (string)kv.Value == "listed" && !ended.Contains(kv.Key))) complete = false;
            return new Dictionary<string, object> { ["roots"] = roots, ["entries"] = entries, ["more"] = (long)more, ["saves"] = saves, ["unreadable"] = unreadable, ["linked"] = linked, ["complete"] = complete };
        }

        public Dictionary<string, object> Read(string path, long maxBytes)
        {
            path = ConsolePath.Read(path);
            if (maxBytes < 0 || maxBytes > 1000000) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.max_bytes_0_to_1_000"));
            var r = Exec("p=" + Q(path) + "; if [ -f \"$p\" ] && [ ! -L \"$p\" ]; then n=$(wc -c < \"$p\"); if [ \"$n\" -gt " + maxBytes + " ]; then echo \"$n\" >&2; exit 4; fi; cat \"$p\"; else exit 3; fi", null, (int)maxBytes + 1);
            if (r.Code == 3) throw new OpException("not-a-file", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_not_a_regular_file", "path", path));
            if (r.Code == 4 || r.Overflow) throw new OpException("too-large", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_larger_than_bytes", "path", path, "max_bytes", maxBytes.ToString()));
            if (r.Code != 0) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.reading_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            return new Dictionary<string, object> { ["b64"] = Convert.ToBase64String(r.Out), ["size"] = (long)r.Out.Length };
        }

        // chunked reads (a file of any size, a bounded piece at a time): the size as wc counts it in the same command, then BusyBox dd's
        // whole 4 KB blocks from the offset. A file that changes between two pieces is the caller's to detect (size, then SHA-256)
        public const int ChunkUnit = 4096, ChunkMax = 262144;
        public Dictionary<string, object> ReadChunk(string path, long offset, long length)
        {
            path = ConsolePath.Read(path);
            if (offset < 0 || offset % ChunkUnit != 0 || offset > 64L * 1000 * 1000 * 1000) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.offset_0_or_more_a_multiple"));
            if (length < ChunkUnit || length > ChunkMax || length % ChunkUnit != 0) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.length_4_096_to_262_144"));
            var r = Exec("p=" + Q(path) + "; if [ -f \"$p\" ] && [ ! -L \"$p\" ]; then wc -c < \"$p\" && dd if=\"$p\" bs=" + ChunkUnit + " skip=" + offset / ChunkUnit + " count=" + length / ChunkUnit + " 2>/dev/null; else exit 3; fi", null, (int)length + 64);
            if (r.Code == 3) throw new OpException("not-a-file", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_not_a_regular_file", "path", path));
            if (r.Code != 0) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.reading_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            int nl = Array.IndexOf(r.Out, (byte)'\n');
            if (nl < 0 || nl > 40 || !long.TryParse(Encoding.ASCII.GetString(r.Out, 0, nl).Trim(), out var size) || size < 0) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.file_s_size_could_not_be"));
            var data = new byte[r.Out.Length - nl - 1]; Buffer.BlockCopy(r.Out, nl + 1, data, 0, data.Length);
            if (r.Overflow || data.Length > length) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.more_bytes_than_asked_for_came"));
            return new Dictionary<string, object> { ["b64"] = Convert.ToBase64String(data), ["size"] = (long)data.Length, ["file_size"] = size, ["offset"] = offset, ["eof"] = offset + data.Length >= size };
        }

        // the console's own sync: written data reaches storage before the next step relies on it. drop_caches=1 then drops the clean page
        // cache (the only /proc write; fixed text) so that a following sha256 reads from storage rather than from memory. Neither is a
        // power-loss proof: it is the strongest ordering the console's tools offer
        public Dictionary<string, object> Sync(bool dropCaches)
        {
            var r = Exec("sync || exit 5" + (dropCaches ? "; echo 1 > /proc/sys/vm/drop_caches || exit 6" : ""), null, 4096, ModuleTimeoutMs);
            if (r.Code == 5) throw new OpException("sync-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.sync_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            if (r.Code != 0 && r.Code != 6) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.sync_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            var d = new Dictionary<string, object> { ["synced"] = true, ["dropped"] = dropCaches && r.Code == 0 };
            if (r.Code == 6) d["drop_error"] = r.Err.Length > 0 ? Bound(r.Err, 200) : global::CcsBackup.L10n.Msg.T("workbench.console_ops.page_cache_was_not_dropped");
            return d;
        }

        // ---------------------------------------------------------------- writing
        byte[] Source(Dictionary<string, object> a, out string what)
        {
            if (a.TryGetValue("b64", out var b) && b is string s)
            {
                if (a.ContainsKey("source")) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.give_source_or_b64_not_both"));
                try { what = "data"; return Convert.FromBase64String(s); } catch (FormatException) { throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.b64_is_not_base64")); }
            }
            if (a.TryGetValue("source", out var src) && src is string rel)
            {
                if (packageRoot == null) throw new OpException("no-package", global::CcsBackup.L10n.Msg.T("workbench.console_ops.no_package_folder_was_given_to"));
                if (rel.Length == 0 || rel.Length > 400 || rel.StartsWith("/") || rel.Contains("\\") || rel.Contains(":") || rel.Split('/').Any(c => c.Length == 0 || c == "." || c == ".."))
                    throw new OpException("path-refused", global::CcsBackup.L10n.Msg.T("workbench.console_ops.source_must_be_a_plain_relative"));
                var root = Path.GetFullPath(packageRoot).TrimEnd('\\') + "\\";
                var full = Path.GetFullPath(Path.Combine(root, rel.Replace('/', '\\')));
                if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new OpException("path-refused", global::CcsBackup.L10n.Msg.T("workbench.console_ops.source_is_outside_the_package"));
                if (!File.Exists(full)) throw new OpException("not-found", global::CcsBackup.L10n.Msg.T("workbench.console_ops.package_has_no", "rel", rel));
                if (new FileInfo(full).Length > 64L * 1000 * 1000) throw new OpException("too-large", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_larger_than_64_mb", "rel", rel));
                what = rel; return File.ReadAllBytes(full);
            }
            throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.source_or_b64_is_required"));
        }

        static string Mode(object o)
        {
            var m = o as string;
            if (m != "0644" && m != "0755") throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.mode_0644_or_0755"));
            return m.Substring(1);
        }

        public Dictionary<string, object> Put(Dictionary<string, object> a)
        {
            var path = ConsolePath.Write(a.TryGetValue("path", out var p) ? p : null);
            var mode = Mode(a.TryGetValue("mode", out var m) ? m : null);
            var want = a.TryGetValue("sha256", out var h) ? h as string : null;
            if (!Hex64(want)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.sha256_64_lowercase_hex_digits"));
            var data = Source(a, out var what);
            if (Sha(data) != want) throw new OpException("source-mismatch", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_not_the_expected_bytes_its", "what", what));
            var guard = Chain(path) + "p=" + Q(path) + "; if [ -e \"$p\" ] || [ -L \"$p\" ]; then echo exists >&2; exit 3; fi; ";
            var pre = Exec(guard + "exit 0", null, 4096);
            if (pre.Code == 3) throw new OpException("exists", global::CcsBackup.L10n.Msg.T("workbench.console_ops.already_exists_nothing_was_written", "path", path));
            if (pre.Code == 4) throw new OpException("parent-not-folder", global::CcsBackup.L10n.Msg.T("workbench.console_ops.folder_on_the_way_to_is", "path", path));
            if (pre.Code != 0) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.check_before_writing_failed", "err", ((pre).Err.Length > 0 ? "yes" : "no"), "error", ((pre).Err.Length > 0) ? (object)((pre).Err) : null));
            CheckCancel();
            var input = new SourceStream(data, cancelled, progress);
            var r = Exec("set -C; " + guard + "cat > \"$p\" || exit 5; chmod " + mode + " \"$p\" || exit 6; sha256sum \"$p\"", input, 65536, CommandTimeoutMs);
            if (r.Code == 3) throw new OpException("exists", global::CcsBackup.L10n.Msg.T("workbench.console_ops.appeared_before_it_was_written_nothing", "path", path));
            if (r.Code == 4) throw new OpException("parent-not-folder", global::CcsBackup.L10n.Msg.T("workbench.console_ops.folder_on_the_way_to_is", "path", path));
            if (r.Code == 5 || r.Code == 6) throw new OpException("write-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.writing_failed_a_partial_file_may", "err", ((r).Err.Length > 0 ? "yes" : "no"), "path", path, "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            if (r.Code != 0) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.writing_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "path", path, "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            var got = r.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (input.Stopped) throw new OpException("cancelled", global::CcsBackup.L10n.Msg.T("workbench.console_ops.cancelled_after_of_bytes_the_partial", "sent", input.Sent.ToString(), "data_count", data.Length.ToString(), "path", path));
            return new Dictionary<string, object> { ["sha256"] = got, ["bytes"] = (long)data.Length, ["match"] = got == want };
        }

        public Dictionary<string, object> Mkdir(string path)
        {
            path = ConsolePath.Write(path);
            var r = Exec(Chain(path) + "p=" + Q(path) + "; if [ -e \"$p\" ] || [ -L \"$p\" ]; then echo exists >&2; exit 3; fi; mkdir \"$p\"", null, 4096);
            if (r.Code == 3) throw new OpException("exists", path + " already exists");
            if (r.Code == 4) throw new OpException("parent-not-folder", global::CcsBackup.L10n.Msg.T("workbench.console_ops.folder_on_the_way_to_is", "path", path));
            if (r.Code != 0) throw new OpException("write-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.mkdir_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            return new Dictionary<string, object>();
        }

        public Dictionary<string, object> Rmdir(string path)
        {
            path = ConsolePath.Write(path);
            var r = Exec(Chain(path) + "p=" + Q(path) + "; if [ -d \"$p\" ] && [ ! -L \"$p\" ]; then rmdir \"$p\" || exit 5; else echo not-a-folder >&2; exit 3; fi", null, 4096);
            if (r.Code == 3) throw new OpException("not-a-folder", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_not_a_real_folder", "path", path));
            if (r.Code == 4) throw new OpException("parent-not-folder", global::CcsBackup.L10n.Msg.T("workbench.console_ops.folder_on_the_way_to_is", "path", path));
            if (r.Code == 5) throw new OpException("not-empty", global::CcsBackup.L10n.Msg.T("workbench.console_ops.was_not_removed_not_empty", "err", ((r).Err.Length > 0 ? "yes" : "no"), "path", path, "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            if (r.Code != 0) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.rmdir_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            return new Dictionary<string, object>();
        }

        public Dictionary<string, object> Rename(string from, string to)
        {
            from = ConsolePath.Write(from); to = ConsolePath.Write(to);
            if (ConsolePath.RootOf(from) != ConsolePath.RootOf(to)) throw new OpException("path-refused", global::CcsBackup.L10n.Msg.T("workbench.console_ops.rename_stays_inside_one_place"));
            var r = Exec(Chain(from) + Chain(to) + "a=" + Q(from) + "; b=" + Q(to) + "; if [ -L \"$a\" ] || { [ ! -f \"$a\" ] && [ ! -d \"$a\" ]; }; then echo source >&2; exit 3; fi; if [ -e \"$b\" ] || [ -L \"$b\" ]; then echo exists >&2; exit 5; fi; mv \"$a\" \"$b\" || exit 6", null, 4096);
            if (r.Code == 3) throw new OpException("not-found", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_not_a_regular_file_or", "from", from));
            if (r.Code == 4) throw new OpException("parent-not-folder", global::CcsBackup.L10n.Msg.T("workbench.console_ops.folder_on_the_way_is_missing"));
            if (r.Code == 5) throw new OpException("exists", global::CcsBackup.L10n.Msg.T("workbench.console_ops.already_exists_nothing_was_renamed", "value", to));
            if (r.Code != 0) throw new OpException("write-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.rename_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            return new Dictionary<string, object>();
        }

        public Dictionary<string, object> Remove(string path, string sha)
        {
            path = ConsolePath.Write(path);
            if (!Hex64(sha)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.sha256_64_lowercase_hex_digits"));
            var r = Exec(Chain(path) + "p=" + Q(path) + "; if [ -L \"$p\" ]; then echo link; elif [ -f \"$p\" ]; then set -- $(sha256sum \"$p\"); if [ \"$1\" = '" + sha + "' ]; then rm -f \"$p\" && echo removed; else echo hash-differs; fi; elif [ -e \"$p\" ]; then echo not-a-file; else echo absent; fi", null, 4096);
            if (r.Code == 4) throw new OpException("parent-not-folder", global::CcsBackup.L10n.Msg.T("workbench.console_ops.folder_on_the_way_to_is", "path", path));
            var reason = r.Text.Trim();
            if (r.Code != 0 || !new[] { "removed", "hash-differs", "not-a-file", "link", "absent" }.Contains(reason)) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.remove_failed", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            return new Dictionary<string, object> { ["removed"] = reason == "removed", ["reason"] = reason };
        }

        public static readonly Regex PointerValue = new Regex("^[0-9a-f]{16}\\.[0-9a-f]{8}$");
        // expect (optional): "absent" (nothing may be at the path) or the SHA-256 the current pointer file must have, checked in the same
        // command before the replacement; otherwise pointer-changed and nothing is changed
        public Dictionary<string, object> Pointer(string path, string value, string expect = null)
        {
            path = ConsolePath.Write(path);
            if (value == null || !PointerValue.IsMatch(value)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.value_16_hex_8_hex", "open_angle", "<", "close_angle", ">"));
            if (expect != null && expect != "absent" && !Hex64(expect)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.expect_absent_or_64_lowercase_hex"));
            var tmp = path + "." + Rand8() + ".new";
            var check = expect == null ? "" : expect == "absent" ? "if [ -e \"$p\" ] || [ -L \"$p\" ]; then echo pointer-changed >&2; exit 8; fi; "
                : "if [ -L \"$p\" ] || [ ! -f \"$p\" ]; then echo pointer-changed >&2; exit 8; fi; set -- $(sha256sum \"$p\"); if [ \"$1\" != '" + expect + "' ]; then echo pointer-changed >&2; exit 8; fi; ";
            var r = Exec("set -C; " + Chain(path) + "p=" + Q(path) + "; t=" + Q(tmp) + "; " + check + "if [ -L \"$p\" ] || { [ -e \"$p\" ] && [ ! -f \"$p\" ]; }; then echo not-a-pointer >&2; exit 3; fi; if [ -e \"$t\" ] || [ -L \"$t\" ]; then exit 5; fi; printf '%s\\n' '" + value + "' > \"$t\" || exit 6; mv -f \"$t\" \"$p\" || { rm -f \"$t\"; exit 7; }; cat \"$p\"", null, 4096);
            if (r.Code == 8) throw new OpException("pointer-changed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_not_what_this_operation_expected", "expect", (expect == "absent" ? "yes" : "no"), "path", path));
            if (r.Code == 3) throw new OpException("not-a-pointer", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_a_link_a_folder_or", "path", path));
            if (r.Code == 4) throw new OpException("parent-not-folder", global::CcsBackup.L10n.Msg.T("workbench.console_ops.folder_on_the_way_to_is", "path", path));
            if (r.Code != 0) throw new OpException("write-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.pointer_was_not_written", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            return new Dictionary<string, object> { ["value"] = r.Text.Trim() };
        }

        // ---------------------------------------------------------------- hakchi's own package handling (b0030_package)
        // The add-ons (tools/console-nucleus): CCS Mod ("ccs-mod"), CCS Nucleus ("ccs-nucleus") and its chooser ("ccs-nucleus-chooser", after
        // CCS Nucleus), only the exact builds pinned in ConsolePath.MethodPackages, installed with hakchi's own pack_install (the package's
        // install script checks that every file it would copy is free or its own, hakchi copies them, the script records them and adds the
        // menu entry) and removed with hakchi's pack_uninstall (the package's own removal: only its unchanged files). The earlier start-up
        // module "ccs-home" (one overlay S81clover-mcp, which hakchi's script/removed deletes at every start) is only read and removed.
        bool Method(string name) => name != null && MethodPins.ContainsKey(name);

        public Dictionary<string, object> ModuleInstall(Dictionary<string, object> a)
        {
            var name = a.TryGetValue("name", out var n) ? n as string : null;
            if (!Method(name)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.name_ccs_mod_ccs_nucleus_or"));
            if (!(a.TryGetValue("hmod", out var hv) && hv is Dictionary<string, object> h)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.hmod_an_object"));
            var want = h.TryGetValue("sha256", out var hs) ? hs as string : null;
            if (want != MethodPins[name]) throw new OpException("not-pinned", global::CcsBackup.L10n.Msg.T("workbench.console_ops.only_the_pinned_build_of_the", "name", name));
            var hmod = Source(h, out var what);
            if (Sha(hmod) != want) throw new OpException("source-mismatch", global::CcsBackup.L10n.Msg.T("workbench.console_ops.is_not_the_pinned_package", "what", what));
            var dir = "/tmp/ccs/hmod-" + Rand8(); var file = dir + "/" + name + ".hmod";
            CheckCancel();
            var t = Exec("set -C; r='/tmp/ccs'; d=" + Q(dir) + "; if [ -L \"$r\" ]; then exit 4; fi; if [ ! -d \"$r\" ]; then mkdir \"$r\" || exit 4; fi; if [ -e \"$d\" ] || [ -L \"$d\" ]; then exit 3; fi; mkdir \"$d\" && cat > \"$d/" + name + ".hmod\" && sha256sum \"$d/" + name + ".hmod\"", new MemoryStream(hmod), 65536);
            if (t.Code != 0) throw new OpException("write-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.package_could_not_be_sent_to", "err", ((t).Err.Length > 0 ? "yes" : "no"), "error", ((t).Err.Length > 0) ? (object)((t).Err) : null));
            if (t.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() != want) throw new OpException("readback-mismatch", global::CcsBackup.L10n.Msg.T("workbench.console_ops.package_arrived_damaged_it_was_not"));
            CheckCancel();
            var r = Exec("hakchi pack_install " + Q(file) + "; r=$?; rm -rf " + Q(dir) + "; exit $r", null, 1 << 20, ModuleTimeoutMs);
            var output = Bound(r.Text + (r.Err.Length > 0 ? "\n" + r.Err : ""), 4096);
            if (r.Code != 0) throw new OpException("module-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.hakchi_pack_install_answered", "code", r.Code.ToString(), "output", output));
            // the package's own install script ends with one line "result postinstall ok ..." (the chooser's: "result chooser-postinstall
            // ok ..."), or refuses (then hakchi keeps no uninstall list)
            var (postP, preP) = name == "ccs-nucleus-chooser" ? (global::CcsBackup.L10n.Msg.T("workbench.console_ops.result_chooser_postinstall") + " ", global::CcsBackup.L10n.Msg.T("workbench.console_ops.result_chooser_preinstall") + " ") : (global::CcsBackup.L10n.Msg.T("workbench.console_ops.result_postinstall") + " ", global::CcsBackup.L10n.Msg.T("workbench.console_ops.result_preinstall") + " ");
            var post = r.Text.Replace("\r", "").Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith(postP, StringComparison.Ordinal) || l.StartsWith(preP, StringComparison.Ordinal) || l.StartsWith("result install ", StringComparison.Ordinal));
            var list = UninstallList(name);
            if (post == null || !post.StartsWith(postP + "ok", StringComparison.Ordinal) || !list.Item1) throw new OpException("module-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.was_not_installed", "name", name, "post", post ?? output));
            return new Dictionary<string, object> { ["output"] = output, ["postinstall"] = post, ["uninstall_list"] = list.Item2, ["hmod_sha256"] = want };
        }

        public Dictionary<string, object> ModuleUninstall(string name)
        {
            if (name != ConsolePath.ModuleName && !Method(name)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.name_ccs_mod_ccs_nucleus_ccs"));
            var r = Exec("hakchi pack_uninstall " + Q(name), null, 1 << 20, ModuleTimeoutMs);
            var output = Bound(r.Text + (r.Err.Length > 0 ? "\n" + r.Err : ""), 4096);
            if (r.Code != 0) throw new OpException("module-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.hakchi_pack_uninstall_answered", "code", r.Code.ToString(), "output", output));
            if (UninstallList(name).Item1) throw new OpException("module-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.hakchi_still_lists_after_its_pack", "name", name, "output", output));
            return new Dictionary<string, object> { ["output"] = output };
        }

        /// <summary>What opens at power-on, by CCS Nucleus's own command on the console ("ccs-nucleus start DEFAULT CHOOSER HOME": DEFAULT
        /// native or ccs-home, CHOOSER always or never, HOME on or off), which changes its registry in place (the owner's own system images
        /// stay listed). Only while hakchi lists CCS Nucleus; the program run is the one hakchi's overlay holds (the installer checks it is the
        /// pinned package's, unchanged, before it asks). Its one result line; anything but its success is an error</summary>
        public Dictionary<string, object> NucleusStart(string def, string chooser, string home, string selection = "default", string timeout = "10")
        {
            // default: native, ccs-home, or another option CCS Nucleus's registry lists (the owner's own default kept; its own command checks it)
            if (def == null || !Regex.IsMatch(def, "^[a-z0-9][a-z0-9-]{0,30}$") || chooser != "always" && chooser != "never" || home != "on" && home != "off" || selection != "default" && selection != "last"
                || timeout == null || !Regex.IsMatch(timeout, "^([0-9]|[1-9][0-9])$")) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.default_native_ccs_home_or_another"));
            if (!UninstallList("ccs-nucleus").Item1) throw new OpException("not-installed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.ccs_nucleus_is_not_installed_hakchi"));
            CheckCancel();
            // CCS_ROOT is empty on a console (the program's own place, less its path): the same text runs in the tests' stand-in folder
            var r = Exec("p='/var/lib/hakchi/rootfs/bin/ccs-nucleus'; if [ -L \"$p\" ] || [ ! -f \"$p\" ]; then exit 4; fi; CCS_ROOT=\"${p%/var/lib/hakchi/rootfs/bin/ccs-nucleus}\" sh \"$p\" start " + def + " " + chooser + " " + home + " " + selection + " " + timeout, null, 65536, ModuleTimeoutMs);
            if (r.Code == 4) throw new OpException("not-a-file", global::CcsBackup.L10n.Msg.T("workbench.console_ops.ccs_nucleus_s_program_is_not"));
            var output = Bound(r.Text + (r.Err.Length > 0 ? "\n" + r.Err : ""), 4096);
            var line = r.Text.Replace("\r", "").Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("result start ", StringComparison.Ordinal));
            if (line == null || !line.StartsWith("result start ok ", StringComparison.Ordinal)) throw new OpException("module-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.ccs_nucleus_s_own_command_answered", "line", line ?? output));
            return new Dictionary<string, object> { ["result"] = line, ["output"] = output };
        }

        /// <summary>The console program for Hakchi games (ConsolePath.CollectionsProgram): "where", "check STAGE", "apply STAGE", "remove",
        /// "status", "retire STAGE" or "unretire STAGE", STAGE a folder under /var/lib/ccs/integration/stage that the PC wrote. The program and
        /// its library run only when both are exactly the pinned files (checked in the same shell command that runs them); the program writes
        /// only the menu entries and folders its own journal records and the index (its header), and moves aside only the obsolete folder
        /// entries a review named (retire; unretire puts them back). Its whole output; its last "result" line decides success (the caller
        /// reads it)</summary>
        public Dictionary<string, object> Collections(string command, string stage)
        {
            if (command != "where" && command != "check" && command != "apply" && command != "remove" && command != "status" && command != "retire" && command != "unretire") throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.command_where_check_apply_remove_or"));
            var staged = command == "check" || command == "apply" || command == "retire" || command == "unretire";
            if (staged != (stage != null) || staged && !Regex.IsMatch(stage, "^/var/lib/ccs/integration/stage/[0-9a-f]{8}$")) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.stage_a_folder_under_var_lib"));
            var d = ConsolePath.CollectionsDir; var p = d + "/ccs-collections"; var l = d + "/lib.sh";
            CheckCancel();
            // CCS_ROOT is empty on a console (the program's own place, less its path): the same text runs in the tests' stand-in folder
            var r = Exec("p=" + Q(p) + "; l=" + Q(l) + "; for f in \"$p\" \"$l\"; do if [ -L \"$f\" ] || [ ! -f \"$f\" ]; then exit 4; fi; done; set -- $(sha256sum \"$p\"); [ \"$1\" = '" + ConsolePath.CollectionsProgram["ccs-collections"]
                + "' ] || exit 5; set -- $(sha256sum \"$l\"); [ \"$1\" = '" + ConsolePath.CollectionsProgram["lib.sh"] + "' ] || exit 5; CCS_ROOT=\"${p%" + p + "}\" sh \"$p\" " + command + (staged ? " " + Q(stage) : ""),
                null, 1 << 20, CollectionsTimeoutMs);
            if (r.Code == 4 || r.Code == 5) throw new OpException("not-installed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.console_program_for_hakchi_games_is", "value", d));
            var output = Bound(r.Text + (r.Err.Length > 0 ? "\n" + r.Err : ""), 900000);
            var line = r.Text.Replace("\r", "").Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.StartsWith("result " + command + " ", StringComparison.Ordinal));
            if (line == null) throw new OpException("module-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.console_program_did_not_answer", "bound", Bound(output, 4096)));
            return new Dictionary<string, object> { ["output"] = output, ["result"] = line };
        }

        // ---------------------------------------------------------------- the console's menu and its Auto-Shutdown setting
        // The console's menu manager (clover-mcp) keeps Auto-Shutdown's idle timer and switches the console off when it runs out; the menu
        // (ReedPlayer-Clover; /proc keeps the first 15 characters of a program's name) writes the setting back whenever its Settings screen
        // opens. Before a change that an interruption could harm, both are paused with hakchi's own uistop (the quiet state hakchi's own
        // menu switch, chmenu, uses) and checked gone; afterwards hakchi's own restart request (/var/startmcp.flag, which its remote-exec
        // turns into uistart) starts the menu again. The setting is written only while neither runs. Stock BusyBox applets and hakchi only.
        // m: menu managers, u: menus, x: Nintendo emulators (a game or the automatic demo, DemoCheck.Emulator)
        const string ScanMenu = "m=0; u=0; x=0; for c in '/proc'/[0-9]*/comm; do n=''; { read -r n < \"$c\"; } 2>/dev/null || continue; case \"$n\" in clover-mcp) m=$((m+1));; ReedPlayer-Clov*) u=$((u+1));; kachikachi|clover-kachikac|canoe*|clover-canoe*) x=$((x+1));; esac; done; ";
        public const int MenuWaitTenths = 50, MenuStartTenths = 150, ScreenNamesMax = 6;

        // What is on the TV when the menu is not: hakchi's own definition of the screen's program (its uilist: whoever holds /dev/fb0 open;
        // the menu manager and the menu are left out), whether hakchi's restart request is waiting (/var/startmcp.flag, or its older
        // spelling: remote-exec turns it into uistart and removes it after), and whether hakchi's folder switch (chmenu) is under way.
        // Prints at most ScreenNamesMax lines "screen NAME", each followed by "hold PID START P SHA OCTAL" (the program's process number,
        // its start time in clock ticks since boot, P 1 when the menu manager started it, the SHA-256 of its /proc cmdline and those bytes
        // as od -v -b digits, no line left out; "-" for what could not be read), then "start R K S" (R: a restart request waits; K: a folder switch runs; S:
        // how many programs hold the screen). Read only: DemoCheck tells the console's automatic demo apart from a game from these.
        static readonly string ScanScreen = "r=0; { [ -e " + Q(ConsolePath.MenuRestartFlag) + " ] || [ -e '/var/startmpc.flag' ]; } && r=1; k=0; s=0; " +
            "for d in '/proc'/[0-9]*; do n=''; { read -r n < \"$d/comm\"; } 2>/dev/null || continue; case \"$n\" in clover-mcp|ReedPlayer-Clov*) continue;; chmenu) k=1; continue;; esac; " +
            "for x in \"$d\"/fd/*; do if [ \"$x\" -ef '/dev/fb0' ]; then if [ $s -lt " + ScreenNamesMax + " ]; then echo \"screen $n\"; " +
            "t=''; { read -r t < \"$d/stat\"; } 2>/dev/null; t=${t##*) }; set -- $t; pp=${2:-0}; st=-; if [ $# -ge 20 ]; then shift 19; st=$1; fi; " +
            "pn=''; { read -r pn < '/proc'/\"$pp\"/comm; } 2>/dev/null; pm=0; [ \"$pn\" = clover-mcp ] && pm=1; h=$(sha256sum < \"$d/cmdline\" 2>/dev/null); h=${h%% *}; " +
            "echo \"hold ${d##*/} $st $pm ${h:--} $(od -v -b \"$d/cmdline\" 2>/dev/null | while read -r o b; do printf '%s' \"$b\"; done | tr -d ' ')\"; fi; " +
            "s=$((s+1)); break; fi; done; done; echo \"start $r $k $s\"; ";

        /// <summary>the kind of program holding the screen, from its /proc name: "game" (Nintendo's emulators and the usual Hakchi ones),
        /// "ccs-home" (CCS HOME's player, opened from its tile), "chooser" (CCS Nucleus's chooser), otherwise "program"</summary>
        public static string ScreenKind(IEnumerable<string> names)
        {
            var l = (names ?? Enumerable.Empty<string>()).ToList();
            bool Any(params string[] starts) => l.Any(n => starts.Any(s => n.StartsWith(s, StringComparison.Ordinal)));
            if (Any("kachikachi", "clover-kachikac", "canoe", "clover-canoe", "retroarch", "m2engage", "nes")) return "game";
            if (Any("ccs-player")) return "ccs-home";
            if (Any("ccs-home")) return "chooser";
            return "program";
        }
        static string ScreenName(string s)
        {
            var t = new string((s ?? "").Where(ch => ch > ' ' && ch < 127).Take(16).ToArray());
            return t.Length == 0 ? "?" : t;
        }

        /// <summary>the answer of a pause that did not pause: why the menu is not on the TV. "not-ready": the menu is still starting or
        /// changing screens (hakchi's restart request waits, its folder switch runs, or the menu manager runs while nothing holds the
        /// screen); "program": a program holds the screen (kind: ScreenKind). Never ended here</summary>
        static Dictionary<string, object> NotShown(Run r)
        {
            var lines = r.Text.Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var names = new List<string>(); var holders = new List<(string name, DemoCheck.Holder h, string id, bool underMenu)>();
            for (int i = 0; i < lines.Count && names.Count < ScreenNamesMax; i++)
            {
                if (!lines[i].StartsWith("screen ", StringComparison.Ordinal)) continue;
                var raw = lines[i].Substring(7); var name = ScreenName(raw); names.Add(name);
                var hold = i + 1 < lines.Count && lines[i + 1].StartsWith("hold ", StringComparison.Ordinal) ? lines[++i].Split(' ') : null;
                holders.Add(Holder(raw, hold));
            }
            var st = lines.LastOrDefault(x => x.StartsWith("start ", StringComparison.Ordinal))?.Split(' ');
            var mc = MenuCounts(lines.LastOrDefault(x => x.StartsWith("menu ", StringComparison.Ordinal)));
            if (st == null || st.Length != 4 || mc == null || !int.TryParse(st[1], out var rq) || !int.TryParse(st[2], out var sw) || !int.TryParse(st[3], out var held) || held < 0)
                throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_state_could_not_be_read"));
            var ready = rq == 0 && sw == 0 && held > 0;
            // what holds the screen: the console's automatic demo alone (its identity for the demo pause), a game someone started, a
            // Nintendo emulator whose launch could not be told ("unclear": never called a game someone started), or another program
            string state = ready ? "program" : "not-ready", kind = null, demo = null;
            var emulators = holders.Where(x => x.h.Mode != "other").ToList();
            if (ready)
            {
                if (held == 1 && holders.Count == 1 && holders[0].h.Mode == "demo" && holders[0].id != null) { state = "demo"; demo = holders[0].id; }
                else if (emulators.Any(x => x.h.Mode == "game")) kind = "game";
                else if (emulators.Count > 0 || held > holders.Count) kind = "unclear";
                else kind = ScreenKind(names);
            }
            return new Dictionary<string, object>
            {
                ["paused"] = false, ["already"] = false, ["state"] = state, ["kind"] = kind, ["demo"] = demo,
                ["screen"] = names, ["screen_count"] = held, ["restart_pending"] = rq > 0, ["menu_switch"] = sw > 0,
                ["manager_count"] = mc["manager_count"], ["menu_count"] = mc["menu_count"],
                // what each emulator on the screen showed (booleans only: never its arguments or a game's file)
                ["screen_modes"] = emulators.Select(x => (object)new Dictionary<string, object>(x.h.ToJson()) { ["started_by_menu"] = x.underMenu }).ToList(),
            };
        }

        // one "hold PID START P SHA OCTAL" line of ScanScreen: the program's mode (DemoCheck) and, when complete, its identity "PID START SHA"
        static (string name, DemoCheck.Holder h, string id, bool underMenu) Holder(string comm, string[] t)
        {
            byte[] bytes = null; string sha = null, id = null; bool under = false;
            if (t != null && (t.Length == 5 || t.Length == 6))
            {
                under = t[3] == "1";
                var oct = t.Length == 6 ? t[5] : "";
                if (Hex64(t[4]) && oct.Length % 3 == 0 && oct.Length <= 3 * 4096 && Regex.IsMatch(oct, "^([0-3][0-7]{2})*\\z"))
                {
                    sha = t[4]; bytes = new byte[oct.Length / 3];
                    for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(oct.Substring(i * 3, 3), 8);
                    var cand = t[1] + " " + t[2] + " " + t[4];
                    if (DemoCheck.Identity.IsMatch(cand)) id = cand;
                }
            }
            return (comm, DemoCheck.Classify(comm, bytes, sha), id, under);
        }

        static Dictionary<string, object> MenuCounts(string line)
        {
            var t = (line ?? "").Split(' ');
            if (t.Length != 3 || t[0] != "menu" || !int.TryParse(t[1], out var m) || !int.TryParse(t[2], out var u) || m < 0 || u < 0) return null;
            return new Dictionary<string, object> { ["manager"] = m > 0, ["menu"] = u > 0, ["manager_count"] = m, ["menu_count"] = u };
        }
        static string LastLine(Run r) => r.Text.Replace("\r", "").Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);

        /// <summary>this program's mark names the operation that paused the menu (studio-ATTEMPT): only that operation, or one that knows it
        /// finished, starts the menu again; a mark without a name is an operation that gave none</summary>
        public static readonly Regex MenuOwner = new Regex("^[a-z0-9][a-z0-9-]{0,39}\\z");
        static string Owner(string owner)
        {
            if (owner != null && !MenuOwner.IsMatch(owner)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_owner_arguments"));
            return owner ?? "";
        }

        /// <summary>one pause request's own token: the mark carries it on its second line once that request's stop has finished</summary>
        public static readonly Regex MenuToken = new Regex("^[0-9a-f]{16}\\z");

        // One request at a time. A request whose answer did not come may still be running on the console (hakchi's uistop ends the menu
        // manager first and kills what is on the TV last; the Auto-Shutdown write moves the menu's save and its check value one after the
        // other), or may not have started yet. So each request that pauses or starts the menu, or writes the console's Auto-Shutdown, first
        // opens ConsolePath.RequestLock as its descriptor 9 and takes the kernel's own exclusive lock on that opening (flock), which it
        // never gives up and never closes. The kernel grants that lock to one opening at a time, in one step, and keeps it for as long as
        // any process still has the opening: the request's shell and everything it starts, also what starts later or outlives the shell.
        // So while anything of an earlier request can still act, this one does nothing (exit 20), and the lock is free at the moment the
        // last such process has ended or was ended. The console's kernel tells, in the same command that would act: never this computer's
        // record of what it sent, a list of processes or a wait. Then the operation's word (ConsolePath.RequestFence, set by RequestBegin
        // under the same lock): a request that names another word belongs to an operation that was given up, and does nothing (exit 21),
        // whenever it starts. What cannot be established is refused (exit 22): no lock program, one that fails where nothing can be in its
        // way (a shared lock on the folder), or a lock that does not keep a second opening out. The console's memory only: a restart
        // clears both, and ends every request.
        public const int RequestBusy = 20, RequestSuperseded = 21, RequestUnknown = 22;
        static string Fence(string fence)
        {
            if (fence == null || !MenuToken.IsMatch(fence)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_owner_arguments"));
            return fence;
        }
        static string Guard(string fence, bool begin)
        {
            return "rl=" + Q(ConsolePath.RequestLock) + "; rf=" + Q(ConsolePath.RequestFence) + "; mkdir -p \"${rl%/*}\" 2>/dev/null; " +
                   "if [ -L \"${rl%/*}\" ] || [ ! -d \"${rl%/*}\" ] || [ -L \"$rl\" ] || [ -L \"$rf\" ] || { [ -e \"$rl\" ] && [ ! -f \"$rl\" ]; } || { [ -e \"$rf\" ] && [ ! -f \"$rf\" ]; }; then exit " + RequestUnknown + "; fi; " +
                   "true >> \"$rl\" 2>/dev/null || exit " + RequestUnknown + "; exec 9>>\"$rl\"; flock -n 9 2>/dev/null; rg=$?; " +
                   "if [ $rg -ne 0 ]; then if [ $rg -eq 1 ] && ( exec 8<\"${rl%/*}\" && flock -s -n 8 ) 2>/dev/null; then exit " + RequestBusy + "; fi; exit " + RequestUnknown + "; fi; " +
                   "if ( exec 8>>\"$rl\" && flock -n 8 ) 2>/dev/null; then exit " + RequestUnknown + "; fi; " +
                   (begin ? "printf '%s\\n' '" + fence + "' > \"$rf.new\" && mv -f \"$rf.new\" \"$rf\" || exit " + RequestUnknown + "; "
                          : "rw=''; { read -r rw < \"$rf\"; } 2>/dev/null; [ \"$rw\" = '" + fence + "' ] || exit " + RequestSuperseded + "; ");
        }
        static void Guarded(Run r)
        {
            if (r.Code == RequestBusy) throw new OpException("request-outstanding", global::CcsBackup.L10n.Msg.T("workbench.console_ops.request_outstanding"));
            if (r.Code == RequestSuperseded) throw new OpException("request-superseded", global::CcsBackup.L10n.Msg.T("workbench.console_ops.request_superseded"));
            if (r.Code == RequestUnknown) throw new OpException("request-guard", global::CcsBackup.L10n.Msg.T("workbench.console_ops.request_guard"));
        }

        /// <summary>an operation begins: only while no earlier request of this program still runs on the console (refused otherwise:
        /// request-outstanding), its word becomes the one every later request must name. Every request of an earlier operation, also one
        /// that has not started yet, does nothing from then on</summary>
        public Dictionary<string, object> RequestBegin(string fence)
        {
            Fence(fence); CheckCancel();
            var r = Exec(Guard(fence, true) + "echo begun", null, 4096);
            Guarded(r);
            if (r.Code != 0 || LastLine(r) != "begun") throw new OpException("request-guard", global::CcsBackup.L10n.Msg.T("workbench.console_ops.request_guard"));
            return new Dictionary<string, object> { ["begun"] = true };
        }

        /// <summary>read only, for the review's storage chart: the storage layout ("layout": the kernel's partition list, the mounted file systems
        /// and their figures) or how much each of a few fixed folders holds ("use": du on one file system each, its first level only). Never a
        /// file's contents; the folders are this program's fixed list (StorageRoot), and a folder that is a link or not a folder is answered "-"</summary>
        public Dictionary<string, object> Storage(string part, IList<object> roots)
        {
            if (part == "layout")
            {
                var r = Exec("echo '#P'; cat /proc/partitions 2>/dev/null; echo '#M'; cat /proc/mounts 2>/dev/null; echo '#D'; df -k 2>/dev/null; echo '#E'", null, 262144);
                var sec = StorageSections(r.Text, "#P", "#M", "#D");
                if (sec == null) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.storage_could_not_be_read"));
                return new Dictionary<string, object> { ["partitions"] = sec["#P"], ["mounts"] = sec["#M"], ["df"] = sec["#D"] };
            }
            if (part != "use" || roots == null || roots.Count == 0 || roots.Count > 8) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.storage_roots_refused"));
            var list = new List<string>();
            foreach (var o in roots) { var x = o as string; if (!StorageRoot.IsMatch(x ?? "")) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.storage_roots_refused")); list.Add(x); }
            var d = new Dictionary<string, object>();
            foreach (var root in list)
            {
                CheckCancel();
                var r = Exec("p=" + Q(root) + "; echo '#U'; if [ -d \"$p\" ] && [ ! -L \"$p\" ]; then " + BoundedDu + "; else echo '-'; fi; echo '#E'", null, 262144, StorageTimeoutMs);
                var sec = StorageSections(r.Text, "#U");
                d[root] = sec == null ? null : sec["#U"];
            }
            return new Dictionary<string, object> { ["du"] = d };
        }
        // the folders whose use is read: this program's, hakchi's and the console's own on the data storage, and hakchi's folder on a USB
        // drive or SD card mounted under /media or /mnt
        static readonly Regex StorageRoot = new Regex(@"^(/var/lib/(clover|hakchi|ccs)|/(media|mnt)(/(?!\.\.?(/|$))[A-Za-z0-9._-]{1,64}){0,2}/hakchi)$", RegexOptions.CultureInvariant);
        /// <summary>one folder's du, short and gentle: at the lowest CPU priority where the console has nice, and ended on the console after
        /// StorageDuSeconds (its answer then has no line for the folder itself: not measured). The timer's own process keeps none of the
        /// command's output open, so the command's end is not held up by it</summary>
        public const int StorageDuSeconds = 8;
        static readonly string BoundedDu = "n=; command -v nice >/dev/null 2>&1 && n='nice -n 19'; $n du -x -k -d 1 \"$p\" 2>/dev/null & d=$!; ( sleep " + StorageDuSeconds + "; kill $d ) </dev/null >/dev/null 2>&1 & w=$!; wait $d; kill $w 2>/dev/null";
        public static int StorageTimeoutMs = 15000;
        // the answer's sections, in order, each a list of its lines (at most 400 lines of at most 400 characters); null when the answer is not whole
        static Dictionary<string, object> StorageSections(string text, params string[] names)
        {
            var lines = (text ?? "").Replace("\r", "").Split('\n');
            var d = new Dictionary<string, object>(); List<object> cur = null; int next = 0; bool end = false;
            foreach (var raw in lines)
            {
                var l = raw.TrimEnd();
                if (next < names.Length && l == names[next]) { cur = new List<object>(); d[names[next]] = cur; next++; continue; }
                if (l == "#E" && next == names.Length) { end = true; break; }
                if (cur == null) return null;
                if (l.Length == 0) continue;
                if (cur.Count < 400) cur.Add(l.Length > 400 ? l.Substring(0, 400) : l);
            }
            return end ? d : null;
        }

        /// <summary>read only: whether the console's menu manager and its menu run now, whether this program's mark is in the console's memory
        /// (paused_here), which operation it names (paused_by: null when it names none, "unknown" when it is not a name this program writes)
        /// and the token of the pause request whose stop finished (paused_token: null when it carries none)</summary>
        public Dictionary<string, object> MenuState()
        {
            var r = Exec(ScanMenu + "p=" + Q(ConsolePath.MenuPausedMark) + "; if [ -f \"$p\" ] && [ ! -L \"$p\" ]; then o=''; s=''; { read -r o; read -r s; } < \"$p\" 2>/dev/null; echo \"held $o\"; echo \"stop $s\"; else echo free; echo stop; fi; echo \"menu $m $u\"", null, 4096);
            var lines = r.Text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var held = lines.Count == 3 && (lines[0] == "held" || lines[0].StartsWith("held ", StringComparison.Ordinal));
            var d = r.Code == 0 && lines.Count == 3 && (held || lines[0] == "free") && (lines[1] == "stop" || lines[1].StartsWith("stop ", StringComparison.Ordinal)) ? MenuCounts(lines[2]) : null;
            if (d == null) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_state_could_not_be_read"));
            d["paused_here"] = held;
            var by = held && lines[0].Length > 5 ? lines[0].Substring(5).Trim() : "";
            d["paused_by"] = !held || by.Length == 0 ? null : MenuOwner.IsMatch(by) ? by : "unknown";
            var tk = held && lines[1].Length > 5 ? lines[1].Substring(5).Trim() : "";
            d["paused_token"] = MenuToken.IsMatch(tk) ? tk : null;
            return d;
        }

        /// <summary>the console's menu paused before a change: nothing when neither runs and no menu start is under way ("already"; a mark
        /// already there stays as it is). When the menu is not on the TV nothing is written or stopped, and the answer says why (paused
        /// false, state "not-ready" or "program": NotShown): the menu manager without its menu is a menu still starting or changing screens
        /// unless a program holds the screen (a game or another program is never ended here); hakchi's waiting restart request or its
        /// folder switch is a menu about to start. Otherwise this program's mark, naming owner, written in the console's memory (paused_here
        /// in MenuState: MenuResume starts only a menu this operation paused, also one that did not stop in time), then hakchi's uistop and
        /// both checked gone; token (this request's own) is then added to the mark, so that a request whose answer did not come is known to
        /// have finished its stop (MenuState paused_token). One request at a time, of the operation that began with fence (Guard): nothing
        /// is done while an earlier request still runs</summary>
        public Dictionary<string, object> MenuPause(string owner, string token, string fence, string demo = null)
        {
            var o = Owner(owner); Fence(fence);
            if (token != null && !MenuToken.IsMatch(token)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_owner_arguments"));
            if (demo != null) return DemoPause(o, token, fence, demo);
            CheckCancel();
            var r = Exec(Guard(fence, false) + ScanMenu + "if [ $u -eq 0 ]; then " + ScanScreen + "echo \"menu $m $u\"; if [ $m -gt 0 ] || [ $r -gt 0 ] || [ $k -gt 0 ]; then exit 3; fi; echo 'paused already'; exit 0; fi; " +
                         "p=" + Q(ConsolePath.MenuPausedMark) + "; mkdir -p \"${p%/*}\" && [ ! -L \"${p%/*}\" ] && [ ! -L \"$p\" ] && printf '%s' '" + o + "' > \"$p\" || exit 6; " +
                         "hakchi uistop >/dev/null 2>&1; i=0; while [ $i -lt " + MenuWaitTenths + " ]; do " + ScanMenu + "if [ $m -eq 0 ] && [ $u -eq 0 ] && [ $x -eq 0 ]; then " + (token != null ? "printf '\\n%s\\n' '" + token + "' >> \"$p\"; " : "") + "echo 'paused now'; exit 0; fi; usleep 100000; i=$((i+1)); done; echo \"menu $m $u\"; exit 5", null, 131072);
            Guarded(r);
            if (r.Code == 3) return NotShown(r);
            if (r.Code == 5) throw new OpException("menu-not-paused", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_did_not_pause"));
            if (r.Code == 6) throw new OpException("write-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_paused_mark_not_written"));
            var l = LastLine(r);
            if (r.Code != 0 || l != "paused already" && l != "paused now") throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_state_could_not_be_read"));
            return new Dictionary<string, object> { ["paused"] = l == "paused now", ["already"] = l == "paused already" };
        }

        /// <summary>the console's automatic demo ended for the pause (MenuPause's demo: the identity "PID START SHA" an earlier pause request of
        /// this operation found, state "demo"). In one command, under the same request guard: the menu not back, no restart request and no
        /// folder switch waiting, and that same process (number, start time, arguments' SHA-256, a Nintendo emulator) alone holding the screen;
        /// it is held (SIGSTOP) and all of it is checked again, so that nothing it does in between, and no other program, can be taken for it.
        /// Then this program's mark, hakchi's own uistop (the menu manager stopped first, so it starts nothing more; the demo is asked to end,
        /// as hakchi ends the menu), the demo let go to end, and the menu manager, the menu, every emulator and every holder of the screen
        /// checked gone; the token is added to the mark. Anything different: nothing is stopped or written ("changed": not-ready, checked
        /// again from the start). The demo carries no save of a game; a game someone started is never ended here</summary>
        Dictionary<string, object> DemoPause(string o, string token, string fence, string demo)
        {
            var id = DemoCheck.Identity.Match(demo ?? "");
            if (!id.Success) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_owner_arguments"));
            CheckCancel();
            string pid = id.Groups[1].Value, start = id.Groups[2].Value, sha = id.Groups[3].Value;
            const string Holders = "h=0; for e in '/proc'/[0-9]*; do for y in \"$e\"/fd/*; do if [ \"$y\" -ef '/dev/fb0' ]; then h=$((h+1)); [ \"$e\" = \"$d\" ] || h=$((h+100)); break; fi; done; done; ";
            var check = "dchk(){ n=''; { read -r n < \"$d/comm\"; } 2>/dev/null || return 1; case \"$n\" in kachikachi|clover-kachikac|canoe*|clover-canoe*) ;; *) return 1;; esac; " +
                        "t=''; { read -r t < \"$d/stat\"; } 2>/dev/null || return 1; t=${t##*) }; set -- $t; [ $# -ge 20 ] || return 1; shift 19; [ \"$1\" = '" + start + "' ] || return 1; " +
                        "c=$(sha256sum < \"$d/cmdline\" 2>/dev/null) || return 1; [ \"${c%% *}\" = '" + sha + "' ] || return 1; " + ScanMenu + "[ $u -eq 0 ] || return 1; " +
                        "for e in '/proc'/[0-9]*/comm; do q=''; { read -r q < \"$e\"; } 2>/dev/null || continue; [ \"$q\" = chmenu ] && return 1; done; " +
                        "{ [ -e " + Q(ConsolePath.MenuRestartFlag) + " ] || [ -e '/var/startmpc.flag' ]; } && return 1; " + Holders + "[ $h -eq 1 ]; }; ";
            var r = Exec(Guard(fence, false) + "d='/proc'/" + pid + "; " + check +
                         "dchk || { echo 'demo changed'; exit 7; }; kill -STOP " + pid + " 2>/dev/null || { echo 'demo changed'; exit 7; }; " +
                         "dchk || { kill -CONT " + pid + " 2>/dev/null; echo 'demo changed'; exit 7; }; " +
                         "p=" + Q(ConsolePath.MenuPausedMark) + "; mkdir -p \"${p%/*}\" && [ ! -L \"${p%/*}\" ] && [ ! -L \"$p\" ] && printf '%s' '" + o + "' > \"$p\" || { kill -CONT " + pid + " 2>/dev/null; exit 6; }; " +
                         "hakchi uistop >/dev/null 2>&1; kill -CONT " + pid + " 2>/dev/null; " +
                         "i=0; while [ $i -lt " + MenuWaitTenths + " ]; do " + ScanMenu + Holders + "if [ $m -eq 0 ] && [ $u -eq 0 ] && [ $x -eq 0 ] && [ $h -eq 0 ]; then " + (token != null ? "printf '\\n%s\\n' '" + token + "' >> \"$p\"; " : "") +
                         "echo 'paused demo'; exit 0; fi; usleep 100000; i=$((i+1)); done; echo \"menu $m $u\"; exit 5", null, 4096);
            Guarded(r);
            if (r.Code == 7) return new Dictionary<string, object> { ["paused"] = false, ["already"] = false, ["state"] = "not-ready", ["kind"] = null, ["demo_changed"] = true };
            if (r.Code == 5) throw new OpException("menu-not-paused", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_did_not_pause"));
            if (r.Code == 6) throw new OpException("write-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_paused_mark_not_written"));
            if (r.Code != 0 || LastLine(r) != "paused demo") throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_state_could_not_be_read"));
            return new Dictionary<string, object> { ["paused"] = true, ["already"] = false, ["demo"] = true };
        }

        /// <summary>the console's menu started again by hakchi's own restart request, then awaited (at most MenuStartTenths tenths of a second),
        /// only when this program's mark names owner (ConsolePath.MenuPausedMark; refused otherwise: another program's screen, CCS HOME opened
        /// at power-on or a menu another operation paused is never started here); nothing when the menu manager already runs. started false:
        /// it did not appear in that time (the request stays for hakchi, and so does the mark). One request at a time, of the operation
        /// that began with fence (Guard): the menu is never started while an earlier request (a pause whose stop has not ended, a write of
        /// the menu's save) still runs</summary>
        public Dictionary<string, object> MenuResume(string owner, string fence)
        {
            var o = Owner(owner); Fence(fence);
            var r = Exec(Guard(fence, false) + ScanMenu + "p=" + Q(ConsolePath.MenuPausedMark) + "; if [ $m -gt 0 ]; then rm -f \"$p\"; echo 'running already'; exit 0; fi; if [ ! -f \"$p\" ] || [ -L \"$p\" ]; then exit 9; fi; " +
                         "o=''; { read -r o < \"$p\"; } 2>/dev/null; [ \"$o\" = '" + o + "' ] || exit 10; " +
                         "f=" + Q(ConsolePath.MenuRestartFlag) + "; if [ -L \"$f\" ] || { [ -e \"$f\" ] && [ ! -f \"$f\" ]; }; then exit 4; fi; touch \"$f\" || exit 6; " +
                         "i=0; while [ $i -lt " + MenuStartTenths + " ]; do " + ScanMenu + "if [ $m -gt 0 ]; then rm -f \"$p\"; echo 'running now'; exit 0; fi; usleep 100000; i=$((i+1)); done; echo 'not started'", null, 4096);
            Guarded(r);
            if (r.Code == 9) throw new OpException("not-paused-here", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_not_paused_here"));
            if (r.Code == 10) throw new OpException("not-ours", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_paused_by_another"));
            if (r.Code == 4) throw new OpException("not-a-file", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_restart_request_is_not_a_file"));
            if (r.Code == 6) throw new OpException("write-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_restart_request_not_written"));
            var l = LastLine(r);
            if (r.Code != 0 || l != "running already" && l != "running now" && l != "not started") throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.menu_state_could_not_be_read"));
            return new Dictionary<string, object> { ["started"] = l != "not started", ["already"] = l == "running already" };
        }

        // a small file's state: "none", "link", "other" (a folder or a device), "large" (more than 16 bytes) or "file SHA-256 OCTAL" (its bytes as
        // three octal digits each: the console's stock BusyBox 1.24.1 od has only the traditional options, so od -b, its offsets left out)
        static string SmallFile(string var) => "if [ -L \"$" + var + "\" ]; then echo '" + var + " link'; elif [ -f \"$" + var + "\" ]; then n=$(wc -c < \"$" + var + "\" | tr -d ' '); if [ \"$n\" -le 16 ]; then set -- $(sha256sum \"$" + var + "\"); " +
            "echo \"" + var + " file $1 $(od -b \"$" + var + "\" | while read -r o b; do printf '%s' \"$b\"; done | tr -d ' ')\"; else echo '" + var + " large'; fi; elif [ -e \"$" + var + "\" ]; then echo '" + var + " other'; else echo '" + var + " none'; fi; ";
        static readonly Regex OctalBytes = new Regex("^([0-3][0-7]{2}){0,16}\\z");
        static void SmallInto(Dictionary<string, object> d, string key, string[] t)
        {
            d[key] = t[1];
            if (t[1] != "file") return;
            if (t.Length < 3 || t.Length > 4 || !Hex64(t[2]) || !OctalBytes.IsMatch(t.Length > 3 ? t[3] : "")) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_could_not_be_read"));
            var h = t.Length > 3 ? t[3] : ""; var b = new byte[h.Length / 3];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(i * 3, 3), 8);
            d[key + "_sha256"] = t[2];
            d[key + "_text"] = b.All(x => x >= 0x20 && x < 0x7f || x == '\n' || x == '\r' || x == '\t') ? Encoding.ASCII.GetString(b) : null;
        }

        /// <summary>read only: the console's Auto-Shutdown setting (ConsolePath.AutoShutdownFile) and this program's record of the choice made in it.
        /// folder: "dir" when every folder on the way is a real folder, else "other" (then the file is "unknown"); file and record: none, link,
        /// other, large or file (then its SHA-256 and its text when it is plain text)</summary>
        public Dictionary<string, object> AutoShutdownRead()
        {
            var r = Exec("for q in " + string.Join(" ", ConsolePath.AutoShutdownFolders.Select(Q)) + "; do if [ -L \"$q\" ] || [ ! -d \"$q\" ]; then echo 'folder other'; folder=other; break; fi; done; [ -n \"$folder\" ] || echo 'folder dir'; " +
                         "f=" + Q(ConsolePath.AutoShutdownFile) + "; k=" + Q(ConsolePath.AutoShutdownRecord) + "; if [ -z \"$folder\" ]; then " + SmallFile("f") + "fi; " + SmallFile("k") + "echo end", null, 4096);
            var lines = r.Text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (r.Code != 0 || lines.Count < 3 || lines.Last() != "end") throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_could_not_be_read"));
            var d = new Dictionary<string, object> { ["file"] = "unknown", ["record"] = "unknown" };
            foreach (var l in lines.Take(lines.Count - 1))
            {
                var t = l.Split(' ');
                if (t[0] == "folder" && t.Length == 2 && (t[1] == "dir" || t[1] == "other")) d["folder"] = t[1];
                else if ((t[0] == "f" || t[0] == "k") && t.Length >= 2 && new[] { "none", "link", "other", "large", "file" }.Contains(t[1])) SmallInto(d, t[0] == "f" ? "file" : "record", t);
                else throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_could_not_be_read"));
            }
            if (!d.ContainsKey("folder")) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_could_not_be_read"));
            return d;
        }

        /// <summary>read only: the console's menu's own save, its check value and this program's second name of an earlier save kept while the
        /// save is changed (ConsolePath.MenuSave, MenuSaveHash, MenuSave + ".ccs-old"), exactly as the console holds them. folder: "dir" when
        /// every folder on the way is a real folder, "none" when one is missing, else "other" (then nothing else is read); json, hash and old:
        /// none, link, other, large or file (then its bytes, json_b64, hash_b64, old_b64)</summary>
        public Dictionary<string, object> MenuSaveRead()
        {
            var all = ConsolePath.AutoShutdownFolders.Concat(ConsolePath.MenuSaveFolders);
            var f = Exec("for q in " + string.Join(" ", all.Select(Q)) + "; do if [ -L \"$q\" ]; then echo other; exit 0; elif [ ! -e \"$q\" ]; then echo none; exit 0; elif [ ! -d \"$q\" ]; then echo other; exit 0; fi; done; echo dir", null, 4096);
            var folder = f.Text.Replace("\r", "").Trim();
            if (f.Code != 0 || !new[] { "dir", "none", "other" }.Contains(folder)) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_could_not_be_read"));
            var d = new Dictionary<string, object> { ["folder"] = folder };
            if (folder != "dir") return d;
            foreach (var (key, path, max) in new[] { ("json", ConsolePath.MenuSave, ConsolePath.MenuSaveMax), ("hash", ConsolePath.MenuSaveHash, 64), ("old", ConsolePath.MenuSave + ".ccs-old", ConsolePath.MenuSaveMax) })
            {
                var r = Exec("p=" + Q(path) + "; if [ -L \"$p\" ]; then exit 5; elif [ -f \"$p\" ]; then n=$(wc -c < \"$p\"); if [ \"$n\" -gt " + max + " ]; then exit 4; fi; cat \"$p\"; elif [ -e \"$p\" ]; then exit 6; else exit 3; fi", null, max + 1);
                if (r.Code == 3) d[key] = "none";
                else if (r.Code == 5) d[key] = "link";
                else if (r.Code == 6) d[key] = "other";
                else if (r.Code == 4 || r.Overflow) d[key] = "large";
                else if (r.Code == 0) { d[key] = "file"; d[key + "_b64"] = Convert.ToBase64String(r.Out); }
                else throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_could_not_be_read"));
            }
            return d;
        }

        public static readonly Regex AutoShutdownValue = new Regex("^(0|[1-9][0-9]{0,5})\\z");
        static readonly Regex MenuSaveCheck = new Regex("^[0-9A-F]{16}\\z");
        static string Sh(string path) => "if [ -f \"" + path + "\" ]; then set -- $(sha256sum \"" + path + "\"); printf '%s' \"$1\"; else printf -; fi";
        /// <summary>the console's Auto-Shutdown as reviewed, each part only when the review changes it: the setting (value: seconds, 0 = never;
        /// "keep": left as it is), the menu's own save with its first-Settings flag set (menu: the new save's bytes (json_b64) and check value
        /// (hash), over exactly the save and check value the review read (json_sha256, hash_sha256); null: left as it is) and this program's
        /// record of the choice (record "on" or "off" over exactly record_expect: "none" or the same word; "keep": left as it is). Only while
        /// neither the menu manager nor its menu runs (the menu writes its save and the setting back from what it read at its start), only
        /// when the setting is still exactly what was read (expect: "absent" or the file's SHA-256, also when it is kept), every folder on the
        /// way a real folder and nothing at those places but a plain file. Each is written beside its place and moved over it, in this order:
        /// the setting, the save and its check value (moved back to back; when the second move fails, the earlier save is put back, kept by a
        /// second name of the same file until then), the record; then synced and all of them read back. The save and its check value may be
        /// left between the two moves (the new save beside the earlier check value) by a stop between them, or when putting the earlier save
        /// back fails too ("menu-save-open": both new files kept); the same menu change made again over exactly that pair finishes it (only
        /// the check value this change makes is moved in place), and a pair already as this change makes it is left as it is. One request
        /// at a time, of the operation that began with fence (Guard): nothing is read or written while an earlier request still runs, and a
        /// request of an operation that was given up writes nothing, whenever it starts</summary>
        public Dictionary<string, object> AutoShutdownSet(string value, string expect, string record, string recordExpect, Dictionary<string, object> menu, string fence)
        {
            Fence(fence);
            if (value == null || value != "keep" && !AutoShutdownValue.IsMatch(value) || expect == null || expect != "absent" && !Hex64(expect)
                || record != "keep" && record != "on" && record != "off" || (record == "keep" ? recordExpect != "keep" : recordExpect != "none" && recordExpect != "on" && recordExpect != "off"))
                throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_arguments"));
            byte[] save = null; string saveSha = null, oldJson = null, oldHash = null, check = null;
            if (menu != null)
            {
                oldJson = menu.TryGetValue("json_sha256", out var a1) ? a1 as string : null; oldHash = menu.TryGetValue("hash_sha256", out var a2) ? a2 as string : null;
                check = menu.TryGetValue("hash", out var a3) ? a3 as string : null; var b64 = menu.TryGetValue("json_b64", out var a4) ? a4 as string : null;
                try { save = b64 == null ? null : Convert.FromBase64String(b64); } catch (FormatException) { save = null; }
                if (!Hex64(oldJson) || !Hex64(oldHash) || check == null || !MenuSaveCheck.IsMatch(check) || save == null || save.Length == 0 || save.Length > ConsolePath.MenuSaveMax)
                    throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_arguments"));
                saveSha = Sha(save);
            }
            if (value == "keep" && record == "keep" && menu == null) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_arguments"));
            CheckCancel();
            var folders = ConsolePath.AutoShutdownFolders.Concat(new[] { ConsolePath.RootOf(ConsolePath.AutoShutdownRecord) }).Concat(menu != null ? ConsolePath.MenuSaveFolders : new string[0]);
            var sb = new StringBuilder();
            sb.Append(Guard(fence, false)).Append(ScanMenu).Append("if [ $m -gt 0 ] || [ $u -gt 0 ]; then exit 3; fi; ");
            sb.Append("for q in ").Append(string.Join(" ", folders.Select(Q))).Append("; do if [ -L \"$q\" ] || [ ! -d \"$q\" ]; then exit 4; fi; done; ");
            sb.Append("f=").Append(Q(ConsolePath.AutoShutdownFile)).Append("; t=").Append(Q(ConsolePath.Parent(ConsolePath.AutoShutdownFile) + "/.ccs-shutdown.txt.new"))
              .Append("; k=").Append(Q(ConsolePath.AutoShutdownRecord)).Append("; s=").Append(Q(ConsolePath.Parent(ConsolePath.AutoShutdownRecord) + "/.auto-shutdown.new"))
              .Append("; j=").Append(Q(ConsolePath.MenuSave)).Append("; h=").Append(Q(ConsolePath.MenuSaveHash))
              .Append("; jn=").Append(Q(ConsolePath.MenuSave + ".ccs-new")).Append("; hn=").Append(Q(ConsolePath.MenuSaveHash + ".ccs-new")).Append("; jo=").Append(Q(ConsolePath.MenuSave + ".ccs-old")).Append("; ");
            sb.Append("for q in \"$f\" \"$t\" \"$k\" \"$s\"").Append(menu != null ? " \"$j\" \"$h\" \"$jn\" \"$hn\" \"$jo\"" : "").Append("; do if [ -L \"$q\" ] || { [ -e \"$q\" ] && [ ! -f \"$q\" ]; }; then exit 4; fi; done; ");
            // what the review read, still there: the setting (always), the record when it is written, the save and its check value when they are
            sb.Append(expect == "absent" ? "if [ -e \"$f\" ] || [ -L \"$f\" ]; then exit 8; fi; " : "if [ ! -f \"$f\" ]; then exit 8; fi; set -- $(sha256sum \"$f\"); if [ \"$1\" != '" + expect + "' ]; then exit 8; fi; ");
            if (record != "keep")
                sb.Append(recordExpect == "none" ? "if [ -e \"$k\" ] || [ -L \"$k\" ]; then exit 11; fi; "
                    : "if [ ! -f \"$k\" ]; then exit 11; fi; set -- $(sha256sum \"$k\"); if [ \"$1\" != '" + Sha(Encoding.ASCII.GetBytes(recordExpect + "\n")) + "' ]; then exit 11; fi; ");
            // the save and its check value: the new save beside the earlier check value (half: this change, stopped between its two moves; told
            // first, so that finishing such a pair, whose save is already the new one, never stages it again), exactly as read (before) or both
            // as this change makes them (done); anything else is not this change's and is never written
            if (menu != null)
                sb.Append("if [ ! -f \"$j\" ] || [ ! -f \"$h\" ]; then exit 12; fi; set -- $(sha256sum \"$j\"); js=$1; set -- $(sha256sum \"$h\"); hs=$1; ")
                  .Append("if [ \"$js\" = '" + saveSha + "' ] && [ \"$hs\" = '" + oldHash + "' ]; then mw=half; elif [ \"$js\" = '" + oldJson + "' ] && [ \"$hs\" = '" + oldHash + "' ]; then mw=before; ")
                  .Append("elif [ \"$js\" = '" + saveSha + "' ] && [ \"$hs\" = '" + Sha(Encoding.ASCII.GetBytes(check)) + "' ]; then mw=done; else exit 12; fi; ");
            if (value != "keep") sb.Append("printf '%s' '" + value + "' > \"$t\" && chmod 644 \"$t\" && mv -f \"$t\" \"$f\" || { rm -f \"$t\"; exit 6; }; ");
            if (menu != null)
                sb.Append("if [ $mw = before ]; then rm -f \"$jn\" \"$hn\" \"$jo\"; cat > \"$jn\" && chmod 644 \"$jn\" && set -- $(sha256sum \"$jn\") && [ \"$1\" = '" + saveSha + "' ] && printf '%s' '" + check + "' > \"$hn\" && chmod 644 \"$hn\" && ln \"$j\" \"$jo\" || { rm -f \"$jn\" \"$hn\" \"$jo\"; exit 13; }; ")
                  .Append("if mv -f \"$jn\" \"$j\"; then if ! mv -f \"$hn\" \"$h\"; then if mv -f \"$jo\" \"$j\"; then rm -f \"$hn\"; exit 13; fi; exit 14; fi; else rm -f \"$jn\" \"$hn\" \"$jo\"; exit 13; fi; rm -f \"$jo\"; ")
                  .Append("elif [ $mw = half ]; then cat > /dev/null; rm -f \"$hn\"; printf '%s' '" + check + "' > \"$hn\" && chmod 644 \"$hn\" && mv -f \"$hn\" \"$h\" || { rm -f \"$hn\"; exit 14; }; rm -f \"$jo\"; ")
                  .Append("else cat > /dev/null; rm -f \"$jo\"; fi; ");
            if (record != "keep") sb.Append("echo '" + record + "' > \"$s\" && chmod 644 \"$s\" && mv -f \"$s\" \"$k\" || { rm -f \"$s\"; exit 7; }; ");
            sb.Append("sync; echo \"written $(" + Sh("$f") + ") $(" + Sh("$k") + ") $(" + Sh("$j") + ") $(" + Sh("$h") + ")\"");
            var r = Exec(sb.ToString(), save == null ? null : new MemoryStream(save), 4096);
            Guarded(r);
            if (r.Code == 3) throw new OpException("menu-running", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_menu_running"));
            if (r.Code == 4) throw new OpException("not-a-file", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_not_plain"));
            if (r.Code == 8 || r.Code == 11 || r.Code == 12) throw new OpException("setting-changed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_changed"));
            if (r.Code == 6 || r.Code == 7 || r.Code == 13) throw new OpException("write-failed", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_not_written", "what", r.Code == 6 ? "setting" : r.Code == 7 ? "record" : "menu"));
            if (r.Code == 14) throw new OpException("menu-save-open", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_menu_save_open"));
            var t = (LastLine(r) ?? "").Split(' ');
            bool Got(string x) => x == "-" || Hex64(x);
            if (r.Code != 0 || t.Length != 5 || t[0] != "written" || !t.Skip(1).All(Got)) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.auto_shutdown_not_written", "what", "unknown"));
            var match = (value == "keep" ? t[1] == (expect == "absent" ? "-" : expect) : t[1] == Sha(Encoding.ASCII.GetBytes(value)))
                     && (record == "keep" || t[2] == Sha(Encoding.ASCII.GetBytes(record + "\n")))
                     && (menu == null || t[3] == saveSha && t[4] == Sha(Encoding.ASCII.GetBytes(check)));
            string N(string x) => x == "-" ? null : x;
            return new Dictionary<string, object> { ["value"] = value, ["record"] = record, ["sha256"] = N(t[1]), ["record_sha256"] = N(t[2]), ["menu_json_sha256"] = N(t[3]), ["menu_hash_sha256"] = N(t[4]), ["match"] = match };
        }

        Tuple<bool, string> UninstallList(string name)
        {
            var r = Exec("u=" + Q(ConsolePath.UninstallDir + "/uninstall-" + name) + "; if [ -L \"$u\" ]; then echo link; exit 3; elif [ -f \"$u\" ]; then echo present; cat \"$u\"; else echo absent; fi", null, 65536);
            if (r.Code == 3) throw new OpException("not-a-file", global::CcsBackup.L10n.Msg.T("workbench.console_ops.hakchi_s_uninstall_list_for_is", "name", name));
            if (r.Code != 0 || r.Overflow) throw new OpException("shell-error", global::CcsBackup.L10n.Msg.T("workbench.console_ops.uninstall_list_could_not_be_read", "err", ((r).Err.Length > 0 ? "yes" : "no"), "error", ((r).Err.Length > 0) ? (object)((r).Err) : null));
            var text = r.Text; var nl = text.IndexOf('\n');
            var head = (nl < 0 ? text : text.Substring(0, nl)).Trim();
            return Tuple.Create(head == "present", head == "present" && nl >= 0 ? text.Substring(nl + 1) : "");
        }

        static readonly Regex RmLine = new Regex("\"\\$rootfs/(?:\\./)?([^\"]+)\"");
        static readonly Regex FilesLine = new Regex("^([0-9a-f]{64}) (0[0-7]{3}) ([A-Za-z0-9._/-]{1,200})$");
        /// <summary>the earlier module: the files its uninstall list names, with their SHA-256 now. A method package: hakchi lists it or not, its
        /// VERSION's package id, and every file its own FILES list names (and the list itself), with the SHA-256 each has now (null: missing)</summary>
        /// <summary>a file in hakchi's overlay that an add-on's own FILES list may name: its own folder /etc/ccs/NAME/; the chooser's also
        /// CCS Nucleus's chooser folder and the menu entry's two pictures it puts beside CCS Nucleus (tools/console-nucleus build_packages.py)</summary>
        static bool Own(string m, string p) => p.StartsWith("/etc/ccs/" + m + "/", StringComparison.Ordinal)
            || m == "nucleus-chooser" && (p.StartsWith("/etc/ccs/nucleus/chooser/", StringComparison.Ordinal) || p == "/etc/ccs/nucleus/entry.png" || p == "/etc/ccs/nucleus/entry-small.png");

        public Dictionary<string, object> ModuleFiles(string name)
        {
            if (name != ConsolePath.ModuleName && !Method(name)) throw new OpException("bad-args", global::CcsBackup.L10n.Msg.T("workbench.console_ops.name_ccs_mod_ccs_nucleus_ccs"));
            var list = UninstallList(name);
            var files = new Dictionary<string, object>(); var unreadable = new List<object>(); var ignored = new List<object>();
            if (!list.Item1) return new Dictionary<string, object> { ["files"] = files, ["present"] = false };
            if (Method(name))
            {
                var m = name.Substring(4); var etc = ConsolePath.HakchiRootfs + "/etc/ccs/" + m;
                Dictionary<string, object> ReadOr(string q) { try { return Read(q, 65536); } catch (OpException ex) when (ex.Code == "not-a-file") { return new Dictionary<string, object>(); } }
                var ver = ReadOr(etc + "/VERSION"); var fl = ReadOr(etc + "/FILES");
                string package = null;
                if (ver.TryGetValue("b64", out var vb) && vb is string vs)
                    foreach (var l in Encoding.UTF8.GetString(Convert.FromBase64String(vs)).Split('\n')) if (l.StartsWith("package=", StringComparison.Ordinal) && Hex64(l.Substring(8).Trim())) package = l.Substring(8).Trim();
                var paths = new List<string>();
                if (fl.TryGetValue("b64", out var fb) && fb is string fs)
                    foreach (var l in Encoding.UTF8.GetString(Convert.FromBase64String(fs)).Split('\n'))
                    {
                        var fm = FilesLine.Match(l.Trim()); if (!fm.Success) continue;
                        var p = "/" + fm.Groups[3].Value;
                        if (ConsolePath.Plain(p) && (ConsolePath.ReadExact.Contains(ConsolePath.HakchiRootfs + p) || Own(m, p))) paths.Add(p); else unreadable.Add(p);
                    }
                if (fl.ContainsKey("b64")) paths.Add("/etc/ccs/" + m + "/FILES");
                CheckCancel();
                var hashes = paths.Count > 0 ? (Dictionary<string, object>)Sha256(paths.Select(p => (object)(ConsolePath.HakchiRootfs + p)).ToList())["hashes"] : new Dictionary<string, object>();
                foreach (var p in paths) files[p] = hashes[ConsolePath.HakchiRootfs + p];
                foreach (string p in unreadable) files[p] = null;
                return new Dictionary<string, object> { ["files"] = files, ["present"] = true, ["package"] = package, ["unreadable"] = unreadable };
            }
            var lpaths = new List<string>();
            foreach (var line in list.Item2.Split('\n'))
                if (line.TrimStart().StartsWith("rm -f ", StringComparison.Ordinal))
                    foreach (Match mm in RmLine.Matches(line))
                    {
                        var p = "/" + mm.Groups[1].Value;
                        // pack_install lists its own "uninstall" file (find runs after it is created), which transfer_default never copies
                        if (p == "/uninstall") { if (!ignored.Contains(p)) ignored.Add(p); continue; }
                        if (!lpaths.Contains(p)) lpaths.Add(p);
                    }
            var readable = lpaths.Where(p => ConsolePath.Plain(p) && ConsolePath.ReadExact.Contains(ConsolePath.HakchiRootfs + p)).ToList();
            CheckCancel();
            var lh = readable.Count > 0 ? (Dictionary<string, object>)Sha256(readable.Select(p => (object)(ConsolePath.HakchiRootfs + p)).ToList())["hashes"] : new Dictionary<string, object>();
            foreach (var p in lpaths)
            {
                if (readable.Contains(p)) files[p] = lh[ConsolePath.HakchiRootfs + p];
                else { files[p] = null; unreadable.Add(p); }
            }
            return new Dictionary<string, object> { ["files"] = files, ["present"] = true, ["unreadable"] = unreadable, ["ignored"] = ignored };
        }

        // ---------------------------------------------------------------- helpers
        public static string Sha(byte[] b) { using (var s = SHA256.Create()) return string.Concat(s.ComputeHash(b).Select(x => x.ToString("x2"))); }
        static string Rand8() { var b = new byte[4]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return string.Concat(b.Select(x => x.ToString("x2"))); }
        static string Bound(string s, int n) => s.Length <= n ? s.Trim() : s.Substring(0, n) + "...";

        /// <summary>The bytes a put sends: 64 KB at a time, progress every 256 KB, and at a cancel the input simply ends there.</summary>
        sealed class SourceStream : Stream
        {
            readonly byte[] data; readonly Func<bool> cancelled; readonly Action<long, long> progress; long pos, lastReport;
            public bool Stopped; public long Sent => pos;
            public SourceStream(byte[] d, Func<bool> c, Action<long, long> p) { data = d; cancelled = c; progress = p; }
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (Stopped || pos >= data.Length) { if (!Stopped && lastReport != pos) { lastReport = pos; progress(pos, data.Length); } return 0; }
                if (cancelled()) { Stopped = true; return 0; }
                int n = (int)Math.Min(Math.Min(count, 65536), data.Length - pos);
                Buffer.BlockCopy(data, (int)pos, buffer, offset, n); pos += n;
                if (pos - lastReport >= ProgressStep || pos == data.Length) { lastReport = pos; progress(pos, data.Length); }
                return n;
            }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => data.Length; public override long Position { get => pos; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
    }

    /// <summary>Keeps at most max bytes; the rest is counted and dropped.</summary>
    public sealed class BoundedStream : Stream
    {
        readonly MemoryStream ms = new MemoryStream(); readonly int max;
        public bool Overflow; public long Total;
        public BoundedStream(int max) { this.max = max; }
        public override void Write(byte[] b, int o, int c)
        {
            lock (ms) { Total += c; int keep = (int)Math.Max(0, Math.Min(c, max - ms.Length)); if (keep > 0) ms.Write(b, o, keep); if (keep < c) Overflow = true; }
        }
        public byte[] ToArray() { lock (ms) return ms.ToArray(); }
        public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
        public override long Length => Total; public override long Position { get => Total; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
    }
}
