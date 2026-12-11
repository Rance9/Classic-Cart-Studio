/* Saved progress brought in or carried out by the person, through the phone's own document picker (GameActivity): the shell never
 * lists or opens any other file. An import is the one file the person chose, read once (at most an export's size) and held in memory
 * until the page reads it by the name it was shown; an export goes to the place the person chooses. Plain Java: the same code runs in
 * the app and in the plain-Java checks. Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
package com.classiccartstudio.game;

import java.util.ArrayList;
import java.util.List;

final class Exchange {
    private String heldName = null; private byte[] held = null;
    private final String unnamed;   // the name of a chosen file that has none, in the app's words (before .zip)
    Exchange(String unnamed) { this.unnamed = unnamed; }

    /** a name the page can show and ask for again: printable, at most 120 characters, ending in .zip (unnamed when nothing is left) */
    static String cleanName(String shown, String unnamed) {
        StringBuilder b = new StringBuilder();
        if (shown != null) for (int k = 0; k < shown.length() && b.length() < 116; k++) { char c = shown.charAt(k); if (c >= 0x20 && c != 0x7f && c != '/' && c != '\\') b.append(c); }
        String n = b.toString().trim(); if (n.toLowerCase(java.util.Locale.ROOT).endsWith(".zip")) n = n.substring(0, n.length() - 4).trim();
        return (n.isEmpty() ? unnamed : n) + ".zip";
    }
    /** the file the person chose (bytes already bounded by the reader); answers the page's import list */
    synchronized Object hold(String shownName, byte[] bytes) throws Bridge.Refused {
        if (bytes == null || bytes.length == 0) throw new Bridge.Refused("player.phone.file_empty", "bounds");
        if (bytes.length > Bridge.EXCHANGE_MAX) throw new Bridge.Refused("player.hosts_shared.import_too_large", "bounds");
        heldName = cleanName(shownName, unnamed); held = bytes;
        List<Object> files = new ArrayList<>(); files.add(Json.obj("name", heldName, "size", (long) bytes.length));
        return Json.obj("where", "this phone", "files", files);
    }
    /** nothing chosen: an empty list, as a browser answers a closed file chooser */
    static Object none() { return Json.obj("where", "this phone", "files", new ArrayList<>()); }
    /** the held file, once, by the name it was shown */
    synchronized byte[] take(String name) throws Bridge.Refused {
        if (held == null || !heldName.equals(name)) throw new Bridge.Refused("player.hosts_shared.import_not_chosen", "missing");
        byte[] b = held; held = null; heldName = null; return b;
    }
}
