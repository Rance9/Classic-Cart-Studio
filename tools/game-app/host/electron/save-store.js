/* save-store.js: one game's save folders and the save store the page uses (CCSPLAY.useStore through preload.js), for the Windows host.
 *   gameRoots(anchor, key[, area])   (area: 'local', {steam: <SteamID64>}, 'guest' or null) below the anchor (Windows' per-user app data folder, as it resolved at start): CCS\<storage key>\Engine
 *                                and the edition's save area (saveArea below), each a real folder, made when missing, never a link
 *                                (fs-boundary.js). Returns the anchor and the
 *                                owned chains; the folders' paths are for reporting only and are never used as a starting point again.
 *   createSaveStore(anchor, chain[, {fs, limits}])   the page's /data/<plain names> files under anchor\<chain>\data: list (names and
 *                                sizes, nothing read), all, get, limits, put, delete and move. The store holds at most 4000 files and
 *                                256 MiB: listing refuses more, and a put that would leave more (a replaced save counted at its new size)
 *                                is refused before anything is written. EVERY call checks the whole chain again from the anchor (CCS, the game's folder and Local
 *                                included), then every folder below and the file itself; a link, junction or hard-linked save anywhere is
 *                                refused without reading or changing what it leads to. A save is written completely to a new staging file,
 *                                flushed, and only then renamed over the save it replaces; any failure on the way leaves the previous save
 *                                as it was and is reported. ({fs}: the file calls used for writing; {limits}: smaller bounds; both
 *                                for tests only.)
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const fs = require('fs'), path = require('path');
// beside it in a built app (resources/app/package), two folders up in the source tree (tools/game-app/package)
const {BoundaryError, ownedDir, plainFile, lstatOrNull} = require(fs.existsSync(path.join(__dirname, 'package', 'fs-boundary.js')) ? './package/fs-boundary.js' : '../../package/fs-boundary.js');

const SEG = /^[A-Za-z0-9][A-Za-z0-9._-]*$/;
const RESERVED = /^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?$/i;
const LIMITS = {files: 4000, bytes: 256 * 1024 * 1024, write: 16 * 1024 * 1024, depth: 8, stalls: 3};

function storeError(why, code) { return new BoundaryError(why, code || 'store'); }

// the edition's save area below the game's folder: Local (the outside-Steam edition), Steam\<SteamID64> (one confirmed Steam account),
// Guest (the Steam edition's guest area: one per Windows user, shared by everyone using it, never a Steam account's and never Local), or
// none (the Steam edition before an account is confirmed or Guest is chosen)
const STEAM_ID = /^[1-9][0-9]{16}$/;   // a SteamID64 (steam-link.js steamIdOk checks it fully before it gets here)
function saveArea(area) {
  if (area === undefined || area === 'local') return ['Local'];
  if (area === null) return null;
  if (area === 'guest') return ['Guest'];
  if (area && typeof area.steam === 'string' && STEAM_ID.test(area.steam)) return ['Steam', area.steam];
  throw storeError('This save area is not one the player uses.', 'name');
}
function gameRoots(anchorPath, key, area) {
  const sub = saveArea(area), saveChain = sub ? ['CCS', key, ...sub] : null, engineChain = ['CCS', key, 'Engine'];
  const gameRoot = ownedDir(anchorPath, ['CCS', key], {create: true, what: 'This game\'s folder'});
  return {anchor: anchorPath, key, saveChain, engineChain, gameRoot,
    saveRoot: saveChain ? ownedDir(anchorPath, saveChain, {create: true, what: 'This game\'s save folder'}) : null,
    engineRoot: ownedDir(anchorPath, engineChain, {create: true, what: 'This game\'s engine folder'})};
}

// "/data/a/b.json" -> ['a', 'b.json']: plain names only, never a device name, never the staging suffix
function parse(p) {
  if (typeof p !== 'string' || !p.startsWith('/data/') || p.length > 400) throw storeError('This save path is not one the player uses.', 'name');
  const segs = p.slice(6).split('/');
  if (!segs.length || segs.length > LIMITS.depth || segs.some(s => !SEG.test(s) || s.endsWith('.') || RESERVED.test(s) || s.endsWith('.writing'))) throw storeError('This save path is not one the player uses.', 'name');
  return segs;
}

// every byte of bytes into fd from its start, honoring each call's returned count; no progress or an impossible count is a failure
function writeAll(F, fd, bytes) {
  let off = 0, stalls = 0;
  while (off < bytes.length) {
    const n = F.writeSync(fd, bytes, off, bytes.length - off, off);
    if (!Number.isInteger(n) || n < 0 || n > bytes.length - off) throw storeError('This save could not be written completely.', 'write');
    if (n === 0) { if (++stalls > LIMITS.stalls) throw storeError('This save could not be written completely (the disk took no more).', 'write'); continue; }
    stalls = 0; off += n;
  }
}

function createSaveStore(anchorPath, chain, {fs: F = fs, limits: CAP = LIMITS} = {}) {
  const W = 'This game\'s save folder';
  const cap = {files: CAP.files, bytes: CAP.bytes};
  // the save folder and everything to the file's folder, checked from the anchor on every call
  const dirOf = (segs, create) => ownedDir(anchorPath, chain.concat(['data'], segs.slice(0, -1)), {create, what: W});
  // the sizes the last listing found, kept current by this store's own writes, so a put is checked against the store as it will be after
  // it without walking every file again (one writer per save folder; every listing refreshes it). Sizes by save path only: no folder is
  // kept, and every call still checks its own chain from the anchor.
  let known = null;
  // every plain file below data, checked as a save is: [{path, size, file}] (file: where it is, for all() only); no file is opened
  const walkAll = () => {
    const out = [], base = ownedDir(anchorPath, chain.concat(['data']), {what: W}); let total = 0;
    if (!base) { known = {size: new Map(), bytes: 0}; return out; }
    const walk = (dir, rel, depth) => {
      for (const n of fs.readdirSync(dir)) {
        const st = lstatOrNull(path.join(dir, n)); if (!st) continue;
        const shown = (rel ? rel.slice(1) + '/' : '') + n;
        if (st.isSymbolicLink()) throw storeError(`${W} holds a link ("${shown}"), so the player does not read it. Nothing was read or changed there.`, 'redirect');
        if (st.isDirectory()) { if (depth >= LIMITS.depth) throw storeError(`${W} is nested too deeply.`, 'bounds'); walk(path.join(dir, n), rel + '/' + n, depth + 1); continue; }
        if (n.endsWith('.writing')) continue;   // a write that never finished: not a save
        const f = plainFile(dir, n, `A file in this game's save folder ("${shown}")`);
        if (out.length >= cap.files || (total += f.st.size) > cap.bytes) throw storeError(`${W} holds more than the player reads.`, 'bounds');
        out.push({path: '/data' + rel + '/' + n, size: f.st.size, file: f.path});
      }
    };
    walk(base, '', 1);
    known = {size: new Map(out.map(f => [f.path, f.size])), bytes: out.reduce((a, f) => a + f.size, 0)}; return out;
  };
  return {
    // the names and sizes only: nothing is read (the saved-games model lists first and reads only what a checked step needs)
    list() { return walkAll().map(f => ({path: f.path, size: f.size})); },
    all() { return walkAll().map(f => ({path: f.path, bytes: fs.readFileSync(f.file)})); },
    // how much this store holds at most (the same bounds list and every write keep)
    limits() { return {files: cap.files, bytes: cap.bytes}; },
    get(p) {
      const segs = parse(p), dir = dirOf(segs, false); if (!dir) return undefined;
      const f = plainFile(dir, segs[segs.length - 1], 'This save'); return f.st ? {path: p, bytes: fs.readFileSync(f.path)} : undefined;
    },
    apply(j) {
      if (!j || typeof j !== 'object') throw storeError('Not a save request.');
      if (j.op === 'put') {
        if (!(j.bytes instanceof Uint8Array) || j.bytes.length > LIMITS.write) throw storeError('This save is larger than the player writes.', 'bounds');
        const segs = parse(j.p), name = segs[segs.length - 1];
        // the store as it would be after this write (a replaced save counts at its new size), within the same bounds as the list
        if (!known) walkAll();
        const old = known.size.get(j.p);
        if (known.size.size + (old === undefined ? 1 : 0) > cap.files || known.bytes - (old || 0) + j.bytes.length > cap.bytes)
          throw storeError(`${W} has no room for this save, so it was not written. The previous save is kept.`, 'full');
        const dir = dirOf(segs, true);
        plainFile(dir, name, 'This save');                        // the file it replaces, if any: a plain file
        const tmp = plainFile(dir, name + '.writing', 'This save\'s unfinished copy');
        if (tmp.st) F.unlinkSync(tmp.path);                      // this store's own leftover from an interrupted write
        const fd = F.openSync(tmp.path, 'wx');                   // a new file only: never opens anything already there
        let done = false;
        try {
          writeAll(F, fd, j.bytes); F.fsyncSync(fd); done = true; F.closeSync(fd);
          dirOf(segs, false);                                    // the chain once more, just before the promotion
          plainFile(dir, name, 'This save');
          F.renameSync(tmp.path, path.join(dir, name));          // the old file or the new one, never half of one
          if (known) { known.bytes += j.bytes.length - (known.size.get(j.p) || 0); known.size.set(j.p, j.bytes.length); }
        } catch (e) {
          if (!done) { try { F.closeSync(fd); } catch (x) {} }
          // our own unfinished copy, removed only where the whole chain is still this game's (checked from the anchor again, as for any
          // other operation); when it no longer is, the copy is left where it is and nothing is done through the changed folder
          try { const d = dirOf(segs, false); if (d === dir) { const t = plainFile(d, name + '.writing', 'This save\'s unfinished copy'); if (t.st) F.unlinkSync(t.path); } } catch (x) {}
          if (e instanceof BoundaryError) throw e;
          throw storeError(`This save could not be written (${(e && e.code) || 'error'}). The previous save is kept.`, 'write');
        }
        return true;
      }
      if (j.op === 'del') {
        const segs = parse(j.p), dir = dirOf(segs, false); if (!dir) return true;
        const f = plainFile(dir, segs[segs.length - 1], 'This save');
        if (f.st) { F.unlinkSync(f.path); if (known && known.size.has(j.p)) { known.bytes -= known.size.get(j.p); known.size.delete(j.p); } }
        return true;
      }
      if (j.op === 'move') {
        const a = parse(j.p), b = parse(j.to), da = dirOf(a, false);
        const fa = da && plainFile(da, a[a.length - 1], 'This save'); if (!fa || !fa.st) throw storeError('This save is not there.', 'missing');
        const db = dirOf(b, true), fb = plainFile(db, b[b.length - 1], 'This save');
        if (fb.st) throw storeError('A save with that name already exists.', 'exists');
        F.renameSync(fa.path, fb.path);
        if (known) { const n = known.size.get(j.p); if (n === undefined) known = null; else { known.size.delete(j.p); known.size.set(j.to, n); } }
        return true;
      }
      throw storeError('Not a save request.');
    },
  };
}

// the host's own log line, in anchor\<chain>\name, the chain checked from the anchor each time (false when it may not be written)
function appendLog(anchorPath, chain, name, line) {
  try { const dir = ownedDir(anchorPath, chain, {what: 'This game\'s engine folder'}); if (!dir) return false;
    plainFile(dir, name, 'The log'); fs.appendFileSync(path.join(dir, name), line); return true; } catch (e) { return false; }
}

// one of the app's own player files: anchor\page\<segs>, the chain checked from the app's anchor each time (null when not served)
function pageFile(appAnchor, segs) {
  if (!Array.isArray(segs) || !segs.length || segs.length > 4 || segs.some(s => !SEG.test(s))) return null;
  const dir = ownedDir(appAnchor, ['page'].concat(segs.slice(0, -1)), {what: 'A player file'}); if (!dir) return null;
  const f = plainFile(dir, segs[segs.length - 1], 'A player file', {shared: true}); return f.st ? f.path : null;
}

// ---- one writer per save folder. Before anything in a save folder is read, this program takes an exclusive hold on that folder's own lock
// file and keeps it until it ends: a second program (another copy of the game, another edition of it with the same folder) is refused while
// this one runs, and Windows releases the hold when this program ends, also after a crash, so an earlier run that crashed never blocks the
// next one. Whether the folder is in use is the hold itself, never the file's age or what it says (the file names its holder for a person
// reading it). The store's cached sizes rely on this: one writer per folder.
// The lock files live OUTSIDE every save folder, in the game's own CCS\<storage key>\Locks (one per save area: Local.lock, Guest.lock,
// Steam-<SteamID64>.lock), so a Steam account's folder, which Steam Auto-Cloud carries as a whole, holds only its saves: no machine's lock
// or process note travels with them. Every program addressing the same save folder uses the same lock file.
const EXCLUSIVE = 0x10000000;   // libuv UV_FS_O_EXLOCK: Windows opens the file with no sharing, so no other program can open it meanwhile
function lockPlace(chain) {
  const ok = Array.isArray(chain) && chain[0] === 'CCS' && SEG.test(chain[1] || '') && ((chain.length === 3 && (chain[2] === 'Local' || chain[2] === 'Guest')) || (chain.length === 4 && chain[2] === 'Steam' && STEAM_ID.test(chain[3] || '')));
  if (!ok) throw storeError('This save folder is not one the player uses.', 'name');
  return {dir: ['CCS', chain[1], 'Locks'], name: chain.slice(2).join('-') + '.lock'};
}
function holdWriter(anchorPath, chain, {fs: F = fs, who = {}} = {}) {
  const at = lockPlace(chain);
  ownedDir(anchorPath, chain, {create: true, what: 'This game\'s save folder'});   // the save folder itself: a real folder, made when missing, never a link
  const dir = ownedDir(anchorPath, at.dir, {create: true, what: 'This game\'s lock folder'});
  const {path: p} = plainFile(dir, at.name, 'This game\'s save folder lock');
  let fd;
  try { fd = F.openSync(p, F.constants.O_RDWR | F.constants.O_CREAT | EXCLUSIVE, 0o644); }
  catch (e) { if (e && (e.code === 'EBUSY' || e.code === 'EPERM' || e.code === 'EACCES')) throw storeError('This game\'s saves are in use by another copy of it that is open now. Close that one first; nothing was read or changed.', 'busy'); throw e; }
  try { const b = Buffer.from(JSON.stringify(Object.assign({schema: 'ccs-save-writer/1', pid: process.pid, since: new Date().toISOString()}, who)) + '\n'); F.ftruncateSync(fd, 0); writeAll(F, fd, b); } catch (e) {}   // the note is for people; the hold is what counts
  let held = true;
  return {held: () => held, release() { if (!held) return; held = false; try { F.closeSync(fd); } catch (e) {} }};
}

module.exports = {gameRoots, createSaveStore, holdWriter, lockPlace, appendLog, pageFile, LIMITS};
