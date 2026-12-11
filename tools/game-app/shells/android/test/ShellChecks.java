/* Plain-Java checks of the Android shell's own code (Json, Bridge, NativeStore, Exchange, Lifecycle): the SAME source files the app is
 * built from, compiled and run with a desktop JDK (run_checks.py). This proves the shell's request checks and storage rules as Java code;
 * it is not a run on a phone or in Android's WebView. Inputs are made-up bytes in a new temporary folder.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
package com.classiccartstudio.game;

import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.Base64;
import java.util.List;
import java.util.Map;

public final class ShellChecks {
    static int pass = 0, fail = 0;
    static void ok(String what, boolean c) { if (c) { pass++; System.out.println("PASS " + what); } else { fail++; System.out.println("FAIL " + what); } }
    static String b64(byte[] b) { return Base64.getEncoder().encodeToString(b); }
    static String req(long id, String op, String... kv) { StringBuilder b = new StringBuilder("{\"id\":" + id + ",\"op\":\"" + op + "\""); for (int k = 0; k + 1 < kv.length; k += 2) b.append(",\"").append(kv[k]).append("\":").append(kv[k + 1]); return b.append('}').toString(); }
    static String q(String s) { return "\"" + s + "\""; }

    // the bridge as the shell runs it: check, then the store (the same steps GameActivity.request takes for these operations)
    static String answer(NativeStore st, String json) {
        Bridge.Request r;
        try { r = Bridge.parse(json); } catch (Bridge.Refused e) { return Bridge.refused(e.id, e.getMessage(), e.code); }
        try { return Bridge.ok(r.id, st.handle(r)); }
        catch (Bridge.Refused e) { return Bridge.refused(r.id, e.getMessage(), e.code); }
        catch (Exception e) { return Bridge.refused(r.id, "error", "write"); }
    }
    @SuppressWarnings("unchecked")
    static Map<String, Object> m(String json) throws Exception { return (Map<String, Object>) Json.parse(json, 1 << 30); }
    static boolean refusedWith(String ans, long id, String code) throws Exception { Map<String, Object> a = m(ans); return Boolean.FALSE.equals(a.get("ok")) && Long.valueOf(id).equals(a.get("id")) && code.equals(a.get("code")); }
    static boolean okAns(String ans) throws Exception { return Boolean.TRUE.equals(m(ans).get("ok")); }

    public static void main(String[] args) throws Exception {
        Path root = Files.createTempDirectory(Path.of(args.length > 0 ? args[0] : System.getProperty("java.io.tmpdir")), "ccs-shell-");
        NativeStore st = new NativeStore(root, "thwaite");
        Path data = root.resolve("CCS/thwaite/Local/data");

        // ---- the game this app carries, and nothing before it is opened ----
        ok("a request before open is refused", refusedWith(answer(st, req(1, "list")), 1, "store"));
        ok("another game's storage key is refused (the app keeps its own game's saves only)", refusedWith(answer(st, req(2, "open", "key", q("concentration-room"))), 2, "name") && !Files.exists(root.resolve("CCS/concentration-room")));
        ok("a key that is not a plain name is refused", refusedWith(answer(st, req(3, "open", "key", q("../thwaite"))), 3, "name"));
        ok("the packaged game's key opens its folder", okAns(answer(st, req(4, "open", "key", q("thwaite")))) && Files.isDirectory(data));

        // ---- a real save, then malformed writes: never an empty write, the save unchanged ----
        byte[] save = "made-up save bytes".getBytes("UTF-8");
        ok("a save is written", okAns(answer(st, req(5, "put", "p", q("/data/saves/a/slot1.ccsstate"), "b64", q(b64(save))))));
        Path f = data.resolve("saves/a/slot1.ccsstate");
        String[][] bad = {
            {"missing payload", req(6, "put", "p", q("/data/saves/a/slot1.ccsstate"))},
            {"payload not a string (a number)", req(7, "put", "p", q("/data/saves/a/slot1.ccsstate"), "b64", "12")},
            {"payload not a string (null)", req(8, "put", "p", q("/data/saves/a/slot1.ccsstate"), "b64", "null")},
            {"payload not base64", req(9, "put", "p", q("/data/saves/a/slot1.ccsstate"), "b64", q("not*base64!"))},
            {"payload base64 not in its one spelling (stray bits)", req(10, "put", "p", q("/data/saves/a/slot1.ccsstate"), "b64", q("QR=="))},
            {"payload base64 without its padding", req(11, "put", "p", q("/data/saves/a/slot1.ccsstate"), "b64", q("QUI"))},
            {"path missing", req(12, "put", "b64", q(b64(save)))},
            {"path not a string", req(13, "put", "p", "[]", "b64", q(b64(save)))},
            {"an extra field", req(14, "put", "p", q("/data/saves/a/slot1.ccsstate"), "b64", q(b64(save)), "x", "1")},
        };
        for (String[] c : bad) { String a = answer(st, c[1]); long id = (Long) m(c[1]).get("id");
            ok("put with " + c[0] + ": refused before anything is written, the save unchanged", refusedWith(a, id, "request") && java.util.Arrays.equals(Files.readAllBytes(f), save)); }
        { String big = "{\"id\":15,\"op\":\"put\",\"p\":\"/data/x.bin\",\"b64\":\"" + "A".repeat(Bridge.b64Max(Bridge.WRITE) + 4) + "\"}";
          ok("a payload longer than a write can be is refused by its length, before decoding", refusedWith(answer(st, big), 15, "bounds") && !Files.exists(data.resolve("x.bin"))); }
        ok("an explicitly empty payload is a valid empty file (put only)", okAns(answer(st, req(16, "put", "p", q("/data/empty.bin"), "b64", q("")))) && Files.size(data.resolve("empty.bin")) == 0);

        // ---- requests that are not requests ----
        String[][] notReq = {{"not JSON", "{oops"}, {"text after the object", req(1, "list") + "x"}, {"an array", "[1,2]"}, {"no id", "{\"op\":\"list\"}"},
            {"id zero", req(0, "list")}, {"id negative", "{\"id\":-3,\"op\":\"list\"}"}, {"id a fraction", "{\"id\":1.5,\"op\":\"list\"}"}, {"id a string", "{\"id\":\"7\",\"op\":\"list\"}"},
            {"id beyond what a page keeps exactly", "{\"id\":9007199254740992,\"op\":\"list\"}"}, {"a repeated name", "{\"id\":1,\"id\":2,\"op\":\"list\"}"},
            {"a lone surrogate", "{\"id\":1,\"op\":\"list\",\"z\":\"\\ud800\"}"}, {"nesting too deep", "{\"id\":1,\"op\":\"list\",\"z\":" + "[".repeat(40) + "]".repeat(40) + "}"}};
        for (String[] c : notReq) ok(c[0] + ": refused, answering no request", refusedWith(answer(st, c[1]), 0, "request"));
        ok("an unknown operation: refused, naming its request", refusedWith(answer(st, req(20, "format")), 20, "request"));
        ok("a known operation without its field (get, no path)", refusedWith(answer(st, req(21, "get")), 21, "request"));
        ok("move without its destination", refusedWith(answer(st, req(22, "move", "p", q("/data/empty.bin"))), 22, "request") && Files.exists(data.resolve("empty.bin")));
        ok("an export that is empty is refused", refusedWith(answer(st, req(23, "export", "b64", q(""))), 23, "bounds"));

        // ---- the store's own rules ----
        ok("get returns the bytes written", b64(save).equals(m(answer(st, req(30, "get", "p", q("/data/saves/a/slot1.ccsstate")))).get("value")));
        ok("a path that is not a plain name is refused", refusedWith(answer(st, req(31, "put", "p", q("/data/../x"), "b64", q(b64(save)))), 31, "name"));
        ok("a reserved device name is refused", refusedWith(answer(st, req(32, "put", "p", q("/data/con.txt"), "b64", q(b64(save)))), 32, "name"));
        ok("move onto an existing save is refused, both kept", refusedWith(answer(st, req(33, "move", "p", q("/data/empty.bin"), "to", q("/data/saves/a/slot1.ccsstate"))), 33, "exists") && java.util.Arrays.equals(Files.readAllBytes(f), save) && Files.exists(data.resolve("empty.bin")));
        ok("move to a free name", okAns(answer(st, req(34, "move", "p", q("/data/empty.bin"), "to", q("/data/moved.bin")))) && Files.exists(data.resolve("moved.bin")) && !Files.exists(data.resolve("empty.bin")));
        ok("del removes", okAns(answer(st, req(35, "del", "p", q("/data/moved.bin")))) && !Files.exists(data.resolve("moved.bin")));
        // capacity in files: fill to 4000, then one more is refused and nothing is written; the listing still works
        Path many = data.resolve("many"); Files.createDirectories(many);
        int have = ((List<?>) m(answer(st, req(36, "list"))).get("value")).size();
        for (int k = have; k < NativeStore.FILES; k++) Files.write(many.resolve("f" + k), new byte[0]);
        ok("the 4001st file is refused (no room), nothing written", refusedWith(answer(st, req(37, "put", "p", q("/data/one-more.bin"), "b64", q(b64(save)))), 37, "full") && !Files.exists(data.resolve("one-more.bin")));
        ok("replacing an existing file at 4000 files still works", okAns(answer(st, req(38, "put", "p", q("/data/saves/a/slot1.ccsstate"), "b64", q(b64("newer".getBytes("UTF-8")))))));
        ok("the folder still lists after the refusal", ((List<?>) m(answer(st, req(39, "list"))).get("value")).size() == NativeStore.FILES);
        for (int k = have; k < NativeStore.FILES; k++) Files.delete(many.resolve("f" + k));
        // capacity in bytes: 16 writes of 16 MiB fill 256 MiB exactly; one more byte is refused
        byte[] block = new byte[Bridge.WRITE]; String bb = b64(block); boolean all = true;
        long used = 0; for (Object o : (List<?>) m(answer(st, req(40, "list"))).get("value")) used += (Long) ((Map<?, ?>) o).get("size");
        Files.delete(f); used -= 5;
        for (int k = 0; k < 16 && all; k++) all = okAns(answer(st, req(41 + k, "put", "p", q("/data/big/b" + k), "b64", q(bb))));
        ok("256 MiB of saves fit exactly", all && used == 0);
        ok("one more byte is refused (no room), nothing written", refusedWith(answer(st, req(60, "put", "p", q("/data/over.bin"), "b64", q(b64(new byte[1])))), 60, "full") && !Files.exists(data.resolve("over.bin")));
        for (int k = 0; k < 16; k++) Files.delete(data.resolve("big/b" + k));

        // ---- the person's chosen file (Exchange) ----
        Exchange ex = new Exchange("Unnamed");   // the app passes its own word for a file without a name
        @SuppressWarnings("unchecked") Map<String, Object> held = (Map<String, Object>) ex.hold("Saved progress 2026.zip", "zip bytes".getBytes("UTF-8"));
        String shown = (String) ((Map<?, ?>) ((List<?>) held.get("files")).get(0)).get("name");
        ok("a chosen file is listed under a plain name", "Saved progress 2026.zip".equals(shown));
        boolean wrong = false; try { ex.take("other.zip"); } catch (Bridge.Refused e) { wrong = "missing".equals(e.code); }
        ok("another name is refused", wrong);
        ok("the chosen file is read once by its name", "zip bytes".equals(new String(ex.take(shown), "UTF-8")));
        boolean again = false; try { ex.take(shown); } catch (Bridge.Refused e) { again = true; }
        ok("and not again", again);
        boolean empty = false; try { ex.hold("x.zip", new byte[0]); } catch (Bridge.Refused e) { empty = true; }
        ok("an empty chosen file is refused", empty);
        ok("names are cleaned (no folder marks, at most 120 characters, ends in .zip)", Exchange.cleanName("a/b\\c\u0001" + "x".repeat(300) + ".ZIP", "Unnamed").length() <= 120 && !Exchange.cleanName("a/b", "Unnamed").contains("/") && Exchange.cleanName(null, "Unnamed").equals("Unnamed.zip"));
        boolean keyed = false; try { ex.hold("x.zip", new byte[0]); } catch (Bridge.Refused e) { keyed = "player.phone.file_empty".equals(e.getMessage()); }
        ok("a refusal names its message by its key (the app shows it in its own words)", keyed);

        // ---- the lifecycle order ----
        final List<String> steps = new ArrayList<>();
        Lifecycle life = new Lifecycle(new Lifecycle.Steps() {
            public void post(String e) { steps.add("post " + e); } public void pauseView() { steps.add("pause"); } public void resumeView() { steps.add("resume"); } });
        life.paused(); life.paused(); life.resumed(); life.back();
        ok("sent away: the page is told first, then the view pauses; once per time away; coming back only resumes the view; Back asks the page",
            steps.equals(java.util.Arrays.asList("post {\"event\":\"away\"}", "pause", "pause", "resume", "post {\"event\":\"close-requested\"}")));

        System.out.println("RESULT " + pass + " / " + (pass + fail) + " checks passed");
        System.exit(fail == 0 ? 0 : 1);
    }
}
