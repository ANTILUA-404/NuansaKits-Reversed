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