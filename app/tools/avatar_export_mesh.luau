-- NuansaKits avatar export, step 2: geometry of one MeshPart (descendant __INDEX__ of the model).
-- Only works for meshes this Studio session is allowed to load (EditableMesh rules);
-- anything else returns { denied = true } and is drawn as a proxy shape.
local HttpService = game:GetService("HttpService")
local AssetService = game:GetService("AssetService")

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

local model = resolve(__PATH__)
local mp = model:GetDescendants()[__INDEX__]
assert(mp and mp:IsA("MeshPart"), "Not a MeshPart")
local ok, em = pcall(function()
	return AssetService:CreateEditableMeshAsync(Content.fromUri(mp.MeshId))
end)
if not ok or not em then
	return "<<NK>>" .. HttpService:JSONEncode({ denied = true, reason = tostring(em) }) .. "<<END>>"
end

local function r(x)
	return math.round(x * 1e4) / 1e4
end
local scale = mp.Size / mp.MeshSize
local hasUV = pcall(function()
	return em:GetFaceUVs(em:GetFaces()[1])
end)
local vmap, verts, uvs, idx = {}, {}, {}, {}
for n, f in em:GetFaces() do
	local fv = em:GetFaceVertices(f)
	local fuv = hasUV and em:GetFaceUVs(f) or nil
	for i, vid in fv do
		local uvid = fuv and fuv[i]
		local key = tostring(vid) .. ":" .. tostring(uvid)
		local k = vmap[key]
		if not k then
			local p = em:GetPosition(vid) * scale
			table.insert(verts, r(p.X))
			table.insert(verts, r(p.Y))
			table.insert(verts, r(p.Z))
			local uv = uvid and em:GetUV(uvid) or Vector2.zero
			table.insert(uvs, r(uv.X))
			table.insert(uvs, r(uv.Y))
			k = #verts / 3 - 1
			vmap[key] = k
		end
		table.insert(idx, k)
	end
	if n % 2000 == 0 then
		task.wait()
	end
end
em:Destroy()
return "<<NK>>" .. HttpService:JSONEncode({ verts = verts, uvs = uvs, idx = idx }) .. "<<END>>