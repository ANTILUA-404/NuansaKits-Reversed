---
id: vfx
name: VFX
description: Use when making or fixing visual effects — explosions, slashes, hits, auras, fire, smoke, magic, portals, heals, weather, trails or beams — with ParticleEmitter, Beam, Trail, lights and meshes.
category: Design
icon: flame
---

# VFX

An effect is several cheap layers timed together, not one clever emitter. Build in layers, play it, look at it, adjust.

## Building blocks

- **Attachment**: anchor for emitters, beams, trails and lights. One per point the effect needs (Root, Tip, Muzzle).
- **ParticleEmitter**: `Rate = 0` + `:Emit(n)` for bursts; `Rate > 0` for loops. Shape it with `Size`/`Transparency` NumberSequences, `Lifetime`, `Speed`, `SpreadAngle`, `Drag`, `Acceleration`, `RotSpeed`, `LightEmission` (additive glow), `LightInfluence = 0` for self-lit magic, `Orientation`, `ZOffset`. Flipbooks: `FlipbookLayout` + `FlipbookMode` with a grid sprite sheet.
- **Beam**: between two attachments; `Width0/1`, `CurveSize0/1`, `Segments`, `TextureSpeed`, `TextureLength`. Lightning, lasers, tethers.
- **Trail**: follows an attachment pair; swords, dashes, projectiles. Short `Lifetime` (0.1–0.3 s), `WidthScale` taper.
- **PointLight/SpotLight**: a flash that tweens `Brightness` to 0. `Shadows = false` for effects.
- **Mesh shells**: Neon or ForceField `MeshPart`s (sphere, ring, cone) tweened in `Size` + `Transparency` for shockwaves and slashes.
- **Highlight**: hit flash on a character, removed after ~0.15 s.

## Recipes (layers, then timing)

- **Explosion**: flash light (0 → 0.1 s) · core fireball burst (Emit 15–25, life 0.3–0.6) · sparks (Emit 30, high speed, Drag 5, life 0.4) · debris (Emit 8, Acceleration -workspace.Gravity) · shockwave ring mesh (0.35 s, size ×6, fade) · smoke (Emit 10, life 1.5–3, slow, grows) · camera shake on nearby clients.
- **Slash**: crescent mesh or Beam arc (0.15 s sweep) · Trail on the blade · hit sparks at contact.
- **Hit**: white Highlight blink · small spark burst · 1–2 frame size pop.
- **Aura**: looping emitter at low Rate, upward Speed, LightEmission 1, plus a soft ring at the feet.
- **Heal**: rising sparkles (green/white), soft ring expanding outward, gentle light pulse.
- **Fire**: two emitters (core bright small, outer orange larger) + smoke above; flicker light Brightness with noise.
- **Portal**: rotating ring meshes in opposite directions + inward-pulling particles (negative Speed with Acceleration toward centre) + Beam swirl.
- **Weather**: emitter on a part above the camera that follows it on the client; never one giant world-sized emitter.

Timing: anticipation (small build-up 0.05–0.15 s), impact (brightest frame), follow-through (smoke/embers fade 0.5–2 s). Ease with Quad/Quint Out.

## Sprites and textures

- Use built-in textures where fine. For custom sprites (glow, spark, ring, slash streak, smoke puff), write SVGs to `icons/vfx/<name>.svg` (soft radial gradients, transparent background, white/greyscale so `Color` can tint them) and ask the user to render + upload from the Assets tab. Flipbooks: one SVG per frame, or a grid sheet.

## Architecture

- Effects are **client-side**. The server fires one RemoteEvent (`VFX:FireAllClients("Explosion", position, scale)`) and each client builds/plays the effect; the server never parents emitters itself for cosmetic effects.
- A `VFXService` client module with one function per effect, templates stored in `ReplicatedStorage.VFX`, and pooling for frequent effects (hits, muzzle flashes).
- Clean up: `Debris:AddItem(effect, maxLifetime)` or explicit `:Destroy()` after the longest layer finishes.

## Budget

- A one-shot effect under ~150 live particles; loops under ~60. Fewer, bigger particles beat many tiny ones.
- Turn off `Shadows` on effect lights; avoid many simultaneous lights.
- Skip effects beyond ~200 studs from the camera or scale them down.

## Verify

Place a test anchor in front of the camera, trigger the effect (playtest if it's runtime code), `screen_capture` at the impact moment with `camera_position`/`look_at_position`, describe what you see, adjust, and capture again. Remove the test anchor when done.
