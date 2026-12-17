---
id: security
name: Security & Anti-Exploit
description: Use when adding or reviewing RemoteEvents, RemoteFunctions, purchases, rewards, currency, inventory or any client-to-server path; also for exploit and cheating reports.
category: Quality
icon: shield
---

# Security & Anti-Exploit

Assume the client is fully controlled by an attacker. They can fire any Remote with any arguments at any rate, read every LocalScript and everything in ReplicatedStorage, and move their own character anywhere.

## The rule

The server owns every value that matters: currency, inventory, XP, cooldowns, damage, positions used for rewards, purchase results. The client only asks.

## Remote handler checklist

For every `OnServerEvent` / `OnServerInvoke`:

1. **Types**: `typeof(arg) == "string"` etc. Reject `nil`, NaN (`x ~= x`), infinities, and absurd string lengths.
2. **Ranges and enums**: IDs exist in a server-side table; quantities are positive integers within limits.
3. **Ownership**: the player owns the item, the tool is in their character, the plot is theirs.
4. **Distance and state**: the player is alive, near the object (`(root.Position - target.Position).Magnitude < limit`), not in a menu or cooldown.
5. **Rate limit**: per player, per remote. Drop excess calls silently.
6. **Act**, then replicate the result.

```lua
local lastCall: { [Player]: number } = {}
local function rateLimited(player: Player, cooldown: number): boolean
  local now = os.clock()
  if lastCall[player] and now - lastCall[player] < cooldown then return true end
  lastCall[player] = now
  return false
end
Players.PlayerRemoving:Connect(function(p) lastCall[p] = nil end)
```

## Common holes to look for

- Client sends a price, damage, reward amount, or "success" flag.
- Client-side cooldowns or ammo with no server copy.
- Server trusts `Instance` arguments without checking they are descendants of the expected container.
- `RemoteFunction` invoked server→client (client can yield forever).
- Admin or debug Remotes left in the game with no permission check.
- `ProcessReceipt` granting items without idempotency (see Monetization).
- Touch-based rewards with no server-side distance or debounce check.
- `loadstring` enabled or HTTP calls with user-provided URLs.

## Movement and combat

- Validate hits on the server: attacker alive, target in range, line of sight via server raycast, cooldown respected.
- For speed and teleport exploits, sample positions on the server (e.g. every 0.5 s) and flag impossible deltas; correct rather than kick on first offence.

## Review output

When auditing, `script_grep` for `OnServerEvent|OnServerInvoke|ProcessReceipt|PromptPurchase`, read each handler, and report a table: remote, what it trusts, risk (high/med/low), fix. Fix high-risk ones first and keep fixes minimal.
