---
id: advisor-board
name: Game Review Board
description: Use to pressure-test a Roblox game idea, a mode, an update or an existing game. Three reviewers, each reading it through one lens (Fun & Core Loop, Discovery & Retention, Economy & Value), score it, name what would kill it and vote build, build if, or rethink. Part of the Game Advisor.
category: Game Advisor
icon: users
---

# Game Review Board

The first meeting. Before anyone builds a map or a shop, three reviewers tear the idea apart from different angles and vote.

## Step 1: the brief

Read `advisor/<game>/game.md` (write it first if missing, see `nk-advisor`). If an audit exists (`advisor/<game>/audit.md`), add its top findings. Write `advisor/<game>/board/brief.md`: everything a stranger needs, nothing of your own opinion. Reviewers cannot see this chat, so the brief must stand on its own.

## Step 2: the three lenses

Each reviewer applies one lens only. With the Agent tool (Claude Code), launch three sub-agents in one message, each told to read the brief, apply its lens from this file and write `advisor/<game>/board/<lens>.md`. Without sub-agents, write the three memos yourself one at a time, strictly in character for each lens.

**Fun & Core Loop.** Is the thing a player does every 30 seconds fun on its own, without rewards? Is the goal clear within 10 seconds of spawning? Does each session end with a reason to come back (progress, a timer, a friend, an unfinished goal)? Is there mastery (getting better feels good) or only grind? What does the first minute feel like on a phone? What would you cut so the one thing the game is about shines?

**Discovery & Retention.** Roblox recommends what keeps players: retention (D1, D7), session length and playtime, and how many people who see the thumbnail click and then stay. Would the icon and thumbnail make someone click among 20 others? Who is already winning in this genre and what is different here in one sentence? What brings a player back tomorrow, next week? Is there a social reason (play with friends, show off, trade, compete)? How often can the team ship updates and events?

**Economy & Value.** What does a player buy, and does it feel fair: time-savers, cosmetics, convenience, more of what they already love? Nothing that lets payers beat non-payers in PvP. Are Robux prices in a normal range for the genre? Is there a first purchase that feels like a no-brainer (a starter pack)? Does the free experience stay fun? Are Premium payouts and repeatable developer products part of the plan? Any rule risk (paid random items, misleading offers)?

Each memo:

```markdown
# <Lens>
Score: <1-10> | Vote: BUILD / BUILD IF / RETHINK
## What is strong
## What would kill it (top 3, worst first)
## Questions for the creator
## If BUILD IF: the conditions
```

## Step 3: the chair's summary

Read the memos and write `advisor/<game>/board.md`:

1. The vote (e.g. "2 build if, 1 rethink") and the average score.
2. Risks raised by more than one reviewer first.
3. All conditions merged into one checklist the later steps can tick off.
4. One paragraph: the strongest version of this game the board can see. It may differ from the pitch; say so plainly.

Keep the disagreements; a board that agrees on everything wasn't doing its job. Score the game, not the creator. No invented numbers: an unknown becomes an open question with the step that answers it (`nk-advisor-market`, `nk-advisor-players`, `nk-advisor-economy`).

## Output

Tell the user the vote in one line, the top risk, and the next step (usually `nk-advisor-market` to see who's already winning, or `nk-advisor-players` to test it on simulated players).
