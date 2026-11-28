/* ccs-game-package.js: the one checker of a fixed-game package (schema ccs-game-package/1, SPEC.md) and the reader of the 64-byte CCSGAME
 * record (CCSGAME-RECORD.md). Every host uses this same file before a game starts: the Windows and Steam host (Node, before any window
 * opens), the phone shells and the web page. A package is data only: nothing in it is run, and nothing in it can name a place outside it.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
(function(root, factory){ if(typeof module==='object'&&module.exports) module.exports=factory(); else root.CCSGamePackage=factory(); })(typeof self!=='undefined'?self:this, function(){
'use strict';
const SCHEMA='ccs-game-package/1';
const LIMITS={manifest_bytes:262144, files:256, file_bytes:16*1024*1024, rom_bytes:16+512+8*1024*1024, total_bytes:128*1024*1024,
  path_chars:160, path_depth:6, title_chars:80, version_chars:40, text_chars:4000, lines:24, sections:24, licenses:32, notices:64, url_chars:300};
const REGIONS=['na','eu','jp','au','world'];          // a regional release is its own game identity (CCSGAME region codes 1..5, same order)
const TV=['ntsc','pal','dendy'];                        // CCSGAME tv codes 1..3
const MODES=['local','steam','android','ios','web'];    // where a build of this package may run (the app's own build names one)
const KINDS={rom:['.nes'], image:['.png'], icon:['.ico','.png'], font:['.ttf','.otf','.woff2','.ccsf'], text:['.txt'], data:['.json']};
const RESERVED=/^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?$/i;
const UUID=/^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;
const HEX64=/^[0-9a-f]{64}$/;
const STORAGE_KEY=/^[a-z0-9](?:[a-z0-9-]{0,46}[a-z0-9])?$/;

class PackageError extends Error{ constructor(msg, code){ super(msg); this.name='PackageError'; this.code=code||'invalid'; } }
const fail=(msg, code)=>{ throw new PackageError(msg, code); };

// ---- small checks ----
const isObj=v=>v!==null&&typeof v==='object'&&!Array.isArray(v);
const isInt=(v,lo,hi)=>Number.isInteger(v)&&v>=lo&&v<=hi;
function onlyKeys(o, allowed, where){ for(const k of Object.keys(o)) if(!allowed.includes(k)) fail(`The game package has something this player does not know: "${where}.${k}".`, 'unknown_field'); }
function str(v, max, where, {empty=false}={}){ if(typeof v!=='string') fail(`The game package's ${where} is missing or is not text.`, 'field');
  if(!empty&&!v.trim()) fail(`The game package's ${where} is empty.`, 'field'); if(v.length>max) fail(`The game package's ${where} is too long.`, 'bounds');
  if(/[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]/.test(v)) fail(`The game package's ${where} holds control characters.`, 'field'); return v; }
function url(v, where){ str(v, LIMITS.url_chars, where); if(!/^https:\/\/[A-Za-z0-9.-]+(?::\d+)?(?:\/[^\s<>"]*)?$/.test(v)) fail(`The game package's ${where} is not an https address.`, 'field'); return v; }

// a package path: relative, forward slashes, plain names, no way out of the package and nothing Windows treats specially
function safePath(p, where){ str(p, LIMITS.path_chars, where);
  if(p.startsWith('/')||p.includes('\\')||/^[A-Za-z]:/.test(p)||p.includes('//')) fail(`The game package's ${where} is not a plain path inside the package.`, 'path');
  const seg=p.split('/'); if(seg.length>LIMITS.path_depth) fail(`The game package's ${where} is nested too deeply.`, 'path');
  for(const s of seg){ if(!s||s==='.'||s==='..'||!/^[A-Za-z0-9][A-Za-z0-9._-]*$/.test(s)||s.endsWith('.')||RESERVED.test(s)) fail(`The game package's ${where} has a name this player does not accept ("${s}").`, 'path'); }
  return p; }
const ext=p=>{ const i=p.lastIndexOf('.'); return i<0?'':p.slice(i).toLowerCase(); };

// ---- the manifest (package.json): every field checked, anything unknown refused (never silently ignored) ----
function checkManifest(m){
  if(!isObj(m)) fail('The game package\'s description is not readable.', 'manifest');
  onlyKeys(m, ['schema','package','game','save_family','rom','files','presentation','licenses','notices','distribution','steam','platforms'], 'package');
  if(m.schema!==SCHEMA) fail(`This game package is in a format this player does not read (${typeof m.schema==='string'?m.schema.slice(0,40):'none'}).`, 'schema');
  if(!isObj(m.package)) fail('The game package has no package section.', 'field'); onlyKeys(m.package, ['revision'], 'package');
  if(!isInt(m.package.revision, 1, 1e6)) fail('The game package\'s revision is not a whole number from 1.', 'field');
  const g=m.game; if(!isObj(g)) fail('The game package has no game section.', 'field'); onlyKeys(g, ['id','region','tv_system','title','version','storage_key'], 'game');
  if(typeof g.id!=='string'||!UUID.test(g.id)) fail('The game package\'s permanent game ID is not a lowercase UUID.', 'identity');
  if(!REGIONS.includes(g.region)) fail('The game package\'s region is not one this player knows.', 'identity');
  if(!TV.includes(g.tv_system)) fail('The game package\'s TV system is not one this player knows.', 'identity');
  str(g.title, LIMITS.title_chars, 'game title'); str(g.version, LIMITS.version_chars, 'game version');
  if(typeof g.storage_key!=='string'||!STORAGE_KEY.test(g.storage_key)) fail('The game package\'s storage key is not a plain lowercase name (letters, digits and dashes).', 'identity');
  if(RESERVED.test(g.storage_key)) fail(`The game package's storage key "${g.storage_key}" is a name Windows keeps for devices, so it cannot name this game's folder.`, 'identity');
  const f=m.save_family; if(!isObj(f)) fail('The game package has no save family.', 'field'); onlyKeys(f, ['id','cart_layout','reads_cart_layouts'], 'save_family');
  if(typeof f.id!=='string'||!UUID.test(f.id)) fail('The game package\'s save family ID is not a lowercase UUID.', 'identity');
  if(f.id===g.id) fail('The game package uses its game ID as its save family ID; they are different identities.', 'identity');
  if(!isInt(f.cart_layout, 0, 65535)) fail('The game package\'s cartridge save layout is not a whole number from 0 to 65535.', 'field');
  if(!Array.isArray(f.reads_cart_layouts)||f.reads_cart_layouts.length>32||!f.reads_cart_layouts.every(v=>isInt(v,0,65535))||new Set(f.reads_cart_layouts).size!==f.reads_cart_layouts.length) fail('The game package\'s readable cartridge save layouts are not a short list of different whole numbers.', 'field');
  const r=m.rom; if(!isObj(r)) fail('The game package has no game file section.', 'field'); onlyKeys(r, ['path','sha256','length','content_sha256','ccsgame'], 'rom');
  safePath(r.path, 'game file path'); if(ext(r.path)!=='.nes') fail('The game package\'s game file is not an .nes file.', 'rom');
  if(!HEX64.test(r.sha256||'')||!HEX64.test(r.content_sha256||'')) fail('The game package\'s game file digests are not SHA-256 values.', 'rom');
  if(!isInt(r.length, 16+16384, LIMITS.rom_bytes)) fail('The game package\'s game file length is outside what this player accepts.', 'bounds');
  if(r.ccsgame!=='absent'&&r.ccsgame!=='present') fail('The game package does not say whether its game file carries a game record.', 'field');
  if(!Array.isArray(m.files)||!m.files.length||m.files.length>LIMITS.files) fail('The game package\'s file list is missing or too long.', 'bounds');
  const seen=new Map(); let total=0, roms=0;
  for(const [i,e] of m.files.entries()){ if(!isObj(e)) fail('The game package\'s file list has an entry that is not readable.', 'field'); onlyKeys(e, ['path','sha256','length','kind'], `files[${i}]`);
    safePath(e.path, `file path ${i+1}`); const lc=e.path.toLowerCase(); if(seen.has(lc)) fail(`The game package lists "${e.path}" twice.`, 'path'); seen.set(lc, e);
    if(!Object.prototype.hasOwnProperty.call(KINDS, e.kind)) fail(`The game package's "${e.path}" has a kind this player does not know.`, 'kind');
    if(!KINDS[e.kind].includes(ext(e.path))) fail(`The game package's "${e.path}" does not have a ${e.kind} file's type.`, 'kind');
    if(!HEX64.test(e.sha256||'')) fail(`The game package's "${e.path}" has no SHA-256.`, 'field');
    if(!isInt(e.length, 0, e.kind==='rom'?LIMITS.rom_bytes:LIMITS.file_bytes)) fail(`The game package's "${e.path}" is larger than this player accepts.`, 'bounds');
    total+=e.length; if(e.kind==='rom'){ roms++; if(e.path!==r.path||e.sha256!==r.sha256||e.length!==r.length) fail('The game package lists its game file differently in two places.', 'rom'); } }
  if(roms!==1) fail('A game package holds exactly one game file.', 'rom'); if(total>LIMITS.total_bytes) fail('The game package is larger than this player accepts.', 'bounds');
  const fileOf=(p, kinds, where)=>{ safePath(p, where); const e=seen.get(p.toLowerCase()); if(!e||e.path!==p) fail(`The game package's ${where} names a file it does not list.`, 'path'); if(!kinds.includes(e.kind)) fail(`The game package's ${where} is not a ${kinds.join(' or ')} file.`, 'kind'); return e; };
  const pr=m.presentation; if(!isObj(pr)) fail('The game package has no splash, about or information pages.', 'field'); onlyKeys(pr, ['splash','about','ccs_info'], 'presentation');
  if(!isObj(pr.splash)) fail('The game package has no splash screen.', 'field'); onlyKeys(pr.splash, ['image','lines'], 'presentation.splash');
  if(pr.splash.image!==undefined) fileOf(pr.splash.image, ['image'], 'splash picture');
  if(!Array.isArray(pr.splash.lines)||pr.splash.lines.length>LIMITS.lines) fail('The game package\'s splash lines are not a short list.', 'field'); pr.splash.lines.forEach((l,i)=>str(l, 200, `splash line ${i+1}`));
  if(!Array.isArray(pr.about)||!pr.about.length||pr.about.length>LIMITS.sections) fail('The game package\'s about page is missing or too long.', 'field');
  pr.about.forEach((s,i)=>{ if(!isObj(s)) fail('The game package\'s about page has an unreadable section.', 'field'); onlyKeys(s, ['heading','text'], `presentation.about[${i}]`); str(s.heading, 120, `about heading ${i+1}`); str(s.text, LIMITS.text_chars, `about text ${i+1}`); });
  fileOf(pr.ccs_info, ['data'], 'information page');
  if(!Array.isArray(m.licenses)||!m.licenses.length||m.licenses.length>LIMITS.licenses) fail('The game package has no license texts.', 'license');
  m.licenses.forEach((l,i)=>{ if(!isObj(l)) fail('The game package has an unreadable license entry.', 'license'); onlyKeys(l, ['title','covers','path'], `licenses[${i}]`); str(l.title, 120, `license title ${i+1}`); str(l.covers, 300, `license coverage ${i+1}`); fileOf(l.path, ['text'], `license ${i+1}`); });
  if(!Array.isArray(m.notices)||m.notices.length>LIMITS.notices) fail('The game package\'s notices are not a short list.', 'license');
  m.notices.forEach((n,i)=>{ if(!isObj(n)) fail('The game package has an unreadable notice.', 'license'); onlyKeys(n, ['covers','text','source'], `notices[${i}]`); str(n.covers, 300, `notice ${i+1} coverage`); str(n.text, LIMITS.text_chars, `notice ${i+1}`); if(n.source!==undefined) url(n.source, `notice ${i+1} source`); });
  const d=m.distribution; if(!isObj(d)) fail('The game package does not say where it may be distributed.', 'field'); onlyKeys(d, ['modes'], 'distribution');
  if(!Array.isArray(d.modes)||!d.modes.length||!d.modes.every(x=>MODES.includes(x))||new Set(d.modes).size!==d.modes.length) fail('The game package\'s distribution modes are not ones this player knows.', 'field');
  if(d.modes.includes('steam')){ const s=m.steam; if(!isObj(s)) fail('A game package for Steam needs its Steam section.', 'steam'); onlyKeys(s, ['app_id','auto_cloud'], 'steam');
    if(!isInt(s.app_id, 1, 4294967295)) fail('The game package\'s Steam App ID is not a whole number.', 'steam');
    const a=s.auto_cloud, want=steamCloudRule(g.storage_key); if(!isObj(a)) fail('The game package has no Steam Auto-Cloud rule.', 'steam'); onlyKeys(a, Object.keys(want), 'steam.auto_cloud');
    for(const k of Object.keys(want)) if(a[k]!==want[k]) fail(`The game package's Steam Auto-Cloud rule is not the one this player saves into (${k}).`, 'steam'); }
  else if(m.steam!==undefined) fail('The game package has a Steam section but is not for Steam.', 'steam');
  const pf=m.platforms; if(!isObj(pf)) fail('The game package has no platform section.', 'field'); onlyKeys(pf, ['windows','android','ios'], 'platforms');
  if(pf.windows!==undefined){ if(!isObj(pf.windows)) fail('The game package\'s Windows section is not readable.', 'field'); onlyKeys(pf.windows, ['exe_name','icon'], 'platforms.windows');
    if(typeof pf.windows.exe_name!=='string'||!/^[A-Za-z0-9][A-Za-z0-9 ._-]{0,62}[A-Za-z0-9]$/.test(pf.windows.exe_name)||RESERVED.test(pf.windows.exe_name)) fail('The game package\'s Windows program name is not a plain name.', 'field');
    if(pf.windows.icon!==undefined){ const e=fileOf(pf.windows.icon, ['icon'], 'Windows icon'); if(ext(e.path)!=='.ico') fail('The game package\'s Windows icon is not an .ico file.', 'kind'); } }
  if((d.modes.includes('local')||d.modes.includes('steam'))&&pf.windows===undefined) fail('A game package for Windows needs its Windows section.', 'field');
  if(pf.android!==undefined){ onlyKeys(pf.android, ['application_id'], 'platforms.android'); if(!/^[a-z][a-z0-9_]{0,30}(\.[a-z][a-z0-9_]{0,30}){1,6}$/.test(pf.android.application_id||'')) fail('The game package\'s Android application ID is not valid.', 'field'); }
  if(pf.ios!==undefined){ onlyKeys(pf.ios, ['bundle_id'], 'platforms.ios'); if(!/^[A-Za-z0-9-]{1,40}(\.[A-Za-z0-9-]{1,40}){1,6}$/.test(pf.ios.bundle_id||'')) fail('The game package\'s iPhone bundle ID is not valid.', 'field'); }
  if(d.modes.includes('android')&&pf.android===undefined) fail('A game package for Android needs its Android section.', 'field');
  if(d.modes.includes('ios')&&pf.ios===undefined) fail('A game package for iPhone needs its iPhone section.', 'field');
  return m; }

// the only Steam Auto-Cloud rule a package may carry: its own Steam account area, nothing above or beside it
function steamCloudRule(storageKey){ return {root:'WinAppDataLocal', subdirectory:`CCS/${storageKey}/Steam/{64BitSteamID}`, pattern:'*', recursive:true}; }

// ---- the game file ----
// the iNES / NES 2.0 header: sizes, and where PRG ROM starts and ends (the CCSGAME record is looked for only there)
function romLayout(rom){
  if(rom.length<16||rom[0]!==0x4E||rom[1]!==0x45||rom[2]!==0x53||rom[3]!==0x1A) fail('The game file is not an NES game file (it has no iNES header).', 'rom');
  const nes2=(rom[7]&0x0C)===0x08, trainer=(rom[6]&4)?512:0;
  let prgUnits=rom[4], chrUnits=rom[5];
  if(nes2){ const pm=rom[9]&0x0F, cm=rom[9]>>4; if(pm===0x0F||cm===0x0F) fail('The game file uses a size form this player does not read.', 'rom'); prgUnits|=pm<<8; chrUnits|=cm<<8; }
  const prg=prgUnits*16384, chr=chrUnits*8192, prgStart=16+trainer, need=prgStart+prg+chr;
  if(!prg) fail('The game file says it has no program.', 'rom'); if(rom.length<need) fail('The game file is shorter than its own header says.', 'rom');
  return {nes2, trainer, prg, chr, prgStart, prgEnd:prgStart+prg}; }

// ---- the CCSGAME record: 64 bytes at a 64-byte boundary of PRG ROM, read as data only (CCSGAME-RECORD.md) ----
const REC_MAGIC=[0x43,0x43,0x53,0x47,0x41,0x4D,0x45,0x1A];   // "CCSGAME" + 0x1A
const CRC_T=(()=>{ const t=new Uint32Array(256); for(let n=0;n<256;n++){ let c=n; for(let k=0;k<8;k++) c=c&1?0xEDB88320^(c>>>1):c>>>1; t[n]=c>>>0; } return t; })();
function crc32(u8, a=0, b=u8.length){ let c=0xFFFFFFFF; for(let i=a;i<b;i++) c=CRC_T[(c^u8[i])&0xFF]^(c>>>8); return (c^0xFFFFFFFF)>>>0; }
function uuidAt(u8, o){ const h=[...u8.subarray(o,o+16)].map(b=>b.toString(16).padStart(2,'0')).join(''); return `${h.slice(0,8)}-${h.slice(8,12)}-${h.slice(12,16)}-${h.slice(16,20)}-${h.slice(20)}`; }
function parseRecord(u8, o){   // -> {ok:true, record} | {ok:false, why}
  if(o+64>u8.length) return {ok:false, why:'it is cut off at the end of the program'};
  const v=u8[o+8], size=u8[o+9], reg=u8[o+10], tv=u8[o+11], dv=new DataView(u8.buffer, u8.byteOffset+o, 64);
  if(v!==1) return {ok:false, why:`its version (${v}) is not one this player reads`};
  if(size!==64) return {ok:false, why:'its length is not 64'};
  if(dv.getUint32(60,true)!==crc32(u8, o, o+60)) return {ok:false, why:'its check value does not match'};
  if(dv.getUint16(14,true)!==0) return {ok:false, why:'it uses flags this player does not know'};
  for(let i=52;i<60;i++) if(u8[o+i]!==0) return {ok:false, why:'its reserved bytes are not zero'};
  if(reg<1||reg>REGIONS.length) return {ok:false, why:'its region is not one this player knows'};
  if(tv<1||tv>TV.length) return {ok:false, why:'its TV system is not one this player knows'};
  const id=uuidAt(u8,o+16), family=uuidAt(u8,o+32);
  if(!UUID.test(id)||!UUID.test(family)) return {ok:false, why:'its IDs are not valid UUIDs'};
  return {ok:true, record:{version:v, region:REGIONS[reg-1], tv_system:TV[tv-1], cart_layout:dv.getUint16(12,true), game_id:id, save_family_id:family, build:dv.getUint32(48,true), offset:o}}; }
function findRecords(rom){ const L=romLayout(rom), out=[];
  for(let o=L.prgStart;o+8<=L.prgEnd;o+=64){ let m=true; for(let k=0;k<8;k++) if(rom[o+k]!==REC_MAGIC[k]){ m=false; break; } if(m) out.push(Object.assign({offset:o-L.prgStart}, parseRecord(rom, o))); }
  return out; }

// ---- the whole package: io supplies the host's own file access ----
//   io.list()        -> Promise<[{path, size, type:'file'|'dir'|'link'|'other'}]> every entry under the package root (paths with '/')
//   io.read(path)    -> Promise<Uint8Array>
//   io.sha256(u8)    -> Promise<hex>
//   io.listed        false where a host cannot list (a web page reading its own fixed bundle): unlisted-file checks are then skipped
// Resolves {manifest, rom (Uint8Array), files: Map(path -> Uint8Array), record}; rejects with PackageError. Nothing is run and nothing
// outside the package is read; the ROM is returned only after every check passed.
async function verify(manifestBytes, io){
  if(!(manifestBytes instanceof Uint8Array)) fail('The game package\'s description is not readable.', 'manifest');
  if(manifestBytes.length>LIMITS.manifest_bytes) fail('The game package\'s description is too large.', 'bounds');
  let m; try{ m=JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(manifestBytes)); }catch(e){ fail('The game package\'s description is not valid JSON text.', 'manifest'); }
  checkManifest(m);
  const byPath=new Map(m.files.map(e=>[e.path,e]));
  if(io.listed!==false){ const ls=await io.list();
    for(const e of ls){ if(e.path==='package.json') continue;
      if(e.type==='link'||e.type==='other') fail(`The game package holds a link or special file ("${e.path}"); it must hold plain files only.`, 'path');
      if(e.type==='dir'){ if(![...byPath.keys()].some(p=>p.startsWith(e.path+'/'))) fail(`The game package holds a folder it does not use ("${e.path}").`, 'path'); continue; }
      const f=byPath.get(e.path); if(!f) fail(`The game package holds a file it does not list ("${e.path}").`, 'unlisted');
      if(e.size!==f.length) fail(`The game package's "${e.path}" is not the length it lists.`, 'digest'); }
    const have=new Set(ls.filter(e=>e.type==='file').map(e=>e.path)); for(const p of byPath.keys()) if(!have.has(p)) fail(`The game package is missing "${p}".`, 'missing'); }
  const files=new Map();
  for(const f of m.files){ const u8=await io.read(f.path); if(!(u8 instanceof Uint8Array)||u8.length!==f.length) fail(`The game package's "${f.path}" is not the length it lists.`, 'digest');
    if((await io.sha256(u8))!==f.sha256) fail(`The game package's "${f.path}" does not match its SHA-256.`, 'digest'); files.set(f.path, u8); }
  const rom=files.get(m.rom.path), L=romLayout(rom);
  if((await io.sha256(rom.subarray(16+L.trainer)))!==m.rom.content_sha256) fail('The game file\'s content does not match the content digest in its package.', 'digest');
  const recs=findRecords(rom), good=recs.filter(r=>r.ok); let record=null;
  if(recs.some(r=>!r.ok)){ const b=recs.find(r=>!r.ok); fail(`The game file has a game record this player cannot use: ${b.why}.`, 'record'); }
  if(good.length>1) fail('The game file has more than one game record.', 'record');
  if(m.rom.ccsgame==='present'){ if(!good.length) fail('The package says its game file has a game record, but none was found at a 64-byte boundary of its program.', 'record');
    record=good[0].record; const g=m.game, f=m.save_family;
    const diff=[record.game_id!==g.id&&'game ID', record.save_family_id!==f.id&&'save family', record.region!==g.region&&'region', record.tv_system!==g.tv_system&&'TV system', record.cart_layout!==f.cart_layout&&'cartridge save layout'].filter(Boolean);
    if(diff.length) fail(`The game file's game record does not match its package (${diff.join(', ')}).`, 'record'); }
  else if(good.length) fail('The game file has a game record, but its package says it has none.', 'record');
  for(const l of m.licenses){ const u8=files.get(l.path); try{ new TextDecoder('utf-8',{fatal:true}).decode(u8); }catch(e){ fail(`The game package's license "${l.path}" is not UTF-8 text.`, 'license'); } }
  const info=readJson(files.get(m.presentation.ccs_info), 'information page'); checkInfoDoc(info);
  return {manifest:m, rom, files, record, info}; }

function readJson(u8, what){ try{ return JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(u8)); }catch(e){ fail(`The game package's ${what} is not valid JSON text.`, 'manifest'); } }
// the CCS information page: headings and plain text only (never markup or script), drawn by the player's own page
function checkInfoDoc(d){ if(!isObj(d)) fail('The game package\'s information page is not readable.', 'field'); onlyKeys(d, ['schema','title','sections'], 'information page');
  if(d.schema!=='ccs-info-page/1') fail('The game package\'s information page is in a format this player does not read.', 'schema'); str(d.title, 120, 'information page title');
  if(!Array.isArray(d.sections)||!d.sections.length||d.sections.length>LIMITS.sections) fail('The game package\'s information page has no sections.', 'field');
  d.sections.forEach((s,i)=>{ if(!isObj(s)) fail('The game package\'s information page has an unreadable section.', 'field'); onlyKeys(s, ['heading','text'], `information page section ${i+1}`); str(s.heading, 120, `information heading ${i+1}`); str(s.text, LIMITS.text_chars, `information text ${i+1}`); });
  return d; }

return {SCHEMA, LIMITS, REGIONS, TV, MODES, KINDS, PackageError, checkManifest, verify, romLayout, findRecords, parseRecord, crc32, steamCloudRule, safePath, checkInfoDoc};
});
