# Architecture

## Frozen evidence (extracted from `nuansakits.exe`, never modified)

| Item | Value |
|---|---|
| Binary | `D:\REVERSE\NuansaKits\nuansakits.exe` |
| Size | 16,615,424 bytes |
| SHA-256 | `fc2ab8ec7d62caf9d6f4357f6f3ca89dddf43b2fa3b862445791b75e9bc1cfa4` |
| Format | PE32+ / AMD64 |
| Framework | Rust + Tauri 2.12.5, product `NuansaKits 0.2.36` (Nuansa Studio, 2026) |
| Entry RVA | `0x00A81F08` |
| Crate root | `nuansakits_lib` (`AppState`) |
| Backend modules | 28 (`account`, `accounts`, `agent`, `animxfer`, `assets`, `avatar`, `capture`, `cdbridge`, `checkpoint`, `eyes`, `lib`, `memory`, `native`, `objattach`, `obsidian`, `platform`, `presence`, `providers`, `remote`, `rigs`, `rpc`, `settings`, `shots`, `skillimport`, `skills`, `studio`, `uistyle`, `voice`) |
| Embedded resources | 121 byte-exact files (3.4 MB frontend + 50 embedded skills + bridge + rigs + prompts); 33 extra recovered files |

## The clone's shape vs the original

```
                 original                            clone
  ┌──────────────────────────────────┐   ┌──────────────────────────────────┐
  │  WebView2  ◄─ Tauri IPC ─┐       │   │  WebView2 (same) ◄─ shim ─┐      │
  │  embedded index-*.js/.css │      │   │  identical index-*.js/.css │      │
  ├───────────────────────────┴──────┤   ├────────────────────────────┴──────┤
  │  Rust: nuansakits_lib            │   │  C#: NkHost                      │
  │  109 invoked + 85 plugin handlers  │   │  Commands.cs: same 198 entries    │
  │  AppState: settings + token       │   │  AppState: settings + token       │
  │  plugin:window/event/dialog/...   │   │  Plugins.cs: window/event/dialog  │
  └──────────────────────────────────┘   └──────────────────────────────────┘
```

The whole UI is in `app/assets/index-By9nNiUQ.js`; the backend only supplies data,
files, processes and OS access. Because the frontend is byte-exact, the clone's UI
is pixel-identical to the original by construction (same DOM, same CSS, same
event handlers).

## IPC bridge

`host/TauriShim.cs` is injected with `AddScriptToExecuteOnDocumentCreatedAsync`
before the bundle runs. It defines:

```js
window.__TAURI_INTERNALS__ = {
  invoke(command, args, options) -> Promise<result>
  transformCallback(fn, once) -> callbackId
  convertFileSrc(path, protocol) -> "http://asset.localhost/..."
  metadata: { currentWindow, currentWebview, windows, webviews }
};
window.__TAURI_EVENT_PLUGIN_INTERNALS__ = { unregisterListener(event, eventId) };
window.isTauri === true;
```

Messages are JSON over `window.chrome.webview.postMessage`:

```
→  { type: "invoke", callback: <int>, command: <string>, args: <object> }
←  { type: "invoke-reply", callback: <int>, ok: true, data: <any> }
←  { type: "invoke-reply", callback: <int>, ok: false, error: { code, message } }
←  { type: "tauri://event", event: <string>, id: <int>, payload: <any> }
```

`plugin:event|listen` is short-circuited in the shim: it registers the callback in
`listeners` and returns the callback id, which is exactly what `@tauri-apps/api`'s
`listen()` expects back. `plugin:event|unlisten` removes it. Events emitted by the
host (`agent://update`, `agent://status`, `remote://status`, ...) go through the
same `tauri://event` envelope and reach the React store unchanged.

Because `__TAURI_INTERNALS__` exists at first script execution, the bundle's
`Ai = typeof window < "u" && "__TAURI_INTERNALS__" in window` is `true`, so it calls
the real host for every command instead of the browser-preview mock.

## Module mapping (`src/*.rs` → `host/*.cs`)

| Rust module | C# file | Responsibility |
|---|---|---|
| `lib.rs` / `settings.rs` | `MainForm.cs`, `SettingsStore.cs`, `TauriBridge.cs` | app state, settings.json, window |
| `account.rs` | `Account.cs` | Discord sign-in, Credential Manager, `/api/app/*` |
| `accounts.rs` | `RobloxAssetApi.cs` | Roblox cookie / Open Cloud API keys, groups, upload/download |
| `agent.rs`, `rpc.rs`, `providers.rs` | `Agent.cs`, `AcpClient.cs`, `ApiAgent.cs`, `PromptComposer.cs` | ACP stdio agents, direct API providers, prompt composition |
| `studio.rs` | `Studio.cs` | StudioMCP JSON-RPC bridge |
| `assets.rs` | `Assets.cs`, `SvgPreview.cs` | workspace asset browser, SVG rasterisation |
| `iconset`/`rigs`/`uistyle` | `IconsetsRigsUiStyle.cs` | icon set files, rig catalogue, UI style sampling |
| `avatar.rs`, `objattach.rs` | `Capture.cs` (`Avatar`) | avatar candidates/export/OBJ attach |
| `capture.rs`, `eyes.rs`, `shots.rs` | `Capture.cs` (`Capture`) | Studio / desktop screenshots |
| `animxfer.rs` | `Capture.cs` (`Animation`, `Luau`) | animation scan/transfer/apply |
| `cdbridge.rs` | `Capture.cs` (`CdBridge`) | Claude Design bridge |
| `checkpoint.rs` | `Capture.cs` (`Checkpoints`) | script snapshots, diffs, revert |
| `memory.rs`, `obsidian.rs` | `PromptComposer.cs` | per-place memory, Obsidian vault context |
| `voice.rs` | `Providers.cs` (`Voice`, `AudioCapture`) | WASAPI capture + whisper.cpp |
| `remote.rs` | `Remote.cs` (`Remote`) | SSE relay client (`/api/remote/pc/*`) |
| `presence.rs` | `Remote.cs` (`Presence`) | Discord rich presence |
| `setup` | `Wallet.cs` (`Setup`) | winget/agent/Blender/voice checks and install |
| `updates` | `Wallet.cs` (`Updates`) | `/api/updates/...` + minisign verify |
| `skills.rs`, `skillimport.rs` | `Skills.cs` | embedded + user skills, folder/GitHub import |
| `threads` | `Threads.cs` | thread JSON files |
| `plugin:*` | `Plugins.cs` | window / event / dialog / opener / image / resources |

## On-disk layout (identical to a real install)

```
%APPDATA%\dev.nuansakits.ade\
  settings.json              (40 keys, verified against a real install)
  studio-target.json         (sidecar for selected Studio place; not a settings key)
  threads\<uuid>.json        ({"createdAt","id","items","sessionId","studio","title","updatedAt"})

%LOCALAPPDATA%\dev.nuansakits.ade\
  EBWebView\                 (WebView2 user data dir)
  logs\
  voice\                     (whisper-cli.exe, ggml-base.en.bin)

<workspaceDir> = C:\Users\<you>\Documents\NuansaKits\
  .claude\skills\nk-*        (mirrored 56 embedded skills, verified layout: 25 NuansaKits, 24 Roblox Brain, 7 Blender)
  .nuansakits\
    blender\nk_roblox.py
    rigs\r15.json, r6.json, <captured-id>.json
    studio\import_animation.luau
    places\<place>\ui-style.json, ui-style.md
    memory\*.md
    checkpoints\<thread>\<id>.json
    uploads.json
    skills\<id>\SKILL.md
    attachments\...
  animations\samples\wave_r15.rbxanim.json, wave_r6.rbxanim.json; map-*.json
  imports\<slug>\roblox\parts.glb, rig.json, moves.json, stats.json
  icons\<slug>.icons.json, icons\<slug>\*.svg
  exports\..., models\avatars\<id>.blend/.glb, downloads\..., captures\<stamp>.jpg
```

## Events emitted to the webview

| Event | Payload |
|---|---|
| `agent://update` | `{sessionId, update:{sessionUpdate, ...}}` |
| `agent://status` | `{state, message}` |
| `agent://log` | `{line}` |
| `agent://permission` | `{sessionId, key, toolCall, options}` |
| `agent://permission-auto` | `{sessionId, toolCall}` |
| `studio://status` | `{connected, target}` |
| `checkpoint://created` | `{id, threadId, added, modified, deleted, additions, deletions}` |
| `eyes://capture` | `{threadId, source, path, caption}` |
| `anim://progress` | `{done, total}` |
| `voice://install` | `{stage, done, total}` |
| `voice://level` | `number 0..1` |
| `remote://status` | `{state, detail}` |
| `remote://frame` | `{from, frame}` |
| `remote://phones` | `[...]` |

## Deliberate differences from Tauri

* Window chrome uses WinForms + WebView2; `plugin:window|minimize|toggle_maximize|close|start_dragging`
  map to Win32 calls. No WebView2 window transparency (Tauri had `transparent: false` too).
* `asset://` URLs returned by `convertFileSrc` resolve through a WebView2 virtual
  host mapping rather than Tauri's custom protocol.
* Event callbacks live in JavaScript (`listeners` Map) instead of Rust's callback
  table, because the bundle only ever talks to the JS side of the event plugin.
