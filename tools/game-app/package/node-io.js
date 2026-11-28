/* node-io.js: a package folder as ccs-game-package.js reads it, for Node hosts (the Windows and Steam host, tests). The package root's
 * parent is the trusted anchor (the installed app's folder, as it resolved when the package was opened); the root itself and everything
 * below it must be real folders and plain files (fs-boundary.js). EVERY list and read checks the chain again from that anchor, the
 * package root included: a root or folder replaced by a link since the package was opened is refused, never followed, and is not read.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const fs=require('fs'), path=require('path'), crypto=require('crypto');
const P=require('./ccs-game-package.js');
const {BoundaryError, anchor, ownedDir, plainFile}=require('./fs-boundary.js');

function pkgError(msg, code){ return new P.PackageError(msg, code); }
const LINKED='The game package\'s folder leads somewhere else through a link, so the player does not use it. Nothing was read there.';

// the anchored parent and the package folder's name (never the root's own resolved path as a new anchor)
function packagePlace(root){
  let parent; try{ parent=anchor(path.dirname(path.resolve(root)), 'The game package\'s folder'); }catch(e){ throw pkgError('The game package\'s folder could not be found.', 'path'); }
  return {parent, name:path.basename(path.resolve(root))}; }

function packageIo(root){
  const {parent, name}=packagePlace(root);
  // the package root, checked from the anchor (a real folder, not a link); thrown as a plain package refusal
  const rootDir=()=>{ let r; try{ r=ownedDir(parent, [name], {what:'The game package\'s folder'}); }
    catch(e){ if(e instanceof BoundaryError) throw pkgError(e.code==='redirect'?LINKED:'The game package\'s folder is not usable.', 'path'); throw e; }
    if(!r) throw pkgError('The game package could not be found.', 'manifest'); return r; };
  // rel ('a/b/c.png') as a plain file: the root and every folder below it checked again from the anchor
  const fileOf=rel=>{ const segs=rel.split('/'); rootDir(); let dir;
    try{ dir=ownedDir(parent, [name].concat(segs.slice(0,-1)), {what:`The game package's "${rel}"`}); }catch(e){ if(e instanceof BoundaryError) throw pkgError(`The game package's "${rel}" leads somewhere else through a link or a file, so the player does not use it.`, 'path'); throw e; }
    if(!dir) throw pkgError(`The game package is missing "${rel}".`, 'missing');
    let f; try{ f=plainFile(dir, segs[segs.length-1], `The game package's "${rel}"`, {shared:true}); }catch(e){ if(e instanceof BoundaryError) throw pkgError(`The game package's "${rel}" is not a plain file.`, 'path'); throw e; }
    if(!f.st) throw pkgError(`The game package is missing "${rel}".`, 'missing');
    return f; };
  return {
    listed:true, root:rootDir(),
    async list(){ const r=rootDir(), out=[]; let n=0;
      const walk=(dir, rel)=>{ for(const nm of fs.readdirSync(dir)){ if(++n>P.LIMITS.files*4) throw pkgError('The game package holds too many files.', 'bounds');
          const abs=path.join(dir,nm), rr=rel?rel+'/'+nm:nm, st=fs.lstatSync(abs);
          if(st.isSymbolicLink()) out.push({path:rr, size:0, type:'link'});
          else if(st.isDirectory()){ out.push({path:rr, size:0, type:'dir'}); if(rr.split('/').length>P.LIMITS.path_depth) throw pkgError('The game package is nested too deeply.', 'path'); walk(abs, rr); }
          else if(st.isFile()) out.push({path:rr, size:st.size, type:'file'});
          else out.push({path:rr, size:0, type:'other'}); } };
      walk(r, ''); return out; },
    async read(rel){ const f=fileOf(rel); if(f.st.size>Math.max(P.LIMITS.file_bytes, P.LIMITS.rom_bytes)) throw pkgError(`The game package's "${rel}" is too large.`, 'bounds'); return new Uint8Array(fs.readFileSync(f.path)); },
    async sha256(u8){ return crypto.createHash('sha256').update(u8).digest('hex'); },
  }; }

// the package at root, checked completely: resolves what ccs-game-package.js verify() resolves
async function loadPackage(root){
  const io=packageIo(root);
  let f; try{ f=plainFile(io.root, 'package.json', 'The game package\'s description', {shared:true}); }catch(e){ throw pkgError('The game package\'s package.json is not a plain file.', 'manifest'); }
  if(!f.st) throw pkgError('The game package has no package.json.', 'manifest');
  if(f.st.size>P.LIMITS.manifest_bytes) throw pkgError('The game package\'s description is too large.', 'bounds');
  return P.verify(new Uint8Array(fs.readFileSync(f.path)), io); }

module.exports={packageIo, loadPackage};
