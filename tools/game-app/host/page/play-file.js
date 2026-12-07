/* Classic Cart Studio for Windows, ClassicCartStudio.exe --play FILE: one game file in the shared player (ccs-play.js and ccs-player.wasm,
 * the website's and the fixed-game apps' own) with its shared screens (ccs-play-ui.js), inside the app's own window (PlayFile.cs). The window
 * gives this page the game file's bytes (read once by the app when the command started; never copied to disk) and the saved games of the
 * app's data folder (ccs_save_store.py, through the shared model ccs-saves.js here), one message at a time. This page never chooses a file,
 * a folder or an address. Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
var CP_ASSET_BASE = '';
(function () {
  const W = window.chrome && window.chrome.webview, $ = id => document.getElementById(id);
  let seq = 0, onClose = null, ended = false; const wait = new Map();
  const b64 = u8 => { let s = ''; for (let i = 0; i < u8.length; i += 0x8000) s += String.fromCharCode.apply(null, u8.subarray(i, i + 0x8000)); return btoa(s); };
  const unb64 = s => { const b = atob(s), u = new Uint8Array(b.length); for (let i = 0; i < b.length; i++) u[i] = b.charCodeAt(i); return u; };
  // a request to the window (and through it to the app's store); every answer names its request
  const call = (op, args = {}) => new Promise((res, rej) => { const id = ++seq; wait.set(id, {res, rej}); W.postMessage(Object.assign({kind: 'store', id, op}, args)); });
  if (W) W.addEventListener('message', e => { const d = e.data; if (!d || typeof d !== 'object') return;
    if (d.kind === 'store') { const w = wait.get(d.id); if (!w) return; wait.delete(d.id); if (d.ok) w.res(d.value); else { const x = new Error(d.why || 'The saved games could not be reached.'); x.ccsWhy = d.why || x.message; x.code = d.code; w.rej(x); } }
    else if (d.kind === 'close') { if (onClose) onClose(); } });
  const end = r => { if (ended) return; ended = true; W.postMessage({kind: 'end', result: r}); };
  // the app's saved games, as the shared model's store (names and sizes, limits, a file, a change, a native lock's state)
  const store = {
    list: () => call('list'), limits: () => call('limits'),
    get: async p => { const v = await call('get', {p}); return v == null ? undefined : {path: p, bytes: unb64(v)}; },
    apply: j => { const u = j.u8 || j.bytes; return call('apply', {job: {op: j.op, p: j.p, to: j.to, bytes: u ? b64(new Uint8Array(u)) : undefined}}); },
    lockState: p => call('lockState', {p}),
  };
  const why = e => (e && (e.ccsWhy || e.message)) || String(e);
  async function fail(title, text) { $('message').hidden = true; if (window.CCSUI) await CCSUI.message(title, text); end({exit: 'error', error: text}); }

  const ownFamily = (fam, own) => { if (fam !== own) { const e = new Error('This save belongs to another version of this game, so this version cannot play from it. Nothing was changed.'); e.ccsWhy = e.message; throw e; } };
  const notWriting = () => { if (CCSPLAY.writesPending && CCSPLAY.writesPending()) { const e = new Error('A save is still being stored. Try again in a moment; nothing was removed.'); e.ccsWhy = e.message; throw e; } };
  function screens(id, game, state) {
    const cs = game.content_sha256, gk = CCSSaves.gameKey(id);
    const api = {
      build: cs, family: CCSSaves.familyKey(id),
      // every save family and build of this game is listed (they all take room); only this version's own can be played from
      describe: async () => { const d = await CCSSaves.describe(store); return {game: d.games[gk] || null}; },
      usage: () => CCSSaves.usage(store),
      useCart: async (fam, generation) => { ownFamily(fam, api.family); state.restart = {kind: 'cart', generation}; },
      useHeld: async (fam, generation, held) => { ownFamily(fam, api.family); state.restart = {kind: 'held', generation, held}; },
      useState: async (b, slot, st) => { await CCSSaves.useState(store, id, slot, st); await CCSPLAY.refreshFile(`/data/saves/${cs}/${slot}.ccsstate`); },
      // removal, chosen and confirmed in Saved Progress: never while a save of the game is still being stored; a slot emptied by it is read
      // again by the game player at once
      // the selected save's own family or build is passed on, and the model checks it against that save's own record
      ...CCSSaves.screenRemovals(store, id, {before: notWriting, emptied: slot => CCSPLAY.refreshFile(`/data/saves/${cs}/${slot}.ccsstate`)}),
      exportNow: async () => { const r = await CCSSaves.exportBundle(store, {app: 'Classic Cart Studio', edition: 'ccs'}); return call('exchangeExport', {title: game.title, bytes: b64(r.bytes)}); },
      imports: async () => { const l = await call('exchangeList', {title: game.title}); api.importWhere = l.where; return l.files; },
      importFile: async name => {
        const bytes = unb64(await call('exchangeRead', {title: game.title, name}));
        const r = await CCSSaves.importBundle(store, bytes, {accept: x => x.content_sha256 === cs ? id : null});
        for (const slot of ['slot1', 'slot2', 'slot3', 'slot4']) await CCSPLAY.refreshFile(`/data/saves/${cs}/${slot}.ccsstate`);
        const n = (r.items || []).length, k = (r.refused || []).length;
        return {summary: (n ? `${n} save${n > 1 ? 's were' : ' was'} added beside the ones here. The saves in use stay in use.` : 'Every save in this file is already here, so nothing was added.') + (k ? ` ${k} item${k > 1 ? 's' : ''} in the file belong to another game and were left out.` : '')};
      },
      importWhere: 'the Saved Progress folder in your Documents folder',
      // the game player's own rule (gp_save.c gp_platform_ok, GP_CORE_VERSION): the Windows and browser players load each other's states;
      // a state from another device or another emulation core is kept, not loaded
      canLoad: h => (!h.platform || ['windows-x86_64', 'web-wasm32'].includes(h.platform)) && (!h.core_version || !state.engine || String(state.engine.core || '').split(' ')[1] === h.core_version),
    };
    const licenses = async () => { const t = async u => { try { const r = await fetch(u); return r.ok ? await r.text() : ''; } catch (e) { return ''; } };
      return {game: [], notices: [{text: 'This game file is your own; its license is its author\'s.'}],
        player: [{title: 'The game player: GNU General Public License, version 3 or later', text: await t('licenses/player-GPL-3.0.txt')}, {title: 'What the player carries, and their licenses', text: await t('licenses/THIRD_PARTY_NOTICES.md')}],
        host: ['Classic Cart Studio for Windows shows this window with the Microsoft Edge WebView2 Runtime, a part of Windows from Microsoft.']}; };
    const extra = state.engine ? [`Emulation: FCEUmm, build ${state.engine.core_build || state.engine.core || ''}.`, `Game player engine: ${String(state.engine.engine_sha256 || '').slice(0, 16)}.`, `This game file: ${game.version_label}.`] : [];
    return {panels: 15,
      open(which, ctx) { const back = how => ctx.close(how);
        if (which === 8) { licenses().then(d => CCSUI.licensesScreen(d, () => back(ctx.fromPlay))); return; }
        if (which === 1) CCSUI.infoScreen(state.info || {title: 'Classic Cart Studio', sections: []}, extra, () => back(ctx.fromPlay));
        else if (which === 2) CCSUI.picturesScreen(() => back(ctx.fromPlay));
        else if (which === 4) CCSUI.savesScreen(api, r => back(r && r.restart ? 'leave' : ctx.fromPlay));
        else back(ctx.fromPlay); },
      prompts: (p, surface) => CCSUI.playerPrompts(p, surface)};
  }

  async function boot() {
    if (!W) { $('message').hidden = false; $('message-text').textContent = 'This page runs only inside Classic Cart Studio.'; return; }
    // the window's X: the game's own menu answers it (the window hears 'asked' at once, 'kept' when the person goes back to the game)
    onClose = () => { if (!CCSPLAY.running() || !CCSPLAY.requestClose(s => W.postMessage({kind: 'close-' + s}))) end({exit: 'normal'}); };
    W.postMessage({kind: 'ready'});   // a close asked while this page loaded is asked again now
    if (!CCSPLAY.supported()) { await fail('This game cannot start', 'This computer\'s browser engine lacks what the player needs.'); return; }
    const game = await (await fetch('run/game.json')).json();
    const rom = new Uint8Array(await (await fetch('run/rom')).arrayBuffer());
    const state = {};
    try { state.engine = await (await fetch('engine.json')).json(); } catch (e) {}
    try { state.info = await (await fetch('ccs-info.json')).json(); } catch (e) {}
    document.title = game.title;
    CCSPLAY.unlockAudio();
    const id = {content_sha256: game.content_sha256, build_content_sha256: game.content_sha256, cart_layout: null, title: game.title};
    for (;;) {
      let view;
      try {
        // the app's data folder is bound as its library of games (once: its earlier saves are copied, checked and journaled, the originals
        // kept); this game's own earlier files are caught up (new ones beside the saves in use, never replacing them); the approved
        // question when this version may not be able to use the existing progress
        let o = await CCSSaves.openLibraryGame(store, id);
        if (o.ask) {
          const choice = await CCSUI.ask('Use your existing progress?', `This version of ${game.title} may not be able to use your existing progress. Your existing progress stays saved either way.`,
            [{label: 'USE MY PROGRESS', value: 'use'}, {label: 'START WITHOUT IT', value: 'fresh'}, {label: 'BACK', value: 'back'}]);
          if (choice === 'back') { end({exit: 'normal'}); return; }
          o = await CCSSaves.openLibraryGame(store, id, {choice});
        }
        view = o.view;
      } catch (e) { await fail('This game cannot start', why(e)); return; }
      try { const c = await CCSSaves.prefGet(store, 'button-pictures'); CCSUI.setPictureChoice(typeof c === 'string' ? c : 'automatic', v => CCSSaves.prefSet(store, 'button-pictures', v)); }
      catch (e) { CCSUI.setPictureChoice('automatic', null); }
      CCSPLAY.useStore(view);
      CCSPLAY.setUI(screens(id, game, state));
      const surface = CCSPLAY.surface($('stage'), {full: true});
      let r;
      try { r = await CCSPLAY.start({id: game.id, title: game.title, version_label: game.version_label, sha: game.content_sha256, header_hex: game.header_hex}, surface, {rom}); }
      catch (e) { surface.remove(); await fail('This game cannot start', why(e)); return; }
      surface.remove();
      if (r && r.error) { end({exit: 'error', error: r.error}); return; }
      if (r && r.writes_failed) { await CCSUI.message('Your progress may not be saved', r.writes_failed); end({exit: 'error', error: r.writes_failed}); return; }
      const want = state.restart; state.restart = null;
      if (!want) break;
      try { if (want.kind === 'cart') await CCSSaves.useCart(store, id, want.generation); else await CCSSaves.useHeld(store, id, want.generation, want.held); }
      catch (e) { await CCSUI.message('Saved Progress', why(e) + ' The game starts with the save it used before.'); }
    }
    end({exit: 'normal'});
  }
  boot().catch(e => fail('This game cannot start', why(e)));
})();
