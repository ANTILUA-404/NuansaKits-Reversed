-- NuansaKits avatar export, step 1: list a character model's visible parts.
-- Each item says which body part (bone) it rides on and its CFrame relative to that part,
-- so a rigid mesh can be parented to the matching bone. Uses the model's current pose
-- (keep the model in its rest pose, e.g. straight from Rig Builder).
local HttpService = game:GetService("HttpService")

local function resolve(path)
	local cur = game
	for name in string.gmatch(path, "[^%.]+") do
		local nxt = cur == game and (pcall(function() return game:GetService(name) end) and game:GetService(name)) or nil
		nxt = nxt or cur:FindFirstChild(name)
		assert(nxt, "Not found: " .. path)
		cur = nxt
	end
	return cur
end

local function cf(c)
	local t = { c:GetComponents() }
	for i, v in t do
		t[i] = math.round(v * 1e5) / 1e5
	end
	return t
end

local model = resolve(__PATH__)
local root = model:FindFirstChild("HumanoidRootPart") or model.PrimaryPart
assert(root, "The model has no HumanoidRootPart")

-- Weld graph, so accessories and attached props find the body part they ride on.
local adj = {}
local function link(a, b)
	if a and b then
		adj[a] = adj[a] or {}
		adj[b] = adj[b] or {}
		table.insert(adj[a], b)
		table.insert(adj[b], a)
	end
end
for _, d in model:GetDescendants() do
	if d:IsA("JointInstance") then
		if not d:IsA("Motor6D") then
			link(d.Part0, d.Part1)
		end
	elseif d:IsA("WeldConstraint") or d:IsA("RigidConstraint") then
		local a0 = d:IsA("RigidConstraint") and d.Attachment0 and d.Attachment0.Parent or d.Part0
		local a1 = d:IsA("RigidConstraint") and d.Attachment1 and d.Attachment1.Parent or d.Part1
		link(a0, a1)
	end
end
local function isBody(p)
	return p.Parent == model and p ~= root
end
local function bodyFor(p)
	if isBody(p) then
		return p
	end
	local seen, queue = { [p] = true }, { p }
	while #queue > 0 do
		local cur = table.remove(queue, 1)
		for _, n in adj[cur] or {} do
			if not seen[n] then
				if n:IsA("BasePart") and isBody(n) then
					return n
				end
				seen[n] = true
				table.insert(queue, n)
			end
		end
	end
	return root
end

local items = {}
for i, d in model:GetDescendants() do
	if d:IsA("BasePart") and d ~= root and d.Transparency < 1 then
		local bone = bodyFor(d)
		local kind, special = "block", nil
		if d:IsA("MeshPart") then
			kind = "mesh"
		elseif d:IsA("Part") then
			kind = string.lower(d.Shape.Name)
			local sm = d:FindFirstChildOfClass("SpecialMesh")
			if sm then
				special = sm.MeshType.Name
			end
		end
		table.insert(items, {
			index = i,
			name = d.Name,
			path = d:GetFullName(),
			bone = bone.Name,
			cf = cf(bone.CFrame:ToObjectSpace(d.CFrame)),
			world = cf(d.CFrame), -- for matching Studio "Export Selection" OBJ groups later
			size = { d.Size.X, d.Size.Y, d.Size.Z },
			color = { math.round(d.Color.R * 1e3) / 1e3, math.round(d.Color.G * 1e3) / 1e3, math.round(d.Color.B * 1e3) / 1e3 },
			material = d.Material.Name,
			kind = kind,
			special = special,
			accessory = d:FindFirstAncestorOfClass("Accessory") ~= nil,
		})
	end
end
return "<<NK>>" .. HttpService:JSONEncode({ model = model.Name, items = items }) .. "<<END>>