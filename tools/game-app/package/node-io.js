/* node-io.js: a package folder as ccs-game-package.js reads it, for Node hosts (the Windows and Steam host, tests). The package root's
 * parent is the trusted anchor (the installed app's folder, as it resolved when the package was opened); the root itself and everything
 * below it must be real folders and plain files (fs-boundary.js). EVERY list and read checks the chain again from that anchor, the
 * package root included: a root or folder replaced by a link since the package was opened is refused, never followed, and is not read.
 * A read takes the bytes from the file it checked: the file is opened, the open file must be the one just checked (same file identity and
 * size), its bytes are read from that open file (bounded), and the chain is checked again afterwards; anything else is refused. With
 * {strict:true} (a builder copying a package into an app), a file that is also present elsewhere (a hard link) is refused as well.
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

const same=(a,b)=>a.dev===b.dev&&a.ino===b.ino&&a.size===b.size;
function packageIo(root, {strict=false}={}){
  const {parent, name}=packagePlace(root);
  // the package root, checked from the anchor (a real folder, not a link); thrown as a plain package refusal
  const rootDir=()=>{ let r; try{ r=ownedDir(parent, [name], {what:'The game package\'s folder'}); }
    catch(e){ if(e instanceof BoundaryError) throw pkgError(e.code==='redirect'?LINKED:'The game package\'s folder is not usable.', 'path'); throw e; }
    if(!r) throw pkgError('The game package could not be found.', 'manifest'); return r; };
  // rel ('a/b/c.png') as a plain file: the root and every folder below it checked again from the anchor
  const fileOf=rel=>{ const segs=rel.split('/'); rootDir(); let dir;
    try{ dir=ownedDir(parent, [name].concat(segs.slice(0,-1)), {what:`The game package's "${rel}"`}); }catch(e){ if(e instanceof BoundaryError) throw pkgError(`The game package's "${rel}" leads somewhere else through a link or a file, so the player does not use it.`, 'path'); throw e; }
    if(!dir) throw pkgError(`The game package is missing "${rel}".`, 'missing');
    let f; try{ f=plainFile(dir, segs[segs.length-1], `The game package's "${rel}"`, {shared:!strict}); }catch(e){ if(e instanceof BoundaryError) throw pkgError(e.code==='hardlink'?`The game package's "${rel}" is also present somewhere else (a hard link), so it is not used.`:`The game package's "${rel}" is not a plain file.`, 'path'); throw e; }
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
    async read(rel){ const f=fileOf(rel); if(f.st.size>Math.max(P.LIMITS.file_bytes, P.LIMITS.rom_bytes)) throw pkgError(`The game package's "${rel}" is too large.`, 'bounds');
      const moved=()=>pkgError(`The game package's "${rel}" changed while it was being read, so it is not used.`, 'path');
      const want=fs.lstatSync(f.path, {bigint:true}); let fd;
      try{ fd=fs.openSync(f.path, 'r'); }catch(e){ throw pkgError(`The game package's "${rel}" could not be read.`, 'missing'); }
      try{ const got=fs.fstatSync(fd, {bigint:true});
        if(!got.isFile()||!same(got, want)) throw moved();
        if(strict&&got.nlink>1n) throw pkgError(`The game package's "${rel}" is also present somewhere else (a hard link), so it is not used.`, 'path');
        const n=Number(got.size), u8=new Uint8Array(n); let at=0;
        while(at<n){ const k=fs.readSync(fd, u8, at, n-at, at); if(k<=0) break; at+=k; }
        if(at!==n||fs.readSync(fd, new Uint8Array(1), 0, 1, n)!==0) throw moved();   // exactly the size checked, no more
        const again=fileOf(rel); if(!same(fs.lstatSync(again.path, {bigint:true}), want)) throw moved();   // the chain and the file, once more
        return u8; }
      finally{ fs.closeSync(fd); } },
    async sha256(u8){ return crypto.createHash('sha256').update(u8).digest('hex'); },
  }; }

// the package at root, checked completely: resolves what ccs-game-package.js verify() resolves
async function loadPackage(root, opts){
  const io=packageIo(root, opts);
  let f; try{ f=plainFile(io.root, 'package.json', 'The game package\'s description', {shared:true}); }catch(e){ throw pkgError('The game package\'s package.json is not a plain file.', 'manifest'); }
  if(!f.st) throw pkgError('The game package has no package.json.', 'manifest');
  if(f.st.size>P.LIMITS.manifest_bytes) throw pkgError('The game package\'s description is too large.', 'bounds');
  return P.verify(await io.read('package.json'), io); }   // through the same checked read as every other file

module.exports={packageIo, loadPackage};
