# Tauri command contract

Every command the recovered frontend bundle can call through
`window.__TAURI_INTERNALS__.invoke`. Argument keys and response shapes come from
the `G()` dispatcher at offset 263264-281171 in `assets/index-By9nNiUQ.js`.

The host implements all 109 app commands the bundle invokes in `host/Commands.cs`
(15 additional registered handlers cover plugin surfaces / legacy entry points;
198 table entries total) plus the 85 built-in plugin commands. The 109 `K.*` calls
recovered from `G()` at offset 263264 map 1:1 to handler names below; `app/invoke-commands.txt`
lists 26 function names exported through Studio MCP / ACP instead.

## Settings

| Command | Args | Returns |
|---|---|---|
| `get_settings` | – | full settings object (`theme`, `accent`, `fontSize`, `density`, `reduceMotion`, `agent`, `customAgentCommand`, `customAgentArgs`, `workspaceDir`, `studioMcpPath`, `permissionMode`, `autoCheckpoint`, `verifyByDefault`, `injectContext`, `sendOnEnter`, `disabledSkills`, `mcpServers`, `accounts`, `uploadTarget`, `blenderPath`, `discordPresence`, `matchUiStyle`, `captureAfterTurn`, `uiStylePins`, `providers`, `apiModel`, `autoCompact`, `threadMemory`, `crossMemory`, `crossMemoryScope`, `obsidianEnabled`, `obsidianVault`, `obsidianReadOnly`, `remoteEnabled`, `remotePcId`, `remoteDevices`, `agentPrefs`, `voiceEnabled`, `voiceLanguage`, `voiceDevice`) |
| `save_settings` | `{settings}` | full settings object |
| `reset_settings` | – | defaults object |
| `settings_path` | – | absolute path string |

## Threads

| Command | Args | Returns |
|---|---|---|
| `threads_list` | – | `[{id,title,createdAt,updatedAt,sessionId,studio}]` newest first |
| `thread_get` | `{id}` | `{id,title,createdAt,updatedAt,sessionId,studio,items}` or error `not found` |
| `thread_save` | `{thread}` | `null` |
| `thread_delete` | `{id}` | `null` |

## Skills

| Command | Args | Returns |
|---|---|---|
| `skills_list` | – | `[{id,name,description,category,icon,body,builtin,modified,enabled}]` |
| `skill_save` | `{skill}` | full skills array (skill stored under `.nuansakits/skills/<id>/SKILL.md`, override marks `modified:true`); errors: "Skill id must be lowercase letters, digits and dashes (max 40)." / "A skill needs a name and a description." |
| `skill_delete` | `{id}` | full skills array (removes user override; built-ins reappear) |
| `skill_set_enabled` | `{id,enabled}` | full settings object |
| `skills_scan_folder` | `{path}` | `[{skill,source,problem?}]` |
| `skills_fetch_url` | `{url}` | `[{skill,source,problem?}]`; errors: "Use an https:// link." / "GitHub didn't find that repository (it may be private)." |
| `skills_import` | `{skills}` | full skills array |

## Assets

| Command | Args | Returns |
|---|---|---|
| `assets_list` | – | `[{path,rel,name,kind,bytes,modified}]` |
| `asset_text` | `{path}` | file text |
| `asset_data_url` | `{path}` | `data:<mime>;base64,...` |
| `asset_base64` | `{path}` | base64 string |
| `asset_render` | `{path,size}` | `exports/<name>_<size>.png` |
| `asset_textures` | `{path}` | `[[name, dataUrl], ...]` (pairs consumed by the 3D preview loader) |
| `blend_preview` | `{path}` | base64 GLB |
| `asset_download` | `{input}` | `[{id,ok,type,name,path,bytes}|{id,ok:false,error}]` (up to 25 ids; saved to `downloads/`); error "No asset ids found. Paste ids, rbxassetid:// links or roblox.com URLs." / "Roblox returned no download location for this asset" |
| `asset_upload` | `{path,assetType,displayName,description}` | `{assetId,operationId,...}` (polls Open Cloud operation) |
| `uploads_history` | – | `[{path,assetType,displayName,description,operationId,operationPath,createdAt}]` |
| `upload_set_target` | `{target}` | full settings object (`settings.uploadTarget`) |

## Icon sets

| Command | Args | Returns |
|---|---|---|
| `iconsets_list` | – | `[{slug,path,modified,text}]` |
| `iconset_save` | `{slug,text}` | slug |
| `iconset_delete` | `{slug}` | `null` |
| `iconset_write_svgs` | `{slug,files}` | `["icons/<slug>/<name>.svg"]` |

## Rigs / UI style / avatar

| Command | Args | Returns |
|---|---|---|
| `rigs_list` | – | `[{id,builtin,rigType,root,joints,parts,height}]` |
| `rig_capture` | `{label}` | rig object `{id,name,rigType,root,height,parts,joints,builtin:false}` (executes `rig_capture.luau` in playtest mode) |
| `rig_delete` | `{id}` | `null` |
| `ui_style_get` | – | `{key,place,...sampled}` or `null` |
| `ui_style_scan` | `{playing}` | `{key,place,scan:{guis,builders},summary:{ambiguous,pinned,primary,primaryGuis,builders,otherBuilders,...},pins,settings}` (writes `.nuansakits/places/<place>/ui-style.json` + `ui-style.md`) |
| `ui_style_pin` | `{guis}` | `{settings,...style}` (stores GUI names in `settings.uiStylePins[place]`) |
| `avatar_candidates` | – | `[{path,name,rigType}]` |
| `avatar_attach_obj` | `{id,objPath}` | `{matched,groups,stillStandIns,glb,blenderError}` |
| `avatar_export` | `{modelPath,label}` | `{id,name,realMeshes,proxyMeshes,glb,blenderError}` (emits `avatar://progress`) |

## Studio

| Command | Args | Returns |
|---|---|---|
| `studio_connect` | – | `{tools:[...],connected:true}` |
| `studio_disconnect` | – | `null` |
| `studio_call` | `{name,args}` | tool result |
| `studio_call_json` | `{name,args}` | parsed JSON |
| `studio_set_target` | `{id,name}` | `null` |

## Agent

| Command | Args | Returns |
|---|---|---|
| `agent_start` | – | `{agent,sessionId,agentInfo}` |
| `agent_stop` | – | `null` |
| `agent_new_session` | `{threadId}` | `{sessionId,modes,models,configOptions,commands}` |
| `agent_load_session` | `{sessionId}` | `{sessionId,resumed:true}` |
| `agent_cancel` | `{sessionId}` | `null` |
| `agent_permission` | `{key,optionId}` | `null` |
| `agent_set_mode` | `{sessionId,modeId}` | `null` |
| `agent_set_model` | `{sessionId,modelId}` | `null` |
| `agent_set_config` | `{sessionId,configId,value}` | `null` |
| `agent_compact` | `{sessionId,focus}` | prompt reply |
| `agent_prompt` | `{sessionId,threadId,text,verify,skills,images,recap,files,studioId,studioName,recall}` | `{sessionId,stopReason}` |
| `improve_prompt` | `{text}` | rewritten prompt |

Push events from the host: `agent://update`, `agent://status`, `agent://log`,
`agent://permission`, `agent://permission-auto`.

## Checkpoints

| Command | Args | Returns |
|---|---|---|
| `checkpoint_list` | `{threadId}` | `[{id,threadId,createdAt,label,added,modified,deleted,additions,deletions,reverted,fileCount}]` |
| `checkpoint_diff` | `{id}` | `{id,threadId,files:[{key,path,status,additions,deletions,before,after,reverted,hunks:[{header,lines:[{kind,text,old?,new?}]}]}]}` |
| `checkpoint_revert` | `{id,key}` | `{done,missed:[...]}` (runs recovered `checkpoint.luau` op list in Studio) |

## Capture / animation

| Command | Args | Returns |
|---|---|---|
| `eyes_capture` | `{source}` | `{threadId,source,path,caption}` → `captures/<stamp>.jpg` |
| `anim_scan` | `{studioId}` | `{place,placeId,creatorType,creatorId,truncated,skipped,scanned:{instances,scripts},items,target}` |
| `anim_transfer` | `{ids}` | `{results,map,mapFile,failed}` (emits `anim://progress`; ownership/Open Cloud upload; map file under `animations/map-*.json`) |
| `anim_apply` | `{studioId,map}` | `{place,counts:{animations,values,attributes,scripts,replaced},failed}` |

## Claude Design bridge

| Command | Args | Returns |
|---|---|---|
| `cd_list` | – | project array |
| `cd_import` | `{path}` | `{slug,...,hook}` — extracts `.zip`, detects/writes `nk-bridge.html`; `hook:"missing"` when the page needs an agent-written `nk-hook.js` |
| `cd_build_page` | `{slug}` | `{slug,path,html,hook}` |
| `cd_save` | `{slug,name,data,base64}` | project |
| `cd_scripts` | – | `{assemble,vfx}` |

## Account / wallet / setup

| Command | Args | Returns |
|---|---|---|
| `account_status` | – | `{offline,reason,server,version,auth:{state,invite,previousVersion,user},update:{current,latest,behind,maxBehind,forced}}` |
| `account_login` | – | account status after the loopback flow |
| `account_logout` | – | `null` |
| `account_cancel_login` | – | `null` |
| `account_add_cookie` | `{cookie}` | full settings object (cookie stored in Credential Manager as `cookie-<userId>`; validated against `users.roblox.com/v1/users/authenticated`) |
| `account_add_studio` | – | accounts array |
| `account_add_api_key` | `{key}` | full settings object (key stored in Credential Manager as `apikey-<ownerId>-<hash>`) |
| `account_remove` | `{id}` | full settings object (deletes stored credential) |
| `account_groups` | `{userId}` | group array from `groups.roblox.com/v2/users/<id>/groups/roles` |
| `wallet_status` | – | wallet object |
| `wallet_redeem` | `{code}` | redeem result |
| `wallet_purchase` | `{credits}` | purchase result |
| `wallet_topups` | – | topup list |
| `wallet_topup` | `{amount}` | topup record |
| `wallet_topup_status` | `{id}` | topup record |
| `update_install` | – | `{version,path}` |
| `setup_check` | – | `{winget,items:[{id,required,ok,detail?,needs?,install?}]}` |
| `setup_install` | `{package}` | `null` (winget for Node/Blender/Obsidian; writes & runs recovered Blender MCP PowerShell script for `blender-mcp`; Antigravity installer for `antigravity-install`; returns `"winget"` when winget is missing) |
| `setup_sign_in` | `{which}` | `null` (`claude`: `npx -y @anthropic-ai/claude-code`; `codex`: `npx -y @openai/codex login`; `antigravity`: `agy acp --login`; `antigravity-install` runs installer) |

## Voice / Obsidian / memory / providers / remote

| Command | Args | Returns |
|---|---|---|
| `voice_status` | – | `{installed,cli,model,installing,recording}` |
| `voice_install` | – | `null` |
| `voice_remove` | – | `null` |
| `voice_start` | – | `null` |
| `voice_stop` | – | transcribed text |
| `voice_cancel` | – | `null` |
| `voice_devices` | – | `{default,devices}` |
| `obsidian_status` | – | `{enabled,appInstalled,known,vault,notes,hasIndex,package}` |
| `obsidian_create_vault` | `{path}` | `null`; creates `Places/Systems/Bugs/Decisions/Sessions/Snippets` + `Index.md` |
| `obsidian_open` | – | `null` |
| `memory_info` | – | `{dir,count}` |
| `memory_open` | – | `null` |
| `providers_save` | `{provider,apiKey}` | full settings object (new key stored in Windows Credential Manager as `{id}.NuansaKits.Providers`; `hasKey` flag in settings) |
| `providers_delete` | `{id}` | full settings object (removes stored key) |
| `providers_fetch_models` | `{id}` | full settings object with provider `models` updated (endpoint `/models`, pagination `after_id`) |
| `remote_info` | – | `{name,pcId}` |
| `remote_start` | `{pcId,name}` | `null`; opens SSE `GET /api/remote/pc/stream?id=&name=`, emits `remote://status|phones|frame` |
| `remote_stop` | – | `null` |
| `remote_send` | `{to,frame}` | `"delivered"` via `POST /api/remote/pc/send?id=` |
| `discord_presence` | `{status}` | `null` |
| `attach_bytes` | `{name,data}` | `{name,path,bytes,kind,rel,dataUrl?}` (max 50 MB) |
| `attach_paths` | `{paths}` | `[{name,path,bytes,kind,rel,dataUrl?}]`; errors `"<path>" is a folder; attach files instead` / `<name> is over 50 MB` |

## Plugin surface (built into Tauri)

* `plugin:event|listen|unlisten|emit|emit_to` — listeners live in the injected shim; delivery is `{event, id, payload}` per listener and `transformCallback(fn, true)` auto-unregisters.
* `plugin:window|*` — **all 85 commands**: the 73 imported by the bundle (`get_all_windows`, `create`, position/size/scale/fullscreen/minimize/maximize/focus/theme/title/activity_name/scene_identifier/is_* getters, every `set_*` setter, `start_dragging`, `start_resize_dragging`, badges/progress/icon) plus the drag-region init's `internal_toggle_maximize`. Implemented on WinForms + Win32 (`DoToggleMaximize`, `DoStartDrag`, `DoStartResize`, `SetDecorated`, `SetFullscreen`, `SetTheme`, `SetBackgroundColor`, `FlashAttention`, DPI-aware `ScaleFactor`; platform hints without a WinForms concept are accepted and recorded).
* `plugin:dialog|open|save|message` — real WinForms dialogs; `open` returns `string` (single), `string[]` (`multiple:true`) or folder (`directory:true`), `message` returns bool.
* `plugin:opener|open_url|reveal_item_in_dir` — scheme-checked URLs; Explorer reveal.
* `plugin:image|new|from_path|from_bytes|rgba|size` — real RGBA buffers (System.Drawing decode; `rgba` returns `int[]` so JSON stays an array), `plugin:resources|close` frees them.
* Init script `app/init/tauri-drag-region.js` is injected after the IPC shim, exactly like the recovered Tauri bootstrap.

## Error shape

```
{ ok: false, error: { code: "anyhow", message: "<exact recovered string>" } }
```

Success: `{ ok: true, data: <result or null> }`
