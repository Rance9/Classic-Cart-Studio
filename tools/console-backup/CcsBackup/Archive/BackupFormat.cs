// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The console backup file (FORMAT.md): one standard ZIP per backup, schema ccs-console-backup/1. Member names are fixed (Allowed); each
// member has one role: "restore" (the authoritative bytes a restore puts back), "recovery" (the genuine original kernel, standalone),
// "reference" (the physical NAND image, the bootloaders and the partition table: kept, never written), "inventory" (the data
// partition's file list, read on the PC), "export" (a convenience .ccs package of the console's Classic Cart Studio HOME), "text"
// (README.txt) and "repair" (the repair map: repair/descriptor.json first and repair/chunk-map.json near the end, in backups made since
// they were added; older backups without them stay valid). The manifest, ccs-console-backup.json, is the last member and lists every
// other member with its size and hashes.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CcsBackup.Archive
{
    public static class BackupFormat
    {
        public const string Format = "classic-cart-studio-console-backup";
        public const string Schema = "ccs-console-backup/1";
        public const string ManifestName = "ccs-console-backup.json";
        public const string ReadmeName = "README.txt";
        public const string InventoryName = "inventory/data-files.json";
        public const string ExportName = "CCS/Console-HOME.ccs";
        public const string OriginalKernelName = "recovery/original-kernel.img";
        public const string DescriptorName = "repair/descriptor.json", ChunkMapName = "repair/chunk-map.json";
        public const string Extension = ".zip", Partial = ".zip.partial";
        public static string ScopeText => global::CcsBackup.L10n.Msg.T("workbench.backup_format.backs_up_your_console_s_built");

        static readonly Regex AllowedRe = new Regex(@"^(README\.txt|ccs-console-backup\.json|restore/(boot2-active|boot2-slot68|nand[a-f])\.img|recovery/original-kernel\.img|reference/(boot0\.bin|boot1\.bin|nand-logical-head\.bin|nand-physical\.bin|partition-table\.txt)|inventory/data-files\.json|CCS/Console-HOME\.ccs|repair/(descriptor|chunk-map)\.json)$", RegexOptions.CultureInvariant);
        public static bool Allowed(string name) => name != null && AllowedRe.IsMatch(name);

        /// <summary>console target -> member name and role</summary>
        public static (string name, string role) MemberFor(string target)
        {
            switch (target)
            {
                case "boot2": return ("restore/boot2-active.img", "restore");
                case "boot2-68": return ("restore/boot2-slot68.img", "restore");
                case "boot0": return ("reference/boot0.bin", "reference");
                case "boot1": return ("reference/boot1.bin", "reference");
                case "nand": return ("reference/nand-logical-head.bin", "reference");
                case "phy": return ("reference/nand-physical.bin", "reference");
                case "parttable": return ("reference/partition-table.txt", "reference");
            }
            if (Regex.IsMatch(target ?? "", "^nand[a-f]$")) return ("restore/" + target + ".img", "restore");
            throw new ArgumentException("no member for " + target);
        }

        /// <summary>the largest each member may expand to (resource limits before anything is read)</summary>
        public static long MaxSize(string name)
        {
            if (name == ManifestName) return 4L * 1000 * 1000;
            if (name == DescriptorName) return 1000L * 1000;
            if (name == ChunkMapName) return 4L * 1000 * 1000;
            if (name == ReadmeName) return 64L * 1000;
            if (name == InventoryName) return 64L * 1000 * 1000;
            if (name == ExportName) return 2L * 1000 * 1000 * 1000;
            if (name == "reference/partition-table.txt") return 64L * 1000;
            if (name.EndsWith("boot2-active.img") || name.EndsWith("boot2-slot68.img") || name == OriginalKernelName || name.EndsWith("boot0.bin") || name.EndsWith("boot1.bin")) return 32L * 1024 * 1024;
            if (name == "reference/nand-logical-head.bin") return 64L * 1024 * 1024;
            return 536870912L;   // a partition or the physical image: never more than the whole NAND
        }

        public const long MaxTotal = 3L * 1000 * 1000 * 1000;

        /// <summary>the backup file's name without its extension; model: the console's (null: the NES Classic)</summary>
        public static string FileStem(DateTime local, string consoleTag, bool simulated, Device.ConsoleModel model = null) =>
            (simulated ? "SIMULATED " : "") + (model ?? Device.ConsoleModels.Nes).BackupFilePrefix + local.ToString("yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture) + " (console " + consoleTag + ")";

        public static string Readme(Dictionary<string, object> m, bool repairMap = false)
        {
            var c = m.O("console"); var st = m.O("state");
            string Item(string folder, string text) => "  " + folder.PadRight(13) + text;   // the list's folder column, as aligned before
            var lines = new List<string>
            {
                global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_title", "simulated", m.B("simulated") ? "yes" : "no"),
                "",
                ScopeText,
                "",
                global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_made", "completed_utc", m.S("completed_utc")),
                global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_console", "model", c.S("model") ?? "NES Classic Edition", "tag", c.S("tag"), "region", c.S("region"), "oem_version", c.S("oem_version")),
                global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_state", "text", st.S("text")),
                global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_made_with", "name", m.O("tool").S("name"), "version", m.O("tool").S("version")),
                "",
                global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_what_this_file_is"),
            };
            lines.AddRange(global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_what_this_file_is_text").Split('\n').Select(l => "  " + l));
            lines.Add("");
            lines.Add(global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_what_is_inside"));
            lines.Add(Item("restore/", global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_inside_restore")));
            lines.Add(Item("recovery/", global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_inside_recovery", "original_kernel", st.B("original_kernel") ? "yes" : "no")));
            lines.Add(Item("reference/", global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_inside_reference")));
            lines.Add(Item("inventory/", global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_inside_inventory")));
            lines.Add(Item("CCS/", global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_inside_ccs")));
            if (repairMap) lines.Add(Item("repair/", global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_inside_repair")));
            lines.Add("  " + ManifestName + "   " + global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_inside_manifest"));
            lines.Add("");
            lines.AddRange(global::CcsBackup.L10n.Msg.T("workbench.backup_format.readme_unpacking").Split('\n'));
            return string.Join("\r\n", lines) + "\r\n";
        }
    }
}
