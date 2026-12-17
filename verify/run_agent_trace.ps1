param(
    [int]$Port = 9333
)
# Agent runtime parity: points the clone at verify/mock_acp_agent.mjs through the
# custom-agent setting, drives start -> new session -> prompt end-to-end over CDP,
# and asserts streamed updates + the bidirectional permission round trip.
$ErrorActionPreference = 'Stop'

$node = "D:\REVERSE\rea-runtime\node-v24.22.1-win-x64\node.exe"
if (-not (Test-Path $node)) { $node = "node" }

$exe = Join-Path $PSScriptRoot "..\host\bin\Release\net8.0-windows\nuansakits.exe"
$mock = Join-Path $PSScriptRoot "mock_acp_agent.mjs"
$settingsDir = Join-Path $env:APPDATA "dev.nuansakits.ade"
$settingsPath = Join-Path $settingsDir "settings.json"

Get-Process nuansakits -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep 2

# Preserve whatever the user had, then set the mock agent.
$backup = Join-Path $env:TEMP "nk-settings-agent-backup.json"
if (Test-Path $settingsPath) { Copy-Item $settingsPath $backup -Force }

$json = Get-Content $settingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
$json.agent = 'custom'
$json.customAgentCommand = $node
$json.customAgentArgs = '"' + $mock + '"'
$json.permissionMode = 'ask'
$json | ConvertTo-Json -Depth 8 | Set-Content $settingsPath -Encoding UTF8

$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS = "--remote-debugging-port=$Port"
$env:NK_DEV_LOCAL = "1"
$proc = Start-Process -FilePath $exe -PassThru
try {
    Start-Sleep 12
    $raw = (Invoke-WebRequest "http://127.0.0.1:$Port/json" -UseBasicParsing -TimeoutSec 10).Content
    $ws = ($raw | ConvertFrom-Json | Where-Object { $_.type -eq 'page' } | Select-Object -First 1).webSocketDebuggerUrl

    $driver = Join-Path $env:TEMP "nk_agent_driver.mjs"
    @'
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

  const started = await ev(`window.__TAURI_INTERNALS__.invoke('agent_start').then(s => JSON.stringify(s)).catch(e => 'ERR ' + JSON.stringify(e))`);
  assert('agent_start', String(started).includes('Mock ACP') && String(started).includes('loadSession'), started);

  // Install listeners through the same event plugin the bundle uses, and collect
  // agent://update / agent://permission payloads for assertions.
  const prompted = await ev(`(async () => {
    const I = window.__TAURI_INTERNALS__;
    window.__NK_EVENTS__ = [];
    window.__NK_PERM__ = null;
    window.__NK_PERM_WAITER__ = null;
    const realInvoke = I.invoke;
    const handler = I.transformCallback((event) => {
      if (event.event === 'agent://update' || event.event === 'agent://permission') window.__NK_EVENTS__.push(event);
      if (event.event === 'agent://permission') { window.__NK_PERM__ = event.payload; if (window.__NK_PERM_WAITER__) { window.__NK_PERM_WAITER__(event.payload); window.__NK_PERM_WAITER__ = null; } }
    });
    await I.invoke('plugin:event|listen', { event: 'agent://update', handler });
    await I.invoke('plugin:event|listen', { event: 'agent://permission', handler });
    await I.invoke('plugin:event|listen', { event: 'agent://permission-auto', handler });
    const session = await I.invoke('agent_new_session', { threadId: '' });
    const r = await I.invoke('agent_prompt', { sessionId: session.sessionId, threadId: '', text: 'build a coin pickup', verify: true, skills: [], images: [], recap: null, files: [], studioId: null, studioName: null, recall: false });
    return JSON.stringify({ session, r });
  })()`);
  assert('agent_new_session + agent_prompt', String(prompted).includes('stopReason') && String(prompted).includes('mock-'), prompted.slice(0, 400));

  await new Promise(r => setTimeout(r, 1200));
  const events = await ev(`JSON.stringify(window.__NK_EVENTS__.map(e => ({ event: e.event, update: e.payload?.update?.sessionUpdate, text: e.payload?.update?.content?.text, call: e.payload?.toolCall, key: e.payload?.key })))`);
  assert('streamed updates forwarded', String(events).includes('agent_message_chunk') && String(events).includes('NK-MOCK-OK') && String(events).includes('agent_thought_chunk'), events.slice(0, 300));
  assert('permission forwarded with key + options', String(events).includes('agent://permission') && String(events).includes('execute_luau') && String(events).includes('perm-'), events.slice(0, 500));

  const perm = await ev(`(async () => {
    const p = window.__NK_PERM__;
    if (!p) return 'no permission payload';
    await window.__TAURI_INTERNALS__.invoke('agent_permission', { key: p.key, optionId: 'allow_once' });
    return 'answered ' + p.key;
  })()`);
  assert('agent_permission answered', String(perm).startsWith('answered '), perm);
  await new Promise(r => setTimeout(r, 500));

  const stopped = await ev(`window.__TAURI_INTERNALS__.invoke('agent_stop').then(() => 'stopped').catch(e => 'ERR ' + String(e))`);
  assert('agent_stop', stopped === 'stopped', stopped);

  console.log('__NK_RESULTS__' + JSON.stringify(results));
  ws.close();
  process.exit(results.every(r => r.ok) ? 0 : 1);
};
setTimeout(() => { console.log('timeout'); process.exit(1); }, 60000);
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
    Write-Output ("run_agent_trace.ps1: " + ($results.Count - $failed) + "/" + $results.Count + " passed")
    if ($failed -gt 0) { exit 1 }
} finally {
    Get-Process nuansakits -ErrorAction SilentlyContinue | Stop-Process -Force
    if (Test-Path $backup) { Copy-Item $backup $settingsPath -Force }
}
