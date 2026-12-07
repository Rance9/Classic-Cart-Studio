/* A small strict JSON reader and writer for the shell's bridge (no Android or other library classes, so the same code runs in the app and
 * in the plain-Java checks). Reading accepts one JSON value and nothing after it; objects with repeated names, unpaired surrogates,
 * control characters in strings, leading zeros, and nesting deeper than 16 are refused. Numbers come back as Long when they are whole
 * and fit, otherwise as Double. Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
package com.classiccartstudio.game;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

final class Json {
    static final Object NULL = new Object() { @Override public String toString() { return "null"; } };
    static final class Bad extends Exception { private static final long serialVersionUID = 1L; Bad(String m) { super(m); } }
    private final String s; private int i = 0;
    private Json(String s) { this.s = s; }

    static Object parse(String text, int maxChars) throws Bad {
        if (text == null || text.length() > maxChars) throw new Bad("too long");
        Json j = new Json(text); j.ws(); Object v = j.value(0); j.ws(); if (j.i != text.length()) throw new Bad("trailing text"); return v;
    }
    private void ws() { while (i < s.length()) { char c = s.charAt(i); if (c == ' ' || c == '\t' || c == '\n' || c == '\r') i++; else break; } }
    private Object value(int depth) throws Bad {
        if (depth > 16) throw new Bad("too deep");
        if (i >= s.length()) throw new Bad("end");
        char c = s.charAt(i);
        if (c == '{') return object(depth);
        if (c == '[') return array(depth);
        if (c == '"') return string();
        if (s.startsWith("true", i)) { i += 4; return Boolean.TRUE; }
        if (s.startsWith("false", i)) { i += 5; return Boolean.FALSE; }
        if (s.startsWith("null", i)) { i += 4; return NULL; }
        return number();
    }
    private Map<String, Object> object(int depth) throws Bad {
        Map<String, Object> m = new LinkedHashMap<>(); i++; ws();
        if (i < s.length() && s.charAt(i) == '}') { i++; return m; }
        while (true) {
            ws(); if (i >= s.length() || s.charAt(i) != '"') throw new Bad("name");
            String k = string(); ws(); if (i >= s.length() || s.charAt(i) != ':') throw new Bad("colon"); i++; ws();
            if (m.containsKey(k)) throw new Bad("repeated name");
            m.put(k, value(depth + 1)); ws();
            if (i >= s.length()) throw new Bad("end");
            char c = s.charAt(i++); if (c == '}') return m; if (c != ',') throw new Bad("comma");
        }
    }
    private List<Object> array(int depth) throws Bad {
        List<Object> a = new ArrayList<>(); i++; ws();
        if (i < s.length() && s.charAt(i) == ']') { i++; return a; }
        while (true) {
            ws(); a.add(value(depth + 1)); ws();
            if (i >= s.length()) throw new Bad("end");
            char c = s.charAt(i++); if (c == ']') return a; if (c != ',') throw new Bad("comma");
        }
    }
    private String string() throws Bad {
        StringBuilder b = new StringBuilder(); i++;
        while (true) {
            if (i >= s.length()) throw new Bad("end of string");
            char c = s.charAt(i++);
            if (c == '"') break;
            if (c < 0x20) throw new Bad("control character");
            if (c == '\\') {
                if (i >= s.length()) throw new Bad("escape");
                char e = s.charAt(i++);
                switch (e) {
                    case '"': b.append('"'); break; case '\\': b.append('\\'); break; case '/': b.append('/'); break;
                    case 'b': b.append('\b'); break; case 'f': b.append('\f'); break; case 'n': b.append('\n'); break;
                    case 'r': b.append('\r'); break; case 't': b.append('\t'); break;
                    case 'u': { if (i + 4 > s.length()) throw new Bad("escape"); int v;
                        try { v = Integer.parseInt(s.substring(i, i + 4), 16); } catch (NumberFormatException x) { throw new Bad("escape"); }
                        i += 4; b.append((char) v); break; }
                    default: throw new Bad("escape");
                }
            } else b.append(c);
        }
        String out = b.toString();
        for (int k = 0; k < out.length(); k++) { char c = out.charAt(k);   // surrogates must pair
            if (Character.isHighSurrogate(c)) { if (k + 1 >= out.length() || !Character.isLowSurrogate(out.charAt(k + 1))) throw new Bad("surrogate"); k++; }
            else if (Character.isLowSurrogate(c)) throw new Bad("surrogate"); }
        return out;
    }
    private Object number() throws Bad {
        int a = i; if (i < s.length() && s.charAt(i) == '-') i++;
        if (i >= s.length()) throw new Bad("number");
        if (s.charAt(i) == '0') { i++; } else if (s.charAt(i) >= '1' && s.charAt(i) <= '9') { while (i < s.length() && Character.isDigit(s.charAt(i))) i++; } else throw new Bad("number");
        boolean whole = true;
        if (i < s.length() && s.charAt(i) == '.') { whole = false; i++; int d = i; while (i < s.length() && Character.isDigit(s.charAt(i))) i++; if (i == d) throw new Bad("number"); }
        if (i < s.length() && (s.charAt(i) == 'e' || s.charAt(i) == 'E')) { whole = false; i++; if (i < s.length() && (s.charAt(i) == '+' || s.charAt(i) == '-')) i++; int d = i; while (i < s.length() && Character.isDigit(s.charAt(i))) i++; if (i == d) throw new Bad("number"); }
        String t = s.substring(a, i);
        if (whole && t.length() <= 18) return Long.parseLong(t);
        try { return Double.parseDouble(t); } catch (NumberFormatException x) { throw new Bad("number"); }
    }

    // ---- writing ----
    static String write(Object v) { StringBuilder b = new StringBuilder(); put(b, v); return b.toString(); }
    @SuppressWarnings("unchecked")
    private static void put(StringBuilder b, Object v) {
        if (v == null || v == NULL) b.append("null");
        else if (v instanceof String) quote(b, (String) v);
        else if (v instanceof Boolean || v instanceof Integer || v instanceof Long) b.append(v.toString());
        else if (v instanceof Map) { b.append('{'); boolean first = true;
            for (Map.Entry<String, Object> e : ((Map<String, Object>) v).entrySet()) { if (!first) b.append(','); first = false; quote(b, e.getKey()); b.append(':'); put(b, e.getValue()); }
            b.append('}'); }
        else if (v instanceof List) { b.append('['); boolean first = true; for (Object o : (List<Object>) v) { if (!first) b.append(','); first = false; put(b, o); } b.append(']'); }
        else throw new IllegalArgumentException("not a JSON value");
    }
    private static void quote(StringBuilder b, String s) {
        b.append('"');
        for (int k = 0; k < s.length(); k++) { char c = s.charAt(k);
            if (c == '"') b.append("\\\""); else if (c == '\\') b.append("\\\\");
            else if (c < 0x20 || c == 0x2028 || c == 0x2029) b.append(String.format("\\u%04x", (int) c)); else b.append(c); }
        b.append('"');
    }
    /** an object from name, value, name, value... in that order */
    static Map<String, Object> obj(Object... kv) { Map<String, Object> m = new LinkedHashMap<>(); for (int k = 0; k + 1 < kv.length; k += 2) m.put((String) kv[k], kv[k + 1]); return m; }
}
