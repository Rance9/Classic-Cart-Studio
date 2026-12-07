/* The game's storage for the page (BRIDGE.md): the app's private files, CCS/<storage key>/Local/data, with the same rules the Windows
 * store applies (save-store.js): plain names only, no symbolic link anywhere, at most 4000 files and 256 MiB, 16 MiB a write, and a write
 * completed to "<name>.writing", flushed, then renamed over the file. Only the game this app carries may be opened (its storage key, read
 * from the app's own packaged game). Plain Java (no Android classes): the same code runs in the app and in the plain-Java checks.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
package com.classiccartstudio.game;

import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.file.DirectoryStream;
import java.nio.file.Files;
import java.nio.file.LinkOption;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.util.ArrayList;
import java.util.Base64;
import java.util.List;
import java.util.regex.Pattern;

final class NativeStore {
    static final int FILES = 4000, DEPTH = 8; static final long BYTES = 256L * 1024 * 1024;
    private static final Pattern SEG = Pattern.compile("^[A-Za-z0-9][A-Za-z0-9._-]*$"), KEY = Pattern.compile("^[a-z0-9](?:[a-z0-9-]{0,46}[a-z0-9])?$");
    private static final Pattern RESERVED = Pattern.compile("^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\\..*)?$", Pattern.CASE_INSENSITIVE);
    private final Path base; private final String packagedKey; private Path data = null;
    /** base: the app's private files folder; packagedKey: the storage key of the one game this app carries */
    NativeStore(Path base, String packagedKey) { this.base = base; this.packagedKey = packagedKey; }

    private static Bridge.Refused no(String why, String code) { return new Bridge.Refused(why, code); }

    /** one checked request (Bridge.parse) to its answer's value; open, limits, list, get, put, del, move, quit */
    synchronized Object handle(Bridge.Request r) throws Bridge.Refused, IOException {
        switch (r.op) {
            case "open": return open(r.str("key"));
            case "limits": need(); return Json.obj("files", FILES, "bytes", BYTES);
            case "list": need(); { List<Object> a = new ArrayList<>(); for (Object[] o : walkAll()) a.add(Json.obj("path", o[0], "size", o[1])); return a; }
            case "get": { need(); Path f = file(r.str("p"), false); return f == null || !Files.exists(f, LinkOption.NOFOLLOW_LINKS) ? Json.NULL : Base64.getEncoder().encodeToString(read(f, Bridge.WRITE)); }
            case "put": need(); return put(r.str("p"), r.bytes);
            case "del": { need(); Path f = file(r.str("p"), false); if (f != null) Files.deleteIfExists(f); return Boolean.TRUE; }
            case "move": need(); return move(r.str("p"), r.str("to"));
            case "quit": return Boolean.TRUE;
            default: throw no("Not a request this app answers.", "request");
        }
    }

    private Object open(String key) throws Bridge.Refused, IOException {
        if (!KEY.matcher(key).matches()) throw no("This game's storage name is not one the app uses.", "name");
        if (!key.equals(packagedKey)) throw no("This app keeps the saves of its own game only.", "name");
        Path want = base.resolve("CCS").resolve(key).resolve("Local").resolve("data");
        if (data != null) return Json.NULL;   // already open (the same game: the only one this app carries)
        realDirs(base, "CCS/" + key + "/Local/data", true);
        data = want; return Json.NULL;
    }
    private void need() throws Bridge.Refused { if (data == null) throw no("No save folder is open.", "store"); }
    /** base/a/b/c each a real folder (made when missing when create is set); a link anywhere is refused, never followed */
    private static Path realDirs(Path from, String rel, boolean create) throws Bridge.Refused, IOException {
        Path p = from;
        for (String s : rel.split("/")) {
            p = p.resolve(s);
            if (Files.isSymbolicLink(p)) throw no("This game's save folder leads somewhere else through a link, so the app does not use it. Nothing was read or changed there.", "redirect");
            if (!Files.exists(p, LinkOption.NOFOLLOW_LINKS)) { if (!create) return null; Files.createDirectory(p); }
            if (!Files.isDirectory(p, LinkOption.NOFOLLOW_LINKS)) throw no("This game's save folder has a file where a folder belongs.", "notdir");
        }
        return p;
    }
    /** "/data/a/b.json" to its file (its folders checked, made when create is set), or null when a folder is missing */
    private Path file(String p, boolean create) throws Bridge.Refused, IOException {
        if (p == null || !p.startsWith("/data/") || p.length() > 400) throw no("This save path is not one the player uses.", "name");
        String[] segs = p.substring(6).split("/", -1);
        if (segs.length == 0 || segs.length > DEPTH) throw no("This save path is not one the player uses.", "name");
        for (String s : segs) if (!SEG.matcher(s).matches() || s.endsWith(".") || RESERVED.matcher(s).matches() || s.endsWith(".writing")) throw no("This save path is not one the player uses.", "name");
        Path dir = data;
        if (segs.length > 1) { dir = realDirs(data, String.join("/", java.util.Arrays.copyOf(segs, segs.length - 1)), create); if (dir == null) return null; }
        Path f = dir.resolve(segs[segs.length - 1]);
        if (Files.isSymbolicLink(f)) throw no("This save leads somewhere else through a link, so the app does not use it.", "redirect");
        if (Files.exists(f, LinkOption.NOFOLLOW_LINKS) && !Files.isRegularFile(f, LinkOption.NOFOLLOW_LINKS)) throw no("This save is not a plain file.", "notfile");
        return f;
    }
    private List<Object[]> walkAll() throws Bridge.Refused, IOException { List<Object[]> out = new ArrayList<>(); walk(data, "", 1, out, new long[]{0}); return out; }
    private void walk(Path dir, String rel, int depth, List<Object[]> out, long[] total) throws Bridge.Refused, IOException {
        try (DirectoryStream<Path> ds = Files.newDirectoryStream(dir)) {
            for (Path c : ds) {
                String n = c.getFileName().toString(), shown = rel + "/" + n;
                if (Files.isSymbolicLink(c)) throw no("This game's save folder holds a link, so the app does not read it. Nothing was read or changed there.", "redirect");
                if (Files.isDirectory(c, LinkOption.NOFOLLOW_LINKS)) { if (depth >= DEPTH) throw no("This game's save folder is nested too deeply.", "bounds"); walk(c, shown, depth + 1, out, total); continue; }
                if (n.endsWith(".writing")) continue;
                long sz = Files.size(c); total[0] += sz;
                if (out.size() >= FILES || total[0] > BYTES) throw no("This game's save folder holds more than the player reads.", "bounds");
                out.add(new Object[]{"/data" + shown, sz});
            }
        }
    }
    // one request at a time (handle is synchronized), so the room counted here is the room the write uses
    private Object put(String p, byte[] b) throws Bridge.Refused, IOException {
        if (b == null) throw Bridge.malformed();
        if (b.length > Bridge.WRITE) throw no("This save is larger than the player writes.", "bounds");
        List<Object[]> now = walkAll(); long total = 0; for (Object[] o : now) total += (Long) o[1];
        Path f = file(p, true); long old = Files.exists(f, LinkOption.NOFOLLOW_LINKS) ? Files.size(f) : -1;
        if (now.size() + (old < 0 ? 1 : 0) > FILES || total - Math.max(old, 0) + b.length > BYTES) throw no("This game's save folder has no room for this save, so it was not written. The previous save is kept.", "full");
        Path tmp = f.resolveSibling(f.getFileName() + ".writing");
        Files.deleteIfExists(tmp);
        try (FileOutputStream o = new FileOutputStream(tmp.toFile())) { o.write(b); o.getFD().sync(); }
        catch (IOException e) { Files.deleteIfExists(tmp); throw e; }
        Files.move(tmp, f, StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
        return Boolean.TRUE;
    }
    private Object move(String a, String b) throws Bridge.Refused, IOException {
        Path fa = file(a, false); if (fa == null || !Files.exists(fa, LinkOption.NOFOLLOW_LINKS)) throw no("This save is not there.", "missing");
        Path fb = file(b, true); if (Files.exists(fb, LinkOption.NOFOLLOW_LINKS)) throw no("A save with that name already exists.", "exists");
        Files.move(fa, fb, StandardCopyOption.ATOMIC_MOVE); return Boolean.TRUE;
    }
    private static byte[] read(Path f, long max) throws Bridge.Refused, IOException {
        if (Files.size(f) > max) throw no("This save is larger than the player reads.", "bounds");
        return Files.readAllBytes(f);
    }
}
