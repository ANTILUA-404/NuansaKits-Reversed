---
id: claude-design
name: Claude Design bridge
description: Use when the user imports a Claude Design creature or prop (a Project HTML export) into Roblox — connecting its rig and moves for conversion, or rebuilding its skills and VFX in Studio with NKVfx.
category: Design
icon: box
---

# Claude Design → Roblox

The user makes a creature in Claude Design (claude.ai/design) and exports **Share → Project HTML (.zip)**. NuansaKits' **Claude Design** panel unpacks it into `imports/<slug>/`, runs the page with a hook and a converter, and writes `imports/<slug>/roblox/`:

- `parts.glb`: one mesh per bone, in studs, palette texture, under 20k triangles per part.
- `rig.json`: `rig[]` of `{ name, parent, joint, centre, size }` (studs, rest pose). `RootPart` is the top.
- `moves.json`: every move and skill pose sampled as Motor6D transforms (`tracks[bone][frame] = [qx, qy, qz, qw, px, py, pz]`).

The panel uploads the model (the user's account, their click), inserts it, and rigs it in Studio: Motor6Ds, an AnimationController and a KeyframeSequence per move in `ServerStorage.NuansaKitsAnimations.<model>`. Two jobs come to you.

## Job 1: connect a page the panel could not read (`nk-hook.js`)

When the panel says the hook is missing, read the page (`imports/<slug>/<name>.html`, the largest one) and write `imports/<slug>/nk-hook.js`. It is pasted at the end of the page's own module script, so it sees the page's variables. It must set:

```js
window.__nk = {
  THREE,                 // the page's three.js namespace
  model,                 // the creature's root Object3D
  name: "Autumn Forest Stag",
  bones: [               // every joint that moves, parents before children is not required
    { name: "Body", obj: rig.root, parent: null },
    { name: "Neck", obj: rig.neck, parent: "Body" },
    // ...
  ],
  moves: {               // one entry per move and per skill
    walk:  { label: "Walk", kind: "move", loop: true, start: 2, pose: (t) => applyPose(ANIMS.walk(t)) },
    storm: { label: "Leaf Storm", kind: "skill", loop: false, length: 3.4, pose: (t) => applyPose(ANIMS.storm(t)) },
  },
  rest: () => applyPose(ZERO),   // the bind pose
};
```

- `pose(t)` must set the bones for time `t` and nothing else (no VFX, no camera).
- Give `length` for one-shots; for loops leave it out and the converter finds the period (or cross-fades an 8 s loop when the move never repeats).
- Bone names become Roblox part and Motor6D names: PascalCase, unique, no spaces.
- Meshes that are display only (shadows, ground, grass tufts) should not sit under a bone; if they must, set `mesh.userData.nkSkip = true` in the hook.
- Then tell the user to press **Convert** again in the panel.

## Job 2: rebuild the skills and VFX in Studio

The page's VFX are JavaScript (shaders, instanced particles, canvas textures): they cannot be exported, so rebuild each skill in Studio with **NKVfx** (`ReplicatedStorage.NuansaKits.NKVfx`, installed by the panel). Read the page's skill code first: its timings, colours, counts and sizes are the spec. Never guess them.

1. **Find each skill** in the page: its length, its events (time → effect function), and what each effect function spawns.
2. **Convert positions.** Page units × the page's unit scale (`U`, metres per unit) ÷ 0.28 = studs, × the rig's import `scale` (in the panel's Studio result). Place effects relative to the creature: `root.CFrame` (`model.RootPart`) for position and facing; the page's forward axis becomes the creature's look direction (check which way the head points in the page: often −X).
3. **Map effects to NKVfx:**

| In the page | NKVfx |
|---|---|
| ground shock ring that grows and fades | `NKVfx.shock(pos, colour, r0, r1, life, opacity)` |
| ring in the air at an impact | `NKVfx.vring(pos, dir, colour, r0, r1, life)` |
| additive spark points flung outward | `NKVfx.sparks(pos, n, colour, { speed, dir, spread, life, size })` |
| voxel debris cubes | `NKVfx.debris(pos, n, { colours }, { speed, size })` |
| rune circle texture on the ground | `NKVfx.rune(pos, colour, radius, life, spin)` |
| fresnel dome / ward | `NKVfx.dome(pos, Vector3 size, colour, life, hold)` |
| light pillar | `NKVfx.pillar(base, radius, height, colour, life)` |
| rising spores, embers, motes | `NKVfx.motes(base, { colours }, life, { rate, speed, size, radius })` |
| voxel spikes or sprouts that grow from the ground | `NKVfx.voxels(cells, cf, cell)` then `NKVfx.rise(model, rise, life)` |
| plates or shards orbiting the body | parts + `NKVfx.orbit(centreFn, items, life, onEnd)` |
| leaf cyclone, then thrown | `NKVfx.cyclone(centre, { colours }, n, radius, height, spinFor, throwVelocity)` |
| body glows a colour | `NKVfx.glow(model, colour, life)` |

4. **Write one ModuleScript** `<Model>Skills` next to the model (or in ReplicatedStorage): `play(model, skillId)` loads the skill's KeyframeSequence (published Animation id when the user has one, else `KeyframeSequenceProvider:RegisterKeyframeSequence` while testing), plays it on the model's Animator, and schedules the effects at the page's event times with `task.delay`. Keep each skill a small function. Effects are cosmetic: run them on clients in a real game (a RemoteEvent tells clients to play skill X at a CFrame); damage and hit checks stay on the server.
5. **Check it**: start a playtest, call the skill, and capture the viewport at the moment of each event. Compare with the page (the panel shows it) and fix sizes, colours and timing until they match.

## Ask Claude Design for convertible pages

New projects convert without your help when the user adds this to their Claude Design prompt (the panel has a copy button):

> For export: keep every moving part under named rig groups (root > body > neck > head …, hip > knee per leg). Keep moves as pure functions of time that only pose the rig, and skills' VFX separate from the rig. At the end of the script set `window.__nk = { THREE, model, name, bones: [{ name, obj, parent }], moves: { id: { label, kind: "move" | "skill", loop, length, pose(t) } }, rest() }`.
