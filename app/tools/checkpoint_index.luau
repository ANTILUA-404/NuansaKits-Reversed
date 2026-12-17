local HttpService = game:GetService("HttpService")
local function pathOf(inst)
	local parts = {}
	local cur = inst
	while cur and cur ~= game do
		table.insert(parts, 1, cur.Name)
		cur = cur.Parent
	end
	return parts
end
-- djb2 over the bytes, kept below 2^32 so doubles stay exact.
local function hash(s)
	local h = 5381
	for i = 1, #s do
		h = (h * 33 + string.byte(s, i)) % 4294967296
	end
	return h
end
-- One page of the index: big places have too many scripts for one reply.
local FROM, COUNT = __FROM__, __COUNT__
local list = scripts()
local out, work = {}, 0
for i = FROM, math.min(#list, FROM + COUNT - 1) do
	local e = list[i]
	table.insert(out, { path = pathOf(e.inst), class = e.inst.ClassName, len = #e.source, hash = hash(e.source) })
	work += #e.source
	if work > 2000000 then work = 0; task.wait() end
end
return "<<NK>>" .. HttpService:JSONEncode({ total = #list, items = out }) .. "<<END>>"