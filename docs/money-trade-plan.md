# Money, Currency, NPC Trading — Plan

Status: design locked by the orchestrator; revised after the cross-chat agreements (p2), not a re-design.
Scope: cash item, pricing, NPC wallets/stock, trade transaction/UI, and the money seams owned by other chats.
Citations: `[r1 §n]` items/inventory/loot/save, `[r2 §n]` NPC Dialogue, `[r3 X]` cross-system seams, `[r4 §n]` UI/icon sheet. Cross-chat agreements are cited `[agreed: <chat>]`; where one disagrees with an older research snapshot, the agreement wins.

## §0 Summary

The game has no currency today: `ItemDefinition.economyValue` is written on all 54 items but read by nothing, all values are the default 10, and there are zero Food/Medical/Ammo/Material assets `[r1 §1, §3, §7]`. This plan makes `currency_cash` an ordinary stackable item, puts all NPC cash and stock in a per-`npcKey` wallet, prices every trade in value units (vu), and makes cash worth fewer vu as the local city collapses. Inventory Storage owns the item model, stores, containers, transfers and item saves `[agreed: Inventory]`; money-trade supplies prices, wallets and the trade window, and every money movement is ONE Inventory `ItemTransaction` through `ItemTransactions.TryApply` — never our own escrow.

Phases: **E0** pure core + `item-values.json` + offline NUnit; **E1** 30-day money-lab simulation; **E2** host adapters compile offline; **E3** trade-window UI offline; **E4** Unity slot (apply/recompile/play probe); **E5** pickpocket loot source, body-loot interaction, fence prices; **E6** balancing from play-test numbers.

Decisions: **D1** cash item, confirmed; **D2** collapse devaluation, confirmed; **D3** 12 starter consumables + 54 item values, confirmed. D4 (squad inventory save) and D5 (lootable bodies / corpse containers) are no longer money-trade decisions: they are dependencies on Inventory Storage (§9).

## §1 What exists

| System | What exists | File:line | Gap |
|---|---|---|---|
| `ItemDefinition` | `economyValue` int, default 10; all 54 assets at 10; 40 clothing + 14 weapons; zero Food/Vitamin/Medical/Ammo/Material assets | `ItemDefinition.cs:134-135`; 54 assets `[r1 §1, §7]` | `economyValue` is read by nothing; no price field |
| Item enums | `ItemType { Generic, Food, Vitamin, Medical, Weapon, Ammo, Material }`; `ItemRarityTier { Common..Legendary }` | `ItemDefinition.cs:13-33` `[r1 §1]` | Enums exist; only Generic(0) and Weapon(4) assets exist |
| `UnitInventory` | weight limit 35; stacks by item asset reference; `TryAddItem` rejects over-weight; `RemoveItem` only removes a single matching stack | `UnitInventory.cs:15-95` `[r1 §2]` | `maxStack` never enforced; single-stack removal only |
| `InventoryManager` | weight limit 45; merges by asset reference; `TryRemoveItem` can span stacks | `InventoryManager.cs:16-107` `[r1 §2]` | 0 prefabs; fallback use in crafting only |
| `IInventoryHolder` | `WeightLimit`, `CurrentWeight`, `Items`, `AddItem`, `RemoveItem`, `GetWeight`, `GetQuantity`, `OnInventoryChanged` | `UnitInterfaces.cs:38-48` `[r1 §2]` | No transfer/swap/can-fit/space API |
| `InventoryPanelActionLayer.TryTransfer` | UI-only remove-then-add, rollback on failure, rollback failure only logged | `InventoryPanelActionLayer.cs:58-92` `[r1 §2]` | Typed to `UnitInventory`; currently a second transfer path — Inventory owns the re-point `[agreed: Inventory]` |
| `LootContainer` | `TransferAllTo` per-stack all-or-nothing; 0 prefabs; 0 `LootTableData` assets | `LootContainer.cs:15-114`; `LootTableData.cs:16-47` `[r1 §4]` | No partial withdraw; every null table generates nothing |
| `UnitLootDropper` | Instantiates a container prefab on death; no prefab carries it; no corpse inventory | `UnitLootDropper.cs:22-30`; `UnitHealth.cs:124-144` `[r1 §4]` | Death drops nothing today |
| Crafting | 2 recipes (Bandage, SledgeHammer), no value/cost field | `CraftingRecipe.cs:6-24`; 2 assets `[r1 §5]` | No value derivation from ingredients/outputs |
| Player save | `PlayerSaveProvider` saves only the player's `UnitInventory` by `itemId` string; load resolves id → definition | `PlayerSaveProvider.Stats.cs:99-122`; `PlayerSaveProvider.Load.cs:31-46` `[r1 §6]` | No currency field; no squad inventory |
| Squad / world save | `SquadMemberSaveData` has no inventory; `GameSaveData` has no currency/balance field | `PlayerSaveData.cs:38-50`; `GameSaveData.cs:8-36` `[r1 §6]` | Squad cash/items vanish on load (Inventory dependency) |
| `ItemSaveRegistry` | 53 registered items; `T-shirt` missing | `ItemSaveRegistry.cs:12-54`; registry asset `[r1 §7]` | 53/54; lazy `GetItem`; no startup validation |
| Negotiation | `UnitStatKey.Negotiation=15`; `GetNegotiationPriceMultiplier` exists | `UnitStats.Effects.cs:292-295`; `UnitStats.Activities.cs:169` `[r1 §3]` | Declared but unconsumed |
| Factions UI | `TRADE STATUS` button logs only | `FactionsTabController.cs:326-338` `[r1 §3]` | Stub, no faction trade |
| Inventory UI | uGUI + TMP; `InventoryPanelController` drag-drop; `CraftingTabController` minus/plus/max | `InventoryPanelController.cs:18`; `CraftingTabController.cs:14` `[r4 §2, §4]` | No tooltip, confirm dialog, numeric entry, or trade window |
| Icon sheet | `Slider_Badge_Coin_A/B/C`, `Slider_BadgeS_Coin` | `tools/icon-sheet/names.json`; `hud_layout.json` `[r4 §1]` | No trade/swap icon; `Opt5_Icon_Gap` is `"MISSING: trade icon"` `[r4 §1]` |
| NPC Dialogue profile | Wealth 0–100; Cash 0–400; occupation is a display string; `ComputeWealthAndCash` is **public** and parity-tested over 1,000 seeds `[agreed: NPC Dialogue]` | `NpcProfile.cs:23-44`; `NpcProfileGenerator.cs:218-231` `[r2 §1]` | P2 host adapters unbuilt |
| Begging | `$21.29/$36.71/$51.29` per day at Negotiation 1/50/100; amount is an `int` | `p0b/economy.json:23-78`; `SocialConsequenceApplier.cs:60-89` `[r2 §4]` | No NPC cash decrement; no cash item |
| Wanted | fine `50×stars`; bribe `100×stars`; `PoliceStopModel.Resolve(..., hasCurrency, playerCash, ...)` | `WantedTuning.cs:75`; `PoliceStopModel.cs:89-100` `[r3 C]` | Inert until cash exists; surrender placeholder is confiscate + 1 h |
| Stealth | `TheftOutcome` has no loot field; `ThieveryModel.PocketSeed(personId, worldSeed)` has no caller | `Core/Perception/` (`TheftOutcome`, `ThieveryModel`) `[r3 D]` | Success yields nothing |
| Melee | `MeleeTakedownModel.CanLoot=true`; no loot opener or inventory reference | `05_Combat/Core/Melee/MeleeTakedownModel.cs` `[r3 E]` | KO is not lootable today |
| Population | `TryGetCityOutbreak → CityOutbreakView.Collapse01`; `TryGetCityOrdinalAt`; `PersonSkills.Roll` | `PopulationService.CityReadApi.cs`; `CityOutbreakView.cs`; `PersonSkills` `[r3 B]` | Seams exist; no money hook |
| Shared Core deps | `SkillProgressionCurve` (ns `Zombera.Characters`) and `IRandomSource` (`Zombera.Core`) exist only in `peaceful-raman-1460ce` / `fervent-spence-879545` | `Core/Skills/SkillProgressionCurve.cs`; `Core/Random/IRandomSource.cs` `[r3 A]` | Not in live tree |

## §2 Currency: cash item, CONFIRMED with three changes

**Decision.** Currency is the stackable item `currency_cash` — display `Cash`, itemType `Material`, weight `0`, `economyValue 1`, `stackable true`, `maxStack 1_000_000`. This confirms NPC Dialogue's default `[r2 §2]` and is Inventory Storage's definition: they own the asset and the item model, and `currency_cash` is NEVER Stolen-flagged and always one stack [agreed: Inventory]. `ItemDefinition.economyValue` stays THE base value (the serialized name is kept); money-trade authors the numbers in §3.

**Why an item, not a wallet.** Every money-adjacent flow already speaks `ItemStack` or `itemId`: loot containers, pickups, death drops, the inventory UI and the player save `[r1 §2, §4, §6]`. The player save already persists arbitrary items by `itemId` string, so a cash item needs **no new save field for the player** `[r1 §6]`. Weight 0 means no capacity cost against the 35/45 weight limits `[r1 §2]`. A wallet would need a new save field on every owning unit and a second code path in every flow.

| Dimension | Cash item | Wallet field |
|---|---|---|
| Drop / loot / confiscate / evidence locker | Existing `ItemStack` and container paths `[r1 §2, §4]` | New drop type and serialization |
| Containers / pickups | `LootContainer`, `ItemPickup` already move stacks `[r1 §2]` | New payload type |
| Player save | `PlayerSaveProvider` by `itemId` `[r1 §6]` | New balance field |
| Capacity | weight 0; no capacity cost | No item weight; separate rule needed |
| NPC ownership | One wallet keyed by `npcKey` | One field per unit + registry |
| Pickpocket / body loot | Same item lines as trade | Second code path |

**Costs of the item route.** It appears as an inventory tile (acceptable; add a HUD readout via `CashOf`). Squad inventories are not saved today, so cash given to a squad member vanishes on load — Inventory Storage owns that fix, and cash is safe once their squad persistence lands (§9) `[agreed: Inventory]`. Death drops are Inventory's corpse containers, so body cash drops once those land (§9); until then §6's wallet loot is the only path `[agreed: Inventory]`.

Changes, exactly:

1. `maxStack = 1_000_000`, not 999 `[r2 §2]`. Trader tills reach ~2,000. `maxStack` enforcement is Inventory's [agreed: Inventory]; money-trade only authors the value, and `NpcWallet` caps its own lines.
2. Exactly **one** transfer path in the codebase: Inventory's `ItemTransaction` + `ItemTransactions.TryApply` — one atomic batch of lines (`fromStore`, `toStore`, `defId` or `instanceId`, `qty`, `markStolenFrom`), all-or-nothing with exact rollback. Begging, bribes, fines, trading, pickpocket and body loot all build that one transaction. `InventoryPanelActionLayer.TryTransfer` is re-pointed at it by Inventory, not by us `[agreed: Inventory]`.
3. NPCs carry **no real inventory**. Population and crowd NPCs are data-only. Cash and stock live in a per-NPC wallet keyed by Dialogue's `npcKey`: `p:<PersonId>`, `s:<UnitId>`, `a:<id>` persist; `c:<hash>` is an anonymous crowd key, transient, cash = profile cash, never saved `[r2 §1, §2]`. `NpcWallet` implements Inventory's `IItemStore` so the wallet can be a transaction line target.

**Death.** Cash is an ordinary item: Inventory's corpse containers drop the body's store (D5, §9) `[agreed: Inventory]`. Player death is unchanged and out of scope.

**Devaluation.** Cash is worth `W(c)` value-units per dollar, where `c = Collapse01` of the city the trade happens in (`TryGetCityOrdinalAt`; outside any city use the nearest city) `[r3 B]`:

```
W(c) = max(0.05, 1 − 0.95 · smoothstep(0.25, 0.90, c))
smoothstep(a,b,x) = t²(3−2t),  t = clamp01((x−a)/(b−a))
```

| c | 0.00 | 0.25 | 0.40 | 0.55 | 0.70 | 0.77 | 0.85 | ≥0.90 |
|---|---|---|---|---|---|---|---|---|
| W(c) | 1.000 | 1.000 | 0.872 | 0.580 | 0.264 | 0.149 | 0.066 | 0.050 |

Traders refuse cash when `W < 0.15` (c ≳ 0.77) → barter only. Cash never reaches 0; floor 0.05. The same threshold refuses cash in either direction, so a "barter only" trade cannot pay or be paid in dollars.

## §3 Prices — ONE value model, cash and barter are the same trade

Everything is priced in value units (vu). A trade is valid when **value the NPC receives ≥ value the NPC gives**, each side valued with that side's price `[r2 §2]`. Cash is just an item whose value is `W(c)` vu per dollar, so an all-item offer uses the same evaluation; there is no separate barter path.

Formulas, exactly:

```
E(L) = SkillProgressionCurve.Eased(L) = 1 − (1 − clamp01((L−1)/99))^1.5849625
       E(1)=0, E(50)=0.6613, E(100)=1
s = clamp01(0.75·E(Negotiation) + 0.25·E(Charm))          player's effective trade skill
r = 0.30·E(npcNegotiation)                                 NPC resistance
a = 1 − 0.10·(Trust/100) − 0.05·(Mood/100)                 Trust −100..100, Mood −100..100
spread = clamp(baseSpread · (1 − 0.70·s) · (1 + r) · a, 0.05, 0.90)
baseSpread: trader 0.30, ordinary civilian 0.45; trait greedy ×1.15 (only trait used)
S(type,c) = 1 + k·c
k: Food +2, Vitamin +2, Medical +3, Ammo +2, Weapon +1, Material +0.5, Generic(clothing) −0.4
V = economyValue · S(type,c)
F = max(0.5, 0.95^held)                                    held = units of that itemId the NPC holds
player BUYS one unit for  ceil( V·(1+spread) / W(c) ) dollars
player SELLS one unit for floor( V·(1−spread)·F / W(c) ) dollars
```
Quality: V ×= {0.6,1.0,1.3,1.7,2.5}[tier] (Crafting, agreed)

`npcNegotiation` is the NPC's Negotiation level from `PersonSkills.Roll(...)` with `PersonStatKeys.Negotiation` for population NPCs — never the literal `15` [agreed: Population]; for non-population units use the host's equivalent level (`1` when absent) `[r3 B]`. `Trust`/`Mood` are live values from `NpcSocialState` `[r2 §1]`. `held` is the wallet's current units of that `itemId`; `F` applies only when the NPC is buying (player sells). `currency_cash` is the one exception to `V = economyValue · S`: its unit value is exactly `W(c)` vu and it does not use the Material scarcity coefficient.

**Valuation used by the validity test.** Define the NPC's bid and ask:

```
B(item) = V · (1 − spread) · F      NPC receives the item (player sells)
A(item) = V · (1 + spread)          NPC gives the item (player buys)
cash value = dollars · W(c)
valueToNpc   = Σ B(player-given items) + cashPlayerPays · W(c)
valueFromNpc = Σ A(npc-given items)  + cashNpcPays · W(c)
trade valid  iff valueToNpc ≥ valueFromNpc
```

This makes the example prices exact: a player buy costs `ceil(A/W)`, a player sell pays `floor(B/W)`. Rounding always favours the NPC. Buy price is at least 1. Mixed barter is valid when the summed bids of what the player gives plus player cash cover the summed asks of what the NPC gives plus NPC cash.

Worked cell, canned food at skill 50 in a 55%-collapsed city, trader:

```
V = 6 · (1 + 2·0.55) = 12.60
s = E(50) = 0.6613;  spread = 0.30 · (1 − 0.70·0.6613) = 0.16113
W(0.55) = 0.57970;  A = 12.60 · 1.16113 = 14.630;  buy = ceil(14.630 / 0.57970) = 26
B = 12.60 · 0.83887 = 10.570;  sell = floor(10.570 / 0.57970) = 18
```

Barter equivalence: at skill 50 before the outbreak, three cans of food are bid at `3 × 5.03 = 15.10` vu, which covers one bandage asked at `11.61` vu; cash is just another offer line whose vu-per-dollar is `W(c)` (so dollars-per-vu is `1/W(c)`).

**Refusals.** `Trust < −50` → no trade. Civilians buy only `Food`, `Vitamin`, `Medical`, `Ammo`; they refuse to **buy** `Weapon`, `Generic` and `Material` from the player. `W < 0.15` → no cash accepted or paid (barter only).

**Fence prices.** An item line whose stack/instance `stolenFromOwnerKey ≠ 0` is bid by traders at `B × 0.60`: a fence discount, not a second price model. Civilians **refuse stolen goods** entirely. If the trading NPC **is** that owner key, they refuse the line and Trust drops by 15 ("that's mine"). `currency_cash` is never flagged. Money-trade only reads the flag; it sets it through `markStolenFrom` on pickpocket and body-loot lines [agreed: Inventory]. Fencing only lowers the NPC's bid `B`, so the `sell ≤ buy` invariant below is unchanged for clean lines and strictly easier for stolen ones.

**No-arbitrage invariant (tested).** For every item, context and skill, `sell ≤ buy`; no buy-then-sell loop makes money. `plan-check.py` brute-forces skill `1..100` × collapse `0..0.75` step 0.05 × trust `{−100,0,100}` × mood `100` × trader/civilian × the six example items and prints `arbitrage violations 0`.

**Calibration.** `$21–51/day` is about `3–7` cans of food at quoted `7–8` dollars per can at skill 1–100 before the outbreak `[r2 §4]`. Fines `50–150` and bribes `100–200` are about `2–9` days of begging `[r3 C]`.

**Example table.** Trader, Trust 0, Mood 0, NPC Negotiation 1, Negotiation = Charm = level shown; buy/sell dollars. Every cell is reproduced by `artifacts/money/plan-check.py`:

|Item|Base $|skill 1|skill 50|skill 100|skill 50, city 55% collapsed|civilian, skill 50|
|---|---|---|---|---|---|---|
|Canned food|6|8/4|7/5|7/5|26/18|8/4|
|Bandage|10|13/7|12/8|11/9|54/38|13/7|
|Painkillers|25|33/17|30/20|28/22|133/95|32/18|
|9mm round|2|3/1|3/1|3/1|9/6|3/1|
|Glock 17|250|325/175|291/209|273/227|777/560|311/189|
|Jacket|40|52/28|47/33|44/36|63/45|50/30|

`python artifacts/money/plan-check.py` output:

```text
|Item|Base $|skill 1|skill 50|skill 100|skill 50, city 55% collapsed|civilian, skill 50|
|---|---|---|---|---|---|---|
|Canned food|6|8/4|7/5|7/5|26/18|8/4|
|Bandage|10|13/7|12/8|11/9|54/38|13/7|
|Painkillers|25|33/17|30/20|28/22|133/95|32/18|
|9mm round|2|3/1|3/1|3/1|9/6|3/1|
|Glock 17|250|325/175|291/209|273/227|777/560|311/189|
|Jacket|40|52/28|47/33|44/36|63/45|50/30|
reproduced
arbitrage violations 0
```

The civilian column compares spreads only; in game a civilian refuses to **buy** the Glock and the Jacket. `Jacket` is the table's Generic/clothing reference row (value 40), not an existing item id.

**Value table: 54 existing items.** Values are economyValue in vu; all 54 assets currently serialize `rarity: 0` (asset spot-check), so clothing values rise by slot and garment class rather than rarity `[r1 §1, §7]`. The ids below are the live `ItemSaveRegistry` ids (spot-checked; the branch snapshot is missing six newer assets — see §11).

| Category | Value | Count | itemId(s) |
|---|---:|---:|---|
| Cape backpack | 60 | 3 | `clothes_cape_backpack`, `clothes_cape_backpack_f`, `clothes_cape_backpack_m` |
| Shoulders backpack | 20 | 1 | `clothes_shoulders_backpack` |
| Shoulder straps | 4 | 2 | `clothes_shoulders_backpack_straps_f`, `clothes_shoulders_backpack_straps_m` |
| Shoulder straps (plain) | 4 | 1 | `clothes_shoulders_straps` |
| Chest tee | 6 | 5 | `clothes_chest_t_shirt`, `clothes_chest_t_shirt_blue`, `clothes_chest_t_shirt_green`, `clothes_chest_t_shirt_red`, `clothes_chest_testshirt` |
| Chest shirt shell/prototype | 5 | 6 | `clothes_chest_shirt_shell`, `clothes_chest_shirt_shell_fit`, `clothes_chest_shirt_shell_uma`, `clothes_chest_shirt_shell_uma2`, `clothes_chest_shirt_shell_uma3`, `clothes_chest_meshy_test_tshirt` |
| Chest white shirt | 8 | 2 | `clothes_chest_shirt_white`, `clothes_chest_meshy_tshirt_hires` |
| Chest hoodie | 15 | 2 | `clothes_chest_malehoodie_control`, `clothes_chest_malehoodie_rt` |
| Police shirt | 18 | 2 | `clothes_chest_police_shirt_f`, `clothes_chest_police_shirt_m` |
| White shirt (race) | 8 | 2 | `clothes_chest_white_shirt_f`, `clothes_chest_white_shirt_m` |
| Feet thongs | 4 | 2 | `clothes_feet_black_thongs_f`, `clothes_feet_black_thongs_m` |
| Feet boots | 12 | 1 | `clothes_feet_boots` |
| Feet camo boots | 15 | 2 | `clothes_feet_camo_boots_f`, `clothes_feet_camo_boots_m` |
| Head camo hat | 7 | 3 | `clothes_helmet_camo_hat`, `clothes_helmet_camo_hat_f`, `clothes_helmet_camo_hat_m` |
| Head police hat | 9 | 2 | `clothes_helmet_police_hat_f`, `clothes_helmet_police_hat_m` |
| Legs camo pants | 14 | 3 | `clothes_legs_camo_pants`, `clothes_legs_camo_pants_f`, `clothes_legs_camo_pants_m` |
| Legs pants shell | 10 | 1 | `clothes_legs_pants_shell` |
| Pistol Glock | 250 | 1 | `weapon_glock` |
| Pistol Revolver | 200 | 1 | `weapon_revolver` |
| SMG Uzi | 350 | 1 | `weapon_uzi` |
| Shotgun | 300 | 1 | `weapon_shotgun` |
| Rifle M14 | 450 | 1 | `weapon_m14` |
| Rifle 50 cal | 600 | 1 | `weapon_50_cal` |
| LMG | 900 | 1 | `weapon_lmg` |
| Rocket launcher | 1200 | 1 | `weapon_rocket_propelled_rifl` |
| Crossbow | 180 | 1 | `weapon_crossbow` |
| Katana | 120 | 1 | `weapon_katana` |
| Fire axe | 45 | 1 | `weapon_fire_axe` |
| Sledgehammer | 35 | 1 | `weapon_sledgehammer` |
| Frying pan | 8 | 1 | `weapon_fryingpan` |
| Pool cue | 10 | 1 | `weapon_pool_cue` |

**Starter consumables: 12 new items (D3).**

| itemId | Display | ItemType | Weight | maxStack | Value |
|---|---|---|---:|---:|---:|
| `food_canned` | Canned food | Food | 0.4 | 20 | 6 |
| `food_water` | Water bottle | Food | 1.0 | 10 | 4 |
| `food_energy_bar` | Energy bar | Food | 0.1 | 20 | 5 |
| `med_bandage` | Bandage | Medical | 0.1 | 20 | 10 |
| `med_painkillers` | Painkillers | Medical | 0.1 | 20 | 25 |
| `med_antibiotics` | Antibiotics | Medical | 0.1 | 10 | 60 |
| `med_vitamins` | Vitamins | Vitamin | 0.1 | 20 | 15 |
| `ammo_9mm` | 9mm round | Ammo | 0.01 | 500 | 2 |
| `ammo_12_gauge` | 12-gauge shell | Ammo | 0.02 | 100 | 3 |
| `ammo_556` | 5.56 round | Ammo | 0.01 | 500 | 3 |
| `mat_scrap_metal` | Scrap metal | Material | 0.5 | 100 | 2 |
| `mat_duct_tape` | Duct tape | Material | 0.2 | 20 | 8 |

Values live in one JSON, `tools/money/item-values.json`, created in E0 and applied to assets by an editor tool in a Unity slot. Runtime reads `ItemDefinition.economyValue`; the offline lab reads the JSON through `ItemValueTable`.

Crafted items: values tuned so every sellable recipe's margin is 1.10–2.50 at skill 50 (E1c).

## §4 NPC wealth, stock, restock

**Cash.** Start cash is Dialogue's public `ComputeWealthAndCash` cash, `0–400` `[r2 §1]` [agreed: NPC Dialogue]. Traders get a till: `till = min(2000, 4 × profileCash + 200)`. The wallet stores only **deltas from the generated start**, so untouched NPCs cost nothing and are regenerated deterministically `[r2 §1]`.

| profile cash | 0 | 85 | 340 | 400 |
|---|---:|---:|---:|---:|
| trader till | 200 | 540 | 1,560 | 1,800 |

| Ledger field | Type | Meaning |
|---|---|---|
| `Key` | string | `p:` / `s:` / `a:` persisted; `c:` transient |
| `CashDelta` | int | current dollars minus generated start |
| `Lines` | list | `itemId`, `qty`, `source` (`template` / `pocket` / `player`), `removed` |
| `RestockDay` | int | last template roll, in in-game days |
| `TrustGainedDay`, `TrustGainedToday` | int | daily `+1` Trust cap |

`source=player` is how items bought from the player survive a template reroll and are resold. `removed` is how a stolen pocket line stays gone without rewriting the generated base.

**Trader vs civilian.** Occupation is a display string from `OccupationCatalog` `[r2 §1]`. `OccupationTradeProfile` is a pure table `occupation string → { isTrader, stockTemplate, baseSpread }`. A store has one owner, not every clerk: a population `shopkeeper` / `pharmacist` / `hardware store owner` is a trader only when `EconomyHash(seed, 0)` gives `u < 0.15` (`EconomyTuning.TraderOwnerChance`, deterministic); otherwise it is a civilian with that occupation's specialty pocket. Authored `a:` gun/sporting goods owners always trade. Real towns therefore have a few traders, not a commercial majority.

| Occupation (source) | Profile | Spread | Stock template |
|---|---|---:|---|
| `shopkeeper` | trader on the 15% owner roll, else civilian | 0.30 / 0.45 | grocer: food+water / food pocket |
| `pharmacist` | trader on the 15% owner roll, else civilian | 0.30 / 0.45 | medical: medical+vitamins / medical pocket |
| `hardware store owner` | trader on the 15% owner roll, else civilian | 0.30 / 0.45 | hardware: materials+tools / material pocket |
| `butcher`, `clerk` | civilian, specialty pocket | 0.45 | one of 0–3 pocket items biased to food |
| `nurse`, `paramedic` | civilian, specialty pocket | 0.45 | one biased to medical |
| `mechanic`, `welder`, `machinist`, `electrician` | civilian, specialty pocket | 0.45 | one biased to materials |
| `barber`, `warehouse hand`, `teacher`, `officer`, `librarian`, `social worker` | civilian | 0.45 | plain pockets |
| `office manager`, `lawyer`, `accountant`, `surveyor`, `insurance adjuster` | civilian | 0.45 | plain pockets |
| `labourer`, `driver`, `cleaner`, `retired`, `unemployed`, `community college student` | civilian | 0.45 | plain pockets |
| `gun store owner`, `sporting goods owner` (authored `a:` only) | trader | 0.30 | weapons: ammo+weapons |

Specialty-pocket civilians get **no till and no restock template**; `PocketGenerator` biases exactly ONE of their 0–3 pocket items to the trade's template. The catalog has no gun-store occupation: only an authored NPC wallet (`a:` key) with `gun store owner` / `sporting goods owner` becomes a weapon trader; a population `p:` NPC with those strings stays a plain civilian.

**Stock.** Generated deterministically from `(npc seed, restockDay)`. A trader rolls **8–20 lines** from its template; a civilian rolls **0–3 items** plus its cash. The **same pocket generator** feeds Stealth's pickpocket and body looting, keyed by `ThieveryModel.PocketSeed(personId, worldSeed)` for population NPCs, which Stealth passes as `PickpocketLootRequest.Seed` [agreed: Stealth], so an item stolen is gone from the trade stock — one source of truth. `held` for `F` is the sum of current stock/pocket lines of that `itemId`.

**Restock.** Every 3 in-game days a trader regenerates template stock; items bought from the player persist and are resold at the same price model. Each day cash regains 25% of the gap to its start (`cash += ceil((start − cash) × 0.25)`, capped at start). Both stop when the NPC's city `Collapse01 ≥ 0.6` (no supply lines); after that only barter/leftover stock remains and scarcity rises via `S(type,c)`. The stop threshold is stock/supply, not the cash-refusal threshold (`W < 0.15`).

Restock example: day 0 trader has 12 template lines and cash 1,000; day 3 the template is rerolled, player-bought lines stay, stolen lines stay removed by deltas, and cash moves 25% toward 1,000; day 6 repeats. At `Collapse01 ≥ 0.6` both the template roll and the cash top-up stop.

**Dead/turned NPCs.** The wallet entry is the body's loot (cash + pockets) until looted through `OpenLoot`, then removed as a saved delta (`c:` transient). Dropping that loot as a corpse container is Inventory's work [agreed: Inventory]; until it lands, the wallet path is the only one.

## §5 Trading flow

**Entry.** Dialogue's Trade option (P5) is the entry point; it calls `TradeService.Open(talker unit, npcKey) → TradeSession`, and debug/lab can call the same. `TradeService.Open` performs the trade-specific refusal checks (trust `< −50`, hostility, cash acceptance) and returns a reason enum. P5's dialogue definition and lines remain Dialogue's work; this plan does not edit them `[r2 §3]`.

**Session state.** The session holds two offer lists — player gives / NPC gives — of `(itemId, qty)`, with cash as an ordinary `currency_cash` line. Every change recomputes `valueToNpc`, `valueFromNpc`, `cashToBalance`, and `Accept`. `cashToBalance` is the signed cash that balances the offer:

```
deficit = valueFromNpc − valueToNpc
cashToBalance = deficit > 0 ?  ceil(deficit / W(c)) : −floor(−deficit / W(c))
```

Positive = player pays; negative = NPC pays. Accept is enabled iff the offer, after applying `cashToBalance`, is valid and the payer holds the cash.

**Commit.** `TradeTransaction.TryCommit`:

1. Re-validate the offers against live holdings (quantities may have changed).
2. Capacity check on the receiving stores with `IItemStore.CanAdd`: the player through Inventory's unit-inventory store adapter, the NPC through `NpcWallet`'s own `IItemStore` (virtual-unlimited).
3. Build ONE `ItemTransaction`: every line in both directions, cash as an ordinary line, `markStolenFrom` set on loot/pickpocket lines.
4. Call `ItemTransactions.TryApply(in tx)` — all-or-nothing, exact rollback, Inventory's code [agreed: Inventory].
5. On `Ok`, record the monotonic `TransactionId` (a retried commit is a no-op), then award Trust and XP. On failure, map Inventory's result to our reason and move nothing.

There is no money-trade escrow, rollback or second store: `TradeTransaction` only validates and supplies the lines, so the codebase has one atomic transfer path. Commit is synchronous in one frame; a save can never observe a half-trade. The trade window closes on save/load/scene change. Failure reasons: `StaleHoldings`, `PlayerOverweight`, `NpcRefused`, `CashUnavailable`, `CashRefused`, `InvalidOffer`, `StaleTransaction`.

| Open/commit result | When |
|---|---|
| `Ok` | Trade opened or committed |
| `NoNpc` | `NpcKey.TryParse` failed or the wallet has no profile |
| `Hostile` | NPC is hostile / in combat |
| `TrustTooLow` | `Trust < −50` |
| `CashRefused` | Offer contains a cash line and `W < 0.15` |
| `NoStock` | NPC has no lines and no cash to trade |
| `WrongMode` | Loot mode used on a living trader or trade mode on a body |
| `StaleTransaction` | Retry with an already-committed id (no-op, success-shaped) |

**Invariants (tests).** Per-`itemId` conservation across both sides; no negative counts; cash conservation; a failed commit leaves both sides byte-identical; an idempotent retry returns the first result without moving anything.

**Trade XP.** Negotiation XP per committed trade = `round(2 + valueTraded/50)`, capped `10`, where `valueTraded = valueToNpc + valueFromNpc`. Levels use melee's `SkillXpCost` curve `[r3 A1]`; the Negotiation XP award goes through `UnitStats` like the other skills (integration detail E3).

**Trust.** A fair-or-better trade for the NPC gives `+1` Trust, capped at `+10` per in-game day. The wallet tracks `TrustGainedDay` and `TrustGainedToday`.

**UI (E3).** Code-built uGUI using the `WorldHUDController.UIFactory.MakeRect/MakeText` pattern `[r4 §2]`. Two columns (yours | theirs), each a slot grid reusing `InventorySlotInteraction` `[r4 §2]`; a middle offer strip; price on `Card_Chip`; cash readout with a coin badge; quantity via minus/plus/max using `CraftingTabController`'s existing project art (no minus/max glyphs exist on the cut sheets) `[agreed: HUD Icons]`; buttons are `Button_Blank_A/B/C` (red) and `Button_Blank_Disabled` with live TMP text "Accept"/"Cancel" — `Button_Primary`/`Button_Secondary`/`Button_Danger` have the words baked in; a "barter only" banner when `W < 0.15`. No tooltip/confirm/numeric entry is added: those do not exist today and the chosen controls cover the need `[r4 §4]`.

```json
{
  "design": { "width": 760, "height": 420 },
  "description": "Trade window; stand-ins marked with gap, rendered read-only by compose.py.",
  "elements": [
    { "name": "Trade_Panel", "anchor": "TL", "sprite": "Bar_Panel_Large", "x": 0, "y": 0, "w": 760, "h": 420, "rot": 0, "order": 100, "group": "Trade", "button": false, "color": "" },
    { "name": "Trade_Header", "anchor": "TL", "sprite": "Strip_Thin", "x": 12, "y": 12, "w": 736, "h": 52, "rot": 0, "order": 102, "group": "Trade", "button": false, "color": "" },
    { "name": "Trade_Title", "anchor": "TL", "sprite": "", "x": 28, "y": 20, "w": 300, "h": 36, "rot": 0, "order": 104, "group": "Trade", "button": false, "color": "#F2E9E4", "text": "Trade", "fontSize": 26, "align": "left", "bold": true },
    { "name": "Trade_Icon", "anchor": "TL", "sprite": "IconBtn_Refresh", "x": 700, "y": 18, "w": 32, "h": 32, "rot": 0, "order": 106, "group": "Trade", "button": false, "color": "", "gap": "MISSING: trade icon" },
    { "name": "Player_Column", "anchor": "TL", "sprite": "Card_Empty", "x": 16, "y": 80, "w": 300, "h": 250, "rot": 0, "order": 104, "group": "Trade", "button": false, "color": "" },
    { "name": "Npc_Column", "anchor": "TL", "sprite": "Card_Empty", "x": 444, "y": 80, "w": 300, "h": 250, "rot": 0, "order": 104, "group": "Trade", "button": false, "color": "" },
    { "name": "Offer_Strip", "anchor": "TL", "sprite": "TopBtn_Plate_A", "x": 324, "y": 80, "w": 112, "h": 250, "rot": 0, "order": 106, "group": "Trade", "button": false, "color": "" },
    { "name": "Offer_Title", "anchor": "TL", "sprite": "", "x": 324, "y": 88, "w": 112, "h": 28, "rot": 0, "order": 108, "group": "Trade", "button": false, "color": "#F0E6E4", "text": "Offer", "fontSize": 17, "align": "center", "bold": true },
    { "name": "Swap_Left", "anchor": "TL", "sprite": "IconBtn_ArrowLeft", "x": 340, "y": 128, "w": 32, "h": 32, "rot": 0, "order": 110, "group": "Trade", "button": true, "color": "" },
    { "name": "Swap_Right", "anchor": "TL", "sprite": "IconBtn_ArrowRight", "x": 388, "y": 128, "w": 32, "h": 32, "rot": 0, "order": 110, "group": "Trade", "button": true, "color": "" },
    { "name": "Cash_Coin", "anchor": "TL", "sprite": "Slider_Badge_Coin_A", "x": 448, "y": 18, "w": 32, "h": 32, "rot": 0, "order": 106, "group": "Trade", "button": false, "color": "" },
    { "name": "Cash_Value", "anchor": "TL", "sprite": "", "x": 486, "y": 20, "w": 140, "h": 32, "rot": 0, "order": 108, "group": "Trade", "button": false, "color": "#FFFFFF", "text": "0", "fontSize": 20, "align": "left", "bold": true },
    { "name": "Accept_Button", "anchor": "TL", "sprite": "Button_Blank_A", "x": 444, "y": 348, "w": 140, "h": 52, "rot": 0, "order": 120, "group": "Trade", "button": true, "color": "" },
    { "name": "Accept_Label", "anchor": "TL", "sprite": "", "x": 444, "y": 362, "w": 140, "h": 28, "rot": 0, "order": 122, "group": "Trade", "button": false, "color": "#FFFFFF", "text": "Accept", "fontSize": 19, "align": "center", "bold": true },
    { "name": "Cancel_Button", "anchor": "TL", "sprite": "Button_Blank_B", "x": 604, "y": 348, "w": 140, "h": 52, "rot": 0, "order": 120, "group": "Trade", "button": true, "color": "" },
    { "name": "Cancel_Label", "anchor": "TL", "sprite": "", "x": 604, "y": 362, "w": 140, "h": 28, "rot": 0, "order": 122, "group": "Trade", "button": false, "color": "#FFFFFF", "text": "Cancel", "fontSize": 19, "align": "center", "bold": true },
    { "name": "Barter_Banner", "anchor": "TL", "sprite": "Toast_Warning", "x": 16, "y": 348, "w": 410, "h": 52, "rot": 0, "order": 120, "group": "Trade", "button": false, "color": "" },
    { "name": "Barter_Label", "anchor": "TL", "sprite": "", "x": 26, "y": 362, "w": 390, "h": 28, "rot": 0, "order": 122, "group": "Trade", "button": false, "color": "#FFFFFF", "text": "Barter only", "fontSize": 18, "align": "left", "bold": true }
  ]
}
```

Stand-ins until the user's next sheet: trade icon `IconBtn_Refresh` (marked `"gap": "MISSING: trade icon"`), swap arrows `IconBtn_ArrowLeft` + `IconBtn_ArrowRight`, coin `Slider_Badge_Coin_A/B/C`, barter-only `Toast_Warning` (or `Button_Blank_Disabled` + text) [agreed: HUD Icons]. Render read-only with `python tools/icon-sheet/compose.py --layout <json> --output <png>` (sprites from `artifacts/icon-sheet/named_all/`).

**Art request (for the user's next sheet).** Trade icon (also needed by NPC Dialogue's `Opt5_Icon_Gap`); swap arrows; barter-only stamp; coin stack. Until then the stand-ins above are what renders.

## §6 Other money flows (all through `ItemTransactions.TryApply` + the NPC wallet)

| Flow | Owner chat | API they call | Money effect | Status |
|---|---|---|---|---|
| Begging | NPC Dialogue | `ISocialCashService.TryGiveFromNpc(npcKey, amount, receiver, out given)` | wallet −, receiver + `currency_cash` | Seam in `Zombera.Social` (World); host adapter in E2 [agreed: NPC Dialogue] |
| Bribe | Wanted | `ISocialCashService.TryPayToNpc(payer, "p:<PersonId>", amount, out paid)` | player −, officer wallet + | Inert until cash [agreed: Wanted] |
| Fine | Wanted | `TryPayToNpc(payer, "sink:police", amount, out paid)` | player −, removed from economy | Inert until cash; sink key [agreed: Wanted] |
| Pickpocket | Stealth | `IPickpocketLootSource.TransferPickpocketLoot(in PickpocketLootRequest)` → `EconomyService.TakePocket` | wallet pocket/cash −, thief +, items Stolen-flagged | One hook agreed [agreed: Stealth] |
| KO'd human loot | Melee | `TradeService.OpenLoot(looter, target)` via `"ko_body"` | wallet → player | `CanLoot=true`; provider owned by Melee [agreed: Melee] |
| Dead/turned human loot | Population + NPC Dialogue | `OpenLoot` via the `"loot_body"` provider | wallet → player, entry removed | Lazy dead-state read [agreed: Population] |
| Squad/survivor corpse | Inventory | Inventory's corpse containers | store drops into corpse | Inventory dependency (D5, §9) [agreed: Inventory] |
| Faction base selling / TRADE STATUS | Factions | — | later | Stub logs only `[r1 §3]` |

**Begging.** The existing formula keeps `$21/37/51` a day at Negotiation 1/50/100 `[r2 §4]`. `TryGiveFromNpc` clamps `amount` to remaining `NpcCashOf(npcKey)` and pays `given`; `NpcCashOf` drives the amount from **remaining** cash, not the static profile. The amount stays an `int` because the item quantity is an `int`.

**Bribe/fine.** `HasCurrency`/`CashOf` feed `PoliceStopModel.Resolve(hasCurrency, playerCash, ...)` `[r3 C]`. A successful fine goes to `sink:police` (removed from the economy); a successful bribe goes to the officer's wallet, keyed `p:<PersonId>`. This ends the "confiscate + 1 h" placeholder. A failed bribe is `+1★`, not a fine `[r3 C]`. The evidence locker holds only confiscated stolen goods: Inventory's `int ConfiscateStolen(IInventoryHolder from, IInventoryHolder locker)` moves Stolen-flagged items and nothing else — clean cash and clean items are never confiscated [agreed: Wanted].

**Pickpocket.** Stealth owns the roll and exposes ONE hook with one registrant — `struct PickpocketLootRequest { Unit Thief; Unit VictimOrNull; int CivilianPersonId; int ThievingLevel; uint Seed; IRandomSource Random; Vector3 Position; }`, `interface IPickpocketLootSource { int TransferPickpocketLoot(in PickpocketLootRequest r); }`, and `StealthActions.RegisterLootSource(...)`; a built-in fallback runs when nothing is registered [agreed: Stealth]. Money-trade's adapter maps victim → `p:<PersonId>` and calls `EconomyService.TakePocket`, which removes ONE pocket line, or a cash share `round(cash × (0.15 + 0.35·E(Thieving)))`, from the wallet into the thief's store. It moves the lines with `ItemTransactions.TryApply`, `markStolenFrom = victim key` on every item line and **no flag on cash**, and returns the number of items moved. There is no `StolenGoodsLedger`: the Stolen state is part of Inventory's stack key `(defId, quality, stolenFromOwnerKey)` or the instance; money-trade only reads it for fence prices [agreed: Inventory].

**KO/dead humans.** `bool TradeService.OpenLoot(Unit looter, Unit target)` maps `target → npcKey` with `PopulationPersonId.Of(target)` (one home for the mapping) and returns false when nothing is lootable. It opens the same `TradeSession` in "loot" mode with no prices: take-all or per line. NPC Dialogue owns the shared E-interact resolver: money-trade registers `Zombera.Interaction.IInteractionTargetProvider` with Kind `"loot_body"`, Priority 250, for DEAD bodies (`Register` in OnEnable / `Unregister` in OnDisable); Melee owns `"ko_body"` while `UnitKnockout.IsOut && CanLoot` and its Execute calls `OpenLoot`. The two are disjoint by state; prompt is `E  Loot <name>` [agreed: Melee, NPC Dialogue, Direct Control]. Dead/turned state is a lazy read of `PopulationService.TryGetPerson(id).State` on interact — no event, because most deaths happen in the 10 s data-only outbreak tick and raise none; values are "as of the last outbreak tick" [agreed: Population]. The same `PocketGenerator` supplies body loot as trade pockets, so a stolen item is not duplicated. House/world containers are Inventory's; Stealth only raises `PerceptionService.ReportWitnessableAct(actor, WitnessKind.Theft/Burglary, pos, targetKey)` [agreed: Stealth].

**Out of scope.** Selling to faction bases and the FactionsTab `TRADE STATUS` button are later work `[r1 §3]`.

## §7 Code fit

**Pure core.** `Assets/01_Game/00_Framework/Core/Economy/`, assembly `Zombera.Core`, namespace `Zombera.Economy`. No `UnityEngine` usage by convention; the asmdef itself allows engine references `[r3 A3]`. Inventory's `Zombera.Inventory` types live in the same `Zombera.Core` assembly with no `UnityEngine`; our only compile-time seam to them is the stub until their core lands [agreed: Inventory]. C# 9, every file under 500 lines, every method cognitive complexity under 15.

| Type | Responsibility |
|---|---|
| `EconomyTuning` | Constants: spreads, cash floor/refusal, restock days, till cap, XP cap, transaction limits. |
| `CashWorth` | `W(c)` and `smoothstep`; floor 0.05. |
| `ScarcityModel` | `S(type,c)` table and `V = economyValue · S`. |
| `PriceModel` | `B`, `A`, buy/sell quotes, `F`, fence `B × 0.60` for stolen lines, validity, `cashToBalance`. |
| `TradeSkill` | `E`, `s`, `r`, `a`, spread clamp, greedy modifier. |
| `ItemValueTable` | `itemId → economyValue/type`; loaded from `item-values.json` offline; asset values in Unity. |
| `IItemStore` (stub) | E0-only copy of Inventory's pure interface: `Count(defId)`, `CanAdd(defId, qty)`, `TryAdd`, `TryRemove` (+ instance overloads). Marked "replace with Zombera.Inventory when it lands". |
| `ItemTransaction` / `ItemTransactions` (stub) | E0-only copy of Inventory's line batch (`fromStore`, `toStore`, `defId`/`instanceId`, `qty`, `markStolenFrom`) and `TryApply(in tx)`; all-or-nothing, exact rollback. Deleted when Inventory lands. |
| `InMemoryItemLedger` | Offline test double implementing the stub `IItemStore`; never production code. |
| `TradeOffer` | Two offer lists, `(itemId, qty)`, cash as `currency_cash`. |
| `TradeEvaluation` | `valueToNpc`, `valueFromNpc`, `cashToBalance`, `Accept`, refusal reason. |
| `TradeTransaction` | Re-validate, `CanAdd`, build ONE `ItemTransaction`, call `ItemTransactions.TryApply`, record `TransactionId`, then Trust/XP. No escrow. |
| `NpcWallet` | Per-`npcKey` cash, stock/pocket lines, restock day, generated start, deltas; implements `IItemStore`. |
| `NpcWalletLedger` | Deltas, restock, `held`, serialise/deserialise to one JSON string. |
| `OccupationTradeProfile` | Pure occupation → `{isTrader, template, baseSpread}`. |
| `StockGenerator` | Deterministic 8–20 trader lines from `(seed, restockDay)`. |
| `PocketGenerator` | Deterministic 0–3 items + cash; shared by trade, pickpocket, body loot. |
| `EconomyIds` | `CurrencyCash = "currency_cash"` and sink key. |

File layout: one public type per file under `Core/Economy/` (`EconomyTuning.cs`, `CashWorth.cs`, `ScarcityModel.cs`, `PriceModel.cs`, `TradeSkill.cs`, `ItemValueTable.cs`, `InMemoryItemLedger.cs`, `TradeOffer.cs`, `TradeEvaluation.cs`, `TradeTransaction.cs`, `NpcWallet.cs`, `NpcWalletLedger.cs`, `OccupationTradeProfile.cs`, `StockGenerator.cs`, `PocketGenerator.cs`, `EconomyIds.cs`). `InventoryStub.cs` is the one multi-type file: the E0-only copy of Inventory's `IItemStore`/`ItemTransaction`/`ItemTransactions` signatures, its header saying "replace with Zombera.Inventory when it lands". No file may grow by partial accretion past 500 lines; split by responsibility instead.

**Shared dependencies.** `SkillProgressionCurve` (ns `Zombera.Characters`, `Core/Skills`) and `IRandomSource` (`Zombera.Core`, `Core/Random`) are not live `[r3 A]`. E0 links them from `peaceful-raman-1460ce` by path, as melee did `[r3 A]`. The Unity apply waits until they land in the live tree.

**Host assembly.** `UnitInventory` is under `03_Characters`, owned by `Zombera.Gameplay.asmdef` `[r1 §2]`, but Dialogue's `ISocialCashService` seam lives in namespace `Zombera.Social` in the **World** assembly, and `Zombera.World` can see `UnitInventory` through its existing references. Host adapters therefore live in **`Zombera.World`** [agreed: NPC Dialogue]; verify the exact asmdef references in E2.

| Host type | Responsibility |
|---|---|
| `EconomyService` | Bootstrap like `PopulationService` `[r3 B]`; `TakePocket`, `OpenLoot`; idempotent; logs once. |
| `SocialCashService : ISocialCashService` | Dialogue seam: `HasCurrency`, `CashOf`, `NpcCashOf`, `SeedNpc`, `TryGiveFromNpc`, `TryPayToNpc`; registered via `NpcDialogueService.SetCashService`, replacing `NullSocialCashService`. |
| `NpcLootSource : IPickpocketLootSource` | Maps `PickpocketLootRequest` → `p:<PersonId>`, calls `TakePocket`, returns items moved. |
| `LootInteractionProvider : IInteractionTargetProvider` | Kind `"loot_body"`, Priority 250, dead bodies; Register/Unregister in OnEnable/OnDisable. |
| `EconomySaveProvider` | In `Zombera.Save`; additive `GameSaveData.economyState` string (pattern = `populationState` `[r1 §6]`). |
| `TradeWindow` | In `Zombera.World` (the HUD assembly) `[r4 §2]`; code-built uGUI. |

`EconomySaveProvider` stores only the NPC wallet deltas and the transaction id counter — no stolen ledger and no player balance. Player cash is already in the player inventory, and the Stolen flag is saved by Inventory's item save [agreed: Inventory]. A save version/migration path is needed for the additive field.

**Tests.** `Assets/Tests/EditMode/Economy` with asmdef `Zombera.Tests.Economy`; offline `tools/offline-world/money-lab/tests/EconomyCore.Tests.csproj` (dotnet test, links Core sources by path). E0 links `InventoryStub.cs`; the stub is deleted when `Zombera.Inventory` lands.

## §8 Phases (cheapest offline first)

| Phase | Work | Depends on (must be live first) | Exit gate |
|---|---|---|---|
| **E0** | Pure core + `tools/money/item-values.json` + NUnit; marked `InventoryStub.cs` | none — offline | Offline `dotnet test`: conservation, rollback, idempotent, no-arbitrage brute force, W(c) table, example table cells, restock bounds, same seed → same stock |
| **E1** | `tools/offline-world/money-lab`: 30-day sim on a census-style NPC set; begging, trading, pickpocketing, fines across an outbreak curve; JSON + PNG charts (price vs skill, W vs collapse, trader cash over days, player cash by strategy) | E0 | Begging stays `$21/37/51 ±10%`; no strategy exceeds `2×` begging income without risk; random-search arbitrage finds 0 |
| **E2** | Host adapters offline-compiled (Roslyn against `A:\Zombera Library/ScriptAssemblies`, like population): `EconomyService`, `SocialCashService`, `NpcLootSource`, `LootInteractionProvider`, save provider, editor tools (author the 12 consumable assets + apply `item-values.json`; Inventory owns the `currency_cash` asset). No ledger adapter — Inventory's. | Inventory's `IItemStore`/`ItemTransaction` (stub until their core lands); Dialogue's `ISocialCashService`/`NpcKey`; Weapons' `SkillProgressionCurve`/`IRandomSource`; verify `Zombera.World` asmdef refs | Compile 0 errors; adapter tests pass |
| **E3** | Trade-window UI offline: layout JSON + offline render via HUD Icons' `compose.py`; then the uGUI builder. No `TryTransfer` re-point — Inventory's. | E2; HUD Icons' sprite names and `compose.py` | Render diff reviewed; compile 0 |
| **E4** | Unity slot (queue go only): apply, recompile, EditMode tests, play probe: talk → trade buy 2 cans → save → load → identical balances; beg; fine. Never save scenes. | E3; every E2 dependency live in the tree | Probe balances identical; no scene save |
| **E5** | Flows: register `IPickpocketLootSource`; `loot_body` provider + `TradeService.OpenLoot`; fence prices live. | E4; Stealth's hook + fallback, Dialogue's interaction registry, Melee's `"ko_body"`, Inventory's Stolen flag/`ConfiscateStolen` | Each flow has an EditMode test and a play probe |
| **E6** | Balancing pass from play-test numbers | E4/E5 numbers | Tuning table updated; no new flow |

E0/E1 have no Unity dependency and run in parallel. E2/E3 are compile/render only. E4 is the only phase that touches the live Unity project, and it is queue-go. E5 is three small applies; E6 changes tuning only.

## §9 Coordination

| Chat | What they give | What I give | Status |
|---|---|---|---|
| Inventory Storage | Item model, stores, containers, transfers, item saves; `IItemStore`, `ItemTransaction`/`TryApply`; Stolen stack key; squad persistence; corpse containers; `ConfiscateStolen`; `TryTransfer` re-point | `currency_cash` numbers, `NpcWallet : IItemStore`, price/fence rules, `markStolenFrom` on loot/pickpocket lines | Agreed [agreed: Inventory] |
| NPC Dialogue | `NpcProfile`/`NpcSeedInputs`, `NpcKey.TryParse`, Trade option (P5), `ISocialCashService` in `Zombera.Social`, interaction resolver | `SocialCashService`, `NpcWalletLedger`, `TradeService`, `TradeWindow`, `"loot_body"` provider | Seam agreed [agreed: NPC Dialogue] |
| Wanted | `PoliceStopModel.Resolve`, fine/bribe amounts, confiscation flow | `TryPayToNpc`, `sink:police`, evidence-locker call | Inert until cash [agreed: Wanted] |
| Stealth | `TheftOutcome`/roll, `IPickpocketLootSource` hook + fallback, `ReportWitnessableAct` | `TakePocket`, shared `PocketGenerator`, fence reader | One hook agreed [agreed: Stealth] |
| Melee | `MeleeTakedownModel.CanLoot`, `"ko_body"` provider, `OpenLoot` call | `TradeService.OpenLoot`, `TradeSession` "loot" mode | [agreed: Melee] |
| Population | `Collapse01`, city ordinal, `PersonSkills.Roll`/`PersonStatKeys`, lazy dead/turned state | Wallet keyed `p:<PersonId>`, body loot | [agreed: Population] |
| HUD Icons | Stand-in sprites, `compose.py`, next-sheet art | `trade_layout.json` (group "Trade"), art request list | Agreed [agreed: HUD Icons] |
| Weapons | `SkillProgressionCurve` + `IRandomSource` landing live | E0 path link, migration note | Not live yet `[r3 A]` |

Dialogue's `ISocialCashService` seam (namespace `Zombera.Social`, World assembly; `NullSocialCashService` is the default and `NpcDialogueService.SetCashService(...)` installs ours) [agreed: NPC Dialogue]:

```csharp
bool HasCurrency(Unit unit);
int CashOf(Unit unit);
int NpcCashOf(string npcKey);
void SeedNpc(string npcKey, in NpcSeedInputs inputs);
bool TryGiveFromNpc(string npcKey, int amount, Unit receiver, out int given);
bool TryPayToNpc(Unit payer, string npcKey, int amount, out int paid);
```

`npcKey` prefixes: `p:` population, `s:` survivor/unit, `a:` authored, `c:` anonymous crowd. `NpcKey.TryParse` validates. `SeedNpc` is called once per key when the registry builds the profile. The shared E-interact contract is `side-session-notes interaction-resolver.md`; `PopulationPersonId.Of(target)` is the one target→id mapping.

**D4/D5 are Inventory dependencies.** Cash on a squad member is safe once Inventory's squad persistence lands; body cash drops once their corpse containers land [agreed: Inventory]. This plan adds no squad-inventory save fields and no corpse prefabs (its only save addition is `GameSaveData.economyState`) — until then squad-carried cash is lost on load, and a body's wallet is lootable only through `OpenLoot` while the wallet entry exists.

Hand-off order: (1) Inventory lands `Zombera.Inventory` (`IItemStore`, `ItemTransaction`/`TryApply`); (2) Dialogue lands `NpcSeedInputs`, `NpcKey`, the Trade option and the World seam; (3) weapons lands `SkillProgressionCurve`/`IRandomSource`; (4) E0/E1 are pure/offline and can start before any of those, against the stub; (5) E2 adapters compile; (6) E3 layout/render; (7) E4 is the first live apply; (8) E5 registers the Stealth/Melee/Dialogue hooks.

## §10 Decisions for the user

| Id | Question | Options | Recommendation | Why |
|---|---|---|---|---|
| **D1** | Currency implementation | Cash item `currency_cash`, maxStack 1,000,000 / wallet field | **Cash item** | Player save and every item flow already use `itemId` `[r1 §6]`; one code path. |
| **D2** | Cash devaluation by city collapse | W(c) curve + barter-only past ~77% / fixed dollars | **W(c)** | Collapse should hit cash and supply, not leave a stable dollar. |
| **D3** | Missing consumable content | Add 12 starter items + value all 54 / leave empty | **Add** | Zero Food/Medical/Ammo/Material assets today `[r1 §7]`. |

D4 (squad inventory persistence) and D5 (lootable bodies) are gone from this table: both are Inventory Storage's work and are tracked as dependencies in §9 [agreed: Inventory].

### Decisions log

- **2026-11-01 — KO loot takes the target's own bag, with no new identity.** A living downed unit with a
  `UnitInventory` is looted from that bag; no wallet is created and no NPC key is required. Not theft unless
  the owner has a person id. Taken 2026-11-01 by GrandPlan on the user's “do recommended”; user may overrule.
  Alternative not taken: add a unit owner key across Inventory, Stealth and Save so robbing any survivor can
  be a crime.
- **2026-11-01 — Not theft once the owner is dead or turned.** A living downed owner with a person id stays
  theft if witnessed; dead or turned is never theft. Taken 2026-11-01 by GrandPlan on the user's “do
  recommended”; user may overrule. Alternative not taken: keep a dead person's goods theft if witnessed, as
  `TheftRules` does by default.

## §11 Open issues / risks

- **`Zombera.Inventory` core not live yet.** E0 uses a marked stub of `IItemStore`/`ItemTransaction`/`ItemTransactions`; delete it when Inventory's core lands [agreed: Inventory].
- **Shared Core deps not live.** `SkillProgressionCurve` and `IRandomSource` exist only in the two named worktrees, not in live `A:\Zombera` `[r3 A]`. E0 can link by path; E4 must wait.
- **Charm enum not live.** `UnitStatKey` stops at 17; `Charm=19` exists only in `PersonStatKeys` `[r3 B]`. Use `PersonStatKeys` ids in the core and map to the host's skill id when the enum lands.
- **Cash cap contradiction.** `NpcProfile.Cash` is built `0–400`; NPC Dialogue's PLAN §5a says `0–1000` `[r2 §1]`. This plan uses the built 0–400 and the till formula on top.
- **Save mid-trade.** Commit is synchronous, but a save while the window is open closes and discards offers; no half-trade can be serialized. The `TransactionId` counter itself must be saved with `economyState`.
- **Anonymous crowd cash not persisted.** A `c:` key is transient; re-begging after despawn is an exploit. Mitigation: Dialogue's `LastBegDay` on `c:` keys is transient too, so cap begging per `c:` key per real minute (not per in-game day).
- **`W < 0.15` makes fines/bribes unpayable in cash.** Wanted should treat `HasCurrency` as false (jail/detention) rather than accept dollars that are worth <0.15 vu each; the alternative is a free bribe, which the design does not allow `[r3 C]`.
- **`[contradiction]` Cash is `Material`, but `S(Material,c)` would raise its value as the city collapses.** The plan bypasses `S` for `currency_cash` and uses `W(c)` exactly; without this exception the devaluation curve and the scarcity formula fight each other.
- **`[contradiction]` Occupation templates.** The brief names grocer/convenience, doctor, gun store and sporting goods; `OccupationCatalog` has none of those strings `[r2 §1]`. The mapping uses proxies; `gun_store`/`sporting_goods` must be authored by NPC Dialogue or supplied by explicit NPC tagging before weapon/ammo traders exist.
- **`[contradiction]` Asset count in this worktree.** Research and live have 54 `ItemDefinition` assets (40 clothing + 14 weapons) `[r1 §7]`; the `money-trade-684a83` snapshot has 48. E0's editor tool must resolve ids against the live registry, not enumerate the branch.
- **No tooltip/confirm/numeric entry.** The UI deliberately uses minus/plus/max and a single Accept button; a confirm dialog and numeric input are new work if later requested `[r4 §4]`.
- **`NpcSocialState` has no cash field.** The wallet is the only cash source; do not add a second cash field to social state `[r2 §1]`.
- **No NPC/trader `UnitRole`.** `UnitRole` has no NPC/trader member `[r1 §2]`; identity is the `npcKey`, not the role, so generated NPCs do not need a new unit prefab.
- **`InventoryManager` is unused by prefabs.** It has 0 prefabs `[r1 §2]`; Inventory's unit-inventory adapter binds to `UnitInventory` only, with no fallback branch.
- **Save versioning.** `GameSaveData.economyState` is additive; old saves must deserialize with an empty wallet and a new transaction id, not a failed load `[r1 §6]`.

## Bounty payouts and ransom (agreed 2026-11-03, design only)

Agreed with Wanted Police and NPC Dialogue; nothing built yet.

- **Bounty hand-in:** `EconomyService.PayBounty(Unit receiver, long amount, string payerKey)`, payerKey `gov:<siteKey>` (a Government site's StableId in decimal, or `police.<cityOrdinal>.<stationIndex>`). Government money is minted, not drawn from a till, so `TillCap` does not apply and there are no IOUs or instalments. It refuses only an invalid receiver or amount <= 0; cash that does not fit is dropped at the receiver's feet and counted as paid. Wanted calls `PrisonService.TryAdmit` first, then PayBounty, then clears the bounty.
- **Paying your own bounty or a checkpoint fine:** `EconomyService.TryCollectFine(Unit payer, long amount, string payeeKey)`. The cash is destroyed (the money sink).
- **Collapse:** Government pays the nominal amount; W(c) already makes that cash worth less, and traders refuse it below 0.15.
- **Stacks:** `currency_cash` maxStack is 1,000,000, so the largest bounty fits one stack.
- **Ransom:** `QuoteRansom(int captivePersonId, string payerKey, string receiverKey)` and `TryPayRansom(string payerKey, string receiverKey, long amount)`. Both directions: a faction or household paying the player, and the player paying a faction for a held squad member. Price is the captive's bounty, otherwise a faction tier x rank base; a household pays at most what it holds; haggling uses the trade spread. A moved amount below the quote means no release (NPC Dialogue). Treasury keys: `gov:<siteKey>`, `fac:<factionId>`.
- **Price scale:** item values are 20-100x below Wanted's bounty scale (median item 9, trading income 18-30 a day, theft bounty 1,000 in the breakdown phase). Joint recommendation with Wanted: multiply all item values and cash constants by 20. **User chose ×20 (2026-11-03).**

## ×20 rescale (2026-11-03, proved offline, booked)

- Item values ×20 (cash stays 1); TillCap 40000, TillFlat 4000, BuyPriceMinimum 20, XpValueDivisor 1000 (XP per trade unchanged).
- Social (NPC Dialogue's OK): CashWealthScale 4.0, CashMax 8000, BegMinAmount 20, NpcAuthoredProfile cash 1700; beg floor = min(BegMinAmount, cash).
- Wanted (its OK): FinePerStar 500, BribePerStar 1000, ×10 not ×20, so a fine never exceeds the escape bounty.
- Package `artifacts/money/x20/` (code patch 20 files, values patch 129 assets). Offline: Build-Host PASS, 253/253, all gates, Build-Offline 16/16.
- Pending: the slot; Farming's 15 and Vehicle's 2 ids after their slots; Garments sets Button_Up_Shirt_M 160 / Denim_Shorts_M 200; UI cash plate at 6–7 digits needs a play screenshot (next play slot).
