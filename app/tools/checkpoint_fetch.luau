local HttpService = game:GetService("HttpService")
local want = HttpService:JSONDecode(__REQ__) -- { {o, a, b}, ... } 1-based ordinals and byte ranges
local list = scripts()
local out = {}
for _, w in ipairs(want) do
	local e = list[w[1]]
	if not e then
		table.insert(out, "")
	else
		-- Never split a UTF-8 character: a slice ending mid-character takes the rest of it,
		-- and the next slice skips those continuation bytes, so the pieces join exactly.
		local s, a, b = e.source, w[2], w[3]
		local function cont(i)
			local c = string.byte(s, i)
			return c ~= nil and c >= 0x80 and c < 0xC0
		end
		while a > 1 and a <= #s and cont(a) do a += 1 end
		while cont(b + 1) do b += 1 end
		table.insert(out, string.sub(s, a, b))
	end
end
return "<<NK>>" .. HttpService:JSONEncode(out) .. "<<END>>"