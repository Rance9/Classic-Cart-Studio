/* Where Steam may be, by the sources themselves, node --test:
 *   - No Steamworks code, symbol, header or library in the game player, its core, the browser and page scripts, the package checker or
 *     the Windows host (the host only starts the helper and reads its neutral lines).
 *   - The helper (tools/steam-helper) touches no file of the game's saves: no file calls at all, apart from reading and writing its own
 *     standard input and output (the pipes its parent holds); no save, app-data or path names.
 *   - CCS_STEAM_SCAN_DIR (optional): a built app's folder; every file outside resources\steam is searched for Steamworks names.
 * Copyright (C) 2026 Rance9, GPL-3.0-or-later. */
'use strict';
const test = require('node:test'), assert = require('node:assert');
const fs = require('fs'), path = require('path');
const REPO = path.resolve(__dirname, '..', '..', '..');
const SDK = /steam_api|SteamAPI_|\bISteam[A-Z]\w*|steam\/steam_api|steamworks_sdk|libsteam|steamclient/i;

function files(dir, keep) { const out = []; (function walk(d) { for (const n of fs.readdirSync(d)) { const p = path.join(d, n), st = fs.lstatSync(p); if (st.isDirectory()) walk(p); else if (keep(p)) out.push(p); } })(dir); return out; }
const text = /\.(c|h|cc|cpp|js|mjs|html|css|json|py|sh|ps1|rc|txt|md)$/i;

test('no Steamworks in the player, its core, the browser and page scripts, the package checker or the host', () => {
  const roots = [path.join(REPO, 'tools', 'player'), path.join(REPO, 'tools', 'game-app', 'host'), path.join(REPO, 'tools', 'game-app', 'package')];
  const list = roots.flatMap(r => files(r, p => text.test(p)));
  for (const f of ['ccs-play.js', 'ccs-play-ui.js', 'ccs-play.css', 'ccs-saves.js']) list.push(path.join(REPO, 'tools', 'rom-pipeline', 'studio', f));
  list.push(path.join(REPO, 'tools', 'publish', 'player_bundle.py'));   // (build_game_app.py names steam_api64.dll: it copies it into resources\steam only)
  assert.ok(list.length > 50, 'the sources were found');
  const hits = list.filter(f => SDK.test(fs.readFileSync(f, 'latin1'))).map(f => path.relative(REPO, f));
  assert.deepStrictEqual(hits, []);
});
test('the helper calls no file function except on its own standard input and output, and names no save or app-data place', () => {
  const dir = path.join(REPO, 'tools', 'steam-helper', 'src');
  for (const n of ['helper.c', 'backend.h', 'backend_steam.cpp']) {
    const src = fs.readFileSync(path.join(dir, n), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '').replace(/\/\/.*$/gm, '');   // code only, not comments
    assert.doesNotMatch(src, /\b(CreateFile\w*|OpenFile|fopen|_wfopen|freopen|_open|_wopen|DeleteFile\w*|MoveFile\w*|CopyFile\w*|ReplaceFile\w*|FindFirstFile\w*|CreateDirectory\w*|RemoveDirectory\w*|GetTempPath\w*|GetTempFileName\w*|SHGetKnownFolderPath|SHGetFolderPath\w*|ExpandEnvironmentStrings\w*|CreateNamedPipe\w*|socket|bind)\s*\(/, n);
    assert.doesNotMatch(src, /AppData|LOCALAPPDATA|APPDATA|USERPROFILE|\/data\/|\.sav\b|\.ccsstate|saves/i, n);
    for (const m of src.matchAll(/\b(ReadFile|WriteFile)\s*\(\s*(\w+)/g)) assert.ok(m[2] === 'hin' || m[2] === 'hout', `${n}: ${m[1]} only on the parent's pipes, not ${m[2]}`);
  }
  // the Steamworks backend names no file and hands Steam none: a bundled Action Manifest is loaded by Steam itself (the game's Steam Input
  // setting). It looks the action set and every action up, and counts Steam Input as ready only when none of them is 0
  const steam = fs.readFileSync(path.join(dir, 'backend_steam.cpp'), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '').replace(/\/\/.*$/gm, '');
  assert.deepStrictEqual([...steam.matchAll(/L"([^"]+\.[a-z]+)"/g)].map(m => m[1]), []);
  assert.doesNotMatch(steam, /SetInputActionManifestFilePath|GetModuleFileName/);
  assert.match(steam, /GetActionSetHandle\(input, "ccs_play"\); if \(!s\) return;/);
  assert.match(steam, /GetDigitalActionHandle\(input, action_name\[i\]\); if \(!h\[i\]\) return;/);
  assert.match(steam, /if \(!input \|\| !resolved\) return 0;/, 'no controllers before every action resolved');
});
test('a built app carries Steamworks only in resources\\steam (CCS_STEAM_SCAN_DIR)', {skip: process.env.CCS_STEAM_SCAN_DIR ? false : 'CCS_STEAM_SCAN_DIR names no built app'}, () => {
  const root = process.env.CCS_STEAM_SCAN_DIR, steam = path.join(root, 'resources', 'steam') + path.sep;
  const ours = files(root, p => !p.startsWith(steam) && /\.(js|html|json|wasm|css|ccsf|txt)$/i.test(p) && !/[\\/]locales[\\/]/.test(p));
  assert.ok(ours.some(p => p.endsWith('ccs-player.wasm')), 'the player was found');
  const hits = ours.filter(f => SDK.test(fs.readFileSync(f, 'latin1'))).map(f => path.relative(root, f));
  assert.deepStrictEqual(hits, []);
});
test('every host file main.js loads is one the app build copies', () => {
  const main = fs.readFileSync(path.join(REPO, 'tools', 'game-app', 'host', 'electron', 'main.js'), 'utf8');
  const build = fs.readFileSync(path.join(REPO, 'tools', 'game-app', 'build_game_app.py'), 'utf8');
  const needed = [...new Set([...main.matchAll(/require\('\.\/([\w.-]+\.js)'\)/g)].map(m => m[1]))];
  assert.ok(needed.includes('steam-link.js') && needed.includes('save-store.js'), needed.join());
  const copied = (/for f in \(([^)]*)\): shutil\.copy2\(os\.path\.join\(HERE, "host", "electron", f\), app\)/.exec(build) || [])[1] || '';
  for (const f of needed) assert.ok(copied.includes('"' + f + '"'), f + ' is not copied into the app');
});
