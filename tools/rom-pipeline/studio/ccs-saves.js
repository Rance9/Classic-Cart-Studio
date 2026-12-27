/* ccs-saves.js: the shared saved-games model, schema ccs-game-saves/2, for every place the game player runs (the website and installed web
 * app, the fixed-game apps on Windows, Steam and phones, and Classic Cart Studio for Windows). One implementation: each host supplies only
 * a store of plain files under /data/ (list / limits / get / apply: list gives names and sizes only and reads no save; limits says the
 * most the store holds), with that host's own folder or browser rules.
 *
 * What is kept apart:
 *   the root          one store root (a game's Local, Guest or Steam account folder, a phone's sandbox, a browser origin, or Classic Cart
 *                     Studio's data folder) is BOUND to one game identity (a fixed-game root) or is a library of games (Classic Cart
 *                     Studio): /data/ccs-root.json. Every entry point checks it, and the game's own record, before any save is read; a
 *                     root or game bound to another game or region is refused, never read, shared or adopted, and a record that cannot be
 *                     read is never taken as permission to write a new one.
 *   a game            /data/games/<game key>/: the permanent regional game ID of a package, or "c-<content SHA-256>" for a game file
 *                     known only by its exact content; identity.json binds the folder to it the same way.
 *   cartridge saves   per save family (cart/<family>/): generations (gNNNNNN.json, the generation's record) with an active pointer
 *                     (active.json). A build writes into its own generation; adopting another revision's progress starts a new
 *                     generation from those bytes, so earlier progress is never overwritten. Within a generation every write is a new
 *                     version file (gNNNNNN.vNNNNNN.sav), committed only when the record naming it (with its SHA-256 and length) is
 *                     written: an interruption leaves the earlier committed version or the new one, never a save that disagrees with its
 *                     record. The record keeps the previous version too. Progress an import brings for a generation that is already here
 *                     with other bytes is kept beside it (gNNNNNN.hNNNNNN.sav, listed in the record), never made active by the import.
 *   synced saves      in a library root, a cartridge save read from a console is a generation of its own (source "console", or
 *                     "console-kept" for one copied before a send replaced it). Its bytes are never changed: the first different write
 *                     starts a new generation ("continued"). The synced start (start.json beside the family's pointer, local only, never
 *                     exported) says the console save became active and which slots were there before it.
 *   save states       per exact ROM build (builds/<content SHA-256>/) and slot: state generations (slot1.s000001.ccsstate, ...) listed
 *                     with their own identity (build, core, core version, platform, size, check) in the slot's record (slot1.json),
 *                     which names the active one. Saving to a slot adds a generation; earlier ones stay. A state stays with the build
 *                     its own header names and is never shown to another build; being stored is not the same as being loadable (the
 *                     game player decides that for its exact build and platform).
 *   preferences       /data/prefs/ (controllers, keys, picture, per-game settings) in a game's root. In Classic Cart Studio's own data
 *                     folder (a library root) the player's settings files stay where the app keeps and edits them (/data/player-*.json,
 *                     /data/game-settings/): every way of playing a game there uses the same ones, so they are never copied.
 *   the native lock   an earlier native player's saves folder may hold its session.lock. A store that can tell whether a program still
 *                     holds it (lockState) decides; a held one (a player is open: its saves may be changing) stops the adoption, an
 *                     abandoned one is taken by the store itself for this session and is never copied, changed or removed.
 *   journals          /data/journal/: an adoption of earlier files is planned completely in its journal before anything is copied, and
 *                     an interrupted one is resumed or undone only as that journal says; every import and transfer writes a receipt.
 * The game player itself (tools/player, C) keeps its own per-build files; session() presents exactly those files for one build and turns
 * its writes into the records above.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
(function(root, factory){ if(typeof module==='object'&&module.exports) module.exports=factory(); else root.CCSSaves=factory(); })(typeof self!=='undefined'?self:this, function(){
'use strict';
// the messages this file shows, from the one message source (locales/contract; tools/l10n/generate.py writes this block)
/* ccs-l10n:begin */
/* generated by tools/l10n/generate.py from locales/contract (digest 65830541ea654016); do not edit by hand */
(function(g,A){if(g.CCSL10N){g.CCSL10N.add(A);return;}
g.CCSL10N=(function(){const M={},N={"de": {"decimal": ",", "group": ".", "min_grouping": 1}, "en": {"decimal": ".", "group": ",", "min_grouping": 1}, "es": {"decimal": ",", "group": ".", "min_grouping": 2}, "fr": {"decimal": ",", "group": " ", "min_grouping": 1}, "it": {"decimal": ",", "group": ".", "min_grouping": 1}, "ja": {"decimal": ".", "group": ",", "min_grouping": 1}, "pt-BR": {"decimal": ",", "group": ".", "min_grouping": 1}, "ru": {"decimal": ",", "group": " ", "min_grouping": 1}},U={"de": ["B", "KB", "MB", "GB", "TB"], "en": ["B", "KB", "MB", "GB", "TB"], "es": ["B", "KB", "MB", "GB", "TB"], "fr": ["o", "ko", "Mo", "Go", "To"], "it": ["B", "KB", "MB", "GB", "TB"], "ja": ["B", "KB", "MB", "GB", "TB"], "pt-BR": ["B", "KB", "MB", "GB", "TB"], "ru": ["Б", "КБ", "МБ", "ГБ", "ТБ"]},P={'en':function(i){if(i===1)return 'one';return 'other';},'es':function(i){if(i===1)return 'one';if((i!==0&&(i%1000000)===0))return 'many';return 'other';},'fr':function(i){if((i===0||i===1))return 'one';if((i!==0&&(i%1000000)===0))return 'many';return 'other';},'de':function(i){if(i===1)return 'one';return 'other';},'it':function(i){if(i===1)return 'one';if((i!==0&&(i%1000000)===0))return 'many';return 'other';},'pt-BR':function(i){if((i===0||i===1))return 'one';if((i!==0&&(i%1000000)===0))return 'many';return 'other';},'ru':function(i){if(((i%10)===1&&(i%100)!==11))return 'one';if((((i%10)>=2&&(i%10)<=4)&&!((i%100)>=12&&(i%100)<=14)))return 'few';if(((i%10)===0)||(((i%10)>=5&&(i%10)<=9))||(((i%100)>=11&&(i%100)<=14)))return 'many';return 'other';},'ja':function(i){return 'other';}};let LOC='en',T={};
function cat(loc,n){return (P[loc]||P.en)(Math.abs(Math.trunc(n)));}
function dig(n){let s=String(Math.abs(n));if(/e/i.test(s)){s=Math.abs(n).toFixed(20).replace(/\.?0+$/,'');}return s;}
function rnd(x,d){let [w,f='']=x.split('.');f=f+'0'.repeat(d+1);const k=(w+f.slice(0,d)).split('');if(f[d]>='5'){let i=k.length-1;while(i>=0&&k[i]==='9'){k[i]='0';i--;}if(i<0)k.unshift('1');else k[i]=String(+k[i]+1);}const j=k.join('');return [(j.slice(0,j.length-d)||'0').replace(/^0+(?=\d)/,''),d?j.slice(j.length-d):''];}
function grp(loc,w){const s=N[loc]||N.en;if(w.length>=4&&(w.length>=5||s.min_grouping===1)){const g=[];while(w.length>3){g.unshift(w.slice(-3));w=w.slice(0,-3);}w=[w].concat(g).join(s.group);}return w;}
function num(loc,n,d){d=d||0;const s=N[loc]||N.en;let [w,f]=rnd(dig(n),d);const neg=n<0&&!/^[0]*$/.test(w+f);return (neg?'-':'')+grp(loc,w)+(f?s.decimal+f:'');}
function size(loc,b){const u=U[loc]||U.en;b=Math.trunc(b);if(b<1000)return num(loc,b)+' '+u[0];const ds=String(b);let k=Math.min(4,Math.floor((ds.length-1)/3));for(;;){const c=ds.length-3*k,ex=ds.slice(0,c)+'.'+ds.slice(c);let d=ex.split('.')[0].length<=2?1:0;let [w,f]=rnd(ex,d);if(w.length>=4&&k<4){k++;continue;}if(d&&w.length>=3){d=0;[w,f]=rnd(ex,0);}return grp(loc,w)+(f?(N[loc]||N.en).decimal+f:'')+' '+u[k];}}
function own(o,c){return o!==null&&typeof o==='object'&&c!=='select'&&c!=='plural'&&Object.prototype.hasOwnProperty.call(o,c)&&typeof o[c]==='string'?o[c]:undefined;}
function pick(e,v,lang,a){if(e.plural!==undefined)return own(v,cat(lang,a[e.plural]));const cs=Object.keys(e).filter(x=>x!=='select'&&x!=='plural'),c=String(a[e.select]);return own(v,cs.indexOf(c)>=0?c:(cs.indexOf('other')>=0?'other':cs.sort().pop()));}
function t(k,a){const m=M[k];if(!m)throw new Error('message '+k);a=a||{};const e=m.en,r=Object.prototype.hasOwnProperty.call(T,k)?T[k]:undefined;let v=typeof e==='string'?own(r,'text'):(r!==undefined?pick(e,r,LOC,a):undefined);if(v===undefined)v=typeof e==='string'?e:pick(e,e,'en',a);return v.replace(/\{([A-Za-z_][A-Za-z0-9_]*)\}/g,(x,n)=>{const y=a[n],p=m.ph[n]||['text',0];return (p[0]==='number'||p[0]==='count')&&typeof y==='number'?num(LOC,y,p[0]==='count'?0:p[1]):String(y);});}
function add(a){for(const k in a)M[k]=a[k];}
function reason(s,d){if(s==null)return s;const ks=Object.keys(M).filter(k=>M[k].re).sort((a,b)=>(M[b].re[2]-M[a].re[2])||(a<b?-1:a>b?1:0));for(const k of ks){const r=M[k].re;const m=new RegExp(r[0],'s').exec(s);if(m){const a={};r[1].forEach((n,i)=>a[n]=d?m[i+1]:reason(m[i+1],1));return t(k,a);}}return s;}
return {t,cat,num,size,add,reason,has(k){return Object.prototype.hasOwnProperty.call(M,k);},locale(){return LOC;},use(loc,cat){LOC=loc;T=cat||{};}};})();
g.CCSL10N.add(A);})(typeof globalThis!=='undefined'?globalThis:this,{"player.saves.adopt.cart_too_large": {"en": "An earlier cartridge save is larger than the player keeps, so it was not adopted. Nothing was changed.", "ph": {}}, "player.saves.adopt.copy_changed": {"en": "A copy made by an earlier, interrupted adoption no longer matches its record, so the adoption stopped. The earlier files are unchanged.", "ph": {}}, "player.saves.adopt.no_room": {"en": "This game's save folder has no room to copy the earlier saves, so they were not adopted. Nothing was changed.", "ph": {}}, "player.saves.adopt.other_game": {"en": "This save folder holds saves of another game, so it was not adopted. Nothing was changed.", "ph": {}}, "player.saves.adopt.read_back": {"en": "A copied save did not read back as it was written, so the adoption stopped. The earlier files are unchanged.", "ph": {}}, "player.saves.adopt.rollback_changed": {"en": "A copy made by an earlier, interrupted adoption no longer matches its record, so nothing was removed and the adoption stopped. The earlier files are unchanged.", "ph": {}}, "player.saves.adopt.unknown_file": {"en": "This save folder holds a file the player does not know (\"{name}\"), so it was not adopted. Nothing was changed.", "ph": {"name": ["text", 0]}}, "player.saves.adopt.unreadable": {"en": "An earlier save could not be read, so it was not adopted. Nothing was changed.", "ph": {}}, "player.saves.catchup.file_changed": {"en": "A file this game's saves copy was about to replace has changed since, so the copy stopped.", "ph": {}}, "player.saves.catchup.journal_unreadable": {"en": "A record of an earlier copy of this game's saves cannot be read, so nothing was copied. Nothing was changed.", "ph": {}}, "player.saves.catchup.no_room": {"en": "This game's save folder has no room to copy its earlier saves, so they were not copied. Nothing was changed.", "ph": {}}, "player.saves.catchup.read_back": {"en": "A copied save did not read back as it was written, so the copy stopped.", "ph": {}}, "player.saves.catchup.record_gone": {"en": "A record this game's saves copy was about to replace is not there any more, so the copy stopped.", "ph": {}}, "player.saves.catchup.source_changed": {"en": "An earlier save changed while it was being copied, so the copy stopped.", "ph": {}}, "player.saves.catchup.stopped": {"en": {"not_yet": "{reason} Nothing of this game's earlier saves was copied yet; the copy is tried again the next time this game opens. No save in use was changed.", "select": "progress", "started": "{reason} Some of this game's earlier saves were already copied when this stopped; the copy is finished the next time this game opens (its record is kept). No save in use was replaced."}, "ph": {"progress": ["key", 0], "reason": ["text", 0]}}, "player.saves.catchup.stopped_unknown": {"en": {"not_yet": "The copy of this game's earlier saves stopped. Nothing of this game's earlier saves was copied yet; the copy is tried again the next time this game opens. No save in use was changed.", "select": "progress", "started": "The copy of this game's earlier saves stopped. Some of this game's earlier saves were already copied when this stopped; the copy is finished the next time this game opens (its record is kept). No save in use was replaced."}, "ph": {"progress": ["key", 0]}}, "player.saves.catchup.too_large": {"en": "An earlier save of this game (\"{name}\") is larger than the player keeps, so nothing was copied. Nothing was changed.", "ph": {"name": ["text", 0]}}, "player.saves.catchup.two_open": {"en": "This game's saves hold two unfinished copies, so nothing was copied. Nothing was changed.", "ph": {}}, "player.saves.catchup.undo_changed": {"en": "A file an earlier, unfinished copy of this game's saves made has changed since, so nothing was removed and nothing was copied. Your saves are as they were.", "ph": {}}, "player.saves.catchup.unknown_file": {"en": "This game's earlier saves folder holds a file the player does not know (\"{name}\"), so nothing was copied. Nothing was changed.", "ph": {"name": ["text", 0]}}, "player.saves.catchup.unreadable": {"en": "An earlier save of this game (\"{name}…\") could not be read, so nothing was copied. Nothing was changed.", "ph": {"name": ["text", 0]}}, "player.saves.choice.damaged": {"en": "This save did not pass its check, so it is not used. Nothing was changed.", "ph": {}}, "player.saves.choice.missing": {"en": "This save is not there any more. Nothing was changed.", "ph": {}}, "player.saves.choice.no_progress": {"en": "This game has no saved progress here yet. Nothing was changed.", "ph": {}}, "player.saves.choice.not_ours": {"en": "This save is not one the player uses. Nothing was changed.", "ph": {}}, "player.saves.export.mismatch": {"en": "A save does not match its record, so the export stopped. Nothing was changed.", "ph": {}}, "player.saves.game.no_record": {"en": "These saves have no record of which game they belong to, so they are not used. Nothing was changed.", "ph": {}}, "player.saves.game.other_game": {"en": "These saves belong to another game or another region, so this game does not use them. Nothing was read or changed there.", "ph": {}}, "player.saves.identity.build_no_content": {"en": "The game build has no exact content identity.", "ph": {}}, "player.saves.identity.no_content": {"en": "A game without a package needs its exact content identity.", "ph": {}}, "player.saves.identity.no_family": {"en": "The game identity has no save family.", "ph": {}}, "player.saves.identity.no_region": {"en": "The game identity has no region.", "ph": {}}, "player.saves.identity.none": {"en": "No game identity was given.", "ph": {}}, "player.saves.identity.not_permanent": {"en": "The game identity is not a permanent game ID.", "ph": {}}, "player.saves.import.build_no_identity": {"en": "This saves file names a build without its exact identity, so nothing was imported.", "ph": {}}, "player.saves.import.mismatch": {"en": "A save in this file does not match its record, so nothing was imported.", "ph": {}}, "player.saves.import.newer": {"en": "This saves file was made by a newer or different version, so it is not read.", "ph": {}}, "player.saves.import.no_cart": {"en": "This saves file points to a cartridge save it does not hold, so nothing was imported.", "ph": {}}, "player.saves.import.no_manifest": {"en": "This file is not a Classic Cart Studio saves file (it has no ccs-game-saves.json).", "ph": {}}, "player.saves.import.no_room": {"en": "This game's save folder has no room for everything in this file, so nothing was imported. Your progress is unchanged.", "ph": {}}, "player.saves.import.no_state": {"en": "This saves file points to a save state it does not hold, so nothing was imported.", "ph": {}}, "player.saves.import.other_identity": {"en": "This saves file lists a game under another identity, so nothing was imported.", "ph": {}}, "player.saves.import.too_many_asides": {"en": "This game has too many set-aside cartridge saves to add another, so the import stopped.", "ph": {}}, "player.saves.import.unlisted_member": {"en": "This saves file holds a member it does not list (\"{name}\"), so nothing was imported.", "ph": {"name": ["text", 0]}}, "player.saves.import_v1.mismatch": {"en": "A save in this Game Saves file does not match its list, so nothing was imported.", "ph": {}}, "player.saves.import_v1.no_identity": {"en": "This Game Saves file names a game without its exact identity, so nothing was imported.", "ph": {}}, "player.saves.import_v1.unlisted_member": {"en": "This Game Saves file holds a member it does not list (\"{name}\"), so nothing was imported.", "ph": {"name": ["text", 0]}}, "player.saves.lock.live": {"en": "This game is open in another player now, so its earlier saves are not copied while they may be changing. Close that player, then start the game again. Nothing was changed.", "ph": {}}, "player.saves.lock.unknown": {"en": "This save folder holds a lock from another player, and this player cannot tell whether that player is still open, so nothing was copied. Nothing was changed.", "ph": {}}, "player.saves.move.account_changed": {"en": "The account changed, so the move stopped.", "ph": {}}, "player.saves.move.copy_missing": {"en": "An account copy is not there now, so the move stopped. Your guest progress has not been deleted.", "ph": {}}, "player.saves.move.empty": {"en": "There is no guest progress to move.", "ph": {}}, "player.saves.move.no_room": {"en": "The account's save folder has no room for this guest progress, so nothing was moved. Your guest progress has not been deleted.", "ph": {}}, "player.saves.move.not_account": {"en": "This is not a Steam account the player uses.", "ph": {}}, "player.saves.move.not_offer": {"en": "Not an offer record.", "ph": {}}, "player.saves.move.other_account": {"en": "This move belongs to another account.", "ph": {}}, "player.saves.move.source_changed": {"en": "A guest save changed or could not be read while it was being moved, so the move stopped. Your guest progress has not been deleted.", "ph": {}}, "player.saves.move.too_many_asides": {"en": "This game has too many set-aside cartridge saves to add another, so the move stopped. Your guest progress has not been deleted.", "ph": {}}, "player.saves.move.verify_failed": {"en": "An account copy did not pass verification, so the move stopped. Your guest progress has not been deleted.", "ph": {}}, "player.saves.note.other_build": {"en": "An earlier save note belongs to another game build than the one it is kept under, so nothing was changed.", "ph": {}}, "player.saves.pref.unknown": {"en": "This is not a preference the player keeps.", "ph": {}}, "player.saves.record_damaged": {"en": {"cart": "A cartridge save's record cannot be read, or was made by a different version, so the player does not use it. Nothing was changed.", "cart_in_use": "This game's cartridge save record cannot be read, or was made by a different version, so the player does not use it. Nothing was changed.", "cart_pointer": "A cartridge save's pointer cannot be read, or was made by a different version, so the player does not use it. Nothing was changed.", "game": "This game's save record cannot be read, or was made by a different version, so the player does not use it. Nothing was changed.", "listed_game": "A game's save record cannot be read, or was made by a different version, so the player does not use it. Nothing was changed.", "move": "A record of an earlier move cannot be read, or was made by a different version, so the player does not use it. Nothing was changed.", "offers": "The record of move offers cannot be read, or was made by a different version, so the player does not use it. Nothing was changed.", "preference": "A preference cannot be read, or was made by a different version, so the player does not use it. Nothing was changed.", "root": "This save folder's record cannot be read, or was made by a different version, so the player does not use it. Nothing was changed.", "select": "record", "slot": "A save slot's record cannot be read, or was made by a different version, so the player does not use it. Nothing was changed."}, "ph": {"record": ["key", 0]}}, "player.saves.remove.in_use": {"en": "This save is in use, so it is not removed. To remove it, first choose another save with Play From This Save, then remove this one. Nothing was changed.", "ph": {}}, "player.saves.remove.other_version_in_use": {"en": "This save is the one another version of this game uses, so it is not removed unless you choose that. Nothing was changed.", "ph": {}}, "player.saves.remove.slot_in_use": {"en": "This save is the one in its slot, so it is not removed unless the slot is emptied with it. Nothing was changed.", "ph": {}}, "player.saves.room.full": {"en": "This game's save folder has no room for this, so it was not saved. Your earlier progress is kept.", "ph": {}}, "player.saves.root.identity_incomplete": {"en": "This game's identity is incomplete, so its saves are not opened.", "ph": {}}, "player.saves.root.kind_unknown": {"en": "This save folder's kind is not known.", "ph": {}}, "player.saves.root.not_opened": {"en": "This save folder has not been opened for a game yet, so nothing in it is read. Nothing was changed.", "ph": {}}, "player.saves.root.other_game": {"en": "This save folder belongs to another game or another region, so this game does not use it. Nothing was read or changed there.", "ph": {}}, "player.saves.root.other_kind": {"en": "This save folder belongs to another kind of saves, so it is not opened. Nothing was changed.", "ph": {}}, "player.saves.root.record_unreadable": {"en": "This save folder's record cannot be read, or was made by a newer or different player, so it is not opened. Nothing was changed.", "ph": {}}, "player.saves.root.unbound": {"en": "This save folder holds saves without the record that says whose they are, so it is not opened. Nothing was changed.", "ph": {}}, "player.saves.session.cart_kept": {"en": "A cartridge save is never deleted here; earlier progress is kept.", "ph": {}}, "player.saves.session.cart_mismatch": {"en": "This game's cartridge save does not match its record, so it is not used. Nothing was changed.", "ph": {}}, "player.saves.session.cart_too_large": {"en": "This cartridge save is larger than the player keeps.", "ph": {}}, "player.saves.session.choice_needed": {"en": "This game needs your choice about its existing progress first.", "ph": {}}, "player.saves.session.missing": {"en": "This save is not there.", "ph": {}}, "player.saves.session.not_request": {"en": "Not a save request.", "ph": {}}, "player.saves.session.path_unknown": {"en": "This save path is not one the player uses.", "ph": {}}, "player.saves.session.state_too_large": {"en": "This save state is larger than the player keeps.", "ph": {}}, "player.saves.state.damaged": {"en": {"file": "A save state in this file is damaged or not a Classic Cart Studio save state, so its game build cannot be verified. Nothing was changed.", "here": "A save state here is damaged or not a Classic Cart Studio save state, so its game build cannot be verified. Nothing was changed.", "name": "A save state in \"{name}…\" is damaged or not a Classic Cart Studio save state, so its game build cannot be verified. Nothing was changed.", "select": "where"}, "ph": {"name": ["text", 0], "where": ["key", 0]}}, "player.saves.state.other_build": {"en": {"file": "A save state in this file belongs to another game build than the one it is kept under, so nothing was changed.", "here": "A save state here belongs to another game build than the one it is kept under, so nothing was changed.", "name": "A save state in \"{name}…\" belongs to another game build than the one it is kept under, so nothing was changed.", "select": "where"}, "ph": {"name": ["text", 0], "where": ["key", 0]}}, "player.saves.store.cannot_list": {"en": "This save store cannot list its files without reading them, so the player does not use it.", "ph": {}}, "player.saves.store.no_limits": {"en": "This save store did not say how much it holds, so the player does not use it.", "ph": {}}, "player.saves.store.no_list": {"en": "This save store did not list its files.", "ph": {}}, "player.saves.transfer.no_room": {"en": "The saves this comes from have no room for the record of this transfer, so nothing was transferred. Nothing was changed.", "ph": {}}, "player.saves.write.cart_read_back": {"en": "A cartridge save did not read back as it was written. The earlier progress is unchanged.", "ph": {}}, "player.saves.write.read_back": {"en": "A save did not read back as it was written. The earlier progress is unchanged.", "ph": {}}, "player.saves.write.state_read_back": {"en": "A save state did not read back as it was written. The earlier saves are unchanged.", "ph": {}}, "player.saves.zip.bad_name": {"en": "This saves file has a name that is not allowed (\"{name}\").", "ph": {"name": ["text", 0]}}, "player.saves.zip.encrypted": {"en": "This saves file is encrypted, so it is not read.", "ph": {}}, "player.saves.zip.link": {"en": "This saves file holds a link, so it is not read.", "ph": {}}, "player.saves.zip.member_damaged": {"en": "A member of this saves file is damaged (\"{name}\").", "ph": {"name": ["text", 0]}}, "player.saves.zip.not_zip": {"en": "This file is not a saves file this player reads (it is not an ordinary ZIP file).", "ph": {}}, "player.saves.zip.packing": {"en": "This saves file is compressed in a way this player does not read.", "ph": {}}, "player.saves.zip.too_large": {"en": "This saves file is larger than the player reads.", "ph": {}}, "player.saves.zip.twice": {"en": "This saves file names one member twice.", "ph": {}}});
/* ccs-l10n:end */
const T=(k, a)=>CCSL10N.t(k, a);   // a message (read when it is said)
const BUNDLE='ccs-game-saves/2', BUNDLE_V1='ccs-game-saves/1', MANIFEST='ccs-game-saves.json';
const ROOT='/data/ccs-root.json', GAMES='/data/games/', PREFS='/data/prefs/', JOURNAL='/data/journal/';
const SCHEMA={root:'ccs-save-root/1', identity:'ccs-save-identity/1', gen:'ccs-cart-generation/2', active:'ccs-cart-active/1', slot:'ccs-state-slot/1',
  journal:'ccs-save-journal/2', receipt:'ccs-transfer-receipt/1', catchup:'ccs-catchup-journal/1', start:'ccs-cart-start/1', sync:'ccs-player-sync/1'};
// the game player's own per-build names (version 1 layout) and preferences
const V1_FILE=/^(cart\.sav|slot[1-4]\.ccsstate|slot-names\.json|last-used\.json|game\.json|continue\.ccsstate|cart-set-aside-[0-9]{1,14}(-[0-9]{1,2})?\.sav)$/;
const V1_PREF=/^\/data\/(player-(settings|pads|assign|display)\.json|game-settings\/[A-Za-z0-9][A-Za-z0-9._-]{0,80}\.json)$/;
const SLOT_FILE=/^(slot[1-4]|continue)\.ccsstate$/, NOTE=/^(slot-names|last-used|game)\.json$/, ASIDE=/^cart-set-aside-[0-9]{1,14}(-[0-9]{1,2})?\.sav$/;
const LOCK_FILE=/^\/data\/saves\/[0-9a-f]{64}\/session\.lock$/;
const LIVE_LOCK=()=>T('player.saves.lock.live');
// an earlier native player's lock, judged by the store before anything of its folder is read: abandoned and now held by the store, or refused
async function lockOk(s, p){ const st=await s.lockState(p); if(st==='held'||st==='gone') return; if(st==='live') fail(LIVE_LOCK(), 'busy');
  fail(T('player.saves.lock.unknown'), 'adopt'); }
const SLOTS=['slot1', 'slot2', 'slot3', 'slot4', 'continue'];
const SHA=/^[0-9a-f]{64}$/, UUID=/^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/, GEN=/^g[0-9]{6}$/, STATE=/^s[0-9]{6}$/, HELD=/^h[0-9]{6}$/;
const KEY='([0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}|c-[0-9a-f]{64})';
const FAM=new RegExp('^'+KEY+'$'), GAME_KEY=FAM;
// every name this model writes inside a game's folder
const OWN_GAME=new RegExp('^/data/games/'+KEY+'/(identity\\.json|cart/'+KEY+'/(active\\.json|start\\.json|g[0-9]{6}\\.json|g[0-9]{6}\\.[vh][0-9]{6}\\.sav)|builds/[0-9a-f]{64}/((slot[1-4]|continue)\\.(json|s[0-9]{6}\\.ccsstate)|(slot-names|last-used|game)\\.json|cart-set-aside-[0-9]{1,14}(-[0-9]{1,2})?\\.sav))$');
const LIMITS={state:(8<<20)+65536, cart:1<<20, note:65536, bundle_files:4000, bundle_bytes:256<<20};

class SaveError extends Error{ constructor(msg, code){ super(msg); this.name='SaveError'; this.code=code||'saves'; this.ccsWhy=msg; } }
const fail=(m,c)=>{ throw new SaveError(m,c); };
const enc=s=>new TextEncoder().encode(typeof s==='string'?s:JSON.stringify(s, null, 1)+'\n');
const dec=u8=>new TextDecoder('utf-8',{fatal:true}).decode(u8);
const json=u8=>{ try{ return JSON.parse(dec(u8)); }catch(e){ return null; } };
const isObj=v=>v!==null&&typeof v==='object'&&!Array.isArray(v);
const arr=v=>Array.isArray(v)?v:[];
const now=()=>new Date().toISOString();
const pad=n=>String(n).padStart(6,'0');
const num=(id, n)=>parseInt(id.slice(1),10)||0;
const uuid=()=>(globalThis.crypto&&crypto.randomUUID)?crypto.randomUUID():'xxxxxxxx-xxxx-4xxx-8xxx-xxxxxxxxxxxx'.replace(/x/g,()=>(Math.random()*16|0).toString(16));
async function sha256(u8){ const h=await crypto.subtle.digest('SHA-256', u8); return [...new Uint8Array(h)].map(b=>b.toString(16).padStart(2,'0')).join(''); }
// a fixed identity derived from text (UUID version 8): the same earlier save always gets the same generation ID
async function uuidFrom(text){ const h=await sha256(enc(text)); return `${h.slice(0,8)}-${h.slice(8,12)}-8${h.slice(13,16)}-${(8|(parseInt(h[16],16)&3)).toString(16)}${h.slice(17,20)}-${h.slice(20,32)}`; }
const u8of=b=>b instanceof Uint8Array?b:new Uint8Array(b);

const CONFLICT_ROOT=()=>T('player.saves.root.other_game');
const CONFLICT_GAME=()=>T('player.saves.game.other_game');
const UNBOUND=()=>T('player.saves.root.unbound');
// what: which record, as the message's case (root, game, listed_game, cart, cart_pointer, cart_in_use, slot, move, offers, preference)
const DAMAGED=what=>T('player.saves.record_damaged', {record:what});

// a game's key in a root: its permanent package ID, or c-<content SHA-256> for a game known only by its exact content
const gameKey=id=>id.game_id?id.game_id:'c-'+id.content_sha256;
const familyKey=id=>id.save_family?id.save_family:'c-'+id.content_sha256;
function checkIdentity(id){
  if(!isObj(id)) fail(T('player.saves.identity.none'), 'identity');
  if(id.game_id!=null){ if(!UUID.test(id.game_id)) fail(T('player.saves.identity.not_permanent'), 'identity'); if(!id.region) fail(T('player.saves.identity.no_region'), 'identity');
    if(!UUID.test(id.save_family||'')) fail(T('player.saves.identity.no_family'), 'identity'); }
  else if(!SHA.test(id.content_sha256||'')) fail(T('player.saves.identity.no_content'), 'identity');
  if(!SHA.test(id.build_content_sha256||'')) fail(T('player.saves.identity.build_no_content'), 'identity');
  return id; }

// ---- the store: names first (list reads no save), then only the files a checked entry point needs ----
function S(store){
  if(!store||typeof store.list!=='function'||typeof store.get!=='function'||typeof store.apply!=='function')
    fail(T('player.saves.store.cannot_list'), 'store');
  const get=async p=>{ const r=await store.get(p); return r&&r.bytes?u8of(r.bytes):null; };
  const listing=async()=>{ const l=await store.list(); if(!Array.isArray(l)) fail(T('player.saves.store.no_list'), 'store');
    return l.map(f=>({path:String(f&&f.path), size:f&&Number.isFinite(f.size)&&f.size>=0?f.size:0})); };
  return {
    // an earlier native player's session.lock: 'held' (abandoned; the store now holds it for this session), 'live' (a program holds it),
    // 'gone', or null when this store cannot tell (then it is never taken as abandoned)
    lockState:async p=>typeof store.lockState==='function'?await store.lockState(p):null,
    get, put:(p,u8)=>store.apply({op:'put', p, u8:u8of(u8), bytes:u8of(u8)}), del:p=>store.apply({op:'del', p}), move:(p,to)=>store.apply({op:'move', p, to}),
    list:async()=>(await listing()).map(f=>f.path),
    usage:async()=>{ const l=await listing(); return {files:l.length, bytes:l.reduce((a,f)=>a+f.size,0), size:new Map(l.map(f=>[f.path, f.size]))}; },
    // the most the store holds: its own limits, or the standard ones every host keeps when it does not say
    limits:async()=>{ const v=typeof store.limits==='function'?await store.limits():STORE_LIMITS;
      if(!isObj(v)||!Number.isInteger(v.files)||v.files<=0||!Number.isInteger(v.bytes)||v.bytes<=0) fail(T('player.saves.store.no_limits'), 'store');
      return {files:v.files, bytes:v.bytes}; },
  }; }

// ---- room. A store holds at most its limits and refuses any write past them. A step that adds history (a save state, a cartridge
// generation, progress kept beside one, an import, an adoption) is admitted only when all of it fits and a reserve stays free, so the
// game's own saves, notes and settings, and the recovery of an interrupted write, keep their room when history fills the store. An
// ordinary write (a cartridge save's next version, a record, a note) needs room only for itself. A record replaced counts at its new
// size. Nothing is removed to make room except the same step's own leftovers: versions an earlier commit already replaced and copies an
// interrupted write left that no record names; never committed history and never another file. ----
const STORE_LIMITS={files:4000, bytes:256<<20};
const reserveOf=L=>({files:Math.max(4, Math.ceil(L.files/250)), bytes:Math.ceil(L.bytes/16)});
const FULL=()=>T('player.saves.room.full');
const jsize=o=>enc(o).length;
// need: {files, bytes} or a function of the store's use (for a record replaced at its new size); u: that use when the step has it already
async function admit(s, need, {growth=false, why}={}, u){
  const L=await s.limits(); u=u||await s.usage(); const n=typeof need==='function'?need(u):need, R=growth?reserveOf(L):{files:0, bytes:0};
  if(u.files+n.files+R.files>L.files||u.bytes+n.bytes+R.bytes>L.bytes) fail(why||FULL(), 'full');
  return u; }
async function fits(s, need, opt, u){ try{ await admit(s, need, opt, u); return true; }catch(e){ if(e.code==='full') return false; throw e; } }
// admitted as it is, or, when there is no room, after removing the step's own leftovers (leftovers() lists them); otherwise refused
async function admitOrReclaim(s, need, opt, leftovers, u){
  if(await fits(s, need, opt, u)) return; const l=await leftovers(); if(!l.length) return admit(s, need, opt, u);
  for(const p of l) await s.del(p); return admit(s, need, opt); }
// a record this model wrote: null when absent; present but unreadable or of another kind refuses (it is never replaced as if absent)
async function readRec(s, p, schema, what){ const b=await s.get(p); if(!b) return null; const v=json(b); if(!isObj(v)||v.schema!==schema) fail(DAMAGED(what), 'record'); return v; }
async function same(s, p, digest){ const b=await s.get(p); return !!b&&(await sha256(b))===digest; }
async function putChecked(s, p, bytes, digest, why){ await s.put(p, bytes); if(!(await same(s, p, digest))) fail(why||T('player.saves.write.read_back'), 'write'); }

// ---- save states: the game player's own container, "CCSSTATE", header length, JSON header naming its build, then the state ----
function stateHeader(b){ if(b.length<12||String.fromCharCode(...b.subarray(0,8))!=='CCSSTATE') return null; const hl=(b[8]|b[9]<<8|b[10]<<16|b[11]<<24)>>>0;
  if(hl<=0||hl>65536||12+hl>b.length) return null; const h=json(b.subarray(12,12+hl)); return isObj(h)?{h, hl}:null; }
const str=(v,n)=>typeof v==='string'?v.slice(0,n):null;
// the state's own identity: it must be a Classic Cart Studio state naming exactly this build; its own check (size and CRC-32) is recorded,
// and a state that fails it is kept as it is and reported, as the game player shows it (never loaded, never deleted)
// at: where the state is, as the messages say it: undefined (here), 'file' (in the file being imported) or {name} (an earlier file, named)
function stateCheck(b, build, at){
  const x=stateHeader(b), w=at&&typeof at==='object'?{where:'name', name:at.name}:{where:at==='file'?'file':'here'};
  if(!x||x.h.schema!=='ccs-save-state/1'||!SHA.test(x.h.rom_content_sha256||'')) fail(T('player.saves.state.damaged', w), 'state');
  if(x.h.rom_content_sha256!==build) fail(T('player.saves.state.other_build', w), 'wrong-build');
  const payload=b.subarray(12+x.hl), ok=payload.length===x.h.size&&(crc32(payload)>>>0).toString(16).padStart(8,'0')===x.h.crc32;
  return {header:{core:str(x.h.core,40), core_version:str(x.h.core_version,80), core_build:str(x.h.core_build,120), platform:str(x.h.platform,40), size:Number.isInteger(x.h.size)?x.h.size:null,
    crc32:str(x.h.crc32,8), created:str(x.h.created,40), kind:str(x.h.kind,20)}, check:ok?'ok':'damaged'}; }
// cores whose save states come only from this person's own saved games, never from a file that may be someone else's (an imported
// saved-progress file): the Super NES core's own notes say its states are not checked thoroughly enough on load for that. A transfer
// between two of this person's own roots carries them (ownStates)
const OWN_STATES_ONLY=['supafaust'];
function ownOnly(b){ const x=stateHeader(b); return !!x&&OWN_STATES_ONLY.includes(x.h.core); }
// a note naming another build is that build's, not this one's
function noteCheck(b, build){ const v=json(b); if(isObj(v)&&typeof v.rom_content_sha256==='string'&&v.rom_content_sha256!==build) fail(T('player.saves.note.other_build'), 'wrong-build'); }

// ---- binding a root ----
function rootWant(expect){
  if(!isObj(expect)||(expect.kind!=='game'&&expect.kind!=='library')) fail(T('player.saves.root.kind_unknown'), 'identity');
  const want={schema:SCHEMA.root, kind:expect.kind, edition:expect.edition||'local'};
  if(expect.kind==='game'){ const g=expect.game; if(!g||!UUID.test(g.game_id||'')||!g.region||!g.storage_key) fail(T('player.saves.root.identity_incomplete'), 'identity');
    want.game={game_id:g.game_id, region:g.region, storage_key:g.storage_key}; }
  return want; }
const sameGameOf=(a,b)=>!!a&&!!b&&a.game_id===b.game_id&&a.region===b.region&&a.storage_key===b.storage_key;
const sameRoot=(m,w)=>isObj(m)&&m.kind===w.kind&&(m.edition||'local')===w.edition&&(w.kind!=='game'||sameGameOf(m.game, w.game));
const isLegacy=p=>p.startsWith('/data/saves/')||V1_PREF.test(p);
const isV2=p=>p.startsWith(GAMES)||p.startsWith(PREFS)||p.startsWith(JOURNAL);
// expect: {kind:'game', edition, game:{game_id, region, storage_key}} or {kind:'library', edition}
// returns {marker, created, legacy:[names], resume:journal id|null}. Only ccs-root.json (and, in a root without it, an interrupted
// adoption's journal) is read here; the names of earlier files are listed so an adoption can be offered. Nothing else is read.
async function bindRoot(store, expect){
  const s=S(store), want=rootWant(expect), rb=await s.get(ROOT);
  if(rb){ const m=json(rb);
    if(!isObj(m)||m.schema!==SCHEMA.root) fail(T('player.saves.root.record_unreadable'), 'root');
    if(m.kind!==want.kind||(m.edition||'local')!==want.edition) fail(T('player.saves.root.other_kind'), 'root');
    if(want.kind==='game'&&!sameGameOf(m.game, want.game)) fail(CONFLICT_ROOT(), 'conflict');
    if(isObj(m.adopted)&&UUID.test(m.adopted.journal||'')){   // an adoption interrupted after its root record: its journal is completed
      const jp=JOURNAL+'adopt-'+m.adopted.journal+'.json', j=json((await s.get(jp))||new Uint8Array());
      const done=enc(Object.assign({}, j, {state:'done', done:now()}));   // with no room for it the journal stays "copied"; the root record says the rest
      if(validJournal(j, m.adopted.journal, want)&&j.state==='copied'&&await fits(s, u=>({files:0, bytes:done.length-(u.size.get(jp)||0)}))) await s.put(jp, done); }
    return {marker:m, created:false, legacy:[], resume:null}; }
  const names=await s.list(), legacy=names.filter(isLegacy), open=await adoptionInProgress(s, names, want);
  if(legacy.length||open) return {marker:null, created:false, legacy, resume:open?open.id:null};
  want.created=now(); await s.put(ROOT, enc(want)); return {marker:want, created:true, legacy:[], resume:null}; }
// the root record every later entry point requires; a fixed game's root holds only that game
async function checkRoot(s, id){
  const m=await readRec(s, ROOT, SCHEMA.root, 'root');
  if(!m) fail(T('player.saves.root.not_opened'), 'unbound');
  if(m.kind==='game'){ if(!isObj(m.game)) fail(DAMAGED('root'), 'record');
    if(id&&(!id.game_id||id.game_id!==m.game.game_id||id.region!==m.game.region||(id.storage_key&&id.storage_key!==m.game.storage_key))) fail(CONFLICT_ROOT(), 'conflict'); }
  else if(m.kind!=='library') fail(DAMAGED('root'), 'record');
  return m; }

// ---- a game in a root: its record is checked before anything of it is read; a folder without its record is never adopted silently ----
const identityOf=id=>({schema:SCHEMA.identity, game_key:gameKey(id), game_id:id.game_id||null, region:id.region||null, content_sha256:id.game_id?null:id.content_sha256});
const sameIdentity=(c,w)=>c.game_key===w.game_key&&(c.game_id||null)===w.game_id&&(c.region||null)===w.region&&(c.content_sha256||null)===w.content_sha256;
async function checkGame(s, id, create){
  const want=identityOf(id), p=`${GAMES}${want.game_key}/identity.json`, cur=await readRec(s, p, SCHEMA.identity, 'game');
  if(cur){ if(!sameIdentity(cur, want)) fail(CONFLICT_GAME(), 'conflict'); return cur; }
  if((await s.list()).some(n=>n.startsWith(`${GAMES}${want.game_key}/`))) fail(T('player.saves.game.no_record'), 'unbound');
  if(!create) return null;
  want.created=now(); if(id.title) want.title=String(id.title).slice(0,120); await s.put(p, enc(want)); return want; }

// ---- cartridge-save generations ----
const cartDir=(gk, fam)=>`${GAMES}${gk}/cart/${fam}/`;
function validGen(r, g, fam){
  return isObj(r)&&r.generation===g&&UUID.test(r.gen_id||'')&&r.family===fam&&Number.isInteger(r.version)&&r.version>=1&&r.file===`${g}.v${pad(r.version)}.sav`&&SHA.test(r.sha256||'')
    &&Number.isInteger(r.length)&&isObj(r.build)&&SHA.test(r.build.content_sha256||'')&&Array.isArray(r.superseded)&&Array.isArray(r.held)
    &&(r.previous===null||(isObj(r.previous)&&SHA.test(r.previous.sha256||'')&&typeof r.previous.file==='string'))
    &&r.held.every(h=>isObj(h)&&HELD.test(h.held||'')&&h.file===`${g}.${h.held}.sav`&&SHA.test(h.sha256||'')&&Number.isInteger(h.length)); }
async function readGen(s, dir, g, fam){ const r=await readRec(s, dir+g+'.json', SCHEMA.gen, 'cart'); if(r&&!validGen(r, g, fam)) fail(DAMAGED('cart'), 'record'); return r; }
async function gensOf(s, names, dir, fam){ const out=[];
  for(const n of names){ if(!n.startsWith(dir)) continue; const m=/^(g[0-9]{6})\.json$/.exec(n.slice(dir.length)); if(m) out.push(await readGen(s, dir, m[1], fam)); }
  return out.sort((a,b)=>a.generation<b.generation?-1:1); }
async function activeOf(s, dir){ const a=await readRec(s, dir+'active.json', SCHEMA.active, 'cart_pointer'); if(a&&!GEN.test(a.generation||'')) fail(DAMAGED('cart_pointer'), 'record'); return a?a.generation:null; }
const knownShas=r=>new Set([r.sha256, r.previous&&r.previous.sha256, ...r.held.map(h=>h.sha256)].filter(Boolean));
// a free name: one not used yet, or an earlier interrupted write's copy of exactly these bytes (reused, never overwritten)
async function freeName(s, names, make, start, digest){ for(let n=start;;n++){ const p=make(n); if(!names.has(p)) return {p, n, reuse:false}; if(await same(s, p, digest)) return {p, n, reuse:true}; } }
// a new generation (history): its first version, then its record, then (when asked) the pointer, each read back; admitted as a whole first
// (admitted: the caller admitted a larger step that includes it)
async function addGeneration(s, gk, fam, bytes, {id, gen_id, version=1, layout=null, build, source, activate, admitted}){
  const dir=cartDir(gk, fam), u=await s.usage(), names=new Set(u.size.keys()), digest=await sha256(bytes);
  let g, file, reuse=false;
  for(let n=1;;n++){ g='g'+pad(n); if(names.has(dir+g+'.json')) continue; file=`${g}.v${pad(version)}.sav`;
    if(![...names].some(p=>p.startsWith(dir+g+'.'))) break;                                   // a number nothing used
    if(names.has(dir+file)&&await same(s, dir+file, digest)){ reuse=true; break; } }           // an interrupted creation of these same bytes
  const t=now(), meta={schema:SCHEMA.gen, generation:g, gen_id:gen_id||uuid(), family:fam, game_key:gk, region:(id&&id.region)||null, layout, build:{content_sha256:build},
    version, file, sha256:digest, length:bytes.length, created:t, updated:t, source, previous:null, superseded:[], held:[]};
  const ap=dir+'active.json', ptr=enc({schema:SCHEMA.active, generation:g, updated:t});
  if(!admitted) await admit(s, u=>({files:(reuse?0:1)+1+(activate&&!u.size.has(ap)?1:0), bytes:(reuse?0:bytes.length)+jsize(meta)+(activate?ptr.length-(u.size.get(ap)||0):0)}), {growth:true}, u);
  if(!reuse) await putChecked(s, dir+file, bytes, digest, T('player.saves.write.cart_read_back'));
  await s.put(dir+g+'.json', enc(meta));
  if(activate) await s.put(ap, ptr);
  return meta; }
// a write of an existing generation: a new version file, then the record naming it (the commit). The record keeps the version before it;
// files this generation no longer needs (the version before that, and copies an interrupted write left between them) are removed only
// after the commit, only by their own names in this generation's folder, and a removal that fails is retried at the next commit. An
// ordinary write: it needs room for the new version and the record's new size; without it, this generation's own leftovers (versions an
// earlier commit already replaced, copies an interrupted write left above the committed version) are removed first, never the committed
// version or the one before it; with still no room it is refused and the committed version stays as it is.
async function commitCart(s, gk, fam, g, bytes){
  const dir=cartDir(gk, fam), rec=await readGen(s, dir, g, fam); if(!rec) fail(DAMAGED('cart'), 'record');
  const digest=await sha256(bytes); if(digest===rec.sha256&&bytes.length===rec.length) return rec;
  const u=await s.usage(), names=new Set(u.size.keys()), f=await freeName(s, names, n=>`${dir}${g}.v${pad(n)}.sav`, rec.version+1, digest), file=f.p.slice(dir.length);
  const own=x=>{ const m=/^(g[0-9]{6})\.v([0-9]{6})\.sav$/.exec(x); return m&&m[1]===g?+m[2]:0; }, kept=new Set([rec.file, rec.previous&&rec.previous.file, file]);
  const drop=new Set(rec.superseded.filter(x=>names.has(dir+x))); if(rec.previous) drop.add(rec.previous.file);
  for(const p of names){ if(!p.startsWith(dir)) continue; const k=own(p.slice(dir.length)); if(k>rec.version&&k<f.n) drop.add(p.slice(dir.length)); }
  drop.delete(file); drop.delete(rec.file);
  const superseded=[...drop].filter(x=>own(x)>0).sort(), rp=dir+g+'.json';
  const next=Object.assign({}, rec, {version:f.n, file, sha256:digest, length:bytes.length, updated:now(), previous:{version:rec.version, file:rec.file, sha256:rec.sha256, length:rec.length}, superseded});
  const leftovers=async()=>[...new Set([...rec.superseded.filter(x=>names.has(dir+x)), ...[...names].filter(p=>p.startsWith(dir)&&own(p.slice(dir.length))>rec.version).map(p=>p.slice(dir.length))])]
    .filter(x=>own(x)>0&&!kept.has(x)).map(x=>dir+x);
  await admitOrReclaim(s, w=>({files:f.reuse?0:1, bytes:(f.reuse?0:bytes.length)+jsize(next)-(w.size.get(rp)||0)}), {}, leftovers, u);
  if(!f.reuse) await putChecked(s, f.p, bytes, digest, T('player.saves.write.cart_read_back'));
  await s.put(rp, enc(next));
  for(const x of superseded){ try{ await s.del(dir+x); }catch(e){} }
  return next; }
// other bytes for a generation already here (an import; history): kept beside it, listed in its record, never made active by the import
async function addHeld(s, gk, fam, g, bytes, meta, {admitted}={}){
  const dir=cartDir(gk, fam), rec=await readGen(s, dir, g, fam), digest=await sha256(bytes); if(knownShas(rec).has(digest)) return {rec, added:false};
  const u=await s.usage(), names=new Set(u.size.keys()), start=rec.held.reduce((a,h)=>Math.max(a, num(h.held)),0)+1, f=await freeName(s, names, n=>`${dir}${g}.h${pad(n)}.sav`, start, digest);
  const rp=dir+g+'.json', next=Object.assign({}, rec, {held:rec.held.concat([Object.assign({held:'h'+pad(f.n), file:f.p.slice(dir.length), sha256:digest, length:bytes.length, received:now()}, meta)]), updated:now()});
  if(!admitted) await admit(s, w=>({files:f.reuse?0:1, bytes:(f.reuse?0:bytes.length)+jsize(next)-(w.size.get(rp)||0)}), {growth:true}, u);
  if(!f.reuse) await putChecked(s, f.p, bytes, digest);
  await s.put(rp, enc(next)); return {rec:next, added:true}; }

// ---- synced saves (Sync Saves, Classic Cart Studio's library): a cartridge save read from a console is a generation of its own, source
// "console", or "console-kept" for the console's save copied here before a send replaced it. Their bytes are never changed (a session's
// first different write starts a "continued" generation instead), and their source is only that kind: nothing in a record names a
// console, a computer, a path or a sync ----
const PROTECTED=new Set(['console', 'console-kept']);
const isProtected=r=>!!r&&isObj(r.source)&&PROTECTED.has(r.source.kind);
// a source as an export or an import carries it: a synced save's as its kind only, and at any depth no local reference (the path an
// earlier save was copied from, a journal or a receipt)
function portableSource(src){ if(!isObj(src)) return src; if(PROTECTED.has(src.kind)) return {kind:src.kind};
  if(src.kind==='continued') return GEN.test(src.from||'')?{kind:'continued', from:src.from}:{kind:'continued'};
  const o={}; for(const [k, v] of Object.entries(src)){ if(k==='journal'||k==='receipt'||(k==='from'&&typeof v==='string'&&!GEN.test(v)&&!SLOTS.includes(v))) continue;
    o[k]=k==='from_source'?portableSource(v):v; }
  return o; }
// a new generation's record and the family's pointer at their sizes (as addGeneration writes them), for room counted before it is made
const genRecSize=(gk, fam, id, length, layout, build, source)=>{ const t=now(); return jsize({schema:SCHEMA.gen, generation:'g000000', gen_id:'00000000-0000-4000-8000-000000000000',
  family:fam, game_key:gk, region:(id&&id.region)||null, layout, build:{content_sha256:build}, version:1, file:'g000000.v000001.sav', sha256:'0'.repeat(64), length,
  created:t, updated:t, source, previous:null, superseded:[], held:[]}); };
const ptrOf=g=>enc({schema:SCHEMA.active, generation:g, updated:now()});
// the synced start (local only; never exported, imported or copied): start.json beside the family's pointer names the console save that
// became active (generation, SHA-256, length), its build and that build's slots with the state each held then. Pending only while that
// generation is the one in use with those bytes. Made only by consoleAdd; it goes when the game player says the game was started from it
// or a slot was loaded, and whenever it no longer matches.
const NUM_SLOTS=['slot1', 'slot2', 'slot3', 'slot4'];
const markPath=(gk, fam)=>cartDir(gk, fam)+'start.json';
const validMark=m=>isObj(m)&&m.schema===SCHEMA.start&&GEN.test(m.generation||'')&&SHA.test(m.sha256||'')&&Number.isInteger(m.length)&&SHA.test(m.build||'')&&isObj(m.slots)
  &&Object.entries(m.slots).every(([k, v])=>NUM_SLOTS.includes(k)&&STATE.test(v||''));
// {mark: the pending mark or null, stale: a mark is there that is not pending (unreadable, or another save or other bytes are in use)}
async function markNow(s, gk, fam){
  const b=await s.get(markPath(gk, fam)); if(!b) return {mark:null, stale:false};
  const m=json(b), dir=cartDir(gk, fam), a=validMark(m)?await activeOf(s, dir):null, r=a&&a===m.generation?await readGen(s, dir, a, fam):null;
  return r&&r.sha256===m.sha256&&r.length===m.length?{mark:m, stale:false}:{mark:null, stale:true}; }
// a mark that is not pending goes (by its own name only; one that cannot be removed now is still never pending)
async function markSettle(s, gk, fam){ const st=await markNow(s, gk, fam); if(st.stale){ try{ await s.del(markPath(gk, fam)); }catch(e){} } return st.mark; }

// ---- save-state generations, per exact build and slot ----
function validSlot(r, build, slot){
  return isObj(r)&&r.build===build&&r.slot===slot&&Array.isArray(r.generations)&&r.generations.every(x=>isObj(x)&&STATE.test(x.state||'')&&x.file===`${slot}.${x.state}.ccsstate`&&SHA.test(x.sha256||'')&&Number.isInteger(x.length))
    &&(r.active===null||r.generations.some(x=>x.state===r.active)); }
async function readSlot(s, base, build, slot){ const r=await readRec(s, base+slot+'.json', SCHEMA.slot, 'slot'); if(r&&!validSlot(r, build, slot)) fail(DAMAGED('slot'), 'record'); return r; }
// a state into a slot (history): a new generation (or the one already holding these exact bytes), the slot's record last; earlier ones
// stay. Admitted as a whole first; without room, only this slot's own copies an interrupted save left (state files no record names) are
// removed first, never a state the record lists; with still no room it is refused and the slot stays as it was.
async function commitState(s, base, build, slot, bytes, source, {activate=true, admitted=false}={}){
  const info=stateCheck(bytes, build), digest=await sha256(bytes), t=now(), rp=base+slot+'.json';
  const cur=await readSlot(s, base, build, slot), rec=cur||{schema:SCHEMA.slot, build, slot, active:null, generations:[], created:t};
  const have=rec.generations.find(x=>x.sha256===digest&&x.length===bytes.length);
  if(have){ if(activate&&rec.active!==have.state){ const next=enc(Object.assign({}, rec, {active:have.state, updated:t}));
      if(!admitted) await admit(s, u=>({files:0, bytes:next.length-(u.size.get(rp)||0)})); await s.put(rp, next); }
    return {entry:have, result:'duplicate'}; }
  const u=await s.usage(), names=new Set(u.size.keys()), start=rec.generations.reduce((a,x)=>Math.max(a, num(x.state)),0)+1, f=await freeName(s, names, n=>`${base}${slot}.s${pad(n)}.ccsstate`, start, digest);
  const entry={state:'s'+pad(f.n), file:f.p.slice(base.length), sha256:digest, length:bytes.length, header:info.header, check:info.check, written:t, source};
  const next=enc(Object.assign({}, rec, {generations:rec.generations.concat([entry]), active:activate?entry.state:rec.active, updated:t}));
  const listed=new Set(rec.generations.map(x=>x.file)), mine=new RegExp('^'+slot+'\\.s[0-9]{6}\\.ccsstate$');
  const leftovers=async()=>[...names].filter(p=>p.startsWith(base)&&p!==f.p&&mine.test(p.slice(base.length))&&!listed.has(p.slice(base.length)));
  if(!admitted) await admitOrReclaim(s, w=>({files:(f.reuse?0:1)+(w.size.has(rp)?0:1), bytes:(f.reuse?0:bytes.length)+next.length-(w.size.get(rp)||0)}), {growth:true}, leftovers, u);
  if(!f.reuse) await putChecked(s, f.p, bytes, digest, T('player.saves.write.state_read_back'));
  await s.put(rp, next);
  return {entry, result:'added'}; }

// ---- what a build may do with the family's active cartridge save (records only; no save is read) ----
// {kind:'none'} no progress yet; 'same' this build's own; 'compatible' declared readable; 'unknown' needs the person's choice
async function cartDecision(store, id){
  checkIdentity(id); const s=S(store); await checkRoot(s, id); if(!(await checkGame(s, id, false))) return {kind:'none'};
  const dir=cartDir(gameKey(id), familyKey(id)), g=await activeOf(s, dir); if(!g) return {kind:'none'};
  const meta=await readGen(s, dir, g, familyKey(id)); if(!meta) fail(DAMAGED('cart_in_use'), 'record');
  if(meta.build.content_sha256===id.build_content_sha256&&meta.layout===id.cart_layout) return {kind:'same', generation:g, meta};
  if(id.cart_layout!=null&&(meta.layout===id.cart_layout||(id.reads_cart_layouts||[]).includes(meta.layout))) return {kind:'compatible', generation:g, meta};
  return {kind:'unknown', generation:g, meta}; }

// ---- one play session of one build: the game player's own per-build files, kept as the records above ----
// choice for an active save of unknown compatibility: 'use' (play from it; the first write starts a new generation) or 'fresh' (start
// without it; the earlier progress stays, the first write starts a new generation that becomes active). Without a choice, 'unknown' refuses.
async function session(store, id, {choice}={}){
  checkIdentity(id); const s=S(store), root=await checkRoot(s, id); await checkGame(s, id, true);
  const prefAt=p=>root.kind==='library'?p:PREFS+p.slice(6);   // where this root keeps the player's settings files
  const d=await cartDecision(store, id); if(d.kind==='unknown'&&choice!=='use'&&choice!=='fresh') fail(T('player.saves.session.choice_needed'), 'choice');
  const gk=gameKey(id), fam=familyKey(id), sha=id.build_content_sha256, V=`/data/saves/${sha}/`, B=`${GAMES}${gk}/builds/${sha}/`, dir=cartDir(gk, fam);
  await markSettle(s, gk, fam);   // a synced start that no longer matches the save in use goes
  let writeGen=d.kind==='same'?d.generation:null, setAside=false;   // the generation this session writes to, once known
  const showCart=d.kind==='same'||d.kind==='compatible'||(d.kind==='unknown'&&choice==='use');
  const real=p=>{ if(p.startsWith(V)){ const n=p.slice(V.length); if(n==='cart.sav') return {k:'cart'}; if(n==='cart-sync.json') return {k:'sync'};
      if(SLOT_FILE.test(n)) return {k:'state', slot:n.slice(0,-9)};
      if(NOTE.test(n)||ASIDE.test(n)) return {k:'file', p:B+n}; return null; }
    if(V1_PREF.test(p)) return {k:'file', p:prefAt(p)}; return null; };
  const cartGen=()=>setAside?writeGen:(writeGen||(showCart?d.generation:null));   // the generation whose bytes the player is given
  const cartBytes=async()=>{ const g=cartGen(); if(!g) return null;
    const rec=await readGen(s, dir, g, fam); if(!rec) fail(DAMAGED('cart_in_use'), 'record'); const b=await s.get(dir+rec.file);
    if(!b||(await sha256(b))!==rec.sha256) fail(T('player.saves.session.cart_mismatch'), 'damaged'); return b; };
  const stateBytes=async slot=>{ const r=await readSlot(s, B, sha, slot); if(!r||!r.active) return null; const e=r.generations.find(x=>x.state===r.active); return s.get(B+e.file); };
  // the synced-start state the player reads when the game opens (cart-sync.json, never a file of the store): pending while the synced
  // start is, with the slots this build had before it; the guard while the save it is given is a synced one ("full" when its first
  // different write would find no room for the generation that keeps it apart, so the player refuses what would replace it). null: nothing
  const syncBytes=async()=>{ const g=cartGen(); if(!g) return null; const rec=await readGen(s, dir, g, fam); if(!rec) fail(DAMAGED('cart_in_use'), 'record');
    const st=await markNow(s, gk, fam), pending=!!st.mark&&st.mark.generation===g, before=[];
    if(pending&&st.mark.build===sha) for(const slot of NUM_SLOTS){ const was=st.mark.slots[slot]; if(!was) continue; const r=await readSlot(s, B, sha, slot); if(r&&r.active===was) before.push(slot); }
    let guard='none';
    if(isProtected(rec)){ const ap=dir+'active.json', recSize=genRecSize(gk, fam, id, rec.length, id.cart_layout!=null?id.cart_layout:null, sha, {kind:'continued', from:g}), ptr=ptrOf(g).length;
      guard=await fits(s, u=>({files:2+(u.size.has(ap)?0:1), bytes:rec.length+recSize+ptr-(u.size.get(ap)||0)}), {growth:true})?'room':'full'; }
    if(!pending&&guard==='none') return null;
    return new TextEncoder().encode(JSON.stringify({schema:SCHEMA.sync, mode:'store', pending, before, guard})+'\n'); };
  const writeCart=async bytes=>{ if(bytes.length>LIMITS.cart) fail(T('player.saves.session.cart_too_large'), 'bounds');
    if(writeGen){ const rec=await readGen(s, dir, writeGen, fam); if(!rec) fail(DAMAGED('cart'), 'record');
      if(!isProtected(rec)){ await commitCart(s, gk, fam, writeGen, bytes); return; }
      if(rec.length===bytes.length&&rec.sha256===await sha256(bytes)) return;   // a synced save written back as it came (every launch): nothing changes
      // the first different write: a new generation continues from the synced save (history: with the reserve; without room the write is
      // refused and the synced save stays exactly as it came)
      writeGen=(await addGeneration(s, gk, fam, bytes, {id, layout:id.cart_layout!=null?id.cart_layout:null, build:sha, source:{kind:'continued', from:rec.generation}, activate:true})).generation;
      await markSettle(s, gk, fam); return; }
    const src=setAside?{kind:'new-after-set-aside', build:sha}:d.kind==='none'?{kind:'new', build:sha}:showCart?{kind:d.kind==='compatible'?'adopted':'adopted-by-choice', from:d.generation, build:sha}:{kind:'new-by-choice', previous_active:d.generation, build:sha};
    writeGen=(await addGeneration(s, gk, fam, bytes, {id, layout:id.cart_layout!=null?id.cart_layout:null, build:sha, source:src, activate:true})).generation; };
  const view={
    async all(){ const out=[], names=await s.list();
      for(const p of names){ if(p.startsWith(B)){ const n=p.slice(B.length); if(NOTE.test(n)||ASIDE.test(n)){ const b=await s.get(p); if(b) out.push({path:V+n, bytes:b}); } }
        else if(root.kind!=='library'&&p.startsWith(PREFS)&&V1_PREF.test('/data/'+p.slice(PREFS.length))){ const b=await s.get(p); if(b) out.push({path:'/data/'+p.slice(PREFS.length), bytes:b}); }
        else if(root.kind==='library'&&V1_PREF.test(p)){ const b=await s.get(p); if(b) out.push({path:p, bytes:b}); } }
      for(const slot of SLOTS){ const b=await stateBytes(slot); if(b) out.push({path:V+slot+'.ccsstate', bytes:b}); }
      const c=await cartBytes(); if(c) out.push({path:V+'cart.sav', bytes:c});
      const y=await syncBytes(); if(y) out.push({path:V+'cart-sync.json', bytes:y}); return out; },
    async get(p){ const r=real(p); if(!r) return undefined; const b=r.k==='cart'?await cartBytes():r.k==='sync'?await syncBytes():r.k==='state'?await stateBytes(r.slot):await s.get(r.p); return b?{path:p, bytes:b}:undefined; },
    async apply(j){
      const bytes=j.u8||j.bytes, r=real(j.p);
      if(!r) fail(T('player.saves.session.path_unknown'), 'name');
      // the player's record that the game was started from the synced save (or a slot was loaded): the synced start goes; nothing is stored
      if(r.k==='sync'){ const v=j.op==='put'&&bytes?json(u8of(bytes)):null;
        if(!isObj(v)||v.schema!==SCHEMA.sync||(v.consumed!=='start'&&v.consumed!=='slot')) fail(T('player.saves.session.path_unknown'), 'name');
        const mp=markPath(gk, fam); if(await s.get(mp)) await s.del(mp); return true; }
      if(r.k==='cart'){
        if(j.op==='put'){ await writeCart(u8of(bytes)); return true; }
        if(j.op==='move'){ const t=real(j.to); if(!t||t.k!=='file'||!ASIDE.test(j.to.slice(V.length))) fail(T('player.saves.session.not_request')); const c=await cartBytes(); if(!c) fail(T('player.saves.session.missing'), 'missing');
          await s.put(t.p, c); const a=await activeOf(s, dir); const g=writeGen||d.generation; if(a&&a===g) await s.del(dir+'active.json');
          writeGen=null; setAside=true; return true; }   // set aside: the bytes are kept beside the build, the generation too; the next write starts a new one
        if(j.op==='del') fail(T('player.saves.session.cart_kept'), 'keep');
        fail(T('player.saves.session.not_request')); }
      if(r.k==='state'){
        if(j.op==='put'){ if(bytes.length>LIMITS.state) fail(T('player.saves.session.state_too_large'), 'bounds'); await commitState(s, B, sha, r.slot, u8of(bytes), {kind:'saved', build:sha}); return true; }
        if(j.op==='del'){ const rec=await readSlot(s, B, sha, r.slot); if(rec&&rec.active) await s.put(B+r.slot+'.json', enc(Object.assign({}, rec, {active:null, updated:now()}))); return true; }   // the slot is emptied; its states stay
        if(j.op==='move'){ const t=real(j.to); if(!t||t.k!=='state') fail(T('player.saves.session.not_request')); const b=await stateBytes(r.slot); if(!b) fail(T('player.saves.session.missing'), 'missing');
          await commitState(s, B, sha, t.slot, b, {kind:'moved', from:r.slot}); const rec=await readSlot(s, B, sha, r.slot); await s.put(B+r.slot+'.json', enc(Object.assign({}, rec, {active:null, updated:now()}))); return true; }
        fail(T('player.saves.session.not_request')); }
      if(j.op==='put') return s.put(r.p, u8of(bytes));
      if(j.op==='del') return s.del(r.p);
      if(j.op==='move'){ const t=real(j.to); if(!t||t.k!=='file') fail(T('player.saves.session.not_request')); return s.move(r.p, t.p); }
      fail(T('player.saves.session.not_request')); },
  };
  return {view, decision:d}; }

// ---- reading what a root holds (for exports, history and tests): only games whose own record is this root's ----
async function describe(store){
  const s=S(store), root=await checkRoot(s, null), names=await s.list(), games={}, skipped=[];
  const keys=[...new Set(names.filter(p=>p.startsWith(GAMES)).map(p=>p.slice(GAMES.length).split('/')[0]))].sort();
  for(const gk of keys){ const mine=names.filter(p=>p.startsWith(`${GAMES}${gk}/`));
    if(!GAME_KEY.test(gk)){ skipped.push({game_key:gk, why:'not a game folder of this player'}); continue; }
    let identity; try{ identity=await readRec(s, `${GAMES}${gk}/identity.json`, SCHEMA.identity, 'listed_game'); }catch(e){ if(!(e instanceof SaveError)) throw e; skipped.push({game_key:gk, why:'its record cannot be read'}); continue; }
    if(!identity||identity.game_key!==gk){ skipped.push({game_key:gk, why:'it has no record of which game it belongs to'}); continue; }
    if(root.kind==='game'&&(identity.game_id!==root.game.game_id||identity.region!==root.game.region)){ skipped.push({game_key:gk, why:'another game or another region'}); continue; }
    const g=games[gk]={game_key:gk, identity, families:{}, builds:{}, unknown:[], uncommitted:[]}, used=new Set([`${GAMES}${gk}/identity.json`]);
    for(const fam of [...new Set(mine.map(p=>/^cart\/([^/]+)\//.exec(p.slice(GAMES.length+gk.length+1))).filter(Boolean).map(m=>m[1]))].sort()){
      if(!FAM.test(fam)) continue; const dir=cartDir(gk, fam), f=g.families[fam]={family:fam, active:await activeOf(s, dir), generations:{}}; used.add(dir+'active.json');
      used.add(dir+'start.json');   // the synced start: this computer's own note, never a save (never exported)
      for(const rec of await gensOf(s, mine, dir, fam)){ used.add(dir+rec.generation+'.json'); used.add(dir+rec.file); const bytes=await s.get(dir+rec.file);
        const held=[]; for(const h of rec.held){ used.add(dir+h.file); const hb=await s.get(dir+h.file); held.push(Object.assign({}, h, {bytes:hb, ok:!!hb&&(await sha256(hb))===h.sha256})); }
        if(rec.previous) used.add(dir+rec.previous.file);
        f.generations[rec.generation]={meta:rec, bytes, ok:!!bytes&&(await sha256(bytes))===rec.sha256&&bytes.length===rec.length, held}; }
      if(f.active&&!f.generations[f.active]) f.active_missing=true; }
    for(const build of [...new Set(mine.map(p=>/^builds\/([0-9a-f]{64})\//.exec(p.slice(GAMES.length+gk.length+1))).filter(Boolean).map(m=>m[1]))].sort()){
      const base=`${GAMES}${gk}/builds/${build}/`, b=g.builds[build]={notes:{}, asides:{}, slots:{}};
      for(const p of mine){ if(!p.startsWith(base)) continue; const n=p.slice(base.length); if(NOTE.test(n)){ b.notes[n]=await s.get(p); used.add(p); } else if(ASIDE.test(n)){ b.asides[n]=await s.get(p); used.add(p); } }
      for(const slot of SLOTS){ const r=await readSlot(s, base, build, slot); if(!r) continue; used.add(base+slot+'.json'); const gens=[];
        for(const x of r.generations){ used.add(base+x.file); const sb=await s.get(base+x.file); gens.push(Object.assign({}, x, {bytes:sb, ok:!!sb&&(await sha256(sb))===x.sha256})); }
        b.slots[slot]={active:r.active, generations:gens}; } }
    for(const p of mine) if(!used.has(p)) (OWN_GAME.test(p)?g.uncommitted:g.unknown).push(p.slice(GAMES.length)); }
  return {root, games, skipped}; }

// ---- a library root already bound (Classic Cart Studio's data folder after its first adoption): one game's earlier per-build files, read
// when that game is opened. A game whose earlier files were never copied gets them now, in use as the root adoption would have made them;
// earlier files whose bytes are not among this game's kept saves (newer progress made by another player since) are added BESIDE the saves
// in use: a cartridge save as a new generation that is not active, a state as a generation of its slot that is not active (both shown in
// Saved Progress, where the person can choose them). Nothing kept is replaced and the earlier files are never changed.
// Everything is checked before anything is written: every earlier file's name, the native lock, every file read and within its size, every
// state's own header naming this build, every note's build, the game's own record, and room for the whole copy (history: with the
// reserve). Then the whole copy is planned exactly (every file and record with its checksum, and what each record replaces) in a journal,
// written payloads first, records next and a new active pointer last, each read back. An interrupted copy is finished, when the earlier
// files are still the ones it planned, or undone (only its own outputs, each checked against its plan) and planned again, only as its
// journal says; a copy already finished is never made twice.
const CATCHUP=/^\/data\/journal\/catchup-([0-9a-f-]{36})\.json$/;
const b64e=u8=>{ let s=''; for(let i=0;i<u8.length;i+=0x8000) s+=String.fromCharCode.apply(null, u8.subarray(i,i+0x8000)); return btoa(s); };
const b64d=s=>{ const b=atob(s), u=new Uint8Array(b.length); for(let i=0;i<b.length;i++) u[i]=b.charCodeAt(i); return u; };
function validCatchUp(j, jid, build, gk){
  const mine=p=>typeof p==='string'&&OWN_GAME.test(p)&&p.startsWith(`${GAMES}${gk}/`);
  return isObj(j)&&j.schema===SCHEMA.catchup&&j.id===jid&&j.build===build&&j.game_key===gk&&['started','done','rolled-back'].includes(j.state)
    &&Array.isArray(j.items)&&j.items.every(x=>isObj(x)&&typeof x.from==='string'&&x.from.startsWith(`/data/saves/${build}/`)&&SHA.test(x.sha256||'')&&Number.isInteger(x.length))
    &&Array.isArray(j.outputs)&&j.outputs.length>0&&new Set(j.outputs.map(o=>o.path)).size===j.outputs.length
    &&j.outputs.every(o=>isObj(o)&&mine(o.path)&&SHA.test(o.sha256||'')&&Number.isInteger(o.length)&&(o.before==null||(isObj(o.before)&&SHA.test(o.before.sha256||'')&&typeof o.before.b64==='string'))
      &&(o.record!==undefined?isObj(o.record):(typeof o.from==='string'&&j.items.some(x=>x.from===o.from&&x.sha256===o.sha256)))); }
const outBytes=(o, src)=>o.record!==undefined?enc(o.record):src.get(o.from);
async function catchUpJournals(s, names, build, gk){ const open=[];
  for(const p of names){ const m=CATCHUP.exec(p); if(!m) continue; const j=json((await s.get(p))||new Uint8Array());
    if(!isObj(j)||j.build!==build) continue;   // another build's copy: not this one's to judge
    if(!validCatchUp(j, m[1], build, gk)) fail(T('player.saves.catchup.journal_unreadable'), 'adopt');
    for(const o of j.outputs) if(o.record!==undefined&&(await sha256(enc(o.record)))!==o.sha256) fail(T('player.saves.catchup.journal_unreadable'), 'adopt');
    if(j.state==='started') open.push({j, p}); }
  if(open.length>1) fail(T('player.saves.catchup.two_open'), 'adopt');
  return open[0]||null; }
// the copy's own outputs undone, newest first: each must still be exactly what the plan wrote (a record goes back to what it replaced)
async function catchUpUndo(s, j, jp){ const have=new Set(await s.list());
  for(const o of j.outputs) if(have.has(o.path)){ const ok=await same(s, o.path, o.sha256)||(o.before&&await same(s, o.path, o.before.sha256));
    if(!ok) fail(T('player.saves.catchup.undo_changed'), 'adopt'); }
  for(const o of [...j.outputs].reverse()){ if(!have.has(o.path)){ if(o.before) await s.put(o.path, b64d(o.before.b64)); continue; }
    if(!(await same(s, o.path, o.sha256))) continue; if(o.before) await s.put(o.path, b64d(o.before.b64)); else await s.del(o.path); }
  await s.put(jp, enc(Object.assign({}, j, {state:'rolled-back', rolled_back:now()}))); }
// the planned outputs written in order (each already there as planned is kept; each still what it replaces is written), each read back
async function catchUpRun(s, j, jp, src){ const have=new Set(await s.list()); let wrote=0;
  try{
    for(const o of j.outputs){
      if(have.has(o.path)){ if(await same(s, o.path, o.sha256)) continue; if(!(o.before&&await same(s, o.path, o.before.sha256))) fail(T('player.saves.catchup.file_changed'), 'adopt'); }
      else if(o.before) fail(T('player.saves.catchup.record_gone'), 'adopt');
      const b=outBytes(o, src); if(!b||b.length!==o.length) fail(T('player.saves.catchup.source_changed'), 'adopt');
      await putChecked(s, o.path, b, o.sha256, T('player.saves.catchup.read_back')); wrote++; }
    await s.put(jp, enc(Object.assign({}, j, {state:'done', done:now()})));
  }catch(e){ const why=e&&e.ccsWhy;   // the reason, said without its closing "Nothing was changed." (something may have changed)
    const any=wrote>0||j.outputs.some(o=>have.has(o.path)&&!o.before);   // something of this copy is in the folder now (this run's or an earlier run's)
    const progress=any?'started':'not_yet';
    throw new SaveError(why?T('player.saves.catchup.stopped', {progress, reason:why.replace(/\s*Nothing was changed\.?$/, '')}):T('player.saves.catchup.stopped_unknown', {progress}), e&&e.code==='full'?'full':'adopt'); } }
async function catchUp(store, id){
  checkIdentity(id); const s=S(store), root=await checkRoot(s, id); if(root.kind!=='library') return {added:0};
  const build=id.build_content_sha256, V=`/data/saves/${build}/`, gk=gameKey(id), fam=familyKey(id), B=`${GAMES}${gk}/builds/${build}/`, dir=cartDir(gk, fam);
  const all=await s.list(), names=all.filter(p=>p.startsWith(V)).sort();
  // 1. the earlier files, by name first (nothing read), the native lock, then every one read and checked, before anything is written
  for(const p of names){ const n=p.slice(V.length); if(LOCK_FILE.test(p)){ await lockOk(s, p); continue; }
    if(!V1_FILE.test(n)) fail(T('player.saves.catchup.unknown_file', {name:p.slice(6)}), 'adopt'); }
  const open=await catchUpJournals(s, all, build, gk);
  if(!names.length&&!open) return {added:0};
  await checkGame(s, id, false);   // this game's own record, when there is one, must be this game's (nothing of another game is touched)
  const items=[], src=new Map();
  for(const p of names){ const n=p.slice(V.length); if(LOCK_FILE.test(p)) continue; const b=await s.get(p);
    if(!b) fail(T('player.saves.catchup.unreadable', {name:p.slice(6, 46)}), 'adopt');
    const kind=n==='cart.sav'?'cart':SLOT_FILE.test(n)?'state':NOTE.test(n)?'note':'aside', max=kind==='state'?LIMITS.state:kind==='note'?LIMITS.note:LIMITS.cart;
    if(b.length>max) fail(T('player.saves.catchup.too_large', {name:n}), 'adopt');
    if(kind==='state') stateCheck(b, build, {name:p.slice(6, 46)}); if(kind==='note') noteCheck(b, build);
    items.push({from:p, name:n, kind, bytes:b, sha256:await sha256(b), length:b.length}); src.set(p, b); }
  // 2. an unfinished copy: finished when the earlier files are still the ones it planned, otherwise undone and planned again
  if(open){ const {j, p:jp}=open, same_=j.items.length===items.length&&j.items.every((x, i)=>x.from===items[i].from&&x.sha256===items[i].sha256&&x.length===items[i].length);
    if(same_){ await catchUpRun(s, j, jp, src); return {added:j.items_added||0, resumed:true}; }
    await catchUpUndo(s, j, jp); }
  // 3. the plan: what is not kept yet, as exact files and records (and what each record replaces)
  const cur=await s.list(), have=new Set(cur), t=now(), out=[], journalId=uuid(); let added=0;
  const recOut=async(path, record, phase)=>{ const b=enc(record), before=have.has(path)?await s.get(path):null; out.push({path, record, sha256:await sha256(b), length:b.length, phase, before:before?{sha256:await sha256(before), b64:b64e(before)}:null}); };
  const payload=(path, it)=>out.push({path, from:it.from, sha256:it.sha256, length:it.length, phase:0, before:null});
  if(!have.has(`${GAMES}${gk}/identity.json`)) await recOut(`${GAMES}${gk}/identity.json`, Object.assign(identityOf(id), {created:t}, id.title?{title:String(id.title).slice(0,120)}:{}), -1);   // first: the game's folder never holds a file without its record
  for(const it of items){
    if(it.kind==='cart'){ const gens=await gensOf(s, cur, dir, fam); if(gens.some(r=>knownShas(r).has(it.sha256))) continue;
      let g; for(let n=1;;n++){ g='g'+pad(n); if(!have.has(dir+g+'.json')&&!cur.some(p=>p.startsWith(dir+g+'.'))&&!out.some(o=>o.path.startsWith(dir+g+'.'))) break; }
      const file=`${g}.v000001.sav`; payload(dir+file, it);
      await recOut(dir+g+'.json', {schema:SCHEMA.gen, generation:g, gen_id:await uuidFrom('ccs-v1-cart:'+build+':'+it.sha256), family:fam, game_key:gk, region:id.region||null, layout:id.cart_layout!=null?id.cart_layout:null,
        build:{content_sha256:build}, version:1, file, sha256:it.sha256, length:it.length, created:t, updated:t, source:{kind:'migration', from:it.from, at:t, journal:journalId}, previous:null, superseded:[], held:[]}, 1);
      if(!(await activeOf(s, dir))&&!out.some(o=>o.path===dir+'active.json')) await recOut(dir+'active.json', {schema:SCHEMA.active, generation:g, updated:t}, 2);
      added++; }
    else if(it.kind==='state'){ const slot=it.name.slice(0,-9), rec=await readSlot(s, B, build, slot); if(rec&&rec.generations.some(x=>x.sha256===it.sha256)) continue;
      const base=rec||{schema:SCHEMA.slot, build, slot, active:null, generations:[], created:t};
      let k=base.generations.reduce((a,x)=>Math.max(a, num(x.state)),0)+1; while(have.has(`${B}${slot}.s${pad(k)}.ccsstate`)) k++;
      const st='s'+pad(k), file=`${slot}.${st}.ccsstate`, info=stateCheck(it.bytes, build); payload(B+file, it);
      await recOut(B+slot+'.json', Object.assign({}, base, {generations:base.generations.concat([{state:st, file, sha256:it.sha256, length:it.length, header:info.header, check:info.check, written:t, source:{kind:'migration', from:it.from, at:t, journal:journalId}}]),
        active:base.active||st, updated:t}), 1);
      added++; }
    else { if(have.has(B+it.name)) continue; payload(B+it.name, it); added++; } }
  if(!out.length) return {added:0};
  const outputs=out.map((o, i)=>({o, i})).sort((a,b)=>a.o.phase-b.o.phase||a.i-b.i).map(({o})=>{ const x=Object.assign({}, o); delete x.phase; return x; });
  const j={schema:SCHEMA.catchup, id:journalId, kind:'catchup-v1', build, game_key:gk, started:t, state:'started', items_added:added,
    items:items.map(it=>({from:it.from, sha256:it.sha256, length:it.length})), outputs}, jp=JOURNAL+'catchup-'+journalId+'.json', jb=enc(j);
  // 4. room for all of it (history: with the reserve), before anything is written
  await admit(s, u=>({files:outputs.filter(o=>!u.size.has(o.path)).length+1, bytes:outputs.reduce((a, o)=>a+o.length-(u.size.get(o.path)||0), 0)+jsize(Object.assign({}, j, {state:'done', done:t}))}),
    {growth:true, why:T('player.saves.catchup.no_room')});
  await s.put(jp, jb);
  await catchUpRun(s, j, jp, src);
  return {added}; }

// ---- a game of Classic Cart Studio's own library (its data folder, games known by their content), opened for play by any of its players
// (the --play window, the Preview's HOME): the folder bound as its library once (its earlier saves adopted, checked and journaled, the
// originals kept), this game's earlier files caught up, then its session. {ask: true} when this version needs the person's choice about
// its existing progress first (the approved question); choice as session() ----
const LIBRARY={kind:'library', edition:'ccs'};
const byContent=sha=>({content_sha256:sha, build_content_sha256:sha, cart_layout:null});
async function openLibraryGame(store, id, {choice}={}){
  const b=await bindRoot(store, LIBRARY); if(!b.marker) await adoptLegacy(store, LIBRARY, id, byContent);
  await catchUp(store, id);
  const d=await cartDecision(store, id); if(d.kind==='unknown'&&choice!=='use'&&choice!=='fresh') return {ask:true, decision:d};
  return session(store, id, {choice}); }

// ---- Sync Saves in the same library: a console's cartridge save (read and verified by the caller) for one game, as the id the game is
// opened with. consoleAdd and consoleKeep open the game as a game open does first (the folder bound as the library, earlier saves adopted
// and caught up, the native lock judged), then write only that game's own records; cartState reads records only. Nothing they keep names
// a console, a computer or a path ----
const CHANGED=()=>T('player.saves.catchup.file_changed');
async function libraryGame(store, id){ checkIdentity(id); const b=await bindRoot(store, LIBRARY); if(!b.marker) await adoptLegacy(store, LIBRARY, id, byContent);
  await catchUp(store, id); const s=S(store); await checkRoot(s, id); await checkGame(s, id, true); return s; }
function consoleBytes(bytes){ const b=bytes==null?new Uint8Array():u8of(bytes);
  if(!b.length) fail(T('player.saves.choice.damaged'), 'bounds'); if(b.length>LIMITS.cart) fail(T('player.saves.session.cart_too_large'), 'bounds'); return b; }
// a generation just written, as its record says, its file read back
async function verifyGen(s, dir, g, fam, digest, length){ const r=await readGen(s, dir, g, fam);
  if(!r||r.sha256!==digest||r.length!==length||!(await same(s, dir+r.file, digest))) fail(T('player.saves.write.cart_read_back'), 'write'); return r; }
// a kept generation of this kind holding exactly these bytes for this build (by its record, then its file)
async function findKept(s, dir, fam, kind, digest, length, build, layout){
  for(const r of await gensOf(s, await s.list(), dir, fam)) if(isObj(r.source)&&r.source.kind===kind&&r.sha256===digest&&r.length===length&&r.build.content_sha256===build&&r.layout===layout
    &&await same(s, dir+r.file, digest)) return r;
  return null; }
// the save in use now, as its pointer and record name it and its file holds it: {generation, sha256, length}, or null when there is none.
// A record whose file is not those bytes refuses ('damaged')
async function inUse(s, dir, fam){ const a=await activeOf(s, dir); if(!a) return null; const r=await readGen(s, dir, a, fam); if(!r) fail(DAMAGED('cart_in_use'), 'record');
  if(!(await same(s, dir+r.file, r.sha256))) fail(T('player.saves.choice.damaged'), 'damaged'); return {generation:a, sha256:r.sha256, length:r.length}; }
// the save in use is exactly the one the caller showed: the same generation with the same bytes (a generation's bytes change in place when
// it is played: commitCart), or none on both
const shownIs=(cur, expect)=>expect===null?cur===null:!!cur&&cur.generation===expect.generation&&cur.sha256===expect.sha256&&cur.length===expect.length;
// the console's save becomes the save in use. expect: the save in use the caller showed and compared against ({generation, sha256,
// length}; null: none there); any other save in use now, or other bytes in that generation, refuses ('changed') and nothing changes. It is
// checked again, with the save's own bytes read, just before the save in use changes. The same bytes as the save in use change nothing
// ('same'); a console save already kept with these bytes is used again ('reused'); otherwise a new "console" generation ('added'). The
// save that was in use stays a kept generation (previous). The synced start is armed with this build's slots as they are now. No room:
// 'full' (history: with the reserve), nothing changed.
async function consoleAdd(store, id, bytes, {expect}={}){
  const b=consoleBytes(bytes);
  if(expect!==null&&!(isObj(expect)&&GEN.test(expect.generation||'')&&SHA.test(expect.sha256||'')&&Number.isInteger(expect.length))) fail(CHANGED(), 'changed');
  const s=await libraryGame(store, id), gk=gameKey(id), fam=familyKey(id), dir=cartDir(gk, fam), build=id.build_content_sha256, layout=id.cart_layout!=null?id.cart_layout:null;
  const digest=await sha256(b), now0=await inUse(s, dir, fam); if(!shownIs(now0, expect)) fail(CHANGED(), 'changed');
  const act=now0?now0.generation:null;
  if(now0&&now0.sha256===digest&&now0.length===b.length) return {status:'same', generation:act, sha256:digest, length:b.length, previous:null};
  const B=`${GAMES}${gk}/builds/${build}/`, slots={}; for(const slot of NUM_SLOTS){ const r=await readSlot(s, B, build, slot); if(r&&r.active) slots[slot]=r.active; }
  const t=now(), mp=markPath(gk, fam), ap=dir+'active.json', markOf=g=>enc({schema:SCHEMA.start, generation:g, sha256:digest, length:b.length, build, slots, armed:t});
  const both=u=>({files:(u.size.has(mp)?0:1)+(u.size.has(ap)?0:1), bytes:markOf('g000000').length-(u.size.get(mp)||0)+ptrOf('g000000').length-(u.size.get(ap)||0)});
  const kept=await findKept(s, dir, fam, 'console', digest, b.length, build, layout); let g=kept&&kept.generation;
  if(!g){ const src={kind:'console'}, rs=genRecSize(gk, fam, id, b.length, layout, build, src);
    await admit(s, u=>{ const x=both(u); return {files:2+x.files, bytes:b.length+rs+x.bytes}; }, {growth:true});
    g=(await addGeneration(s, gk, fam, b, {id, layout, build, source:src, activate:false, admitted:true})).generation; await verifyGen(s, dir, g, fam, digest, b.length); }
  else await admit(s, both);
  if(!shownIs(await inUse(s, dir, fam), expect)) fail(CHANGED(), 'changed');   // read again, with its bytes, just before the save in use changes
  await s.put(mp, markOf(g)); await s.put(ap, ptrOf(g));   // the mark first: it is pending only once the pointer names its generation
  if((await activeOf(s, dir))!==g) fail(T('player.saves.write.read_back'), 'write');
  return {status:kept?'reused':'added', generation:g, sha256:digest, length:b.length, previous:act}; }
// the console's save kept here before a send replaces it on the console: a "console-kept" generation, never made the save in use (or the
// one already kept with these bytes). No room: 'full' (history: with the reserve), nothing changed
async function consoleKeep(store, id, bytes){
  const b=consoleBytes(bytes), s=await libraryGame(store, id), gk=gameKey(id), fam=familyKey(id), dir=cartDir(gk, fam), build=id.build_content_sha256, layout=id.cart_layout!=null?id.cart_layout:null;
  const digest=await sha256(b), kept=await findKept(s, dir, fam, 'console-kept', digest, b.length, build, layout);
  if(kept) return {generation:kept.generation, sha256:digest, length:b.length, status:'reused'};
  const g=(await addGeneration(s, gk, fam, b, {id, layout, build, source:{kind:'console-kept'}, activate:false})).generation; await verifyGen(s, dir, g, fam, digest, b.length);
  return {generation:g, sha256:digest, length:b.length, status:'added'}; }
// the game's cartridge saves as their records say (no save is read): the one in use, every kept generation, and the synced start while it
// is pending. Nothing is written: a game with no saves here has none, and so has a folder never opened on this computer (no root record,
// no earlier saves waiting to be adopted, no adoption under way); a folder not opened yet that holds earlier saves refuses ('unbound')
async function cartState(store, id){
  checkIdentity(id); const s=S(store);
  if(!(await readRec(s, ROOT, SCHEMA.root, 'root'))&&!(await s.list()).some(n=>isLegacy(n)||n.startsWith(JOURNAL))) return {active:null, generations:[], mark:null};
  await checkRoot(s, id);
  const gk=gameKey(id), fam=familyKey(id), dir=cartDir(gk, fam), lock=`/data/saves/${id.build_content_sha256}/session.lock`, names=await s.list();
  if(names.includes(lock)) await lockOk(s, lock);
  if(!(await checkGame(s, id, false))) return {active:null, generations:[], mark:null};
  const row=r=>({generation:r.generation, sha256:r.sha256, length:r.length, kind:isObj(r.source)&&typeof r.source.kind==='string'?r.source.kind:null});
  const gens=await gensOf(s, names, dir, fam), a=await activeOf(s, dir), cur=a?gens.find(r=>r.generation===a):null; if(a&&!cur) fail(DAMAGED('cart_in_use'), 'record');
  const {mark}=await markNow(s, gk, fam);
  return {active:cur?row(cur):null, generations:gens.map(row), mark:mark?{generation:mark.generation, sha256:mark.sha256}:null}; }

// ---- choices made in Saved Progress: which kept save is in use. Nothing is deleted, overwritten or converted by them; every entry point
// checks the root and the game's record first, and the chosen copy must still match its record ----
async function openGame(store, id){ checkIdentity(id); const s=S(store); await checkRoot(s, id); if(!(await checkGame(s, id, false))) fail(T('player.saves.choice.no_progress'), 'missing'); return s; }
// another generation of this build's own save family becomes the active cartridge save. The game player reads the cartridge save when a
// game starts, so the page calls this between sessions (Saved Progress closes the game first; its current save is written as at any exit)
async function useCart(store, id, generation){
  const s=await openGame(store, id), fam=familyKey(id), dir=cartDir(gameKey(id), fam), rec=GEN.test(generation||'')?await readGen(s, dir, generation, fam):null;
  if(!rec) fail(T('player.saves.choice.missing'), 'missing');
  const b=await s.get(dir+rec.file); if(!b||b.length!==rec.length||(await sha256(b))!==rec.sha256) fail(T('player.saves.choice.damaged'), 'damaged');
  const ap=dir+'active.json', ptr=enc({schema:SCHEMA.active, generation, updated:now(), chosen:'saved-progress'});
  await admit(s, u=>({files:u.size.has(ap)?0:1, bytes:ptr.length-(u.size.get(ap)||0)})); await s.put(ap, ptr); await markSettle(s, gameKey(id), fam); return {generation}; }
// progress kept beside a generation (an import's other bytes for it) is chosen: it becomes a NEW generation of its own, active; the
// generation it was kept beside and the kept copy itself stay as they are. History: admitted with the reserve
async function useHeld(store, id, generation, held){
  const s=await openGame(store, id), gk=gameKey(id), fam=familyKey(id), dir=cartDir(gk, fam), rec=GEN.test(generation||'')?await readGen(s, dir, generation, fam):null;
  const h=rec&&rec.held.find(x=>x.held===held); if(!h) fail(T('player.saves.choice.missing'), 'missing');
  const b=await s.get(dir+h.file); if(!b||b.length!==h.length||(await sha256(b))!==h.sha256) fail(T('player.saves.choice.damaged'), 'damaged');
  const meta=await addGeneration(s, gk, fam, b, {id, layout:rec.layout, build:rec.build.content_sha256, source:{kind:'chosen', from:{generation, held}}, activate:true});
  await markSettle(s, gk, fam); return {generation:meta.generation}; }
// an earlier state generation of a slot of THIS build is put back in the slot (its record names it active); the state the slot held
// stays in its history. A state of another build is never offered here (it stays with the build it belongs to)
async function useState(store, id, slot, state){
  const s=await openGame(store, id), build=id.build_content_sha256, base=`${GAMES}${gameKey(id)}/builds/${build}/`;
  if(!SLOTS.includes(slot)||!STATE.test(state||'')) fail(T('player.saves.choice.not_ours'), 'name');
  const rec=await readSlot(s, base, build, slot), e=rec&&rec.generations.find(x=>x.state===state); if(!e) fail(T('player.saves.choice.missing'), 'missing');
  const b=await s.get(base+e.file); if(!b||b.length!==e.length||(await sha256(b))!==e.sha256) fail(T('player.saves.choice.damaged'), 'damaged');
  stateCheck(b, build); if(rec.active===state) return {slot, state};
  const rp=base+slot+'.json', next=enc(Object.assign({}, rec, {active:state, updated:now()}));
  await admit(s, u=>({files:0, bytes:next.length-(u.size.get(rp)||0)})); await s.put(rp, next); return {slot, state}; }
// ---- removal, chosen and confirmed by the person in Saved Progress (never automatic: nothing else removes kept history). Exactly the
// chosen save goes, with the files only it owns: a cartridge-save generation (its record, every version and copy kept beside it), one copy
// kept beside a generation, or one state of a slot. The save IN USE is never removed from under the game: the cartridge save in use is
// refused (another save is chosen with Play From This Save first); a slot's state in use is removed only when the person chose to empty
// that slot (emptySlot), and the slot is then empty (its record names no state). The record changes first (from then on the save is no
// longer kept), then its files go; an interruption leaves only files no record names, which are never read and which the next removal of
// this game clears (sweep) with everything earlier still readable and exportable. A removal needs no room: it only frees it. ----
const REMOVE_IN_USE=()=>T('player.saves.remove.in_use');
// files of this game that no record names (an interrupted removal's or write's leftovers of a save no longer kept): removed by name only
// every save family and build of this game (a removal anywhere in it clears what a stopped removal left anywhere in it: an earlier
// version's family may have nothing else left to remove later)
async function sweepGame(s, gk){
  const names=await s.list(), base=`${GAMES}${gk}/`, fams=new Set(), builds=new Set();
  for(const p of names){ if(!p.startsWith(base)) continue; const r=p.slice(base.length).split('/');
    if(r[0]==='cart'&&r.length===3&&FAM.test(r[1])) fams.add(r[1]); else if(r[0]==='builds'&&r.length===3&&SHA.test(r[1])) builds.add(r[1]); }
  let n=0; for(const f of fams) n+=await sweep(s, gk, f, null); for(const b of builds) n+=await sweep(s, gk, null, b); return n; }
async function sweep(s, gk, fam, build){
  const names=await s.list(), dir=fam?cartDir(gk, fam):'\u0000', gone=[];
  const recs=new Set(names.filter(p=>p.startsWith(dir)&&/^g[0-9]{6}\.json$/.test(p.slice(dir.length))).map(p=>p.slice(dir.length, dir.length+7))), heldOf=new Map();
  // a generation's versions are its own writes' business (commitCart); a copy kept beside a generation goes when its record no longer lists it
  const listedHeld=async g=>{ if(!heldOf.has(g)){ let r=null; try{ r=await readGen(s, dir, g, fam); }catch(e){ if(!(e instanceof SaveError)) throw e; } heldOf.set(g, r?new Set(r.held.map(h=>h.file)):null); } return heldOf.get(g); };
  for(const p of names){ if(!p.startsWith(dir)) continue; const n=p.slice(dir.length), m=/^(g[0-9]{6})\.([vh])[0-9]{6}\.sav$/.exec(n); if(!m) continue;
    if(!recs.has(m[1])) gone.push(p); else if(m[2]==='h'){ const l=await listedHeld(m[1]); if(l&&!l.has(n)) gone.push(p); } }
  if(build){ const base=`${GAMES}${gk}/builds/${build}/`;
    for(const slot of SLOTS){ const rec=await readSlot(s, base, build, slot), listed=new Set(rec?rec.generations.map(x=>x.file):[]), re=new RegExp('^'+slot+'\\.s[0-9]{6}\\.ccsstate$');
      for(const p of names) if(p.startsWith(base)&&re.test(p.slice(base.length))&&!listed.has(p.slice(base.length))) gone.push(p); } }
  for(const p of gone) await s.del(p);
  return gone.length; }
// The target of a removal is named explicitly: a save family of this game (family: another version's cartridge saves, which also take
// room) or a build of this game (build: another version's save states). A target is only ever one of THIS game's own (its records name
// the family or build they are kept under, checked when read: a state or generation ID alone says nothing, as the same IDs exist in every
// family and build). Nothing of another version is loaded, converted or made playable by being listed or removed.
function familyTarget(id, family){ const fam=family==null?familyKey(id):family; if(typeof fam!=='string'||!FAM.test(fam)) fail(T('player.saves.choice.not_ours'), 'name'); return fam; }
function buildTarget(id, build){ const b=build==null?id.build_content_sha256:build; if(typeof b!=='string'||!SHA.test(b)) fail(T('player.saves.choice.not_ours'), 'name'); return b; }
// the cartridge save in use (the running version's) is never removed; another version's save in use goes only when the person chose that
// (otherVersionInUse), and that version then has no cartridge save in use (it starts without one, as a new game)
async function removeCart(store, id, generation, {family=null, otherVersionInUse=false}={}){
  const fam=familyTarget(id, family), s=await openGame(store, id), gk=gameKey(id), dir=cartDir(gk, fam), rec=GEN.test(generation||'')?await readGen(s, dir, generation, fam):null;
  if(!rec) fail(T('player.saves.choice.missing'), 'missing');
  const inUse=(await activeOf(s, dir))===generation;
  if(inUse&&(fam===familyKey(id)||!otherVersionInUse)) fail(fam===familyKey(id)?REMOVE_IN_USE():T('player.saves.remove.other_version_in_use'), 'in-use');
  await sweepGame(s, gk);
  const own=(await s.list()).filter(p=>p.startsWith(dir+generation+'.')&&p!==dir+generation+'.json');
  if(inUse) await s.del(dir+'active.json');   // that version no longer uses it (from here on it is not in use, still kept)
  await s.del(dir+generation+'.json');   // from now on this save is no longer kept
  for(const p of own) await s.del(p);
  await markSettle(s, gk, fam);   // a synced start naming it goes too
  return {removed:'cart', family:fam, generation, files:own.length+1+(inUse?1:0)}; }
async function removeHeld(store, id, generation, held, {family=null}={}){
  const fam=familyTarget(id, family), s=await openGame(store, id), gk=gameKey(id), dir=cartDir(gk, fam), rec=GEN.test(generation||'')?await readGen(s, dir, generation, fam):null;
  const h=rec&&rec.held.find(x=>x.held===held); if(!h) fail(T('player.saves.choice.missing'), 'missing');
  await sweepGame(s, gk);
  const rp=dir+generation+'.json', next=enc(Object.assign({}, rec, {held:rec.held.filter(x=>x.held!==held), updated:now()}));
  await admit(s, u=>({files:0, bytes:next.length-(u.size.get(rp)||0)})); await s.put(rp, next);
  try{ await s.del(dir+h.file); }catch(e){}   // a file no record names any more: the next removal clears it if this one did not
  return {removed:'held', family:fam, generation, held}; }
// a state of a slot, of the running build or (build) of another build of this game: the slot's state in use goes only with that slot
// emptied (emptySlot); a state of another build is never read or checked against the running build, only removed by its own record
async function removeState(store, id, slot, state, {emptySlot=false, build=null}={}){
  const b=buildTarget(id, build), s=await openGame(store, id), gk=gameKey(id), base=`${GAMES}${gk}/builds/${b}/`;
  if(!SLOTS.includes(slot)||!STATE.test(state||'')) fail(T('player.saves.choice.not_ours'), 'name');
  const rec=await readSlot(s, base, b, slot), e=rec&&rec.generations.find(x=>x.state===state); if(!e) fail(T('player.saves.choice.missing'), 'missing');
  if(rec.active===state&&!emptySlot) fail(T('player.saves.remove.slot_in_use'), 'in-use');
  await sweepGame(s, gk);
  const rp=base+slot+'.json', next=enc(Object.assign({}, rec, {generations:rec.generations.filter(x=>x.state!==state), active:rec.active===state?null:rec.active, updated:now()}));
  await admit(s, u=>({files:0, bytes:next.length-(u.size.get(rp)||0)})); await s.put(rp, next);
  try{ await s.del(base+e.file); }catch(e2){}
  return {removed:'state', build:b, slot, state, emptied:rec.active===state, current:b===id.build_content_sha256}; }

// what a host's Saved Progress screen calls to remove a save (both Windows hosts use this one): the screen passes the family or build of
// the entry the person chose, exactly as describe() listed it, and the model checks it against that entry's own record. before(): the
// host's own check (a save still being stored refuses); emptied(slot): the running build's slot was emptied, so its game player reads it again
function screenRemovals(store, id, {before=null, emptied=null}={}){
  const pre=async()=>{ if(before) await before(); };
  return {
    removeCart: async (family, generation, o)=>{ await pre(); return removeCart(store, id, generation, {family, otherVersionInUse:!!(o&&o.otherVersionInUse)}); },
    removeHeld: async (family, generation, held)=>{ await pre(); return removeHeld(store, id, generation, held, {family}); },
    removeState: async (build, slot, state, o)=>{ await pre(); const r=await removeState(store, id, slot, state, {build, emptySlot:!!(o&&o.emptySlot)}); if(r.emptied&&r.current&&emptied) await emptied(slot); return r; },
  }; }

// the person's preferences that belong to this root (shared by everyone using it), by name; only after the root's own record is checked
const PREF_NAMES=new Set(['button-pictures', 'interface-language']);
// a preference with a fixed set of values: interface-language is Automatic ("automatic", an explicit choice) or one of the eight languages;
// no file means no choice (shown as Automatic); a stored value outside the set is read as no choice and is never moved or deleted
const PREF_VALUES={'interface-language':new Set(['automatic', 'en', 'es', 'fr', 'de', 'it', 'pt-BR', 'ru', 'ja'])};
const prefValueOk=(name, v)=>typeof v==='string'&&(!PREF_VALUES[name]||PREF_VALUES[name].has(v));
async function prefGet(store, name){ if(!PREF_NAMES.has(name)) fail(T('player.saves.pref.unknown'), 'name'); const s=S(store); await checkRoot(s, null);
  const r=await readRec(s, PREFS+name+'.json', 'ccs-pref/1', 'preference'); return r&&prefValueOk(name, r.value)?r.value:undefined; }
async function prefSet(store, name, value){ if(!PREF_NAMES.has(name)) fail(T('player.saves.pref.unknown'), 'name');
  if(PREF_VALUES[name]&&!prefValueOk(name, value)) fail(T('player.saves.pref.unknown'), 'value'); const s=S(store); await checkRoot(s, null);
  const p=PREFS+name+'.json', b=enc({schema:'ccs-pref/1', name, value, updated:now()});
  await admit(s, u=>({files:u.size.has(p)?0:1, bytes:b.length-(u.size.get(p)||0)})); await s.put(p, b); return value; }
// how full the store is (Saved Progress shows it; nothing is ever removed to make room)
async function usage(store){ const s=S(store), u=await s.usage(); return {files:u.files, bytes:u.bytes, limits:await s.limits(), reserve:reserveOf(await s.limits())}; }

// ---- ZIP (stored members written; stored or deflated members read) ----
const CRC_T=(()=>{ const t=new Uint32Array(256); for(let n=0;n<256;n++){ let c=n; for(let k=0;k<8;k++) c=c&1?0xEDB88320^(c>>>1):c>>>1; t[n]=c>>>0; } return t; })();
const crc32=u8=>{ let c=0xFFFFFFFF; for(let i=0;i<u8.length;i++) c=CRC_T[(c^u8[i])&0xFF]^(c>>>8); return (c^0xFFFFFFFF)>>>0; };
function zipWrite(entries){
  const parts=[], cd=[]; let off=0;
  for(const e of entries){ const name=enc(e.name), data=e.bytes, crc=crc32(data), h=new Uint8Array(30+name.length), v=new DataView(h.buffer);
    v.setUint32(0,0x04034b50,true); v.setUint16(4,20,true); v.setUint16(6,0x0800,true); v.setUint16(8,0,true); v.setUint32(14,crc,true); v.setUint32(18,data.length,true); v.setUint32(22,data.length,true); v.setUint16(26,name.length,true); h.set(name,30);
    const c=new Uint8Array(46+name.length), w=new DataView(c.buffer); w.setUint32(0,0x02014b50,true); w.setUint16(4,20,true); w.setUint16(6,20,true); w.setUint16(8,0x0800,true); w.setUint32(16,crc,true); w.setUint32(20,data.length,true); w.setUint32(24,data.length,true); w.setUint16(28,name.length,true); w.setUint32(42,off,true); c.set(name,46);
    parts.push(h, data); cd.push(c); off+=h.length+data.length; }
  const cdLen=cd.reduce((a,c)=>a+c.length,0), end=new Uint8Array(22), ev=new DataView(end.buffer);
  ev.setUint32(0,0x06054b50,true); ev.setUint16(8,entries.length,true); ev.setUint16(10,entries.length,true); ev.setUint32(12,cdLen,true); ev.setUint32(16,off,true);
  const all=[...parts, ...cd, end], out=new Uint8Array(all.reduce((a,p)=>a+p.length,0)); let p=0; for(const x of all){ out.set(x,p); p+=x.length; } return out; }
async function inflateRaw(u8){ const ds=new DecompressionStream('deflate-raw'); const r=new Response(new Blob([u8]).stream().pipeThrough(ds)); return new Uint8Array(await r.arrayBuffer()); }
async function zipRead(u8){
  u8=u8of(u8); const bad=()=>fail(T('player.saves.zip.not_zip'), 'zip');
  if(u8.length<22||u8.length>LIMITS.bundle_bytes) bad(); let e=-1; for(let i=u8.length-22;i>=Math.max(0,u8.length-65557);i--){ if(u8[i]===0x50&&u8[i+1]===0x4b&&u8[i+2]===5&&u8[i+3]===6){ e=i; break; } } if(e<0) bad();
  const v=new DataView(u8.buffer,u8.byteOffset,u8.length), n=v.getUint16(e+10,true), cdLen=v.getUint32(e+12,true), cdOff=v.getUint32(e+16,true);
  if(n>LIMITS.bundle_files||cdOff+cdLen>e) bad(); const out=new Map(); let p=cdOff, total=0;
  for(let k=0;k<n;k++){ if(v.getUint32(p,true)!==0x02014b50) bad(); const flags=v.getUint16(p+8,true), method=v.getUint16(p+10,true), crc=v.getUint32(p+16,true), csize=v.getUint32(p+20,true), usize=v.getUint32(p+24,true), nl=v.getUint16(p+28,true), xl=v.getUint16(p+30,true), cl=v.getUint16(p+32,true), lho=v.getUint32(p+42,true), ext=v.getUint32(p+38,true);
    const name=new TextDecoder('utf-8',{fatal:false}).decode(u8.subarray(p+46,p+46+nl)); p+=46+nl+xl+cl;
    if(flags&1) fail(T('player.saves.zip.encrypted'), 'zip'); if(method!==0&&method!==8) fail(T('player.saves.zip.packing'), 'zip');
    if(((ext>>>16)&0xF000)===0xA000) fail(T('player.saves.zip.link'), 'zip');
    if(!name||name.endsWith('/')||name.includes('\\')||name.startsWith('/')||/^[A-Za-z]:/.test(name)||name.split('/').some(x=>x===''||x==='.'||x==='..')) fail(T('player.saves.zip.bad_name', {name:name.slice(0,60)}), 'zip');
    if(out.has(name)) fail(T('player.saves.zip.twice'), 'zip'); if((total+=usize)>LIMITS.bundle_bytes||usize>LIMITS.state) fail(T('player.saves.zip.too_large'), 'zip');
    if(lho+30>u8.length||v.getUint32(lho,true)!==0x04034b50) bad(); const data0=lho+30+v.getUint16(lho+26,true)+v.getUint16(lho+28,true); if(data0+csize>u8.length) bad();
    const raw=u8.subarray(data0,data0+csize), data=method===0?raw.slice():await inflateRaw(raw);
    if(data.length!==usize||crc32(data)!==crc) fail(T('player.saves.zip.member_damaged', {name:name.slice(0,60)}), 'zip'); out.set(name, data); }
  return out; }

// ---- export: everything a root holds for its games (every generation's committed version and the progress kept beside it, every save
// slot's state generations and which is active, notes), identities, generation IDs, versions and checksums kept. Sources go as
// portableSource gives them (a synced save's as its kind only), and the synced start (this computer's own note) never goes ----
async function exportBundle(store, {app='Classic Cart Studio', edition}={}){
  const d=await describe(store), entries=[], games=[];
  const add=(name, bytes)=>{ entries.push({name, bytes}); return name; };
  const broken=()=>fail(T('player.saves.export.mismatch'), 'export');
  for(const g of Object.values(d.games)){ const fams=[], builds=[];
    for(const f of Object.values(g.families)){ if(f.active_missing) broken(); const gens=[], base=`games/${g.game_key}/cart/${f.family}/`;
      for(const [gid, x] of Object.entries(f.generations)){ if(!x.ok||x.held.some(h=>!h.ok)) broken(); const m=x.meta;
        gens.push({generation:gid, gen_id:m.gen_id, version:m.version, file:add(base+m.file, x.bytes), sha256:m.sha256, length:m.length, layout:m.layout, build:m.build, created:m.created, updated:m.updated, source:portableSource(m.source),
          held:x.held.map(h=>({held:h.held, file:add(base+h.file, h.bytes), sha256:h.sha256, length:h.length, from:h.from||null, why:h.why||null, received:h.received||null}))}); }
      fams.push({family:f.family, active:f.active, generations:gens}); }
    for(const [sha, b] of Object.entries(g.builds)){ const base=`games/${g.game_key}/builds/${sha}/`, slots=[];
      const files=async o=>{ const out=[]; for(const [n, v] of Object.entries(o)) if(v) out.push({name:n, file:add(base+n, v), sha256:await sha256(v), length:v.length}); return out; };
      const notes=await files(b.notes), asides=await files(b.asides);
      for(const [slot, sl] of Object.entries(b.slots)){ if(sl.generations.some(x=>!x.ok)) broken();
        slots.push({slot, active:sl.active, generations:sl.generations.map(x=>({state:x.state, file:add(base+x.file, x.bytes), sha256:x.sha256, length:x.length, header:x.header||null, check:x.check||null, written:x.written||null, source:portableSource(x.source)||null}))}); }
      builds.push({content_sha256:sha, notes, asides, slots}); }
    games.push({identity:g.identity, families:fams, builds}); }
  const manifest={schema:BUNDLE, app, made:now(), from:{edition:edition||(d.root&&d.root.edition)||null}, note:'Saved games only. No game files are included: each game\'s saves load only with that exact game, added separately. A save can hold bytes from the game\'s own memory.', games};
  entries.unshift({name:MANIFEST, bytes:enc(manifest)}); return {bytes:zipWrite(entries), manifest}; }

// ---- import: version 2 bundles and version 1 Game Saves files, into a bound root; nothing active is replaced ----
// accept(gameIdentity) gives this root's identity for a listed game (a fixed game: its own identity only) or null (listed as refused).
// Everything is checked before anything is written (names, sizes, SHA-256, the games and regions, every family and its pointer, every
// state's own build). Then, per family, a generation already here (same generation ID) with the same bytes is a duplicate; with other bytes
// they are kept beside it; a generation not here is added with its ID, version and history. Each family and slot keeps its own active
// choice; one with none takes the file's. A slot's state generations are added unless the same bytes are already there. The receipt is
// written first as intent and completed last; a retry after an interruption finds what was already done and completes the rest.
async function importBundle(store, zipBytes, {accept, ownStates}){
  const s=S(store); await checkRoot(s, null);
  const files=await zipRead(zipBytes), m=files.get(MANIFEST)?json(files.get(MANIFEST)):null, bundle_sha256=await sha256(u8of(zipBytes));
  if(!isObj(m)) fail(T('player.saves.import.no_manifest'), 'manifest');
  const plan=m.schema===BUNDLE_V1?await planV1(files, m, accept):m.schema===BUNDLE?await planV2(files, m, accept):fail(T('player.saves.import.newer'), 'manifest');
  if(!ownStates) leaveOwnOnly(plan);   // Super NES save states stay out (their cartridge saves come in); a transfer between own roots keeps them
  return applyImport(s, plan, m.schema===BUNDLE_V1?'import-v1':'import-v2', bundle_sha256); }
// takes the save states of OWN_STATES_ONLY cores out of an import's plan (checked whole first: the file is still verified completely) and
// counts them: the receipt says how many were left out (states_not_imported)
function leaveOwnOnly(plan){ let n=0;
  for(const g of plan.games) for(const b of g.builds) for(const sl of b.slots){ const keep=sl.gens.filter(x=>!ownOnly(x.bytes)); n+=sl.gens.length-keep.length;
    if(keep.length!==sl.gens.length){ sl.gens=keep; if(sl.active&&!keep.some(x=>x.sha256===sl.active)) sl.active=null; } }
  plan.states_not_imported=n; return plan; }
const badFile=why=>fail(why||T('player.saves.import.mismatch'), 'verify');
async function member(files, named, name, max){ if(typeof name!=='string'||!files.has(name)||named.has(name)) badFile(); named.add(name); const b=files.get(name); if(b.length>max) badFile(); return b; }
async function checked(files, named, x, max){ const b=await member(files, named, x.file, max); if(!SHA.test(x.sha256||'')||b.length!==x.length||(await sha256(b))!==x.sha256) badFile(); return b; }
function acceptGame(accept, idn){ const id=accept(idn); if(!id) return null; checkIdentity(id);
  if(id.game_id?(idn.game_id!==id.game_id||idn.region!==id.region):(idn.content_sha256!==id.content_sha256)) badFile(T('player.saves.import.other_identity'));
  return id; }
async function planV2(files, m, accept){
  const named=new Set([MANIFEST]), plan={games:[], refused:[]};
  for(const g of arr(m.games)){ const idn=isObj(g)&&isObj(g.identity)?g.identity:badFile(), gk=idn.game_key; if(typeof gk!=='string'||!GAME_KEY.test(gk)) badFile();
    const id=acceptGame(accept, idn);
    if(!id){ plan.refused.push({game:gk, why:'another game or another region'});   // listed, not imported: its members are named, never read further
      for(const f of arr(g.families)) for(const x of arr(isObj(f)?f.generations:null)){ named.add(x&&x.file); for(const h of arr(x&&x.held)) named.add(h&&h.file); }
      for(const bd of arr(g.builds)) if(isObj(bd)){ for(const x of arr(bd.notes).concat(arr(bd.asides))) named.add(x&&x.file); for(const sl of arr(bd.slots)) for(const x of arr(isObj(sl)?sl.generations:null)) named.add(x&&x.file); }
      continue; }
    if(gameKey(id)!==gk) badFile(T('player.saves.import.other_identity'));
    const game={id, gk, families:[], builds:[]}, famsSeen=new Set();
    for(const f of arr(g.families)){ if(!isObj(f)||!FAM.test(f.family||'')||famsSeen.has(f.family)) badFile(); famsSeen.add(f.family);
      const fam={family:f.family, active:null, gens:[]}, byName=new Map(), ids=new Set();
      for(const x of arr(f.generations)){
        if(!isObj(x)||!GEN.test(x.generation||'')||byName.has(x.generation)||!UUID.test(x.gen_id||'')||ids.has(x.gen_id)||!Number.isInteger(x.version)||x.version<1||!isObj(x.build)||!SHA.test(x.build.content_sha256||'')
          ||(x.layout!==null&&!Number.isInteger(x.layout))) badFile();
        const bytes=await checked(files, named, x, LIMITS.cart), held=[];
        for(const h of arr(x.held)){ if(!isObj(h)) badFile(); held.push({sha256:h.sha256, bytes:await checked(files, named, h, LIMITS.cart), from:isObj(h.from)?h.from:null}); }
        byName.set(x.generation, x.gen_id); ids.add(x.gen_id);
        fam.gens.push({generation:x.generation, gen_id:x.gen_id, version:x.version, sha256:x.sha256, bytes, layout:x.layout, build:x.build.content_sha256, source:isObj(x.source)?portableSource(x.source):null, held}); }
      if(f.active!=null){ if(!byName.has(f.active)) badFile(T('player.saves.import.no_cart')); fam.active=byName.get(f.active); }
      game.families.push(fam); }
    const buildsSeen=new Set();
    for(const bd of arr(g.builds)){ if(!isObj(bd)||!SHA.test(bd.content_sha256||'')||buildsSeen.has(bd.content_sha256)) badFile(T('player.saves.import.build_no_identity')); buildsSeen.add(bd.content_sha256);
      const sha=bd.content_sha256, b={sha, notes:[], asides:[], slots:[]};
      for(const [list, re, out] of [[bd.notes, NOTE, b.notes], [bd.asides, ASIDE, b.asides]]) for(const x of arr(list)){ if(!isObj(x)||!re.test(x.name||'')||out.some(y=>y.name===x.name)) badFile();
        const bytes=await checked(files, named, x, re===NOTE?LIMITS.note:LIMITS.cart); if(re===NOTE) noteCheck(bytes, sha); out.push({name:x.name, bytes, sha256:x.sha256}); }
      for(const sl of arr(bd.slots)){ if(!isObj(sl)||!SLOTS.includes(sl.slot)||b.slots.some(y=>y.slot===sl.slot)) badFile();
        const slot={slot:sl.slot, active:null, gens:[]}, byState=new Map();
        for(const x of arr(sl.generations)){ if(!isObj(x)||!STATE.test(x.state||'')||byState.has(x.state)) badFile();
          const bytes=await checked(files, named, x, LIMITS.state); stateCheck(bytes, sha, 'file'); byState.set(x.state, x.sha256);
          slot.gens.push({state:x.state, sha256:x.sha256, bytes, source:isObj(x.source)?x.source:null}); }
        if(sl.active!=null){ if(!byState.has(sl.active)) badFile(T('player.saves.import.no_state')); slot.active=byState.get(sl.active); }
        b.slots.push(slot); }
      game.builds.push(b); }
    plan.games.push(game); }
  for(const n of files.keys()) if(!named.has(n)) badFile(T('player.saves.import.unlisted_member', {name:n.slice(0,60)}));
  return plan; }
async function planV1(files, m, accept){
  const plan={games:[], refused:[]}, listed=new Set([MANIFEST]);
  for(const g of arr(m.games)){ const sha=isObj(g)&&g.content_sha256; if(!SHA.test(sha||'')) badFile(T('player.saves.import_v1.no_identity'));
    const id=accept({content_sha256:sha, title:g.title}), got=[];
    for(const x of arr(g.files)){ const name=`saves/${sha}/${x&&x.name}`, b=files.get(name); listed.add(name);
      if(!isObj(x)||!b||!/^(cart\.sav|slot[1-4]\.ccsstate|slot-names\.json|last-used\.json|game\.json)$/.test(x.name||'')||b.length!==x.bytes||(x.sha256&&(await sha256(b))!==x.sha256)) badFile(T('player.saves.import_v1.mismatch'));
      if(/\.ccsstate$/.test(x.name)) stateCheck(b, sha, 'file'); got.push({name:x.name, bytes:b}); }
    if(!id){ plan.refused.push({game:sha, why:'another game'}); continue; }
    checkIdentity(id); const game={id, gk:gameKey(id), families:[], builds:[]}, b={sha, notes:[], asides:[], slots:[]};
    for(const x of got){ const digest=await sha256(x.bytes);
      if(x.name==='cart.sav'){ const gen_id=await uuidFrom('ccs-v1-cart:'+sha+':'+digest);
        game.families.push({family:familyKey(id), active:gen_id, gens:[{generation:null, gen_id, version:1, sha256:digest, bytes:x.bytes, layout:id.build_content_sha256===sha&&id.cart_layout!=null?id.cart_layout:null, build:sha, source:{kind:'game-saves-file'}, held:[]}]}); }
      else if(SLOT_FILE.test(x.name)) b.slots.push({slot:x.name.slice(0,-9), active:digest, gens:[{state:null, sha256:digest, bytes:x.bytes, source:{kind:'game-saves-file'}}]});
      else b.notes.push({name:x.name, bytes:x.bytes, sha256:digest}); }
    game.builds.push(b); plan.games.push(game); }
  for(const n of files.keys()) if(!listed.has(n)) badFile(T('player.saves.import_v1.unlisted_member', {name:n.slice(0,60)}));
  return plan; }
// what an import adds to this root at most: every file it would create and every record's growth, against what is already here (a
// duplicate adds nothing), with the receipt itself and the earlier interrupted receipts of the same file it closes
const SLACK=256;   // a record entry's indentation inside its record, at most
async function importNeed(s, plan, kind){
  const names=await s.list(), have=new Set(names); let files=0, bytes=0, items=0; const add=(f, b)=>{ files+=f; bytes+=b; items++; };
  const src=(x, more)=>Object.assign({kind, receipt:uuid()}, more, {from_source:x.source||null});
  for(const g of plan.games){
    if(!have.has(`${GAMES}${g.gk}/identity.json`)) add(1, jsize(Object.assign(identityOf(g.id), {created:now(), title:String(g.id.title||'').slice(0,120)})));
    for(const f of g.families){ const dir=cartDir(g.gk, f.family), known=new Map((await gensOf(s, names, dir, f.family)).map(r=>[r.gen_id, knownShas(r)]));
      const beside=(x, sha, len, from)=>{ const k=known.get(x.gen_id); if(k.has(sha)) return; k.add(sha);
        add(1, len+jsize({held:'h000000', file:'g000000.h000000.sav', sha256:sha, length:len, received:now(), from, receipt:uuid(), why:'held-at-source'})+SLACK); };
      for(const x of f.gens){
        if(!known.has(x.gen_id)){ known.set(x.gen_id, new Set([x.sha256]));
          add(2, x.bytes.length+jsize({schema:SCHEMA.gen, generation:'g000000', gen_id:x.gen_id, family:f.family, game_key:g.gk, region:g.id.region||null, layout:x.layout, build:{content_sha256:x.build},
            version:x.version, file:`g000000.v${pad(x.version)}.sav`, sha256:x.sha256, length:x.bytes.length, created:now(), updated:now(), source:src(x, {from_generation:x.generation, from_version:x.version}), previous:null, superseded:[], held:[]})); }
        else beside(x, x.sha256, x.bytes.length, {generation:x.generation, version:x.version});
        for(const h of x.held) beside(x, h.sha256, h.bytes.length, h.from); }
      if(f.active&&!have.has(dir+'active.json')) add(1, jsize({schema:SCHEMA.active, generation:'g000000', updated:now()})); }
    for(const b of g.builds){ const base=`${GAMES}${g.gk}/builds/${b.sha}/`;
      for(const x of b.notes) if(!have.has(base+x.name)) add(1, x.bytes.length);
      for(const x of b.asides) add(1, x.bytes.length);   // at most one new file each
      for(const sl of b.slots){ const rec=await readSlot(s, base, b.sha, sl.slot), shas=new Set(rec?rec.generations.map(y=>y.sha256):[]);
        if(!rec) add(1, jsize({schema:SCHEMA.slot, build:b.sha, slot:sl.slot, active:null, generations:[], created:now(), updated:now()}));
        for(const x of sl.gens){ if(shas.has(x.sha256)) continue; shas.add(x.sha256); const info=stateCheck(x.bytes, b.sha);
          add(1, x.bytes.length+jsize({state:'s000000', file:`${sl.slot}.s000000.ccsstate`, sha256:x.sha256, length:x.bytes.length, header:info.header, check:info.check, written:now(), source:src(x, {from_state:x.state})})+SLACK); }
        if(sl.active) bytes+=64; } } }
  const receipts=names.filter(p=>/^\/data\/journal\/receipt-[0-9a-f-]{36}\.json$/.test(p)).length;
  return {files:files+1, bytes:bytes+jsize({schema:SCHEMA.receipt, id:uuid(), kind, bundle_sha256:'0'.repeat(64), started:now(), state:'started', items:[], refused:plan.refused, done:now()})+items*512+receipts*128}; }
async function applyImport(s, plan, kind, bundle_sha256){
  for(const g of plan.games){ await checkRoot(s, g.id); await checkGame(s, g.id, false); }   // every accepted game is this root's own, and its folder its own, before anything is written
  await admit(s, await importNeed(s, plan, kind), {growth:true, why:T('player.saves.import.no_room')});
  const rid=uuid(), rp=JOURNAL+'receipt-'+rid+'.json', receipt={schema:SCHEMA.receipt, id:rid, kind, bundle_sha256, started:now(), state:'started', items:[], refused:plan.refused};
  if(plan.states_not_imported) receipt.states_not_imported=plan.states_not_imported;
  await s.put(rp, enc(receipt));
  const item=x=>receipt.items.push(x);
  for(const g of plan.games){ await checkGame(s, g.id, true);
    for(const f of g.families){ const dir=cartDir(g.gk, f.family), byId=new Map((await gensOf(s, await s.list(), dir, f.family)).map(r=>[r.gen_id, r]));
      for(const x of f.gens){ let r=byId.get(x.gen_id);
        if(!r){ r=await addGeneration(s, g.gk, f.family, x.bytes, {id:g.id, gen_id:x.gen_id, version:x.version, layout:x.layout, build:x.build,
            source:{kind, receipt:rid, from_generation:x.generation, from_version:x.version, from_source:x.source}, activate:false, admitted:true});
          item({type:'cart', family:f.family, gen_id:x.gen_id, generation:r.generation, sha256:x.sha256, result:'added'}); }
        else if(knownShas(r).has(x.sha256)) item({type:'cart', family:f.family, gen_id:x.gen_id, generation:r.generation, sha256:x.sha256, result:'duplicate'});
        else { r=(await addHeld(s, g.gk, f.family, r.generation, x.bytes, {from:{generation:x.generation, version:x.version}, receipt:rid, why:'differs'}, {admitted:true})).rec;
          item({type:'cart', family:f.family, gen_id:x.gen_id, generation:r.generation, sha256:x.sha256, result:'kept-beside'}); }
        for(const h of x.held){ const a=await addHeld(s, g.gk, f.family, r.generation, h.bytes, {from:h.from, receipt:rid, why:'held-at-source'}, {admitted:true}); r=a.rec;
          item({type:'cart-held', family:f.family, gen_id:x.gen_id, sha256:h.sha256, result:a.added?'kept-beside':'duplicate'}); }
        byId.set(x.gen_id, r); }
      if(f.active&&!(await activeOf(s, dir))){ await s.put(dir+'active.json', enc({schema:SCHEMA.active, generation:byId.get(f.active).generation, updated:now()}));
        item({type:'cart-active', family:f.family, gen_id:f.active, generation:byId.get(f.active).generation, result:'activated'}); } }
    for(const b of g.builds){ const base=`${GAMES}${g.gk}/builds/${b.sha}/`;
      for(const x of b.notes){ const cur=await s.get(base+x.name);
        if(!cur){ await putChecked(s, base+x.name, x.bytes, x.sha256); item({type:'note', build:b.sha, name:x.name, result:'added'}); }
        else item({type:'note', build:b.sha, name:x.name, result:(await sha256(cur))===x.sha256?'duplicate':'kept-own'}); }   // a note here stays as it is
      for(const x of b.asides){ const names=new Set(await s.list()), stem=x.name.replace(/(-[0-9]{1,2})?\.sav$/,'');
        let done=null; for(const n of [x.name, ...Array.from({length:99}, (_, i)=>`${stem}-${i+1}.sav`)]){ if(!names.has(base+n)){ await putChecked(s, base+n, x.bytes, x.sha256); done={name:n, result:'added'}; break; }
          if(await same(s, base+n, x.sha256)){ done={name:n, result:'duplicate'}; break; } }
        if(!done) fail(T('player.saves.import.too_many_asides'), 'bounds'); item(Object.assign({type:'set-aside', build:b.sha}, done)); }
      for(const sl of b.slots){
        for(const x of sl.gens){ const r=await commitState(s, base, b.sha, sl.slot, x.bytes, {kind, receipt:rid, from_state:x.state, from_source:x.source}, {activate:false, admitted:true});
          item({type:'state', build:b.sha, slot:sl.slot, sha256:x.sha256, state:r.entry.state, result:r.result}); }
        const rec=await readSlot(s, base, b.sha, sl.slot);
        if(sl.active&&rec&&!rec.active){ const e=rec.generations.find(y=>y.sha256===sl.active); await s.put(base+sl.slot+'.json', enc(Object.assign({}, rec, {active:e.state, updated:now()})));
          item({type:'state-active', build:b.sha, slot:sl.slot, state:e.state, result:'activated'}); } } } }
  receipt.state='done'; receipt.done=now(); await s.put(rp, enc(receipt));
  // an earlier attempt at this same file that was interrupted: its receipt says which import completed it
  for(const p of await s.list()){ if(!/^\/data\/journal\/receipt-[0-9a-f-]{36}\.json$/.test(p)||p===rp) continue; const r=json(await s.get(p)||new Uint8Array());
    if(isObj(r)&&r.schema===SCHEMA.receipt&&r.state==='started'&&r.bundle_sha256===bundle_sha256){ r.state='completed-by-retry'; r.completed_by=rid; await s.put(p, enc(r)); } }
  return receipt; }

// ---- an explicit transfer between two roots (for example an outside-Steam edition's Local saves and another edition's): an export of one
// and an import into the other, with receipts in both; nothing is removed from the source ----
async function transfer(fromStore, toStore, {accept, fromEdition, toEdition}={}){
  const s=S(fromStore), id=uuid(), sent=r=>enc({schema:SCHEMA.receipt, id, kind:'transfer-out', to:toEdition||null, received:r, made:now(), state:'done'});
  await checkRoot(s, null); await admit(s, {files:1, bytes:sent(uuid()).length}, {why:T('player.saves.transfer.no_room')});
  const out=await exportBundle(fromStore, {edition:fromEdition}); const receipt=await importBundle(toStore, out.bytes, {accept, ownStates:true});
  await s.put(JOURNAL+'sent-'+id+'.json', sent(receipt.id));
  return receipt; }

// ---- adopting a root's earlier (version 1) files ----
// The journal plans everything before anything is copied: each earlier file with its checksum, and every file the adoption will write
// with its exact checksum (records included). Only that plan is resumed after an interruption: an unmarked root's newer-style files must
// be exactly that journal's planned outputs for this root, or the root is refused unchanged. When the earlier files changed since the
// plan, the interrupted adoption's own copies are removed (each checked against its plan first; anything else stops it) and it starts over.
function validJournal(j, id, want){
  return isObj(j)&&j.schema===SCHEMA.journal&&j.kind==='adopt-v1'&&j.id===id&&['started', 'copied', 'rolled-back', 'done'].includes(j.state)&&sameRoot(j.root, want)
    &&Array.isArray(j.items)&&j.items.every(x=>isObj(x)&&typeof x.from==='string'&&isLegacy(x.from)&&SHA.test(x.sha256||'')&&Number.isInteger(x.length))
    &&Array.isArray(j.outputs)&&j.outputs.every(o=>isObj(o)&&typeof o.path==='string'&&(OWN_GAME.test(o.path)||(o.path.startsWith(PREFS)&&V1_PREF.test('/data/'+o.path.slice(PREFS.length))))
      &&SHA.test(o.sha256||'')&&Number.isInteger(o.length)&&(o.record===undefined?(typeof o.from==='string'&&j.items.some(x=>x.from===o.from&&x.sha256===o.sha256)):isObj(o.record)))
    &&new Set(j.outputs.map(o=>o.path)).size===j.outputs.length; }
async function adoptionInProgress(s, names, want){
  const journals=names.filter(p=>p.startsWith(JOURNAL)), others=names.filter(p=>isV2(p)&&!p.startsWith(JOURNAL)), open=[];
  for(const p of journals){ const m=/^\/data\/journal\/adopt-([0-9a-f-]{36})\.json$/.exec(p); if(!m) fail(UNBOUND(), 'unbound');
    const j=json((await s.get(p))||new Uint8Array()); if(!validJournal(j, m[1], want)||j.state==='done') fail(UNBOUND(), 'unbound');
    for(const o of j.outputs) if(o.record&&(await sha256(enc(o.record)))!==o.sha256) fail(UNBOUND(), 'unbound');
    if(j.state!=='rolled-back') open.push(j); }
  if(open.length>1) fail(UNBOUND(), 'unbound');
  const j=open[0]||null, planned=new Set(j?j.outputs.map(o=>o.path):[]);
  if(others.some(p=>!planned.has(p))) fail(UNBOUND(), 'unbound');
  return j; }
async function rollBack(s, j){
  const have=new Set(await s.list());
  for(const o of j.outputs) if(have.has(o.path)&&!(await same(s, o.path, o.sha256))) fail(T('player.saves.adopt.rollback_changed'), 'adopt');
  for(const o of [...j.outputs].reverse()) if(have.has(o.path)) await s.del(o.path);
  await s.put(JOURNAL+'adopt-'+j.id+'.json', enc(Object.assign({}, j, {state:'rolled-back', rolled_back:now()}))); }
// accept(contentSha) says which earlier per-build folders belong here (a fixed game: its own builds only), judged by the folder's name
// before any file in it is read; any other content refuses the whole adoption (nothing read or written). Then the files' own identities
// are checked (a save state's header must name the build its folder names), the plan is journaled, every copy is read back, and the
// root record comes last. The earlier files are never changed.
async function adoptLegacy(store, expect, ids, accept){
  const s=S(store), want=rootWant(expect), b=await bindRoot(store, expect); if(b.marker) return {adopted:false, marker:b.marker};
  const names=await s.list(), open=await adoptionInProgress(s, names, want), items=[];
  for(const p of names.filter(isLegacy).sort()){
    if(V1_PREF.test(p)){ if(want.kind!=='library') items.push({from:p, kind:'pref'}); continue; }   // a library root's settings stay where the app keeps them
    if(LOCK_FILE.test(p)){ if(!accept(p.slice(12, 76))) fail(T('player.saves.adopt.other_game'), 'adopt'); await lockOk(s, p); continue; }
    const m=/^\/data\/saves\/([0-9a-f]{64})\/([^/]+)$/.exec(p);
    if(!m||!V1_FILE.test(m[2])) fail(T('player.saves.adopt.unknown_file', {name:p.slice(6)}), 'adopt');
    const id=accept(m[1]); if(!id) fail(T('player.saves.adopt.other_game'), 'adopt'); checkIdentity(id);
    items.push({from:p, build:m[1], name:m[2], id, kind:m[2]==='cart.sav'?'cart':SLOT_FILE.test(m[2])?'state':NOTE.test(m[2])?'note':'aside'}); }
  for(const gk of new Set(items.filter(x=>x.id).map(x=>gameKey(x.id)))){ const p=`${GAMES}${gk}/identity.json`;   // a game folder here is only ever this adoption's own copy
    if(names.includes(p)&&!(open&&open.outputs.some(o=>o.path===p))) fail(UNBOUND(), 'unbound'); }
  for(const it of items){ it.bytes=await s.get(it.from); if(!it.bytes) fail(T('player.saves.adopt.unreadable'), 'adopt');
    it.sha256=await sha256(it.bytes); it.length=it.bytes.length;
    if(it.kind==='state') it.state=stateCheck(it.bytes, it.build, {name:it.from.slice(6, 46)});
    if(it.kind==='note') noteCheck(it.bytes, it.build);
    if(it.kind==='cart'||it.kind==='aside'){ if(it.length>LIMITS.cart) fail(T('player.saves.adopt.cart_too_large'), 'adopt');
      if(it.kind==='cart') it.gen_id=await uuidFrom('ccs-v1-cart:'+it.build+':'+it.sha256); } }
  const planned=x=>[x.from, x.kind, x.sha256, x.length, x.build||'', x.game_key, x.family].join('|');
  const found=it=>[it.from, it.kind, it.sha256, it.length, it.build||'', it.id?gameKey(it.id):'', it.id?familyKey(it.id):''].join('|');
  let j=open;
  if(j&&(j.items.length!==items.length||j.items.some((x, i)=>planned(x)!==found(items[i])))){ await rollBack(s, j); j=null; }   // the earlier files changed since the plan
  const fresh=!j;
  if(fresh){ if(!items.length){ const mk=Object.assign({}, want, {created:now()}); await s.put(ROOT, enc(mk)); return {adopted:false, marker:mk}; }
    j=await planAdoption(items, want, ids); }
  const src=new Map(items.map(it=>[it.from, it])), have=new Set(await s.list()), jp0=JOURNAL+'adopt-'+j.id+'.json', missing=j.outputs.filter(o=>!have.has(o.path));
  const mark=jsize(Object.assign({}, want, {created:now(), adopted:{journal:j.id, files:items.length}})), jbytes=jsize(Object.assign({}, j, {state:'copied', copied:now(), done:now()}));
  await admit(s, u=>({files:missing.length+(u.size.has(jp0)?0:1)+1, bytes:missing.reduce((a, o)=>a+o.length, 0)+jbytes-(u.size.get(jp0)||0)+mark}),
    {growth:true, why:T('player.saves.adopt.no_room')});
  if(fresh) await s.put(jp0, enc(j));
  for(const o of j.outputs){ const bytes=o.record?enc(o.record):src.get(o.from).bytes;
    if(have.has(o.path)){ if(!(await same(s, o.path, o.sha256))) fail(T('player.saves.adopt.copy_changed'), 'adopt'); continue; }
    await s.put(o.path, bytes); }
  for(const o of j.outputs) if(!(await same(s, o.path, o.sha256))) fail(T('player.saves.adopt.read_back'), 'adopt');
  const jp=JOURNAL+'adopt-'+j.id+'.json'; j=Object.assign({}, j, {state:'copied', copied:now()}); await s.put(jp, enc(j));
  const marker=Object.assign({}, want, {created:now(), adopted:{journal:j.id, files:items.length}}); await s.put(ROOT, enc(marker));
  await s.put(jp, enc(Object.assign({}, j, {state:'done', done:now()})));
  return {adopted:true, marker, journal:j.id, files:items.length}; }
async function planAdoption(items, want, ids){
  const jid=uuid(), t=now(), out=[], seen=new Set(), rec=(path, record)=>out.push({path, record, phase:path.endsWith('/active.json')?2:1});
  const copy=(path, it)=>out.push({path, from:it.from, sha256:it.sha256, length:it.length, phase:0});
  for(const it of items){
    if(it.kind==='pref'){ copy(PREFS+it.from.slice(6), it); continue; }
    const gk=gameKey(it.id), base=`${GAMES}${gk}/builds/${it.build}/`;
    if(!seen.has(gk)){ seen.add(gk); const r=Object.assign(identityOf(it.id), {created:t}); if(it.id.title) r.title=String(it.id.title).slice(0,120); rec(`${GAMES}${gk}/identity.json`, r); }
    if(it.kind==='note'||it.kind==='aside') copy(base+it.name, it);
    if(it.kind==='state'){ const slot=it.name.slice(0,-9), file=`${slot}.s000001.ccsstate`; copy(base+file, it);
      rec(base+slot+'.json', {schema:SCHEMA.slot, build:it.build, slot, active:'s000001', generations:[{state:'s000001', file, sha256:it.sha256, length:it.length, header:it.state.header, check:it.state.check, written:t, source:{kind:'migration', from:it.from, journal:jid}}], created:t, updated:t}); } }
  const byFam=new Map(); for(const it of items.filter(x=>x.kind==='cart')){ const k=gameKey(it.id)+'/'+familyKey(it.id); if(!byFam.has(k)) byFam.set(k, []); byFam.get(k).push(it); }
  for(const list of byFam.values()){ const id0=list[0].id, dir=cartDir(gameKey(id0), familyKey(id0)); let act=null;
    list.forEach((it, i)=>{ const g='g'+pad(i+1), file=`${g}.v000001.sav`; copy(dir+file, it);
      const own=ids&&it.build===ids.build_content_sha256;
      rec(dir+g+'.json', {schema:SCHEMA.gen, generation:g, gen_id:it.gen_id, family:familyKey(it.id), game_key:gameKey(it.id), region:it.id.region||null, layout:own&&ids.cart_layout!=null?ids.cart_layout:(it.id.cart_layout!=null?it.id.cart_layout:null),
        build:{content_sha256:it.build}, version:1, file, sha256:it.sha256, length:it.length, created:t, updated:t, source:{kind:'migration', from:it.from, journal:jid}, previous:null, superseded:[], held:[]});
      if(!act||own) act=g; });   // the build being opened plays from its own earlier save; otherwise the first
    rec(dir+'active.json', {schema:SCHEMA.active, generation:act, updated:t}); }
  for(const o of out) if(o.record){ const b=enc(o.record); o.sha256=await sha256(b); o.length=b.length; }
  const outputs=out.map((o, i)=>({o, i})).sort((a,b)=>a.o.phase-b.o.phase||a.i-b.i).map(({o})=>{ const x=Object.assign({}, o); delete x.phase; return x; });
  return {schema:SCHEMA.journal, id:jid, kind:'adopt-v1', root:want, started:t, state:'started',
    items:items.map(it=>({from:it.from, kind:it.kind, sha256:it.sha256, length:it.length, build:it.build||null, game_key:it.id?gameKey(it.id):'', family:it.id?familyKey(it.id):''})), outputs}; }


// ---- moving a Steam edition's Guest progress into a confirmed Steam account ----
// Two roots of the same game: the Guest root (edition 'guest', one per Windows user, never covered by Steam Cloud) and one account's root
// (edition 'steam:<SteamID64>'). Each is checked (its record, its game, its edition) before anything in it is read; the account root
// must be the account the move names. Nothing of another game, region or account is read or written.
//   moveScan    what Guest holds, entry by entry: what can move (cartridge-save generations with their kept copies, slot states, set-aside
//               cartridge saves; notes go with their build) and what stays, each with its plain reason code. Progress already moved by
//               an earlier move whose copies passed verification (and not deleted yet) is not counted again; neither is progress an
//               unfinished move into another account holds.
//   offers      the Guest root's own record of offers, per account: a declined set (its digest) is not offered again until Guest holds
//               new progress; a queued move (accepted during Guest play) is checked again after the next normal start from Steam.
//   movePlan    the scan against the account: conflicts (both have active progress in the same family or slot, with other bytes), the
//               slots and families that simply take Guest's progress, and the Button Pictures choices.
//   moveRun     copy, verify, finish (activation, Button Pictures, the account's receipt) and delete, each step recorded first in a move
//               journal in Guest (/data/journal/move-<id>.json), so an interruption anywhere is finished from the journal: copies are
//               found again by their identity and checksum (never imported twice), a pointer is changed only where it is still what the
//               plan saw, and a Guest entry is deleted only when its account copy reads back with the moved checksum and the Guest entry
//               is still exactly what was moved (newer Guest progress under the same name is kept). No recovery archive is made.
//               ok() is asked before every step and every write: a false answer (the confirmed account changed or was lost) stops it.
const MOVE_SCHEMA='ccs-guest-move/1', OFFERS_SCHEMA='ccs-guest-offers/1', OFFERS=JOURNAL+'guest-offers.json', MOVE_J=/^\/data\/journal\/move-([0-9a-f-]{36})\.json$/;
const STEAM_ID=/^[1-9][0-9]{16}$/;
const MOVED_STATES=['verified', 'finished', 'deleting', 'done'];   // a move whose copies passed verification
const accountEdition=steamId=>{ if(!STEAM_ID.test(steamId||'')) fail(T('player.saves.move.not_account'), 'identity'); return 'steam:'+steamId; };
// a root opened for a move: its record must say this game and this edition; an empty Guest root (never played) has no record and nothing to move
async function moveRoot(s, id, edition, {mayBeEmpty=false}={}){
  const m=await readRec(s, ROOT, SCHEMA.root, 'root');
  if(!m){ if(mayBeEmpty&&!(await s.list()).length) return null; fail(T('player.saves.root.not_opened'), 'unbound'); }
  if(m.kind!=='game'||(m.edition||'local')!==edition) fail(T('player.saves.root.other_kind'), 'root');
  if(!sameGameOf(m.game, {game_id:id.game_id, region:id.region, storage_key:id.storage_key||(m.game&&m.game.storage_key)})) fail(CONFLICT_ROOT(), 'conflict');
  return m; }
async function moveJournals(s){ const out=[];
  for(const p of await s.list()){ const m=MOVE_J.exec(p); if(!m) continue; const j=json((await s.get(p))||new Uint8Array());
    if(!isObj(j)||j.schema!==MOVE_SCHEMA||j.id!==m[1]||!STEAM_ID.test(j.account||'')||!Array.isArray(j.items)) fail(DAMAGED('move'), 'record');
    out.push(j); }
  return out; }
const entryKey=e=>e.kind==='cart'?`cart:${e.family}:${e.gen_id}`:e.kind==='state'?`state:${e.build}:${e.slot}:${e.sha256}`:e.kind==='aside'?`aside:${e.build}:${e.name}:${e.sha256}`:`note:${e.build}:${e.name}`;
const entryShas=e=>[e.sha256, ...(e.held||[]).map(h=>h.sha256)];

// every entry of Guest, as recorded (nothing converted): {entries, refused, notes, pictures}
async function guestEntries(s, id){
  const names=await s.list(), gk=gameKey(id), entries=[], refused=[], notes=[], title=id.title||'';
  const stay=(slot, why, more)=>refused.push(Object.assign({slot, why}, more||{}));
  const read=async p=>{ try{ return await s.get(p); }catch(e){ return undefined; } };
  // other games or regions in this root (never this root's own): they stay
  const other=new Set(); for(const p of names){ const m=/^\/data\/games\/([^/]+)\//.exec(p); if(m&&m[1]!==gk) other.add(m[1]); }
  for(const k of other) stay(null, 'region', {game_key:k});
  const mine=names.filter(p=>p.startsWith(`${GAMES}${gk}/`));
  if(mine.length){ const cur=await readRec(s, `${GAMES}${gk}/identity.json`, SCHEMA.identity, 'game').catch(()=>null);
    if(!cur||!sameIdentity(cur, identityOf(id))){ stay(null, 'region', {game_key:gk}); return {entries, refused, notes, pictures:await guestPictures(s), language:await guestPref(s, 'interface-language')}; } }
  // files this player did not write: they stay, unread
  for(const p of mine) if(!OWN_GAME.test(p)&&!p.endsWith('.writing')) stay(null, 'format', {path:p.slice(6)});
  // cartridge saves, per family
  const fams=new Set(); for(const p of mine){ const m=/^\/data\/games\/[^/]+\/cart\/([^/]+)\//.exec(p); if(m) fams.add(m[1]); }
  for(const fam of fams){ const dir=cartDir(gk, fam);
    if(!FAM.test(fam)){ stay('cart', 'family', {family:fam}); continue; }
    let act=null; try{ act=await activeOf(s, dir); }catch(e){ stay('cart', 'family', {family:fam}); continue; }
    for(const p of names){ const m=/^(g[0-9]{6})\.json$/.exec(p.startsWith(dir)?p.slice(dir.length):''); if(!m) continue;
      const rb=await read(p); if(rb===undefined||rb===null){ stay('cart', 'read', {family:fam, generation:m[1]}); continue; }
      const r=json(rb); if(!isObj(r)||r.schema!==SCHEMA.gen||!validGen(r, m[1], fam)||r.game_key!==gk){ stay('cart', 'family', {family:fam, generation:m[1]}); continue; }
      const b=await read(dir+r.file); if(!b){ stay('cart', 'read', {family:fam, generation:r.generation}); continue; }
      if(b.length!==r.length||(await sha256(b))!==r.sha256){ stay('cart', 'integrity', {family:fam, generation:r.generation}); continue; }
      const held=[]; let bad=null;
      for(const h of r.held){ const hb=await read(dir+h.file); if(!hb){ bad='read'; break; } if(hb.length!==h.length||(await sha256(hb))!==h.sha256){ bad='integrity'; break; } held.push({held:h.held, file:h.file, sha256:h.sha256, length:h.length, from:h.from||null}); }
      if(bad){ stay('cart', bad, {family:fam, generation:r.generation}); continue; }
      entries.push({kind:'cart', family:fam, generation:r.generation, gen_id:r.gen_id, version:r.version, file:r.file, sha256:r.sha256, length:r.length, layout:r.layout, build:r.build.content_sha256,
        recorded:r.updated||r.created||null, active:act===r.generation, held, rec_sha:await sha256(rb)}); } }
  // slot states and per-build files, per build
  const builds=new Set(); for(const p of mine){ const m=/^\/data\/games\/[^/]+\/builds\/([^/]+)\//.exec(p); if(m) builds.add(m[1]); }
  for(const b of builds){ const base=`${GAMES}${gk}/builds/${b}/`;
    if(!SHA.test(b)){ stay(null, 'state', {build:b}); continue; }
    for(const slot of SLOTS){ const p=base+slot+'.json'; if(!names.includes(p)) continue;
      const rb=await read(p); if(!rb){ stay(slot, 'read', {build:b}); continue; }
      const r=json(rb); if(!isObj(r)||r.schema!==SCHEMA.slot||!validSlot(r, b, slot)){ stay(slot, 'state', {build:b}); continue; }
      for(const x of r.generations){ const sb=await read(base+x.file); if(!sb){ stay(slot, 'read', {build:b, state:x.state}); continue; }
        if(sb.length!==x.length||(await sha256(sb))!==x.sha256){ stay(slot, 'integrity', {build:b, state:x.state}); continue; }
        try{ stateCheck(sb, b); }catch(e){ stay(slot, 'state', {build:b, state:x.state}); continue; }
        entries.push({kind:'state', build:b, slot, state:x.state, file:x.file, sha256:x.sha256, length:x.length, recorded:x.written||(x.header&&x.header.created)||null, active:r.active===x.state}); } }
    for(const p of names){ if(!p.startsWith(base)) continue; const n=p.slice(base.length);
      if(ASIDE.test(n)){ const ab=await read(p); if(!ab){ stay('cart', 'read', {build:b, name:n}); continue; } entries.push({kind:'aside', build:b, name:n, sha256:await sha256(ab), length:ab.length, recorded:null}); }
      else if(NOTE.test(n)){ const nb=await read(p); if(nb) notes.push({kind:'note', build:b, name:n, sha256:await sha256(nb), length:nb.length}); } } }
  return {entries, refused, notes, pictures:await guestPictures(s), language:await guestPref(s, 'interface-language')}; }
// Guest's value of a preference with a fixed set of values, with the bytes' SHA-256 (what a later deletion must still find); null without a valid one
async function guestPref(s, name){ const b=await s.get(PREFS+name+'.json'); if(!b) return null; const r=json(b);
  return isObj(r)&&r.schema==='ccs-pref/1'&&prefValueOk(name, r.value)?{value:r.value, sha256:await sha256(b)}:null; }
// Guest's preference file is still the one a move planned from: same bytes (SHA-256) and the same value; false without a recorded hash
async function prefSourceSame(s, name, p){ if(!p.guest_sha) return false; const b=await s.get(PREFS+name+'.json'); if(!b) return false;
  return (await sha256(b))===p.guest_sha&&(json(b)||{}).value===p.guest; }
async function guestPictures(s){ const p=PREFS+'button-pictures.json', b=await s.get(p); if(!b) return null; const r=json(b);
  return isObj(r)&&r.schema==='ccs-pref/1'&&typeof r.value==='string'?{value:r.value, sha256:await sha256(b)}:null; }

// what Guest holds for a move into steamId (or, without steamId, for any account): entries already moved by an earlier verified move
// (and still here), or held by an unfinished move into another account, are left out; digest names the set
async function moveScan(guestStore, id, {steamId=null}={}){
  checkIdentity(id); const g=S(guestStore), root=await moveRoot(g, id, 'guest', {mayBeEmpty:true});
  if(!root) return {empty:true, entries:[], refused:[], notes:[], pictures:null, language:null, digest:null, journals:[]};
  const all=await guestEntries(g, id), journals=await moveJournals(g), taken=new Set();
  for(const j of journals){ if(j.state==='done'||j.state==='abandoned') continue;
    if(j.account!==steamId||MOVED_STATES.includes(j.state)) for(const it of j.items) if(it.deleted!=='yes') for(const sha of entryShas(it.from)) taken.add(entryKey(it.from)+'|'+sha); }
  const entries=all.entries.filter(e=>!entryShas(e).every(sha=>taken.has(entryKey(e)+'|'+sha)));
  const digest=entries.length?await sha256(enc(entries.map(e=>entryKey(e)+'|'+entryShas(e).join(',')).sort().join('\n'))):null;
  return {empty:!all.entries.length&&!all.refused.length, entries, refused:all.refused, notes:all.notes, pictures:all.pictures, language:all.language, digest, journals}; }

// ---- the offers record (Guest's own; one entry per account that Steam confirmed while Guest progress existed) ----
async function offersRead(s){ const r=await readRec(s, OFFERS, OFFERS_SCHEMA, 'offers'); return r&&isObj(r.accounts)?r:{schema:OFFERS_SCHEMA, accounts:{}}; }
async function offerState(guestStore, id, steamId){
  checkIdentity(id); accountEdition(steamId); const g=S(guestStore); if(!(await moveRoot(g, id, 'guest', {mayBeEmpty:true}))) return {offer:false, queued:false, digest:null};
  const scan=await moveScan(guestStore, id, {steamId}), o=(await offersRead(g)).accounts[steamId]||{};
  const open=scan.journals.filter(j=>j.account===steamId&&j.state!=='done'&&j.state!=='abandoned').map(j=>j.id);
  return {offer:!!scan.digest&&o.declined!==scan.digest&&!o.queued&&!open.length, queued:!!o.queued, digest:scan.digest, open}; }
// what='declined' (the unchanged set is not offered again to this account), 'queued' (checked again after the next normal start from
// Steam), 'clear' (the queued move was carried out or canceled)
async function offerSet(guestStore, id, steamId, what, digest){
  checkIdentity(id); accountEdition(steamId); const g=S(guestStore); await moveRoot(g, id, 'guest');
  const r=await offersRead(g), o=Object.assign({}, r.accounts[steamId]||{});
  if(what==='declined'){ o.declined=digest||null; delete o.queued; } else if(what==='queued'){ o.queued={digest:digest||null, at:now()}; } else if(what==='clear'){ delete o.queued; } else fail(T('player.saves.move.not_offer'), 'name');
  r.accounts=Object.assign({}, r.accounts, {[steamId]:Object.assign(o, {updated:now()})}); const b=enc(r);
  await admit(g, u=>({files:u.size.has(OFFERS)?0:1, bytes:b.length-(u.size.get(OFFERS)||0)})); await g.put(OFFERS, b); return o; }

// ---- the plan: Guest against the account ----
async function movePlan(guestStore, accountStore, id, steamId){
  checkIdentity(id); const ed=accountEdition(steamId), a=S(accountStore);
  await moveRoot(a, id, ed);
  const scan=await moveScan(guestStore, id, {steamId}), gk=gameKey(id);
  const open=scan.journals.find(j=>j.account===steamId&&j.state!=='done'&&j.state!=='abandoned')||null;
  const conflicts=[], fills=[];
  for(const e of scan.entries){ if(!e.active) continue;
    if(e.kind==='cart'){ const dir=cartDir(gk, e.family), cur=await activeOf(a, dir); let rec=cur?await readGen(a, dir, cur, e.family):null;
      if(!rec){ fills.push({kind:'cart', family:e.family, key:entryKey(e), before:null}); continue; }
      // the account's ACTIVE bytes decide: Guest's bytes kept beside it in history are not what the account plays from
      if(rec.sha256===e.sha256) continue;   // the account already plays from these bytes: nothing to choose
      conflicts.push({kind:'cart', family:e.family, key:entryKey(e), before:cartSnap(cur, rec), account:{generation:cur, recorded:rec.updated||rec.created||null}, guest:{generation:e.generation, recorded:e.recorded}}); }
    else if(e.kind==='state'){ const base=`${GAMES}${gk}/builds/${e.build}/`, rec=await readSlot(a, base, e.build, e.slot), cur=rec&&rec.active?rec.generations.find(x=>x.state===rec.active):null;
      if(!cur){ fills.push({kind:'state', build:e.build, slot:e.slot, key:entryKey(e), before:null}); continue; }
      if(cur.sha256===e.sha256) continue;
      conflicts.push({kind:'state', build:e.build, slot:e.slot, key:entryKey(e), before:{state:cur.state, sha256:cur.sha256}, account:{state:cur.state, recorded:cur.written||(cur.header&&cur.header.created)||null}, guest:{state:e.state, recorded:e.recorded}}); } }
  const ap=await (async()=>{ const b=await a.get(PREFS+'button-pictures.json'); if(!b) return null; const r=json(b); return isObj(r)&&typeof r.value==='string'?r.value:null; })();
  const gp=scan.pictures?scan.pictures.value:null;
  const pictures={guest:gp, account:ap, question:gp!==null&&ap!==null&&gp!==ap, equal:gp!==null&&gp===ap};
  const al=await (async()=>{ const b=await a.get(PREFS+'interface-language.json'); if(!b) return null; const r=json(b); return isObj(r)&&prefValueOk('interface-language', r.value)?r.value:null; })();
  const gl=scan.language?scan.language.value:null;
  const language={guest:gl, account:al, question:gl!==null&&al!==null&&gl!==al, equal:gl!==null&&gl===al};
  // the exact Guest file each planned preference value was read from: a move writes or deletes a preference only while Guest still holds those bytes
  const prefs_src={'button-pictures':scan.pictures?scan.pictures.sha256:null, 'interface-language':scan.language?scan.language.sha256:null};
  return {account:steamId, game_key:gk, entries:scan.entries, notes:scan.notes, refused:scan.refused, empty:scan.empty, digest:scan.digest, conflicts, fills, pictures, language, prefs_src, open,
    done:scan.journals.filter(j=>j.account===steamId&&j.state==='done').map(j=>j.id)}; }   // moves into this account that finished (a retry after an error that came once the move had finished finds it here)

// ---- carrying it out ----
// choices: {<conflict key>: 'guest' | 'account'} (the account's stays active unless 'guest'); pictures: 'guest' | 'account' (the question's
// answer; without a question, Guest's choice moves only when the account has none, and an equal one is recorded as moved).
// stage(name): 'copy' | 'verify' | 'finish' | 'delete'. Returns {state:'done'|'incomplete', journal, kept_newer, stayed}.
// An error carries the move's journal ID (e.journal): a retry whose plan lists it in done finds that the move finished after all.
// Every storage operation of a move, in Guest and in the account (the helpers below included: copies, verification, pointers, Button
// Pictures, the receipt, deletions, cleanup, the journal and the offers record) first asks ok(): once the confirmed account is lost or
// changed, the operation already running finishes and nothing after it is read, written or deleted; the move stops with 'account-changed'
// and its journal stays as it was last written, for the same account to finish. A move is never reported done after such a loss.
async function moveRun(guestStore, accountStore, id, plan, opts={}){
  const ok=typeof opts.ok==='function'?opts.ok:()=>true, ctx={};
  const lost=()=>fail(T('player.saves.move.account_changed'), 'account-changed');
  const guarded=s=>{ if(!s) return s; const w={list:()=>{ if(!ok()) lost(); return s.list(); }, get:p=>{ if(!ok()) lost(); return s.get(p); }, apply:j=>{ if(!ok()) lost(); return s.apply(j); }};
    if(typeof s.limits==='function') w.limits=()=>s.limits(); if(typeof s.lockState==='function') w.lockState=p=>s.lockState(p); return w; };
  try{ const r=await moveRunIn(guarded(guestStore), guarded(accountStore), id, plan, Object.assign({}, opts, {ok}), ctx); if(!ok()) lost(); return r; }
  catch(e){ if(e&&typeof e==='object'&&ctx.journal) try{ e.journal=ctx.journal; }catch(x){} throw e; } }
const keepLost=e=>{ if(e&&e.code==='account-changed') throw e; };
// what the account played from when the person chose: a cartridge save's pointer, its generation's ID, version and bytes
const cartSnap=(cur, rec)=>cur&&rec?{generation:cur, gen_id:rec.gen_id, version:rec.version, sha256:rec.sha256}:null;
async function moveRunIn(guestStore, accountStore, id, plan, {choices={}, pictures=null, language=null, ok=()=>true, stage=()=>{}}, ctx){
  checkIdentity(id); const g=S(guestStore), a=S(accountStore), ed=accountEdition(plan.account), gk=gameKey(id);
  const guard=()=>{ if(!ok()) fail(T('player.saves.move.account_changed'), 'account-changed'); };
  guard(); await moveRoot(g, id, 'guest'); await moveRoot(a, id, ed);
  let j=plan.open;
  if(!j){
    if(!plan.entries.length) fail(T('player.saves.move.empty'), 'empty');
    const pic=plan.pictures, move=pic.guest!==null&&(pic.account===null||(pic.question&&pictures==='guest'));
    j={schema:MOVE_SCHEMA, id:uuid(), account:plan.account, game_key:gk, started:now(), state:'copying',
      items:plan.entries.concat(plan.notes.filter(n=>plan.entries.some(e=>e.kind==='state'&&e.build===n.build))).map(e=>({key:entryKey(e), from:e, to:null, deleted:null})),
      targets:plan.fills.map(f=>Object.assign({}, f, {use:'guest'})).concat(plan.conflicts.map(c=>({kind:c.kind, family:c.family, build:c.build, slot:c.slot, key:c.key, before:c.before, use:choices[c.key]==='guest'?'guest':'account'}))),
      pictures:{guest:pic.guest, guest_sha:null, account:pic.account, move, equal:pic.equal, result:null}};
    ctx.journal=j.id; const src=plan.prefs_src||{};
    j.pictures.guest_sha=pic.guest!==null?src['button-pictures']||null:null;
    if(pic.guest!==null&&!(await prefSourceSame(g, 'button-pictures', j.pictures))){ j.pictures.move=false; j.pictures.equal=false; j.pictures.result='guest-changed'; }
    const lg=plan.language;   // a plan made before this preference existed has none
    if(lg&&lg.guest!==null){
      j.language={guest:lg.guest, guest_sha:src['interface-language']||null, account:lg.account, move:lg.account===null||(lg.question&&language==='guest'), equal:lg.equal, result:null};
      if(!(await prefSourceSame(g, 'interface-language', j.language))){ j.language.move=false; j.language.equal=false; j.language.result='guest-changed'; } }
    // room for the whole move in the account, with the reserve every addition of history keeps
    const need={files:j.items.reduce((n, it)=>n+2+(it.from.held||[]).length, 0)+3, bytes:j.items.reduce((n, it)=>n+(it.from.length||0)+(it.from.held||[]).reduce((m, h)=>m+h.length, 0)+2048, 0)+8192};
    await admit(a, need, {growth:true, why:T('player.saves.move.no_room')});
    await journalPut(g, j); }
  else if(j.account!==plan.account) fail(T('player.saves.move.other_account'), 'account-changed');
  ctx.journal=j.id;
  const save=()=>journalPut(g, j);
  // 1. copy: each item into the account, found again by its identity and checksum when an earlier attempt already copied it
  if(j.state==='copying'){ stage('copy');
    for(const it of j.items){ guard(); await copyItem(g, a, id, gk, j, it); guard(); }
    j.state='copied'; await save(); }
  // 2. verify: every account copy read back with the moved checksum
  if(j.state==='copied'){ stage('verify');
    for(const it of j.items){ guard(); it.to=await findCopy(a, gk, it.from, true); if(!it.to&&it.from.kind!=='note') fail(T('player.saves.move.verify_failed'), 'verify'); }
    guard(); j.state='verified'; j.verified=now(); await save(); }
  // 3. finish: the active choices (only where the account's pointer is still what the plan saw), Button Pictures, the account's receipt
  if(j.state==='verified'){ stage('finish');
    for(const t of j.targets){ guard(); if(t.use!=='guest') continue; const it=j.items.find(x=>x.key===t.key); if(!it||!it.to) continue; t.result=await activate(a, id, gk, t, it); }
    // Button Pictures: Guest's choice is written only while the account's own is still what the plan saw (none, or the one the person
    // chose against); a choice the account made since stays, and Guest's then stays in Guest
    if(j.pictures.move&&!j.pictures.result&&!(await prefSourceSame(g, 'button-pictures', j.pictures))) j.pictures.result='guest-changed';
    if(j.pictures.move&&!j.pictures.result){ guard(); const p=PREFS+'button-pictures.json', b=enc({schema:'ccs-pref/1', name:'button-pictures', value:j.pictures.guest, updated:now()}), cur=await a.get(p);
      const curV=cur?(json(cur)||{}).value:null;
      if(curV===j.pictures.guest) j.pictures.result='moved';
      else if((curV===undefined?null:curV)!==j.pictures.account) j.pictures.result='kept-account-changed';
      else { await admit(a, u=>({files:u.size.has(p)?0:1, bytes:b.length-(u.size.get(p)||0)})); await a.put(p, b); j.pictures.result='moved'; } }
    if(j.language&&j.language.move&&!j.language.result&&!(await prefSourceSame(g, 'interface-language', j.language))) j.language.result='guest-changed';
    if(j.language&&j.language.move&&!j.language.result){ guard(); const p=PREFS+'interface-language.json', b=enc({schema:'ccs-pref/1', name:'interface-language', value:j.language.guest, updated:now()}), cur=await a.get(p);
      const curV=cur?(json(cur)||{}).value:null;
      if(curV===j.language.guest) j.language.result='moved';
      else if((curV===undefined?null:curV)!==j.language.account) j.language.result='kept-account-changed';
      else { await admit(a, u=>({files:u.size.has(p)?0:1, bytes:b.length-(u.size.get(p)||0)})); await a.put(p, b); j.language.result='moved'; } }
    guard(); const rp=JOURNAL+'receipt-'+j.id+'.json';
    if(!(await a.get(rp))){ const r=enc({schema:SCHEMA.receipt, id:j.id, kind:'guest-move', from:{edition:'guest'}, to:{edition:ed}, started:j.started, state:'done', done:now(),
        items:j.items.filter(it=>it.to).map(it=>({key:it.key, kind:it.from.kind, sha256:it.from.sha256, to:it.to})), active:j.targets.map(t=>({key:t.key, use:t.use, result:t.result||null})), button_pictures:j.pictures.result==='moved'?j.pictures.guest:null,
        ...(j.language?{interface_language:j.language.result==='moved'?j.language.guest:null}:{})});
      await admit(a, {files:1, bytes:r.length}); await a.put(rp, r); }
    j.state='finished'; j.finished=now(); await save(); }
  // 4. delete: each Guest entry whose account copy reads back and which is still exactly what was moved
  if(j.state==='finished'||j.state==='deleting'){ stage('delete'); if(j.state!=='deleting'){ j.state='deleting'; await save(); }
    let left=0;
    for(const it of j.items){ if(it.deleted) continue; guard();
      try{ it.deleted=await deleteItem(g, a, gk, it, j); delete it.failed; }catch(e){ keepLost(e); it.failed=String((e&&e.code)||'error').slice(0,40); left++; } }   // the reason is kept in the journal for the next attempt's record
    // Guest's choice goes only when the account now holds the same choice (moved, or equal and recorded as moved)
    if(j.pictures.guest!==null&&!j.pictures.deleted&&(j.pictures.move||j.pictures.equal)){ guard();
      try{ const p=PREFS+'button-pictures.json', cur=await g.get(p), acc=await a.get(p), accV=acc?(json(acc)||{}).value:null;
        if(!cur) j.pictures.deleted='gone';
        else if(j.pictures.result==='guest-changed'||!j.pictures.guest_sha||(await sha256(cur))!==j.pictures.guest_sha||(json(cur)||{}).value!==j.pictures.guest) j.pictures.deleted='kept-newer';
        else if(j.pictures.result==='kept-account-changed'||accV!==j.pictures.guest) j.pictures.deleted='not-moved';
        else { await g.del(p); j.pictures.deleted='yes'; } }catch(e){ keepLost(e); left++; } }
    if(j.language&&j.language.guest!==null&&!j.language.deleted&&(j.language.move||j.language.equal)){ guard();
      try{ const p=PREFS+'interface-language.json', cur=await g.get(p), acc=await a.get(p), accV=acc?(json(acc)||{}).value:null;
        if(!cur) j.language.deleted='gone';
        else if(j.language.result==='guest-changed'||!j.language.guest_sha||(await sha256(cur))!==j.language.guest_sha||(json(cur)||{}).value!==j.language.guest) j.language.deleted='kept-newer';
        else if(j.language.result==='kept-account-changed'||accV!==j.language.guest) j.language.deleted='not-moved';
        else { await g.del(p); j.language.deleted='yes'; } }catch(e){ keepLost(e); left++; } }
    try{ await sweepGame(g, gk); }catch(e){ keepLost(e); }
    if(!left){ j.state='done'; j.done=now(); }
    await save();
    if(left) return {state:'incomplete', journal:j.id, left}; }
  try{ await offerSet(guestStore, id, j.account, 'clear'); }catch(e){ keepLost(e); }
  const lk=j.language||{};
  const changed=p=>p.result==='guest-changed'||p.deleted==='kept-newer'?1:0;
  return {state:'done', journal:j.id, kept_newer:j.items.filter(it=>it.deleted==='kept-newer').length+changed(j.pictures)+changed(lk),
    kept_account:j.targets.filter(t=>t.result==='kept-account-changed').length+(j.pictures.result==='kept-account-changed'?1:0)+(lk.result==='kept-account-changed'?1:0)}; }
async function journalPut(g, j){ const p=JOURNAL+'move-'+j.id+'.json', b=enc(j); await admit(g, u=>({files:u.size.has(p)?0:1, bytes:b.length-(u.size.get(p)||0)})); await g.put(p, b); }

// one item into the account (history only: nothing is made active here)
async function copyItem(g, a, id, gk, j, it){
  const e=it.from, src={kind:'guest-move', move:j.id};
  if(await findCopy(a, gk, e, false)) return;   // already there: an earlier attempt of this move, or this same generation (same ID) with these bytes
  const bytesOf=async (p, sha)=>{ const b=await g.get(p); if(!b||(await sha256(b))!==sha) fail(T('player.saves.move.source_changed'), 'source'); return b; };
  await checkGame(a, id, true);
  if(e.kind==='cart'){ const dir=cartDir(gk, e.family), recs=await gensOf(a, await a.list(), dir, e.family); let r=recs.find(x=>x.gen_id===e.gen_id);
    const main=await bytesOf(cartDir(gk, e.family)+e.file, e.sha256);
    if(!r) r=await addGeneration(a, gk, e.family, main, {id, gen_id:e.gen_id, version:e.version, layout:e.layout, build:e.build, source:Object.assign({from_generation:e.generation, from_version:e.version}, src), activate:false, admitted:true});
    else if(!knownShas(r).has(e.sha256)) r=(await addHeld(a, gk, e.family, r.generation, main, Object.assign({from:{generation:e.generation, version:e.version}, why:'differs'}, src), {admitted:true})).rec;
    for(const h of e.held){ const hb=await bytesOf(cartDir(gk, e.family)+h.file, h.sha256); r=(await addHeld(a, gk, e.family, r.generation, hb, Object.assign({from:h.from, why:'held-at-source'}, src), {admitted:true})).rec; }
    return; }
  const base=`${GAMES}${gk}/builds/${e.build}/`, b=await bytesOf(base+(e.kind==='state'?e.file:e.name), e.sha256);
  if(e.kind==='state'){ await commitState(a, base, e.build, e.slot, b, Object.assign({from_state:e.state}, src), {activate:false, admitted:true}); return; }
  if(e.kind==='note'){ await putChecked(a, base+e.name, b, e.sha256); return; }
  // a set-aside cartridge save: its own name, or the next free one
  const names=new Set(await a.list()), stem=e.name.replace(/(-[0-9]{1,2})?\.sav$/,'');
  for(const n of [e.name, ...Array.from({length:99}, (_, i)=>`${stem}-${i+1}.sav`)]) if(!names.has(base+n)){ await putChecked(a, base+n, b, e.sha256); return; }
  fail(T('player.saves.move.too_many_asides'), 'bounds'); }
// where the account keeps an item's bytes, or null; read back (its checksum computed from the bytes) when check is set
async function findCopy(a, gk, e, check){
  const ok=async (p, sha)=>{ if(!check) return true; const b=await a.get(p); return !!b&&(await sha256(b))===sha; };
  // a cartridge-save generation is found only under its own generation ID: another generation with equal bytes is not this one (both stay)
  if(e.kind==='cart'){ const dir=cartDir(gk, e.family); let recs; try{ recs=await gensOf(a, await a.list(), dir, e.family); }catch(x){ keepLost(x); return null; }
    const r=recs.find(x=>x.gen_id===e.gen_id); if(!r) return null;
    const where=sha=>sha===r.sha256?r.file:((r.held.find(h=>h.sha256===sha)||{}).file)||null, main=where(e.sha256);
    if(!main||!(await ok(dir+main, e.sha256))) return null;
    for(const h of e.held){ const f=where(h.sha256); if(!f||!(await ok(dir+f, h.sha256))) return null; }
    return {generation:r.generation, file:main}; }
  const base=`${GAMES}${gk}/builds/${e.build}/`;
  if(e.kind==='state'){ const rec=await readSlot(a, base, e.build, e.slot).catch(x=>{ keepLost(x); return null; }), x=rec&&rec.generations.find(y=>y.sha256===e.sha256&&y.length===e.length); return x&&await ok(base+x.file, e.sha256)?{state:x.state, file:x.file}:null; }
  if(e.kind==='note'){ const b=await a.get(base+e.name); return b?{name:e.name, same:(await sha256(b))===e.sha256}:null; }
  for(const p of await a.list()){ if(!p.startsWith(base)||!ASIDE.test(p.slice(base.length))) continue; const b=await a.get(p); if(b&&(await sha256(b))===e.sha256) return {name:p.slice(base.length)}; }
  return null; }
// a family's or slot's active choice: changed only where what the account plays from is still exactly what the plan saw when the person
// chose (for a cartridge save: its pointer, generation ID, version and bytes; for a slot: its state and bytes). Anything the account
// saved since stays in use, and the moved copy stays in history. Done when the account already plays from the moved bytes, so a retry
// never acts twice. A precondition recorded as a bare name (journals written before the snapshot existed) says nothing about the bytes or
// version the person saw, so it never authorizes replacing what the account plays from: the account's current choice stays (the moved copy
// stays in history), unless the account already plays from the moved bytes.
const sameCart=(b, cur, crec)=>b===null||b===undefined?!cur:typeof b==='string'?false:!!crec&&cur===b.generation&&crec.gen_id===b.gen_id&&crec.version===b.version&&crec.sha256===b.sha256;
const sameSlot=(b, rec)=>{ const cur=rec&&rec.active?rec.generations.find(x=>x.state===rec.active):null; return b===null||b===undefined?!cur:typeof b==='string'?false:!!cur&&cur.state===b.state&&cur.sha256===b.sha256; };
async function activate(a, id, gk, t, it){
  const e=it.from;
  if(t.kind==='cart'){ const dir=cartDir(gk, t.family), cur=await activeOf(a, dir), crec=cur?await readGen(a, dir, cur, t.family):null;
    if(crec&&crec.sha256===e.sha256) return 'active';
    if(!sameCart(t.before, cur, crec)) return 'kept-account-changed';
    const r=await readGen(a, dir, it.to.generation, t.family); if(!r) fail(T('player.saves.move.copy_missing'), 'verify');
    if(r.sha256===e.sha256){ const ptr=enc({schema:SCHEMA.active, generation:r.generation, updated:now()}); await admit(a, u=>({files:u.size.has(dir+'active.json')?0:1, bytes:ptr.length-(u.size.get(dir+'active.json')||0)})); await a.put(dir+'active.json', ptr); return 'active'; }
    // the account keeps these bytes beside a generation of its own (same generation ID, other bytes): chosen, they become a generation of
    // their own, as Play From This Save does with a kept copy; the generation and the copy stay as they are
    const h=r.held.find(x=>x.sha256===e.sha256), hb=h?await a.get(dir+h.file):null;
    if(!hb||(await sha256(hb))!==e.sha256) fail(T('player.saves.move.verify_failed'), 'verify');
    await addGeneration(a, gk, t.family, hb, {id, layout:e.layout, build:e.build, source:{kind:'guest-move', from:{generation:r.generation, held:h.held}}, activate:true}); return 'active'; }
  const base=`${GAMES}${gk}/builds/${t.build}/`, rp=base+t.slot+'.json', rec=await readSlot(a, base, t.build, t.slot); if(!rec) return 'missing';
  const curE=rec.active?rec.generations.find(x=>x.state===rec.active):null; if(curE&&curE.sha256===e.sha256) return 'active'; if(!sameSlot(t.before, rec)) return 'kept-account-changed';
  const next=enc(Object.assign({}, rec, {active:it.to.state, updated:now()})); await admit(a, u=>({files:0, bytes:next.length-(u.size.get(rp)||0)})); await a.put(rp, next); return 'active'; }
// a moved Guest entry, deleted only when its account copy reads back and the Guest entry is still exactly what was moved
async function deleteItem(g, a, gk, it, j){
  const e=it.from;
  if(e.kind!=='note'&&!(await findCopy(a, gk, e, true))) fail('An account copy is not readable now, so its guest entry was kept.', 'verify');
  if(e.kind==='cart'){ const dir=cartDir(gk, e.family), rp=dir+e.generation+'.json', rb=await g.get(rp); if(!rb) return 'gone';
    const r=json(rb); if(!isObj(r)||r.gen_id!==e.gen_id||r.sha256!==e.sha256||r.held.length!==e.held.length||r.held.some((h, i)=>h.sha256!==e.held[i].sha256)) return 'kept-newer';
    const own=(await g.list()).filter(p=>p.startsWith(dir+e.generation+'.')&&p!==rp);
    if((await activeOf(g, dir))===e.generation) await g.del(dir+'active.json');
    await g.del(rp); for(const p of own) await g.del(p); return 'yes'; }
  const base=`${GAMES}${gk}/builds/${e.build}/`;
  if(e.kind==='state'){ const rp=base+e.slot+'.json', rec=await readSlot(g, base, e.build, e.slot); const x=rec&&rec.generations.find(y=>y.state===e.state);
    if(!x) return 'gone'; if(x.sha256!==e.sha256) return 'kept-newer';
    const rest=rec.generations.filter(y=>y.state!==e.state);
    if(rest.length){ await g.put(rp, enc(Object.assign({}, rec, {generations:rest, active:rec.active===e.state?null:rec.active, updated:now()}))); } else await g.del(rp);
    await g.del(base+e.file); return 'yes'; }
  const p=base+e.name, b=await g.get(p); if(!b) return 'gone'; if((await sha256(b))!==e.sha256) return 'kept-newer';
  if(e.kind==='note'){ if(!it.to||!it.to.same) return 'not-moved';   // the account kept its own note: this one stays
    const states=(await g.list()).some(q=>q.startsWith(base)&&/^(slot[1-4]|continue)\.json$/.test(q.slice(base.length))); if(states) return 'kept-with-states'; }
  await g.del(p); return 'yes'; }
// an unfinished move into this account: its stage, for the screens ('copying'/'copied'/'verified': not finished, nothing deleted yet;
// 'finished'/'deleting': the account's copies passed verification, some Guest entries were not deleted yet)
async function moveOpen(guestStore, id, steamId){ checkIdentity(id); accountEdition(steamId); const g=S(guestStore); if(!(await moveRoot(g, id, 'guest', {mayBeEmpty:true}))) return null;
  const j=(await moveJournals(g)).find(x=>x.account===steamId&&x.state!=='done'&&x.state!=='abandoned'); return j?{id:j.id, state:j.state, verified:MOVED_STATES.includes(j.state), journal:j}:null; }

return {BUNDLE, BUNDLE_V1, SaveError, LIMITS, STORE_LIMITS, reserveOf, gameKey, familyKey, bindRoot, adoptLegacy, cartDecision, session, describe, exportBundle, importBundle, transfer,
  moveScan, movePlan, moveRun, moveOpen, offerState, offerSet,
  useCart, useHeld, useState, removeCart, removeHeld, removeState, screenRemovals, prefGet, prefSet, usage, catchUp, openLibraryGame, LIBRARY, consoleAdd, consoleKeep, cartState, zipRead, zipWrite, crc32, sha256, stateCheck};
});
