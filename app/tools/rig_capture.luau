-- Capture a character's rest skeleton for NuansaKits' animation preview.
-- Reads part sizes, colours and joint frames (Motor6D C0/C1 or AnimationConstraint attachments).
-- No mesh data: only proportions and joints, which is what an animation needs.
local HttpService = game:GetService("HttpService")
local Players = game:GetService("Players")

local function cf(c)
	local t = { c:GetComponents() }
	for i, v in t do
		t[i] = math.round(v * 1e5) / 1e5
	end
	return t
end

local function capture(char, name)
	local root = char:FindFirstChild("HumanoidRootPart") or char.PrimaryPart
	local hum = char:FindFirstChildOfClass("Humanoid")
	local parts, joints, seen = {}, {}, {}
	for _, p in char:GetChildren() do
		if p:IsA("BasePart") then
			local shape = "block"
			if p:IsA("MeshPart") then
				shape = "mesh"
			elseif p:IsA("Part") then
				shape = string.lower(p.Shape.Name)
			end
			table.insert(parts, {
				name = p.Name,
				size = { p.Size.X, p.Size.Y, p.Size.Z },
				cf = cf(root.CFrame:ToObjectSpace(p.CFrame)),
				color = { p.Color.R, p.Color.G, p.Color.B },
				transparency = p.Transparency,
				shape = shape,
			})
		end
	end
	local function add(name, p0, p1, c0, c1)
		if seen[p1.Name] or p1.Parent ~= char then
			return
		end
		seen[p1.Name] = true
		table.insert(joints, { name = name, part0 = p0.Name, part1 = p1.Name, c0 = cf(c0), c1 = cf(c1) })
	end
	for _, d in char:GetDescendants() do
		if d:IsA("Motor6D") and d.Part0 and d.Part1 then
			add(d.Name, d.Part0, d.Part1, d.C0, d.C1)
		elseif d:IsA("AnimationConstraint") and d.Attachment0 and d.Attachment1 then
			local a0, a1 = d.Attachment0, d.Attachment1
			if a0.Parent:IsA("BasePart") and a1.Parent:IsA("BasePart") then
				add(d.Name, a0.Parent, a1.Parent, a0.CFrame, a1.CFrame)
			end
		end
	end
	return {
		name = name,
		rigType = hum and hum.RigType.Name or "Custom",
		root = root.Name,
		height = char:GetExtentsSize().Y,
		parts = parts,
		joints = joints,
	}
end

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

local mode = __MODE__ -- "player" | "model" | "R15" | "R6"
local label = __LABEL__
local result
if mode == "model" then
	result = capture(resolve(__PATH__), label)
elseif mode == "player" then
	local p = Players:GetPlayers()[1]
	assert(p and p.Character, "No player character. Start a playtest first.")
	result = capture(p.Character, label)
else
	local rigType = mode == "R6" and Enum.HumanoidRigType.R6 or Enum.HumanoidRigType.R15
	local model = Players:CreateHumanoidModelFromDescription(Instance.new("HumanoidDescription"), rigType)
	result = capture(model, label)
	model:Destroy()
end
return "<<NK>>" .. HttpService:JSONEncode(result) .. "<<END>>