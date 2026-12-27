// Classic Cart Studio console transport worker. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Every console path is checked here before any shell text is made from it: absolute, plain characters only (so it can always be
// single-quoted), no empty, "." or ".." part, and inside the places this program may read or write.
using System;
using System.Linq;

namespace CcsWorker.Ops
{
    public sealed class OpException : Exception
    {
        public readonly string Code;
        /// <summary>a refusal's reason in one word, for the caller to choose what it says (relayed as the error's "why")</summary>
        public readonly string Why;
        public OpException(string code, string text) : base(text) { Code = code; }
        public OpException(string code, string text, string why) : base(text) { Code = code; Why = why; }
    }

    public static class ConsolePath
    {
        public static readonly string[] WriteRoots = { "/var/lib/ccs", "/tmp/ccs" };
        // the install method's files in hakchi's overlay are read (CCS Mod / CCS Nucleus: their program, records and start files), never written;
        // so is hakchi's game storage, on the console and on a USB drive or SD card (the review of Original Menu's folder entries reads it; only
        // the console program moves an obsolete entry aside)
        public static readonly string[] ReadRoots = { "/var/lib/ccs", "/tmp/ccs", "/var/lib/hakchi/hmod", "/var/lib/hakchi/rootfs/etc/ccs", "/var/lib/hakchi/games", "/media/hakchi/games" };
        public static readonly string[] ReadExact = { "/var/lib/hakchi/rootfs/etc/init.d/S81clover-mcp", "/etc/init.d/S81clover-mcp", "/var/version", "/var/lib",
            "/var/lib/hakchi/rootfs/bin/ccs-mod", "/var/lib/hakchi/rootfs/bin/ccs-nucleus", "/var/lib/hakchi/rootfs/etc/preinit.d/p7060_ccsnucleus",
            "/var/lib/hakchi/rootfs/etc/preinit.d/p7071_ccsnucleus", "/var/lib/hakchi/rootfs/etc/init.d/S81ccs-nucleus", "/var/lib/hakchi/rootfs/etc/init.d/S81ccs-mod" };
        /// <summary>the earlier start-up module (read and removed only: hakchi deletes its one file at every start)</summary>
        public const string ModuleName = "ccs-home";
        public const string ModuleFile = "/etc/init.d/S81clover-mcp";
        /// <summary>the CCS Mod and CCS Nucleus packages this worker installs: only these exact builds (tools/console-nucleus/build_packages.py,
        /// the same bytes the CCS Console Workbench's preparation image carries: tools/console-backup/ram/build_images.py METHOD_SHAS; a test
        /// keeps the two lists equal)</summary>
        public static readonly System.Collections.Generic.Dictionary<string, string> MethodPackages = new System.Collections.Generic.Dictionary<string, string>
        {
            { "ccs-mod", "1dc5363919f5c37292aa3ad2fd4b8c4c5bbc8b5d312b96675a67350f848d6a58" },
            { "ccs-nucleus", "5400d4281d5dc5456fd34ff65aede6cf3c927b26d399ace0e2c1486e3a3f4a6e" },
            { "ccs-nucleus-chooser", "e0ac6130316585fb85cf08ba1729ecf62f4f6e5f90fb610a0a8ccacadd8e8536" },
        };
        /// <summary>the console program that adds a Classic Cart Studio collection to the console's menu as ordinary Hakchi games, and its
        /// library (tools/console-nucleus/console/collections/ccs-collections, lib.sh): run only as these exact files, from the folder named
        /// by the program's pin (tools/companion/console_engine/hakchi_publish.py PROGRAM_PINS; tools/companion/test_hakchi_publish.py keeps
        /// the two equal)</summary>
        public static readonly System.Collections.Generic.Dictionary<string, string> CollectionsProgram = new System.Collections.Generic.Dictionary<string, string>
        {
            { "ccs-collections", "509dc5e41c55f979ae2cbb6a2c353788bfeae088e2bee6c71f83d9692cf24d5a" },
            { "lib.sh", "b78c18adc659b24651bbb6dcd934b5878a2c6693a88d7d345dde78c9a7864710" },
        };
        public static string CollectionsDir => "/var/lib/ccs/integration/program-" + CollectionsProgram["ccs-collections"].Substring(0, 16);
        public const string HakchiRootfs = "/var/lib/hakchi/rootfs";
        public const string UninstallDir = "/var/lib/hakchi/hmod";
        /// <summary>the console's own Auto-Shutdown setting (clover-mcp's UserAutoShutdownDelayFile: seconds as text, 0 = never), its folder
        /// and the folders on the way there, and this program's record of the choice made in it ("on" or "off"): the only places the
        /// auto-shutdown commands read or write, never a path from a request</summary>
        public const string AutoShutdownFile = "/var/lib/clover/profiles/0/shutdown.txt";
        public static readonly string[] AutoShutdownFolders = { "/var/lib/clover", "/var/lib/clover/profiles", "/var/lib/clover/profiles/0" };
        public const string AutoShutdownRecord = "/var/lib/ccs/auto-shutdown";
        /// <summary>hakchi's own restart request for the console's menu (its remote-exec runs uistart when the file appears)</summary>
        public const string MenuRestartFlag = "/var/startmcp.flag";
        /// <summary>this program's note that it paused the console's menu (in the console's memory: a restart clears it), so that only a menu
        /// this program paused is ever started again by it</summary>
        public const string MenuPausedMark = "/tmp/ccs/menu-paused";
        /// <summary>one request at a time (in the console's memory: a restart clears both). RequestLock: the file a request that pauses or
        /// starts the menu, or writes the console's Auto-Shutdown, opens and locks (the kernel's exclusive lock on that opening) while it
        /// runs, and with it everything it started; while any process still has that opening, an earlier such request has not ended.
        /// RequestFence: the word of the operation these requests belong to now; a request that names another word belongs to an
        /// operation that was given up, and does nothing</summary>
        public const string RequestLock = "/tmp/ccs/request.lock";
        public const string RequestFence = "/tmp/ccs/request.fence";
        /// <summary>the console's menu's own save (its settings, among them whether its Settings screen has set Auto-Shutdown up:
        /// autoShutdown_initialized) and the check value beside it (16 hexadecimal digits, the save's CRC-64 as the menu writes it), with the
        /// folders on the way: only the flag is ever set here, never another value</summary>
        public const string MenuSaveFolder = "/var/lib/clover/profiles/0/home-menu/save";
        public static readonly string[] MenuSaveFolders = { "/var/lib/clover/profiles/0/home-menu", MenuSaveFolder };
        public const string MenuSave = MenuSaveFolder + "/system-save.json";
        public const string MenuSaveHash = MenuSave + ".hash";
        public const int MenuSaveMax = 65536;

        static bool Under(string p, string root) => p == root || p.StartsWith(root + "/", StringComparison.Ordinal);

        public static bool Plain(string p)
        {
            if (string.IsNullOrEmpty(p) || p.Length > 512 || p[0] != '/' || p.EndsWith("/")) return false;
            if (p.Any(ch => !(ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z' || ch >= '0' && ch <= '9' || ch == '.' || ch == '_' || ch == '/' || ch == '-'))) return false;
            return p.Substring(1).Split('/').All(c => c.Length > 0 && c != "." && c != "..");
        }

        public static string Write(object o)
        {
            var p = o as string;
            if (!Plain(p) || !WriteRoots.Any(r => Under(p, r))) throw new OpException("path-refused", global::CcsBackup.L10n.Msg.T("workbench.console_path.not_a_place_this_program_may", "value", Show(p)));
            return p;
        }

        public static string Read(object o)
        {
            var p = o as string;
            if (!Plain(p) || !(ReadRoots.Any(r => Under(p, r)) || ReadExact.Contains(p))) throw new OpException("path-refused", global::CcsBackup.L10n.Msg.T("workbench.console_path.not_a_place_this_program_may_read", "value", Show(p)));
            return p;
        }

        public static string Parent(string p) { var i = p.LastIndexOf('/'); return i <= 0 ? "/" : p.Substring(0, i); }
        public static string RootOf(string p) => WriteRoots.FirstOrDefault(r => Under(p, r));
        public static string Q(string p) => "'" + p + "'";   // safe: Plain() admits no quote, space or shell character
        static string Show(string p) => p == null ? "(none)" : p.Length > 80 ? p.Substring(0, 80) + "..." : p;
    }
}
