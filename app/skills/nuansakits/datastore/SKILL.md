---
id: datastore
name: Data & Persistence
description: Use when saving or loading player data, leaderstats, inventories, settings, leaderboards, or fixing data loss and DataStore errors. Defaults to ProfileStore (loleris) for player data unless the user wants another approach.
category: Systems
icon: database
---

# Data & Persistence

Data loss is the worst bug a Roblox game can ship. Be conservative.

## Default: ProfileStore

For player data, use **ProfileStore by loleris** unless the user asks for something else. It handles session locking, autosave, `BindToClose` and data reconciling, so most of the rules below come for free.

- The user wants another approach (plain DataStoreService, DataStore2, ProfileService, their own module)? Use that and follow the rules below by hand. Don't argue for ProfileStore.
- The place already has a data system? Extend it (see below). Don't swap it for ProfileStore unless the user asks; a migration needs a plan for existing saves.
- Get it only from loleris' official source: the `MadStudioRoblox/ProfileStore` GitHub repository (`ProfileStore.luau`) or the asset linked from loleris' ProfileStore DevForum post. Never a re-upload or a free model with the same name. Treat it like any imported code (`nk-asset-safety`): read it before inserting.
- Put the module server-side (`ServerScriptService` or `ServerStorage`), never in `ReplicatedStorage`.
- Pattern: `ProfileStore.New("PlayerData", TEMPLATE)`, then in `PlayerAdded` `store:StartSessionAsync("Player_" .. userId, { Cancel = function() return player.Parent ~= Players end })`. If it returns `nil`, kick with a clear message: never hand the player a fresh profile. Then `profile:AddUserId(userId)`, `profile:Reconcile()`, connect `profile.OnSessionEnd` to kick the player, and call `profile:EndSession()` in `PlayerRemoving`. Read and write `profile.Data` only on the server.
- Check the module's own docs for the exact current API before writing code, since the library can change.
- Use `ProfileStore.Mock` in Studio when writes shouldn't touch the real store.
- Leaderboards and global state still use `OrderedDataStore` / `MemoryStoreService`; ProfileStore is for per-player data.

## Before you build

- Check if the place already uses ProfileStore, ProfileService, DataStore2 or a custom module. If so, extend it; do not add a second system.
- Studio needs "Enable Studio Access to API Services" (Game Settings → Security) for DataStores to work in playtests. If calls fail with a 403-style error, tell the user instead of working around it.

## Shape of the data

- One table per player under one key: `"Player_" .. player.UserId`. Never key by name.
- Version it: `{ version = 1, coins = 0, inventory = {} }`. On load, run migrations and fill missing fields from a template (deep copy the template).
- Keep it small and serializable: no Instances, no functions, no mixed tables, no NaN. Store IDs, not objects.

## Load and save

- Load in `PlayerAdded` with `pcall` and retries with backoff (e.g. 3 tries, 1/2/4 s). If loading fails, **do not** let the player play on fresh data that will later overwrite their save: kick with a clear message or mark the session read-only.
- Use `UpdateAsync` for saves, not `SetAsync`, so you can check the stored version/session and avoid overwriting newer data.
- Session locking: store `sessionJobId` and `lockedAt` in the data; on load, refuse or wait if another server holds a fresh lock. (ProfileStore does this for you.)
- Save on `PlayerRemoving`, on an autosave interval (60–120 s), and in `game:BindToClose` for every remaining player. In `BindToClose`, save players in parallel with `task.spawn` and wait for all to finish.
- Respect budgets: don't save on every coin pickup. Mark dirty and let autosave handle it.

## Leaderboards

- `OrderedDataStore` for global boards; update on save, read top N with `GetSortedAsync` on a slow interval (60 s+), cache results.
- leaderstats is display only. The source of truth is the server-side data table.

## Testing

- Playtest, change data, stop, start again: the value must persist.
- Simulate failure: temporarily make load throw and confirm the player is protected from a wipe.
- Report the exact keys and data shape you introduced.
