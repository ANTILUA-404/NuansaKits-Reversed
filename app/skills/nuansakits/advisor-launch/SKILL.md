---
id: advisor-launch
name: Launch & Live Ops
description: Use to plan how a Roblox game goes live and grows: a soft-launch test, icon and thumbnail tests, the publish checklist, ads and sponsored experiences, TikTok/YouTube content, a dated countdown, launch day, and the first 30 days of updates and events, with the metrics to watch. Part of the Game Advisor.
category: Game Advisor
icon: rocket
---

# Launch & Live Ops

Prove it with real players cheaply, then launch on a date and keep the game alive.

## Step 1: a cheap real test first

Before a big push, run a soft launch with friends, a Discord group or a small ad spend. Measure the real numbers the simulated panel only guessed:

- click-through on the icon and thumbnail
- first-session length
- D1 and D7 retention
- the first purchases

Before the test starts, write down what the test is, how many players, how long it runs, and the pass mark for each metric. Rough rules of thumb for a healthy small game (calibrate them to the genre): D1 around 20% or more, D7 around 5% or more, and an average session above 10 minutes.

## Step 2: the store page

- The icon (512 × 512) reads clearly at phone size.
- 3 to 5 thumbnails show real gameplay, with the hook in the first one. Add a short video if possible.
- The title carries the hook, and the first two lines of the description sell the game.
- The genre and the maturity questionnaire are right, and all the devices the game supports are switched on.
- Run `rb-publish-checklist`: settings, permissions, data saving, purchases, age rating and localisation basics.
- If the tools allow it, test two icons or thumbnails against each other and keep the winner.

## Step 3: the countdown

Write a dated plan in `advisor/<game>/launch.md`, from today to launch: what gets finished, tested and posted each day. Include:

- teaser posts on TikTok, YouTube Shorts and the Discord
- a group or Discord to collect players
- an ads budget in Robux, with the target cost per visit

## Step 4: launch day run sheet

Who does what, hour by hour:

1. Publish.
2. Test in a live server on phone and PC.
3. Announce.
4. Watch the console and the Developer Stats.
5. Have a hotfix plan ready.
6. Reply to the first comments.

## Step 5: the first 30 days

- An update rhythm the team can actually keep. Weekly is strong. Every update gets a title tag and a changelog.
- One event or limited-time item every one to two weeks.
- The metrics to read every few days: retention, session length, playtime, conversion and revenue per user. For what each one says to fix, see `rb-analytics`.
- The signals that mean pivot, double down or stop.

## Output

Start with three lines: the test, its pass marks and the launch date. Then put the full plan in `launch.md`.
