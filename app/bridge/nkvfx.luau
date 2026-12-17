--!strict
-- NKVfx: the effect pieces Claude Design creatures use, rebuilt with Roblox parts and particles.
-- Every effect cleans itself up. Built-in particle textures only, so nothing needs uploading.
-- Positions are world space; sizes are studs; colours are Color3 or "#rrggbb".
local TweenService = game:GetService("TweenService")
local RunService = game:GetService("RunService")
local Debris = game:GetService("Debris")

local NKVfx = {}

local SPARK = "rbxasset://textures/particles/sparkles_main.dds"
local SMOKE = "rbxasset://textures/particles/smoke_main.dds"

local function color(c: any): Color3
	if typeof(c) == "Color3" then
		return c
	end
	return Color3.fromHex(c)
end

local function folder(): Instance
	local f = workspace:FindFirstChild("NKVfx")
	if not f then
		f = Instance.new("Folder")
		f.Name = "NKVfx"
		f.Parent = workspace
	end
	return f
end

local function part(props: { [string]: any }): BasePart
	local p = Instance.new("Part")
	p.Anchored = true
	p.CanCollide = false
	p.CanQuery = false
	p.CanTouch = false
	p.CastShadow = false
	p.TopSurface = Enum.SurfaceType.Smooth
	p.BottomSurface = Enum.SurfaceType.Smooth
	for k, v in props do
		(p :: any)[k] = v
	end
	p.Parent = folder()
	return p
end

local function tween(inst: Instance, t: number, goal: { [string]: any }, style: Enum.EasingStyle?, dir: Enum.EasingDirection?)
	local tw = TweenService:Create(inst, TweenInfo.new(t, style or Enum.EasingStyle.Quad, dir or Enum.EasingDirection.Out), goal)
	tw:Play()
	return tw
end

--- Run `fn` after `t` seconds.
function NKVfx.after(t: number, fn: () -> ())
	task.delay(t, fn)
end

--- A flat ring on the ground that grows from r0 to r1 studs and fades (shockwave).
function NKVfx.shock(pos: Vector3, c: any, r0: number, r1: number, life: number, opacity: number?)
	local ring = part({
		Shape = Enum.PartType.Cylinder,
		Material = Enum.Material.Neon,
		Color = color(c),
		Transparency = 1 - (opacity or 0.8),
		Size = Vector3.new(0.15, r0 * 2, r0 * 2),
		CFrame = CFrame.new(pos + Vector3.new(0, 0.08, 0)) * CFrame.Angles(0, 0, math.pi / 2),
	})
	tween(ring, life, { Size = Vector3.new(0.05, r1 * 2, r1 * 2), Transparency = 1 })
	Debris:AddItem(ring, life + 0.1)
	return ring
end

--- A vertical ring facing `dir` (an impact ring in the air).
function NKVfx.vring(pos: Vector3, dir: Vector3, c: any, r0: number, r1: number, life: number, opacity: number?)
	local ring = part({
		Shape = Enum.PartType.Cylinder,
		Material = Enum.Material.Neon,
		Color = color(c),
		Transparency = 1 - (opacity or 0.8),
		Size = Vector3.new(0.12, r0 * 2, r0 * 2),
		CFrame = CFrame.lookAt(pos, pos + dir) * CFrame.Angles(0, math.pi / 2, 0),
	})
	tween(ring, life, { Size = Vector3.new(0.04, r1 * 2, r1 * 2), Transparency = 1 })
	Debris:AddItem(ring, life + 0.1)
	return ring
end

--- A burst of glowing sparks. opts: speed, dir (Vector3), spread (0..180 degrees), life, size, up.
function NKVfx.sparks(pos: Vector3, n: number, c: any, opts: { [string]: any }?)
	local o = opts or {}
	local holder = part({ Transparency = 1, Size = Vector3.new(0.2, 0.2, 0.2), CFrame = CFrame.new(pos) })
	local dir = (o.dir or Vector3.yAxis).Unit
	holder.CFrame = CFrame.lookAt(pos, pos + dir) * CFrame.Angles(-math.pi / 2, 0, 0)
	local att = Instance.new("Attachment")
	att.Parent = holder
	local e = Instance.new("ParticleEmitter")
	e.Texture = SPARK
	e.Color = ColorSequence.new(color(c))
	e.LightEmission = 1
	e.LightInfluence = 0
	e.Size = NumberSequence.new({ NumberSequenceKeypoint.new(0, o.size or 0.35), NumberSequenceKeypoint.new(1, 0) })
	e.Transparency = NumberSequence.new({ NumberSequenceKeypoint.new(0, 0), NumberSequenceKeypoint.new(1, 1) })
	local life = o.life or 0.7
	e.Lifetime = NumberRange.new(life * 0.6, life)
	e.Speed = NumberRange.new((o.speed or 12) * 0.5, o.speed or 12)
	local spread = o.spread or (o.dir and 40 or 180)
	e.SpreadAngle = Vector2.new(spread, spread)
	e.Acceleration = Vector3.new(0, -(o.gravity or 20), 0)
	e.Drag = 2
	e.Rate = 0
	e.Parent = att
	e:Emit(n)
	Debris:AddItem(holder, life + 0.3)
	return holder
end

--- Voxel debris: small cubes flung outward that fall and shrink. colours: list.
function NKVfx.debris(pos: Vector3, n: number, colours: { any }, opts: { [string]: any }?)
	local o = opts or {}
	local speed, size = o.speed or 10, o.size or 0.35
	for i = 1, n do
		local d = part({
			Size = Vector3.one * size * (0.7 + math.random() * 0.6),
			Color = color(colours[(i - 1) % #colours + 1]),
			Material = Enum.Material.SmoothPlastic,
			CFrame = CFrame.new(pos) * CFrame.Angles(math.random() * 6, math.random() * 6, math.random() * 6),
		})
		d.Anchored = false
		d.CanCollide = true
		local a = math.random() * math.pi * 2
		d.AssemblyLinearVelocity = Vector3.new(math.cos(a), 0.8 + math.random(), math.sin(a)) * speed * (0.5 + math.random() * 0.5)
		d.AssemblyAngularVelocity = Vector3.new(math.random(), math.random(), math.random()) * 12
		task.delay(0.6, function()
			tween(d, 0.5, { Size = Vector3.one * 0.01 })
		end)
		Debris:AddItem(d, 1.2)
	end
end

--- A spinning voxel rune circle on the ground: an outer ring of blocks, spokes and an inner ring.
function NKVfx.rune(pos: Vector3, c: any, radius: number, life: number, spin: number?)
	local m = Instance.new("Model")
	m.Name = "Rune"
	local col = color(c)
	local centre = CFrame.new(pos + Vector3.new(0, 0.06, 0))
	local pieces = {}
	local function block(cf: CFrame, s: Vector3)
		local b = part({ Material = Enum.Material.Neon, Color = col, Size = s, CFrame = centre * cf, Transparency = 1 })
		b.Parent = m
		table.insert(pieces, b)
	end
	local n = math.max(16, math.floor(radius * 3))
	for i = 1, n do
		local a = i / n * math.pi * 2
		block(CFrame.Angles(0, a, 0) * CFrame.new(0, 0, radius), Vector3.new(radius * 6.6 / n, 0.08, 0.25))
		if i % 2 == 0 then
			block(CFrame.Angles(0, a, 0) * CFrame.new(0, 0, radius * 0.62), Vector3.new(radius * 4 / n, 0.08, 0.18))
		end
	end
	for i = 1, 8 do
		block(CFrame.Angles(0, i / 8 * math.pi * 2, 0) * CFrame.new(0, 0, radius * 0.81), Vector3.new(0.18, 0.08, radius * 0.38))
		block(CFrame.Angles(0, (i + 0.5) / 8 * math.pi * 2, 0) * CFrame.new(0, 0, radius * 0.81) * CFrame.Angles(0, math.pi / 4, 0), Vector3.new(0.5, 0.08, 0.5))
	end
	m.Parent = folder()
	for _, b in pieces do
		tween(b, 0.25, { Transparency = 0.15 })
	end
	local t, conn = 0, nil
	local offsets = {}
	for i, b in pieces do
		offsets[i] = centre:ToObjectSpace(b.CFrame)
	end
	conn = RunService.Heartbeat:Connect(function(dt)
		t += dt
		local rot = centre * CFrame.Angles(0, t * (spin or 0.5), 0)
		for i, b in pieces do
			b.CFrame = rot * offsets[i]
		end
		if t > life then
			conn:Disconnect()
		end
	end)
	task.delay(math.max(0, life - 0.35), function()
		for _, b in pieces do
			tween(b, 0.35, { Transparency = 1 })
		end
	end)
	Debris:AddItem(m, life + 0.1)
	return m
end

--- A glowing dome (ForceField material reads like a fresnel shell). size: Vector3 diameters; an
--- ellipsoid (a Ball part is always round, so this is a block with a sphere mesh).
function NKVfx.dome(pos: Vector3, size: Vector3, c: any, life: number, hold: number?)
	local d = part({
		Material = Enum.Material.ForceField,
		Color = color(c),
		Size = size,
		CFrame = CFrame.new(pos),
		Transparency = 0,
	})
	local mesh = Instance.new("SpecialMesh")
	mesh.MeshType = Enum.MeshType.Sphere
	mesh.Scale = Vector3.one * 0.05
	mesh.Parent = d
	tween(mesh, 0.45, { Scale = Vector3.one }, Enum.EasingStyle.Back)
	task.delay(hold or (life - 0.45), function()
		tween(mesh, 0.45, { Scale = Vector3.one * 1.15 })
		tween(d, 0.45, { Transparency = 1 })
	end)
	Debris:AddItem(d, life + 0.2)
	return d
end

--- A vertical light pillar (healing beam) with a softer outer shell.
function NKVfx.pillar(base: Vector3, radius: number, height: number, c: any, life: number)
	local col = color(c)
	local made = {}
	for i, k in { 1, 1.45 } do
		local p = part({
			Shape = Enum.PartType.Cylinder,
			Material = Enum.Material.Neon,
			Color = col,
			Transparency = 1,
			Size = Vector3.new(height, radius * 2 * k * 0.85, radius * 2 * k * 0.85),
			CFrame = CFrame.new(base + Vector3.new(0, height / 2, 0)) * CFrame.Angles(0, 0, math.pi / 2),
		})
		tween(p, 0.2, { Transparency = i == 1 and 0.55 or 0.82, Size = Vector3.new(height, radius * 2 * k, radius * 2 * k) })
		task.delay(life - 0.3, function()
			tween(p, 0.3, { Transparency = 1 })
		end)
		Debris:AddItem(p, life + 0.1)
		table.insert(made, p)
	end
	return made
end

--- Motes rising in a column (spores, embers). opts: rate, speed, life, size, radius, height.
function NKVfx.motes(base: Vector3, colours: { any }, life: number, opts: { [string]: any }?)
	local o = opts or {}
	local holder = part({ Transparency = 1, Size = Vector3.new(o.radius or 3, 0.2, o.radius or 3) * 2, CFrame = CFrame.new(base) })
	local keys = {}
	for i, c in colours do
		table.insert(keys, ColorSequenceKeypoint.new(#colours == 1 and 0 or (i - 1) / (#colours - 1), color(c)))
	end
	if #keys == 1 then
		table.insert(keys, ColorSequenceKeypoint.new(1, keys[1].Value))
	end
	local e = Instance.new("ParticleEmitter")
	e.Texture = SPARK
	e.Color = ColorSequence.new(keys)
	e.LightEmission = 1
	e.Size = NumberSequence.new(o.size or 0.25)
	e.Transparency = NumberSequence.new({ NumberSequenceKeypoint.new(0, 1), NumberSequenceKeypoint.new(0.2, 0), NumberSequenceKeypoint.new(1, 1) })
	e.Lifetime = NumberRange.new(o.life or 2, (o.life or 2) * 1.4)
	e.Speed = NumberRange.new((o.speed or 4) * 0.6, o.speed or 4)
	e.EmissionDirection = Enum.NormalId.Top
	e.SpreadAngle = Vector2.new(10, 10)
	e.Rotation = NumberRange.new(0, 360)
	e.RotSpeed = NumberRange.new(-90, 90)
	e.Rate = o.rate or 30
	e.Shape = Enum.ParticleEmitterShape.Box
	e.Parent = holder
	task.delay(life, function()
		e.Enabled = false
	end)
	Debris:AddItem(holder, life + (o.life or 2) * 1.5)
	return holder
end

--- A little voxel model from a list of { x, y, z, colour } cells (units of `cell` studs), at `cf`.
function NKVfx.voxels(cells: { { any } }, cf: CFrame, cell: number?): Model
	local s = cell or 0.3
	local m = Instance.new("Model")
	m.Name = "Voxels"
	for _, v in cells do
		local b = part({ Size = Vector3.one * s, Color = color(v[4]), Material = Enum.Material.SmoothPlastic, CFrame = cf * CFrame.new(v[1] * s, v[2] * s, v[3] * s) })
		b.CastShadow = true
		b.Parent = m
	end
	m.Parent = folder()
	return m
end

--- Grow a model out of the ground and sink it back: up over `rise`, held, gone after `life`.
function NKVfx.rise(m: Model, rise: number, life: number)
	local pivot = m:GetPivot()
	local _, size = m:GetBoundingBox()
	local below = pivot * CFrame.new(0, -size.Y, 0)
	m:PivotTo(below)
	local v = Instance.new("CFrameValue")
	v.Value = below
	v.Changed:Connect(function(cf)
		m:PivotTo(cf)
	end)
	tween(v, rise, { Value = pivot }, Enum.EasingStyle.Back)
	task.delay(life - 0.4, function()
		tween(v, 0.4, { Value = below }, Enum.EasingStyle.Quad, Enum.EasingDirection.In)
	end)
	Debris:AddItem(m, life + 0.1)
	Debris:AddItem(v, life + 0.1)
end

--- Parts orbiting a centre: each { part, radius, height, angle, speed (rad/s) }; detached after life.
function NKVfx.orbit(centre: () -> Vector3, items: { { [string]: any } }, life: number, onEnd: ((BasePart, Vector3) -> ())?)
	local t, conn = 0, nil
	conn = RunService.Heartbeat:Connect(function(dt)
		t += dt
		local c = centre()
		for _, it in items do
			local a = it.angle + it.speed * t
			local p = c + Vector3.new(math.cos(a) * it.radius, it.height, math.sin(a) * it.radius)
			it.part.CFrame = CFrame.lookAt(p, Vector3.new(c.X, p.Y, c.Z))
		end
		if t >= life then
			conn:Disconnect()
			for _, it in items do
				if onEnd then
					onEnd(it.part, (it.part.Position - c).Unit)
				else
					it.part:Destroy()
				end
			end
		end
	end)
end

--- A pulsing coloured glow over a model (Highlight), faded out after `life`.
function NKVfx.glow(target: Instance, c: any, life: number, strength: number?)
	local h = Instance.new("Highlight")
	h.FillColor = color(c)
	h.OutlineTransparency = 1
	h.FillTransparency = 1
	h.DepthMode = Enum.HighlightDepthMode.Occluded
	h.Parent = target
	local t, conn = 0, nil
	conn = RunService.Heartbeat:Connect(function(dt)
		t += dt
		local k = math.sin(math.pi * math.min(1, t / life)) * (strength or 0.6) * (0.85 + 0.15 * math.sin(t * 25))
		h.FillTransparency = 1 - k
		if t >= life then
			conn:Disconnect()
			h:Destroy()
		end
	end)
	return h
end

--- Leaves (or any flat cubes) whirling in a cyclone around `centre`, then hurled along `throw`.
function NKVfx.cyclone(centre: Vector3, colours: { any }, n: number, radius: number, height: number, spinFor: number, throw: Vector3?)
	local items = {}
	for i = 1, n do
		local p = part({ Size = Vector3.new(0.5, 0.06, 0.5), Color = color(colours[(i - 1) % #colours + 1]), Material = Enum.Material.SmoothPlastic })
		table.insert(items, { p = p, a = math.random() * math.pi * 2, r = radius * (0.5 + math.random() * 0.5), y = math.random() * height, w = 2.5 + math.random() * 2 })
	end
	local t, conn = 0, nil
	conn = RunService.Heartbeat:Connect(function(dt)
		t += dt
		for _, it in items do
			if t < spinFor then
				it.a += it.w * dt
				local grow = math.min(1, t / 0.6)
				it.p.CFrame = CFrame.new(centre + Vector3.new(math.cos(it.a) * it.r * grow, it.y * grow, math.sin(it.a) * it.r * grow)) * CFrame.Angles(t * 7 + it.a, t * 5, 0)
			elseif throw then
				it.p.CFrame = it.p.CFrame + throw * dt
				it.p.Transparency = math.min(1, (t - spinFor) / 0.6)
			end
		end
		if t >= spinFor + (throw and 0.7 or 0) then
			conn:Disconnect()
			for _, it in items do
				it.p:Destroy()
			end
		end
	end)
end

return NKVfx
