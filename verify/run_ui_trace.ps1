param(
    [int]$Port = 9333
)
# Runtime IPC parity: drives the clone over CDP, records the boot command sequence
# and asserts the boot contract the React store consumes.
$ErrorActionPreference = 'Stop'
$node = "D:\REVERSE\rea-runtime\node-v24.22.1-win-x64\node.exe"
if (-not (Test-Path $node)) { $node = "node" }

$exe = Join-Path $PSScriptRoot "..\host\bin\Release\net8.0-windows\nuansakits.exe"
if (-not (Test-Path $exe)) {
    Write-Error "Build the host first: dotnet build -c Release (host/)"
    exit 1
}

Get-Process nuansakits -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep 2
$logDir = Join-Path $env:LOCALAPPDATA "dev.nuansakits.ade\logs"
$ipcLog = Join-Path $logDir ("ipc-" + (Get-Date -Format "yyyy-MM-dd") + ".log")
$logStart = if (Test-Path $ipcLog) { (Get-Item $ipcLog).Length } else { 0 }
$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS = "--remote-debugging-port=$Port"
$env:NK_DEV_LOCAL = "1"
$proc = Start-Process -FilePath $exe -PassThru
try {
    Start-Sleep 12
    $raw = (Invoke-WebRequest "http://127.0.0.1:$Port/json" -UseBasicParsing -TimeoutSec 10).Content
    $ws = ($raw | ConvertFrom-Json | Where-Object { $_.type -eq 'page' } | Select-Object -First 1).webSocketDebuggerUrl
    if (-not $ws) { throw "No page target" }

    $driver = Join-Path $env:TEMP "nk_trace_driver.mjs"
    @'
import fs from 'node:fs';

const [wsUrl] = process.argv.slice(2);
const ws = new WebSocket(wsUrl);
let id = 1;
const pending = new Map();
const send = (method, params = {}) => new Promise((resolve) => {
  const i = id++;
  pending.set(i, resolve);
  ws.send(JSON.stringify({ id: i, method, params }));
});
ws.onmessage = (e) => {
  const m = JSON.parse(e.data);
  if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id); }
};
ws.onopen = async () => {
  await send('Runtime.enable');
  const ev = async (expr) => {
    const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
    if (r.result?.exceptionDetails) return 'EXC ' + (r.result.exceptionDetails.exception?.description ?? r.result.exceptionDetails.text);
    return r.result?.result?.value;
  };
  const results = [];
  const assert = (name, cond, detail = '') => results.push({ name, ok: !!cond, detail: String(detail) });

  const internals = await ev(`Object.keys(window.__TAURI_INTERNALS__).slice(0,5).join(',')`);
  assert('shim installed', typeof internals === 'string' && internals.includes('invoke'), internals);

  await new Promise(r => setTimeout(r, 3000));
  const dom = await ev(`document.getElementById('root').innerHTML.length`);
  assert('React shell rendered', Number(dom) > 5000, dom);

  const bodyText = await ev(`document.body.innerText.slice(0, 400)`);
  assert('shell text', String(bodyText).includes('What are we building?'), String(bodyText).slice(0, 120));

  const settings = await ev(`window.__TAURI_INTERNALS__.invoke('settings_path')`);
  assert('settings_path', /settings\.json$/.test(String(settings)), settings);

  const settingsKeys = await ev(`window.__TAURI_INTERNALS__.invoke('get_settings').then(s => Object.keys(s).length + '|' + typeof s.theme)`);
  assert('get_settings 40-key object', settingsKeys === '40|string', settingsKeys);

  const skills = await ev(`window.__TAURI_INTERNALS__.invoke('skills_list').then(s => s.length + '|' + s[0].id + '|' + s.every(x => x.builtin && x.enabled))`);
  assert('skills_list', String(skills).startsWith('56|nk-advisor|') || String(skills).startsWith('50|nk-advisor|'), skills);

  const rigs = await ev(`window.__TAURI_INTERNALS__.invoke('rigs_list').then(s => s.map(r => r.id + ':' + r.builtin).join(','))`);
  assert('rigs_list', rigs === 'r15:true,r6:true', rigs);

  const threads = await ev(`window.__TAURI_INTERNALS__.invoke('threads_list').then(s => JSON.stringify(s))`);
  assert('threads_list', typeof threads === 'string' && threads.startsWith('['), threads);

  const setup = await ev(`window.__TAURI_INTERNALS__.invoke('setup_check').then(s => JSON.stringify(s.items.map(i => i.id)))`);
  assert('setup_check ids', String(setup).includes('studio') && String(setup).includes('node'), setup);

  // Plugin surface sanity checks (window getters, image RGBA round trip)
  const win = await ev(`(async()=>{ const i=window.__TAURI_INTERNALS__.invoke; const r=await Promise.all([i('plugin:window|is_decorated'),i('plugin:window|is_resizable'),i('plugin:window|is_visible'),i('plugin:window|inner_size'),i('plugin:window|title'),i('plugin:window|is_maximized')]); return JSON.stringify(r); })()`);
  assert('window plugin getters', String(win).includes('"width"') && String(win).includes('NuansaKits'), win);

  const img = await ev(`(async()=>{ const i=window.__TAURI_INTERNALS__.invoke; const rid=await i('plugin:image|new',{rgba:[1,2,3,4,5,6,7,8],width:2,height:1}); const size=await i('plugin:image|size',{rid}); const rgba=await i('plugin:image|rgba',{rid}); await i('plugin:resources|close',{rid}); return JSON.stringify({size,rgba}); })()`);
  assert('image plugin rgba round trip', String(img).includes('"width":2') && String(img).includes('1,2,3,4'), img);

  // Event delivery: listen -> emit -> receive per-listener {event,id,payload}; once() unregisters itself
  const evt = await ev(`(async()=>{ const I=window.__TAURI_INTERNALS__; const got=[]; const onceGot=[];
    const h1=I.transformCallback((e)=>got.push(e));
    const h2=I.transformCallback((e)=>onceGot.push(e), true);
    await I.invoke('plugin:event|listen',{event:'nk://test',handler:h1});
    await I.invoke('plugin:event|listen',{event:'nk://test-once',handler:h2});
    await I.invoke('plugin:event|emit',{event:'nk://test',payload:{hello:42}});
    await I.invoke('plugin:event|emit',{event:'nk://test-once',payload:1});
    await I.invoke('plugin:event|emit',{event:'nk://test-once',payload:2});
    await new Promise(r=>setTimeout(r,300));
    return JSON.stringify({got, onceGot, h1}); })()`);
  assert('event listen/emit delivers per-listener payload', String(evt).includes('"hello":42') && String(evt).includes('"event":"nk://test"'), evt);
  assert('event once() auto-unregisters', String(evt).includes('"onceGot":[{"event":"nk://test-once"') && !String(evt).includes('"payload":2'), evt);

  console.log('__NK_RESULTS__' + JSON.stringify(results));
  ws.close();
  process.exit(results.every(r => r.ok) ? 0 : 1);
};
setTimeout(() => { console.log('timeout'); process.exit(1); }, 25000);
'@ | Set-Content -Path $driver -Encoding UTF8

    $out = & $node $driver $ws 2>&1 | Out-String
    $line = ($out -split "`n" | Where-Object { $_ -like '__NK_RESULTS__*' } | Select-Object -First 1)
    if (-not $line) { Write-Output $out; throw "no results from driver" }
    $results = ($line.Substring('__NK_RESULTS__'.Length) | ConvertFrom-Json)
    $failed = 0
    foreach ($r in $results) {
        if ($r.ok) { Write-Output ("PASS " + $r.name) }
        else { Write-Output ("FAIL " + $r.name + " - " + $r.detail); $failed++ }
    }

    # Boot command sequence from the IPC log written during this launch
    $boot = @()
    if (Test-Path $ipcLog) {
        $fs = [IO.File]::Open($ipcLog, 'Open', 'Read', 'ReadWrite')
        try {
            $fs.Seek($logStart, 'Begin') | Out-Null
            $reader = New-Object IO.StreamReader($fs)
            $text = $reader.ReadToEnd()
        } finally { $fs.Close() }
        $seen = @{}
        foreach ($m in [regex]::Matches($text, 'recv invoke (\S+)')) {
            $c = $m.Groups[1].Value
            if (-not $seen.ContainsKey($c)) { $seen[$c] = $true; $boot += $c }
        }
    }
    $expected = @('account_status','setup_check','get_settings','skills_list','threads_list','studio_connect','agent_start','plugin:window|is_maximized','voice_status','discord_presence','checkpoint_list')
    $filtered = $boot | Where-Object { $_ -in $expected }
    $bootOk = ($filtered.Count -ge 8) -and ($boot -contains 'account_status') -and ($boot -contains 'setup_check') -and ($boot -contains 'get_settings') -and ($boot -contains 'skills_list') -and ($boot -contains 'threads_list') -and ($boot -contains 'agent_start') -and ($boot.IndexOf('account_status') -lt $boot.IndexOf('get_settings')) -and ($boot.IndexOf('get_settings') -lt $boot.IndexOf('skills_list')) -and ($boot.IndexOf('skills_list') -lt $boot.IndexOf('threads_list')) -and ($boot.IndexOf('threads_list') -lt $boot.IndexOf('agent_start'))
    if ($bootOk) { Write-Output "PASS boot command sequence" } else { Write-Output ("FAIL boot command sequence - " + ($boot -join ', ')); $failed++ }
    Write-Output ("boot commands: " + ($boot -join ' '))

    $total = $results.Count + 1
    Write-Output ("run_ui_trace.ps1: " + ($total - $failed) + "/" + $total + " passed")
    if ($failed -gt 0) { exit 1 }
} finally {
    Get-Process nuansakits -ErrorAction SilentlyContinue | Stop-Process -Force
}
