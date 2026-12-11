// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// What an owner's system image is (Console Composer's Browse for Firmware, a CCS Nucleus choice), read on the PC from the chosen file
// before anything is sent: a console system's root (SquashFS, .hsqs: the decrypted system part, as hakchi's own dump writes it), never
// a startup software (kernel) file. Its system and region are decided by the rules hakchi itself applies at every start (hakchi 3.9.3,
// etc/preinit.d/b0010_functions softwareCheck): /etc/clover makes it a Nintendo Classic system (NES, region USA); /etc/clover/boardtype
// "dp-shvc" makes it a Super NES one; "dp-hvcj" in /etc/issue a Famicom one; /etc/clover/REGION "JPN" or "EUR" its region;
// /usr/game/version a Mega Drive one (another console's hardware: refused here). The file is opened read-only; only the superblock and a
// few small named files are read (gzip or xz, SquashFs.cs).
using CcsBackup.Device;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CcsBackup.Engine
{
    public sealed class SystemImageInfo
    {
        public string Platform, Region, Board, Compression, Why, Version, RegionFile;   // Version, RegionFile: /etc/clover/VERSION and REGION as recorded (plain text only)
        public bool Ok => Why == null;
        public string Name => Platform == "snes" ? global::CcsBackup.L10n.Msg.T("workbench.system_image.snes_classic_system") : Platform == "hvcj" ? global::CcsBackup.L10n.Msg.T("workbench.system_image.famicom_mini_system") : global::CcsBackup.L10n.Msg.T("workbench.system_image.nes_classic_system");
        public string RegionName => Region == "jpn" ? global::CcsBackup.L10n.Msg.T("workbench.system_image.japan") : Region == "eur" ? global::CcsBackup.L10n.Msg.T("workbench.system_image.europe") : "USA";
        public string Text => Name + " (" + RegionName + ")";
        public string DefaultLabel => Platform == "snes" ? global::CcsBackup.L10n.Msg.T("workbench.system_image.my_snes_system") : Platform == "hvcj" ? global::CcsBackup.L10n.Msg.T("workbench.system_image.my_famicom_system") : global::CcsBackup.L10n.Msg.T("workbench.system_image.my_nes_system");
        public List<string> Notes = new List<string>();
        public JObj ToJson() => new JObj { { "platform", Platform }, { "region", Region }, { "board", Board }, { "compression", Compression }, { "version", Version }, { "region_file", RegionFile }, { "text", Ok ? Text : null } };
    }

    public static class SystemImage
    {
        const int Small = 4096;

        static string Cat(SquashFsReader fs, string path)
        {
            var b = fs.ReadFile(path, Small); if (b == null) return null;
            return Encoding.UTF8.GetString(b).TrimEnd('\n');   // as the shell's $(cat file): trailing newlines removed, nothing else
        }

        /// <summary>a recorded value shown as it is only when it is one short line of plain characters</summary>
        static string Plain(string s) => s != null && s.Length <= 60 && System.Text.RegularExpressions.Regex.IsMatch(s, "^[A-Za-z0-9._+-]+$") ? s : null;

        /// <summary>the chosen file read on the PC; Why is set (a phrase after "The chosen file ...") when it is not a system this console can start</summary>
        public static SystemImageInfo Identify(string file)
        {
            try { using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) return Identify(f); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return new SystemImageInfo { Why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.could_not_be_read", "error", ex.Message) }; }
        }

        public static SystemImageInfo Identify(Stream f)
        {
            var r = new SystemImageInfo();
            var head = new byte[8]; f.Position = 0; int got = 0; while (got < 8) { int n = f.Read(head, got, 8 - got); if (n <= 0) break; got += n; }
            if (got == 8 && Encoding.ASCII.GetString(head) == "ANDROID!") { r.Why = global::CcsBackup.L10n.Msg.T("workbench.system_image.is_a_startup_software_kernel_file"); return r; }
            SquashFsReader fs;
            try { fs = new SquashFsReader(f); }
            catch (InvalidDataException ex) { r.Why = global::CcsBackup.L10n.Msg.T("workbench.system_image.is_so_it_is_not_a", "error", ex.Message); return r; }
            r.Compression = fs.CompressionName;
            if (!fs.CanRead) { r.Why = global::CcsBackup.L10n.Msg.T("workbench.system_image.uses_a_compression_this_version_cannot", "compression_name", fs.CompressionName); return r; }
            try
            {
                var clover = fs.Find("/etc/clover");
                if (clover == null || clover.Type != 1)
                {
                    r.Why = fs.Find("/usr/game/version") != null ? global::CcsBackup.L10n.Msg.T("workbench.system_image.is_a_sega_mega_drive_genesis")
                        : global::CcsBackup.L10n.Msg.T("workbench.system_image.is_not_a_nintendo_classic_console");
                    return r;
                }
                if (fs.Find("/sbin/init") == null) { r.Why = global::CcsBackup.L10n.Msg.T("workbench.system_image.has_no_start_program_sbin_init"); return r; }
                r.Board = Cat(fs, "/etc/clover/boardtype");
                r.Platform = r.Board == "dp-shvc" ? "snes" : "nes";
                var issue = fs.ReadFile("/etc/issue", Small);
                if (issue != null && Encoding.UTF8.GetString(issue).Contains("dp-hvcj")) r.Platform = "hvcj";
                var region = Cat(fs, "/etc/clover/REGION");
                r.Region = region == "JPN" ? "jpn" : region == "EUR" ? "eur" : "usa";   // as hakchi: anything else (EUR_USA on a North American NES Classic) is usa
                r.RegionFile = Plain(region); r.Version = Plain(Cat(fs, "/etc/clover/VERSION"));
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException) { r.Why = global::CcsBackup.L10n.Msg.T("workbench.system_image.could_not_be_read_as_a", "error", ex.Message); return r; }
            r.Notes = NotesOn(r, ConsoleModels.Nes);
            return r;
        }

        /// <summary>what to know about starting this system on a console of the given model (the image starts with hakchi's kernel on that
        /// console, never with its own startup software): an SNES Classic system on an NES Classic needs the SNES Classic controller's extra
        /// buttons; an NES Classic and an SNES Classic system on one console keep their HOME menu saves apart, as hakchi swaps them at each
        /// start (softwareCheck); a system of the console's own kind needs no note</summary>
        public static List<string> NotesOn(SystemImageInfo r, ConsoleModel host)
        {
            var n = new List<string>(); if (r == null || !r.Ok) return n;
            bool hostSnes = host != null && host == ConsoleModels.Snes;
            if (r.Platform == "snes" && !hostSnes)
            {
                n.Add(global::CcsBackup.L10n.Msg.T("workbench.system_image.its_games_use_the_x_y"));
                n.Add(global::CcsBackup.L10n.Msg.T("workbench.system_image.hakchi_keeps_this_system_s_home"));
            }
            else if (r.Platform == "nes" && hostSnes)
                n.Add(global::CcsBackup.L10n.Msg.T("workbench.system_image.hakchi_keeps_this_system_s_home_menu_saves"));
            return n;
        }
    }
}
