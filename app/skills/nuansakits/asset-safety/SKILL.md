---
id: asset-safety
name: Asset Safety
description: Use before generating, inserting, importing, uploading or saving content through Studio MCP (generate_mesh, generate_material, generate_procedural_model, generate_animation, insert_asset, upload_image, store_image, save_place) and before anything meant for the Creator Store. Checks moderation risk, rights and hidden scripts.
category: Design
icon: shield
---

# Asset Safety

Every generated or inserted asset ends up on the user's Roblox account or in their place, and Roblox moderates it there. Check it before it lands. This is a risk check, not a moderation prediction: never tell the user an asset "will pass".

Adapted from [ro-engineer](https://github.com/excaldev/ro-engineer) (MIT, excaldev). NuansaKits house rules still apply.

## What each tool risks

| Tool | Risk to look for |
|---|---|
| `generate_mesh`, `generate_material`, `generate_procedural_model` | Texture content (blood, symbols, garbled text), shapes that copy a known IP, suggestive silhouettes |
| `generate_animation` | Sexualised or threatening motion, graphic violence |
| `search_asset` + `insert_asset` | Scripts and `require(id)` hidden inside, dependencies, whether the creator allows reuse |
| `upload_image`, `store_image` | Creates a moderated asset on the user's account |
| `save_place` | Writes everything, unreviewed assets included, into a new place version |

Inspect with `screen_capture`, `inspect_instance`, `search_game_tree`, `script_grep`/`script_read`, and read-only `execute_luau`.

## Staging

Put generated and inserted assets in `ServerStorage/_AssetStaging` first. ServerStorage doesn't replicate, so nothing unreviewed shows in a playtest. Move an asset into Workspace or ReplicatedStorage only once it passes. Move a failed one to `ServerStorage/_AssetQuarantine`: quarantine is not deletion, the user decides.

## Stop and ask first, every time

1. Uploading any image. Show the exact image.
2. Inserting a store asset that has a `Script`, `LocalScript` or `ModuleScript`, or loads code (`require(<number>)`, `loadstring`, `LinkedSource`). List the scripts and what they do.
3. Anything you rated **Do not upload**.
4. Third-party content with unknown rights: music, recordings, brands, fonts, textures from a URL.
5. `save_place` after adding assets, unless the user asked to save.
6. Replacing or deleting the user's content outside the staging folders.

The user can pre-approve one named kind for the current task ("upload the decals too"). Never assume it, and never carry it into another chat.

## Rate each asset

| Rating | Means | Then |
|---|---|---|
| **Pass** | No obvious concern (normal moderation still applies) | Show a capture, move it in when the user is happy |
| **Revise** | A specific, fixable risk | Fix it (safer prompt, swap material, recolour) and check again; at most two tries |
| **Do not upload** | A clear policy problem | Quarantine it, tell the user why |
| **Check policy** | Genuinely unsure | Quarantine it, name the Roblox rule to check |

Keep apart what Roblox actually prohibits, what depends on context or the experience's age rating, and what is only your caution. Don't invent bans Roblox doesn't have.

By default show each asset (or a batch of up to ~5 similar ones) and wait for the user's call. If the user says to just run it ("autopilot", "do them all"), move Pass assets in, retry Revise ones, quarantine the rest, and end with a short report: what passed, what's quarantined and why, the final prompts used.

## Prompting the generators

Most risk comes in through the prompt.

- Wear and age: rust, mud, oil stains, chipped paint, scorch marks, moss, water damage. Not blood, gore or wounds unless the user asks, and then warn first.
- Horror and combat without injury: flickering light, peeling paint, broken furniture.
- No brands, logos, named characters, real people, or "in the style of <franchise>".
- No text in textures. Generated text garbles, sometimes into offensive words. Put signs in a `SurfaceGui` with a `TextLabel` instead.
- No extremist or hate symbols, no realistic drugs or weapons modelled on real brands.
- Describe animations plainly: "overhead sword swing", "victory jump".
- Note the final prompt for each asset in your summary.

## Inserted store assets

- Before parenting anything outside staging, list every script inside it with its path. Never run or `require` imported code from `execute_luau`.
- Flag `require(<number>)`, `loadstring`, `getfenv`/`setfenv`, `HttpService` calls, `MarketplaceService` prompts, and scripts that clone themselves or hide in odd places. These are the usual backdoors in free models.
- Delete scripts the asset doesn't need (a chair doesn't need one), with the user's OK.
- Check part count and collision fidelity, as World Building says.

## Young players

Most Roblox players are young. Keep paid randomness honest (show the odds), avoid pressure to buy, and check the current Roblox policy on loot boxes and trading before building them.
