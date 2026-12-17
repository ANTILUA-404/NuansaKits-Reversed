# Verification results (last run)

    check_assets.py      121/121 manifest files match
    check_assets.py       47/47 tauri asset table entries match
    check_assets.py       33/33 extra recovered files match
    check_bundle.mjs      21/21 passed
    run_ui_trace.ps1      14/14 passed
    run_agent_trace.ps1    6/6 passed
    check_settings.py     40/40 key matches, UTF-8 no BOM

Environment: Windows 10 19045 x64, .NET SDK 10.0.100 (net8.0 target),
WebView2 Runtime 159.0.4402.55, WebView2 SDK 1.0.3351.48.
Original artifact: D:\REVERSE\NuansaKits\nuansakits.exe
  sha256 fc2ab8ec7d62caf9d6f4357f6f3ca89dddf43b2fa3b862445791b75e9bc1cfa4

## check_assets.py

    check_assets.py: 121/121 manifest files match
    check_assets.py: 47/47 tauri asset table entries match
    check_assets.py: 33/33 extra recovered files match

Every embedded asset re-hashed against `spec/recovered-manifest.json`, then every
entry in `spec/tauri-asset-table.json` re-resolved by source offset and compared
(size + SHA-256) to the copy in `app/`. `spec/recovered-extra.json` covers the
hand-recovered scripts, bridge helpers, init script, extra Blender skills and
their workspace templates.

## check_bundle.mjs

    PASS index-By9nNiUQ.js parses as ES module
    PASS webview-B2UfkkNv.js parses as ES module
    PASS nk-hook.js parses
    PASS nk-convert.js parses as ES module
    PASS bundle app commands handled (109)
    PASS bundle plugin commands handled (85)
    PASS command table total (198)
    PASS G() preview contract present
    PASS luau scripts clean and readable (12/12)
    PASS recovered Studio scripts present
    PASS luau placeholder tokens intact
    PASS recovered files present in app/tools (3)
    PASS recovered files present in app/bridge (5)
    PASS recovered files present in app/rigs (2)
    PASS recovered files present in app/seeds/rigs (2)
    PASS recovered files present in app/init (1)
    PASS bridge-rig prompt contains rig + NKVfx
    PASS index.html loads module bundle
    PASS index.html loads stylesheet
    PASS prompt fragments present (11)
    PASS host has no TODO/placeholder markers
    check_bundle.mjs: 21/21 passed

## run_ui_trace.ps1

    PASS shim installed
    PASS React shell rendered
    PASS shell text
    PASS settings_path
    PASS get_settings 40-key object
    PASS skills_list
    PASS rigs_list
    PASS threads_list
    PASS setup_check ids
    PASS window plugin getters
    PASS image plugin rgba round trip
    PASS event listen/emit delivers per-listener payload
    PASS event once() auto-unregisters
    PASS boot command sequence
    run_ui_trace.ps1: 14/14 passed

Boot commands captured from the clone's IPC log during the run:

    account_status studio_set_target get_settings skills_list threads_list
    studio_connect agent_start plugin:window|is_maximized voice_status
    discord_presence thread_get checkpoint_list agent_new_session
    studio_call_json thread_save settings_path rigs_list setup_check
    plugin:window|is_decorated plugin:window|is_resizable
    plugin:window|is_visible plugin:window|inner_size plugin:window|title
    plugin:image|new plugin:image|size plugin:image|rgba
    plugin:resources|close plugin:event|emit

## run_agent_trace.ps1

    PASS agent_start
    PASS agent_new_session + agent_prompt
    PASS streamed updates forwarded
    PASS permission forwarded with key + options
    PASS agent_permission answered
    PASS agent_stop
    run_agent_trace.ps1: 6/6 passed

Uses `verify/mock_acp_agent.mjs`, a minimal ACP agent speaking the methods
NuansaKits uses (initialize, session/new, session/load, session/prompt,
session/cancel, session/set_mode, session/set_model, session/set_config_option,
session/request_permission, fs/read_text_file, fs/write_text_file). Proves the
clone's ACP client sends a real `session/prompt`, streams `session/update`
events, routes `session/request_permission` to the webview as
`agent://permission`, and accepts the answer through `agent_permission`.

## check_settings.py

    check_settings.py: 40/40 keys match
      format: UTF-8 without BOM, LF newlines

## CLI

    nuansakits.exe --version          -> "nuansakits 0.2.36" (exit 0)
    nuansakits.exe --attach-obj       -> "usage: nuansakits --attach-obj <avatar-id> <file.obj>" (exit 1)
    nuansakits.exe --api-smoke        -> "usage: --api-smoke <openai|anthropic> <baseUrl> <model>" (exit 1)
    nuansakits.exe --mcp-tools        -> "usage: nuansakits --mcp-tools <command> [args…]" (exit 1)

## Not verified here

Live external services (Studio MCP, Blender, Whisper install/transcription,
account/wallet/remote endpoints, Open Cloud upload/download) need real
credentials/software/network and are documented as inferred or external in
`docs/GAPS.md`.
