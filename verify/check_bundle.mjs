#!/usr/bin/env node
// Bundle integrity + IPC surface checks. Runs on plain Node 20+.
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.join(here, '..');

// vm.SourceTextModule needs the flag; re-exec ourselves once with it enabled so
// callers can just run `node verify/check_bundle.mjs`.
if (typeof vm.SourceTextModule !== 'function') {
  const r = spawnSync(process.execPath, ['--experimental-vm-modules', ...process.argv.slice(1)], { stdio: 'inherit' });
  process.exit(r.status ?? 1);
}

const app = path.join(repo, 'app');
const checks = [];
const check = (name, ok, detail = '') => checks.push({ name, ok: !!ok, detail });

const bundlePath = path.join(app, 'assets', 'index-By9nNiUQ.js');
const bundle = fs.readFileSync(bundlePath, 'utf8');

// 1. Main bundle parses as an ES module
try {
  const mod = new vm.SourceTextModule(bundle, { identifier: 'index-By9nNiUQ.js' });
  check('index-By9nNiUQ.js parses as ES module', !!mod);
} catch (e) {
  check('index-By9nNiUQ.js parses as ES module', false, e.message);
}

// 2. Webview helper parses as an ES module
try {
  const helper = fs.readFileSync(path.join(app, 'assets', 'webview-B2UfkkNv.js'), 'utf8');
  new vm.SourceTextModule(helper, { identifier: 'webview-B2UfkkNv.js' });
  check('webview-B2UfkkNv.js parses as ES module', true);
} catch (e) {
  check('webview-B2UfkkNv.js parses as ES module', false, e.message);
}

// 3. Bridge JS
try {
  const hook = fs.readFileSync(path.join(app, 'bridge', 'nk-hook.js'), 'utf8');
  new vm.Script(hook, { filename: 'nk-hook.js' });
  check('nk-hook.js parses', true);
} catch (e) {
  check('nk-hook.js parses', false, e.message);
}
try {
  const convert = fs.readFileSync(path.join(app, 'bridge', 'nk-convert.js'), 'utf8');
  new vm.SourceTextModule(convert, { identifier: 'nk-convert.js' });
  check('nk-convert.js parses as ES module', true);
} catch (e) {
  check('nk-convert.js parses as ES module', false, e.message);
}

// 4. Command surfaces: everything the bundle invokes must have a handler in the host
const bundleInvokes = new Set();
for (const m of bundle.matchAll(/\b[GS]\(`([a-z0-9_:|]+)`/g)) bundleInvokes.add(m[1]);
const bundleApp = [...bundleInvokes].filter((c) => !c.startsWith('plugin:')).sort();
const bundlePlugin = [...bundleInvokes].filter((c) => c.startsWith('plugin:')).sort();
const commandsCs = fs.readFileSync(path.join(repo, 'host', 'Commands.cs'), 'utf8');
const table = new Set([...commandsCs.matchAll(/\["([^"]+)"\]\s*=\s*\(/g)].map((m) => m[1]));
const missingApp = bundleApp.filter((c) => !table.has(c));
const missingPlugin = bundlePlugin.filter((c) => !table.has(c));
check(`bundle app commands handled (${bundleApp.length})`, missingApp.length === 0, missingApp.join(', '));
check(`bundle plugin commands handled (${bundlePlugin.length})`, missingPlugin.length === 0, missingPlugin.join(', '));
check(`command table total (${table.size})`, table.size >= 190, String(table.size));

// 5. The G() preview contract (browser fallback) is still intact
const contractIdx = bundle.indexOf('function G(e,t){if(Ai)');
check('G() preview contract present', contractIdx > 0, 'offset ' + contractIdx);

// 6. Recovered tool scripts and workspace templates
const luauDir = path.join(app, 'tools');
const luauFiles = fs.readdirSync(luauDir).filter((f) => f.endsWith('.luau')).sort();
let luauOk = 0;
for (const file of luauFiles) {
  const text = fs.readFileSync(path.join(luauDir, file), 'utf8');
  if (text.length > 100 && !text.includes('\ufffd')) luauOk++;
}
check(`luau scripts clean and readable (${luauOk}/${luauFiles.length})`, luauOk === luauFiles.length && luauFiles.length >= 12, luauFiles.join(', '));
const requiredScripts = [
  'scan_animations.luau', 'apply_animations.luau', 'checkpoint.luau', 'rig_capture.luau',
  'ui_style_scan.luau', 'avatar_candidates.luau', 'avatar_export_parts.luau', 'avatar_export_mesh.luau',
  'checkpoint_index.luau', 'checkpoint_fetch.luau', 'checkpoint_lib.luau', 'import_animation.luau',
];
const missingScripts = requiredScripts.filter((f) => !luauFiles.includes(f));
check('recovered Studio scripts present', missingScripts.length === 0, missingScripts.join(', '));
const placeholderChecks = [
  ['rig_capture.luau', ['__MODE__', '__LABEL__', '__PATH__']],
  ['avatar_export_parts.luau', ['__PATH__']],
  ['avatar_export_mesh.luau', ['__PATH__', '__INDEX__']],
  ['apply_animations.luau', ['__MAP__']],
  ['checkpoint.luau', ['__PAYLOAD__']],
];
let phOk = true;
const phBad = [];
for (const [file, toks] of placeholderChecks) {
  const text = fs.readFileSync(path.join(luauDir, file), 'utf8');
  for (const tok of toks) if (!text.includes(tok)) { phOk = false; phBad.push(`${file}:${tok}`); }
}
check('luau placeholder tokens intact', phOk, phBad.join(', '));
for (const [rel, names] of [
  ['tools', ['nk_roblox.py', 'wave_r15.rbxanim.json', 'wave_r6.rbxanim.json']],
  ['bridge', ['nk-convert.js', 'nk-hook.js', 'nk-auto-hook.js', 'rig.luau', 'nkvfx.luau']],
  ['rigs', ['R15.json', 'R6.json']],
  ['seeds/rigs', ['seed_r15.json', 'seed_r6.json']],
  ['init', ['tauri-drag-region.js']],
]) {
  const bad = names.filter((n) => !fs.existsSync(path.join(app, rel, n)));
  check(`recovered files present in app/${rel} (${names.length})`, bad.length === 0, bad.join(', '));
}
const prompt = fs.readFileSync(path.join(app, 'prompts', 'bridge-rig.luau'), 'utf8');
check('bridge-rig prompt contains rig + NKVfx', prompt.includes('NKVfx') && prompt.includes('__RIG_JSON__') && prompt.includes('__MOVES_JSON__') && prompt.includes('__REQ__'));

// 7. HTML/CSS presence
const html = fs.readFileSync(path.join(app, 'index.html'), 'utf8');
check('index.html loads module bundle', html.includes('index-By9nNiUQ.js'));
check('index.html loads stylesheet', html.includes('index-DnG6UmNa.css'));

// 8. Prompt fragments present and non-empty
const promptsDir = path.join(repo, 'extracted', 'prompts');
const blocks = fs.existsSync(promptsDir)
  ? fs.readdirSync(promptsDir).filter((f) => f.startsWith('block-') && f.endsWith('.txt')).length
  : 0;
check(`prompt fragments present (${blocks})`, blocks === 11);

// 9. Host source has no unrecovered placeholder or todo markers
const hostFiles = fs.readdirSync(path.join(repo, 'host')).filter((f) => f.endsWith('.cs'));
const hostText = hostFiles.map((f) => fs.readFileSync(path.join(repo, 'host', f), 'utf8')).join('\n');
check('host has no TODO/placeholder markers', !/TODO|FIXME|placeholder|NotImplementedException/.test(hostText));

let failed = 0;
for (const c of checks) {
  console.log(`${c.ok ? 'PASS' : 'FAIL'} ${c.name}${c.detail && !c.ok ? ' - ' + c.detail : ''}`);
  if (!c.ok) failed++;
}
console.log(`check_bundle.mjs: ${checks.length - failed}/${checks.length} passed`);
process.exit(failed ? 1 : 0);
