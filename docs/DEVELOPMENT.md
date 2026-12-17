# Development notes

## Local mode

`NK_DEV_LOCAL=1` (or `--dev-local`) makes `account_status` return a synthetic
signed-in profile, so the UI opens without a Discord membership. This exists only
for development and for the verification harness; it is off by default and the
production path still validates against `https://www.nuansakits.dev/api/app/status`.

## Where things live at runtime

```
%APPDATA%\dev.nuansakits.ade\
  settings.json         40 keys, UTF-8 no BOM, LF, pretty-printed
  threads\<uuid>.json   one file per chat thread
  studio-target.json    selected Studio place (runtime state, not a settings key)

%LOCALAPPDATA%\dev.nuansakits.ade\
  EBWebView\            WebView2 profile (same name the original uses)
  logs\ipc-*.log        every IPC message, both directions
  logs\agent-*.log      agent stderr
  voice\                whisper-cli.exe + model, if voice is installed
```

Workspace (`settings.workspaceDir`, default `%USERPROFILE%\Documents\NuansaKits`):

```
.claude\skills\nk-*\            embedded skills mirrored for the agent CLIs
.nuansakits\skills\<id>\SKILL.md user skills
.nuansakits\memory\*.md         per-place memory fed into the prompt
.nuansakits\checkpoints\...     script snapshots per thread
.nuansakits\uploads.json        Roblox upload history
.nuansakits\rigs\*.json         captured rigs
icons\<slug>.icons.json         icon set documents
icons\<slug>\<name>.svg         generated icon SVGs
exports\...                     rendered PNGs, avatar exports
colors/captures\...             screenshots from eyes_capture
```

## Adding a command

1. Add the handler to the `Table` in `host/Commands.cs` (name must match the
   string the bundle sends).
2. Return a `JsonNode`, `JsonObject`, `JsonArray`, primitive, or `null`.
3. Throw `BridgeError.Err("...")` for user-visible errors; the message is what
   the toast shows, so match the recovered string exactly when it exists.
4. Add a row to `docs/COMMANDS.md`.

## Adding an event

```csharp
bridge.Send("your://event", new JsonObject { ["field"] = value });
```

The envelope is added automatically; the webview receives
`{type:"tauri://event", event, id, payload}`.

## Debugging

* `logs/ipc-*.log` shows every invoke and every reply (including failures).
* `%LOCALAPPDATA%\dev.nuansakits.ade\EBWebView` is a normal Edge profile; you can
  attach DevTools with `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=--remote-debugging-port=9333`.
* `verify/run_ui_trace.ps1` drives the same thing automatically.

## Notes on the recovered code

* `index-By9nNiUQ.js` is minified but readable: variable names are short, string
  literals are backticked. Grepping for a backticked string is the fastest way to
  find the component that consumes a command.
* The `G()` function (offset 263264) is the browser-preview mock. It is not used
  in the desktop app because `__TAURI_INTERNALS__` exists, but it documents the
  exact response shape of every command, which is why it is kept intact.
* `app/invoke-commands.txt` lists the 26 Studio-MCP/ACP tool surfaces recovered as a
  contiguous string table; the bundle calls 109 app commands + 85 plugin commands.
* `G()` preview mock and `Mi` defaults document exact response shapes; the host
  follows them (e.g. `providers_*`, `skill_*`, `account_add_*`, `upload_set_target`
  return the full settings/array objects the React state assigns directly).
* Recovered prompts + scripts have byte offsets in `spec/recovered-manifest.json`
  and `spec/recovered-extra.json`; `verify/check_assets.py` re-hashes all of them.
* CLI flags mirror the original string table: `--version`, `--attach-obj`,
  `--export-avatar`, `--mcp-tools`, `--api-smoke`. `--dev-local` is clone-only.
