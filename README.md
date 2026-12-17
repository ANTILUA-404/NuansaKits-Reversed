# NuansaKits-Reversed

Reverse-engineered, clean-room rebuild of **NuansaKits 0.2.36** (Nuansa Studio, 2026),
a Tauri 2 / Rust desktop app that runs AI agents against Roblox Studio. The original
`nuansakits.exe` is a stripped 16.6 MB PE32+ with no symbols. Everything verifiable was
extracted from the binary itself and every behavior is traced to a file, offset, or
string in the recovered evidence.

## What this repo contains

| Path | Contents |
|---|---|
| `app/` | **The actual web app the original ships**: `index.html`, `assets/index-By9nNiUQ.js` (1.38 MB React bundle, byte-exact), `assets/index-DnG6UmNa.css`, `assets/webview-B2UfkkNv.js`, logos, 13 changelog WebP images, and every embedded asset pack (`skills/` 50 skill dirs + 6 extra Blender skills, `bridge/`, `rigs/`, `tools/`, `prompts/`, `init/tauri-drag-region.js`, workspace `seeds/rigs/`). |
| `host/` | C# WinForms + WebView2 desktop host reproducing the Tauri v2 runtime surface: `__TAURI_INTERNALS__` shim, all 109 app commands invoked by the bundle (15 more registered handlers reachable via the same table), and all 85 `plugin:*` commands the bundle imports. |
| `spec/` | Raw evidence: 121-file manifest (offset + SHA-256), Tauri asset table, `recovered-extra.json` for the hand-recovered scripts/templates, pointer-pair enumeration, Rust module list, crate list, REA recovery report. |
| `extracted/` | Hand-recovered `.rdata` evidence: prompt/script slices (`prompts/block-005..015.txt`), four non-prompt rodata tables in `rodata/`. Clean runnable tool scripts live in `app/tools/`. |
| `verify/` | Automated differential checks against the original binary. |
| `docs/` | How the clone maps to the original, architecture, and the honest gap ledger. |

## Build

```
cd host
dotnet build -c Release
bin\Release\net8.0-windows\nuansakits.exe
```

Requires Windows 10+, WebView2 Runtime (pre-installed on Win11/updated Win10), and .NET 8.
The web app is mirrored into `bin/Release/net8.0-windows/wwwroot/` automatically.

CLI helpers (same flags as the original): `--version`, `--attach-obj <avatar-id> <file.obj>`, `--export-avatar <Workspace.Path.To.Model> <Label>`, `--mcp-tools <command> [json-args]`, `--api-smoke <openai|anthropic> <baseUrl> <model>`.

### Workspace seeding

On start the host seeds `<workspaceDir>` byte-exact like the original install: `.nuansakits/blender/nk_roblox.py`, `.nuansakits/studio/import_animation.luau`, `.nuansakits/rigs/r15.json` + `r6.json` (pretty JSON from `app/seeds/rigs/`), `animations/samples/wave_r15.rbxanim.json` + `wave_r6.rbxanim.json`, and mirrors skills to `.claude/skills/nk-*` (roblox-brain skills get the rewritten frontmatter; six extra Blender skills are included).

### Local development mode

```
set NK_DEV_LOCAL=1
bin\Release\net8.0-windows\nuansakits.exe
```

Skips the Discord account gate so the UI runs fully offline. Never enabled by default:
the production build still verifies against `https://www.nuansakits.dev/api/app/status`.

## What is 1:1

Every byte the original app embedded is reproduced exactly:

* **Frontend** — the Vite bundle, CSS, logos, changelog images and index.html are
  byte-identical to what `nuansakits.exe` serves (verified via the recovered Tauri
  asset table: 47 embedded entries, 19 web assets plus 28 skill files, all exact original bytes).
* **96 skills** — `skills/nuansakits/` (25 first-party), `skills/roblox-brain/` (24
  vendored with references/full.md), `skills/blender-core/` (SKILL.md + 6 references +
  16 bpy scripts) are byte-exact, matching `manifest.json` SHA-256 hashes.
* **Bridge JS** — `nk-convert.js` and `nk-hook.js` exactly.
* **Rig definitions** — `rigs/R15.json` and `rigs/R6.json` exactly.
* **System prompt fragments** — every `<nuansakits_context>` block, verify-mode line,
  navigation/tool-failure/advisor hint, and the prompt-improvement playbook, lifted
  verbatim from the string table (`extracted/prompts/block-*.txt`).
* **49 Luau tool scripts** — the exact scripts the agent runs through Studio MCP
  (`execute_luau` payloads for scanning animations, capturing rigs, checkpointing
  scripts, reading UI style, listing avatar candidates), all `.rdata` offsets recorded
  in `extracted/luau/`.
* **IPC contract** — all 106 recovered Tauri commands with the same argument keys,
  response shapes, and error strings the bundle sends (`docs/COMMANDS.md`).
* **Tauri v2 runtime surface** — `__TAURI_INTERNALS__`, `__TAURI_EVENT_PLUGIN_INTERNALS__`,
  `transformCallback`/`convertFileSrc`, event envelopes, and every `plugin:window|*`,
  `plugin:event|*`, `plugin:dialog|*`, `plugin:opener|*`, `plugin:image|*` command the
  bundle imports.

## What is behavioral-parity, not byte-identical

The Rust backend was compiled to machine code; its source does not exist inside the
binary. The host reimplements the **observable behavior** of each module, using the
recovered command contract, string constants, endpoint paths, and error messages:

* `account.rs` — Discord sign-in loopback OAuth flow, Bearer auth, Credential
  Manager storage, /api/app/{status,token,logout,wallet,redeem,purchase,topups}.
* `agent.rs` + `rpc.rs` + `providers.rs` — ACP JSON-RPC over stdio
  (`initialize`, `session/new`, `session/prompt`, `session/load`, `session/cancel`,
  `session/set_mode`, `session/set_model`, `session/request_permission`,
  `fs/read_text_file`, `fs/write_text_file`) for Claude Code / Codex / Antigravity,
  plus direct OpenAI-compatible streaming for API providers.
* `studio.rs` — StudioMCP bridge (JSON-RPC over stdio, `list_roblox_studios`,
  `execute_luau`, `screen_capture`, ...).
* `settings.rs`, `threads.rs`, `skills.rs`, `assets.rs`, `iconsets.rs`,
  `rigs.rs`, `uistyle.rs`, `avatar.rs`, `capture.rs`, `animxfer.rs`,
  `cdbridge.rs`, `checkpoint.rs`, `obsidian.rs`, `memory.rs`, `voice.rs`,
  `remote.rs`, `presence.rs`, `skillimport.rs`, `setup.rs`, `updates.rs`.
  Each is implemented against the same file layouts and JSON shapes the original
  writes on disk (verified against a real `%APPDATA%\dev.nuansakits.ade` install).

## What is not reproduced

See `docs/GAPS.md` for the honest ledger: server-side business rules (the exact
NuansaKits account/wallet policy lives on their server, not in the binary), the
whisper.cpp model weights (downloaded at install time, not embedded), and the
official signed update key (we verify against the embedded minisign public key but
do not hold the private half).

## Provenance

Recovered from `D:\REVERSE\NuansaKits\nuansakits.exe`
(`fc2ab8ec7d62caf9d6f4357f6f3ca89dddf43b2fa3b862445791b75e9bc1cfa4`)
with REA 7.0.0 + Ghidra 12.2 PUBLIC. Original binary is untouched. See
`spec/recovery-report.md` for the full method.

MIT license, same as the upstream license found in the original installer.
