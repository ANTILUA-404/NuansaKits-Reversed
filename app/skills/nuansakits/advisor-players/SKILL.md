---
id: advisor-players
name: Player Panel
description: Use to test a Roblox game pitch, a thumbnail idea, an update or a price on simulated players before building it: a panel of player personas (age, device, favourite genres, Robux habits, attention span) each says if they would click, play, come back tomorrow and pay, and why not. Part of the Game Advisor.
category: Game Advisor
icon: users
---

# Player Panel

Instead of guessing whether players would click and stay, ask a panel of them. Each panelist is a specific Roblox player. You are the moderator and never answer for a panelist.

## Step 1: who plays

Write `advisor/<game>/players.json` from `game.md` and `market.md`:

- `target`: the player in one line.
- `segments`: 2 to 4 groups with a share, an age band and devices (phone, tablet, PC, console), e.g. "phone players 10-13, play after school with friends".
- `habits`: 4 to 8 play styles with shares: grinder, social/RP, competitive, collector, casual 10-minute player, big spender, never spends.
- `objections`: the real doubts: "looks like every other simulator", "too hard on mobile", "pay to win", "nothing to do with friends", "boring after 5 minutes".

Show the user the profile in a few lines and let them correct it: a wrong player makes the whole panel wrong.

## Step 2: the stimulus

Write `advisor/<game>/pitch.md`: what a player actually sees. The game name, the icon and thumbnail described in a sentence each, the description's first two lines, the first minute of play, and (if testing prices) the shop items with Robux prices. No hype the game can't deliver.

## Step 3: run the panel

Deal **30 panelists** by default (`--quick` 12, up to 100 when the user wants), spread by the segment and habit shares, each with a name, age, device, two games they play and a Robux budget per month (0 for many). Give each the same pitch and ask, in character:

1. Would you click this among the other games on your home page? (yes/no, why)
2. After the first minute, keep playing? What made you stay or leave?
3. Come back tomorrow? What would bring you back?
4. Buy anything? Which item, and at what Robux price would it be too cheap to trust, a bargain, getting expensive, too expensive?
5. Would you invite a friend? What would you tell them?
6. If no somewhere: what would flip it?

With sub-agents, run panelists in waves of 10 in parallel, each brief standing alone. Without, run them yourself one by one and keep each strictly in character. Panelists are honest: most players skip most games, and a polite yes is worse than a clear no.

## Step 4: tally

Write `advisor/<game>/panel.md`: click rate, first-minute stay rate, come-back rate, pay rate, invite rate, broken down by segment and device; the top reasons to leave in panelists' words; what flips a no; the median price answers per item (for `nk-advisor-economy`). Say once that these are simulated players and real playtests confirm them.

## Output

The headline rates, the biggest reason players leave, and the one change that flips the most panelists. Suggest re-running the panel after that change.
