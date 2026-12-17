-- NuansaKits UI style scan: learn the place's existing UI design language.
-- Edit datamodel: StarterGui (+ UI-building code). Client datamodel during a playtest: the
-- player's PlayerGui too, which includes UI that scripts build at runtime.
local HttpService = game:GetService("HttpService")
local Players = game:GetService("Players")

local function hex(c)
	return string.format("#%02X%02X%02X", math.round(c.R * 255), math.round(c.G * 255), math.round(c.B * 255))
end
local function bump(t, k, w)
	t[k] = (t[k] or 0) + (w or 1)
end
local function top(t, n)
	local arr = {}
	for k, v in t do
		table.insert(arr, { k, v })
	end
	table.sort(arr, function(a, b)
		return a[2] > b[2]
	end)
	local out = {}
	for i = 1, math.min(n, #arr) do
		table.insert(out, { value = arr[i][1], count = math.round(arr[i][2] * 10) / 10 })
	end
	return out
end
local function udim(u)
	return string.format("%.2f,%d", u.Scale, u.Offset)
end
local function fontName(o)
	local ok, ff = pcall(function()
		return o.FontFace
	end)
	if ok and ff then
		local fam = string.match(ff.Family, "([%w_]+)%.json$") or ff.Family
		return fam .. " " .. ff.Weight.Name
	end
	return tostring(o.Font)
end

local function scanGui(gui, origin)
	local s = {
		name = gui.Name,
		origin = origin,
		path = gui:GetFullName(),
		elements = 0,
		bg = {},
		text = {},
		fonts = {},
		textStroke = {},
		strokes = {},
		corners = {},
		gradients = {},
		images = {},
		sliced = 0,
		textScaled = 0,
		classes = {},
		layouts = {},
		refs = {},
	}
	local biggest, biggestArea = nil, -1
	for _, o in gui:GetDescendants() do
		if o:IsA("GuiObject") then
			s.elements += 1
			bump(s.classes, o.ClassName)
			local area = (o.Size.X.Scale * 1000 + o.Size.X.Offset) * (o.Size.Y.Scale * 1000 + o.Size.Y.Offset)
			if o.BackgroundTransparency < 0.9 then
				bump(s.bg, hex(o.BackgroundColor3), 1 + math.clamp(area / 40000, 0, 8))
			end
			if o:IsA("TextLabel") or o:IsA("TextButton") or o:IsA("TextBox") then
				bump(s.text, hex(o.TextColor3))
				bump(s.fonts, fontName(o))
				if o.TextStrokeTransparency < 0.9 then
					bump(s.textStroke, hex(o.TextStrokeColor3))
				end
				if o.TextScaled then
					s.textScaled += 1
				end
			end
			if o:IsA("ImageLabel") or o:IsA("ImageButton") then
				local img = o.Image
				if img ~= "" then
					bump(s.images, img)
				end
				if o.ScaleType == Enum.ScaleType.Slice then
					s.sliced += 1
				end
			end
			if o.Parent and o.Parent:IsA("LayerCollector") and area > biggestArea then
				biggest, biggestArea = o, area
			end
			local lname = string.lower(o.Name)
			if (o:IsA("TextButton") or o:IsA("ImageButton")) and #s.refs < 12 then
				local kind = (lname:find("close") or lname == "x" or (o:IsA("TextButton") and o.Text == "X")) and "close button"
					or "button"
				table.insert(s.refs, { kind = kind, path = o:GetFullName(), class = o.ClassName })
			elseif (lname:find("title") or lname:find("header")) and #s.refs < 12 then
				table.insert(s.refs, { kind = "title/header", path = o:GetFullName(), class = o.ClassName })
			end
		elseif o:IsA("UICorner") then
			bump(s.corners, udim(o.CornerRadius))
		elseif o:IsA("UIStroke") then
			bump(s.strokes, string.format("%s %.1fpx %s", hex(o.Color), o.Thickness, o.ApplyStrokeMode.Name))
		elseif o:IsA("UIGradient") then
			local kp = o.Color.Keypoints
			bump(s.gradients, hex(kp[1].Value) .. " → " .. hex(kp[#kp].Value) .. " @" .. math.round(o.Rotation))
		elseif o:IsA("UIListLayout") or o:IsA("UIGridLayout") or o:IsA("UIPadding") or o:IsA("UIAspectRatioConstraint") or o:IsA("UIScale") then
			bump(s.layouts, o.ClassName)
		end
	end
	if biggest then
		table.insert(s.refs, 1, { kind = "main panel", path = biggest:GetFullName(), class = biggest.ClassName })
	end
	return {
		name = s.name,
		origin = s.origin,
		path = s.path,
		elements = s.elements,
		background = top(s.bg, 6),
		textColors = top(s.text, 4),
		fonts = top(s.fonts, 4),
		textStroke = top(s.textStroke, 3),
		strokes = top(s.strokes, 4),
		corners = top(s.corners, 4),
		gradients = top(s.gradients, 4),
		images = top(s.images, 6),
		slicedImages = s.sliced,
		textScaled = s.textScaled,
		classes = top(s.classes, 8),
		layouts = top(s.layouts, 6),
		references = s.refs,
	}
end

local guis, seen = {}, {}
local function addFrom(container, origin)
	for _, g in container:GetChildren() do
		if g:IsA("LayerCollector") and not seen[g.Name .. origin] then
			seen[g.Name .. origin] = true
			local r = scanGui(g, origin)
			if r.elements > 0 then
				table.insert(guis, r)
			end
		end
	end
end
addFrom(game:GetService("StarterGui"), "StarterGui")
local lp = Players.LocalPlayer
if lp then
	local pg = lp:FindFirstChildOfClass("PlayerGui")
	if pg then
		addFrom(pg, "PlayerGui (runtime)")
	end
end

-- Code that builds UI: modules that create GUI instances or style them a lot.
local builders = {}
for _, svcName in { "ReplicatedStorage", "ServerStorage", "StarterPlayer", "StarterGui", "ServerScriptService" } do
	local ok, svc = pcall(function()
		return game:GetService(svcName)
	end)
	if ok then
		for _, d in svc:GetDescendants() do
			if d:IsA("LuaSourceContainer") then
				local okS, src = pcall(function()
					return d.Source
				end)
				if okS and #src > 0 then
					local _, frames = string.gsub(src, "Instance%.new%(%s*[\"'](%a+)[\"']", function(c)
						return c
					end)
					local hits, kinds = 0, 0
					for _, k in { "UICorner", "UIStroke", "UIGradient", "TextLabel", "ImageLabel", "Frame", "TextButton", "ImageButton", "ScreenGui" } do
						local _, n = string.gsub(src, k, "")
						hits += n
						if n > 0 then
							kinds += 1
						end
					end
					local hasText = string.find(src, "TextLabel") or string.find(src, "TextButton")
					if hits >= 12 and kinds >= 4 and hasText then
						-- Which typefaces this code uses, so only house-style code gets recommended.
						local fonts = {}
						for f in string.gmatch(src, "Enum%.Font%.(%w+)") do
							fonts[f] = true
						end
						for f in string.gmatch(src, "families/(%w+)%.json") do
							fonts[f] = true
						end
						local list = {}
						for f in fonts do
							table.insert(list, f)
						end
						table.insert(builders, { path = d:GetFullName(), class = d.ClassName, uiRefs = hits, fonts = list, lines = select(2, string.gsub(src, "\n", "")) + 1 })
					end
				end
			end
		end
	end
end
table.sort(builders, function(a, b)
	return a.uiRefs > b.uiRefs
end)
while #builders > 10 do
	table.remove(builders)
end

return "<<NK>>" .. HttpService:JSONEncode({ guis = guis, builders = builders }) .. "<<END>>