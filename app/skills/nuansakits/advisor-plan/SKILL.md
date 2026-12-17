---
id: advisor-plan
name: Game Plan
description: Use at the end of a Game Advisor session, or when the user asks for "the plan", a "roadmap", a "GDD" or "what do I build first": compiles the game file, board, audit, market, player panel, economy and launch into one game plan with a checked verdict, a milestone roadmap and the one thing to do this week. Part of the Game Advisor.
category: Game Advisor
icon: map
---

# Game Plan

One document the creator can build from, built only from what the Game Advisor found.

## Step 1: what's there

Read everything in `advisor/<game>/`. List what is missing and the skill that fills it (`nk-advisor-board`, `nk-advisor-audit`, `nk-advisor-market`, `nk-advisor-players`, `nk-advisor-economy`, `nk-advisor-launch`). Don't fill a gap with guesses; offer to run the missing step instead.

## Step 2: the verdict

The verdict comes from five checks. Mark each one pass, fail or unknown:

1. The board voted build or build if, and its conditions are met or planned.
2. The panel's first-minute stay rate and come-back rate are acceptable, or a real test passed its pass marks.
3. The positioning line names a real gap (`market.md`).
4. The expected case in `numbers.md` covers the planned costs.
5. No Critical audit findings are left open (only if an audit ran).

The verdict is:

- **Ready to build** only if every check passes.
- **Not yet** if any check fails. Name the failing check and the change that fixes it.
- **Incomplete** if any check is unknown.

Never write "Ready to build" by hand over a failing check.

## Step 3: the plan

Write `advisor/<game>/game-plan.md` with these sections:

- The verdict and its five checks.
- The game in three sentences: the pitch, the player and the positioning.
- The core loop (every 30 seconds, every 5 minutes, every session) and a script of the first minute.
- The systems list, each marked must, should or later.
- The economy: the shop with its prices, and the numbers table.
- **The roadmap.** Each milestone gets a goal, its features, a definition of done and a rough date based on the team's hours:
  1. Prototype: the core loop is fun with grey boxes.
  2. Vertical slice: one area finished to final quality.
  3. Soft launch.
  4. Launch.
  5. Updates 1 to 3.
- Risks, and what will be done about each.
- What is not done yet.

Then write `advisor/<game>/one-pager.md`: the same plan on one page, using the same numbers word for word.

## Output

Tell the user the verdict in one line, the next milestone, and the one thing to do this week. Offer to start building that milestone now.
