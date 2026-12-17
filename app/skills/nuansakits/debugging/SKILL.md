---
id: debugging
name: Debug & Playtest
description: Use when something is broken, erroring, or behaving wrong in a Roblox place, or when the user asks to test, reproduce or verify a feature with a playtest.
category: Quality
icon: bug
---

# Debug & Playtest

Reproduce, read the evidence, form one hypothesis, test it. Don't guess-and-patch.

## Loop

1. **Reproduce.** `start_stop_play` (start), drive the scenario with `character_navigation`, `user_keyboard_input`, `user_mouse_input`. `character_navigation` walks in real time and returns only on arrival or timeout: use `speed_multiplier` 3–5, one short leg per call, and if the character stops, read `HumanoidRootPart.Position` with `execute_luau` and teleport it (`HumanoidRootPart.CFrame`) instead of waiting. Whatever blocked it is often the bug. Capture `get_console_output` and a `screen_capture` at the moment it breaks.
2. **Read the error properly.** The first error in the log is usually the cause; later ones are fallout. Note script path and line number, then `script_read` around that line.
3. **Locate.** Inspect live state during the playtest with `execute_luau` on the `Server` or `Client` datamodel: print attributes, values, whether instances exist, who owns what.
4. **Hypothesis.** State it in one sentence ("PlayerData is nil because the leaderstats script runs before the data loader finishes").
5. **Fix the cause**, not the symptom. No `pcall` around a bug to silence it, no `task.wait(1)` to dodge a race; use proper ordering (`WaitForChild`, events, module init order).
6. **Stop the playtest**, apply the fix in Edit mode, playtest again, confirm the console is clean and the scenario passes.

## Frequent causes

- `attempt to index nil`: instance not replicated yet (client), wrong path, streamed out, or destroyed.
- Works in Studio solo, fails live: relies on server and client sharing a machine, or on timing.
- Works first spawn, breaks after respawn: logic bound once instead of on `CharacterAdded`.
- Fires twice: duplicate connection, or both a Script and a LocalScript doing the same thing.
- Infinite yield warnings: `WaitForChild` on something never created; check the name and parent exactly.
- DataStore errors in Studio: API access disabled (Game Settings → Security).

## Playtest hygiene

- Edit-datamodel tools fail while playing. Always stop the playtest before editing.
- If start/stop misbehaves, check `get_studio_state` before retrying.
- Report: steps run, what you saw (quote the console line), root cause, fix, and the clean re-test.
