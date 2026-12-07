/* The app's lifecycle as the game needs it. WebView.onPause pauses the web view's own activity but NOT the page's scripts, so the page is
 * told first ("away"): the shared page and player pause the game and write its cartridge save through the bridge, as when a browser hides
 * the page. Only then is the web view paused, and its timers are never stopped, so that save can finish while the app is in the
 * background. Coming back resumes the web view only: the game stays paused until the person chooses Keep Playing. Plain Java (the shell
 * passes its own steps in), so the order is checked by the plain-Java checks. Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
package com.classiccartstudio.game;

final class Lifecycle {
    interface Steps { void post(String eventJson); void pauseView(); void resumeView(); }
    private final Steps s; private boolean away = false;
    Lifecycle(Steps s) { this.s = s; }
    void paused() { if (!away) { away = true; s.post(Bridge.event("away")); } s.pauseView(); }
    void resumed() { away = false; s.resumeView(); }
    void back() { s.post(Bridge.event("close-requested")); }
}
