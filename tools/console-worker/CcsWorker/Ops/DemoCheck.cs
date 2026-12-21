// Classic Cart Studio console transport worker. GPL-3.0-or-later.
// The console's automatic demo told apart from a game someone started. When the console's menu sits idle, its menu manager (clover-mcp)
// starts the ordinary emulator in a replay mode: Nintendo's own launch, as the console makes it, carries "--replay-inputs FILE" and
// "--load-state-file FILE.state" from the game's "autoplay" folder, and none of the options a game someone plays carries (its save on
// quit, its save data file, its rewind recording). Stock NES Classic (kachikachi, through /usr/bin/clover-kachikachi) and SNES Classic
// (canoe) launches, as hakchi's wrappers pass them on:
//   kachikachi ... /var/squashfs/usr/share/games/nes/kachikachi/CLV-P-NAARE/CLV-P-NAARE.nes ... --load-state-file
//     /usr/share/games/nes/kachikachi/CLV-P-NAARE/autoplay/<id>_0.inputs.state --replay-inputs /usr/share/games/nes/kachikachi/CLV-P-NAARE/autoplay/<id>_0.inputs ...
//   canoe-shvc -rom /var/squashfs/usr/share/games/CLV-P-SAAXE/CLV-P-SAAXE.sfrom ... --load-state-file /usr/share/games/CLV-P-SAAXE/autoplay/C.inputs.state
//     --replay-inputs /usr/share/games/CLV-P-SAAXE/autoplay/C.inputs --title-code CLV-P-SAAXE ...
// A program is the demo only when every part agrees: a Nintendo emulator, its arguments read whole and checked against the console's own
// checksum, exactly one replay file in a game's autoplay folder with its state file beside it, the game's own file among the arguments,
// and no option of a played game. Its name, its parent, its timing or a path alone never decide it. A played game's options make it a
// game; anything else is not known.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsWorker.Ops
{
    public static class DemoCheck
    {
        /// <summary>"demo": the console's automatic demo; "game": a Nintendo emulator playing a game someone started (or resumed); "unknown":
        /// a Nintendo emulator whose launch could not be read whole or does not match either; "other": not a Nintendo emulator</summary>
        public sealed class Holder
        {
            public string Mode;
            public bool Readable, Replay, SaveOptions;
            public Dictionary<string, object> ToJson() => new Dictionary<string, object> { ["mode"] = Mode, ["readable"] = Readable, ["replay"] = Replay, ["save_options"] = SaveOptions };
        }

        /// <summary>the console's emulators by their /proc name (15 characters at most): Nintendo's NES (kachikachi, its wrapper) and SNES (canoe)</summary>
        public static bool Emulator(string comm) => comm == "kachikachi" || comm == "clover-kachikac" || comm != null && (comm.StartsWith("canoe", StringComparison.Ordinal) || comm.StartsWith("clover-canoe", StringComparison.Ordinal));

        // the options only a game someone plays carries: its save on quit and its picture, its save data file, its play time, rewinding,
        // a resumed state deleted after loading (the stock menu's own resume)
        static readonly string[] PlayOptions = { "--save-", "-save-", "--rollback-mode", "-rollback-mode", "--rollback-output-dir", "-rollback-output-dir", "--rollback-input-dir", "-rollback-input-dir", "--load-time-path", "-load-time-path", "--delete-after-load" };
        static readonly Regex GameCode = new Regex("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}\\z");
        // one part of a path: letters, digits and . _ , + - (the stock NES Classic's replays are named <id>_N.inputs)
        static readonly Regex Segment = new Regex("^[A-Za-z0-9_.,+-]{1,128}\\z");

        static bool PlainPath(string p)
        {
            if (p == null || p.Length < 2 || p.Length > 512 || p[0] != '/' || p.EndsWith("/", StringComparison.Ordinal)) return false;
            return p.Substring(1).Split('/').All(s => Segment.IsMatch(s) && s != "." && s != "..");
        }
        static string Folder(string p) => p.Substring(0, p.LastIndexOf('/'));
        static string Name(string p) => p.Substring(p.LastIndexOf('/') + 1);

        /// <summary>one program holding the screen: its /proc name, its /proc cmdline bytes and the console's own SHA-256 of that file (null when
        /// it could not be read). The bytes count only when they are complete (below the kernel's 4096-byte page, ending in NUL, every
        /// argument printable ASCII) and their SHA-256 is the console's</summary>
        public static Holder Classify(string comm, byte[] cmdline, string consoleSha256)
        {
            var h = new Holder { Mode = Emulator(comm) ? "unknown" : "other" };
            if (cmdline == null || consoleSha256 == null || cmdline.Length == 0 || cmdline.Length >= 4096 || cmdline[cmdline.Length - 1] != 0 || Sha(cmdline) != consoleSha256) return h;
            if (cmdline.Take(cmdline.Length - 1).Any(b => b != 0 && (b < 0x20 || b > 0x7e))) return h;
            var args = Encoding.ASCII.GetString(cmdline, 0, cmdline.Length - 1).Split('\0');
            if (args.Any(a => a.Length == 0)) return h;
            h.Readable = true;
            bool Has(string flag) => args.Any(a => a == flag || a.StartsWith(flag + "=", StringComparison.Ordinal));
            h.SaveOptions = args.Any(a => PlayOptions.Any(o => a.StartsWith(o, StringComparison.Ordinal)));
            h.Replay = Has("--replay-inputs") || Has("-replay-inputs");
            if (h.Mode == "other") return h;
            var exe = Name(args[0]);
            if (!(exe == "kachikachi" || exe == "clover-kachikachi" || exe.StartsWith("canoe", StringComparison.Ordinal) || exe.StartsWith("clover-canoe", StringComparison.Ordinal))) return h;
            if (h.SaveOptions) { h.Mode = "game"; return h; }
            if (!h.Replay) return h;   // an emulator with neither a replay nor a played game's options: not known (never the demo, never called a game)
            // the replay: exactly one, as a separate value, in <game>/autoplay/NAME.inputs, its state file beside it (NAME.inputs.state)
            var replay = Values(args, "--replay-inputs"); var state = Values(args, "--load-state-file");
            if (replay == null || state == null || replay.Count != 1 || state.Count != 1 || args.Count(a => a.Contains("replay-inputs")) != 1 || args.Count(a => a.Contains("load-state-file")) != 1) return h;
            var rp = replay[0];
            if (!PlainPath(rp) || !Name(rp).EndsWith(".inputs", StringComparison.Ordinal) || Name(rp).Length <= ".inputs".Length || state[0] != rp + ".state") return h;
            var auto = Folder(rp); if (Name(auto) != "autoplay" || auto.LastIndexOf('/') <= 0) return h;
            var game = Folder(auto); var code = Name(game);
            if (!GameCode.IsMatch(code)) return h;
            // the game's own file: a path argument in a folder named after the game, its file named after it ("-rom" on the SNES)
            var roms = args.Skip(1).Where(a => PlainPath(a) && Name(Folder(a)) == code && Name(a).StartsWith(code + ".", StringComparison.Ordinal)).ToList();
            if (roms.Count != 1) return h;
            // the SNES Classic names the game once more (--title-code CODE); the NES Classic does not
            var title = Values(args, "--title-code");
            if (title == null || title.Count > 1 || title.Count == 1 && title[0] != code) return h;
            h.Mode = "demo";
            return h;
        }

        // the values of an option given as "--x VALUE" (null when it is ever given as "--x=VALUE" or without a value)
        static List<string> Values(string[] args, string flag)
        {
            var l = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith(flag + "=", StringComparison.Ordinal)) return null;
                if (args[i] != flag) continue;
                if (i + 1 >= args.Length || args[i + 1].StartsWith("-", StringComparison.Ordinal)) return null;
                l.Add(args[++i]);
            }
            return l;
        }

        public static string Sha(byte[] b) { using (var s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }

        /// <summary>the identity a demo pause checks again on the console before it stops anything: its process number, its start time (clock
        /// ticks since boot, /proc/PID/stat) and the SHA-256 of its arguments</summary>
        public static readonly Regex Identity = new Regex("^([1-9][0-9]{0,9}) ([0-9]{1,20}) ([0-9a-f]{64})\\z");
    }
}
