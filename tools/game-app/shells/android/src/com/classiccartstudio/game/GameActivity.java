/* The Android shell of one game's app: the game's web bundle (assets/www, from build_game_web.py --mode android) in the phone's own
 * WebView, at one fixed origin, with one message port to the page for the game's storage (BRIDGE.md). Nothing here plays the game, draws
 * its screens or reads its saves' contents: the shared page and player do that. No network: every request is answered from the app's own
 * assets or refused, and the page cannot navigate anywhere else. Saved progress is brought in or carried out only through the phone's own
 * document picker, one file the person chooses (no storage permission).
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
package com.classiccartstudio.game;

import android.app.Activity;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.view.View;
import android.view.Window;
import android.webkit.WebMessage;
import android.webkit.WebMessagePort;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.HashMap;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class GameActivity extends Activity {
    static final String HOST = "appassets.androidplatform.net";          // the app's own files only (a name reserved for app assets)
    static final String ORIGIN = "https://" + HOST;
    static final String START = ORIGIN + "/index.html?shell=android";
    private static final int PICK_EXPORT = 1, PICK_IMPORT = 2;
    private WebView web;
    private WebMessagePort port;
    private NativeStore store;
    private final Exchange exchange = new Exchange();
    private final ExecutorService worker = Executors.newSingleThreadExecutor();   // requests answered one after another, in order, off the screen's thread
    private Bridge.Request picking = null; private byte[] exportBytes = null;     // the one request waiting for the person's choice in a picker
    private Lifecycle life;

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        requestWindowFeature(Window.FEATURE_NO_TITLE);
        store = new NativeStore(getFilesDir().toPath(), packagedKey());
        web = new WebView(this);
        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);
        s.setMediaPlaybackRequiresUserGesture(true);                    // sound starts on the person's first touch, as in a browser
        s.setAllowFileAccess(false); s.setAllowContentAccess(false);   // no file: or content: pages
        s.setAllowFileAccessFromFileURLs(false); s.setAllowUniversalAccessFromFileURLs(false);
        s.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        s.setSupportMultipleWindows(false); s.setJavaScriptCanOpenWindowsAutomatically(false);
        s.setGeolocationEnabled(false); s.setSaveFormData(false);
        web.setWebViewClient(new Client());
        web.setSystemUiVisibility(View.SYSTEM_UI_FLAG_FULLSCREEN | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY | View.SYSTEM_UI_FLAG_LAYOUT_STABLE);
        life = new Lifecycle(new Lifecycle.Steps() {
            @Override public void post(String ev) { send(ev); }
            @Override public void pauseView() { web.onPause(); }      // never pauseTimers(): the page's save must be able to finish
            @Override public void resumeView() { web.onResume(); }
        });
        // Back: Android 13 and later deliver it to a registered callback (and, for apps made for Android 16 and later, never to onBackPressed)
        if (Build.VERSION.SDK_INT >= 33) getOnBackInvokedDispatcher().registerOnBackInvokedCallback(android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT, new android.window.OnBackInvokedCallback() { @Override public void onBackInvoked() { life.back(); } });
        setContentView(web);
        web.loadUrl(START);
    }

    /** the storage key of the game this app carries: from its own packaged game/manifest.json (written by build_game_web.py) */
    @SuppressWarnings("unchecked")
    private String packagedKey() {
        try (InputStream in = getAssets().open("www/game/manifest.json")) {
            byte[] b = readAll(in, 4L * 1024 * 1024);
            Map<String, Object> m = (Map<String, Object>) ((Map<String, Object>) Json.parse(new String(b, StandardCharsets.UTF_8), 4 * 1024 * 1024)).get("manifest");
            return (String) ((Map<String, Object>) m.get("game")).get("storage_key");
        } catch (Exception e) { return ""; }   // no packaged game: every open is refused
    }

    private final class Client extends WebViewClient {
        // every request: the app's own asset under www/, or nothing (no network, no other origin)
        @Override public WebResourceResponse shouldInterceptRequest(WebView v, WebResourceRequest r) {
            Uri u = r.getUrl();
            if (!"https".equals(u.getScheme()) || !HOST.equals(u.getHost()) || u.getPort() != -1 || !"GET".equals(r.getMethod())) return refused();
            String p = u.getPath(); if (p == null || p.isEmpty() || p.equals("/")) p = "/index.html";
            String rel = Assets.safe(p); if (rel == null) return refused();
            try {
                InputStream in = getAssets().open("www/" + rel);
                Map<String, String> h = new HashMap<>(); h.put("Cache-Control", "no-store"); h.put("X-Content-Type-Options", "nosniff");
                return new WebResourceResponse(Assets.type(rel), null, 200, "OK", h, in);
            } catch (IOException e) { return refused(); }
        }
        @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) {
            Uri u = r.getUrl(); return !("https".equals(u.getScheme()) && HOST.equals(u.getHost()) && u.getPort() == -1);   // anything else is not loaded
        }
        @Override public void onPageFinished(WebView v, String url) {
            // the port goes to the game's own page only: this origin's index.html, the main document (onPageFinished is the main frame's)
            Uri u = url == null ? null : Uri.parse(url);
            if (u == null || !"https".equals(u.getScheme()) || !HOST.equals(u.getHost()) || u.getPort() != -1 || !"/index.html".equals(u.getPath())) return;
            if (port != null) { port.close(); port = null; }   // a reloaded page gets a new port; the old one answers nothing more
            WebMessagePort[] ch = v.createWebMessageChannel(); final WebMessagePort mine = ch[0]; port = mine;
            mine.setWebMessageCallback(new WebMessagePort.WebMessageCallback() {
                @Override public void onMessage(WebMessagePort p, WebMessage m) { if (p == port) request(m.getData()); }
            });
            v.postWebMessage(new WebMessage("ccs-bridge", new WebMessagePort[]{ch[1]}), Uri.parse(ORIGIN));   // to this origin only
        }
    }
    private static WebResourceResponse refused() { return new WebResourceResponse("text/plain", "utf-8", 404, "Not Found", new HashMap<String, String>(), null); }

    private void send(final String json) { ui(new Runnable() { @Override public void run() { if (port != null) port.postMessage(new WebMessage(json)); } }); }
    private void ui(Runnable r) { runOnUiThread(r); }
    private void later(Runnable r) { worker.execute(r); }

    // one request from the page: checked (Bridge.parse) before anything is read or changed, then answered
    private void request(final String json) {
        later(new Runnable() { @Override public void run() {
            final Bridge.Request r;
            try { r = Bridge.parse(json); } catch (Bridge.Refused e) { send(Bridge.refused(e.id, e.getMessage(), e.code)); return; }
            try {
                switch (r.op) {
                    case "export": ui(new Runnable() { @Override public void run() { pick(r, PICK_EXPORT); } }); return;
                    case "imports": ui(new Runnable() { @Override public void run() { pick(r, PICK_IMPORT); } }); return;
                    case "import-read": send(Bridge.ok(r.id, java.util.Base64.getEncoder().encodeToString(exchange.take(r.str("name"))))); return;
                    default: {
                        Object v = store.handle(r); send(Bridge.ok(r.id, v));
                        if ("quit".equals(r.op)) ui(new Runnable() { @Override public void run() { finish(); } });
                    }
                }
            } catch (Bridge.Refused e) { send(Bridge.refused(r.id, e.getMessage(), e.code)); }
            catch (IOException e) { send(Bridge.refused(r.id, "This app could not store it (" + e.getClass().getSimpleName() + "). The previous save is kept.", "write")); }
            catch (RuntimeException e) { send(Bridge.refused(r.id, "This app could not do this. Nothing was changed.", "write")); }
        } });
    }

    // the phone's own document picker: the person chooses where an export goes, or which file to import
    private void pick(Bridge.Request r, int kind) {
        if (picking != null) { send(Bridge.refused(r.id, "Another file choice is still open. Finish it first.", "busy")); return; }
        Intent i;
        if (kind == PICK_EXPORT) {
            i = new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("application/zip")
                .putExtra(Intent.EXTRA_TITLE, "Saved progress " + new SimpleDateFormat("yyyy-MM-dd HHmmss", Locale.US).format(new Date()) + ".zip");
            exportBytes = r.bytes;
        } else {
            i = new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*")
                .putExtra(Intent.EXTRA_MIME_TYPES, new String[]{"application/zip", "application/x-zip-compressed", "application/octet-stream"});
        }
        picking = r;
        try { startActivityForResult(i, kind); }
        catch (RuntimeException e) { picking = null; exportBytes = null; send(Bridge.refused(r.id, "This phone has no way to choose a file here. Nothing was changed.", "unsupported")); }
    }
    @Override protected void onActivityResult(final int kind, int result, Intent data) {
        super.onActivityResult(kind, result, data);
        final Bridge.Request r = picking; final byte[] bytes = exportBytes; picking = null; exportBytes = null;
        if (r == null) return;
        final Uri u = result == RESULT_OK && data != null ? data.getData() : null;
        later(new Runnable() { @Override public void run() {
            try {
                if (kind == PICK_EXPORT) {
                    if (u == null) { send(Bridge.refused(r.id, "No place was chosen, so nothing was exported.", "cancelled")); return; }
                    try (OutputStream o = getContentResolver().openOutputStream(u, "wt")) { if (o == null) throw new IOException("no stream"); o.write(bytes); o.flush(); }
                    send(Bridge.ok(r.id, Json.obj("where", "the place you chose", "name", shownName(u))));
                } else {
                    if (u == null) { send(Bridge.ok(r.id, Exchange.none())); return; }
                    byte[] b; try (InputStream in = getContentResolver().openInputStream(u)) { if (in == null) throw new IOException("no stream"); b = readAll(in, Bridge.EXCHANGE_MAX); }
                    send(Bridge.ok(r.id, exchange.hold(shownName(u), b)));
                }
            } catch (Bridge.Refused e) { send(Bridge.refused(r.id, e.getMessage(), e.code)); }
            catch (IOException | RuntimeException e) { send(Bridge.refused(r.id, kind == PICK_EXPORT ? "The chosen place could not be written." : "The chosen file could not be read. Nothing was imported.", "write")); }
        } });
    }
    private String shownName(Uri u) {
        try (Cursor c = getContentResolver().query(u, new String[]{OpenableColumns.DISPLAY_NAME}, null, null, null)) {
            if (c != null && c.moveToFirst()) { String n = c.getString(0); if (n != null) return Exchange.cleanName(n); }
        } catch (RuntimeException e) { /* a provider without a name: a plain one below */ }
        return Exchange.cleanName(null);
    }
    /** at most max bytes from in; more than that is refused (not cut short) */
    static byte[] readAll(InputStream in, long max) throws IOException, Bridge.Refused {
        ByteArrayOutputStream o = new ByteArrayOutputStream(); byte[] buf = new byte[65536]; long n = 0; int k;
        while ((k = in.read(buf)) > 0) { n += k; if (n > max) throw new Bridge.Refused("That file is larger than an export of saved progress can be. Nothing was imported.", "bounds"); o.write(buf, 0, k); }
        return o.toByteArray();
    }

    @SuppressWarnings("deprecation") @Override public void onBackPressed() { life.back(); }   // Android 12 and earlier; the page asks, as for a window's close button
    @Override protected void onPause() { life.paused(); super.onPause(); }  // the page is told first: the game pauses and writes its cartridge save
    @Override protected void onResume() { super.onResume(); life.resumed(); }   // the game waits for the person (Keep Playing)
    @Override protected void onDestroy() { if (port != null) port.close(); worker.shutdown(); if (web != null) web.destroy(); super.onDestroy(); }
}
