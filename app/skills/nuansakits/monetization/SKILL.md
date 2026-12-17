---
id: monetization
name: Monetization
description: Use when adding or fixing Developer Products, Game Passes, subscriptions, premium benefits, shops that take Robux, or ProcessReceipt.
category: Systems
icon: coins
---

# Monetization

Purchases must never be lost, duplicated or faked.

## Developer Products (consumables)

- Exactly **one** `MarketplaceService.ProcessReceipt` callback in the whole game. `script_grep` for it before adding one; extend the existing one.
- Make it idempotent: record `receiptInfo.PurchaseId` in the player's saved data (or a dedicated DataStore) and return `PurchaseGranted` immediately if already processed.
- Grant, **save**, then return `Enum.ProductPurchaseDecision.PurchaseGranted`. If the player left or saving failed, return `NotProcessedYet` so Roblox retries later.
- Map product IDs to handlers in a server table; never accept the product ID or reward from a Remote.

```lua
local handlers: { [number]: (Player) -> () } = {
  [123456] = function(player) addCoins(player, 100) end,
}
MarketplaceService.ProcessReceipt = function(info)
  local player = Players:GetPlayerByUserId(info.PlayerId)
  if not player then return Enum.ProductPurchaseDecision.NotProcessedYet end
  local data = getData(player)
  if not data then return Enum.ProductPurchaseDecision.NotProcessedYet end
  if data.receipts[info.PurchaseId] then return Enum.ProductPurchaseDecision.PurchaseGranted end
  local handler = handlers[info.ProductId]
  if not handler then return Enum.ProductPurchaseDecision.NotProcessedYet end
  local ok = pcall(handler, player)
  if not ok then return Enum.ProductPurchaseDecision.NotProcessedYet end
  data.receipts[info.PurchaseId] = os.time()
  if not saveNow(player) then return Enum.ProductPurchaseDecision.NotProcessedYet end
  return Enum.ProductPurchaseDecision.PurchaseGranted
end
```

## Game Passes (permanent)

- Check ownership on join with `UserOwnsGamePassAsync` (pcall, cache the result) and apply benefits.
- Listen to `PromptGamePassPurchaseFinished` to apply the benefit immediately after an in-game purchase.
- Never store pass ownership as the source of truth in your own data; re-check with Roblox.

## Prompts and UI

- Prompt from the client (`PromptProductPurchase` / `PromptGamePassPurchase`), grant only on the server.
- Show the price from `GetProductInfo` (cache it), not a hard-coded number.
- Creating products and passes is done in the Creator Dashboard (or Open Cloud); ask the user for the IDs instead of inventing them.

## Test

- Studio test purchases don't charge Robux. Buy, confirm the grant, rejoin, confirm it saved and wasn't granted twice.
