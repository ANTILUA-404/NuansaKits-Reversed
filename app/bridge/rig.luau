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
