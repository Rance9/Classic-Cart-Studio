/* The bridge's request contract (BRIDGE.md), checked before anything is read or changed: one JSON object with exactly the fields its
 * operation names, each of its type; a numbered request (id a whole number from 1); bytes as canonical base64 whose length is checked
 * before it is decoded. A request that is not exactly that is refused, never guessed at: a missing or broken payload is never an empty
 * write. An explicitly empty payload ("b64": "") is a valid empty file for put (the store's own rules still apply); an export is never empty.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
package com.classiccartstudio.game;

import java.util.Arrays;
import java.util.Base64;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Map;
import java.util.Set;

final class Bridge {
    static final int WRITE = 16 * 1024 * 1024;
    static final long EXCHANGE_MAX = 256L * 1024 * 1024 + 1024 * 1024;
    static final long MAX_ID = 9007199254740991L;   // the largest whole number a page's number keeps exactly
    private static final Map<String, Set<String>> FIELDS = new HashMap<>();
    static {
        f("open", "key"); f("limits"); f("list"); f("get", "p"); f("put", "p", "b64"); f("del", "p"); f("move", "p", "to");
        f("export", "b64"); f("imports"); f("import-read", "name"); f("quit");
    }
    private static void f(String op, String... names) { Set<String> s = new HashSet<>(Arrays.asList(names)); s.add("id"); s.add("op"); FIELDS.put(op, s); }
    static int b64Max(long bytes) { return (int) Math.min(Integer.MAX_VALUE - 64, 4 * ((bytes + 2) / 3)); }
    static final int MAX_CHARS = b64Max(EXCHANGE_MAX) + 4096;

    static final class Request {
        final long id; final String op; final Map<String, Object> q; byte[] bytes;
        Request(long id, String op, Map<String, Object> q) { this.id = id; this.op = op; this.q = q; }
        String str(String k) { return (String) q.get(k); }
    }
    /** a refusal that still names its request when the request's id could be read (0 otherwise: no page request waits for it). Its why is
     *  the key of its message in the message contract (locales/contract), shown by the app in its own words (GameActivity.text), or, for a
     *  request the page never sends, a plain text kept as it is */
    static final class Refused extends Exception {
        private static final long serialVersionUID = 1L;
        final String code; long id;
        Refused(String why, String code) { super(why); this.code = code; }
        Refused id(long v) { id = v; return this; }
    }
    static Refused malformed() { return new Refused("Not a request this app answers.", "request"); }

    @SuppressWarnings("unchecked")
    static Request parse(String json) throws Refused {
        Object v;
        try { v = Json.parse(json, MAX_CHARS); } catch (Json.Bad e) { throw malformed(); }
        if (!(v instanceof Map)) throw malformed();
        Map<String, Object> q = (Map<String, Object>) v;
        Object idv = q.get("id");
        if (!(idv instanceof Long) || (Long) idv < 1 || (Long) idv > MAX_ID) throw malformed();
        long id = (Long) idv;
        Object opv = q.get("op");
        if (!(opv instanceof String) || !FIELDS.containsKey(opv)) throw malformed().id(id);
        String op = (String) opv; Set<String> want = FIELDS.get(op);
        if (!q.keySet().equals(want)) throw malformed().id(id);   // exactly the fields this operation names: none missing, none extra
        for (String k : want) if (!k.equals("id") && !(q.get(k) instanceof String)) throw malformed().id(id);
        Request r = new Request(id, op, q);
        if (op.equals("put")) r.bytes = decode(r.str("b64"), WRITE, id, false);
        if (op.equals("export")) r.bytes = decode(r.str("b64"), EXCHANGE_MAX, id, true);
        return r;
    }
    /** canonical base64 of at most max bytes (its length checked before decoding) */
    static byte[] decode(String b64, long max, long id, boolean nonEmpty) throws Refused {
        if (b64.length() > b64Max(max)) throw new Refused("player.hosts_shared.save_too_large", "bounds").id(id);
        if (b64.length() % 4 != 0) throw malformed().id(id);
        byte[] b;
        try { b = Base64.getDecoder().decode(b64); } catch (IllegalArgumentException e) { throw malformed().id(id); }
        if (!Base64.getEncoder().encodeToString(b).equals(b64)) throw malformed().id(id);   // one spelling only
        if (b.length > max) throw new Refused("player.hosts_shared.save_too_large", "bounds").id(id);
        if (nonEmpty && b.length == 0) throw new Refused("player.phone.nothing_to_export", "bounds").id(id);
        return b;
    }

    static String ok(long id, Object value) { return Json.write(Json.obj("id", id, "ok", true, "value", value)); }
    static String refused(long id, String why, String code) { return Json.write(Json.obj("id", id, "ok", false, "why", why, "code", code)); }
    static String event(String name) { return Json.write(Json.obj("event", name)); }
}
