/* The Steam edition's link to its helper (tools/steam-helper, a separate MIT program; the only one that talks to Steam) and the account
 * rules built on it. Nothing here contains or loads Steamworks: the helper is a child process spoken to over its standard input and
 * output (pipes only this process holds), in protocol ccs-steam-helper/1 (tools/steam-helper/PROTOCOL.md).
 *   - The link: starts the helper hidden, sends the hello (a fresh nonce per start, the package's App ID, this process's ID, the action
 *     names), accepts only lines that are exactly the protocol's (length, nonce, sequence, types, values), pings it, and treats a line it
 *     does not accept, a silence or an exit as the helper having stopped: held controls are let go at once, and it is started again (a few
 *     times, then given up). It is stopped with the game; the helper also ends by itself when this process or its pipe ends.
 *   - The account: the first account Steam confirms is this session's account, and only then is its save folder opened. Not being logged
 *     on to Steam's servers changes nothing. If Steam stops confirming that account (another account, no account, the helper stopped),
 *     the session pauses: every save operation waits, in memory, in order; no other account's folder, Guest or Local is opened; and only
 *     that same account confirmed again lets them go on.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const crypto = require('crypto');

const PROTO = 1, LINE_MAX = 8192, HELLO_MS = 5000, PING_MS = 1000, SILENT_MS = 3000;
const RESTARTS = [500, 2000, 5000];   // waits before each new start after the helper stopped; then it is given up
const ACTIONS = ['up', 'down', 'left', 'right', 'a', 'b', 'select', 'start', 'menu'];
const PROFILES = ['steam-deck', 'xbox', 'playstation', 'switch-pro', 'generic'];
const CONTROL = /^(face-(south|east|west|north)|[lr][1-5]|view|menu|guide|dpad(-(up|down|left|right))?|[lr]stick(-(up|down|left|right))?|[lr]track|touchpad|unknown)$/;
const WHY = /^[a-z][a-z-]{0,31}$/, HANDLE = /^[0-9a-f]{1,16}$/;
// Steam Input for this game: only ready comes with controllers; otherwise the player reads controllers itself
const INPUT_STATES = ['starting', 'ready', 'unconfigured', 'unavailable'];

// a SteamID64 of an individual account in the public universe (universe 1, type 1, an account number); as the string the helper sends
function steamIdOk(s) {
  if (typeof s !== 'string' || !/^[1-9][0-9]{16}$/.test(s)) return false;
  const v = BigInt(s); return (v >> 56n) === 1n && ((v >> 52n) & 0xFn) === 1n && (v & 0xFFFFFFFFn) !== 0n;
}
const plainName = s => String(s).replace(/[\u0000-\u001f\u007f-\u009f\u2028\u2029]/g, '').slice(0, 64);

class LineError extends Error {}
const bad = why => { throw new LineError(why); };
const only = (o, keys) => { for (const k of Object.keys(o)) if (!keys.includes(k)) bad('unknown member ' + k); };

// one line from the helper, checked completely: returns {t, ...} or throws LineError. ctx: {nonce, seq (the next expected), actions,
// pads (the handles of the last controllers list), pid (the child's process ID), allowStandin}
function parseLine(line, ctx) {
  if (typeof line !== 'string' || line.length > LINE_MAX) bad('length');
  let m; try { m = JSON.parse(line); } catch (e) { bad('not json'); }
  if (!m || typeof m !== 'object' || Array.isArray(m)) bad('not an object');
  if (m.n !== ctx.nonce) bad('nonce');
  if (m.q !== ctx.seq) bad('sequence');
  if (ctx.seq === 0 && m.t !== 'hello') bad('hello first');
  switch (m.t) {
    case 'hello':
      only(m, ['t', 'n', 'q', 'proto', 'pid', 'backend']);
      if (ctx.seq !== 0) bad('second hello');
      if (m.proto !== PROTO) bad('protocol');
      if (m.pid !== ctx.pid) bad('pid');
      if (m.backend !== 'steam' && !(m.backend === 'standin' && ctx.allowStandin)) bad('backend');
      return {t: 'hello', backend: m.backend};
    case 'identity':
      if (m.state === 'confirmed') {
        only(m, ['t', 'n', 'q', 'state', 'steam_id', 'owner_steam_id', 'name']);
        if (!steamIdOk(m.steam_id)) bad('steam id');
        if (!(m.owner_steam_id === '0' || steamIdOk(m.owner_steam_id))) bad('owner id');
        if (typeof m.name !== 'string' || Buffer.byteLength(m.name) > 400) bad('name');
        return {t: 'identity', state: 'confirmed', steamId: m.steam_id, ownerSteamId: m.owner_steam_id === '0' ? null : m.owner_steam_id, name: plainName(m.name)};
      }
      if (m.state === 'unavailable') { only(m, ['t', 'n', 'q', 'state', 'why']); if (typeof m.why !== 'string' || !WHY.test(m.why)) bad('why'); return {t: 'identity', state: 'unavailable', why: m.why}; }
      return bad('identity state');
    case 'connectivity':
      only(m, ['t', 'n', 'q', 'logged_on']); if (typeof m.logged_on !== 'boolean') bad('logged_on'); return {t: 'connectivity', loggedOn: m.logged_on};
    case 'controllers': {
      only(m, ['t', 'n', 'q', 'active', 'list']);
      if (!Array.isArray(m.list) || m.list.length > 8) bad('list');
      const seen = new Set(), list = [];
      for (const c of m.list) {
        if (!c || typeof c !== 'object' || Array.isArray(c)) bad('controller'); only(c, ['h', 'profile', 'bind']);
        if (typeof c.h !== 'string' || !HANDLE.test(c.h) || c.h === '0' || seen.has(c.h)) bad('handle'); seen.add(c.h);
        if (!PROFILES.includes(c.profile)) bad('profile');
        if (!c.bind || typeof c.bind !== 'object' || Array.isArray(c.bind)) bad('bind');
        const keys = Object.keys(c.bind); if (keys.length !== ctx.actions.length || !ctx.actions.every(a => keys.includes(a))) bad('bind actions');
        const bind = {};
        for (const a of ctx.actions) { const v = c.bind[a]; if (!Array.isArray(v) || v.length > 4 || !v.every(x => typeof x === 'string' && CONTROL.test(x))) bad('bind ' + a); bind[a] = v.slice(); }
        list.push({h: c.h, profile: c.profile, bind});
      }
      if (typeof m.active !== 'string' || !(m.active === '0' || seen.has(m.active))) bad('active');
      return {t: 'controllers', active: m.active === '0' ? null : m.active, list};
    }
    case 'input':
      only(m, ['t', 'n', 'q', 'h', 'bits']);
      if (typeof m.h !== 'string' || !ctx.pads.has(m.h)) bad('input handle');
      if (!Number.isInteger(m.bits) || m.bits < 0 || m.bits >= 2 ** ctx.actions.length) bad('bits');
      return {t: 'input', h: m.h, bits: m.bits};
    case 'pong':
      only(m, ['t', 'n', 'q', 'k']); if (!Number.isInteger(m.k) || m.k < 0 || m.k > ctx.pinged) bad('pong'); return {t: 'pong', k: m.k};
    case 'steam_input':
      only(m, ['t', 'n', 'q', 'state']); if (!INPUT_STATES.includes(m.state)) bad('steam input state'); return {t: 'steam_input', state: m.state};
    case 'health':
      only(m, ['t', 'n', 'q', 'state', 'why']); if (m.state !== 'error' || typeof m.why !== 'string' || !WHY.test(m.why)) bad('health'); return {t: 'health', state: m.state, why: m.why};
    default: return bad('type');
  }
}

// ---- the helper process ----
// opts: {exe (the helper's full path), appId, spawn (child_process.spawn), exists (path -> bool), allowStandin, log, timers, and for tests
// only: restarts (the waits before each new start), silentMs}
// events (on(type, f)): 'hello' {backend}, 'identity', 'connectivity', 'controllers', 'input' (as parseLine returns them), 'down' {why}
// (the helper stopped; it is started again), 'gave-up' {why} (it is not started again), 'pads' (every controller's state, after each change)
function createHelperLink(opts) {
  const T = opts.timers || {setTimeout, clearTimeout, setInterval, clearInterval}, log = opts.log || (() => {});
  const WAITS = opts.restarts || RESTARTS, SILENT = opts.silentMs || SILENT_MS;
  const listeners = {}, emit = (t, v) => { for (const f of (listeners[t] || []).slice()) try { f(v); } catch (e) { log('steam link listener', e && e.message); } };
  let child = null, ctx = null, stopping = false, gaveUp = false, failures = [], timers = {}, pads = new Map(), active = null, starts = 0;
  const clear = () => { for (const k of Object.keys(timers)) { T.clearTimeout(timers[k]); T.clearInterval(timers[k]); } timers = {}; };
  // the controllers now, numbered: seq grows with every change (a snapshot and the changes after it can be put in order); input is Steam
  // Input's state, null while no helper says (the player then reads controllers itself)
  let seq = 0, inputState = null;
  const padsNow = () => ({seq, input: inputState, active, list: [...pads.values()].map(p => ({h: p.h, profile: p.profile, bind: p.bind, bits: p.bits}))});
  const changed = () => { seq++; emit('pads', padsNow()); };
  // held controls are let go whenever the helper is not there (its last state is never kept)
  const dropPads = () => { if (!pads.size && active === null && inputState === null) return; pads = new Map(); active = null; inputState = null; changed(); };

  function start() {
    if (stopping || gaveUp) return;
    if (!opts.exists(opts.exe)) { giveUp('missing'); return; }   // a package without its helper: no account can be confirmed
    const nonce = crypto.randomBytes(16).toString('hex'); starts++;
    let c;
    try { c = opts.spawn(opts.exe, [], {stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true, detached: false, shell: false}); }
    catch (e) { stopped(null, 'spawn'); return; }
    child = c; ctx = {nonce, seq: 0, actions: ACTIONS, pads: new Set(), pid: c.pid, allowStandin: !!opts.allowStandin, pinged: 0, ponged: Date.now(), helloAt: Date.now()};
    let buf = '', ended = false;
    const end = why => { if (ended) return; ended = true; if (child === c) stopped(c, why); };
    c.on('error', () => end('spawn'));
    c.on('exit', (code) => end('exit ' + code));
    c.stdin.on('error', () => {});
    c.stdout.setEncoding('utf8');
    c.stdout.on('data', d => {
      if (ended || child !== c) return;   // a line from an earlier helper never reaches this session
      buf += d; if (buf.length > LINE_MAX * 4 && buf.indexOf('\n') < 0) { log('steam helper line too long'); kill(c); end('line'); return; }
      let i; while ((i = buf.indexOf('\n')) >= 0) { const line = buf.slice(0, i); buf = buf.slice(i + 1); if (!accept(c, line)) { kill(c); end('line'); return; } }
    });
    if (typeof c.pid !== 'number') return;   // spawn failed: its error event follows
    write(c, {t: 'hello', proto: PROTO, nonce, app_id: opts.appId, parent_pid: process.pid, actions: ACTIONS});
    timers.hello = T.setTimeout(() => { if (child === c && ctx.seq === 0) { log('steam helper: no hello'); kill(c); end('no hello'); } }, HELLO_MS);
  }
  function accept(c, line) {
    let m; try { m = parseLine(line, ctx); } catch (e) { log('steam helper line refused:', e.message); return false; }
    ctx.seq++;
    switch (m.t) {
      case 'hello': T.clearTimeout(timers.hello); log('steam helper started', m.backend, 'pid', c.pid);
        timers.ping = T.setInterval(() => { if (child !== c) return; if (Date.now() - ctx.ponged > SILENT) { log('steam helper stopped answering'); kill(c); return; } ctx.pinged++; write(c, {t: 'ping', k: ctx.pinged}); }, PING_MS);
        emit('hello', m); break;
      case 'pong': ctx.ponged = Date.now(); break;
      case 'controllers': {
        ctx.pads = new Set(m.list.map(p => p.h)); const next = new Map();
        for (const p of m.list) next.set(p.h, {h: p.h, profile: p.profile, bind: p.bind, bits: (pads.get(p.h) || {}).bits || 0});
        if (inputState !== 'ready' && m.list.length) { log('steam helper reported controllers while Steam Input is', inputState); return false; }
        pads = next; active = m.active; emit('controllers', m); changed(); break; }
      case 'input': { const p = pads.get(m.h); if (p && p.bits !== m.bits) { p.bits = m.bits; changed(); } break; }
      case 'steam_input': if (m.state !== inputState) { inputState = m.state; if (m.state !== 'ready') { pads = new Map(); active = null; } emit('steam-input', m); changed(); } break;
      case 'health': log('steam helper reports', m.why); return false;   // it ends itself; counted as stopped
      default: emit(m.t, m);
    }
    return true;
  }
  function write(c, o) { try { c.stdin.write(JSON.stringify(o) + '\n'); } catch (e) {} }
  function kill(c) { try { c.kill(); } catch (e) {} }   // only this helper, by its own process handle: never Steam or another program
  function stopped(c, why) {
    clear(); child = null; dropPads(); if (stopping) return;
    log('steam helper stopped:', why);
    const now = Date.now(); failures = failures.filter(t => now - t < 60000); failures.push(now);
    if (failures.length > WAITS.length) { giveUp(why); return; }
    emit('down', {why});
    timers.restart = T.setTimeout(start, WAITS[failures.length - 1]);
  }
  function giveUp(why) { gaveUp = true; clear(); dropPads(); log('steam helper given up:', why); emit('gave-up', {why}); }
  return {
    on(t, f) { (listeners[t] = listeners[t] || []).push(f); },
    start,
    // the game ends: bye, the pipe closed (the helper ends on either), and only if it is still there a moment later, this helper ended
    stop() { stopping = true; clear(); const c = child; child = null; dropPads(); if (!c) return; write(c, {t: 'bye'}); try { c.stdin.end(); } catch (e) {}
      const t = T.setTimeout(() => kill(c), 1000); c.on('exit', () => T.clearTimeout(t)); },
    pads: padsNow,
    get running() { return !!child && !!ctx && ctx.seq > 0; },
    get starts() { return starts; },
  };
}

// ---- the account of this session ----
// states: waiting (nothing decided yet), unconfirmed (no account was confirmed: {why}), confirmed (the session's account is the one
// Steam confirms now), paused (the session's account is not confirmed now: {why: 'other-account' | 'unconfirmed' | 'helper'})
function createAccount(link, {log = () => {}, firstWaitMs = 8000, timers} = {}) {
  const T = timers || {setTimeout, clearTimeout};
  const listeners = [], emit = () => { for (const f of listeners.slice()) try { f(view()); } catch (e) { log('account listener', e && e.message); } };
  let state = 'waiting', why = null, session = null, loggedOn = null, waiters = [], firstTimer = null;
  const view = () => ({state, why, account: session ? {steamId: session.steamId, name: session.name, ownerSteamId: session.ownerSteamId} : null, loggedOn});
  const set = (s, w) => { if (s === state && w === why) return; log('account', state, '->', s, w || ''); state = s; why = w || null; if (s !== 'waiting') { for (const r of waiters.splice(0)) r(view()); if (firstTimer) { T.clearTimeout(firstTimer); firstTimer = null; } } emit(); };
  link.on('identity', m => {
    if (m.state === 'confirmed') {
      if (!session) { session = {steamId: m.steamId, name: m.name, ownerSteamId: m.ownerSteamId}; set('confirmed'); return; }
      if (m.steamId === session.steamId) { session.name = m.name; set('confirmed'); return; }
      set('paused', 'other-account'); return;   // another account's saves are never opened: the session waits for its own
    }
    if (!session) { if (m.why !== 'starting') set('unconfirmed', m.why); return; }
    set('paused', 'unconfirmed');
  });
  link.on('connectivity', m => { loggedOn = m.loggedOn; emit(); });   // reported only: not being logged on is not losing the account
  link.on('down', () => { if (session) set('paused', 'helper'); });
  link.on('gave-up', m => { if (session) set('paused', 'helper'); else set('unconfirmed', m.why === 'missing' ? 'no-helper' : 'helper'); });
  return {
    on(f) { listeners.push(f); },
    view,
    get state() { return state; },
    // the first decision: confirmed or unconfirmed (no confirmation within firstWaitMs is unconfirmed)
    first() { if (state !== 'waiting') return Promise.resolve(view()); if (!firstTimer) firstTimer = T.setTimeout(() => { firstTimer = null; if (state === 'waiting') set('unconfirmed', 'timeout'); }, firstWaitMs);
      return new Promise(r => waiters.push(r)); },
  };
}

// ---- the session's save store while the account may pause: every operation in order; while the account is not confirmed they wait in
// memory (nothing is read or written anywhere) and go on, in order, once that same account is confirmed again ----
function holdingStore(store, account, {maxHeldBytes = 64 * 1024 * 1024, log = () => {}} = {}) {
  const q = []; let heldBytes = 0, running = false;
  const size = a => { try { const j = a[0]; return j && j.bytes ? (j.bytes.byteLength || j.bytes.length || 0) : 0; } catch (e) { return 0; } };
  async function drain() {
    if (running) return; running = true;
    try { while (q.length && account.state === 'confirmed') { const it = q.shift(); heldBytes -= it.bytes; try { it.res(await store[it.op](...it.args)); } catch (e) { it.rej(e); } } }
    finally { running = false; }
  }
  account.on(v => { if (v.state === 'confirmed' && q.length) { log('account confirmed again: held save operations go on', q.length); drain(); } });
  const call = op => (...args) => {
    if (account.state === 'confirmed' && !q.length && !running) return Promise.resolve().then(() => store[op](...args));
    const bytes = op === 'apply' ? size(args) : 0;
    if (heldBytes + bytes > maxHeldBytes) { const e = new Error('held'); e.ccsWhy = 'HELD_FULL'; return Promise.reject(e); }
    heldBytes += bytes; return new Promise((res, rej) => { q.push({op, args, res, rej, bytes}); drain(); });
  };
  return {list: call('list'), limits: call('limits'), get: call('get'), apply: call('apply'),
    held: () => q.filter(x => x.op === 'apply').length, heldBytes: () => heldBytes,
    // the game ends while the account is paused: what is held is not written anywhere (this says how much that was)
    dropHeld() { const n = q.filter(x => x.op === 'apply').length; for (const it of q.splice(0)) { const e = new Error('not saved'); e.ccsWhy = 'NOT_SAVED'; it.rej(e); } heldBytes = 0; return n; }};
}

module.exports = {PROTO, ACTIONS, PROFILES, CONTROL, steamIdOk, parseLine, LineError, createHelperLink, createAccount, holdingStore};
