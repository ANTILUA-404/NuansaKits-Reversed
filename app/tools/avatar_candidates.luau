local out = {}
for _, d in workspace:GetDescendants() do
	if d:IsA("Model") and d:FindFirstChildOfClass("Humanoid") and (d:FindFirstChild("HumanoidRootPart") or d.PrimaryPart) then
		local hum = d:FindFirstChildOfClass("Humanoid")
		table.insert(out, { path = d:GetFullName(), name = d.Name, rigType = hum.RigType.Name })
		if #out >= 60 then break end
	end
end
return "<<NK>>" .. game:GetService("HttpService"):JSONEncode(out) .. "<<END>>