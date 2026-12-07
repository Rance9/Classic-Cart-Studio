// The browser store's limits under pressure, run INSIDE a game page of a web bundle through its real host (window.ccsHost, web-host.js,
// IndexedDB): used by test_page_web.mjs (Edge) and test_page_webkit.py (WebKit). Made-up save names and bytes only; everything the cases
// add is removed again at the end (the game's own saves are left as they were). Returns [[name, passed, detail], ...].
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
async function ccsStoreCases(key) {
  const H = window.ccsHost, FILES = 4000, BYTES = 256 * 1024 * 1024, out = [], ok = (n, v, d) => out.push([n, !!v, d === undefined ? null : d]);
  const db = await new Promise((res, rej) => { const q = indexedDB.open('ccs-game:' + key); q.onsuccess = () => res(q.result); q.onerror = () => rej(q.error); });
  const raw = (mode, fn) => new Promise((res, rej) => { const t = db.transaction(['files', 'sizes'], mode); let v; t.oncomplete = () => res(v); t.onerror = t.onabort = () => rej(t.error); v = fn(t); });
  const seeded = [];
  const seed = (n, size) => raw('readwrite', t => { for (let i = 0; i < n; i++) { const p = '/data/cases/s' + seeded.length; seeded.push(p); t.objectStore('files').put(new ArrayBuffer(0), p); t.objectStore('sizes').put(size || 0, p); } });
  const unseed = () => raw('readwrite', t => { for (const p of seeded.splice(0)) { t.objectStore('files').delete(p); t.objectStore('sizes').delete(p); } });
  const drop = ps => raw('readwrite', t => { for (const p of ps) { t.objectStore('files').delete(p); t.objectStore('sizes').delete(p); } });
  const count = async () => (await H.storeList()).length;
  const put = (p, bytes) => H.storeApply({op: 'put', p, bytes: new Uint8Array(bytes)});
  const settle = ps => Promise.allSettled(ps).then(r => r.map(x => x.status === 'fulfilled' ? 'ok' : (x.reason && x.reason.code)));
  const made = ['/data/cases/lost.bin', '/data/cases/lost-moved.bin', '/data/cases/async-existing.bin', '/data/cases/async-new.bin', '/data/cases/async-moved.bin', '/data/cases/async-other.bin', '/data/cases/a.bin', '/data/cases/b.bin', '/data/cases/c.bin', '/data/cases/keep.bin', '/data/cases/moved.bin', '/data/cases/x.bin', '/data/cases/y.bin', '/data/cases/z.bin'];
  try {
    // ---- files: two writes at once when there is room for one ----
    const n0 = await count(); await seed(FILES - 1 - n0);
    const r1 = await settle([put('/data/cases/a.bin', [1]), put('/data/cases/b.bin', [2])]);
    ok('two new saves at once with room for one: exactly one is written, the other is refused for room', r1.filter(x => x === 'ok').length === 1 && r1.includes('full'), r1);
    let listed = null; try { listed = await count(); } catch (e) { listed = 'refused: ' + (e.code || e.message); }
    ok('the folder still lists afterwards, at exactly the limit', listed === FILES, listed);
    const one = r1[0] === 'ok' ? '/data/cases/a.bin' : '/data/cases/b.bin';
    ok('a third new save is refused, nothing written', (await settle([put('/data/cases/c.bin', [3])]))[0] === 'full' && !(await H.storeGet('/data/cases/c.bin')));
    ok('replacing a save at the limit still works', (await settle([put(one, [9, 9])]))[0] === 'ok' && (await H.storeGet(one)).bytes.length === 2);
    ok('a move at the limit (no new file) works', (await settle([H.storeApply({op: 'move', p: one, to: '/data/cases/moved.bin'})]))[0] === 'ok' && !!(await H.storeGet('/data/cases/moved.bin')));
    await put('/data/cases/keep.bin', [7]).catch(() => {});   // full: refused (kept for the next case only if room)
    const r2 = await settle([H.storeApply({op: 'del', p: '/data/cases/moved.bin'}), put('/data/cases/keep.bin', [7]), put('/data/cases/x.bin', [8])]);
    ok('a delete, then two new saves at once: the room it made is used once', r2[0] === 'ok' && r2.slice(1).filter(x => x === 'ok').length === 1 && r2.slice(1).includes('full') && await count() === FILES, r2);
    const kept = (await H.storeGet('/data/cases/keep.bin')) ? '/data/cases/keep.bin' : '/data/cases/x.bin';
    await unseed(); await drop(made.filter(p => p !== kept));
    // ---- bytes: the folder at 256 MiB (sizes as the store records them), then one more byte ----
    const now = (await H.storeList()).reduce((a, e) => a + e.size, 0);
    await seed(1, BYTES - now);
    const r3 = await settle([put('/data/cases/y.bin', [1]), put('/data/cases/z.bin', [])]);
    ok('at 256 MiB: one more byte is refused for room; an empty new save still fits', r3[0] === 'full' && r3[1] === 'ok', r3);
    ok('replacing a 1-byte save with 2 bytes at 256 MiB is refused, the save unchanged', (await settle([put(kept, [1, 2])]))[0] === 'full' && (await H.storeGet(kept)).bytes.length === 1);
    let listed2 = null; try { listed2 = (await H.storeList()).reduce((a, e) => a + e.size, 0); } catch (e) { listed2 = 'refused'; }
    ok('the folder still lists at exactly 256 MiB', listed2 === BYTES, listed2);
    await unseed();
    // ---- a write the browser fails part-way: the earlier save is kept, and the store goes on ----
    const realPut = IDBObjectStore.prototype.put; let failed = 0;
    IDBObjectStore.prototype.put = function (v, k) { if (this.name === 'files' && k === kept && !failed++) throw new DOMException('made-up failure for this check', 'UnknownError'); return realPut.apply(this, arguments); };
    const r4 = await settle([put(kept, [5, 5, 5])]); IDBObjectStore.prototype.put = realPut;
    ok('a write the browser fails: refused, the earlier save unchanged (both the bytes and their size)', r4[0] === 'write' && (await H.storeGet(kept)).bytes.length === 1 && (await H.storeList()).find(e => e.path === kept).size === 1, r4);
    // the browser aborts the write's transaction right after it read the folder's sizes, before anything is written
    const realKeys = IDBObjectStore.prototype.getAllKeys; let aborted = 0;
    IDBObjectStore.prototype.getAllKeys = function () { const r = realKeys.apply(this, arguments); if (this.name === 'sizes' && this.transaction.mode === 'readwrite' && !aborted++) this.transaction.abort(); return r; };
    const r5 = await settle([put(kept, [6, 6])]); IDBObjectStore.prototype.getAllKeys = realKeys;
    ok('a write whose transaction is aborted: refused, the earlier save unchanged', r5[0] !== 'ok' && (await H.storeGet(kept)).bytes.length === 1, r5);
    ok('after both failures the next write and listing work', (await settle([put(kept, [4, 4])]))[0] === 'ok' && (await H.storeGet(kept)).bytes.length === 2 && (await count()) > 0);
    // ---- a request that fails LATER, natively (its error event, as a full disk or a broken store would give): the whole change is undone ----
    // One request of the change is replaced by the object store's own add() against a key that already exists, which the browser answers with
    // a real asynchronous ConstraintError; nothing is thrown at once and no event is made up. Everything else runs as it is.
    const state = async ps => { const l = await H.storeList(); const o = {}; for (const p of ps) { const g = await H.storeGet(p); o[p] = {bytes: g ? [...g.bytes] : null, size: (l.find(e => e.path === p) || {}).size ?? null}; } return o; };
    const failOnce = (store, method, key, clash) => { const real = IDBObjectStore.prototype[method]; let used = 0;
      IDBObjectStore.prototype[method] = function (...a) { const k = method === 'delete' ? a[0] : a[1];
        if (!used && this.name === store && k === key) { used = 1; return this.add(method === 'delete' ? 0 : a[0], clash); }   // add on an existing key: a native ConstraintError, later
        return real.apply(this, a); };
      return () => { IDBObjectStore.prototype[method] = real; return used; }; };
    const E = '/data/cases/async-existing.bin', N = '/data/cases/async-new.bin', M = '/data/cases/async-moved.bin', O = '/data/cases/async-other.bin';
    await put(E, [7]); await put(O, [1]);
    const steps = [
      ['replacing a save, its bytes refused', 'files', 'put', E, E, () => put(E, [8, 8, 8])],
      ['replacing a save, its size refused', 'sizes', 'put', E, E, () => put(E, [8, 8, 8])],
      ['a new save, its bytes refused', 'files', 'put', N, E, () => put(N, [5, 5])],
      ['a new save, its size refused', 'sizes', 'put', N, E, () => put(N, [5, 5])],
      ['deleting a save, its bytes refused', 'files', 'delete', E, E, () => H.storeApply({op: 'del', p: E})],
      ['deleting a save, its size refused', 'sizes', 'delete', E, E, () => H.storeApply({op: 'del', p: E})],
      ['a move, the bytes at the destination refused', 'files', 'put', M, E, () => H.storeApply({op: 'move', p: E, to: M})],
      ['a move, the source\'s size removal refused', 'sizes', 'delete', E, O, () => H.storeApply({op: 'move', p: E, to: M})],
    ];
    for (const [what, store, method, key, clash, run] of steps) {
      const before = await state([E, N, M]), undo = failOnce(store, method, key, clash);
      const r = await settle([run()]); const injected = undo(); const after = await state([E, N, M]);
      ok('a native request error (' + what + '): refused, nothing of it kept (bytes, sizes and names as before)', injected && r[0] === 'write' && JSON.stringify(after) === JSON.stringify(before), {r, injected, before, after});
    }
    ok('after those failures: the save reads and lists as before, and the ordinary write, delete and move succeed', JSON.stringify((await state([E]))[E]) === JSON.stringify({bytes: [7], size: 1})
      && (await settle([put(E, [8, 8, 8])]))[0] === 'ok' && JSON.stringify((await state([E]))[E]) === JSON.stringify({bytes: [8, 8, 8], size: 3})
      && (await settle([H.storeApply({op: 'move', p: E, to: M})]))[0] === 'ok' && JSON.stringify(await state([E, M])) === JSON.stringify({[E]: {bytes: null, size: null}, [M]: {bytes: [8, 8, 8], size: 3}})
      && (await settle([H.storeApply({op: 'del', p: M})]))[0] === 'ok' && (await state([M]))[M].bytes === null);
    // overlapping requests from the page: one fails natively while two others are queued around it; each ends on its own, nothing mixed
    await put(E, [7]);
    const undo2 = failOnce('files', 'put', E, O);
    const r6 = await settle([put(O, [2, 2]), put(E, [9, 9, 9, 9]), put(N, [6])]); undo2();
    const st6 = await state([E, N, O]);
    ok('overlapping requests: the one that fails natively is refused and kept as it was; the others before and after it are written', JSON.stringify(r6) === JSON.stringify(['ok', 'write', 'ok'])
      && JSON.stringify(st6) === JSON.stringify({[E]: {bytes: [7], size: 1}, [N]: {bytes: [6], size: 1}, [O]: {bytes: [2, 2], size: 2}}), {r6, st6});
    // ---- a save whose size is listed but whose bytes are gone (an inconsistent store): moving it is refused as missing, nothing changes ----
    const L = '/data/cases/lost.bin', LT = '/data/cases/lost-moved.bin';
    await put(L, [3]); await raw('readwrite', t => { t.objectStore('files').delete(L); });
    const thrown = [], onErr = e => thrown.push(String(e && (e.error || e.message) || e));
    window.addEventListener('error', onErr);
    const lb = await state([L, LT]), lr = await Promise.allSettled([H.storeApply({op: 'move', p: L, to: LT})]);
    await new Promise(r => setTimeout(r, 100)); window.removeEventListener('error', onErr);
    const la = await state([L, LT]);
    ok('moving a save whose bytes are gone: refused as missing, no error escapes, no destination, nothing changed', lr[0].status === 'rejected' && lr[0].reason && lr[0].reason.code === 'missing'
      && thrown.length === 0 && JSON.stringify(la) === JSON.stringify(lb) && la[LT].bytes === null && la[LT].size === null, {r: lr[0].status, code: lr[0].reason && lr[0].reason.code, thrown, lb, la});
    await drop([L]); await put(E, [5]);
    ok('after that, an ordinary move succeeds', (await settle([H.storeApply({op: 'move', p: E, to: LT})]))[0] === 'ok' && JSON.stringify(await state([E, LT])) === JSON.stringify({[E]: {bytes: null, size: null}, [LT]: {bytes: [5], size: 1}}));
  } catch (e) { ok('the store cases ran to the end', false, String(e && e.stack || e)); }
  finally { try { await unseed(); await drop(made); } catch (e) {} db.close(); }
  return out;
}
