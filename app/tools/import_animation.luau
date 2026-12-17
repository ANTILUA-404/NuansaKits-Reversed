-- NuansaKits: .rbxanim.json → KeyframeSequence, posed on a real character's joint tree.
-- Fill ANIM_JSON (the file's text) and run with execute_luau.
--   Edit datamodel: builds ServerStorage.NuansaKitsAnimations.<name> (publish it from there).
--   Client datamodel during a playtest: also registers it and plays it on your character.
local HttpService = game:GetService("HttpService")
local Players = game:GetService("Players")
local RunService = game:GetService("RunService")
local KeyframeSequenceProvider = game:GetService("KeyframeSequenceProvider")

local ANIM_JSON = [==[__ANIM_JSON__]==]
local data = HttpService:JSONDecode(ANIM_JSON)

-- Joint tree (part0 → part1) from a character: the player's in a playtest, else a default rig.
local function jointTree(char)
	local children, root = {}, nil
	for _, d in char:GetDescendants() do
		local p0, p1
		if d:IsA("Motor6D") then
			p0, p1 = d.Part0, d.Part1
		elseif d:IsA("AnimationConstraint") and d.Attachment0 and d.Attachment1 then
			p0, p1 = d.Attachment0.Parent, d.Attachment1.Parent
		end
		if p0 and p1 and p1.Parent == char then
			children[p0.Name] = children[p0.Name] or {}
			if not table.find(children[p0.Name], p1.Name) then
				table.insert(children[p0.Name], p1.Name)
			end
		end
	end
	root = (char:FindFirstChild("HumanoidRootPart") or char.PrimaryPart).Name
	return children, root
end

local player = Players.LocalPlayer
local char = player and player.Character
local temp
if not char then
	local rigType = (data.rig == "R6") and Enum.HumanoidRigType.R6 or Enum.HumanoidRigType.R15
	temp = Players:CreateHumanoidModelFromDescription(Instance.new("HumanoidDescription"), rigType)
	char = temp
end
local tree, rootName = jointTree(char)

local styles = { Linear = Enum.PoseEasingStyle.Linear, Constant = Enum.PoseEasingStyle.Constant, Cubic = Enum.PoseEasingStyle.Cubic, Elastic = Enum.PoseEasingStyle.Elastic, Bounce = Enum.PoseEasingStyle.Bounce }

local kfs = Instance.new("KeyframeSequence")
kfs.Name = data.name or "Animation"
kfs.Loop = data.loop ~= false
kfs.Priority = Enum.AnimationPriority[data.priority or "Action"] or Enum.AnimationPriority.Action

for _, k in data.keyframes do
	local kf = Instance.new("Keyframe")
	kf.Time = k.time
	local function addPose(parentInst, name)
		local pose = Instance.new("Pose")
		pose.Name = name
		local p = k.poses[name]
		if p then
			local q = p.q
			local t = p.p or { 0, 0, 0 }
			pose.CFrame = CFrame.new(t[1], t[2], t[3], q[1], q[2], q[3], q[4])
			pose.Weight = 1
			pose.EasingStyle = styles[p.easing or "Cubic"] or Enum.PoseEasingStyle.Cubic
			pose.EasingDirection = Enum.PoseEasingDirection.InOut
		else
			pose.Weight = 0
		end
		pose.Parent = parentInst
		for _, child in tree[name] or {} do
			addPose(pose, child)
		end
	end
	addPose(kf, rootName)
	kf.Parent = kfs
end
if temp then
	temp:Destroy()
end

local result = { name = kfs.Name, keyframes = #kfs:GetKeyframes() }
if RunService:IsClient() and player and player.Character then
	local id = KeyframeSequenceProvider:RegisterKeyframeSequence(kfs)
	local hum = player.Character:FindFirstChildOfClass("Humanoid")
	local animator = hum and (hum:FindFirstChildOfClass("Animator") or Instance.new("Animator", hum))
	local anim = Instance.new("Animation")
	anim.AnimationId = id
	local track = animator:LoadAnimation(anim)
	track:Play()
	result.playing = track.IsPlaying
	result.length = track.Length
	result.tempId = id
else
	local folder = game:GetService("ServerStorage"):FindFirstChild("NuansaKitsAnimations") or Instance.new("Folder")
	folder.Name = "NuansaKitsAnimations"
	folder.Parent = game:GetService("ServerStorage")
	local old = folder:FindFirstChild(kfs.Name)
	if old then
		old:Destroy()
	end
	kfs.Parent = folder
	result.savedTo = kfs:GetFullName()
end
return HttpService:JSONEncode(result)
