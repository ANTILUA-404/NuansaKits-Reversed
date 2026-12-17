local HttpService = game:GetService("HttpService")
local ScriptEditorService = game:GetService("ScriptEditorService")
local ops = HttpService:JSONDecode(__PAYLOAD__)
local function resolve(parts, n)
	local cur = game
	for i = 1, n do
		local name = parts[i]
		local nxt = nil
		if cur == game then
			local ok, s = pcall(function() return game:GetService(name) end)
			if ok then nxt = s end
		end
		nxt = nxt or cur:FindFirstChild(name)
		if not nxt then return nil end
		cur = nxt
	end
	return cur
end
local function setSource(inst, src)
	local ok = pcall(function() inst.Source = src end)
	if not ok then
		ScriptEditorService:UpdateSourceAsync(inst, function() return src end)
	end
end
local done, missed = 0, {}
for _, op in ipairs(ops) do
	local inst = resolve(op.path, #op.path)
	if op.action == "set" and inst then
		setSource(inst, op.source); done += 1
	elseif op.action == "destroy" and inst then
		inst:Destroy(); done += 1
	elseif op.action == "create" then
		local parent = resolve(op.path, #op.path - 1)
		if parent then
			local s = Instance.new(op.class)
			s.Name = op.path[#op.path]
			setSource(s, op.source)
			s.Parent = parent
			done += 1
		else
			table.insert(missed, table.concat(op.path, "."))
		end
	else
		table.insert(missed, table.concat(op.path, "."))
	end
end
pcall(function() game:GetService("ChangeHistoryService"):SetWaypoint("NuansaKits: revert checkpoint") end)
return "<<NK>>" .. HttpService:JSONEncode({ done = done, missed = missed }) .. "<<END>>