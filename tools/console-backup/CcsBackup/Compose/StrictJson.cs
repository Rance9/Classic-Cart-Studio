// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// A strict JSON reader for files other people send (Console Composer's formats). RFC 8259 only: no comments, trailing commas, NaN or
// single quotes; strict UTF-8 without a byte order mark; bounded bytes, depth, values and string length; a member name that repeats in
// one object (also when it differs only in case) is refused, so two readers can never see two different values. Objects come back as
// JObj in file order (Json.Write writes them back in that order), arrays as List<object>, numbers as long (whole numbers) or decimal
// (anything else, with its written scale), so data this program does not understand survives a round trip unchanged.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CcsBackup.Compose
{
    public sealed class JsonLimits
    {
        public int MaxBytes = 1000000, MaxDepth = 24, MaxValues = 100000, MaxString = 100000;
        public static JsonLimits Document => new JsonLimits();
    }

    public static class StrictJson
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public static JObj ParseObject(byte[] utf8, JsonLimits lim, string what)
        {
            var v = Parse(utf8, lim, what);
            return v as JObj ?? throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_not_a_json_object", "what", what));
        }

        public static object Parse(byte[] utf8, JsonLimits lim, string what)
        {
            lim = lim ?? JsonLimits.Document;
            if (utf8 == null) throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_missing", "what", what));
            if (utf8.Length > lim.MaxBytes) throw new ComposeException("json.size", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_larger_than", "what", what, "size", Units.Size(lim.MaxBytes)));
            if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF) throw new ComposeException("json.encoding", global::CcsBackup.L10n.Msg.T("workbench.strict_json.starts_with_a_byte_order_mark", "what", what));
            string text;
            try { text = Utf8.GetString(utf8); }
            catch (ArgumentException) { throw new ComposeException("json.encoding", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_not_valid_utf_8_text", "what", what)); }
            var p = new P { s = text, lim = lim, what = what };
            p.Ws(); var v = p.Value(0); p.Ws();
            if (p.i != text.Length) throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_text_after_its_end_at", "what", p.what, "position", p.i.ToString()));
            return v;
        }

        sealed class P
        {
            public string s, what; public int i, values; public JsonLimits lim;
            public ComposeException Err(string code, string m) => new ComposeException(code, what + " " + m + " (at character " + i + ")");
            public void Ws() { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r')) i++; }
            char Peek() => i < s.Length ? s[i] : '\0';

            public object Value(int depth)
            {
                if (++values > lim.MaxValues) throw new ComposeException("json.size", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_more_than_values_at_character", "what", what, "max_values", lim.MaxValues.ToString(), "position", i.ToString()));
                char c = Peek();
                switch (c)
                {
                    case '{': return Object(depth + 1);
                    case '[': return Array(depth + 1);
                    case '"': return Str();
                    case 't': Lit("true"); return true;
                    case 'f': Lit("false"); return false;
                    case 'n': Lit("null"); return null;
                    default: if (c == '-' || c >= '0' && c <= '9') return Number(); throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_not_valid_json_at_character", "what", what, "position", i.ToString()));
                }
            }

            void Lit(string w) { if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_not_valid_json_at_character", "what", what, "position", i.ToString())); i += w.Length; }

            JObj Object(int depth)
            {
                if (depth > lim.MaxDepth) throw new ComposeException("json.depth", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_nested_more_than_levels_deep", "what", what, "max_depth", lim.MaxDepth.ToString(), "position", i.ToString()));
                i++; var o = new JObj(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Ws(); if (Peek() == '}') { i++; return o; }
                while (true)
                {
                    Ws(); if (Peek() != '"') throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_an_object_member_without_a", "what", what, "position", i.ToString()));
                    var k = Str();
                    if (!seen.Add(k)) throw new ComposeException("json.duplicate", global::CcsBackup.L10n.Msg.T("workbench.strict_json.names_the_member_twice_in_one", "what", what, "member", Display.Line(k, 40), "position", i.ToString()));
                    Ws(); if (Peek() != ':') throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_missing_a_at_character", "what", what, "position", i.ToString())); i++;
                    Ws(); o.Add(k, Value(depth)); Ws();
                    if (Peek() == ',') { i++; continue; }
                    if (Peek() == '}') { i++; return o; }
                    throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_missing_a_or_at_character", "what", what, "close_brace", "}", "position", i.ToString()));
                }
            }

            List<object> Array(int depth)
            {
                if (depth > lim.MaxDepth) throw new ComposeException("json.depth", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_nested_more_than_levels_deep", "what", what, "max_depth", lim.MaxDepth.ToString(), "position", i.ToString()));
                i++; var a = new List<object>();
                Ws(); if (Peek() == ']') { i++; return a; }
                while (true)
                {
                    Ws(); a.Add(Value(depth)); Ws();
                    if (Peek() == ',') { i++; continue; }
                    if (Peek() == ']') { i++; return a; }
                    throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.is_missing_a_or_at_character_2", "what", what, "position", i.ToString()));
                }
            }

            string Str()
            {
                i++; var sb = new StringBuilder();
                while (true)
                {
                    if (i >= s.Length) throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_text_that_never_ends_at", "what", what, "position", i.ToString()));
                    char c = s[i++];
                    if (c == '"') break;
                    if (c < 0x20) throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_a_control_character_inside_text", "what", what, "position", i.ToString()));
                    if (c == '\\')
                    {
                        if (i >= s.Length) throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_text_that_never_ends_at", "what", what, "position", i.ToString()));
                        char e = s[i++];
                        switch (e)
                        {
                            case '"': sb.Append('"'); break; case '\\': sb.Append('\\'); break; case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break; case 'f': sb.Append('\f'); break; case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break; case 't': sb.Append('\t'); break;
                            case 'u':
                                if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int u)) throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_a_broken_u_escape_at", "what", what, "position", i.ToString()));
                                i += 4; sb.Append((char)u); break;
                            default: throw new ComposeException("json.syntax", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_an_unknown_escape_at_character", "what", what, "position", i.ToString()));
                        }
                    }
                    else sb.Append(c);
                    if (sb.Length > lim.MaxString) throw new ComposeException("json.size", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_text_longer_than_characters_at", "what", what, "max_string", lim.MaxString.ToString(), "position", i.ToString()));
                }
                var r = sb.ToString();
                for (int k = 0; k < r.Length; k++)   // escapes can spell an unpaired surrogate: refused (the text could not be written back)
                {
                    if (char.IsHighSurrogate(r[k])) { if (k + 1 < r.Length && char.IsLowSurrogate(r[k + 1])) { k++; continue; } throw new ComposeException("json.encoding", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_a_broken_character_at_character", "what", what, "position", i.ToString())); }
                    if (char.IsLowSurrogate(r[k])) throw new ComposeException("json.encoding", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_a_broken_character_at_character", "what", what, "position", i.ToString()));
                }
                return r;
            }

            object Number()
            {
                int st = i;
                if (Peek() == '-') i++;
                if (Peek() == '0') i++;
                else if (Peek() >= '1' && Peek() <= '9') while (Peek() >= '0' && Peek() <= '9') i++;
                else throw new ComposeException("json.number", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_a_broken_number_at_character", "what", what, "position", i.ToString()));
                bool whole = true;
                if (Peek() == '.') { whole = false; i++; if (!(Peek() >= '0' && Peek() <= '9')) throw new ComposeException("json.number", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_a_broken_number_at_character", "what", what, "position", i.ToString())); while (Peek() >= '0' && Peek() <= '9') i++; }
                if (Peek() == 'e' || Peek() == 'E')
                {
                    whole = false; i++; if (Peek() == '+' || Peek() == '-') i++;
                    if (!(Peek() >= '0' && Peek() <= '9')) throw new ComposeException("json.number", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_a_broken_number_at_character", "what", what, "position", i.ToString()));
                    while (Peek() >= '0' && Peek() <= '9') i++;
                }
                var t = s.Substring(st, i - st);
                if (t.Length > 40) throw new ComposeException("json.number", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_a_number_with_too_many", "what", what, "position", i.ToString()));
                if (whole && long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long l)) return l;
                if (decimal.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal d)) return d;
                throw new ComposeException("json.number", global::CcsBackup.L10n.Msg.T("workbench.strict_json.has_a_number_outside_the_supported", "what", what, "position", i.ToString()));
            }
        }

        /// <summary>the same JSON value (objects: the same members with the same values, in the same order)</summary>
        public static bool Same(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a is JObj oa && b is JObj ob)
            {
                var la = oa.ToList(); var lb = ob.ToList();
                if (la.Count != lb.Count) return false;
                for (int k = 0; k < la.Count; k++) if (la[k].Key != lb[k].Key || !Same(la[k].Value, lb[k].Value)) return false;
                return true;
            }
            if (a is List<object> xa && b is List<object> xb) return xa.Count == xb.Count && xa.Zip(xb, Same).All(x => x);
            if (a is string || b is string) return a is string sa && b is string sb && sa == sb;
            if (a is bool || b is bool) return a is bool ba && b is bool bb && ba == bb;
            if ((a is long || a is decimal) && (b is long || b is decimal)) return Convert.ToDecimal(a, CultureInfo.InvariantCulture) == Convert.ToDecimal(b, CultureInfo.InvariantCulture);
            return false;
        }

        public static object Clone(object v)
        {
            switch (v)
            {
                case JObj o: { var n = new JObj(); foreach (var kv in o) n.Add(kv.Key, Clone(kv.Value)); return n; }
                case List<object> a: return a.Select(Clone).ToList();
                default: return v;
            }
        }
    }
}
