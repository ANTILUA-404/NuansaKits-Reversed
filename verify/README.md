# Verification harness

Differential checks between the rebuilt app and the original artifact.

## Prerequisites

* Windows 10/11, .NET 8, WebView2 Runtime
* The original binary at `D:\REVERSE\NuansaKits\nuansakits.exe` (for the asset checks only)
* Node.js 20+ (used by the CDP drivers; override path with `$env:NK_NODE` if needed)

## 1. Byte-level asset parity

```
python verify/check_assets.py
```

Re-hashes every file listed in `spec/recovered-manifest.json` against the copy in
`app/`, re-checks the 47-entry Tauri asset table (`spec/tauri-asset-table.json`:
offset, compressed length, Brotli round-trip, SHA-256), and re-hashes the 33
hand-recovered scripts/templates listed in `spec/recovered-extra.json`.

Expected: `121/121`, `47/47`, `33/33`.

## 2. Bundle integrity and IPC surface

```
node verify/check_bundle.mjs
```

* Both main modules parse as ES modules (`vm.SourceTextModule`).
* `app/bridge/nk-convert.js` parses as a module; `nk-hook.js` passes `vm.Script`.
* Every app command (`109`) and every plugin command (`85`) the bundle invokes
  through `G()`/`S()` has a handler entry in `host/Commands.cs` (198 total).
* The `G()` preview contract is intact.
* All 12 recovered Luau scripts are present, readable, and keep their
  placeholder tokens (`__MODE__`, `__PATH__`, `__MAP__`, `__PAYLOAD__`, ...).
* Recovered tools, bridge files, rigs, workspace seeds, drag-region init, and the
  bridge-rig prompt are present.
* `index.html` loads the module bundle and stylesheet.
* 11 prompt/script slices in `extracted/prompts/`.
* No `TODO`/`FIXME`/`NotImplementedException` in `host/`.

Expected: `21/21 passed`.

## 3. Runtime IPC parity

```
verify/run_ui_trace.ps1
```

Launches the clone (`--dev-local`, remote debugging on port 9333), drives it over
CDP, and asserts:

1. `window.__TAURI_INTERNALS__` exists before the bundle runs.
2. The React shell renders; home text is visible.
3. `settings_path`, `get_settings` (40 keys), `skills_list` (56 built-ins
   starting `nk-advisor`), `rigs_list` (`r15:true,r6:true`), `threads_list`,
   `setup_check` item ids.
4. Window plugin getters, image plugin RGBA round trip, resource close.
5. Event plugin `listen`/`emit` delivers `{event, id, payload}` per listener, and
   `transformCallback(fn, true)` auto-unregisters after one event.
6. Boot command order captured from the IPC log: `account_status` before
   `get_settings` before `skills_list` before `threads_list` before `agent_start`.

Expected: `14/14 passed`.

## 4. Agent runtime parity

```
verify/run_agent_trace.ps1
```

Points the clone at `verify/mock_acp_agent.mjs` through the custom-agent
setting (real settings.json backed up and restored around the run), then asserts:

1. `agent_start` reports the mock agent and `loadSession`.
2. `agent_new_session` + `agent_prompt` run a real ACP `session/prompt` and
   return `stopReason`.
3. `agent://update` events forward `agent_message_chunk` and
   `agent_thought_chunk` payloads.
4. `agent://permission` arrives with `key`, `toolCall` and `options`.
5. `agent_permission` answers the pending request and the prompt completes.
6. `agent_stop` tears the agent down.

Expected: `6/6 passed`.

## 5. Settings schema parity

```
python verify/check_settings.py
```

Compares the clone's written `settings.json` against the canonical schema:
same 40-key set, types, defaults, UTF-8 without BOM, LF newlines.

Expected: `40/40 keys match`.

## 6. CLI flags

```
host\bin\Release\net8.0-windows\nuansakits.exe --version
host\bin\Release\net8.0-windows\nuansakits.exe --attach-obj
host\bin\Release\net8.0-windows\nuansakits.exe --api-smoke
host\bin\Release\net8.0-windows\nuansakits.exe --mcp-tools
```

Expected: `nuansakits 0.2.36` (exit 0) and the four exact usage strings from the
original string table (exit 1).

## Result of the last run

```
check_assets.py      121/121 manifest, 47/47 asset table, 33/33 extra
check_bundle.mjs     21/21 passed
run_ui_trace.ps1     14/14 passed
run_agent_trace.ps1  6/6 passed
check_settings.py    40/40 keys match
```

See `verify/RESULTS.md` for captured console output.
