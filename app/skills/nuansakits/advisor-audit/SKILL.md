---
id: advisor-audit
name: Game Audit
description: Use to audit the Roblox place that is open in Studio: first-time experience, core loop, retention hooks, UI on phones, monetization, performance, security, build quality and publish readiness. Produces a prioritised list of fixes with severity. Part of the Game Advisor.
category: Game Advisor
icon: clipboard
---

# Game Audit

An honest look at the game as it is today. Read-only: the audit changes nothing in the place. Fixes come after the creator picks them.

## Step 1: look around

Use the Roblox Studio tools on the open place (the target studio_id):

- `search_game_tree` on Workspace, ReplicatedStorage, ServerScriptService, StarterGui, StarterPlayer: what exists, how it is organised.
- `script_search` / `script_read` on the main server and client scripts: the loop, data saving, remotes, purchases.
- `screen_capture` of the spawn, the main area and the UI (pass camera_position / look_at_position).
- If Verify mode is on or the user agrees, a short playtest (`start_stop_play`, `get_console_output`) to feel the first minute and catch errors.

## Step 2: score each area

Rate every area **Good / Needs work / Broken**, with the evidence (a path, a capture, a console line):

| Area | What to check |
| --- | --- |
| First minute | Spawn point, what to do is obvious in 10 s, first reward in under a minute, no wall of text |
| Core loop | Fun without rewards, clear goal, progression that feels earned |
| Retention | Daily reward, quests, unfinished goals, social features, saving works |
| UI | Readable and tappable on a phone (`nk-ui`), consistent style, no overlapping buttons |
| Monetization | What's for sale, prices, fairness, a starter offer, purchases handled server-side (`ProcessReceipt`) |
| Performance | Part and script counts, loops every frame, streaming, mobile frame rate (`nk-performance`) |
| Security | Remotes validated on the server, no client-trusted currency (`nk-security`) |
| Build quality | Blocky style consistent, zero Z-fighting (run the `nk-build-quality` check), nothing floating |
| Publish readiness | Icon, thumbnails, description, age rating questionnaire, `rb-publish-checklist` |

## Step 3: the report

Write `advisor/<game>/audit.md`:

1. A one-line verdict and the three fixes that would move retention most.
2. The table above with ratings and evidence.
3. Every finding as `- [Critical|High|Medium|Low] what, where, why it matters, the fix` sorted by severity. Critical: breaks the game, loses data or money, or breaks Roblox rules. High: players leave because of it.
4. Quick wins (under an hour each) listed separately.

## Output

Give the user the verdict, the top three fixes and the quick wins. Offer to fix them (one at a time, starting with Critical), or to take the findings to `nk-advisor-board` / `nk-advisor-plan`.
