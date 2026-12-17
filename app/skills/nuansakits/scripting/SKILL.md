---
id: scripting
name: Luau Scripting
description: Use when writing, extending or refactoring Luau in a Roblox place — new features, ModuleScripts, client/server split, RemoteEvents, types, events and cleanup.
category: Code
icon: code
---

# Luau Scripting

Write Luau the way a senior Roblox engineer would: server-authoritative, typed, modular, and leak-free.

## Before writing anything

1. Map the place first. `search_game_tree` on ServerScriptService, ReplicatedStorage, StarterPlayer, StarterGui. Read the scripts that touch the feature (`script_search`, `script_read`).
2. Match the conventions you find (folder layout, naming, module style, framework such as Knit or a custom loader). Do not introduce a new framework. Comments are the exception: never copy them, even if the existing scripts have them (see the no-comments rule below).
3. Decide where every piece lives before you write it:

| What | Where |
| --- | --- |
| Server logic, game state, validation | `ServerScriptService` (Script + ModuleScripts) |
| Server-only assets and modules | `ServerStorage` |
| Shared modules, types, config, Remotes | `ReplicatedStorage` |
| Client logic (input, camera, local FX) | `StarterPlayer.StarterPlayerScripts` |
| Per-character client logic | `StarterPlayer.StarterCharacterScripts` |
| UI controllers | LocalScript under the ScreenGui, or a client module |

## No comments: clean, optimized code (house rule)

NuansaKits users want code that explains itself. This overrides your usual habits and any comments you see in the place's existing scripts:

- Write **zero comments** in Luau you create or edit: no header blocks describing the file, no `--====` section banners, no `-- explain this line` inline notes, no `--[[ ]]` docs, no commented-out code.
- The only `--` lines allowed are type-checker directives on line 1 (`--!strict`, `--!nonstrict`, `--!native`, `--!optimize 2`).
- Make the code carry the meaning instead: descriptive names for variables, functions and constants (`WALK_CYCLE_STUDS`, not `W -- walk speed`), small single-purpose functions, early returns, and ModuleScripts split by responsibility.
- When you edit a script that already has comments, remove the comments in the parts you touch. Strip a whole script only when the user asks.
- Explanations belong in your chat reply to the user, never inside the script.
- Keep it optimized: cache services and lookups outside loops, avoid per-frame allocations and `FindFirstChild` chains in hot paths, prefer events over polling, and disconnect what you connect.
- Before you finish, `script_grep` the scripts you wrote for `--` and remove any comment that slipped in.

## Style rules

- Start files with `--!strict` when the surrounding code is typed; otherwise `--!nonstrict` is acceptable. Export types from shared modules.
- Get services once at the top: `local Players = game:GetService("Players")`.
- Use the `task` library: `task.wait`, `task.spawn`, `task.defer`, `task.delay`. Never `wait`, `spawn`, `delay`.
- Prefer attributes (`:GetAttribute`/`:SetAttribute`, `GetAttributeChangedSignal`) over `Value` objects for simple state.
- Prefer `CollectionService` tags over scanning `workspace:GetDescendants()` for gameplay objects. Handle both existing and future tagged instances (`GetTagged` + `GetInstanceAddedSignal`).
- One responsibility per ModuleScript. Return a table; avoid side effects at require time except wiring that must run once.
- Never put secrets or authority checks in ReplicatedStorage or client code.

## Client ↔ server

- Create Remotes in one place (a `Remotes` folder in ReplicatedStorage) and reference them by name. Do not create Remotes at runtime from the client.
- Client sends **intent** ("I want to buy item X"), never results ("give me 100 coins").
- Every `OnServerEvent` / `OnServerInvoke` handler: check argument types, ranges and ownership, rate-limit, then act. See the Security skill for the full checklist.
- Avoid `RemoteFunction` server→client invokes (a client can hang the server). Use RemoteEvents both ways.
- Use `UnreliableRemoteEvent` for high-frequency cosmetic data (aim direction, effects), never for state that must arrive.

## Lifecycle and cleanup

- Handle players who joined before the script ran:
  ```lua
  for _, player in Players:GetPlayers() do task.spawn(onPlayerAdded, player) end
  Players.PlayerAdded:Connect(onPlayerAdded)
  ```
- Every `:Connect` you create for a player, character or temporary object must be disconnected or die with its instance. Keep connections in a table and disconnect on `PlayerRemoving`, `Humanoid.Died`, or `Destroying`.
- `CharacterAdded` fires on every respawn: rebind per-character logic there, not once.
- Use `WaitForChild` with a timeout on the client for replicated objects; on the server, reference things directly.

## Editing existing code

- Read the whole script before editing. Use `multi_edit` for targeted changes; do not rewrite a 400-line script to change 5 lines.
- Keep public module APIs stable. If you must change one, update every caller (`script_grep` for the function name).
- Remove dead code you replaced; never leave commented-out blocks.

## Done means

- No errors in `get_console_output` after a playtest that exercises the feature.
- The feature works for a second player joining late (test with the player-join path, not just the first spawn).
- You can state which scripts changed and why, in two or three lines.
