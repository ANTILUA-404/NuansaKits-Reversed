---
id: animation
name: Animation (Blender)
description: Use when making or changing character animations — emotes, dances, idles, walks, attacks, gestures — for R6, R15 or a captured custom rig, built in Blender and brought into Roblox Studio.
category: Design
icon: film
---

# Animation (Blender)

Animate in Blender on an armature that matches the Roblox rig joint-for-joint, export NuansaKits `.rbxanim.json`, preview it in the Assets tab, then turn it into a KeyframeSequence in Studio.

## Files you have

In the workspace:
- `.nuansakits/blender/nk_roblox.py` — Blender helper (`build_rig`, `export_animation`, `roblox_rotation`).
- `.nuansakits/rigs/*.json` — rigs: `r15`, `r6`, and any rig the user captured from a playtest (e.g. `zepeto`). Each has parts (size, colour) and joints (`part0`, `part1`, `c0`, `c1`).
- `.nuansakits/studio/import_animation.luau` — Studio importer (replace `__ANIM_JSON__` with the file's text).
- `animations/` — put finished `.rbxanim.json` files here. `animations/samples/` has working examples.

Pick the rig the user is animating for. If they say "my avatar" or name a captured rig, use that JSON; otherwise R15.

## 1. Build the rig in Blender (through the Blender MCP)

```python
import sys; sys.path.append(r"<workspace>/.nuansakits/blender")
import importlib, nk_roblox as nk; importlib.reload(nk)
bpy.context.scene.render.fps = 30
arm = nk.build_rig(r"<workspace>/.nuansakits/rigs/r15.json")   # armature + proxy body
```

- If the user imported an avatar (Assets → Animations → Import), `models/avatars/<id>.blend` already has the armature **with the real meshes** parented to the bones — open that instead of `build_rig` (`bpy.ops.wm.open_mainfile`), then `arm = bpy.data.objects["NK_<Name>"]`. Its rig JSON is `.nuansakits/rigs/<id>.json`. Stand-in boxes mark meshes Studio would not share.
- One bone per body part, named exactly like the Roblox part (`RightUpperArm`, `Right Arm`, …). Never rename bones.
- Each bone's rest frame **is** the joint frame, so a bone's quaternion rotation in Pose Mode equals the joint's `Motor6D.Transform`. Rotate with quaternions; `nk.roblox_rotation("Z", 90)` gives a rotation about the joint's Roblox axis.
- Axes: Roblox (x, y, z) = Blender (−x, z, y). The character faces −Y in Blender.

## 2. Animate

- Key every bone you move on its first and last frame. Key all bones on frame 1 so the start pose is explicit.
- Loops (idle, walk, dance): last pose equals the first. One-shots (attack, emote): return to rest at the end unless the game blends out.
- Use the anatomy: shoulders, elbows, hips, knees and the waist do most of the work. Keep elbows/knees bending one way. Add follow-through on the head and hands a few frames after the body.
- Timing at 30 fps: anticipation 3–6 frames, action 4–10, settle 6–12. Holds of 4+ frames read as intentional.
- R15 joints that matter: `Root` (LowerTorso), `Waist` (UpperTorso), `Neck` (Head), shoulders/elbows/wrists, hips/knees/ankles. R6 has only Torso, Head, arms and legs — no elbows or knees.
- Translate only the root (LowerTorso / Torso) for hops and crouches; other joints rotate only.

## 3. Export and preview

```python
nk.export_animation(arm, r"<workspace>/animations/wave.rbxanim.json", name="Wave", loop=True, priority="Action")
```

- Keyframe-only by default; pass `every=2` to bake every 2nd frame for complex or IK-driven motion.
- Priorities: `Core` < `Idle` < `Movement` < `Action` (< `Action2..4`). Emotes and attacks are `Action`; idles `Idle`; walks `Movement`.
- Tell the user it's in the **Assets → Animations** tab, where it plays on R6, R15 or their captured rig. Check it there yourself if you can describe it, then adjust.

## 4. Into Studio

Read `.nuansakits/studio/import_animation.luau`, replace `__ANIM_JSON__` with the exported file's text, and run it with `execute_luau`:

- **Edit datamodel**: creates `ServerStorage.NuansaKitsAnimations.<name>` (a KeyframeSequence). The user publishes it from the Animation Editor (or you upload it as an Animation asset after asking) to get a real `rbxassetid://` id.
- **Client datamodel during a playtest**: also registers it with `KeyframeSequenceProvider` and plays it on the player's character — the quickest way to see it in-game. The temporary id only works in this Studio session.

Prove it: after playing, read the moving part's position relative to the torso (as the importer's caller) or `screen_capture` in Edit mode on a dummy, and say what moved.

## 5. Use it in the game

```lua
local animator = humanoid:FindFirstChildOfClass("Animator")
local track = animator:LoadAnimation(animationInstance) -- Animation with the published AnimationId
track.Priority = Enum.AnimationPriority.Action
track:Play(0.15) -- fade in
```

- Load once per character and reuse the track; stop with a fade (`track:Stop(0.2)`).
- To replace defaults (walk/run/idle), edit the `Animate` script's StringValues or swap ids on `CharacterAdded`.
- Animations only play on characters whose owner can access the asset: publish under the same user/group that owns the experience.

## Report

Rig used, length, loop/priority, file path, and whether it was previewed in a playtest.
