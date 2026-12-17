-- NuansaKits Animation Transfer: swap old animation ids for new ones in the open place.
-- __MAP__ is filled by NuansaKits with {"oldId":"newId"} (digits only). One undo step.
local HttpService = game:GetService("HttpService")
local ChangeHistoryService = game:GetService("ChangeHistoryService")
local ScriptEditorService = game:GetService("ScriptEditorService")

local map = HttpService:JSONDecode([==[__MAP__]==])

local SERVICES = {
	"Workspace", "ReplicatedStorage", "ReplicatedFirst", "ServerScriptService", "ServerStorage",
	"StarterGui", "StarterPack", "StarterPlayer", "Lighting", "SoundService", "Teams", "Chat",
	"MaterialService", "TextChatService",
}

local counts = { animations = 0, values = 0, attributes = 0, scripts = 0, replaced = 0 }
local failed = {}
local edited = {} -- every instance whose ids changed, so the user can review it
local function note(inst) if #edited < 60 then table.insert(edited, inst:GetFullName()) end end

-- Whole numbers only, so 1234 never matches inside 912345.
local function swap(text)
	local total = 0
	for old, new in map do
		local n
		text, n = string.gsub(text, "%f[%d]" .. old .. "%f[%D]", new)
		total += n
	end
	return text, total
end

local function visit(inst)
	if inst:IsA("Animation") then
		local v, n = swap(inst.AnimationId)
		if n > 0 then
			inst.AnimationId = v
			counts.animations += 1
			note(inst)
			counts.replaced += n
		end
	elseif inst:IsA("StringValue") then
		local v, n = swap(inst.Value)
		if n > 0 then
			inst.Value = v
			counts.values += 1
			note(inst)
			counts.replaced += n
		end
	elseif inst:IsA("LuaSourceContainer") then
		local ok, src = pcall(function() return inst.Source end)
		if ok and type(src) == "string" then
			local v, n = swap(src)
			if n > 0 then
				local done = pcall(function()
					ScriptEditorService:UpdateSourceAsync(inst, function() return v end)
				end)
				if not done then done = pcall(function() inst.Source = v end) end
				if done then
					counts.scripts += 1
					note(inst)
					counts.replaced += n
				else
					table.insert(failed, inst:GetFullName())
				end
			end
		end
	end
	local ok, attrs = pcall(function() return inst:GetAttributes() end)
	if ok then
		for name, value in attrs do
			if type(value) == "string" then
				local v, n = swap(value)
				if n > 0 then
					inst:SetAttribute(name, v)
					counts.attributes += 1
					note(inst)
					counts.replaced += n
				end
			end
		end
	end
end

local recording = ChangeHistoryService:TryBeginRecording("NuansaKits: animation transfer")
for _, name in SERVICES do
	local ok, svc = pcall(function() return game:GetService(name) end)
	if ok and svc then
		pcall(visit, svc)
		local ok2, list = pcall(function() return svc:GetDescendants() end)
		if ok2 then
			for _, d in list do pcall(visit, d) end
		end
	end
end
if recording then
	ChangeHistoryService:FinishRecording(recording, Enum.FinishRecordingOperation.Commit)
end

return "<<NK>>" .. HttpService:JSONEncode({ place = game.Name, counts = counts, failed = failed, edited = edited }) .. "<<END>>