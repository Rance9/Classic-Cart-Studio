// The web edition's generated service worker (build_game_web.py --mode web), run as built against a stand-in CacheStorage and fetch:
//   cleanup   only THIS game's older build caches go; another game whose storage key starts the same way ("thwaite-other", "thwaite2"),
//             names in any other form (the website's caches, older-style names, malformed ones) and the current build all stay
//   install   every file is checked against the build's SHA-256 before it is kept; one wrong or missing file: the cache is removed and
//             the install fails (a build is all there or not at all)
//   fetch     only this build's own files are answered, and only from its cache
// The bundle is built here from the Thwaite example (an allowed Included Game) with a made-up player file (never run).
//   node --test tests/test_service_worker.js     (CCS_TEST_TMP=<scratch folder>, CCS_PYTHON=<python.exe>)
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
'use strict';
const test = require('node:test'), assert = require('node:assert'), fs = require('fs'), path = require('path'), os = require('os'), vm = require('vm'), cp = require('child_process'), crypto = require('crypto');
const GA = path.join(__dirname, '..'), REPO = path.join(GA, '..', '..');
const ROOT = fs.mkdtempSync(path.join(process.env.CCS_TEST_TMP || os.tmpdir(), 'ccs-sw-'));
const PY = process.env.CCS_PYTHON || 'python';
const SCOPE = 'https://example.invalid/games/thwaite/';

function bundle() {   // the Thwaite example with the web edition, built into ROOT/www
  const src = JSON.parse(fs.readFileSync(path.join(GA, 'examples', 'thwaite', 'package-source.json'), 'utf8'));
  src.distribution.modes = ['local', 'web']; const sp = path.join(ROOT, 'source.json'); fs.writeFileSync(sp, JSON.stringify(src));
  cp.execFileSync(PY, [path.join(GA, 'package', 'author_package.py'), 'build', sp, path.join(ROOT, 'package'), '--root', REPO], {stdio: 'pipe'});
  const wasm = path.join(ROOT, 'ccs-player.wasm'); fs.writeFileSync(wasm, Buffer.from('\0asm\x01\0\0\0made-up stand-in, never run', 'binary'));
  cp.execFileSync(PY, [path.join(GA, 'build_game_web.py'), '--package', path.join(ROOT, 'package'), '--wasm', wasm, '--out', path.join(ROOT, 'www'), '--mode', 'web'], {stdio: 'pipe'});
  return path.join(ROOT, 'www');
}
const WWW = bundle(), CODE = fs.readFileSync(path.join(WWW, 'sw.js'), 'utf8');
const INFO = JSON.parse(fs.readFileSync(path.join(ROOT, 'www.build-info.json'), 'utf8'));
const CURRENT = 'ccs-game/thwaite/' + INFO.build_digest.slice(0, 16);

// the worker in a fresh context: stand-ins for CacheStorage (named caches of url -> Response) and fetch (files of the bundle, or overrides)
function worker({names = [], serve = {}} = {}) {
  const handlers = {}, store = new Map(names.map(n => [n, new Map()])), deleted = [], fetched = [];
  const caches = {
    keys: async () => [...store.keys()],
    open: async n => { if (!store.has(n)) store.set(n, new Map()); const c = store.get(n); return {put: async (u, r) => { c.set(typeof u === 'string' ? u : u.url, r); }, match: async u => c.get(typeof u === 'string' ? u : u.url)}; },
    delete: async n => { deleted.push(n); return store.delete(n); },
  };
  const fetchFn = async req => { const u = typeof req === 'string' ? req : req.url, rel = u.slice(SCOPE.length); fetched.push(rel);
    if (Object.prototype.hasOwnProperty.call(serve, rel)) { const v = serve[rel]; return v === 404 ? new Response('missing', {status: 404}) : new Response(v); }
    const p = path.join(WWW, ...rel.split('/')); return fs.existsSync(p) ? new Response(fs.readFileSync(p)) : new Response('missing', {status: 404}); };
  vm.runInNewContext(CODE, {self: {registration: {scope: SCOPE}, location: {origin: 'https://example.invalid'}, addEventListener: (n, f) => { handlers[n] = f; }},
    URL, Request, Response, fetch: fetchFn, caches, crypto: crypto.webcrypto, Object, Array, Uint8Array, Error, Promise});
  const fire = async (name, extra = {}) => { let p = null, responded = null; handlers[name](Object.assign({waitUntil: x => { p = x; }, respondWith: x => { responded = x; }}, extra)); if (p) await p; return responded; };
  return {fire, store, deleted, fetched};
}

test('cleanup: only this game\'s older build caches are removed', async () => {
  const keep = [CURRENT, 'ccs-game/thwaite-other/0123456789abcdef', 'ccs-game/thwaite2/0123456789abcdef', 'ccs-game/thwait/0123456789abcdef',
    'ccs-game/concentration-room/0123456789abcdef', 'ccs-game-thwaite-0123456789abcdef', 'ccs-game-thwaite-other-0123456789abcdef', 'ccs-site-v12',
    'ccs-game/thwaite/0123456789abcdef-extra', 'ccs-game/thwaite/NOTHEX0000000000', 'ccs-game/thwaite'];
  const old = ['ccs-game/thwaite/0000000000000000', 'ccs-game/thwaite/ffffffffffffffff'];
  const w = worker({names: keep.concat(old)}); await w.fire('activate');
  assert.deepStrictEqual(w.deleted.sort(), old.sort());
  for (const k of keep) assert.ok(w.store.has(k), k + ' kept');
});

test('install: every file of the build is checked and kept; nothing else is fetched', async () => {
  const w = worker(); await w.fire('install');
  const files = Object.keys(INFO.files).filter(f => f !== 'sw.js'), c = w.store.get(CURRENT);
  assert.strictEqual(c.size, files.length); assert.deepStrictEqual(w.fetched.sort(), files.sort());
});

test('install: one file with other bytes, or one missing file, and the build is not installed (its cache removed)', async () => {
  for (const serve of [{'game/rom': 'not this build'}, {'ccs-play.js': 404}]) {
    const w = worker({serve}); await assert.rejects(w.fire('install')); assert.ok(!w.store.has(CURRENT), JSON.stringify(Object.keys(serve)) + ': no partial build kept');
  }
});

test('fetch: this build\'s files from its cache only; other addresses are not answered by the worker', async () => {
  const w = worker(); await w.fire('install');
  const ask = async u => { const r = await w.fire('fetch', {request: new Request(u)}); return r ? await r : null; };
  const idx = await ask(SCOPE); assert.ok(idx && idx.status === 200, 'the start page');
  assert.ok(await ask(SCOPE + 'ccs-play.js?x=1'), 'a listed file (query ignored)');
  assert.strictEqual(await ask(SCOPE + 'not-in-the-build.js'), null, 'an unlisted file is left to the browser');
  assert.strictEqual(await ask('https://example.invalid/games/other/index.html'), null, 'another game\'s address is not answered');
});
