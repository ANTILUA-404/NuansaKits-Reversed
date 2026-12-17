---
id: advisor-economy
name: Economy & Robux
description: Use to design and check a Roblox game's money side: which game passes and developer products to sell, Robux prices, the starter offer, Premium payouts, and a revenue estimate from players online, conversion and spend per payer, with the DevEx value. Part of the Game Advisor.
category: Game Advisor
icon: coins
---

# Economy & Robux

What to sell, at what price, and what it could earn. Every number is computed from stated assumptions, never from hope.

## Step 1: the shop

From `game.md`, `market.md` and `panel.md`, list what the game sells or should sell:

- **Game passes** (one-time): 2x currency, VIP area, extra slots, cosmetics, a special tool. Durable value, usually 50 to 1,000 Robux.
- **Developer products** (repeatable): currency packs, boosts, revives, skips. The long-term income for most games.
- **A starter pack**: the first purchase that feels like a no-brainer. Low price, high value, shown after the player has had fun, not at spawn.
- **Premium payouts**: earned from Premium members' playtime. A Premium-only perk can help, but it must not hurt free players.

Check every item against the rules: no pay-to-win over other players in PvP, no paid random items without shown odds, clear names and prices (see `nk-compliance` and `rb-monetization`).

## Step 2: prices

For each item, compare the genre's price range (`market.md`) with the panel's price answers (`panel.md`): too cheap to trust, bargain, getting expensive, too expensive. Pick a price between "bargain" and "getting expensive", rounded to the genre's usual price points. Where the data is thin, name one price to A/B test.

## Step 3: the numbers

Write `advisor/<game>/numbers.md` with every assumption on its own line, marked **known** (from real stats) or **assumed**:

```
average players online (CCU)              A
daily active users ≈ CCU × 24 ÷ average session length in hours
payers per day = DAU × payer conversion   (often well under 5%; use the game's own number if it is live)
Robux per payer per day                   R
gross Robux per day = payers × R
creator share of game pass and developer product sales: 70% (Roblox keeps 30%)
net Robux per day = gross × 0.7 (+ Premium payouts, if known)
money per day = net Robux × DevEx rate
```

For the DevEx rate, check the current rate on Roblox's DevEx page (it was about US$0.0038 per Robux in 2025), and note that cashing out needs the DevEx minimum balance.

Show the arithmetic, then three cases: low, expected and high (halve and double the shakiest assumption). Add the costs the creator mentioned (Robux spent on ads or sponsored experiences, UGC, paid helpers) and the break-even CCU for those costs.

## Rules

- These are projections, not promises; say so once. This is not financial or tax advice.
- Never round a losing case into a winning one. If the expected case doesn't cover the costs, say what has to change: retention, conversion, price or cost.

## Output

`numbers.md` and the shop list. Tell the user the expected Robux per day, the break-even, and the single assumption that matters most.
