---
id: modeling
name: 3D Modeling
description: Use when the user wants a 3D model, prop, vehicle, creature, character or any mesh — choosing between Roblox's AI mesh generation, a Blender build, or parts, and getting it into Studio at the right scale.
category: Design
icon: shapes
---

# 3D Modeling

Pick the cheapest route that meets the quality bar, build it, then prove it in Studio with a screenshot.

## 1. Choose the route

| Need | Route | Tools |
| --- | --- | --- |
| Quick prop, filler, "something that looks like X" | **Roblox AI mesh** | `generate_mesh` (textured, ≤ 20k tris, `segmentation` for named parts), `generate_texture` to re-skin, `generate_material` for MaterialVariants |
| Object the user wants to tune (size, colours, proportions) | **Procedural model** | `generate_procedural_model` (async) — exposes attributes |
| Hero asset, exact shape, matches a reference, vehicle/character that must look right | **Blender** | Blender MCP (bpy) → export → upload → `insert_asset` |
| Blocky/obby/architecture, Cartoon, Studded or Voxel style | **Parts** | `execute_luau` with Block and Wedge parts only, following `nk-build-quality` (no Ball/Cylinder unless the user asks, zero Z-fighting) |

Ask only if the choice is genuinely unclear; otherwise say which route you picked and why in one line. Run long generations with `async: true` and keep working; collect them with `wait_job_finished`.

## 2. Blender route

Blender must be open with its MCP add-on connected. Work in small, verifiable steps and look at the result (viewport screenshot / render) after each major step.

The Blender skills go deeper on each step: `nk-blender-core` (running bpy, Blender 5.x API changes), `nk-blender-retopology-uv` (cleaning AI or sculpted meshes, UVs), `nk-blender-texture-baking`, `nk-blender-game-optimization`, `nk-blender-character-rigging` (skinning to R15), `nk-blender-asset-qa` and `nk-blender-export-pipelines` (its `references/roblox.md` has the Creator Hub specs). This skill decides the route and gets the asset into Studio.

**Modeling rules**
- Model to real proportions with 1 Blender unit = 1 stud (the `roblox` FBX preset keeps that scale): a door is ~4 × 7 units, a character ~5 tall, a car ~14 long. For real-world references, 1 stud ≈ 0.28 m. The Studio importer can still rescale, so always check `Size` after import (section 3).
- Clean topology: no n-gons on curved surfaces, no stray verts, normals facing out (recalculate), no zero-area faces.
- Apply all transforms (location/rotation/scale) before export. Put the origin where the object should pivot (base centre for props, hinge for doors, axle for wheels).
- Triangle budget: **≤ 20,000 tris per mesh**. Small props 200–2,000, hero props ≤ 10,000. Decimate or retopo if over.
- One mesh per material/moving part. Wheels, doors, turrets are separate objects so they can be welded or jointed in Studio.
- One UV set, all UVs inside 0–1; no overlapping UVs for baked maps. Textures power of two: 256² for a ~5-stud prop, 512² at ~10 studs, 1024² at ~20 studs (Roblox allows up to 4096², but PBR maps are usually capped at 1024²).
- Before export, run `nk-blender-asset-qa` (`qa_check.py`, profile `roblox`) and fix what it reports: flipped normals, non-manifold edges, floating parts, unapplied scale.

**Export**
- FBX (or GLB) to `exports/<asset>/<asset>.fbx` in the workspace. Include only the objects that belong to the asset; triangulate on export.
- FBX settings: Apply Scalings = **FBX Unit Scale**, every other scale 1.0, Add Leaf Bones off, Bake Animation off. GLB needs no scale tricks. `nk-blender-export-pipelines` has these as the `roblox` and `roblox_gltf` presets.
- Bake textures to PNG next to it (`<asset>_color.png`, `_normal.png`, `_roughness.png`, `_metalness.png`). Normal maps are **OpenGL** tangent space. Roughness and metalness are separate 8-bit grayscale files: SurfaceAppearance has no packed ORM map.

**Into Studio**
- Before generating or inserting, follow the `nk-asset-safety` skill: safe prompts, staging in `ServerStorage/_AssetStaging`, and stopping to ask before uploads and saves.
- Upload with the user's chosen account: tell the user the file is in the Assets tab, or upload with `open_cloud_invoke` (`assetType: "Model"`, creator from the NuansaKits context) **after asking**. Poll the operation until it returns an asset id, then `insert_asset` with `assetType: "Model"`.
- Textures: upload PNGs as images, then on each MeshPart add a `SurfaceAppearance` with ColorMap/NormalMap/RoughnessMap/MetalnessMap (or set `TextureID` for a single colour map).

## 3. After it's in Studio (every route)

- `inspect_instance` the result: check `Size` matches the intended studs. If not, scale the whole model once with `Model:ScaleTo()` and note the factor for next time.
- Anchor static models. Collision: `CollisionFidelity = Box` or `Hull` for anything not walked on closely; `PreciseConvexDecomposition` only where players touch detail. Decorative pieces: `CanCollide/CanTouch/CanQuery = false`.
- `RenderFidelity = Automatic`. Name the model and its parts meaningfully; set `PrimaryPart`.
- Place it on the ground relative to what's there (raycast down or read the floor's top surface), not floating or sunk.
- `screen_capture` from two angles (pass `camera_position`/`look_at_position`) and describe what you see. Fix and recapture if it looks wrong.

## Report

Route used, triangle count (or AI generation), final size in studs, asset ids, and where it sits in the place.
