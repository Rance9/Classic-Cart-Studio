/* fs-boundary.js: the folder boundaries of a fixed-game app (Node hosts). A trusted ANCHOR is an existing folder taken as it resolves:
 * the installed app's own folder, or Windows' per-user app data folder (either may legitimately sit behind a link the person or Windows
 * made). BELOW an anchor nothing may redirect: every step must be a real folder (a link or junction is refused, never followed, never
 * repaired), and a file must be a plain file. A refusal reads and changes nothing at the redirect's target.
 * Every operation checks its WHOLE owned chain again from the anchor (ownedDir): a folder that was fine earlier and has since been
 * replaced by a link is refused at the next operation, roots included; a replaced folder is never taken as a new anchor.
 * Limits: each check is made just before its use (lstat, then the operation). Something that replaces a checked folder with a link in
 * the instant between that check and the operation is not detected; that needs write access to this game's own folders already.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const fs = require('fs'), path = require('path');

class BoundaryError extends Error {
  constructor(msg, code) { super(msg); this.name = 'BoundaryError'; this.code = code || 'boundary'; this.ccsWhy = msg; }
}
function lstatOrNull(p) { try { return fs.lstatSync(p); } catch (e) { if (e.code === 'ENOENT' || e.code === 'ENOTDIR') return null; throw e; } }

// an existing folder accepted as it resolves; returns its resolved path
function anchor(p, what) {
  let real;
  try { real = fs.realpathSync.native(p); } catch (e) { throw new BoundaryError(`${what} could not be found.`, 'anchor'); }
  let st; try { st = fs.statSync(real); } catch (e) { throw new BoundaryError(`${what} could not be read.`, 'anchor'); }
  if (!st.isDirectory()) throw new BoundaryError(`${what} is not a folder.`, 'anchor');
  return real;
}

// anchor/segs... checked from the anchor itself: the anchor (a path anchor() resolved earlier) must still be a real folder, then every
// owned step below it (dirChain). Call it for each operation; never keep its result as a new starting point.
function ownedDir(anchorPath, segs, opts = {}) {
  const st = lstatOrNull(anchorPath), what = opts.what || 'This folder';
  if (!st) throw new BoundaryError(`${what} could not be found.`, 'anchor');
  if (st.isSymbolicLink()) throw new BoundaryError(`${what} leads somewhere else through a link, so the player does not use it. Nothing was read or changed there.`, 'redirect');
  if (!st.isDirectory()) throw new BoundaryError(`${what} is not a folder.`, 'anchor');
  return dirChain(anchorPath, segs, opts);
}

// base/segs..., each step a real folder below base. Missing steps: created one at a time when create is set (then checked again),
// otherwise null. A link or junction anywhere: BoundaryError 'redirect'.
function dirChain(base, segs, {create = false, what = 'This folder'} = {}) {
  let p = base;
  for (const s of segs) {
    if (!s || s === '.' || s === '..' || s.includes('/') || s.includes('\\')) throw new BoundaryError(`${what} has a name this player does not use.`, 'name');
    p = path.join(p, s);
    let st = lstatOrNull(p);
    if (!st) {
      if (!create) return null;
      try { fs.mkdirSync(p); } catch (e) { if (e.code !== 'EEXIST') throw e; }
      st = lstatOrNull(p); if (!st) throw new BoundaryError(`${what} could not be made.`, 'create');
    }
    if (st.isSymbolicLink()) throw new BoundaryError(`${what} leads somewhere else through a link ("${s}"), so the player does not use it. Nothing was read or changed there.`, 'redirect');
    if (!st.isDirectory()) throw new BoundaryError(`${what} has a file where a folder belongs ("${s}").`, 'notdir');
  }
  return p;
}

// dir/name as a plain file: {path, st} (st null when absent). A link or a folder: refused. A hard-linked file (one file under several
// names) is refused too unless shared is allowed (a package's read-only files are checked by their SHA-256 anyway; saves never allow it).
function plainFile(dir, name, what = 'This file', {shared = false} = {}) {
  const p = path.join(dir, name), st = lstatOrNull(p);
  if (!st) return {path: p, st: null};
  if (st.isSymbolicLink()) throw new BoundaryError(`${what} leads somewhere else through a link, so the player does not use it. Nothing was read or changed there.`, 'redirect');
  if (!st.isFile()) throw new BoundaryError(`${what} is not a plain file.`, 'notfile');
  if (!shared && st.nlink > 1) throw new BoundaryError(`${what} is shared with another place (a hard link), so the player does not use it.`, 'hardlink');
  return {path: p, st};
}

module.exports = {BoundaryError, anchor, ownedDir, dirChain, plainFile, lstatOrNull};
