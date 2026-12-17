# Honest gap ledger

Everything below is a boundary of what can be recovered from a stripped binary.
Each item names the evidence that would close it.

| # | Surface | Status | Why | What would close it |
|---|---|---|---|---|
| 1 | Rust source text of the backend | **Not recoverable** | Compiled to machine code; symbols stripped (12,115 anonymous functions in Ghidra 12.2). | Original repository, or a debug build with DWARF/PDB. |
| 2 | Exact NuansaKits account/wallet policy (credit pricing, ban rules, device limits, top-up expiry) | `SERVER_BLACKBOX_INFERRED` | Runs server-side at `www.nuansakits.dev`; the binary only holds request/response shapes and the error enums (`signed_out`, `banned`, `not_in_guild`, `device_limit`, `ip_limit`, `invalid_code`, `state_mismatch`, `expired`, `discord`, `timeout`, `offline`). | Server implementation, or a live account under each state. |
| 3 | NuansaKits login tokens | `SERVER_BLACKBOX_INFERRED` | Loopback OAuth (`/auth/app/start?port=&state=&challenge=` → code → `/api/app/token`) is fully reproduced; the server decides validity. | Nothing further is observable client-side. |
| 4 | `whisper-cli.exe` + Whisper model weights | **Downloaded at install** | Not embedded; the binary only holds the updater URLs and the SHA-256 `2336366221a08f60053b18f5874934f6a16ae3bf80e616e64d874b7b126a62ac`. `voice_install` fetches them. | Offline install needs a copy of the vendor assets. |
| 5 | Updater private key / signed binaries | **Not recoverable** | Only the minisign public key is embedded. Signature can be verified, never produced. | The vendor's private key. |
| 6 | `blender-mcp` add-on/wheel | **Downloaded at install** | Shipped as `https://www.nuansakits.dev/assets/blender-mcp/*.whl` + `mcp-1.0.0.zip`, not embedded. | Vendor asset mirror. |
| 7 | Remote relay server (`/api/remote/pc/*`) | `SERVER_BLACKBOX_INFERRED` | SSE client reproduced with the exact protocol strings; the relay itself is theirs. | Relay source, or capture of each SSE frame variant. |
| 8 | Discord role/guild gating | `SERVER_BLACKBOX_INFERRED` | The gate UI and error strings are reproduced; role membership is decided by the NuansaKits server. | Server source. |
| 9 | Original TypeScript/JSX component sources | **Not embedded** | The shipped artifact is a minified Vite bundle. `index-By9nNiUQ.js` is byte-exact but not the pre-build tree. | Source repo, or `.map` files (none shipped). |
| 10 | Exact Rust `AppState` struct memory layout | **Inferred from JSON** | Field names recovered from serde strings; order and reserved fields unobservable. Not needed because IPC is JSON. | DWARF/PDB. |
| 11 | `Cargo.toml`, build flags, commit hash, CI config | **Not embedded** | Build metadata stripped. | Source repo. |
| 12 | Anthropic/OpenAI/... provider behaviour | `EXTERNAL_API` | Verified endpoint list from the bundle: `api.anthropic.com`, `api.openai.com/v1`, `api.deepseek.com/v1`, `api.groq.com/openai/v1`, `api.moonshot.ai/v1`, `api.x.ai/v1`, `generativelanguage.googleapis.com/v1beta/openai`, `openrouter.ai/api/v1`, `localhost:11434/v1`, `localhost:1234/v1`. Behaviour is the vendor's. | Nothing; this is the correct contract. |
| 13 | `anim_transfer` upload semantics for Animation assets | `INFERRED` | The original downloads the `.rbxanim`, uploads to Open Cloud as `ASSET_TYPE = Animation`, and returns `map` + `mapFile`. The operation-id → asset-id polling interval is unobservable without a live key. | Live Open Cloud key + upload trace. |
| 14 | `Blend` `.blend` → GLB preview | `INFERRED` | A `.blend` cannot be parsed without Blender; the original shells out through the bundled `nk_roblox.py` add-on. The clone looks for the exported GLB (`blender_preview` contract). | Blender install to run the export. |
| 15 | Studio MCP tool set | `EXTRACTED` from the live install | Tools come from `%LOCALAPPDATA%\StudioMCP\tools-cache.json` and the Studio MCP server itself, not from the binary. | Already verified against a real Studio+StudioMCP install. |

## Verified against the original artifact

These are **not** gaps; they were diffed against `nuansakits.exe`:

* 121/121 manifest hashes match the recovered files in `app/`.
* All 47 Tauri asset-table entries (19 web assets + 28 embedded skill files) are byte-exact after Brotli decompression.
* `index-By9nNiUQ.js` and `webview-B2UfkkNv.js` pass ES-module compilation.
* `nk-convert.js` compiles as an async ESM module; `nk-hook.js` passes `vm.Script`.
* 96 `.md` / `.py` files end at natural boundaries (not truncated).
* `prompts/bridge-rig.luau` is exactly the NUL-terminated string (20,822 bytes).
* PNG magic `89 50 4E 47` and WebP magic `52 49 46 46 ... 57 45 42 50` verified.
* The prompt/script slices in `extracted/prompts/` are byte-exact slices of `.rdata` (4 non-prompt string tables are kept in `extracted/rodata/`).
* 33 additional recovered files (12 Luau scripts, `nk_roblox.py`, sample `.rbxanim.json` files, bridge JS/Luau, init script, 6 extra Blender `SKILL.md` files and their 6 workspace templates) match `spec/recovered-extra.json` offsets/hashes.
* `settings.json` written by the clone is key-for-key identical to a real
  `%APPDATA%\dev.nuansakits.ade\settings.json`.
* The clone answers every app (109) and plugin (85) command the bundle invokes; boot sequence verified by `verify/run_ui_trace.ps1`.
