-- NuansaKits bridge: rig a creature imported from Claude Design.
-- Needs the model in the place (inserted from its uploaded asset, or File > Import 3D of parts.glb):
-- MeshParts named after the bones in rig.json. Builds a RootPart, Motor6Ds at the joints, an
-- AnimationController with an Animator, and a KeyframeSequence per move under
-- ServerStorage.NuansaKitsAnimations.<model>. Placeholders are filled by NuansaKits.
local HttpService = game:GetService("HttpService")
local ServerStorage = game:GetService("ServerStorage")
local Selection = game:GetService("Selection")

local RIG = HttpService:JSONDecode([==[__RIG_JSON__]==])
local MOVES = HttpService:JSONDecode([==[__MOVES_JSON__]==])
local MODEL_NAME = "__MODEL_NAME__"

local bones = {}
for _, b in RIG.rig do
	bones[b.name] = b
end

-- The model: the selection, else a model with that name, else any model holding a "Body"-like part.
local function holdsRig(m)
	local hits = 0
	for _, d in m:GetDescendants() do
		if d:IsA("BasePart") and bones[d.Name] then
			hits += 1
		end
	end
	return hits >= 2
end
local model
for _, s in Selection:Get() do
	local m = s:IsA("Model") and s or s:FindFirstAncestorOfClass("Model")
	if m and holdsRig(m) then
		model = m
		break
	end
end
if not model then
	local named = workspace:FindFirstChild(MODEL_NAME, true)
	if named and named:IsA("Model") and holdsRig(named) then
		model = named
	end
end
if not model then
	for _, d in workspace:GetDescendants() do
		if d:IsA("Model") and holdsRig(d) then
			model = d
			break
		end
	end
end
if not model then
	return HttpService:JSONEncode({ ok = false, error = "No model with the creature's parts found. Insert it (or select it) first." })
end
model.Name = MODEL_NAME

-- Parts by bone name (the importer may nest them), flattened into the model.
local parts = {}
for _, d in model:GetDescendants() do
	if d:IsA("BasePart") and bones[d.Name] and not parts[d.Name] then
		parts[d.Name] = d
	end
end
for _, p in parts do
	p.Parent = model
end
for _, d in model:GetChildren() do
	if (d:IsA("Model") or d:IsA("Folder")) and #d:GetDescendants() == 0 then
		d:Destroy()
	end
end

-- The importer may rescale: measure it on the biggest part, then place rig points in the world.
local ref, refSize
for name, p in parts do
	local b = bones[name]
	if b.size and (not ref or p.Size.Magnitude > refSize) then
		ref, refSize = name, p.Size.Magnitude
	end
end
local rb = bones[ref]
local scale = parts[ref].Size.Y / math.max(rb.size[2], 1e-3)
local offset = parts[ref].Position - Vector3.new(rb.centre[1], rb.centre[2], rb.centre[3]) * scale
local function world(v)
	return Vector3.new(v[1], v[2], v[3]) * scale + offset
end

-- Root: an invisible anchored part at the top joint; everything else hangs off Motor6Ds.
local old = model:FindFirstChild("RootPart")
if old then
	old:Destroy()
end
local root = Instance.new("Part")
root.Name = "RootPart"
root.Size = Vector3.new(1, 1, 1) * math.max(scale, 0.2)
root.Transparency = 1
root.CanCollide = false
root.CanQuery = false
root.CanTouch = false
root.Anchored = true
root.CFrame = CFrame.new(world(bones.RootPart.joint))
root.Parent = model
parts.RootPart = root
model.PrimaryPart = root

local joints = 0
for _, b in RIG.rig do
	local p1 = parts[b.name]
	if b.parent and p1 then
		local p0 = parts[b.parent]
		for _, m in p1:GetChildren() do
			if m:IsA("Motor6D") or m:IsA("Weld") or m:IsA("WeldConstraint") then
				m:Destroy()
			end
		end
		p1.Anchored = false
		p1.Massless = true
		p1.CanCollide = false
		local j = CFrame.new(world(b.joint))
		local m = Instance.new("Motor6D")
		m.Name = b.name
		m.Part0 = p0
		m.Part1 = p1
		m.C0 = p0.CFrame:Inverse() * j
		m.C1 = p1.CFrame:Inverse() * j
		m.Parent = p0
		joints += 1
	end
end

local ac = model:FindFirstChildOfClass("AnimationController") or Instance.new("AnimationController")
ac.Parent = model
if not ac:FindFirstChildOfClass("Animator") then
	Instance.new("Animator").Parent = ac
end

-- Moves as KeyframeSequences, posed over the joint tree.
local children = {}
for _, b in RIG.rig do
	if b.parent then
		children[b.parent] = children[b.parent] or {}
		table.insert(children[b.parent], b.name)
	end
end
local store = ServerStorage:FindFirstChild("NuansaKitsAnimations") or Instance.new("Folder")
store.Name = "NuansaKitsAnimations"
store.Parent = ServerStorage
local folder = store:FindFirstChild(MODEL_NAME) or Instance.new("Folder")
folder.Name = MODEL_NAME
folder.Parent = store

local made = {}
for id, mv in MOVES do
	local kfs = Instance.new("KeyframeSequence")
	kfs.Name = mv.name or id
	kfs.Loop = mv.loop ~= false
	kfs.Priority = Enum.AnimationPriority[mv.priority or "Action"] or Enum.AnimationPriority.Action
	kfs:SetAttribute("Move", id)
	kfs:SetAttribute("Kind", mv.kind or "move")
	for _, k in mv.keyframes do
		local kf = Instance.new("Keyframe")
		kf.Time = k.time
		local function add(parentInst, name)
			local pose = Instance.new("Pose")
			pose.Name = name
			local p = k.poses[name]
			if p then
				local q, t = p.q, p.p or { 0, 0, 0 }
				pose.CFrame = CFrame.new(t[1] * scale, t[2] * scale, t[3] * scale, q[1], q[2], q[3], q[4])
				pose.EasingStyle = Enum.PoseEasingStyle.Linear
				pose.Weight = 1
			else
				pose.Weight = 0
			end
			pose.Parent = parentInst
			for _, c in children[name] or {} do
				add(pose, c)
			end
		end
		add(kf, "RootPart")
		kf.Parent = kfs
	end
	local prev = folder:FindFirstChild(kfs.Name)
	if prev then
		prev:Destroy()
	end
	kfs.Parent = folder
	table.insert(made, { id = id, name = kfs.Name, keyframes = #kfs:GetKeyframes(), loop = kfs.Loop })
end

return HttpService:JSONEncode({
	ok = true,
	model = model:GetFullName(),
	scale = scale,
	parts = (function()
		local n = 0
		for _ in parts do
			n += 1
		end
		return n
	end)(),
	joints = joints,
	moves = made,
	animations = folder:GetFullName(),
})
vfx--!strict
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

local HttpService = game:GetService("HttpService")
local want = HttpService:JSONDecode(__REQ__) -- { {o, a, b}, ... } 1-based ordinals and byte ranges
local list = scripts()
local out = {}
for _, w in ipairs(want) do
	local e = list[w[1]]
	if not e then
		table.insert(out, "")
	else
		-- Never split a UTF-8 character: a slice ending mid-character takes the rest of it,
		-- and the next slice skips those continuation bytes, so the pieces join exactly.
		local s, a, b = e.source, w[2], w[3]
		local function cont(i)
			local c = string.byte(s, i)
			return c ~= nil and c >= 0x80 and c < 0xC0
		end
		while a > 1 and a <= #s and cont(a) do a += 1 end
		while cont(b + 1) do b += 1 end
		table.insert(out, string.sub(s, a, b))
	end
end
return "<<NK>>" .. HttpService:JSONEncode(out) .. "<<END>>"
__REQ__
local roots = {"Workspace","ReplicatedStorage","ReplicatedFirst","ServerScriptService","ServerStorage","StarterGui","StarterPack","StarterPlayer","Lighting","SoundService","Teams","TextChatService"}
local function scripts()
	local list = {}
	for _, sname in ipairs(roots) do
		local ok, svc = pcall(function() return game:GetService(sname) end)
		if ok and svc then
			for _, d in ipairs(svc:GetDescendants()) do
				if d:IsA("LuaSourceContainer") then
					local okS, src = pcall(function() return d.Source end)
					if okS then table.insert(list, { inst = d, source = src }) end
				end
			end
		end
	end
	return list
end
