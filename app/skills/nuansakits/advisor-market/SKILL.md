---
id: advisor-market
name: Genre & Competitor Scout
description: Use to map the Roblox games already in the same genre or audience: what the top ones do, their visits and players online, update cadence, how they monetize, what players complain about, and the gap this game can own. Part of the Game Advisor.
category: Game Advisor
icon: search
---

# Genre & Competitor Scout

Who is already winning with these players, and where is the gap.

## Step 1: find them

From `advisor/<game>/game.md`, list 5 to 10 similar experiences: the references the creator named, the top games in the genre, and one or two indirect competitors (a different genre taking the same players' time). Use web search and public pages (the experience page on roblox.com, public Roblox stats sites, YouTube and TikTok videos, the game's wiki or Discord) when you have those tools. If you can't browse, ask the user for links or names and say which facts are unverified.

## Step 2: one card per game

```markdown
## <Game name> (<link>)
- Players online now / visits / favourites (with the date you saw them)
- Core loop in one line; what the first minute looks like
- Monetization: main game passes and products with Robux prices
- Update cadence and events (from the update log, changelog or title tags)
- Icon and thumbnail: what they show, why they get clicks
- What players praise and complain about (comments, videos, Discord), in their words
```

Every number gets its source and date. Never guess a player count.

## Step 3: the map

Write `advisor/<game>/market.md` with the cards, then:

1. **What everyone does** (the genre's table stakes this game must also have).
2. **What nobody does well** (repeated complaints, missing modes, ignored devices or ages): the gap.
3. **Price range** for the common passes and products in this genre.
4. **Positioning in one sentence**: "For players who love <X> but are tired of <Y>, <game> is the one that <Z>."
5. Risks: a giant that could copy it fast, a genre that is fading, a trend that is rising.

## Output

Tell the user the gap and the positioning line, then suggest `nk-advisor-players` to test the pitch on simulated players.
