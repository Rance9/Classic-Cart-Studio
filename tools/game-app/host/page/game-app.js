/* The fixed-game page: plays exactly the one game its host checked, in the shared player (ccs-play.js, the website's own player) with its
 * shared screens (ccs-play-ui.js: questions, messages, button prompts and pictures, the CCS information page, Saved Progress).
 * The host (window.ccsHost: the Windows/Steam host's preload, later the phone shells) supplies the checked package, the save store, the
 * exchange folder for exports and imports and the end of the session; this page never chooses a game, a file or an address.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
var CP_ASSET_BASE = '';   // the player's files (ccs-player.wasm, its fonts, worklet and controller table) sit beside this page
(function () {
  const H = window.ccsHost, $ = id => document.getElementById(id);
  let ended = false;
  const finish = () => { if (ended) return; ended = true; try { H && H.quit(); } catch (e) {} };
  if (H && H.measurementBuild) window.CCS_MEASURE_BUILD = true;   // a measurement build only (the release host never says so)

  // a plain message that any key, button, tap or controller button closes (before the shared screens can run: no player)
  function bare(title, text) {
    $('splash').hidden = true; $('message-title').textContent = title; $('message-text').textContent = text; $('message').hidden = false;
    const close = () => finish();
    setTimeout(() => {
      addEventListener('keydown', close, {once: true}); addEventListener('pointerup', close, {once: true});
      const poll = () => { if (ended) return; const pads = navigator.getGamepads ? [...navigator.getGamepads()].filter(Boolean) : [];
        if (pads.some(p => p.buttons.some(b => b.pressed))) close(); else requestAnimationFrame(poll); };
      requestAnimationFrame(poll);
    }, 600);   // a button still held from the game does not close it at once
  }
  const message = async (title, text) => { $('splash').hidden = true; if (window.CCSUI) { await CCSUI.message(title, text); finish(); } else bare(title, text); };

  // this game's identity for the saved-games model (package data; nothing about a game is part of the player)
  function identity(pkg) {
    const m = pkg.manifest, g = m.game, f = m.save_family;
    return {game_id: g.id, region: g.region, storage_key: g.storage_key, save_family: f.id, title: g.title,
      build_content_sha256: m.rom.content_sha256, cart_layout: f.cart_layout, reads_cart_layouts: f.reads_cart_layouts};
  }
  // the saves of this game, in this edition's own area: the area and the game's own record are checked before any save in it is read
  // (the model checks them at every step); earlier saves of this same game are adopted after their identity is checked (originals kept);
  // a cartridge save of unknown compatibility needs the person's choice. Returns the store the player uses for this session, or null
  // when the person went back.
  async function savesFor(pkg, hostStore, id) {
    const g = pkg.manifest.game;
    const expect = {kind: 'game', edition: pkg.mode || 'local', game: {game_id: g.id, region: g.region, storage_key: g.storage_key}};
    const b = await CCSSaves.bindRoot(hostStore, expect);
    if (!b.marker) await CCSSaves.adoptLegacy(hostStore, expect, id, sha => sha === id.build_content_sha256 ? id : null);
    const d = await CCSSaves.cartDecision(hostStore, id); let choice;
    if (d.kind === 'unknown') {
      choice = await CCSUI.ask('Use your existing progress?', `This version of ${g.title} may not be able to use your existing progress. Your existing progress stays saved either way.`,
        [{label: 'USE MY PROGRESS', value: 'use'}, {label: 'START WITHOUT IT', value: 'fresh'}, {label: 'BACK', value: 'back'}]);
      if (choice === 'back') return null;
    }
    return (await CCSSaves.session(hostStore, id, {choice})).view;
  }

  // the splash: the game's own picture and lines, the CCS wordmark and the website address (as text: SPLASH_SITE_LINK in the host)
  function splash(pkg, base) {
    const sp = pkg.manifest.presentation.splash;
    if (sp.image) $('splash-art').src = base + 'file/' + sp.image;
    $('splash-lines').replaceChildren(...sp.lines.map(l => { const d = document.createElement('div'); d.textContent = l; return d; }));
    $('splash-site').textContent = 'classiccartstudio.com';
    $('splash').hidden = false;
    return new Promise(res => {
      const t0 = performance.now(); let done = false;
      const go = () => { if (done) return; done = true; removeEventListener('keydown', go); removeEventListener('pointerup', go); res(); };
      addEventListener('keydown', go); addEventListener('pointerup', go);
      const tick = () => { if (done) return; const pads = navigator.getGamepads ? [...navigator.getGamepads()].filter(Boolean) : [];
        if (performance.now() - t0 > 2500 || (performance.now() - t0 > 400 && pads.some(p => p.buttons.some(b => b.pressed)))) go(); else requestAnimationFrame(tick); };
      requestAnimationFrame(tick);
    });
  }

  const notWriting = () => { if (CCSPLAY.writesPending && CCSPLAY.writesPending()) { const e = new Error('A save is still being stored. Try again in a moment; nothing was removed.'); e.ccsWhy = e.message; throw e; } };
  // the shared screens over the paused game: the CCS information page (from the menu or the CCS mark), Button Pictures, Saved Progress
  function screens(pkg, hostStore, id, state) {
    const info = pkg.info || {title: 'Classic Cart Studio', sections: []};   // the package's checked CCS information page
    const extra = state.engine ? [`Emulation: FCEUmm, build ${state.engine.core_build || state.engine.core || ''}.`, `Game player engine: ${String(state.engine.engine_sha256 || '').slice(0, 16)}.`] : [];
    const gk = CCSSaves.gameKey(id), build = id.build_content_sha256;
    const api = {
      build, family: CCSSaves.familyKey(id),
      describe: async () => { const d = await CCSSaves.describe(hostStore); const g = d.games[gk] || null;
        if (g) for (const k of Object.keys(g.families)) if (k !== api.family) delete g.families[k];   // another save family of this game: not this version's to choose
        return {game: g}; },
      usage: () => CCSSaves.usage(hostStore),
      // the cartridge save is read when the game starts: the choice is made after this session ends (its save written as at any exit)
      useCart: async (fam, generation) => { state.restart = {kind: 'cart', generation}; },
      useHeld: async (fam, generation, held) => { state.restart = {kind: 'held', generation, held}; },
      useState: async (b, slot, st) => { await CCSSaves.useState(hostStore, id, slot, st); await CCSPLAY.refreshFile(`/data/saves/${build}/${slot}.ccsstate`); },
      // removal, chosen and confirmed in Saved Progress: never while a save of the game is still being stored; a slot emptied by it is read
      // again by the game player at once
      removeCart: async (fam, g) => { notWriting(); return CCSSaves.removeCart(hostStore, id, g); },
      removeHeld: async (fam, g, held) => { notWriting(); return CCSSaves.removeHeld(hostStore, id, g, held); },
      removeState: async (b, slot, st, o) => { notWriting(); const r = await CCSSaves.removeState(hostStore, id, slot, st, o); if (r.emptied) await CCSPLAY.refreshFile(`/data/saves/${build}/${slot}.ccsstate`); return r; },
      importWhere: 'the Saved Progress folder in your Documents folder',
      // the game player's own rule (gp_save.c gp_platform_ok, GP_CORE_VERSION): the Windows and browser players load each other's states;
      // a state from another device or another emulation core is kept, not loaded
      canLoad: h => (!h.platform || ['windows-x86_64', 'web-wasm32'].includes(h.platform)) && (!h.core_version || !state.engine || String(state.engine.core || '').split(' ')[1] === h.core_version),
    };
    if (H.savesExport) api.exportNow = async () => { const r = await CCSSaves.exportBundle(hostStore, {app: 'Classic Cart Studio', edition: pkg.mode || 'local'}); return H.savesExport(r.bytes); };
    if (H.savesImports) {
      api.imports = async () => { const l = await H.savesImports(); api.importWhere = l.where; return l.files; };
      api.importFile = async name => {
        const bytes = await H.savesImportRead(name);
        const r = await CCSSaves.importBundle(hostStore, new Uint8Array(bytes), {accept: x => x.game_id === id.game_id && x.region === id.region ? id : null});
        for (const slot of ['slot1', 'slot2', 'slot3', 'slot4']) await CCSPLAY.refreshFile(`/data/saves/${build}/${slot}.ccsstate`);   // a slot that was empty may hold an imported save now
        const n = (r.items || []).length, k = (r.refused || []).length;
        return {summary: (n ? `${n} save${n > 1 ? 's were' : ' was'} added beside the ones here. The saves in use stay in use.` : 'Every save in this file is already here, so nothing was added.') + (k ? ` ${k} item${k > 1 ? 's' : ''} in the file belong to another game or region and were left out.` : '')};
      };
    }
    // Licenses & Source: the package's licenses and notices (read from the checked package), the player's own license and notices
    const licenses = async () => {
      const m = pkg.manifest, text = async u => { try { const r = await fetch(u); return r.ok ? await r.text() : ''; } catch (e) { return ''; } };
      return {game: await Promise.all((m.licenses || []).map(async l => ({title: l.title, covers: l.covers, text: await text((H.gameBase || 'game/') + 'file/' + l.path)}))),
        notices: (m.notices || []).map(n => ({covers: n.covers, text: n.text + (n.source ? ' (' + n.source + ')' : '')})),
        player: [{title: 'The game player: GNU General Public License, version 3 or later', text: await text('licenses/player-GPL-3.0.txt')},
                 {title: 'What the player carries, and their licenses', text: await text('licenses/THIRD_PARTY_NOTICES.md')}],
        host: H.runtimeNotice ? [H.runtimeNotice] : []};
    };
    return {
      panels: 15,
      open(which, ctx) {
        const back = how => ctx.close(how);
        if (which === 8) { licenses().then(d => CCSUI.licensesScreen(d, () => back(ctx.fromPlay))); return; }
        if (which === 1) CCSUI.infoScreen(info, extra, () => back(ctx.fromPlay));
        else if (which === 2) CCSUI.picturesScreen(() => back(ctx.fromPlay));
        else if (which === 4) CCSUI.savesScreen(api, r => back(r && r.restart ? 'leave' : ctx.fromPlay));
        else back(ctx.fromPlay);
      },
      prompts: (p, surface) => CCSUI.playerPrompts(p, surface),
    };
  }

  async function boot() {
    if (!H) { bare('This game cannot start', 'This page runs only inside its game.'); return; }
    if (!CCSPLAY.supported()) { bare('This game cannot start', 'This computer\'s browser engine lacks what the player needs.'); return; }
    const base = H.gameBase || 'game/';
    const pkg = await (await fetch(base + 'manifest.json')).json();
    const rom = new Uint8Array(await (await fetch(base + 'rom')).arrayBuffer());
    const state = {};
    try { state.engine = await (await fetch('engine.json')).json(); } catch (e) {}
    const g = pkg.manifest.game; document.title = g.title;
    // the host's refusals arrive as plain messages (an error crossing to this page keeps only its message): marked as the host's own reason
    const own = f => (...a) => Promise.resolve().then(() => f(...a)).catch(e => { const x = new Error((e && e.message) || String(e)); x.ccsWhy = x.message; throw x; });
    const hostStore = {list: own(() => H.storeList()), limits: own(() => H.storeLimits()), get: own(p => H.storeGet(p)), apply: own(j => H.storeApply({op: j.op, p: j.p, to: j.to, bytes: j.u8 || j.bytes}))};
    // the window's X, also during the splash and a question: a running game's own menu answers it (the host hears 'asked' at once and
    // 'kept' when the person goes back to the game, so time spent choosing is never taken for an unanswered page)
    H.onCloseRequested(() => { if (!CCSPLAY.running() || !CCSPLAY.requestClose(s => { try { H.closeState && H.closeState(s); } catch (e) {} })) finish(); });
    CCSPLAY.unlockAudio();
    await splash(pkg, base);
    $('splash').hidden = true;
    const id = identity(pkg);
    for (;;) {   // once, or again after Saved Progress chose another kept cartridge save (the game closes, the choice is made, it starts again)
      let view;
      try { view = await savesFor(pkg, hostStore, id); }
      catch (e) { await message('This game cannot start', (e && (e.ccsWhy || e.message)) || String(e)); return; }
      if (!view) { finish(); return; }   // the person went back
      // the Button Pictures choice: kept in this game's own save area (everyone using it shares it); Automatic until one is chosen
      try { const c = await CCSSaves.prefGet(hostStore, 'button-pictures'); CCSUI.setPictureChoice(typeof c === 'string' ? c : 'automatic', v => CCSSaves.prefSet(hostStore, 'button-pictures', v)); }
      catch (e) { CCSUI.setPictureChoice('automatic', null); }
      CCSPLAY.useStore(view);
      CCSPLAY.setUI(screens(pkg, hostStore, id, state));
      const surface = CCSPLAY.surface($('stage'), {full: true});
      const header = [...rom.subarray(0, 16)].map(b => b.toString(16).padStart(2, '0')).join('');
      const game = {id: g.id, title: g.title, version_label: g.version, sha: pkg.manifest.rom.content_sha256, header_hex: header};
      let r;
      try { r = await CCSPLAY.start(game, surface, {rom}); }
      catch (e) { surface.remove(); await message('This game cannot start', (e && e.message) || String(e)); return; }
      surface.remove();
      if (r && r.error) { await message('The game stopped', r.error); return; }
      if (r && r.writes_failed) { await message('Your progress may not be saved', r.writes_failed); return; }
      const want = state.restart; state.restart = null;
      if (!want) break;
      try { if (want.kind === 'cart') await CCSSaves.useCart(hostStore, id, want.generation); else await CCSSaves.useHeld(hostStore, id, want.generation, want.held); }
      catch (e) { await CCSUI.message('Saved Progress', ((e && (e.ccsWhy || e.message)) || String(e)) + ' The game starts with the save it used before.'); }
    }
    finish();
  }
  boot().catch(e => message('This game cannot start', (e && e.message) || String(e)));
})();
