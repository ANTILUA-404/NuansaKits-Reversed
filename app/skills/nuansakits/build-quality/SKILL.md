---
id: build-quality
name: Build Quality
description: Use for every build, map, prop, model or structure made of parts: the blocky-style rules (Block and Wedge only for Cartoon, Studded, Voxel and low-poly looks), the Z-fighting check, and the cross-check you run before saying a build is done.
category: Design
icon: shapes
---

# Build Quality

Two rules decide whether a build looks professional or broken: the right shapes for the style, and zero Z-fighting. Neither is optional, and neither is "done" until you have checked it.

## 1. Shapes follow the style

When the user asks for **Cartoon, Studded, Voxel, blocky, low-poly or "Roblox classic"** style:

- Build with **Block parts** (`Part`, Shape `Block`), **WedgePart** and **CornerWedgePart** only.
- **No Ball, Cylinder or round meshes**: no round trunks, round lamps, round wheels or dome roofs. Only use them if the user asks for round shapes in so many words.
- Make curves from steps: a curved roof or an arch is a row of wedges or stepped blocks; a "round" tree trunk is a square block (optionally with chamfered wedge corners); a wheel is an octagon of blocks and wedges.
- Keep it on a grid: sizes and positions on 0.5 or 1 stud steps (0.25 for small details), rotations in 90° (or 45° for diagonals). Even edges and equal gaps are what make blocky builds read as intentional.
- Studded style: `Material = Plastic` or `SmoothPlastic` with the stud surface/`MaterialVariant` the place already uses; don't mix studded and smooth on the same object unless the style does.
- A limited palette (3 to 5 colours per object) with one accent. Shade with a slightly darker colour on lower/inner pieces, not with extra parts.

Other styles (realistic, stylised-smooth) may use any shape, but the Z-fighting rules below always apply.

## 2. Zero Z-fighting

Z-fighting is the flicker you see when two faces sit in the same plane, face the same way and overlap: walls crossing into each other, a floor laid over another floor, a detail plate pressed flush into a wall, two parts stacked at the same spot. It makes a build look broken. Rules:

- **Walls meet, they don't overlap.** At a corner, one wall runs the full length and the other stops at its face (butt joint), or both are cut to meet. Never two walls passing through each other with flush tops or faces.
- **No duplicates.** Never two parts with the same size at the same CFrame. Check after copying, mirroring or generating in loops.
- **Flush is fine only edge to edge.** Two parts may share a plane when they sit side by side and do not overlap (a tiled floor). If they overlap at all, one of them must be trimmed.
- **Details stand proud.** A trim, plate, sign, window frame or stripe on a surface sticks out at least **0.05 studs** (0.1 for big surfaces seen from far away), or is cut into the surface so the faces don't share a plane. A 0.001 or 0.01 offset still flickers at distance: don't "fix" with tiny nudges.
- **Floors and roofs**: one surface per level. If a rug or a path sits on a floor, raise it at least 0.05 studs or make it the floor piece itself.
- **Decals and textures** go on the part that owns that face, never on a second part placed flush in front of it.
- Transparent parts (glass) overlapping a frame flush also flicker: inset the glass into the frame instead.

## 3. Check it before you say "done"

Run this after every build step that adds or moves parts, with `ROOT` set to the Model or Folder you built (`execute_luau`, Edit mode). It lists every pair of parts whose faces Z-fight, plus the round shapes in a blocky build.

```lua
local ROOT = workspace -- the Model or Folder you just built
local BLOCKY = true -- false when the style allows round shapes
local PLANE_EPS, MIN_OVERLAP = 0.01, 0.02

local function rect(c, n, u, hu, v, hv)
	return { c = c, n = n, d = n:Dot(c), u = u, hu = hu, v = v, hv = hv }
end

local function facesOf(p)
	local cf, s = p.CFrame, p.Size
	local X, Y, Z, P = cf.XVector, cf.YVector, cf.ZVector, cf.Position
	local hx, hy, hz = s.X / 2, s.Y / 2, s.Z / 2
	local f = {}
	if p:IsA("WedgePart") then
		table.insert(f, rect(P - Y * hy, -Y, X, hx, Z, hz))
		table.insert(f, rect(P + Z * hz, Z, X, hx, Y, hy))
		table.insert(f, rect(P + X * hx, X, Y, hy, Z, hz))
		table.insert(f, rect(P - X * hx, -X, Y, hy, Z, hz))
		table.insert(f, rect(P, (Y * s.Z - Z * s.Y).Unit, X, hx, (Y * s.Y + Z * s.Z).Unit, math.sqrt(s.Y ^ 2 + s.Z ^ 2) / 2))
	elseif p:IsA("Part") and p.Shape == Enum.PartType.Block then
		for _, a in { { X, hx, Y, hy, Z, hz }, { Y, hy, X, hx, Z, hz }, { Z, hz, X, hx, Y, hy } } do
			table.insert(f, rect(P + a[1] * a[2], a[1], a[3], a[4], a[5], a[6]))
			table.insert(f, rect(P - a[1] * a[2], -a[1], a[3], a[4], a[5], a[6]))
		end
	end
	return f
end

local function overlaps(a, b)
	for _, ax in { a.u, a.v, b.u, b.v } do
		local ra = math.abs(a.u:Dot(ax)) * a.hu + math.abs(a.v:Dot(ax)) * a.hv
		local rb = math.abs(b.u:Dot(ax)) * b.hu + math.abs(b.v:Dot(ax)) * b.hv
		if ra + rb - math.abs((a.c - b.c):Dot(ax)) < MIN_OVERLAP then
			return false
		end
	end
	return true
end

local function bounds(p)
	local cf, h = p.CFrame, p.Size / 2
	local e = Vector3.new(
		math.abs(cf.XVector.X) * h.X + math.abs(cf.YVector.X) * h.Y + math.abs(cf.ZVector.X) * h.Z,
		math.abs(cf.XVector.Y) * h.X + math.abs(cf.YVector.Y) * h.Y + math.abs(cf.ZVector.Y) * h.Z,
		math.abs(cf.XVector.Z) * h.X + math.abs(cf.YVector.Z) * h.Y + math.abs(cf.ZVector.Z) * h.Z
	)
	return cf.Position - e, cf.Position + e
end

local items, round, other = {}, {}, 0
for _, d in (ROOT == workspace and workspace:GetDescendants() or ROOT:GetDescendants()) do
	if d:IsA("BasePart") and not d:IsA("Terrain") and d.Transparency < 1 then
		if d:IsA("Part") and d.Shape ~= Enum.PartType.Block then
			table.insert(round, d:GetFullName())
		end
		local f = facesOf(d)
		if #f == 0 then
			other += 1
		else
			local lo, hi = bounds(d)
			table.insert(items, { p = d, f = f, lo = lo, hi = hi })
		end
	end
end
table.sort(items, function(a, b) return a.lo.X < b.lo.X end)

local fights = {}
for i, A in items do
	for j = i + 1, #items do
		local B = items[j]
		if B.lo.X > A.hi.X + 0.05 then break end
		if B.lo.Y <= A.hi.Y + 0.05 and B.hi.Y >= A.lo.Y - 0.05 and B.lo.Z <= A.hi.Z + 0.05 and B.hi.Z >= A.lo.Z - 0.05 then
			local hit = false
			for _, a in A.f do
				for _, b in B.f do
					if a.n:Dot(b.n) > 0.999 and math.abs(a.d - b.d) < PLANE_EPS and overlaps(a, b) then
						hit = true
						break
					end
				end
				if hit then break end
			end
			if hit then
				table.insert(fights, A.p:GetFullName() .. "  <->  " .. B.p:GetFullName())
			end
		end
	end
end

local out = { ("checked %d parts (%d meshes/other shapes not checked)"):format(#items, other), ("Z-fighting pairs: %d"):format(#fights) }
for k = 1, math.min(#fights, 40) do table.insert(out, "  " .. fights[k]) end
if BLOCKY and #round > 0 then
	table.insert(out, ("Round parts in a blocky build: %d"):format(#round))
	for k = 1, math.min(#round, 15) do table.insert(out, "  " .. round[k]) end
end
return table.concat(out, "\n")
```

Wedge side faces are checked as full rectangles, so a pair reported only through a wedge's triangular side may be a false alarm: look at it before changing it. MeshParts, Unions and CornerWedges are not checked by the script; look at those in the captures.

Fix every pair: trim one part so the faces only meet at an edge, remove the duplicate, or move the detail out by at least 0.05 studs. Then run the check again until it reports **0**.

## 4. Look at it and judge it honestly

After the check passes, `screen_capture` the build from **at least three angles**: front three-quarter, the opposite side, and close up on the most detailed part (pass `camera_position` and `look_at_position`). Add a top-down view for maps. Then go through this list and answer each point truthfully:

- **Silhouette**: is the shape right and recognisable from far away? Proportions match the reference or the request?
- **Smallest details**: every trim, window, edge, handle and corner is there, aligned, equal in size where it should be, and not floating or sunk.
- **Joins**: no gaps, no parts poking through other parts, nothing hovering above the ground.
- **Flicker**: no striped or shimmering surfaces in the captures.
- **Style**: shapes and palette match the style (blocky means no round parts).

If any answer is no, or the build simply looks plain or clumsy, fix it or rebuild that part and capture again. Repeat until it is genuinely good. Never tell the user a build is finished ("Sudah", "Done", "Selesai") before the Z-fighting check reports 0 and the captures pass this list. In the reply, say that you ran the check and what it found.
