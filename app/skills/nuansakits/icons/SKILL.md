---
id: icons
name: Icon Generator
description: Use when the game UI needs icons — currencies, items, abilities, buttons, badges, game passes, developer products — or flat sprites for VFX; write an icon set spec that NuansaKits' Icon Generator draws, checks, exports and uploads.
category: Design
icon: image
---

# Icon Generator

Never use emoji or text characters as icons in UI (a coin, heart, lock or gear in a TextLabel). Emoji render differently per platform, cannot match the game's style and look amateur. Text is for words and numbers only ("1,250", "Shop"). Icons are images in ImageLabels/ImageButtons.

Icons are **specs, not drawings**. You write a JSON icon set; NuansaKits draws every icon from it as a vector, so a set stays consistent and the user can restyle or recolour it in the Icon Generator (title bar → Icons) without asking you again. Do not hand-write SVG for UI icons.

## The file

One set per file: `icons/<slug>.icons.json` in the workspace (`slug`: lowercase words joined by dashes, e.g. `icons/ninja-abilities.icons.json`). The Icon Generator opens it as soon as it is written. To change a set, edit its file in place and leave `versions` and `uploads` untouched.

```json
{
  "version": 1,
  "name": "Ninja Abilities",
  "prompt": "the user's request, in their words",
  "kind": "ability",
  "style": "sticker",
  "palette": "auto",
  "variation": 0.5,
  "base": { "frame": { "shape": "blob" }, "glyph": { "scale": 0.66 } },
  "icons": [
    { "name": "Dash", "frame": { "fill": ["#7fdcff", "#2a8fd6"] }, "glyph": { "name": "speed", "color": ["#ffffff", "#e6f4ff"] } },
    { "name": "Fire Jutsu", "frame": { "fill": ["#ff9a3d", "#e2430f"] }, "glyph": { "name": "flame", "color": ["#fff3c4", "#ffd36b"] }, "accent": { "name": "sparkle" } }
  ]
}
```

Each icon is `set defaults (kind, style, palette) → base → the icon's own fields`; later wins.

- `kind`: `item`, `ability`, `currency`, `button`, `badge`, `gamepass`, `product`.
- `variation`: 0 centred and upright; 0.5 each icon gets a different composition (tilt, an oversized symbol, a corner accent, rays/halo/sparkles); 1 wild. `seed` (a number) picks the composition; the user's Shuffle changes it.

## Style: pick one, honour it

A style fills in the whole look (frame shape, border, bevel, shading, shine, effects). Set `style` and spend your effort on symbols, colours and composition; only override look fields the request asks for.

| `style` | Look | Suits |
|---|---|---|
| `glossy` | gradient frame, top shine, rim, dark outline | simulators, tycoons, shops |
| `flat` | plain fills, no shine | clean menus, settings |
| `outline` | line symbol on a dark tile | thin modern HUDs |
| `clay` | soft 3D shading, thick base, deep shadow | cosy, casual, pets, kids |
| `neon` | glowing lines on a dark grid | sci-fi, cyber, night, rhythm |
| `sticker` | white cut-out border, cel shading, shine spot | playful, meme, anime, obbies |
| `gem` | faceted frame, metal rim, sparkles | rare items, premium currency, loot |
| `minimal` | the symbol alone | currency beside numbers, tiny HUD marks |
| `badge` | scalloped seal, beaded ring, rays | badges, achievements, passes |
| `pixel` | sampled on a grid, few colours | retro, 8-bit, roguelikes |

- The user's style wins, for every icon. With none given, choose what suits the game; don't default to glossy by habit.
- One set = one style, one frame shape, one outline. Only symbols and colours vary between icons.

## Palettes

`palette` recolours after design and keeps each icon's hue, so choose hues by meaning: fire orange/red, ice cyan/blue, lightning yellow, nature green, poison purple-green, holy gold, shadow purple, health red, mana blue.

`auto` (yours, the default), `vibrant`, `pastel`, `dark`, `monochrome`, `rarity` (give each icon `"rarity"`: `common`, `uncommon`, `rare`, `epic`, `legendary`), `custom` (set `"colors": [main, accent]`).

## Fields (all optional; 0–1 amounts unless said)

- `frame`: `shape` (`rounded`, `circle`, `square`, `hexagon`, `octagon`, `shield`, `diamond`, `blob`, `seal`, `star`, `none`), `fill` [top, bottom], `gradient` (`linear`, `radial`, `diagonal`, `solid`), `border` {`width` (units of a 100 box, 2–5), `color`, `metal`, `style`: `solid`/`double`/`dashed`}, `bevel`, `depth`, `rim`, `pattern` {`kind`: `stripes`/`dots`/`grid`/`checker`/`facets`, `opacity`}, `ring` {`width`, `ornament`: `dots`/`notches`}, `ribbon` {`text` (≤12 characters, words only), `fill`}.
- `glyph`: `name` (a symbol below) or `d` (an SVG path in a 100×100 box, filled, bold, centred, about 80 units across), `color` [top, bottom], `outline` {`width`, `color`}, `scale` (0.55–0.75 reads best), `offset` [x, y], `rotate` (degrees), `shading` (`gradient`, `flat`, `cel`, `soft`, `metal`, `line`), `highlight`, `depth`.
- `accent`: a small second symbol in a corner: {`name`, `color`, `scale` 0.2–0.35, `offset` like [28, -28]}. A sparkle by a gem, a flame by a sword.
- `effects`: {`rays`, `halo`, `sparkles`, `color`} behind the symbol. `shine`, `shineShape` (`band`, `streak`, `spot`), `shadow`, `glow` {`on`: `frame`/`symbol`/`lines`}.
- `tag`: {`text` (1–4 characters: `x2`, `+5`, `VIP`), `fill`}. Never emoji.

Symbols: heart, star, sparkle, bolt, flame, droplet, coin, gem, shield, sword, key, lock, gift, crown, plus, cross, check, home, arrowUp, gear, paw, skull, potion, trophy, clock, leaf, music, speed, bag, snowflake. Anything else: draw it with `d` (one bold silhouette; holes as counter-clockwise subpaths).

## Legibility and Roblox sizes

- Seen at 32–64 px on phones: one simple, big symbol; a dark outline unless the style has none; at least about 3:1 contrast between symbol and frame. A `minimal` icon needs an outline or it vanishes on light or dark panels.
- Badges and game passes are cropped to a circle by Roblox: use `kind` `badge`/`gamepass`, a circle or seal frame, symbol scale under 0.72.
- Exports: transparent PNG 512, 256, 128, 64 and SVG. Hotbar/ability 64–96 px on screen, inventory 64–128, currency 16–32 beside numbers, buttons 32–64, badge/pass/product uploads 512.

## Hand-off

After writing the file, say in one line what you made and tell the user to open **Icons** in the title bar: it shows checks (padding, circle crop, contrast), lets them restyle, then exports, uploads (their account, their click) and inserts ImageLabels into Studio. When they give you `rbxassetid://…` ids, use them in `ImageLabel.Image` / `ImageButton.Image` with `ScaleType = Fit` and a `UIAspectRatioConstraint`, never stretched.

For VFX particle sprites (not UI icons) a hand-written SVG under `icons/vfx/` is still right: white or greyscale only, radial gradient from an opaque centre to a transparent edge, no outline; render it from the Assets tab.
