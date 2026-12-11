// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The NES Classic's own battery saves: recognizing one, and converting between it and the raw battery memory Classic
// Cart Studio's game player keeps as cart.sav. Written from documented format facts, not from any other
// converter's code. The one implementation: the Backup Browser and Expert's save drop both call this.
//   Inspect         what a file is (a stock battery save, a suspend point, a Classic Cart Studio saved state, empty, damaged, unknown),
//                   with the check value, its letter case, the payload length and where the save data ends; never a guess
//   ConvertToRaw    stock -> raw, only for an exact game with a battery size in BatteryTable, and only removing zero padding after it
//   ConvertToStock  raw -> stock, only with the exact size, and the wrapper's padding length and letter case confirmed for that game (or,
//                   as a trial, taken from that console's own file for the same game)
// Nothing here changes its input (every output is a new array), reads or writes a file, or talks to a console. Unknown cases are
// refused with a reason; there is no "convert anyway".
using CcsBackup.Compose;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsBackup.Saves
{
    /// <summary>where a save came from (shown with every inspection and conversion)</summary>
    public sealed class SaveSource
    {
        public string Name;            // the file name, e.g. save.sram
        public string Path;            // where it was, e.g. /var/lib/clover/profiles/0/CLV-P-NAANE/save.sram (in a backup: its path there)
        public string ConsoleCode;     // the stock game's code from that path (CLV-P-NAANE), when there is one
        public string Title;           // a display name only; never identity
        public DateTime? ModifiedUtc;  // the save's own date (its file time where it was found)
        public string Origin;          // e.g. "console backup 20261114-173512-1a2b3c4d" or "a file chosen on this computer"
        public JObj ToJson() => new JObj { { "name", Name }, { "path", Path }, { "console_code", ConsoleCode }, { "title", Title }, { "modified_utc", Iso(ModifiedUtc) }, { "origin", Origin } };
        internal static string Iso(DateTime? t) => t.HasValue ? Utc(t.Value).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) : null;
        /// <summary>a save date as UTC: a date of unspecified kind is taken as UTC already (save dates are never local times)</summary>
        internal static DateTime Utc(DateTime t) => t.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(t, DateTimeKind.Utc) : t.ToUniversalTime();

        static readonly Regex CodeRe = new Regex("^CLV-[A-Z]-[A-Z0-9]{5}$");
        /// <summary>a source for a file found at a console path; the console code is taken from the path's game folder when it has that form</summary>
        public static SaveSource FromConsolePath(string path, DateTime? modifiedUtc, string origin)
        {
            var parts = (path ?? "").Split('/').Where(p => p.Length > 0).ToList();
            var code = parts.Count >= 2 && CodeRe.IsMatch(parts[parts.Count - 2]) ? parts[parts.Count - 2] : null;
            return new SaveSource { Name = parts.LastOrDefault(), Path = path, ConsoleCode = code, ModifiedUtc = modifiedUtc, Origin = origin };
        }
    }

    /// <summary>the exact game a save belongs to. ContentSha256 is the SHA-256 of the game file's content after its 16-byte iNES header
    /// (and trainer), as Classic Cart Studio identifies every game (tools/companion/CCS-FORMAT.md); it must come from the actual game
    /// file, never from a title or a code.</summary>
    public sealed class GameIdentity
    {
        public string GameSystem = "nes";
        public string ConsoleCode;     // the stock game's code, for a save from the console's own games
        public string ContentSha256;
        public string Title;
        public string IdentitySource;  // how ContentSha256 was established, e.g. "the console's game file in this backup"
        public JObj ToJson() => new JObj { { "game_system", GameSystem }, { "console_code", ConsoleCode }, { "content_sha256", ContentSha256 }, { "title", Title }, { "identity_source", IdentitySource } };
    }

    /// <summary>the stock battery-save wrapper as documented, with what is verified, believed and unknown</summary>
    public static class StockWrapper
    {
        public const string Id = "nes-classic-stock-battery";   // the registry's save-adapter
        public const int Version = 1;
        public const string Schema = "ccs-stock-save-wrapper/1";
        public const int DigestChars = 40;
        public static readonly IReadOnlyList<string> BatteryNames = new[] { "save.sram", "cartridge.sram" };

        public static JObj Describe() => new JObj
        {
            { "schema", Schema }, { "id", Id }, { "version", Version },
            { "layout", new object[]
                {
                    new JObj { { "field", global::CcsBackup.L10n.Msg.T("workbench.stock_save.check_value") }, { "offset", 0 }, { "bytes", DigestChars }, { "content", global::CcsBackup.L10n.Msg.T("workbench.stock_save.sha_1_of_the_payload_every") }, { "status", "believed" },
                               { "unknown", global::CcsBackup.L10n.Msg.T("workbench.stock_save.letter_case_on_a_real_console") } },
                    new JObj { { "field", "payload" }, { "offset", DigestChars }, { "bytes", global::CcsBackup.L10n.Msg.T("workbench.stock_save.rest_of_the_file") }, { "content", global::CcsBackup.L10n.Msg.T("workbench.stock_save.game_s_battery_memory_then_zero") }, { "status", "believed" },
                               { "unknown", global::CcsBackup.L10n.Msg.T("workbench.stock_save.payload_length_for_each_game_and") } },
                    new JObj { { "field", global::CcsBackup.L10n.Msg.T("workbench.stock_save.anything_after_the_payload") }, { "status", "unknown" }, { "content", global::CcsBackup.L10n.Msg.T("workbench.stock_save.none_is_expected_a_file_with") } },
                } },
            { "file_names", new JObj { { "save.sram", global::CcsBackup.L10n.Msg.T("workbench.stock_save.believed_to_be_the_nes_classic") }, { "cartridge.sram", global::CcsBackup.L10n.Msg.T("workbench.stock_save.recognized_by_hakchi2_ce_3_9") } } },
            { "place", "/var/lib/clover/profiles/0/<game code>/ (verified: Hakchi2 CE 3.9.3 game entries); the data storage holds it as /clover/profiles/0/<game code>/" },
            { "not_battery_saves", global::CcsBackup.L10n.Msg.T("workbench.stock_save.suspend_points_suspendpoint1_4_folders_and") },
            { "evidence", global::CcsBackup.L10n.Msg.T("workbench.stock_save.no_real_nes_classic_save_has") },
        };
    }

    public sealed class StockSaveInspection
    {
        /// <summary>stock-battery | suspend-point | ccs-state | empty | not-recognized | damaged</summary>
        public string Kind, Code, Text;
        public bool Recognized => Kind == "stock-battery";
        public SaveSource Source;
        public long SourceBytes; public string SourceSha256;
        public string Digest, DigestCase;     // DigestCase: lower | upper | digits-only
        public long PayloadBytes = -1, UsedBytes = -1;   // UsedBytes: the payload up to and including its last non-zero byte
        public bool NameKnown;                // the file name is one the stock software is believed or known to use
        public JObj ToJson() => new JObj
        {
            { "kind", Kind }, { "code", Code }, { "text", Text }, { "wrapper", StockWrapper.Id + "/" + StockWrapper.Version }, { "source", Source?.ToJson() },
            { "source_bytes", SourceBytes }, { "source_sha256", SourceSha256 }, { "check_value", Digest }, { "check_value_case", DigestCase },
            { "payload_bytes", PayloadBytes }, { "used_bytes", UsedBytes }, { "name_known", NameKnown },
        };
    }

    public sealed class SaveConversion
    {
        public bool Ok; public string Code, Text;
        public string Direction;              // to-raw | to-stock
        public byte[] Output; public string OutputName, OutputSha256;
        public bool Confirmed;                // the game's entry is confirmed by real-console gameplay in both directions
        public bool Trial;                    // a comparison copy (W02): exported only; never imported into saves or written to a console
        public bool Synthetic;                // made from a synthetic test entry: never for a console
        public BatteryEntry Entry;
        public JObj Report;                   // ccs-save-conversion/1: source game, core, dates, the conversion and the output
        /// <summary>may go into a save store through SaveImport (a confirmed conversion, or a synthetic one in tests); never a trial</summary>
        public bool Importable => Ok && !Trial && (Confirmed || Synthetic);
        /// <summary>may be written to a console (with that write's own approval): only a confirmed conversion</summary>
        public bool ForConsole => Ok && Confirmed && !Trial && !Synthetic;
    }

    public static class StockSave
    {
        public const string ReportSchema = "ccs-save-conversion/1";
        static readonly byte[] CcsStateMagic = Encoding.ASCII.GetBytes("CCSSTATE");
        static readonly Regex SuspendDir = new Regex("^suspendpoint[0-9]+$", RegexOptions.IgnoreCase), StateFile = new Regex("\\.(state|ccsstate)$", RegexOptions.IgnoreCase), Hex64 = new Regex("^[0-9a-f]{64}$");

        static string Sha256(byte[] b) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(b)); }
        static string Sha1Hex(byte[] b, int off, int n) { using (var h = SHA1.Create()) return Hex.Of(h.ComputeHash(b, off, n)); }
        static bool StartsWith(byte[] b, byte[] m) { if (b.Length < m.Length) return false; for (int i = 0; i < m.Length; i++) if (b[i] != m[i]) return false; return true; }

        /// <summary>a suspend point by where it was found: a suspendpointN folder, or an N.state / .ccsstate file</summary>
        public static bool IsSuspendPointPath(string path)
        {
            var parts = (path ?? "").Replace('\\', '/').Split('/').Where(p => p.Length > 0).ToList();
            return parts.Any(p => SuspendDir.IsMatch(p)) || (parts.Count > 0 && StateFile.IsMatch(parts[parts.Count - 1]));
        }

        static StockSaveInspection Not(StockSaveInspection r, string kind, string code, string text) { r.Kind = kind; r.Code = code; r.Text = text; return r; }

        public static StockSaveInspection Inspect(byte[] bytes, SaveSource source = null)
        {
            var r = new StockSaveInspection { Source = source, SourceBytes = bytes?.LongLength ?? 0, SourceSha256 = bytes == null ? null : Sha256(bytes) };
            var name = source?.Name ?? (source?.Path ?? "").Split('/').LastOrDefault();
            r.NameKnown = name != null && StockWrapper.BatteryNames.Contains(name);
            if (IsSuspendPointPath(source?.Path) || IsSuspendPointPath(source?.Name))
                return Not(r, "suspend-point", "suspend-point", global::CcsBackup.L10n.Msg.T("workbench.stock_save.this_file_belongs_to_a_suspend"));
            if (bytes == null || bytes.Length == 0) return Not(r, "empty", "empty", global::CcsBackup.L10n.Msg.T("workbench.stock_save.file_is_empty_so_there_is"));
            if (StartsWith(bytes, CcsStateMagic)) return Not(r, "ccs-state", "ccs-state", global::CcsBackup.L10n.Msg.T("workbench.stock_save.this_is_a_classic_cart_studio"));
            if (bytes.Length <= StockWrapper.DigestChars) return Not(r, "not-recognized", "too-short", global::CcsBackup.L10n.Msg.T("workbench.stock_save.file_is_too_short_to_hold"));
            bool lower = true, upper = true, digits = true;
            for (int i = 0; i < StockWrapper.DigestChars; i++)
            {
                var c = bytes[i];
                bool d = c >= '0' && c <= '9', l = c >= 'a' && c <= 'f', u = c >= 'A' && c <= 'F';
                if (!(d || l)) lower = false; if (!(d || u)) upper = false; if (!d) digits = false;
            }
            if (!lower && !upper) return Not(r, "not-recognized", "no-check-value", global::CcsBackup.L10n.Msg.T("workbench.stock_save.file_does_not_start_with_the"));
            r.Digest = Encoding.ASCII.GetString(bytes, 0, StockWrapper.DigestChars);
            r.DigestCase = digits ? "digits-only" : lower ? "lower" : "upper";
            int n = bytes.Length - StockWrapper.DigestChars;
            if (Sha1Hex(bytes, StockWrapper.DigestChars, n) != r.Digest.ToLowerInvariant())
                return Not(r, "damaged", "check-value-mismatch", global::CcsBackup.L10n.Msg.T("workbench.stock_save.file_s_check_value_does_not"));
            r.PayloadBytes = n;
            int last = bytes.Length - 1; while (last >= StockWrapper.DigestChars && bytes[last] == 0) last--;
            r.UsedBytes = last + 1 - StockWrapper.DigestChars;
            r.Kind = "stock-battery"; r.Code = "ok"; r.Text = global::CcsBackup.L10n.Msg.T("workbench.stock_save.battery_save_in_the_nes_classic", "bytes", n);
            return r;
        }

        /// <summary>a refusal whose whole message (with "The original is unchanged.") the caller gives</summary>
        static SaveConversion Refused(SaveConversion c, string code, string text) { c.Ok = false; c.Code = code; c.Text = text; c.Output = null; return c; }
        static SaveConversion Refuse(SaveConversion c, string code, string text) { c.Ok = false; c.Code = code; c.Text = global::CcsBackup.L10n.Msg.T("workbench.stock_save.original_is_unchanged", "text", text); c.Output = null; return c; }

        /// <summary>the checks both directions share: the system is supported, the game is exact and it is the entry's game</summary>
        static bool GameChecks(SaveConversion c, GameIdentity game, BatteryEntry entry)
        {
            if (game == null || !Capabilities.Allowed("game-system", game.GameSystem) || !Capabilities.Allowed("capability", "nes-stock-save-conversion") || !Capabilities.Allowed("save-adapter", StockWrapper.Id))
            { Refused(c, "unsupported-system", global::CcsBackup.L10n.Msg.T("workbench.stock_save.saves_of_this_game_system_are")); return false; }
            if (game.ContentSha256 == null || !Hex64.IsMatch(game.ContentSha256))
            { Refused(c, "no-game-file", global::CcsBackup.L10n.Msg.T("workbench.stock_save.exact_game_file_this_save_belongs")); return false; }
            if (entry == null)
            { Refused(c, "no-battery-size", global::CcsBackup.L10n.Msg.T("workbench.stock_save.there_is_no_recorded_battery_size")); return false; }
            if (entry.ConsoleCode != null && game.ConsoleCode != null && entry.ConsoleCode != game.ConsoleCode)
            { Refused(c, "wrong-game", global::CcsBackup.L10n.Msg.T("workbench.stock_save.this_save_belongs_to_a_different", "console_code", game.ConsoleCode, "console_code_2", entry.ConsoleCode)); return false; }
            if (entry.ContentSha256 != null && entry.ContentSha256 != game.ContentSha256)
            { Refused(c, "wrong-game", global::CcsBackup.L10n.Msg.T("workbench.stock_save.game_file_is_not_the_exact")); return false; }
            if (entry.ContentSha256 == null && (entry.ConsoleCode == null || game.ConsoleCode != entry.ConsoleCode))
            { Refused(c, "wrong-game", global::CcsBackup.L10n.Msg.T("workbench.stock_save.this_save_s_game_could_not")); return false; }
            if (entry.RawBytes <= 0 || entry.RawBytes > 1 << 20)
            { Refused(c, "no-battery-size", global::CcsBackup.L10n.Msg.T("workbench.stock_save.recorded_battery_size_for_this_game")); return false; }
            c.Entry = entry;
            c.Synthetic = entry.Status == BatteryEntry.SyntheticTest;
            c.Confirmed = entry.Status == BatteryEntry.ConfirmedStatus && entry.ContentSha256 != null;
            c.Trial = !c.Confirmed && !c.Synthetic;   // a believed size, or the exact game file not recorded yet: comparison copies only
            return true;
        }

        /// <summary>stock -> raw (cart.sav): the payload's first entry.RawBytes bytes, when every byte after them is zero padding</summary>
        public static SaveConversion ConvertToRaw(byte[] stock, GameIdentity game, BatteryEntry entry, SaveSource source = null)
        {
            var c = new SaveConversion { Direction = "to-raw" };
            var insp = Inspect(stock, source);
            if (insp.Kind == "suspend-point" || insp.Kind == "ccs-state") return Refuse(c, insp.Code, insp.Text.Replace(" It is never converted into one.", ""));
            if (!GameChecks(c, game, entry)) return c;
            if (!insp.Recognized) return Refuse(c, insp.Code, insp.Text);
            if (source?.ConsoleCode != null && game.ConsoleCode != null && source.ConsoleCode != game.ConsoleCode) return Refused(c, "wrong-game", global::CcsBackup.L10n.Msg.T("workbench.stock_save.save_was_found_in_another_game", "console_code", source.ConsoleCode));
            long raw = entry.RawBytes;
            if (insp.PayloadBytes < raw) return Refused(c, "short", global::CcsBackup.L10n.Msg.T("workbench.stock_save.save_holds_bytes_fewer_than_this", "payload_bytes", insp.PayloadBytes, "raw", raw));
            if (entry.StockPayloadBytes.HasValue && insp.PayloadBytes != entry.StockPayloadBytes.Value) return Refused(c, "unexpected-length", global::CcsBackup.L10n.Msg.T("workbench.stock_save.save_s_length_is_not_the"));
            for (long i = StockWrapper.DigestChars + raw; i < stock.LongLength; i++)
                if (stock[i] != 0) return Refused(c, "nonzero-tail", global::CcsBackup.L10n.Msg.T("workbench.stock_save.bytes_after_the_game_s_battery"));
            var outb = new byte[raw]; Array.Copy(stock, StockWrapper.DigestChars, outb, 0, raw);
            c.Ok = true; c.Code = "ok"; c.Output = outb; c.OutputName = "cart.sav"; c.OutputSha256 = Sha256(outb);
            c.Text = L10n.Msg.T(c.Trial ? "workbench.saves.comparison_raw" : "workbench.saves.converted");
            c.Report = Report(c, insp, game, stock, null);
            return c;
        }

        /// <summary>raw (cart.sav) -> stock: exactly entry.RawBytes bytes, zero padding to the console's payload length, the check value in
        /// the console's letter case. The payload length and case come from a confirmed entry; for an entry not confirmed yet only from
        /// that console's own file for the same game (template), and the result is then a comparison copy.</summary>
        public static SaveConversion ConvertToStock(byte[] raw, GameIdentity game, BatteryEntry entry, SaveSource source = null, StockSaveInspection template = null)
        {
            var c = new SaveConversion { Direction = "to-stock" };
            if (raw == null || raw.Length == 0) return Refused(c, "empty", global::CcsBackup.L10n.Msg.T("workbench.stock_save.battery_save_is_empty_so_there"));
            if (StartsWith(raw, CcsStateMagic) || IsSuspendPointPath(source?.Path) || IsSuspendPointPath(source?.Name))
                return Refused(c, "ccs-state", global::CcsBackup.L10n.Msg.T("workbench.stock_save.this_is_a_saved_state_or"));
            if (!GameChecks(c, game, entry)) return c;
            if (raw.LongLength != entry.RawBytes) return Refused(c, "wrong-size", global::CcsBackup.L10n.Msg.T("workbench.stock_save.battery_save_holds_bytes_this_game", "raw_count", raw.LongLength, "raw_bytes", entry.RawBytes));
            long payload; string kase;
            if (template != null)
            {
                if (!template.Recognized) return Refused(c, "template-not-recognized", global::CcsBackup.L10n.Msg.T("workbench.stock_save.console_s_own_file_for_this"));
                if (template.Source?.ConsoleCode == null || template.Source.ConsoleCode != game.ConsoleCode) return Refused(c, "template-other-game", global::CcsBackup.L10n.Msg.T("workbench.stock_save.console_file_offered_as_the_model"));
                if (template.DigestCase == "digits-only") return Refused(c, "case-unknown", global::CcsBackup.L10n.Msg.T("workbench.stock_save.letter_case_of_the_console_s"));
                if (entry.StockPayloadBytes.HasValue && entry.StockPayloadBytes.Value != template.PayloadBytes) return Refused(c, "template-differs", global::CcsBackup.L10n.Msg.T("workbench.stock_save.console_s_own_file_for_this_game_has"));
                if (entry.DigestCase != null && entry.DigestCase != template.DigestCase) return Refused(c, "template-differs", global::CcsBackup.L10n.Msg.T("workbench.stock_save.console_s_own_file_for_this_game_writes"));
                payload = template.PayloadBytes; kase = template.DigestCase;
                if (!c.Confirmed && !c.Synthetic) c.Trial = true;
            }
            else
            {
                if (c.Trial || !entry.StockPayloadBytes.HasValue || entry.DigestCase == null)
                    return Refused(c, "not-confirmed", global::CcsBackup.L10n.Msg.T("workbench.stock_save.console_s_own_format_for_this"));
                payload = entry.StockPayloadBytes.Value; kase = entry.DigestCase;
            }
            if (kase != "lower" && kase != "upper") return Refused(c, "case-unknown", global::CcsBackup.L10n.Msg.T("workbench.stock_save.letter_case_of_the_console_s_check_value"));
            if (payload < raw.LongLength || payload > 1 << 20) return Refused(c, "unexpected-length", global::CcsBackup.L10n.Msg.T("workbench.stock_save.console_s_payload_length_for_this"));
            var body = new byte[payload]; Array.Copy(raw, body, raw.Length);
            var digest = Sha1Hex(body, 0, body.Length); if (kase == "upper") digest = digest.ToUpperInvariant();
            var outb = new byte[StockWrapper.DigestChars + payload];
            Encoding.ASCII.GetBytes(digest, 0, StockWrapper.DigestChars, outb, 0); Array.Copy(body, 0, outb, StockWrapper.DigestChars, payload);
            // the result is read back with the reverse conversion: it must give the same battery save, byte for byte
            var back = ConvertToRaw(outb, game, entry, new SaveSource { Name = "check", ConsoleCode = game.ConsoleCode });
            if (!back.Ok || !back.Output.SequenceEqual(raw)) return Refused(c, "self-check", global::CcsBackup.L10n.Msg.T("workbench.stock_save.converted_save_did_not_read_back"));
            c.Ok = true; c.Code = "ok"; c.Output = outb; c.OutputSha256 = Sha256(outb);
            c.OutputName = template?.Source?.Name ?? entry.StockFileName;
            c.Text = L10n.Msg.T(c.Trial ? "workbench.saves.comparison_console" : "workbench.saves.converted");
            c.Report = Report(c, Inspect(outb), game, raw, source);
            return c;
        }

        static JObj Report(SaveConversion c, StockSaveInspection stockSide, GameIdentity game, byte[] input, SaveSource rawSource)
        {
            var e = c.Entry; var core = Capabilities.Entry("core", e.Core ?? "fceumm");
            var src = c.Direction == "to-raw" ? stockSide.Source : rawSource;
            long padding = stockSide.PayloadBytes >= 0 ? stockSide.PayloadBytes - e.RawBytes : -1;
            var notes = new List<object>
            {
                global::CcsBackup.L10n.Msg.T("workbench.stock_save.original_file_is_unchanged_it_was", "sha256", Sha256(input)),
                L10n.Msg.T(c.Confirmed ? "workbench.saves.note_confirmed" : c.Synthetic ? "workbench.saves.note_synthetic" : "workbench.saves.note_comparison"),
                global::CcsBackup.L10n.Msg.T("workbench.stock_save.battery_save_is_the_game_s"),
            };
            return new JObj
            {
                { "schema", ReportSchema }, { "direction", c.Direction }, { "status", c.Confirmed ? "confirmed" : c.Synthetic ? "synthetic" : "trial" },
                { "source", new JObj { { "file", src?.ToJson() }, { "bytes", input.LongLength }, { "sha256", Sha256(input) }, { "kept", "unchanged" } } },
                { "game", game.ToJson() },
                { "core", new JObj { { "id", core?.Id }, { "pin", core?.Get("pin") }, { "battery_bytes", e.RawBytes } } },
                { "wrapper", new JObj { { "id", StockWrapper.Id }, { "version", StockWrapper.Version }, { "check_value", stockSide.Digest }, { "check_value_case", stockSide.DigestCase }, { "payload_bytes", stockSide.PayloadBytes }, { "padding_bytes", padding }, { "padding_all_zero", true } } },
                { "output", new JObj { { "name", c.OutputName }, { "bytes", c.Output.LongLength }, { "sha256", c.OutputSha256 } } },
                { "entry", e.ToJson() },
                { "notes", notes },
            };
        }
    }
}
