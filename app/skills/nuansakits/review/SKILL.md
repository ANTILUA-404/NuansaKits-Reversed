---
id: review
name: Code Review & Refactor
description: Use when the user asks to review, clean up, restructure or explain existing scripts, or to audit a whole place for code quality.
category: Code
icon: search-code
---

# Code Review & Refactor

Review like a teammate who will maintain this code: specific, ranked, and honest about what is fine.

## Review

1. Inventory: `search_game_tree` with `instance_type: "LuaSourceContainer"` (or BaseScript + ModuleScript) to list every script with its location. Note anything in the wrong container (server logic on the client, secrets in ReplicatedStorage).
2. Read before judging. `script_read` each script in scope; follow `require` chains.
3. Rank findings:
   - **Bug**: will misbehave (race on player join, nil access, leak, double-grant).
   - **Risk**: exploitable or fragile (client authority, no rate limit, magic numbers tied to assets).
   - **Cleanup**: naming, duplication, deprecated APIs (`wait`, `spawn`, `delay`, `Instance.new(x, parent)` with properties after parent).
4. Each finding: script path + line, what happens, why it matters, the concrete fix. Skip style nitpicks unless asked.
5. Say what's good too, briefly, so the user knows what not to touch.

## Refactor

- Behaviour must not change. Before refactoring, playtest and note what works; after, playtest the same path.
- Move in small steps: extract a module, update callers (`script_grep` the old names), test, continue.
- Prefer deleting duplication over adding abstraction. Don't introduce a framework the place doesn't use.
- Keep public module APIs stable, or update every caller in the same turn.
- Summarise the before/after structure as a short tree.

## Sharp edges

Check these on every review; rank them with the severity shown (Critical: exploit or data loss, High: leak, broken economy or outage, Medium: debt or performance, Low: style). Adapted from [ro-engineer](https://github.com/excaldev/ro-engineer) (MIT, excaldev).

**Security and data**
- Critical: the client decides state, currency or outcomes. The server owns them; the client only shows them.
- Critical: a price or reward amount read from a remote's arguments. The server looks it up in its own config.
- Critical: developer products granted outside `ProcessReceipt`, or granted twice. Record receipt ids durably and return `PurchaseGranted` only after the save.
- Critical: DataStore saves with no session lock. Two servers overwrite each other and progress is lost.
- High: numbers accepted without a NaN/inf check (`n ~= n`, `math.abs(n) == math.huge`). Reject them in every numeric validator.
- High: `RemoteFunction:InvokeClient` from the server. A client can make it wait forever; use a RemoteEvent.
- High: saving on every change. Save on leave, in `BindToClose` and on an interval.
- High: no `BindToClose` save. A shutdown drops recent progress.

**Lifecycle and memory**
- High: connections never disconnected. Keep them and clean them up when their owner goes.
- High: pooled objects reused with old state. Reset them before reuse and make idle ones inert.
- High: per-player tables never cleared. `t[player] = nil` on `PlayerRemoving`.
- Medium: character connections that survive a respawn. Tie them to the character and clean up on the next `CharacterAdded`/`CharacterRemoving`.
- Medium: `PlayerAdded` connected late, so players who joined first are missed. Also loop over `Players:GetPlayers()` at start.
- Medium: with streaming on, client code that assumes a Workspace instance exists. `WaitForChild` with a timeout, or handle nil and use CollectionService signals.

**Networking**
- High: no per-player rate limit on remotes.
- Medium: remotes fired every frame per object. Batch per tick; `UnreliableRemoteEvent` for cosmetic streams.
- Medium: one generic "action" remote dispatching on a string with no allow-list. One remote per intent, or a strict allow-list.

**Design**
- High: an economy with sources but no sinks. Map both before shipping.
- Medium: tuning numbers hardcoded in logic. Typed, frozen config tables.
- Medium: multipliers that stack without a cap or a defined order.
- Medium: streaks that wipe out on one missed day. Give grace days or keep part of the streak.
- Medium: new abstraction (a framework, ECS, pooling) the place's size or workload doesn't call for.

**Luau and engine**
- Medium: `wait`, `spawn`, `delay`. Use the `task` library.
- Medium: gameplay-critical unanchored parts left to client network ownership. `SetNetworkOwner(nil)` on the server.
- Low: `Instance.new(class, parent)` then setting properties. Set properties first, parent last.
- Low: `Humanoid:LoadAnimation`. Use `Animator:LoadAnimation`.
- Low: `:: any` casts to quiet strict mode. Fix or narrow the type.
