"""Install on Console, Sync Saves: what the page says and offers about cartridge saves, from the page's own code in install.js.

The Sync Saves section of install.js (syImport, syOutcomeHtml, syChoose, sySendHtml, syPlanScan, sySentHtml, syWire and the Sync Saves
screen) and Options part 1 run with the page's own generated English messages, over a stand-in of this computer's saved games
(PSV.library) and of the app's answers (hkPost). No console, worker or saved games folder is used; every game and save is made up here.

1. A read: the saves only the console has, or only the console changed, are added to this computer, and the line names them (singular or
   plural) with how to continue a game here. When an added save takes the place of one in use, the line says the earlier save is kept.
   Games whose save differs in the two places, a save of a game this computer does not have, a save that could not be checked and
   nothing new each have their own line, and only the lines that apply are shown. A title shared by two versions is named with its
   version.
2. No room in the saved games folder: the game's save is not added, and the line comes with Check Again (also when the person chose
   that save). A game open on this computer leaves everything as it is, said with Check Again. A read that could not be compared says
   so, with Check Again.
3. Selection: every "Send this save" box starts unchecked, and no control checks them all. After Use This Computer's Save, or Add to
   Review for a save the console no longer has, that game's box is checked and every other box stays unchecked. A box the person
   unchecks stays unchecked, and one the person checks stays checked. Decide Later and Use the Console's Save send nothing. Send
   Selected Saves can be pressed only with a box checked, the backup verified and the console service ready. A newer read starts every
   box unchecked again.
4. Review: "Saves to send to {console}" lists only games the plan places where Classic Cart Studio's game player runs them, each with
   Add or Replace and where it opens (CCS HOME, or Original Menu with Classic Cart Studio's game player). A game opened from Original
   Menu on the console's own emulator gets no box and no question. A game new to the console with a save here is offered as Add. The
   size line shows once a box is checked.
5. After a send: only the lines that apply, with the buttons the wording names. The result is green only when every save was sent and
   checked.
6. Options on a Super NES Classic: the Original Menu choice is offered there (Help, install.p015).
7. A save here played on after the comparison showed it (the same generation, other bytes): Use the Console's Save takes nothing, the newer
   progress stays in use, the game is compared again and asked about as it is now (the same answer then takes it); a read's own import does
   the same, and the game is asked about instead of being brought in.
8. A game the console opens with an earlier copy of the game player: its save still comes here (an import, Use the Console's Save, Copy to
   This Computer, Decide Later), no choice or box sends to it outside a review, each says why and what to do (Update on Console); a review
   whose plan puts it in the current game player offers it as any other game.

  python tools/rom-pipeline/test_sync_saves_page.py [--source path/to/install.js]
"""
import json, os, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L10N

JS = r"""
const vm = require('vm'), crypto = require('crypto'), fs = require('fs');
const s = fs.readFileSync(process.argv[1], 'utf8');
const cut = (from, to, incl) => { const i = s.indexOf(from); if (i < 0) throw Error('not found: ' + from); const j = s.indexOf(to, i + from.length); if (j < 0) throw Error('not found: ' + to); return s.slice(i, incl ? j + to.length : j); };
const l10n = cut('/* ccs-l10n:begin */', '/* ccs-l10n:end */');
const sync = (() => { const i = s.indexOf('// ==== Sync Saves'), k = s.indexOf('async function syFromCvw(', i), j = s.indexOf('\n', k); if (i < 0 || k < 0 || j < 0) throw Error('not found: the Sync Saves section'); return s.slice(i, j); })();
const opts = [cut('function hakchiOn(', '\n'), cut('function hakchiBoxHtml(', 'function wireHakchiBox('), cut('function addonsPageHtml(', '${hakchiBoxHtml()}`; }', true), cut('WZS.addons=()=>', 'WZS.startup=')].join('\n');
const text = h => String(h).replace(/<[^>]*>/g, ' ').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&#39;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ').trim();
const sha = b => crypto.createHash('sha256').update(Buffer.from(b)).digest('hex');
const H = x => x.repeat(32), CON = 'Super NES Classic';
const A = H('a1'), A2 = H('a2'), B = H('b2'), C = H('c3'), D = H('d4'), E = H('e5'), F = H('f6'), G = H('07'), HH = H('08'), I = H('09'), J = H('0a'), K = H('0b'), M = H('0c');
const con = {}, posts = [], calls = []; let html = '', live = [];
const bytes = (n, v) => { const b = Buffer.alloc(n, 0); for (let i = 0; i < 64; i++) b[i] = (v * 7 + i) & 255; return b; };
const onCon = (cs, n, v) => { const b = bytes(n, v); con[cs] = b; return { state: 'ok', sha256: sha(b), size: n }; };
const game = (cs, title, more) => Object.assign({ content_sha256: cs, system: 'snes', title, version_label: '', local: true }, more);
// the comparison of one read (save_sync.compare's rows), and this computer's saves in use (the model's cartState)
const rows0 = () => [
  game(A, 'Alpha Quest', { version_label: 'Rev 0', status: 'only-console', action: 'import', console: onCon(A, 8192, 1), pc: null, cart_bytes: 8192 }),
  game(A2, 'Alpha Quest', { version_label: 'Rev 1', status: 'same', action: 'none', console: onCon(A2, 8192, 2), pc: { sha256: sha(bytes(8192, 2)), generation: 'g-a2', size: 8192 }, cart_bytes: 8192 }),
  game(B, 'Beta Run', { status: 'changed-console', action: 'import', console: onCon(B, 8192, 3), pc: { sha256: H('e2'), generation: 'g-b', size: 8192 }, cart_bytes: 8192 }),
  game(C, 'Gamma Saga', { status: 'changed-both', action: 'ask', kind: 'changed', ask: true, console: onCon(C, 524800, 4), pc: { sha256: H('e3'), generation: 'g-c', size: 524800 }, cart_bytes: 524800 }),
  game(D, 'Delta Isle', { status: 'changed-pc', action: 'offer', console: onCon(D, 8192, 5), pc: { sha256: H('e4'), generation: 'g-d', size: 8192 }, cart_bytes: 8192 }),
  game(E, 'Epsilon', { status: 'only-pc', action: 'offer', console: { state: 'none' }, pc: { sha256: H('e5'), generation: 'g-e', size: 32768 }, cart_bytes: 32768 }),
  game(F, 'Zeta Tower', { status: 'only-console', action: 'hold', local: false, console: onCon(F, 8192, 6) }),
  game(G, 'Eta Fields', { status: 'unchecked', action: 'blocked', why: 'busy', console: { state: 'busy' } }),
  game(HH, 'Theta Gate', { status: 'gone-console', action: 'ask', kind: 'gone-console', ask: true, console: { state: 'none' }, pc: { sha256: H('e8'), generation: 'g-h', size: 8192 }, cart_bytes: 8192 }),
  game(I, 'Iota Keep', { status: 'same', action: 'none', console: onCon(I, 8192, 7), pc: { sha256: sha(bytes(8192, 7)), generation: 'g-i', size: 8192 }, cart_bytes: 8192 }),
  game(J, 'Kappa Peaks', { status: 'different', action: 'ask', kind: 'different', ask: true, console: onCon(J, 8192, 8), pc: { sha256: H('ea'), generation: 'g-j', size: 8192 }, cart_bytes: 8192 }),
  game(K, 'Lambda', { status: 'gone-pc', action: 'ask', kind: 'gone-pc', ask: true, console: onCon(K, 8192, 9), pc: null, cart_bytes: 8192 })];
const pcAt = () => ({ [A2]: { generation: 'g-a2', sha256: sha(bytes(8192, 2)), length: 8192 }, [B]: { generation: 'g-b', sha256: H('e2'), length: 8192 }, [C]: { generation: 'g-c', sha256: H('e3'), length: 524800 },
  [D]: { generation: 'g-d', sha256: H('e4'), length: 8192 }, [E]: { generation: 'g-e', sha256: H('e5'), length: 32768 }, [HH]: { generation: 'g-h', sha256: H('e8'), length: 8192 },
  [I]: { generation: 'g-i', sha256: sha(bytes(8192, 7)), length: 8192 }, [J]: { generation: 'g-j', sha256: H('ea'), length: 8192 }, [M]: { generation: 'g-m', sha256: H('ec'), length: 8192 } });
let rows = rows0();
const lib = { busy: false, full: new Set(), pc: pcAt(), adds: [], refused: [], keeps: [], opens: 0, closes: 0,
  async open() { if (lib.busy) { const e = Error('busy'); e.code = 'busy'; throw e; } lib.opens++; }, async close() { lib.closes++; },
  id: (cs, title) => ({ content_sha256: cs, build_content_sha256: cs, cart_layout: null, title }),
  async cartState(id) { const p = lib.pc[id.content_sha256]; return { ok: true, active: p ? Object.assign({}, p) : null }; },
  async consoleAdd(id, u8, expect) { const cs = id.content_sha256; if (lib.full.has(cs)) { const e = Error('full'); e.code = 'full'; throw e; }
    const cur = lib.pc[cs] || null, shown = expect === null ? cur === null : !!(expect && cur && expect.generation === cur.generation && expect.sha256 === cur.sha256 && expect.length === cur.length);
    if (!shown) { lib.refused.push({ cs, expect }); const e = Error('changed'); e.code = 'changed'; throw e; }   // (the model: only exactly the save shown is replaced)
    const h = sha(u8), prev = cur ? cur.generation : null; lib.adds.push({ cs, sha256: h, expect }); lib.pc[cs] = { generation: 'g-' + h.slice(0, 8), sha256: h, length: u8.length };
    return { status: 'added', generation: lib.pc[cs].generation, sha256: h, previous: prev }; },
  async consoleKeep(id, u8) { const h = sha(u8); lib.keeps.push({ cs: id.content_sha256, sha256: h }); return { generation: 'k-' + h.slice(0, 8), sha256: h }; } };
let cmpNext = [];   // the rows of the next comparisons, when they differ from rows (this computer's saves changed in between)
const hkPost = async (url, body) => { const op = url.split('/').pop(); posts.push({ op, body: JSON.parse(JSON.stringify(body)) });
  if (op === 'saves-compare') return { ok: true, items: JSON.parse(JSON.stringify(cmpNext.length ? cmpNext.shift() : rows)), orphans: [] };
  if (op === 'saves-bytes') { const b = con[body.content_sha256]; return b ? { ok: true, sha256: sha(b), size: b.length, b64: b.toString('base64') } : { ok: false }; }
  if (op === 'saves-commit') return { ok: true };
  if (op === 'backup-status') return { ok: true, backup: { ok: true, made: '2026-12-20T10:00:00Z' } };
  throw Error('not expected here: ' + op); };
// the page's own buttons and boxes, as syWire finds them in what was drawn last
function elements(sel) { const out = [];
  if (sel === '#wzC [data-sypick]') for (const m of html.matchAll(/<input type="checkbox" data-sypick="([0-9a-f]{64})"\s*(checked)?/g)) out.push({ dataset: { sypick: m[1] }, checked: !!m[2] });
  else if (sel === '#wzC [data-sy]') for (const m of html.matchAll(/data-sy="([a-z]+)"/g)) out.push({ dataset: { sy: m[1] } });
  else if (sel === '#wzC [data-sychoose]') for (const m of html.matchAll(/data-sycs="([0-9a-f]{64})" data-sychoose="([a-z]+)"/g)) out.push({ dataset: { sycs: m[1], sychoose: m[2] } });
  else throw Error('selector ' + sel);
  live.push(...out); return out; }
const cx = { esc: x => String(x).replace(/[&<>"']/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[m])),
  fmtB: n => String(n) + ' B', stLabel: k => k, wzSinceHtml: () => '', wzService: () => '', connHtml: () => '', wzTargetHtml: () => '', wzBkDay: () => 'December 20',
  consoleService: () => cx.service, service: 'ready', wzConName: () => CON, wzLive: () => true, wzIdentify: async () => { calls.push('identify'); },
  wzToolsEnter: k => calls.push('tools:' + k), wzGo: k => calls.push('go:' + k), wzClose: () => calls.push('close'), wzWatch: () => {}, wzTimer: () => {}, procSet: () => {},
  wzBtActive: () => false, wzCanGo: () => true, cvwStop: () => {}, closeColl: () => {}, wzStart: async () => {}, $: () => null,
  wzDraw: () => { if (cx.WZ.screen === 't-sync') html = cx.WZS['t-sync']().html; }, psvUnB64: b => new Uint8Array(Buffer.from(b, 'base64')),
  PSV: { library: lib }, hkPost, document: { querySelectorAll: elements },
  WZ: { screen: 't-sync', mode: 'tools', sid: 1, syInst: 1, target: { ok: true, label: 'console-1', identity: { model_name: CON, model: 'SNES' } }, ts: {} },
  WZS: {}, WZE: {}, CONSOLE: { addons: { mod: true, nucleus: 'none' }, hakchi: null, addonsNow: {} }, NHP: { music: true },
  thPickHtml: () => '', wzQuiet: () => ({ label: 'Cancel' }), wireAddonPages: () => {},
  Date, Math, Number, String, Object, Array, JSON, Promise, Set, Map, Error, RegExp, Uint8Array, Buffer };
vm.createContext(cx);
vm.runInContext(l10n + '\n' + sync + '\n' + opts + '\nthis.SY=SY;', cx);
const SY = cx.SY, obs = {};
const render = () => { const v = cx.WZS['t-sync'](); html = v.html; return v; };
const boxes = h => [...String(h).matchAll(/<input type="checkbox" data-sypick="([0-9a-f]{64})"\s*(checked)?/g)].map(m => ({ cs: m[1], on: !!m[2] }));
const wire = () => { live = []; cx.syWire(); return live; };
const box = (cs, on) => { const b = wire().find(e => e.dataset.sypick === cs); if (!b) throw Error('no box for ' + cs.slice(0, 4)); b.checked = on; b.onchange(); };
const click = async (cs, how) => { const b = wire().find(e => e.dataset.sycs === cs && e.dataset.sychoose === how); if (!b) throw Error('no button ' + how + ' for ' + cs.slice(0, 4)); await b.onclick(); };
const read = async (sv) => { posts.length = 0; await cx.syImport(sv || { ok: true, run: 'run-' + Math.random().toString(16).slice(2, 8), items: rows.map(r => ({ content_sha256: r.content_sha256, title: r.title })), orphans: [], unchecked: 0 }, 'console-1', () => true, m => { m.owner = cx.syOwn(); SY.s = m; SY.bk = null; }); return SY.s; };
const bkOk = () => { SY.bk = { owner: cx.syOwn(), label: 'console-1', state: 'ok', backup: { ok: true, made: '2026-12-20T10:00:00Z' }, at: Date.now() }; };
const view = (v) => ({ text: text(html), html, boxes: boxes(html), primary: v.primary ? { label: v.primary.label, ok: !!v.primary.ok } : null });
(async () => {
  // 1. the first read: what is added, what is said
  let s0 = await read();
  obs.read = { phase: s0.phase, added: s0.added.map(r => r.content_sha256), previous: s0.previous, commits: posts.filter(p => p.op === 'saves-commit').map(p => p.body.results),
    adds: lib.adds.map(a => a.cs), outcome: text(cx.syOutcomeHtml(s0, CON, 'wz')), outcomeHtml: cx.syOutcomeHtml(s0, CON, 'wz') };
  // 3. the Sync Saves screen: no box checked; then the person's choices
  cx.WZ.ts = {}; bkOk(); obs.screen = view(render());
  posts.length = 0; await click(C, 'pc'); obs.usePc = view(render()); obs.usePcPosts = posts.filter(p => p.op === 'saves-commit').map(p => p.body.results);
  await click(HH, 'pc'); obs.addReview = view(render());
  box(C, false); obs.uncheck = view(render());
  box(D, true); obs.check = view(render());
  render(); obs.redraw = view(render());
  posts.length = 0; await click(J, 'later'); obs.later = view(render()); obs.laterPosts = posts.filter(p => p.op === 'saves-commit').map(p => p.body.results);
  const before = lib.adds.length; posts.length = 0; await click(K, 'copy'); obs.copy = view(render()); obs.copyAdds = lib.adds.slice(before).map(a => a.cs); obs.copyPosts = posts.filter(p => p.op === 'saves-commit').map(p => p.body.results);
  SY.bk.state = 'needed'; obs.bkNeeded = view(render()); bkOk(); cx.service = 'starting'; obs.notReady = view(render()); cx.service = 'ready';
  // a newer read: every box unchecked again, and a choice whose save cannot be added for lack of room
  lib.pc = pcAt(); let s1 = await read(); render(); obs.reread = view(render());
  lib.full.add(J); posts.length = 0; await click(J, 'console'); obs.noRoomChoice = view(render()); obs.noRoomTaken = !!s1.rows.find(r => r.content_sha256 === J).taken; lib.full.clear();
  // 2. no room at a read; a game open here; a read that could not be compared; nothing new
  lib.pc = pcAt(); lib.full.add(A); let s2 = await read(); lib.full.clear();
  obs.noRoom = { added: s2.added.map(r => r.content_sha256), full: s2.full.map(r => r.content_sha256), outcome: text(cx.syOutcomeHtml(s2, CON, 'wz')), html: cx.syOutcomeHtml(s2, CON, 'wz') };
  lib.busy = true; let s3 = await read(); lib.busy = false; obs.pcBusy = { phase: s3.phase, outcome: text(cx.syOutcomeHtml(s3, CON, 'wz')), html: cx.syOutcomeHtml(s3, CON, 'wz') };
  let s4 = await read({ ok: false }); obs.failed = { phase: s4.phase, outcome: text(cx.syOutcomeHtml(s4, CON, 'wz')), html: cx.syOutcomeHtml(s4, CON, 'wz') };
  const keep = rows; rows = keep.filter(r => r.status === 'same'); let s5 = await read(); obs.nothing = text(cx.syOutcomeHtml(s5, CON, 'wz')); rows = keep;
  // 4. the review: the plan's games where Classic Cart Studio's game player runs them
  lib.pc = pcAt(); let s6 = await read(); html = cx.sySendHtml(null, CON); await click(C, 'pc');
  const plan = { hash: 'plan-1', placement: { rows: [{ content_sha256: D, title: 'Delta Isle', home: true }, { content_sha256: E, title: 'Epsilon', menu: 'player' },
    { content_sha256: C, title: 'Gamma Saga', menu: 'native' }, { content_sha256: M, title: 'Mu Station', home: true }] } };
  html = cx.sySendHtml(plan, CON); obs.review = { text: text(html), boxes: boxes(html) };
  await cx.syPlanScan(plan, () => true); html = cx.sySendHtml(plan, CON); obs.reviewNew = { text: text(html), boxes: boxes(html) };
  box(D, true); html = cx.sySendHtml(plan, CON); box(M, true); html = cx.sySendHtml(plan, CON); obs.reviewPicked = { text: text(html), boxes: boxes(html), picked: cx.syPicked(plan).map(x => [x.cs, x.op, x.route && (x.route.home ? 'home' : x.route.menu)]) };
  // 5. after a send
  const picks = [{ cs: D, title: 'Delta Isle' }, { cs: E, title: 'Epsilon' }], one = [{ cs: D, title: 'Delta Isle' }];
  const sent = (res, p, after) => { const h = cx.sySentHtml({ results: res }, CON, p || picks, !!after); return { text: text(h), cls: (/class="msg (\w+)"/.exec(h) || [])[1] || null, btns: [...h.matchAll(/data-sy="([a-z]+)"/g)].map(m => m[1]) }; };
  obs.sent = { all: sent({ [D]: { state: 'sent' }, [E]: { state: 'sent' } }), one: sent({ [D]: { state: 'sent' } }, one), changed: sent({ [D]: { state: 'changed' } }, one),
    protect: sent({ [D]: { state: 'protect' } }, one), uncertain: sent({ [D]: { state: 'uncertain' } }, one), pcBusy: sent({ [D]: { state: 'pc-busy' }, [E]: { state: 'pc-busy' } }),
    consoleBusy: sent({ [D]: { state: 'console-busy' }, [E]: { state: 'console-busy' } }), partial: sent({ [D]: { state: 'sent' }, [E]: { state: 'changed' } }),
    failed: sent({ [D]: { state: 'failed' } }, one), notThere: sent({ [D]: { state: 'not-eligible' } }, one), notKept: sent({ [D]: { state: 'not-eligible', why: 'player' } }, one), after: sent({ [D]: { state: 'sent' }, [E]: { state: 'uncertain' } }, picks, true) };
  // 7. a save here played on after the comparison showed it: the same generation, other bytes
  const pick = r => r && { action: r.action, kind: r.kind || null, pc: r.pc, taken: !!r.taken, failed: !!r.failed };
  rows = rows0(); lib.pc = pcAt(); let s7 = await read(); cx.WZ.ts = {}; bkOk(); render();
  lib.pc[J] = { generation: 'g-j', sha256: H('eb'), length: 8192 };   // played here since
  rows = rows0().map(r => r.content_sha256 === J ? Object.assign(r, { pc: { sha256: H('eb'), generation: 'g-j', size: 8192 } }) : r);
  let a7 = lib.adds.length, f7 = lib.refused.length; posts.length = 0; await click(J, 'console');
  obs.stale = { view: view(render()), adds: lib.adds.slice(a7).map(a => a.cs), refused: lib.refused.slice(f7), ops: posts.map(p => p.op), pcNow: lib.pc[J],
    row: pick(s7.rows.find(r => r.content_sha256 === J)), choice: s7.choices[J] || null };
  a7 = lib.adds.length; posts.length = 0; await click(J, 'console');
  obs.staleThen = { view: view(render()), adds: lib.adds.slice(a7).map(a => ({ cs: a.cs, expect: a.expect })), commits: posts.filter(p => p.op === 'saves-commit').map(p => p.body.results), pcNow: lib.pc[J] };
  // a read's own import of a save the console alone changed, while this computer's was played on after the comparison
  rows = rows0(); lib.pc = pcAt(); lib.pc[B] = { generation: 'g-b', sha256: H('f2'), length: 8192 };
  cmpNext = [rows0(), rows0().map(r => r.content_sha256 === B ? Object.assign(r, { status: 'different', action: 'ask', kind: 'different', ask: true, pc: { sha256: H('f2'), generation: 'g-b', size: 8192 } }) : r)];
  f7 = lib.refused.length; let s8 = await read(); cmpNext = [];
  obs.importMoved = { added: s8.added.map(r => r.content_sha256), row: pick(s8.rows.find(r => r.content_sha256 === B)), refused: lib.refused.slice(f7).map(x => x.cs), pcNow: lib.pc[B],
    compares: posts.filter(p => p.op === 'saves-compare').length, commits: posts.filter(p => p.op === 'saves-commit').map(p => Object.keys(p.body.results).sort()), outcome: text(cx.syOutcomeHtml(s8, CON, 'wz')) };
  // 8. games an earlier copy of the game player opens on the console (D: only here; J: a different save each side; HH: gone from the console; B: changed there)
  const oldOf = new Set([B, D, J, HH]);
  rows = rows0().map(r => oldOf.has(r.content_sha256) ? Object.assign(r, { receives: false }) : r); lib.pc = pcAt();
  let s9 = await read(); cx.WZ.ts = {}; bkOk();
  obs.old = view(render()); obs.oldAdded = s9.added.map(r => r.content_sha256);
  obs.oldBtns = [...obs.old.html.matchAll(/data-sycs="([0-9a-f]{64})" data-sychoose="([a-z]+)"/g)].map(m => [m[1], m[2]]);
  const planOld = { hash: 'plan-old', placement: { rows: [{ content_sha256: D, title: 'Delta Isle', home: true }, { content_sha256: J, title: 'Kappa Peaks', home: true }, { content_sha256: HH, title: 'Theta Gate', home: true }] } };
  html = cx.sySendHtml(planOld, CON); obs.oldReview = { text: text(html), boxes: boxes(html), btns: [...html.matchAll(/data-sycs="([0-9a-f]{64})" data-sychoose="([a-z]+)"/g)].map(m => [m[1], m[2]]) };
  render(); a7 = lib.adds.length; posts.length = 0; await click(J, 'console');
  obs.oldConsole = { view: view(render()), adds: lib.adds.slice(a7).map(a => a.cs), commits: posts.filter(p => p.op === 'saves-commit').map(p => p.body.results) };
  posts.length = 0; await click(HH, 'later'); obs.oldLater = { view: view(render()), commits: posts.filter(p => p.op === 'saves-commit').map(p => p.body.results) };
  obs.oldProblem = text(cx.syProblemLine('player', 'Delta Isle'));
  // 6. Options part 1 on a Super NES Classic
  cx.WZ.screen = 'addons'; cx.WZ.mode = 'real';
  const o1 = cx.WZS.addons(); cx.CONSOLE.addons.mod = false; const o2 = cx.WZS.addons(); cx.CONSOLE.addons.mod = true;
  obs.options = { withMod: { box: /id="cHakchi"/.test(o1.html), text: text(o1.html) }, withoutMod: { box: /id="cHakchi"/.test(o2.html), text: text(o2.html) } };
  obs.ids = { A, A2, B, C, D, E, F, G, HH, I, J, K, M };
  console.log(JSON.stringify(obs));
})().catch(e => { console.error(e && e.stack || e); process.exit(1); });
"""


def main():
    src = sys.argv[sys.argv.index("--source") + 1] if "--source" in sys.argv else os.path.join(HERE, "studio", "install.js")
    r = subprocess.run(["node", "-e", JS, src], capture_output=True, text=True, encoding="utf-8")
    if r.returncode: print(r.stderr); print("RESULT: FAIL (the page's functions did not run)"); return 1
    o = json.loads(r.stdout); ids = o["ids"]; A, B, C, D, E, HH, J, K, M = (ids[k] for k in ("A", "B", "C", "D", "E", "HH", "J", "K", "M"))
    msgs = L10N.load(); p015 = msgs["studio.help.guide.install.p015"]["en"]
    checks = []
    def ok(name, cond, detail=""): checks.append((name, cond)); print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + str(detail)[:700]))
    def has(t, *lines): return all(x in t for x in lines)
    def on(v): return sorted(b["cs"] for b in v["boxes"] if b["on"])
    def shown(v): return sorted(b["cs"] for b in v["boxes"])
    CON = "Super NES Classic"
    ADDED = (f"Saves from {CON} were added to this computer: Alpha Quest (Rev 0), Beta Run. To continue one here, start the game, choose "
             "Start New Game, and continue from your save inside the game.")
    ADDED_ONE = (f"A save from {CON} was added to this computer: Beta Run. To continue it here, start the game, choose Start New Game, and "
                 "continue from your save inside the game.")
    NOT_HERE = "Zeta Tower is not on this computer yet. Its save is kept. Add this exact version of the game to play it here."
    NO_ROOM = ("The save for {g} was not added, because the saved games folder has no room for it. Remove saves you no longer need in Saved "
               "Progress, then check again.")
    SENT = (f"Saves sent to {CON} and checked: Delta Isle, Epsilon. To continue one there, start the game, choose Start New Game, and continue "
            "from your save inside the game.")
    SENT_ONE = (f"Save sent to {CON} and checked: Delta Isle. To continue it there, start the game, choose Start New Game, and continue from "
                "your save inside the game.")
    NOTE = ("Before a save on the console is replaced, it is copied to this computer and kept in Saved Progress. Sending saves leaves other "
            "saves, save slots and settings on the console as they are.")

    # 1. the read
    rd = o["read"]
    ok("read_adds_only_what_the_console_alone_has_or_changed", rd["phase"] == "done" and rd["added"] == [A, B] and rd["adds"] == [A, B], rd)
    ok("read_records_the_added_and_the_same", len(rd["commits"]) == 1 and sorted(rd["commits"][0]) == sorted([A, B, ids["A2"], ids["I"]])
       and all(rd["commits"][0][x]["done"] == "added" for x in (A, B)) and all(rd["commits"][0][x]["done"] == "same" for x in (ids["A2"], ids["I"])), rd["commits"])
    ok("read_says_the_saves_added_with_how_to_continue_and_the_version_of_a_shared_title", has(rd["outcome"], ADDED), rd["outcome"])
    ok("read_says_the_earlier_save_is_kept", has(rd["outcome"], "Your earlier save is kept in Saved Progress."), rd["outcome"])
    ok("read_says_some_differ_with_review_saves", has(rd["outcome"], "Some games have a different save on the console and on this computer. Review Saves"), rd["outcome"])
    ok("read_says_a_game_not_on_this_computer", has(rd["outcome"], NOT_HERE), rd["outcome"])
    ok("read_says_some_not_checked_with_review_saves", has(rd["outcome"], "Some saves could not be checked. Review Saves"), rd["outcome"])
    ok("read_shows_only_the_lines_that_apply", "There are no new saves on this console." not in rd["outcome"] and "The saves could not be checked." not in rd["outcome"]
       and "has no room" not in rd["outcome"] and "Close the game" not in rd["outcome"], rd["outcome"])

    # 2. no room, a game open here, a read that could not be compared, nothing new
    nr = o["noRoom"]
    ok("no_room_save_not_added_with_check_again", nr["full"] == [A] and nr["added"] == [B] and has(nr["outcome"], NO_ROOM.format(g="Alpha Quest (Rev 0)") + " Check Again")
       and 'data-sy="again"' in nr["html"], nr)
    ok("no_room_the_other_save_is_still_added_in_the_singular", has(nr["outcome"], ADDED_ONE), nr["outcome"])
    nc = o["noRoomChoice"]
    ok("no_room_after_use_the_consoles_save_with_check_again_and_nothing_taken", has(nc["text"], NO_ROOM.format(g="Kappa Peaks") + " Check Again")
       and 'data-sy="again"' in nc["html"] and o["noRoomTaken"] is False, nc["text"])
    pb = o["pcBusy"]
    ok("game_open_here_leaves_everything_with_check_again", pb["phase"] == "done" and pb["outcome"] == "Close the game on this computer, then check again. Check Again", pb)
    fl = o["failed"]
    ok("read_not_compared_says_so_with_check_again", fl["phase"] == "failed" and fl["outcome"] == "The saves could not be checked. Check Again", fl)
    ok("nothing_new_says_so", o["nothing"] == "There are no new saves on this console.", o["nothing"])

    # 3. the selection
    sc = o["screen"]
    ok("every_box_starts_unchecked", shown(sc) == sorted([D, E]) and on(sc) == [], sc["boxes"])
    ok("no_control_checks_the_boxes_together", "select all" not in sc["text"].lower() and "check all" not in sc["text"].lower(), sc["text"][:400])
    ok("send_selected_saves_off_with_nothing_checked", sc["primary"] == {"label": "Send Selected Saves", "ok": False}, sc["primary"])
    ok("each_question_is_shown_with_its_choices", has(sc["text"], f"Gamma Saga has a different save on {CON} and on this computer. Which one do you want to keep playing? Both are kept.",
       "Use the Console's Save", "This computer plays from the console's save. The save you have here now is kept in Saved Progress.", "Use This Computer's Save",
       "This computer's save is added to the review. It goes to the console only after you confirm.", "Decide Later",
       f"The save for Theta Gate is no longer on {CON}. This computer still has it. Add to Review",
       f"The save for Lambda is no longer on this computer. {CON} still has it. Copy to This Computer"), sc["text"])
    ok("screen_intro_and_how_to_go_back", has(sc["text"], "Most NES games have no cartridge save. Progress in those games is kept in save slots, and Sync Saves does not move save slots.",
       "To go back to an earlier save, start the game on this computer, open Saved Progress in its Game Menu and choose Play From This Save."), sc["text"][:300])
    up = o["usePc"]
    ok("use_this_computers_save_checks_only_that_box", on(up) == [C] and shown(up) == sorted([C, D, E]) and up["primary"]["ok"] is True, up["boxes"])
    ok("use_this_computers_save_sends_nothing_by_itself", o["usePcPosts"] == [{C: {"done": "asked"}}], o["usePcPosts"])
    ok("use_this_computers_save_replace_with_the_size_line", has(up["text"], "Gamma Saga · Replace", "Size of the selected saves: 524800 B. Free space needed on the console while sending: 524800 B.", NOTE), up["text"])
    ar = o["addReview"]
    ok("add_to_review_checks_that_box_as_add", on(ar) == sorted([C, HH]) and "Theta Gate · Add" in ar["text"], ar["boxes"])
    un = o["uncheck"]
    ok("an_unchecked_box_stays_unchecked", on(un) == [HH] and shown(un) == sorted([C, D, E, HH]), un["boxes"])
    ck = o["check"]
    ok("a_box_the_person_checks_stays_checked", on(ck) == sorted([D, HH]), ck["boxes"])
    ok("a_redraw_keeps_the_persons_boxes", on(o["redraw"]) == sorted([D, HH]), o["redraw"]["boxes"])
    lt = o["later"]
    ok("decide_later_asks_no_more_and_sends_nothing", "Kappa Peaks has a different save" not in lt["text"] and J not in shown(lt) and o["laterPosts"] == [{J: {"done": "deferred"}}], o["laterPosts"])
    cp = o["copy"]
    ok("copy_to_this_computer_takes_the_consoles_save_here_only", o["copyAdds"] == [K] and len(o["copyPosts"]) == 1 and o["copyPosts"][0][K]["done"] == "added"
       and K not in shown(cp) and "The save for Lambda is no longer on this computer" not in cp["text"], (o["copyAdds"], o["copyPosts"]))
    ok("send_selected_saves_waits_for_the_verified_backup", o["bkNeeded"]["primary"]["ok"] is False and o["notReady"]["primary"]["ok"] is False and on(o["bkNeeded"]) == sorted([D, HH]), (o["bkNeeded"]["primary"], o["notReady"]["primary"]))
    rr = o["reread"]
    ok("a_newer_read_starts_every_box_unchecked", on(rr) == [] and shown(rr) == sorted([D, E]), rr["boxes"])

    # 4. the review
    rv, rn, rp = o["review"], o["reviewNew"], o["reviewPicked"]
    ok("review_heading_and_routes", has(rv["text"], f"Saves to send to {CON}", "Send this save · Delta Isle · Replace · CCS HOME",
       "Send this save · Epsilon · Add · Original Menu, with Classic Cart Studio's game player", NOTE), rv["text"])
    ok("review_no_box_or_question_for_a_game_on_the_consoles_own_emulator", C not in shown(rv) and "Gamma Saga" not in rv["text"] and "Kappa Peaks" not in rv["text"], rv["text"])
    ok("review_boxes_start_unchecked_and_no_size_line", on(rv) == [] and "Size of the selected saves" not in rv["text"], rv["boxes"])
    ok("review_offers_a_game_new_to_the_console_as_add", M in shown(rn) and "Send this save · Mu Station · Add · CCS HOME" in rn["text"] and on(rn) == [], rn["text"])
    ok("review_checked_boxes_and_the_size_line", on(rp) == sorted([D, M]) and sorted(map(tuple, rp["picked"])) == sorted([(D, "replace", "home"), (M, "add", "home")])
       and "Size of the selected saves: 16384 B. Free space needed on the console while sending: 16384 B." in rp["text"], (rp["picked"], rp["text"][-300:]))

    # 5. after a send
    st = o["sent"]
    ok("sent_all_green_with_how_to_continue", st["all"]["text"] == SENT and st["all"]["cls"] == "ok" and st["all"]["btns"] == [], st["all"])
    ok("sent_one_singular", st["one"]["text"] == SENT_ONE and st["one"]["cls"] == "ok", st["one"])
    ok("sent_changed_says_review_again", st["changed"]["text"] == "The save for Delta Isle changed after you reviewed it. Review the saves again. Review Saves"
       and st["changed"]["btns"] == ["review"] and st["changed"]["cls"] == "warn", st["changed"])
    ok("sent_protect_says_why_nothing_was_sent", st["protect"]["text"] == "The save for Delta Isle was not sent, because the console's save could not be copied to this computer first."
       and st["protect"]["cls"] == "warn", st["protect"])
    ok("sent_uncertain_keep_the_console_on_with_check_again_and_close", st["uncertain"]["text"] == "We couldn't confirm whether the save for Delta Isle reached the console. Keep the console on and leave the USB cable connected. Check Again Close"
       and st["uncertain"]["btns"] == ["again", "close"], st["uncertain"])
    ok("sent_pc_busy", st["pcBusy"]["text"] == "Close the game on this computer, then check again. Check Again", st["pcBusy"])
    ok("sent_console_busy", st["consoleBusy"]["text"] == "Return the console to its usual menu, then check again. Check Again", st["consoleBusy"])
    ok("sent_partial_names_what_was_sent_and_what_still_needs_attention", st["partial"]["text"] == SENT_ONE + " The save for Epsilon changed after you reviewed it. Review the saves again. Saves checked: 1. Still need attention: Epsilon. Review Saves"
       and st["partial"]["cls"] == "warn", st["partial"])
    ok("sent_other_failure_still_needs_attention", st["failed"]["text"] == "Saves checked: 0. Still need attention: Delta Isle. Review Saves", st["failed"])
    ok("sent_not_on_the_console_is_not_green", st["notThere"]["text"] == "Delta Isle is not on this console. Its save stays on this computer." and st["notThere"]["cls"] == "warn", st["notThere"])
    OLD = (f"Delta Isle opens on {CON} in an earlier version of Classic Cart Studio's game player. A save is sent to it only after you update the "
           "console with Update on Console.")
    ok("sent_not_to_an_earlier_game_player_says_why_and_what_to_do", st["notKept"]["text"] == OLD and st["notKept"]["cls"] == "warn", st["notKept"])
    ok("sent_after_an_installation", st["after"]["text"].startswith("The installation finished and was checked. Some saves still need attention. " + SENT_ONE)
       and "We couldn't confirm whether the save for Epsilon reached the console." in st["after"]["text"] and "Saves checked: 1. Still need attention: Epsilon." in st["after"]["text"]
       and sorted(st["after"]["btns"]) == ["again", "close", "review"], st["after"])

    # 7. a save here played on after it was shown
    sl = o["stale"]; NEWER = {"generation": "g-j", "sha256": "eb" * 32, "length": 8192}
    ok("stale_use_the_consoles_save_takes_nothing_and_the_newer_progress_stays", sl["adds"] == [] and sl["pcNow"] == NEWER
       and sl["refused"] == [{"cs": J, "expect": {"generation": "g-j", "sha256": "ea" * 32, "length": 8192}}], sl)
    ok("stale_nothing_recorded_and_compared_again_as_it_is_now", sl["ops"] == ["saves-bytes", "saves-compare"] and sl["row"]["pc"] == {"sha256": "eb" * 32, "generation": "g-j", "size": 8192}
       and sl["row"]["action"] == "ask" and not sl["row"]["taken"] and sl["choice"] is None, sl)
    ok("stale_says_so_and_asks_again_with_both_choices", has(sl["view"]["text"], "The save for Kappa Peaks changed after you reviewed it. Review the saves again.",
       f"Kappa Peaks has a different save on {CON} and on this computer.") and f'data-sycs="{J}" data-sychoose="console"' in sl["view"]["html"]
       and f'data-sycs="{J}" data-sychoose="pc"' in sl["view"]["html"], sl["view"]["text"][-700:])
    st2 = o["staleThen"]
    ok("stale_the_same_answer_about_the_save_as_it_is_now_is_taken", st2["adds"] == [{"cs": J, "expect": NEWER}] and len(st2["commits"]) == 1 and st2["commits"][0][J]["done"] == "added"
       and "Kappa Peaks has a different save" not in st2["view"]["text"], st2)
    im = o["importMoved"]
    ok("stale_import_not_brought_in_newer_progress_stays", im["added"] == [A] and im["refused"] == [B] and im["pcNow"] == {"generation": "g-b", "sha256": "f2" * 32, "length": 8192}, im)
    ok("stale_import_compared_again_and_asked_about_instead", im["compares"] == 2 and im["row"]["action"] == "ask" and im["row"]["pc"]["sha256"] == "f2" * 32 and not im["row"]["failed"]
       and im["commits"] == [sorted([A, ids["A2"], ids["I"]])] and "Beta Run" not in im["outcome"].split("Some games")[0]
       and has(im["outcome"], "Some games have a different save on the console and on this computer."), im)

    # 8. games an earlier copy of the game player opens on the console
    od = o["old"]
    def old_line(g): return (f"{g} opens on {CON} in an earlier version of Classic Cart Studio's game player. A save is sent to it only after you update the "
                             "console with Update on Console.")
    ok("old_player_its_save_still_comes_here", o["oldAdded"] == [A, B], o["oldAdded"])
    ok("old_player_no_box_and_no_choice_that_sends_outside_a_review", D not in shown(od) and (J, "pc") not in map(tuple, o["oldBtns"]) and (HH, "pc") not in map(tuple, o["oldBtns"])
       and E in shown(od), (od["boxes"], o["oldBtns"]))
    ok("old_player_the_choices_that_keep_this_computer_current_stay", (J, "console") in map(tuple, o["oldBtns"]) and (J, "later") in map(tuple, o["oldBtns"])
       and (HH, "later") in map(tuple, o["oldBtns"]) and (K, "copy") in map(tuple, o["oldBtns"]), o["oldBtns"])
    ok("old_player_says_why_and_what_to_do_once_per_game", all(od["text"].count(old_line(g)) == 1 for g in ("Delta Isle", "Kappa Peaks", "Theta Gate"))
       and "Beta Run opens on" not in od["text"] and not any(f"The save for {g} could not be checked" in od["text"] for g in ("Delta Isle", "Kappa Peaks", "Theta Gate", "Beta Run")), od["text"][-1500:])
    orv = o["oldReview"]
    ok("old_player_a_review_that_puts_it_in_the_current_game_player_offers_it", D in shown(orv) and (J, "pc") in map(tuple, orv["btns"]) and (HH, "pc") in map(tuple, orv["btns"])
       and "earlier version of Classic Cart Studio" not in orv["text"], orv)
    oc = o["oldConsole"]
    ok("old_player_use_the_consoles_save_is_taken", oc["adds"] == [J] and len(oc["commits"]) == 1 and oc["commits"][0][J]["done"] == "added", oc)
    ol = o["oldLater"]
    ok("old_player_decide_later_records_the_question", ol["commits"] == [{HH: {"done": "deferred"}}] and old_line("Theta Gate") not in ol["view"]["text"], ol)
    ok("old_player_a_problem_line_says_why", o["oldProblem"] == old_line("Delta Isle"), o["oldProblem"])

    # 6. Options on a Super NES Classic, and Help's line about it
    op = o["options"]
    ok("options_offers_original_menu_on_super_nes_classic", op["withMod"]["box"] and "Also show these games in Original Menu" in op["withMod"]["text"]
       and op["withoutMod"]["box"] and "Show these games in Original Menu" in op["withoutMod"]["text"], op)
    ok("help_p015_says_original_menu_games_there_open_in_the_game_player", p015.endswith("Games you add to Original Menu there, NES and Super NES, open in Classic Cart Studio's game player."), p015[-200:])

    bad = [n for n, c in checks if not c]
    print(f"RESULT: {'PASS' if not bad else 'FAIL'} ({len(checks) - len(bad)}/{len(checks)})")
    return 1 if bad else 0


if __name__ == "__main__": sys.exit(main())
