/* Which of the app's own files a request may have, and their types. Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
package com.classiccartstudio.game;

import java.util.regex.Pattern;

final class Assets {
    private static final Pattern SEG = Pattern.compile("^[A-Za-z0-9][A-Za-z0-9._-]*$");
    private Assets() {}
    /** "/a/b.js" as a relative asset name below www/, or null: plain names only, no "..", no empty step, at most 8 steps */
    static String safe(String path) {
        if (path == null || !path.startsWith("/") || path.length() > 300) return null;
        String[] segs = path.substring(1).split("/", -1);
        if (segs.length == 0 || segs.length > 8) return null;
        for (String s : segs) if (!SEG.matcher(s).matches() || s.endsWith(".")) return null;
        return String.join("/", segs);
    }
    static String type(String rel) {
        String n = rel.toLowerCase();
        if (n.endsWith(".html")) return "text/html";
        if (n.endsWith(".js")) return "text/javascript";
        if (n.endsWith(".css")) return "text/css";
        if (n.endsWith(".wasm")) return "application/wasm";
        if (n.endsWith(".json")) return "application/json";
        if (n.endsWith(".png")) return "image/png";
        if (n.endsWith(".txt") || n.endsWith(".md")) return "text/plain";
        return "application/octet-stream";
    }
}
