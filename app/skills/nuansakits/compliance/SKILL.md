---
id: compliance
name: Roblox Compliance
description: Use when adding a system that touches Roblox policy (paid random items like eggs, crates, spins or luck boosts; trading; shops; donations or tip jars; text input, pet names, signs or custom chat; ads or brand deals; AI NPCs; links off Roblox; kick/ban tools; free models), before publishing or updating a game, after a moderation warning, or when asked to audit a game against Roblox's rules.
category: Quality
icon: clipboard
---

# Roblox Compliance

Check the game against Roblox's published rules, rule by rule, with evidence. Read-only until the user picks a fix. Rules from the official pages listed under Sources (checked 2026-11-19); when a case is borderline, open the page and judge from its current text, because Roblox changes these. This is not legal advice, and moderation decisions are Roblox's: say so at the end of every report.

## How to run it

1. **Scope.** Installing one system → check that system against its rows in the table below before wiring it in. Publishing or auditing → the whole game.
2. **Read the game.** With Studio MCP: `script_search` / `script_grep` for the APIs and words in each check, `script_read` what matches, `search_game_tree` for UI (shops, gacha, signs, TextBoxes). In a Rojo project, read the files, and remember that UI built in Studio is not in them. Free models: look for scripts under Workspace and inside inserted models too (see `nk-asset-safety`).
3. **Ask what the files can't show**, in one message: content maturity label and whether the Content Ratings Questionnaire is answered and current; ads or brand deals; off-platform services (donation relays, webhooks, external APIs, AI models); whether hanging out and chatting is the main activity; private spaces; free drawing or writing that others see.
4. **Give every rule one status:** `pass` (checked, fine), `issue` (evidence + location + fix), `review` (a person must judge: art, wording, theme), `asked` (answer recorded), `n/a` (one-line reason), `can't check` (what the owner must watch). Never leave a rule out.
5. **Report** (format below). Fix only what the user picks, then re-check those rules.

## System → rules to check first

| System being added | Rules |
| --- | --- |
| Eggs, crates, spins, gacha, enhancement with a chance, fusing for a chance, luck boosts, pity | PRI-1…5 |
| Trading | PRI-4 |
| Shop, developer products, game passes | MON-1…4, PRI-1 if anything is random |
| Donations, tip jars, Saweria/Sociabuzz-style relays | MON-2, MON-3, TXT-1, LNK-1, DAT-2 |
| TextBox input, pet/plot names, signs, custom chat, leaderboards with names | TXT-1…3 |
| Ads, billboards, brand items, rewarded video, promo codes | ADS-1…5 |
| AI NPCs, chat bots, anything that shows text from an outside service | TXT-1, AI-1, DAT-2 |
| Kick, ban, admin tools | SYS-1, SYS-3 |
| Free models, plugins, imported assets | SYS-3, IP-1, `nk-asset-safety` |
| Anything using HttpService | DAT-2, LNK-1, ADS-5 |
| Hangout or roleplay spaces, drawing boards | RAT-2, RAT-3 |

## Rules

### Paid random items (PRI)
A random reward bought with Robux, **or with a currency, key, ticket or re-roll token bought with Robux**. Free rewards earned by playing are exempt.
- **PRI-1 Odds before purchase.** Every outcome with its numeric odds, as percentages adding up to 100%, shown before the player pays (or before they spend the key/ticket). Rounding allowed only with a note that shown odds are rounded. Too many outcomes for the 3D display → a list opened by a control labelled with a word like "Odds" or "Details"; an (i) icon alone is not enough. Check: find the purchase/hatch call and confirm the odds UI is reachable before it, and that the shown numbers match the weights in code.
- **PRI-2 Live odds.** If an outcome can only be won once per player, or a luck item is active, the shown odds update to what that player's odds really are. A luck boost explains its effect in numbers before it is bought.
- **PRI-3 Restricted players.** Call `PolicyService:GetPolicyInfoForPlayerAsync(player)` (in `pcall`, treat failure as restricted). When `ArePaidRandomItemsRestricted` is true, the player must not reach the paid random item. Pick one documented treatment: a free earnable path, a fixed disclosed order, direct purchase of a chosen outcome, hiding it, blocking the purchase with a message, or keeping them out of that area. Check on the **server**, at purchase time, not only in UI.
- **PRI-4 Trading.** When `IsPaidItemTradingAllowed` is false, the player can't trade paid items or paid random outcomes. Check the server trade handler, not just the button.
- **PRI-5 No gambling.** No wagering Robux, items or currency on chance (coin flips, jackpots, betting between players), even "simulated". Every paid random outcome must give the player something.

### Money and purchases (MON)
- **MON-1 Roblox payments only.** Items sold for Robux go through `MarketplaceService` (developer products, passes, subscriptions). No selling game items, currency or account access for real money or Robux outside Roblox unless the creator has a contract with Roblox.
- **MON-2 Tip jars, not charity.** A tip jar is fine when it is clear the player gets nothing for it. Charity donation prompts are not allowed. A donation relay that grants items or perks for off-platform money breaks MON-1.
- **MON-3 No contests for prizes.** No giveaways, raffles or competitions with Robux or real-money prizes run by the creator alone.
- **MON-4 Honest offers.** Nothing a buyer paid for is taken away without proper notice; no fake "free Robux", fake rewards or misleading prices. Purchases are granted reliably (see `nk-monetization` for ProcessReceipt).

### Text (TXT)
- **TXT-1 Filter text you don't control.** Anything a player typed (TextBox, names, signs, notes), random word combinations, text read back from a DataStore, and text from outside Roblox (web APIs, AI models) goes through `TextService:FilterStringAsync(text, fromUserId)` on the server, then `GetNonChatStringForBroadcastAsync()` for text everyone sees or `GetNonChatStringForUserAsync(userId)` for one viewer. Both in `pcall`; on failure show nothing. Roblox removes games that skip filtering. Check: every path from input or HttpService to a TextLabel, BillboardGui or SurfaceGui.
- **TXT-2 Filter what was submitted,** not each keystroke, and filter again when stored text is shown later.
- **TXT-3 Chat through TextChatService.** Built-in chat is filtered by Roblox. A custom chat must still use TextChatService, not a homemade RemoteEvent chat.

### Links and personal data (LNK, DAT)
- **LNK-1 No sending players off Roblox.** External links only through the Social Links feature on the game, group or profile page. No URLs, Discord invites, social handles or "search X on Google" in game text, signs or images, and no game built mainly to move players elsewhere.
- **DAT-1 No personal information.** Never ask for or show emails, passwords, phone numbers, addresses, real names, payment details or similar.
- **DAT-2 Data sent out of Roblox.** List every HttpService destination and what it sends. Player data sent to outside services must have a reason, must not build ad profiles, and is covered by right-to-erasure below.
- **DAT-3 Right to erasure.** If the game stores per-player data (UserId keys), it must be deletable when Roblox sends an erasure request: set up the data store deletion templates in Creator Hub or the erasure webhook, and cover data kept outside data stores too. `asked` if the owner hasn't set this up.

### Ads (ADS)
- **ADS-1 Ads are labelled.** Anything placed in exchange for payment to promote a brand, product, event or person is an ad and must be clearly labelled.
- **ADS-2 Brand deals need approval** through Roblox's Advertising Integrations program before players see them. Billboards and portals use Roblox's immersive ads, not homemade ad boards for paid deals.
- **ADS-3 Rewarded video.** No Robux as rewards, no random rewards, a fixed reward known in advance, and no rewarding under-13 players for watching ads.
- **ADS-4 Honest claims.** No deceptive claims and no "free Robux" bait.
- **ADS-5 No outside ad tech.** No calls to third-party ad or tracking services, and no personalized ads for players under 18.

### Ratings and audience (RAT)
- **RAT-1 Questionnaire answered and current.** Content Ratings Questionnaire filled before release and updated whenever a change alters the answers (new violence, romance, paid random items, chat, etc.). Unrated games are restricted for everyone; untruthful answers lead to moderation. `asked`.
- **RAT-2 Social hangouts.** If chatting is the main activity, the game is 16+, or 18+ age-verified if it has private spaces. Private spaces (bathrooms, bedrooms) must be declared and are not allowed in hangouts.
- **RAT-3 Free-form creation.** Drawing, painting or writing that other players see makes the game 16+. Building with 3D parts does not count.
- **RAT-4 Content fits the label.** Violence, gore, romance, fear and crude humour stay within the label claimed. Never allowed at any label: sexual content, romantic pursuit between players, real drugs, alcohol, tobacco or vaping, realistic gore, extremist symbols, and current politicians or campaigns. Mark art, wording and themes `review` with where they appear.

### Systems and safety (SYS, IP, AI)
- **SYS-1 Kick and ban.** Bans use Roblox's Ban API (`Players:BanAsync`), not a homemade ban list that kicks on join. Admin commands are checked on the server.
- **SYS-2 Policy features declared.** Text chat and other policy-covered features go through PolicyService and TextChatService so Roblox applies age and region rules.
- **SYS-3 No hidden or harmful scripts.** No obfuscated code, `require(assetId)` of unknown modules, backdoors, or scripts that mislead players. Free models are the usual source.
- **IP-1 Rights.** Brand names, logos, characters, music and models belong to their owners; flag anything that looks copied (`review`) and ask where it came from.
- **AI-1 AI NPCs.** Treat model output as outside text (TXT-1), keep prompts from collecting personal information (DAT-1), and keep its content inside the rating (RAT-4).

## Report

Write in the user's language:

1. **Summary**: catalog date used (2026-11-19 unless a source page changed), full or partial scan, counts per status.
2. **Findings**, highest risk first (game removal or account action → feature blocked → minor): rule ID, status, where (script path and line, or instance path), what's wrong, the smallest fix.
3. **Coverage table** of every rule above with its status and a one-line note.
4. **Closing line**: this check follows Roblox's published rules as of the date above, is not legal advice, and Roblox makes the moderation decisions.

## Sources

- [Paid random items policy guidelines](https://create.roblox.com/docs/production/monetization/paid-random-items)
- [Roblox Community Standards](https://about.roblox.com/community-standards)
- [Text filtering](https://create.roblox.com/docs/ui/text-filtering)
- [Content ratings](https://create.roblox.com/docs/production/promotion/content-maturity)
- [Advertising Standards](https://en.help.roblox.com/hc/en-us/articles/13722260778260-Advertising-Standards), [Rewarded video ads](https://create.roblox.com/docs/production/promotion/rewarded-video-ads), [Immersive ads](https://create.roblox.com/docs/production/monetization/immersive-ads)
- [Automate right to erasure](https://create.roblox.com/docs/cloud/webhooks/automate-right-to-erasure)
