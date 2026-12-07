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
  // paused for the Steam account: the page closes once that account is confirmed again (its waiting progress saved first), or when the
  // person chooses to close without saving
  const finish = () => { if (ended) return; if (ST.paused) { ST.quitAfter = true; return; } ended = true; try { H && H.quit(); } catch (e) {} };
  // any button of any controller, through the player's own controller reading (a controller Steam Input reads included)
  const anyPad = () => { try { return Object.values(CCSPLAY.padNav(window)).some(Boolean); } catch (e) { return false; } };
  if (H && H.measurementBuild) window.CCS_MEASURE_BUILD = true;   // a measurement build only (the release host never says so)

  // a plain message that any key, button, tap or controller button closes (before the shared screens can run: no player)
  function bare(title, text) {
    $('splash').hidden = true; $('message-title').textContent = title; $('message-text').textContent = text; $('message').hidden = false;
    const close = () => finish();
    setTimeout(() => {
      addEventListener('keydown', close, {once: true}); addEventListener('pointerup', close, {once: true});
      const poll = () => { if (ended) return; if (anyPad()) close(); else requestAnimationFrame(poll); };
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
    const expect = {kind: 'game', edition: ST.edition, game: {game_id: g.id, region: g.region, storage_key: g.storage_key}};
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
      const tick = () => { if (done) return; if (performance.now() - t0 > 2500 || (performance.now() - t0 > 400 && anyPad())) go(); else requestAnimationFrame(tick); };
      requestAnimationFrame(tick);
    });
  }

  const ownFamily = (fam, own) => { if (fam !== own) { const e = new Error('This save belongs to another version of this game, so this version cannot play from it. Nothing was changed.'); e.ccsWhy = e.message; throw e; } };
  const notWriting = () => { if (CCSPLAY.writesPending && CCSPLAY.writesPending()) { const e = new Error('A save is still being stored. Try again in a moment; nothing was removed.'); e.ccsWhy = e.message; throw e; } };
  // the shared screens over the paused game: the CCS information page (from the menu or the CCS mark), Button Pictures, Saved Progress
  function screens(pkg, hostStore, id, state) {
    const info = pkg.info || {title: 'Classic Cart Studio', sections: []};   // the package's checked CCS information page
    // Steam Input's state as it is when the page opens (the Steam edition only), and Guest's session label during guest play
    const steamLine = () => ST.mode ? (ST.mode === 'guest' ? [T('session_label')] : []).concat([T('input_' + (['starting', 'ready', 'unconfigured'].includes(ST.input) ? ST.input : 'unavailable'))]) : [];
    const extra = (state.engine ? [`Emulation: FCEUmm, build ${state.engine.core_build || state.engine.core || ''}.`, `Game player engine: ${String(state.engine.engine_sha256 || '').slice(0, 16)}.`] : []);
    const gk = CCSSaves.gameKey(id), build = id.build_content_sha256;
    const api = {
      build, family: CCSSaves.familyKey(id),
      // every save family and build of this game is listed (they all take room); only this version's own can be played from
      describe: async () => { const d = await CCSSaves.describe(hostStore); return {game: d.games[gk] || null}; },
      usage: () => CCSSaves.usage(hostStore),
      // the cartridge save is read when the game starts: the choice is made after this session ends (its save written as at any exit)
      useCart: async (fam, generation) => { ownFamily(fam, api.family); state.restart = {kind: 'cart', generation}; },
      useHeld: async (fam, generation, held) => { ownFamily(fam, api.family); state.restart = {kind: 'held', generation, held}; },
      useState: async (b, slot, st) => { await CCSSaves.useState(hostStore, id, slot, st); await CCSPLAY.refreshFile(`/data/saves/${build}/${slot}.ccsstate`); },
      // removal, chosen and confirmed in Saved Progress: never while a save of the game is still being stored; a slot emptied by it is read
      // again by the game player at once
      // the selected save's own family or build is passed on, and the model checks it against that save's own record
      ...CCSSaves.screenRemovals(hostStore, id, {before: notWriting, emptied: slot => CCSPLAY.refreshFile(`/data/saves/${build}/${slot}.ccsstate`)}),
      importWhere: 'the Saved Progress folder in your Documents folder',
      // the game player's own rule (gp_save.c gp_platform_ok, GP_CORE_VERSION): the Windows and browser players load each other's states;
      // a state from another device or another emulation core is kept, not loaded
      canLoad: h => (!h.platform || ['windows-x86_64', 'web-wasm32'].includes(h.platform)) && (!h.core_version || !state.engine || String(state.engine.core || '').split(' ')[1] === h.core_version),
    };
    if (H.savesExport) api.exportNow = async () => { const r = await CCSSaves.exportBundle(hostStore, {app: 'Classic Cart Studio', edition: ST.edition}); return H.savesExport(r.bytes); };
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
      panels: 15 | (ST.mode ? 32 : 0),   // 32: the Steam edition's own command (moving Guest progress into a Steam account)
      label: which => which === 32 && ST.mode ? T('menu_command') : '',
      open(which, ctx) {
        const back = how => ctx.close(how);
        if (which === 32) {   // from the menu, or (ST.panelWhy 'offer') opened by the page at a pause when an offer is due
          const why = ST.panelWhy || 'menu'; ST.panelWhy = null;
          (ST.mode === 'guest' ? guestMove(why) : prepareMove(why)).then(r => {
            if (r === 'quit') { ST.quitAfterSession = true; back('leave'); }   // SAVE AND QUIT: the game's own save written as at any exit, then the app ends
            else if (r === 'keep') back(true);
            else if (r && r.plan) { state.move = r; back('leave'); }   // the move runs between sessions; the game then starts again from the account's progress
            else back(ctx.fromPlay); }, () => back(ctx.fromPlay));
          return; }
        if (which === 8) { licenses().then(d => CCSUI.licensesScreen(d, () => back(ctx.fromPlay))); return; }
        if (which === 1) CCSUI.infoScreen(info, steamLine().concat(extra), () => back(ctx.fromPlay));
        else if (which === 2) CCSUI.picturesScreen(() => back(ctx.fromPlay));
        else if (which === 4) CCSUI.savesScreen(api, r => back(r && r.restart ? 'leave' : ctx.fromPlay));
        else back(ctx.fromPlay);
      },
      prompts: (p, surface) => CCSUI.playerPrompts(p, surface),
    };
  }

  // ---- the Steam edition: the account Steam confirms (the host opens only that account's save folder) and the controllers Steam Input
  // reads. ST.edition is the save area's edition: 'local', or 'steam:<SteamID64>' (a folder bound to another account is refused) ----
  // mode: 'account' (the account Steam confirmed at the start; its own folder) or 'guest' (no account was confirmed and the person chose Guest;
  // the Guest folder). seen: during guest play, the account Steam recognizes now (it changes no save folder; it can be offered a move)
  const ST = {edition: 'local', text: {}, acc: null, paused: false, why: null, screen: null, quitAfter: false, game: '', input: null, mode: null, seen: null, ctx: null};
  // {account}: the account of account play, or during guest play the account Steam recognizes now (shown with its Steam ID where two names could be equal)
  const who = () => ST.acc || ST.seen || null;
  const fill = t => String(t || "").replace(/{game}/g, ST.game).replace(/{account}/g, who() ? who().name : "").replace(/{steam_id}/g, who() ? who().steamId : "");
  const T = (k, f = 'text') => fill((ST.text[k] || {})[f] || '');
  T.raw = k => ST.text[k] || {};
  const tc = t => String(t).toLowerCase().replace(/\b[a-z]/g, c => c.toUpperCase());
  // Steam Input's controllers as the player reads them (bit i of bits is actions[i]), connected before the splash so a controller works
  // from the first screen. The changes are subscribed to first, then the host's current state is asked for: each carries the host's
  // sequence number, and only a newer one replaces what the page has, so neither a controller connected before the window opened nor a
  // change while the answer travels is lost or overwritten by an older state. Only while Steam Input is ready for this game are these the
  // controllers; otherwise (and while no helper says) the player reads controllers itself. A new set of bindings is a new revision, so the
  // button pictures follow a remap.
  function steamPads() {
    let now = null, rev = 0, last = '', seq = -1;
    const take = p => {
      if (!p || typeof p.seq !== 'number' || p.seq <= seq) return; seq = p.seq; ST.input = p.input || null;
      const acts = p.actions || [], key = JSON.stringify((p.list || []).map(x => [x.h, x.profile, x.bind])); if (key !== last) { last = key; rev++; }
      now = p.input !== 'ready' ? null : {list: (p.list || []).map(x => { const act = {}; acts.forEach((a, i) => { act[a] = !!(x.bits & (1 << i)); }); return {h: x.h, profile: x.profile, bind: x.bind, act, menu: act.menu, rev}; })};
    };
    H.steam.onPads(take);
    CCSPLAY.setExternalPads(() => now);
    return Promise.resolve().then(() => H.steam.padsNow && H.steam.padsNow()).then(take, () => {});
  }
  // closing while the account is paused: asked first (KEEP WAITING is where the focus starts); what waits in the host is not saved
  async function closePaused() {
    if (ST.asking) return; ST.asking = true;
    try {
      if (H.closeState) try { H.closeState('asked'); } catch (e) {}
      const c = await CCSUI.ask(T('close_paused', 'title'), T('close_paused'), [{label: T('close_paused', 'close'), value: 'close'}, {label: T('close_paused', 'keep'), value: 'keep'}], {focus: 1});
      if (c !== 'close' || !ST.paused) { if (H.closeState) try { H.closeState('kept'); } catch (e) {} return; }
      try { await H.steam.dropHeld(); } catch (e) {}
      ST.paused = false; ended = true; try { H.quit(); } catch (e) {}
    } finally { ST.asking = false; }
  }
  function showPause() {
    if (ST.screen) { ST.screen.close(); ST.screen = null; }
    const k = ST.why === 'other-account' ? 'paused_other_account' : 'paused_unconfirmed', b = T('close_paused', 'button');
    ST.screen = CCSUI.screen({title: T(k, 'title'), text: T(k) + '\n\n' + T('account_line'), back: () => closePaused(), prompts: 'a=' + tc(b),
      build: api => api.button(b, () => closePaused(), {cls: 'cpui-choice'})});
  }
  async function onAccount(v) {
    if (ST.mode === 'guest') { ST.seen = v.state === 'confirmed' && v.account ? v.account : null; return; }   // recognized: offered at the next pause, no folder changes
    if (!ST.acc) return;   // before the first confirmation no saves are open
    if (v.state === 'confirmed') {
      if (!ST.paused) return;
      // the same account again: a game that was playing goes on (as it was; a menu or screen that was open stays open)
      ST.paused = false; ST.why = null; if (ST.screen) { ST.screen.close(); ST.screen = null; } CCSPLAY.hold(false, {resume: true});
      if (ST.quitAfter) { for (let i = 0; i < 300; i++) { let n = 0; try { n = await H.steam.held(); } catch (e) {} if (!n) break; await new Promise(r => setTimeout(r, 100)); } finish(); }
      return;
    }
    // any other state after the account was confirmed: the game holds still in its menu; its save operations wait in the host
    const why = v.state === 'paused' ? v.why : 'unconfirmed'; if (ST.paused && ST.why === why) return;
    ST.paused = true; ST.why = why; CCSPLAY.hold(true); showPause();
  }
  // the first decision: the account Steam confirms (its own folder), or, with none confirmed, the approved account message and the choice
  // to play as Guest (its warning first; the Guest folder). Nothing is opened, read or written before; a confirmed account never falls
  // back to Guest or Local
  async function steamAccount(g) {
    try { ST.text = (await (await fetch('steam-text.json')).json()).text || {}; } catch (e) { ST.text = {}; }
    ST.game = g.title;
    H.steam.onAccount(v => { onAccount(v).catch(() => {}); });
    let v; try { v = await H.steam.account(); } catch (e) { v = {state: 'unconfirmed', why: 'helper'}; }
    if (v.state === 'confirmed' && v.account) {
      let r; try { r = await H.steam.useAccount(); } catch (e) { r = {ok: false, why: (e && e.ccsWhy) || ''}; }
      if (r && r.ok) { ST.acc = r.account; ST.edition = 'steam:' + r.account.steamId; ST.mode = 'account'; return true; }
      if (r && r.why) { await message(T('folder_refused', 'title'), T('folder_refused').replace('{why}', r.why)); return false; }
      v = {state: 'unconfirmed', why: 'unconfirmed'};   // confirmed, then no longer by the time the folder was asked for
    }
    if (v.state === 'error') { await message(T('folder_refused', 'title'), T('folder_refused').replace('{why}', v.why || '')); return false; }
    if (v.why === 'wrong-app') { await message(T('wrong_app', 'title'), T('wrong_app')); return false; }
    for (;;) {
      if (!(await accountMessage())) return false;
      if ((await askWith(T('guest_warning', 'title'), T('guest_warning'), [{label: T('guest_warning', 'confirm'), value: 'go'}, {label: T('guest_warning', 'back'), value: 'back'}])) !== 'go') continue;
      for (;;) {
        let r; try { r = await H.steam.useGuest(); } catch (e) { r = {ok: false}; }
        if (r && r.ok) { ST.mode = 'guest'; ST.edition = 'guest'; ST.acc = null; sessionLabel(); return true; }
        if ((await askWith(T('guest_save_failure', 'title'), T('guest_save_failure'), [{label: T('guest_save_failure', 'retry'), value: 'retry'}, {label: T('guest_save_failure', 'back'), value: 'back'}])) !== 'retry') break;
      }
    }
  }
  // the approved account message, with PLAY AS GUEST (NO ACCOUNT) and a visible way out, CLOSE GAME (draft wording, its Back): true when
  // Guest is chosen. Both are choices of the common screen (controller, keyboard, touch), with the prompts' pictures of the actual bindings
  async function accountMessage() {
    return (await askWith(T('account_message', 'title'), T('account_message'), [{label: T('guest_button'), value: true}, {label: T('close_paused', 'button'), value: false}])) === true;
  }
  // Guest's session label: shown whenever the game is not being played (its menu, the start choices, the shared screens)
  function sessionLabel() {
    const el = $('session-label'); if (!el) return; el.textContent = T('session_label');
    setInterval(() => { let v = -1; try { v = CCSPLAY.view(); } catch (e) {} el.hidden = ST.mode !== 'guest' || v === 1 || v === 2; }, 200);
  }

  // ---- the screens of a move: a question with sections above or below its choices (CCSUI.screen); the last choice is its Back ----
  function askWith(title, text, choices, {focus = 0, build, after} = {}) {
    return new Promise(res => { let done = false; const answer = v => { if (done) return; done = true; s.close(); res(v); }, backValue = choices[choices.length - 1].value;
      const s = CCSUI.screen({title, text, back: () => answer(backValue), dismiss: () => { if (!done) { done = true; res(backValue); } },
        prompts: 'dpad=Choose;a=Select;b=' + tc(choices[choices.length - 1].label), cls: 'cpui-ask',
        build: api => { if (build) build(api); for (const c of choices) api.button(c.label, () => answer(c.value), {cls: 'cpui-choice'}); if (after) after(api); }});
      if (focus) s.setFocus(focus); });
  }
  const info = k => askWith(T(k, 'title'), T(k), [{label: T(k, 'back'), value: 'back'}]);
  // the account's Steam ID under its name, so two accounts with the same display name are told apart (the account is never chosen by name)
  const idLine = api => { if (who()) api.line(T('account_line')); };
  const when = iso => { const d = new Date(iso); return iso && !isNaN(d) ? d.toLocaleString(undefined, {year: 'numeric', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit', second: '2-digit'}) : T('conflict', 'missing_date'); };
  const choiceName = v => ((ST.text.pictures_question || {}).names || {})[v || 'automatic'] || String(v || '');
  const gameAndRegion = () => ST.ctx ? `${ST.ctx.id.title} (${ST.ctx.id.region})` : ST.game;
  // a slot's name, in the words Saved Progress uses
  const slotName = e => e.slot === '*area' ? T('guest_area') : e.slot === 'cart' || e.kind === 'cart' ? 'Cartridge save' : /^slot[1-4]$/.test(e.slot || '') ? 'Slot ' + e.slot.slice(4) : e.slot === 'continue' ? 'The earlier automatic save' : (e.path || e.game_key || '');
  const stayingSection = (api, refused) => { if (!refused || !refused.length) return; const sec = api.section(T('cannot_move', 'title')); api.line(T('cannot_move'), sec);
    const reasons = T.raw('cannot_move').reasons || {};
    for (const r of refused) api.line(T('cannot_move', 'entry').replace('{game title and region}', gameAndRegion()).replace('{slot name}', slotName(r)).replace('{reason}', reasons[r.why] || reasons.read || ''), sec); };
  const scanWhy = e => ['conflict', 'root', 'identity', 'unbound'].includes(e && e.code) ? 'region' : 'read';
  async function nothingEligible(scan) { await askWith(T('nothing_eligible', 'title'), T('nothing_eligible'), [{label: T('nothing_eligible', 'back'), value: 'back'}], {build: api => stayingSection(api, scan.refused)}); }
  // the Guest folder beside the account's (account play), opened once; null when this Windows user has none
  async function guestStoreForMove() {
    if (ST.gstore !== undefined) return ST.gstore;
    const r = await H.steam.guestOpen(); if (!r || !r.ok) { const e = new Error((r && r.why) || 'guest'); e.ccsWhy = e.message; throw e; }
    const own = f => (...a) => Promise.resolve().then(() => f(...a)).catch(e => { const x = new Error((e && e.message) || String(e)); x.ccsWhy = x.message; throw x; });
    ST.gstore = r.absent ? null : {list: own(() => H.steam.guestList()), limits: own(() => H.steam.guestLimits()), get: own(p => H.steam.guestGet(p)),
      apply: own(j => H.steam.guestApply({op: j.op, p: j.p, to: j.to, bytes: j.u8 || j.bytes}))};
    return ST.gstore;
  }
  // a record in Guest's own offers record (declined / queued / clear); a write that fails is Guest's save failure, with Try Again
  async function offerRecord(g, steamId, what, digest) {
    for (;;) { try { await CCSSaves.offerSet(g, ST.ctx.id, steamId, what, digest); return true; } catch (e) {}
      if ((await askWith(T('guest_save_failure', 'title'), T('guest_save_failure'), [{label: T('guest_save_failure', 'retry'), value: 'retry'}, {label: T('guest_save_failure', 'back'), value: 'back'}])) !== 'retry') return false; }
  }
  // guest play: the offer (or the menu command) queues the move; it is carried out after the next normal start from Steam
  async function guestMove(reason) {
    const C = ST.ctx, acct = ST.seen; let scan;
    // a scan that fails (Guest's records cannot be read or do not name this game) is never taken for an empty Guest: nothing can move,
    // everything stays, with its reason
    try { scan = await CCSSaves.moveScan(C.hostStore, C.id, {steamId: acct ? acct.steamId : null}); }
    catch (e) { await nothingEligible({refused: [{slot: '*area', why: scanWhy(e)}]}); return 'menu'; }
    if (scan.empty) { if (reason === 'menu') await info('guest_empty'); return 'menu'; }
    if (!acct) { await info('menu_no_account'); return 'menu'; }
    if (!scan.entries.length) { if (reason === 'menu') await nothingEligible(scan); return 'menu'; }
    const c = await askWith(T('move_offer', 'title'), T('move_offer'), [{label: T('move_offer', 'confirm'), value: 'go'}, {label: T('move_offer', 'back'), value: 'back'}], {build: idLine});
    if (c !== 'go') { await offerRecord(C.hostStore, acct.steamId, 'declined', scan.digest); return 'menu'; }
    const f = await askWith(T('finish_after_start', 'title'), T('finish_after_start'), [{label: T('finish_after_start', 'save_quit'), value: 'quit'}, {label: T('finish_after_start', 'keep'), value: 'keep'}, {label: T('finish_after_start', 'cancel'), value: 'cancel'}]);
    if (f === 'cancel') { await offerRecord(C.hostStore, acct.steamId, 'declined', scan.digest); return 'menu'; }
    if (!(await offerRecord(C.hostStore, acct.steamId, 'queued', scan.digest))) return 'menu';
    return f;
  }
  // account play (from the menu, an offer at a pause, or the check after a normal start): what moves and the person's choices, asked in
  // order (each conflict, the Button Pictures question, the final check). null when nothing moves; {plan, choices, pictures} to move
  async function prepareMove(reason) {
    for (;;) {   // a plan that cannot be made (Guest's or the account's records cannot be read) is a move not finished, never "nothing to move"
      try { return await prepareMoveIn(reason); }
      catch (e) { if ((await askWith(T('move_failed', 'title'), T('move_failed'), [{label: T('move_failed', 'retry'), value: 'go'}, {label: T('move_failed', 'back'), value: 'back'}])) !== 'go') return null; }
    }
  }
  async function prepareMoveIn(reason) {
    const C = ST.ctx, acct = ST.acc; let g;
    try { g = await guestStoreForMove(); } catch (e) { await askWith(T('move_failed', 'title'), T('move_failed'), [{label: T('move_failed', 'back'), value: 'back'}]); return null; }
    if (!g) { if (reason === 'menu') await info('guest_empty'); return null; }
    const open = await CCSSaves.moveOpen(g, C.id, acct.steamId);
    // Move Needs Finishing only once deletion began (its words say some moved entries could not be deleted); before that, Move Not Finished
    if (open) { const deleting = open.state === 'finished' || open.state === 'deleting', k = deleting ? 'move_unfinished' : 'move_failed';
      return (await askWith(T(k, 'title'), T(k), [{label: T(k, deleting ? 'finish' : 'retry'), value: 'go'}, {label: T(k, 'back'), value: 'back'}])) === 'go' ? {plan: null, resume: true} : null; }
    const plan = await CCSSaves.movePlan(g, C.hostStore, C.id, acct.steamId);
    const decline = () => CCSSaves.offerSet(g, C.id, acct.steamId, 'declined', plan.digest).catch(() => {});
    if (!plan.entries.length) {
      if (reason === 'start') await CCSSaves.offerSet(g, C.id, acct.steamId, 'clear').catch(() => {});
      if (plan.empty || !plan.refused.length) { if (reason !== 'offer') await info('guest_empty'); return null; }
      if (reason !== 'offer') await nothingEligible(plan); return null; }
    if (reason === 'offer') {
      const c = await askWith(T('move_offer', 'title'), T('move_offer'), [{label: T('move_offer', 'confirm'), value: 'go'}, {label: T('move_offer', 'back'), value: 'back'}], {build: idLine});
      if (c !== 'go') { await decline(); return null; } }
    const choices = {};
    for (const c of plan.conflicts) { const v = await conflictScreen(c); if (v === 'cancel') { await decline(); return null; } choices[c.key] = v; }
    let pictures = null;
    if (plan.pictures.question) {
      pictures = await askWith(T('pictures_question', 'title'), T('pictures_question').replace('{account choice}', choiceName(plan.pictures.account)).replace('{guest choice}', choiceName(plan.pictures.guest)),
        [{label: T('pictures_question', 'keep'), value: 'account'}, {label: T('pictures_question', 'use'), value: 'guest'}, {label: T('pictures_question', 'cancel'), value: 'cancel'}]);
      if (pictures === 'cancel') { await decline(); return null; } }
    const p = plan.pictures, result = p.guest !== null && (p.account === null || pictures === 'guest') ? p.guest : p.account;
    const text = T('final_check') + (plan.conflicts.length ? '\n\n' + T('final_check', 'conflicts') : '') + '\n\n' + T('final_check', 'always').replace('{resulting choice}', choiceName(result));
    const go = await askWith(T('final_check', 'title'), text, [{label: T('final_check', 'confirm'), value: 'go'}, {label: T('final_check', 'back'), value: 'back'}], {build: idLine, after: api => stayingSection(api, plan.refused)});
    if (go !== 'go') { await decline(); return null; }
    return {plan, choices, pictures};
  }
  // one conflict, side by side: the account's version stays active unless the person chooses Guest's (KEEP ACCOUNT ACTIVE has the focus)
  function conflictScreen(c) {
    const slot = c.kind === 'cart' ? 'Cartridge save' : slotName({slot: c.slot});
    return askWith(T('conflict', 'title'), T('conflict'), [{label: T('conflict', 'keep'), value: 'account'}, {label: T('conflict', 'use'), value: 'guest'}, {label: T('conflict', 'cancel'), value: 'cancel'}], {
      build: api => { const d = document, t = d.createElement('table'); t.className = 'move-cols';
        const row = (cells, head) => { const tr = d.createElement('tr'); cells.forEach((x, i) => { const td = d.createElement(head || i === 0 ? 'th' : 'td'); td.textContent = x; if (!head && i === 0) td.scope = 'row'; tr.appendChild(td); }); t.appendChild(tr); };
        row(['', T('conflict', 'col_account'), T('conflict', 'col_guest')], true);
        row([T('conflict', 'row_source'), T('conflict', 'source_account'), T('conflict', 'source_guest')]);
        row([T('conflict', 'row_game'), gameAndRegion(), gameAndRegion()]);
        row([T('conflict', 'row_slot'), slot, slot]);
        row([T('conflict', 'row_recorded'), when(c.account.recorded), when(c.guest.recorded)]);
        api.body.appendChild(t); },
      after: api => api.line(T('conflict', 'note'))});
  }
  // the move itself, between sessions: Moving (its stage line), then the result. Returns 'play' or 'back' (both start the game again from
  // the account's progress: Back to Menu is the start choices)
  async function runMove(m) {
    const C = ST.ctx, acct = ST.acc, g = await guestStoreForMove().catch(() => null); let choices = m.choices || {}, pictures = m.pictures || null, plan = m.plan;
    for (;;) {
      if (!g) return 'back';
      let res = null, err = null, attempt = null;
      try { if (!plan) plan = await CCSSaves.movePlan(g, C.hostStore, C.id, acct.steamId); } catch (e) { err = e; }
      if (!err && !plan.open && !plan.entries.length) return 'back';   // nothing left (another start finished it)
      if (!err) { const mv = movingScreen(); attempt = plan.open ? plan.open.id : null;
        try { res = await CCSSaves.moveRun(g, C.hostStore, C.id, plan, {choices, pictures, ok: () => !ST.paused && !!ST.acc, stage: s => mv.set(s)}); }
        catch (e) { err = e; attempt = e.journal || attempt; } finally { mv.close(); } }
      plan = null;
      if (err && err.code === 'account-changed') { await askWith(T('move_account_changed', 'title'), T('move_account_changed').replace(/\{original account\}/g, acct.name), [{label: T('move_account_changed', 'back'), value: 'back'}]); return 'back'; }
      if (err) { const p2 = await CCSSaves.movePlan(g, C.hostStore, C.id, acct.steamId).catch(() => null);
        if (p2 && !p2.open && attempt && p2.done.includes(attempt)) res = {state: 'done'};   // it finished; the error came after
        else { if ((await askWith(T('move_failed', 'title'), T('move_failed'), [{label: T('move_failed', 'retry'), value: 'go'}, {label: T('move_failed', 'back'), value: 'back'}])) === 'go') continue; return 'back'; } }
      if (res.state === 'incomplete') { if ((await askWith(T('move_unfinished', 'title'), T('move_unfinished'), [{label: T('move_unfinished', 'finish'), value: 'go'}, {label: T('move_unfinished', 'back'), value: 'back'}])) === 'go') continue; return 'back'; }
      let stayed = []; try { stayed = (await CCSSaves.moveScan(g, C.id, {steamId: acct.steamId})).refused; } catch (e) {}
      try { const v = await CCSSaves.prefGet(C.hostStore, 'button-pictures'); CCSUI.setPictureChoice(typeof v === 'string' ? v : 'automatic'); } catch (e) {}
      return askWith(T('success', 'title'), T('success') + (stayed.length ? '\n\n' + T('success', 'stayed') : ''), [{label: T('success', 'play'), value: 'play'}, {label: T('success', 'back'), value: 'back'}], {build: api => stayingSection(api, stayed)});
    }
  }
  function movingScreen() {
    let line = null;
    const s = CCSUI.screen({title: T('moving', 'title'), prompts: '', cls: 'cpui-ask', build: api => { line = api.line(''); }});
    return {set: st => { if (line) line.textContent = T('moving', st); }, close: () => s.close()};
  }
  // at a pause (the game's menu opened from play): an offer, when one is due for the account Steam confirms (account play) or recognizes
  // (guest play)
  async function maybeOffer() {
    if (ST.offerBusy || ST.paused || !ST.ctx) return; const acct = ST.mode === 'guest' ? ST.seen : ST.mode === 'account' ? ST.acc : null; if (!acct) return;
    ST.offerBusy = true;
    try { const g = ST.mode === 'guest' ? ST.ctx.hostStore : await guestStoreForMove(); if (!g) return;
      const o = await CCSSaves.offerState(g, ST.ctx.id, acct.steamId); if (!o.offer) return;
      ST.panelWhy = 'offer'; if (!CCSPLAY.openPanel(32)) ST.panelWhy = null; }
    catch (e) {} finally { ST.offerBusy = false; }
  }
  // account play, after the normal start from Steam and before the game: a move queued during guest play is checked again (final check),
  // and an unfinished one is offered to finish
  async function startChecks(pkg) {
    let g; try { g = await guestStoreForMove(); } catch (e) { return; } if (!g) return;
    let open = null, st = null; try { open = await CCSSaves.moveOpen(g, ST.ctx.id, ST.acc.steamId); st = await CCSSaves.offerState(g, ST.ctx.id, ST.acc.steamId); } catch (e) { return; }
    if (!open && !(st && st.queued)) return;
    const gm = pkg.manifest.game;
    try { await CCSSaves.bindRoot(ST.ctx.hostStore, {kind: 'game', edition: ST.edition, game: {game_id: gm.id, region: gm.region, storage_key: gm.storage_key}});   // the account's folder, bound first (a new one)
      const m = await prepareMove('start'); if (m) await runMove(m); }
    catch (e) { await askWith(T('move_failed', 'title'), T('move_failed'), [{label: T('move_failed', 'back'), value: 'back'}]); }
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
    // a host that opens its store first (the web and phone hosts, web-host.js: the game's own storage and its one-writer hold), before anything
    if (H.prepare) { try { await H.prepare(g.storage_key); } catch (e) { $('splash').hidden = true; bare('This game cannot start', (e && (e.ccsWhy || e.message)) || String(e)); return; } }
    // the host's refusals arrive as plain messages (an error crossing to this page keeps only its message): marked as the host's own reason
    const heldWhy = m => m === 'HELD_FULL' ? T('held_full') : m === 'NOT_SAVED' ? T('not_saved') : m;   // the Steam edition's waiting operations, in the screens' words
    const own = f => (...a) => Promise.resolve().then(() => f(...a)).catch(e => { const x = new Error(heldWhy((e && e.message) || String(e))); x.ccsWhy = x.message; throw x; });
    const hostStore = {list: own(() => H.storeList()), limits: own(() => H.storeLimits()), get: own(p => H.storeGet(p)), apply: own(j => H.storeApply({op: j.op, p: j.p, to: j.to, bytes: j.u8 || j.bytes}))};
    // the window's X, also during the splash and a question: a running game's own menu answers it (the host hears 'asked' at once and
    // 'kept' when the person goes back to the game, so time spent choosing is never taken for an unanswered page)
    H.onCloseRequested(() => { if (ST.paused) { closePaused(); return; } if (!CCSPLAY.running() || !CCSPLAY.requestClose(s => { try { H.closeState && H.closeState(s); } catch (e) {} })) finish(); });
    CCSPLAY.unlockAudio();
    if (H.edition === 'steam' && H.steam) await steamPads();   // before the splash: Steam's controllers move through it too
    await splash(pkg, base);
    $('splash').hidden = true;
    if (H.edition === 'steam' && H.steam && !(await steamAccount(g))) { finish(); return; }
    const id = identity(pkg);
    ST.ctx = {hostStore, id};
    if (ST.mode) CCSPLAY.onMenu(() => { maybeOffer(); });
    for (let first = true; ; first = false) {   // once, or again after Saved Progress chose another kept cartridge save or a move ran (the game closes, then it starts again)
      let view;
      if (first && ST.mode === 'account') await startChecks(pkg);   // a queued or unfinished move into this account, before the game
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
      if (ST.quitAfterSession) break;   // SAVE AND QUIT (guest play): the game's own save is written; the app ends
      if (state.move) { const m = state.move; state.move = null; await runMove(m); continue; }   // the game starts again from the account's progress
      const want = state.restart; state.restart = null;
      if (!want) break;
      try { if (want.kind === 'cart') await CCSSaves.useCart(hostStore, id, want.generation); else await CCSSaves.useHeld(hostStore, id, want.generation, want.held); }
      catch (e) { await CCSUI.message('Saved Progress', ((e && (e.ccsWhy || e.message)) || String(e)) + ' The game starts with the save it used before.'); }
    }
    finish();
  }
  boot().catch(e => message('This game cannot start', (e && e.message) || String(e)));
})();
