-- NuansaKits Animation Transfer: list every animation id the open place refers to.
-- Read-only. Looks at Animation instances, string values, attributes and script sources.
local HttpService = game:GetService("HttpService")

local SERVICES = {
	"Workspace", "ReplicatedStorage", "ReplicatedFirst", "ServerScriptService", "ServerStorage",
	"StarterGui", "StarterPack", "StarterPlayer", "Lighting", "SoundService", "Teams", "Chat",
	"MaterialService", "TextChatService",
}
local MAX_IDS = 400

local found = {} -- id -> { refs = n, where = { paths } }
local order = {}
local scanned = { instances = 0, scripts = 0 }

local function add(id, path, kind)
	if #id < 5 or #id > 20 then return end
	local e = found[id]
	if not e then
		if #order >= MAX_IDS then return end
		e = { id = id, refs = 0, where = {}, kinds = {} }
		found[id] = e
		table.insert(order, id)
	end
	e.refs += 1
	e.kinds[kind] = true
	if #e.where < 4 then table.insert(e.where, path) end
end

-- Ids written as rbxassetid://N or …asset/?id=N
local function fromText(text, path, kind)
	for id in string.gmatch(text, "rbxassetid://(%d+)") do add(id, path, kind) end
	for id in string.gmatch(text, "[Aa]sset/?%?[Ii][Dd]=(%d+)") do add(id, path, kind) end
end

-- Bare numbers in scripts that are clearly about animations (tables like { Idle = 123456789 }).
local function bareNumbers(src, path)
	if not string.find(string.lower(src), "anim") then return end
	src = string.gsub(src, "rbxassetid://%d+", "")
	src = string.gsub(src, "[Aa]sset/?%?[Ii][Dd]=%d+", "")
	for id in string.gmatch(src, "%f[%w](%d%d%d%d%d%d+)%f[%W]") do add(id, path, "number") end
end

local function visit(inst)
	scanned.instances += 1
	local path = inst:GetFullName()
	if inst:IsA("Animation") then
		fromText(inst.AnimationId, path, "animation")
	elseif inst:IsA("StringValue") then
		fromText(inst.Value, path, "value")
	elseif inst:IsA("LuaSourceContainer") then
		scanned.scripts += 1
		local ok, src = pcall(function() return inst.Source end)
		if ok and type(src) == "string" then
			fromText(src, path, "script")
			bareNumbers(src, path)
		end
	end
	local ok, attrs = pcall(function() return inst:GetAttributes() end)
	if ok then
		for _, v in attrs do
			if type(v) == "string" then fromText(v, path, "attribute") end
		end
	end
end

for _, name in SERVICES do
	local ok, svc = pcall(function() return game:GetService(name) end)
	if ok and svc then
		visit(svc)
		local ok2, list = pcall(function() return svc:GetDescendants() end)
		if ok2 then
			for _, d in list do pcall(visit, d) end
		end
	end
end

local out = {}
for _, id in order do
	local e = found[id]
	local kinds = {}
	for k in e.kinds do table.insert(kinds, k) end
	table.insert(out, { id = id, refs = e.refs, where = e.where, kinds = kinds })
end
return "<<NK>>" .. HttpService:JSONEncode({
	place = game.Name,
	placeId = game.PlaceId,
	creatorType = game.CreatorType.Name,
	creatorId = game.CreatorId,
	scanned = scanned,
	truncated = #order >= MAX_IDS,
	ids = out,
}) .. "<<END>>