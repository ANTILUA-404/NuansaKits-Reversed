---
id: performance
name: Performance & Optimizer
description: Use when the game lags, FPS drops, the server heartbeat is slow, memory climbs, or the user asks to optimize, profile or audit performance of a Roblox place.
category: Quality
icon: gauge
---

# Performance & Optimizer

Measure, find the top cost, fix it, measure again. Never "optimize" blind.

## 1. Measure the place

Run this audit with `execute_luau` (Edit datamodel) and report the numbers before proposing changes:

```lua
local counts = { parts = 0, unanchored = 0, meshParts = 0, unions = 0, preciseCollision = 0,
  shadows = 0, scripts = 0, localScripts = 0, lights = 0, particles = 0, decals = 0, models = 0 }
for _, d in workspace:GetDescendants() do
  if d:IsA("BasePart") then
    counts.parts += 1
    if not d.Anchored then counts.unanchored += 1 end
    if d.CastShadow then counts.shadows += 1 end
    if d:IsA("MeshPart") then counts.meshParts += 1
      if d.CollisionFidelity == Enum.CollisionFidelity.PreciseConvexDecomposition then counts.preciseCollision += 1 end
    elseif d:IsA("UnionOperation") then counts.unions += 1 end
  elseif d:IsA("Light") then counts.lights += 1
  elseif d:IsA("ParticleEmitter") then counts.particles += 1
  elseif d:IsA("Decal") or d:IsA("Texture") then counts.decals += 1
  elseif d:IsA("Model") then counts.models += 1 end
end
for _, d in game:GetDescendants() do
  local ok, class = pcall(function() return d.ClassName end)
  if ok and class == "Script" then counts.scripts += 1
  elseif ok and class == "LocalScript" then counts.localScripts += 1 end
end
counts.streaming = workspace.StreamingEnabled
return game:GetService("HttpService"):JSONEncode(counts)
```

Then playtest and read `get_console_output` for warnings. If the user can share MicroProfiler or Developer Console (F9 → Memory / Scripts) numbers, ask for them; they beat guesses.

## 2. Rank the suspects

Work top-down; stop when the measured problem is gone.

**Scripts (server heartbeat, client frame time)**
- Loops in `Heartbeat`/`RenderStepped`/`while true` that do `GetDescendants`, `FindFirstChild` chains, `Instance.new`, or raycasts every frame. Cache references, throttle to what is needed (10 Hz is plenty for most AI and proximity checks).
- `RenderStepped` for anything that is not camera or character-visual: move it to `Heartbeat` or `PreSimulation`.
- Leaked connections: per-player or per-character `:Connect` that is never disconnected. Symptom: memory and script time grow with session length.
- Busy-wait loops (`while not x do task.wait() end`). Replace with events or `:Wait()` on a signal.
- Hot math paths: add `--!native` to the top of compute-heavy ModuleScripts (pathfinding grids, procedural generation, custom physics) and type them.
- Large tables rebuilt every frame: reuse them (`table.clear`), preallocate with `table.create`.

**Physics**
- Unanchored parts that never need to move: anchor them.
- Decorative parts: `CanCollide = false`, `CanTouch = false`, `CanQuery = false`.
- MeshParts with `PreciseConvexDecomposition` that players never touch closely: use `Box` or `Hull`.
- Many touching unanchored assemblies: weld into fewer assemblies.
- `Touched` handlers on many parts: replace with spatial queries (`GetPartBoundsInBox`) on a timer, or `ZonePlus`-style region checks.

**Rendering (client FPS)**
- `CastShadow = false` on small and decorative parts.
- Too many lights with shadows: keep shadow-casting lights few; prefer `Future` lighting only if the art needs it.
- Particle emitters: lower `Rate`, `Lifetime`; disable when off-screen or far away.
- Many unique meshes and textures: reuse assets; set `RenderFidelity = Automatic` or `Performance` on distant detail.
- Huge transparent surfaces and overlapping glass are expensive.

**Memory and streaming**
- Enable `workspace.StreamingEnabled` for large maps. Set `ModelStreamingMode = Atomic` on models that must load whole, `Persistent` only where truly required. Client code must handle parts not existing yet (`WaitForChild` with timeout, `ChildAdded`).
- Destroy what you create (`:Destroy()`, not `Parent = nil`) and clear references.
- Object pools for frequently spawned things (projectiles, hit effects).

**Network**
- Remotes fired every frame: batch, throttle, or switch cosmetic data to `UnreliableRemoteEvent`.
- Replicating large tables: send deltas or IDs, not whole state.

## 3. Fix in small, reversible steps

- One category per change. Re-run the audit or playtest after each and report before/after numbers.
- Bulk property changes (anchoring, CastShadow): chunk them, `task.wait()` between batches, and list exactly which instances changed. Never touch parts tagged or named as dynamic (doors, vehicles, ragdolls) without checking.
- Do not delete content to "optimize" without asking.

## Report format

End with a table: issue, evidence (number or console line), fix, measured result.
