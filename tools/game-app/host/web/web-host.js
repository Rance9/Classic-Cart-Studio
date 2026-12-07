/* web-host.js: the fixed-game page's host (window.ccsHost) where the page is not inside the Windows/Steam app: a per-game web app in a
 * browser (installed as a PWA or not), and the Android and iPhone app shells, which show this same page in the phone's own web view and
 * add only what a web page cannot do safely by itself (their storage, the system Back button, ending the app). The page, the shared player
 * (ccs-play.js, ccs-player.wasm), its screens and the saved-games model are the same files every host uses; only this adapter differs.
 *
 *   Storage   the page's /data/ files for this one game. In a browser: this origin's IndexedDB, one database per game (its storage key),
 *             with the same bounds every store keeps (4000 files, 256 MiB, 16 MiB a write) and the same plain-name rules. In a phone app:
 *             the app's own private files, through the shell's message port (below), which applies the same rules again on its side.
 *             A browser may clear or evict site data (the person clearing it, or the browser under storage pressure; navigator.storage.persist
 *             is asked for, never promised): the page says so where it matters, and exporting saved progress is the way to keep a copy.
 *             Every change is decided inside the same IndexedDB transaction that makes it: the transaction reads the folder's current sizes,
 *             refuses a change that would leave more than the bounds (nothing written, the earlier saves kept) and otherwise writes. The
 *             database runs such transactions one at a time, so two requests at once can never both pass on the same room; this page also
 *             makes its own changes one after another.
 *   One writer   in a browser the game's saves are held with the Web Locks API for as long as the page is open: a second tab or window of
 *             the same game is refused before anything is read. A browser without that API cannot keep the game to one window, so the game
 *             does not start there (nothing read or changed). A phone app is one process with one page.
 *   Bridge    a phone shell gives the page ONE message port, posted only to this page's own origin after it loaded (Android:
 *             WebView.postWebMessage; iPhone: a script message handler that answers only this page's main frame). No other page, frame or
 *             address can reach it: the shells refuse every navigation away from the app's own files. Requests are numbered; each answer
 *             names its request. Bytes travel as base64. An answer that is not well formed is ignored; a request the shell does not answer
 *             in time is refused here (nothing is taken as done), except the two that wait for the person's choice in a file picker.
 *   Saved Progress   exports and imports: in a browser an export is downloaded as a file and an import is a file the person chooses; in a
 *             phone app the phone's own document picker does both (the person chooses where an export goes and which file to import;
 *             the shell names every path; the page never does).
 *   Lifecycle   when the page is hidden (another app, the lock screen, a call), the player pauses its game and writes its cartridge save
 *             (ccs-play.js and the player do this for every host); it goes on only when the person chooses Keep Playing. Sound starts on the
 *             first touch, click, key or button and is woken again when the page comes back.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
(function () {
  const W = window;
  const SEG = /^[A-Za-z0-9][A-Za-z0-9._-]*$/, RESERVED = /^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?$/i;
  const LIMITS = {files: 4000, bytes: 256 * 1024 * 1024, write: 16 * 1024 * 1024, depth: 8};
  const err = (why, code) => { const e = new Error(why); e.ccsWhy = why; e.code = code || 'store'; return e; };
  // "/data/a/b.json": plain names only (as every host store checks them)
  function checkPath(p) {
    if (typeof p !== 'string' || !p.startsWith('/data/') || p.length > 400) throw err('This save path is not one the player uses.', 'name');
    const segs = p.slice(6).split('/');
    if (!segs.length || segs.length > LIMITS.depth || segs.some(s => !SEG.test(s) || s.endsWith('.') || RESERVED.test(s) || s.endsWith('.writing'))) throw err('This save path is not one the player uses.', 'name');
    return p;
  }
  const b64e = u8 => { let s = ''; for (let i = 0; i < u8.length; i += 0x8000) s += String.fromCharCode.apply(null, u8.subarray(i, i + 0x8000)); return btoa(s); };
  const b64d = s => { const b = atob(s), u = new Uint8Array(b.length); for (let i = 0; i < b.length; i++) u[i] = b.charCodeAt(i); return u; };

  // ---- a browser's store: IndexedDB, one database per game; sizes kept apart from the bytes so a listing reads no save ----
  function idbStore(key) {
    const name = 'ccs-game:' + key; let dbp = null;
    const db = () => dbp || (dbp = new Promise((res, rej) => { let q; try { q = indexedDB.open(name, 1); } catch (e) { rej(err('This browser does not allow saved games here.', 'store')); return; }
      q.onupgradeneeded = () => { const d = q.result; if (!d.objectStoreNames.contains('files')) d.createObjectStore('files'); if (!d.objectStoreNames.contains('sizes')) d.createObjectStore('sizes'); };
      q.onsuccess = () => res(q.result); q.onerror = () => rej(err('This browser\'s storage for saved games could not be opened.', 'store')); q.onblocked = () => rej(err('This game is open in another window of this browser. Close it first.', 'busy')); }));
    const tx = async (stores, mode, fn) => { const d = await db(); return new Promise((res, rej) => { let out; const t = d.transaction(stores, mode);
      t.oncomplete = () => res(out); t.onerror = () => rej(err('This save could not be stored by this browser (' + ((t.error && t.error.name) || 'error') + '). The previous save is kept.', t.error && t.error.name === 'QuotaExceededError' ? 'full' : 'write'));
      t.onabort = () => rej(err('This save could not be stored by this browser (' + ((t.error && t.error.name) || 'aborted') + '). The previous save is kept.', 'write')); out = fn(t); }); };
    const all = (t, store) => new Promise((res, rej) => { const r = t.objectStore(store).getAll(), k = t.objectStore(store).getAllKeys(); let v, ks;
      r.onsuccess = () => { v = r.result; if (ks) res(ks.map((x, i) => [x, v[i]])); }; k.onsuccess = () => { ks = k.result; if (v) res(ks.map((x, i) => [x, v[i]])); }; r.onerror = k.onerror = () => rej(r.error || k.error); });
    // the folder's sizes as they are now, read inside transaction t (no save is read); then(sizes) runs in the request's own success event,
    // while the transaction is still active (no promise in between)
    const sizesIn = (t, then, fail) => { const r = t.objectStore('sizes').getAll(), k = t.objectStore('sizes').getAllKeys(); let v, ks;
      const done = () => { if (v && ks) then(new Map(ks.map((x, i) => [x, v[i]]))); }; r.onsuccess = () => { v = r.result; done(); }; k.onsuccess = () => { ks = k.result; done(); }; r.onerror = k.onerror = fail; };
    const total = m => { let b = 0; for (const v of m.values()) b += v; return b; };
    const tooMuch = m => m.size > LIMITS.files || total(m) > LIMITS.bytes;
    // one change: decided and made in ONE readwrite transaction over both stores (both or neither); decide(t, sizes) returns null to go on, or
    // the refusal, which aborts the transaction before anything is written. Any request of the change that fails (in either store, the
    // reads included) aborts the WHOLE transaction: nothing of the change is kept, and it is refused; only a transaction that completes
    // with no failure is a done change. A failure is never cancelled (that would let the browser commit the change's other requests).
    // write(t, sizes, refuse) may refuse later, from a request's own callback: refuse(why) records that refusal and undoes the whole change.
    const failed = name => err('This save could not be stored by this browser (' + (name || 'error') + '). The previous save is kept.', name === 'QuotaExceededError' ? 'full' : 'write');
    const change = async (decide, write) => { const d = await db(); return new Promise((res, rej) => { let fail = null, t;
      try { t = d.transaction(['files', 'sizes'], 'readwrite'); } catch (e) { rej(failed(e && e.name)); return; }
      t.oncomplete = () => fail ? rej(fail) : res(true);
      t.onerror = e => { const x = e && e.target && e.target.error; if (!fail) fail = failed(x && x.name); try { t.abort(); } catch (y) {} };   // the whole change, undone
      t.onabort = () => rej(fail || failed((t.error && t.error.name) || 'aborted'));
      const refuse = why => { if (!fail) fail = why; try { t.abort(); } catch (y) {} };
      sizesIn(t, m => { try { const why = decide(t, m); if (why) { fail = why; t.abort(); return; } write(t, m, refuse); } catch (e) { fail = e && e.ccsWhy ? e : err('This save could not be stored by this browser. The previous save is kept.', 'write'); try { t.abort(); } catch (x) {} } },
        () => { fail = fail || failed('error'); }); }); };   // (a failed read of the sizes aborts the transaction like any failed request)
    let chain = Promise.resolve();   // this page's own changes, one after another
    const inTurn = fn => { const p = chain.then(fn, fn); chain = p.then(() => {}, () => {}); return p; };
    const noRoom = () => err('This game\'s save folder has no room for this save, so it was not written. The previous save is kept.', 'full');
    return {
      list: () => inTurn(async () => { const d = await db(); const rows = await all(d.transaction(['sizes'], 'readonly'), 'sizes');
        if (rows.length > LIMITS.files || rows.reduce((a, r) => a + r[1], 0) > LIMITS.bytes) throw err('This game\'s save folder holds more than the player reads.', 'bounds');
        return rows.map(r => ({path: r[0], size: r[1]})); }),
      limits: async () => ({files: LIMITS.files, bytes: LIMITS.bytes}),
      get: async p => { checkPath(p); const d = await db(); return new Promise((res, rej) => { const r = d.transaction(['files'], 'readonly').objectStore('files').get(p);
        r.onsuccess = () => res(r.result ? {path: p, bytes: new Uint8Array(r.result)} : undefined); r.onerror = () => rej(err('This save could not be read by this browser.', 'read')); }); },
      apply: j => {
        if (!j || typeof j !== 'object') return Promise.reject(err('Not a save request.'));
        if (j.op === 'put') { let p, u; try { p = checkPath(j.p); u = j.bytes instanceof Uint8Array ? j.bytes : new Uint8Array(j.bytes || []); } catch (e) { return Promise.reject(e); }
          if (u.length > LIMITS.write) return Promise.reject(err('This save is larger than the player writes.', 'bounds'));
          const buf = u.slice().buffer;
          return inTurn(() => change((t, m) => { const n = new Map(m); n.set(p, u.length); return tooMuch(n) ? noRoom() : null; },
            t => { t.objectStore('files').put(buf, p); t.objectStore('sizes').put(u.length, p); })); }
        if (j.op === 'del') { let p; try { p = checkPath(j.p); } catch (e) { return Promise.reject(e); }
          return inTurn(() => change(() => null, t => { t.objectStore('files').delete(p); t.objectStore('sizes').delete(p); })); }
        if (j.op === 'move') { let a, b; try { a = checkPath(j.p); b = checkPath(j.to); } catch (e) { return Promise.reject(e); }
          return inTurn(() => change((t, m) => !m.has(a) ? err('This save is not there.', 'missing') : m.has(b) ? err('A save with that name already exists.', 'exists') : null,
            (t, m, refuse) => { const f = t.objectStore('files'), s = t.objectStore('sizes'), g = f.get(a);
              g.onsuccess = () => { if (g.result === undefined) { refuse(err('This save is not there.', 'missing')); return; } f.put(g.result, b); s.put(m.get(a), b); f.delete(a); s.delete(a); }; })); }
        return Promise.reject(err('Not a save request.'));
      },
    };
  }

  // ---- a phone shell's port: numbered requests, answers naming them; the shell checks every request again ----
  const PICKER = new Set(['export', 'imports']), ANSWER_MS = 60000;   // a picker waits for the person; everything else is answered at once
  function portLink(port) {
    let next = 1; const wait = new Map(), events = {};
    port.onmessage = e => { let m = e.data; if (typeof m === 'string') { try { m = JSON.parse(m); } catch (x) { return; } } if (!m || typeof m !== 'object' || Array.isArray(m)) return;
      if (typeof m.event === 'string') { const f = events[m.event]; if (f) try { f(m); } catch (x) {} return; }
      if (!Number.isSafeInteger(m.id) || typeof m.ok !== 'boolean') return;   // not an answer
      const w = wait.get(m.id); if (!w) return; wait.delete(m.id); clearTimeout(w.timer);
      if (m.ok) w.res(m.value); else w.rej(err(String(m.why || 'The app could not do this.').slice(0, 300), String(m.code || 'store'))); };
    const call = (op, args) => new Promise((res, rej) => { const id = next++; const w = {res, rej, timer: null}; wait.set(id, w);
      if (!PICKER.has(op)) w.timer = setTimeout(() => { if (wait.delete(id)) rej(err('This app did not answer in time, so this was not done. Nothing is taken as saved.', 'timeout')); }, ANSWER_MS);
      try { port.postMessage(JSON.stringify(Object.assign({id, op}, args || {}))); } catch (x) { wait.delete(id); clearTimeout(w.timer); rej(err('This app could not be reached. Nothing was changed.', 'store')); } });
    return {call, on: (ev, f) => { events[ev] = f; }};
  }
  function nativeStore(link) {
    return {
      list: () => link.call('list'),
      limits: () => link.call('limits'),
      get: async p => { checkPath(p); const v = await link.call('get', {p}); return v == null ? undefined : {path: p, bytes: b64d(v)}; },
      apply: async j => { if (!j || typeof j !== 'object') throw err('Not a save request.');
        if (j.op === 'put') { const u = j.bytes instanceof Uint8Array ? j.bytes : new Uint8Array(j.bytes || []); if (u.length > LIMITS.write) throw err('This save is larger than the player writes.', 'bounds'); return link.call('put', {p: checkPath(j.p), b64: b64e(u)}); }
        if (j.op === 'del') return link.call('del', {p: checkPath(j.p)});
        if (j.op === 'move') return link.call('move', {p: checkPath(j.p), to: checkPath(j.to)});
        throw err('Not a save request.'); },
    };
  }

  // ---- the shell's port arrives once, posted to this page only; a browser has none ----
  const shellKind = /[?&]shell=(android|ios)(&|$)/.exec(location.search);   // set by the shell's own start address; without its port it is only a browser
  const portReady = new Promise(res => {
    if (!shellKind) { res(null); return; }
    // only from the app itself (a shell's message has no source window, or this window), never from another window or frame
    const take = e => { if (e.data !== 'ccs-bridge' || !e.ports || !e.ports[0] || (e.source !== null && e.source !== W)) return; W.removeEventListener('message', take); res(e.ports[0]); };
    W.addEventListener('message', take);
    if (W.webkit && W.webkit.messageHandlers && W.webkit.messageHandlers.ccsBridge) {   // iPhone: a reply handler stands in for a port
      const h = W.webkit.messageHandlers.ccsBridge, listeners = [];
      W.__ccsShellEvent = m => { for (const f of listeners) try { f({data: m}); } catch (x) {} };   // the shell's own events (Back, the app sent away)
      res({postMessage: s => { h.postMessage(s).then(r => { for (const f of listeners) try { f({data: r}); } catch (x) {} }, e => { let id = 0; try { id = JSON.parse(s).id; } catch (x) {} for (const f of listeners) try { f({data: {id, ok: false, why: String(e && e.message || e)}}); } catch (x) {} }); },
        set onmessage(f) { listeners.push(f); }});
    }
    setTimeout(() => res(null), 5000);   // no port: the page says it cannot keep saves
  });

  // ---- one writer in a browser: the game's saves held while this page is open ----
  function holdBrowser(key) {
    if (!navigator.locks || !navigator.locks.request) return Promise.resolve({held: false, supported: false});
    return new Promise(res => { navigator.locks.request('ccs-game-saves:' + key, {ifAvailable: true}, lock => { if (!lock) { res({held: false, supported: true}); return; } res({held: true, supported: true}); return new Promise(() => {}); }); });
  }

  // ---- the host the page uses ----
  let STORE = null, LINK = null, PENDING_IMPORT = null, ready = null;
  const kind = shellKind ? shellKind[1] : 'web';
  const host = {
    edition: 'local',
    kind,
    gameBase: 'game/',
    storeList: () => ready.then(() => STORE.list()),
    storeLimits: () => ready.then(() => STORE.limits()),
    storeGet: p => ready.then(() => STORE.get(p)),
    storeApply: j => ready.then(() => STORE.apply(j)),
    quit: () => { if (LINK) LINK.call('quit').catch(() => {}); else location.reload(); },   // a browser page cannot close itself: it starts again at the splash
    runtimeNotice: kind === 'android' ? 'This app shows the game in Android System WebView, which keeps its own licenses on the phone.'
      : kind === 'ios' ? 'This app shows the game in the iPhone\'s own web view (WebKit), which keeps its own licenses on the phone.' : '',
    onCloseRequested: fn => { host._close = fn; },
    closeState: () => {},
    savesExport: async bytes => { const u = new Uint8Array(bytes || []);
      if (LINK) return LINK.call('export', {b64: b64e(u)});
      const t = new Date(), p2 = n => String(n).padStart(2, '0'), name = `Saved progress ${t.getFullYear()}-${p2(t.getMonth() + 1)}-${p2(t.getDate())} ${p2(t.getHours())}${p2(t.getMinutes())}${p2(t.getSeconds())}.zip`;
      const a = document.createElement('a'), url = URL.createObjectURL(new Blob([u], {type: 'application/zip'})); a.href = url; a.download = name; document.body.appendChild(a); a.click(); a.remove(); setTimeout(() => URL.revokeObjectURL(url), 60000);
      return {where: 'your downloads', name}; },
    savesImports: async () => {
      if (LINK) return LINK.call('imports');
      // a browser: the person chooses one file on this device (its bytes stay in memory for the import that follows)
      const f = await new Promise(res => { const i = document.createElement('input'); i.type = 'file'; i.accept = '.zip,application/zip'; i.onchange = () => res(i.files && i.files[0] || null); i.oncancel = () => res(null); i.click(); });
      if (!f) return {where: 'this device', files: []};
      if (f.size > LIMITS.bytes + 1024 * 1024) throw err('That file is larger than an export of saved progress can be. Nothing was imported.', 'bounds');
      PENDING_IMPORT = {name: f.name.slice(0, 120), bytes: new Uint8Array(await f.arrayBuffer())};
      return {where: 'this device', files: [{name: PENDING_IMPORT.name, size: PENDING_IMPORT.bytes.length}]}; },
    savesImportRead: async name => { if (LINK) return b64d(await LINK.call('import-read', {name}));
      if (!PENDING_IMPORT || PENDING_IMPORT.name !== name) throw err('That file is not chosen any more. Nothing was imported.', 'missing'); const b = PENDING_IMPORT.bytes; PENDING_IMPORT = null; return b; },
  };
  // the page reads these once, before it starts: the store for this game, after its one-writer hold (a browser) or the shell's port (a phone)
  host.prepare = key => ready = (async () => {
    const port = await portReady;
    if (shellKind && !port) throw err('This app could not reach its own storage, so the game does not start. Nothing was read or changed.', 'store');
    if (port) { LINK = portLink(port); LINK.on('close-requested', () => { if (host._close) host._close(); });
      // the app sent away (a call, the lock screen, another app): the game pauses and writes its cartridge save, as when the page is hidden
      LINK.on('away', () => { try { if (typeof CCSPLAY !== 'undefined') CCSPLAY.focus(false); } catch (e) {} });
      await LINK.call('open', {key}); STORE = nativeStore(LINK); return; }
    const h = await holdBrowser(key);
    if (!h.supported) throw err('This browser cannot keep this game to one window at a time, so the game does not start here. Nothing was read or changed.', 'store');
    if (!h.held) throw err('This game\'s saves are in use by another copy of it that is open now. Close that one first; nothing was read or changed.', 'busy');
    try { if (navigator.storage && navigator.storage.persist) await navigator.storage.persist(); } catch (e) {}
    STORE = idbStore(key);
  })();
  W.ccsHost = host;
})();
