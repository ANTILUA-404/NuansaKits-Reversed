---
id: building
name: World Building
description: Use when creating or editing maps, props, models, terrain, lighting or level layout in the Workspace, including procedural generation.
category: Design
icon: box
---

# World Building

Build clean, organised, performant geometry that a human builder would be happy to keep editing.

## Organisation

- Group into Models/Folders by area and purpose: `Workspace.Map.Lobby.Props`, not loose parts at the root.
- Set `PrimaryPart` on models you'll move; pivot with `:PivotTo()`.
- Name things. Tag gameplay objects with `CollectionService` (`Door`, `Checkpoint`, `KillBrick`) so scripts find them by tag, not by name.

## Geometry defaults

- `Anchored = true` unless it must move.
- Decorative parts: `CanCollide`, `CanTouch`, `CanQuery` false; `CastShadow` false for small details.
- Snap to a grid (0.25 or 1 stud) and keep rotations clean (multiples of 15°/90°) unless organic.
- Use materials and `MaterialVariant`s already in the place before adding new ones; keep the palette consistent.
- Prefer MeshParts or Models from `search_asset`/`insert_asset` for complex props; check their part count and collision fidelity after inserting. Follow the `nk-asset-safety` skill for inserted and generated assets: stage them in `ServerStorage/_AssetStaging` and list any scripts before using them.

## Creating many parts

- Use `execute_luau` and **chunk**: build each batch in a Model parented to `nil`, parent the batch, then `task.wait()`. Keep batches ~500–1000 parts.
- Seed randomness (`Random.new(seed)`) so the user can regenerate the same layout.
- Record what you created (a Folder per generation run) so it can be removed in one step.

## Terrain and lighting

- Terrain: `workspace.Terrain:FillBlock`, `FillBall`, `FillRegion` with chunked regions; don't fill huge volumes in one call.
- Lighting: tune `Lighting` properties and `Atmosphere`, `Sky`, `ColorCorrection`, `Bloom` together; describe the mood you're aiming for. Keep shadow-casting `PointLight`/`SpotLight` count low.

## Verify

- Follow `nk-build-quality`: blocky styles use only Block and Wedge parts, run its Z-fighting check until it reports 0, and judge the captures before you say it's done.
- `screen_capture` from a couple of camera positions (pass `camera_position` / `look_at_position`).
- Playtest-walk the space: spawn location sensible, no gaps to fall through, doors and paths wide enough for characters.
