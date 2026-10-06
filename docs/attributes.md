# Zombera Attributes & Skills System

> Rewritten for the two-tier split. Several claims in the previous revision were wrong and are
> corrected below, most notably a reference to an `EnemySensor.Sense()` that does not exist in this
> project, and `XxxLeveledUp` events that are not declared anywhere.

## Overview

Character capability is split into **two tiers plus one derived stat**.

| Tier | Count | Trained by | Assigned to jobs? |
|---|---|---|---|
| **Attributes** (`UnitAttributeType`) | 5 | **Living** — carrying, sprinting, taking damage, eating | No |
| **Skills** (`UnitSkillType`) | 12 | **Doing the job** | Yes — each maps to a `WorkJobType` |
| **Derived** (`UnitStatKey.Toughness`) | 1 | Nothing — computed from Constitution | No |

The whole basis of the split is the middle column. If a stat improves by *surviving*, it is an
attribute. If it improves by being *assigned*, it is a skill. In a squad game the job of an attribute
is to answer "who should I assign where"; the job of a skill is to answer "how good is this pawn
right now".

**There is deliberately no coupling between the tiers.** Attributes do not cap skills, boost their XP
rate, or add flat bonuses to them. Both tiers are 1–100 (`UnitStats.MinSkillLevel` /
`MaxSkillLevel`) and grow independently.

### The three enums

| Enum | Role | Rules |
|---|---|---|
| `UnitStatKey` | **Persistence key.** Every stored level, XP value, progression row, armour bonus and save field resolves through this. | **Append only. Never reorder, never remove, never renumber.** |
| `UnitAttributeType` | Tier 1, player-facing. | Free to re-cut; drive from `UnitStatCatalog.AllAttributeTypes`. |
| `UnitSkillType` | Tier 2, player-facing. | Free to re-cut; drive from `UnitStatCatalog.AllSkillTypes`. |

`UnitStatKey` exists because the two tier enums are exactly the things most likely to be re-cut as the
design moves, and the values are **persisted as bare integers** — in `AttributeConfiguration` assets,
in `ArmorStatBonus` / `ItemStatBonus` on armour and item assets, and in save files. Keying any of
those by a tier enum means a re-cut silently re-points authored data at a different stat. Members
`0–10` of `UnitStatKey` are the original flat list in its original order, so every value already
authored still resolves to the stat it was written for.

`UnitStatKey.Toughness = 5` is a **reserved slot**: it is skipped over so that Constitution through
Stealth did not shift, and it holds no level. Reading it throws rather than returning a silent zero.

---

## Tier 1 — Attributes

All five are trained only by things that happen to a body. None is assignable as work.

| Attribute | Effects | XP sources |
|---|---|---|
| **Strength** | Outgoing melee/unarmed damage (1×–3×); knockback chance; max-HP multiplier (0.2%/level); 30% of the encounter melee-accuracy formula and 50% of evasion. | Weight-training reps; walking while heavily loaded; landing hits while heavily loaded (unarmed gets a multiplier). |
| **Agility** | Move speed (1×–1.4×); dodge chance (0–25%); 50% of evasion. | Sprinting distance. |
| **Constitution** | **Primary max-HP stat** (0.5%/level). Also the sole source of the derived Toughness damage reduction. | Surviving damage; eating food; consuming vitamins. |
| **Endurance** | Max stamina (1×–2×) and stamina regen (1×–1.75×). | Time spent physically exerted (sprinting). |
| **Perception** | Detection range (1×–1.75×) and an aim bonus (0–25%). | `RecordSpottingTime` — **no call site yet**. |

Note on Endurance: `GetEnduranceWorkUptimeMultiplier()` is declared as the intended "how long can this
pawn keep working" hook for `WorkManager` task duration, but **nothing consumes it yet**.

---

## Tier 2 — Skills

| Skill | Category | Effects | XP sources |
|---|---|---|---|
| **Shooting** | Combat | Ranged damage (1×–1.5×), effective range, hit chance; bow draw time (the only live equipment-bonus read); 30% of melee accuracy, 35% of initiative. | Landing ranged hits. |
| **Melee** | Combat | Damage (1×–1.75×), attack speed, knockback chance; 40% of accuracy and initiative. | Landing melee hits. |
| **Medical** | Support | Heal-amount multiplier (1×–1.5×). | Healing applied. |
| **Engineering** | Production | Build-placement cooldown reduction. | Placing construction pieces. |
| **Crafting** | Production | Craft speed and quality. **Split out of Engineering** — see the migration note below. | `RecordCraftItemCompleted` — **no call site yet**. |
| **Scavenging** | Field | Loot roll multiplier (1×–1.5×). | Searching containers. |
| **Stealth** | Field | Crouch/crawl move speed. | Time spent crouching or crawling. |
| **Vigilance** | Combat | Sentry spot range and reaction time. | `RecordWatchTime` — **no call site yet**. |
| **Cooking** | Support | Food nutrition and poison resistance. | `RecordMealPrepared` — **no call site yet**. |
| **Negotiation** | Field | Faction standing gain and trade prices. | `RecordFactionDealClosed` — **no call site yet**. |
| **Mechanics** | Production | Repair speed and cost for vehicles/generators/turrets. | `RecordRepairWork` — **no call site yet**. |
| **Leadership** | Field | Squad capacity and command aura radius. | `RecordOrderIssued` — **no call site yet**. |

---

## Derived — Toughness

Toughness **is not a stat you train**. It reduces incoming damage by 0–50% and is computed from
**Constitution** at read time.

It used to be a leveled stat that earned XP from `damage × toughnessRate` — meaning being shot made you
tougher, which is backwards. It also shared a damage-based XP trigger and a max-HP multiplier with
Constitution, which is what made Toughness, Constitution and Endurance read as three names for hit
points. The damaging-reduction *effect* and its tuning field
(`toughnessDamageReductionAtLevel100`) are unchanged; only its source moved.

Applied in `UnitHealth.TakeDamage()` via `ApplyToughnessDamageReduction()`.

---

## Register of declared-but-unconsumed effects

This is the failure mode this codebase repeats: an effect is written into `UnitStats.Effects.cs`, a doc
claims it works, and no system ever calls it. The following are known and deliberate — each has a doc
comment at its declaration saying so. **Wire the consumer before trusting the number.**

| Declared | Status |
|---|---|
| `GetStealthDetectionRadiusMultiplier()` | Zero gameplay callers; only a tooltip string reads it. Stealth's real effect is posture speed. |
| `GetPostureDetectionMultiplier()` | **Zero callers anywhere**; `crouchDetectionMultiplier` / `crawlDetectionMultiplier` are unreachable. |
| Equipment stat bonuses (`GetStatValue`) | Exactly **one** gameplay caller (`PlayerInputController.Bow`, Shooting). `ArmorStatBonus` / `ItemStatBonus` data is therefore largely inert, including `Camouflage_Hex_Patter_Armor` → Scavenging +1. |
| `GetEnduranceWorkUptimeMultiplier()` | No callers. |
| `GetPerceptionDetectionMultiplier()`, `GetPerceptionAimBonus()` | No callers. |
| `GetCraftingSpeedMultiplier()`, `GetCraftingQualityBonus()` | No callers — `CraftingService` uses its own inline `1 + level × 0.02` formula. |
| All Cooking / Vigilance / Negotiation / Mechanics / Leadership effects | No callers; their training systems do not exist. |
| `WorkManager.manualPrioritiesEnabled` | Saved and restored, never read by the matching path. |
| `DialogueEvent.moraleImpact` | No readers. Morale was deliberately removed; the only surviving `morale` field is read by recruitment rolls. |

**Corrections to the previous revision of this doc:**

- ~~"Stealth XP accumulates when the unit evades `EnemySensor` detection"~~ — **false**. There is no
  `EnemySensor` class in this project. Stealth XP is awarded for **posture alone** and never tests
  whether anything was looking.
- ~~"Food/consumable system doesn't exist yet"~~ — **false**. `UnitInventory` calls
  `RecordMealConsumed` for `ItemType.Food` and `RecordVitaminConsumed` for `ItemType.Vitamin`, so
  eating already trains Constitution. What does not exist is a **cooking** system (preparing meals)
  and any hunger/nutrition simulation.
- ~~"Melee attack speed and knockback — not wired yet"~~ — **stale**; both are consumed.
- ~~`public event Action<int> XxxLeveledUp`~~ — **no such events are declared.** The only stat event is
  `UnitStats.StaminaChanged`.

---

## Remaining migration

**Existing crafting recipes still train Engineering.** `Crafting` was split out of Engineering, but the
authored recipes (`Recipe_SledgeHammer.asset`, `Recipe_Bandage.asset`) still read
`requiredSkillType: Engineering`, so the new Crafting stat will never train until they are migrated.
`requiredSkillLevel` is `0` on both, so no gate is lost either way. This is a content decision, not a
code one.

**The `WorkJobType` gap.** `WorkJobType` has six members — Looting, Mining, Building, Guarding,
Cooking, Crafting — but only three have providers. `Mining`, `Guarding` and `Cooking` are unreachable
through **four independent rejections** (`IsJobAllowed`, `CanPerformJob`'s `_ => false`,
`WorkerBrain.TryAcquireTask`'s `default:` arm, and the UI marking them `IsImplemented = false`). This is
why Vigilance and Cooking have nowhere to attach.

Also note `WorkAssignmentProfile.SetAll` loops `for (var i = 0; i < 6; i++)` — a hardcoded 6, so a
seventh job type would silently never be cleared by a preset.

---

## Persistence

- **Save format is name-keyed** (`JsonUtility` + `[FormerlySerializedAs]` in `UnitStatsSaveData`),
  wrapped by `SaveFileCodec` and `SaveMigrationService`. Missing keys load as defaults; unknown keys are
  ignored.
- `UnitStatsSaveData` mirrors `UnitStatCatalog.TrainableStatKeys` **by hand**. A stat added to the
  catalog without a field there is silently never saved or loaded. This is guarded by
  `UnitStatCatalogTests.EveryTrainableStat_HasLevelAndXpFieldsInTheSaveDto`, which reflects over the DTO
  and fails when the two drift.
- **Saves are name-keyed JSON**, proven against real save files: identity is carried by the field name
  (`strength`, `shooting`, …), never by an enum index. Reordering `UnitStatKey` therefore cannot corrupt
  a save — only the `.asset` surfaces listed above.
- `SaveMigrationService.CurrentVersion` is **6**. `MigrateV5ToV6` is a normalizing no-op, because none is
  needed: the retired `toughness`/`toughnessXp` keys are ignored on load and the seven appended stats
  arrive at their field default, which `SetStatProgress` clamps up to `MinSkillLevel`. The bump exists so
  a save envelope records which side of the tier split it was written on.

### Resolved data defect: two armour assets pointed at the retired slot

`T-Shirt 1_Armor.asset` and `T-Shirt1_Armor.asset` both held `skill: 5`, which loads as the reserved
`UnitStatKey.Toughness` slot. They were silently granting nothing, and any future read of that bonus
would have **thrown**. Both are re-pointed to `UnitStatKey.Constitution` (the stat that now drives
damage reduction), consistent with the batch tool's Chest rule. `AddEquipmentBonus` also now rejects
non-trainable keys with a warning, so a bonus can no longer be stored against a slot that has no level.

The other four armour bonuses needed no change — `skill: 7` → Agility, `7` → Agility, `8` → Endurance,
`9` → Scavenging — which is `UnitStatKey` pinning values 0–10 doing exactly its job.

## Where the two tiers are presented

| Surface | What it shows | Notes |
|---|---|---|
| HUD `TabId.Squad` → `SkillsCard` | One member, **all 18 stats in two tiers** | `SquadTabUnitStatsController`. Rows are **generated from `UnitStatCatalog`** at runtime and cloned from one authored `Stat_*` row, so the card keeps its art while gaining every stat. Sections: ATTRIBUTES, SKILLS, DERIVED (FROM CONSTITUTION). Toughness renders as a derived `%`, never a level. |
| Overlay **Overview** tab | **Every member at once** | `SquadOverviewTabController`. A matrix: members as rows, attributes then skills as two tinted column groups — the surface that answers "who do I assign where". |
| Overlay **Skills** tab | One member, all 18 | `SkillsTabController`, catalog-driven, grouped by category. |

**The HUD card is the reachable one.** `World.unity` and `Quick Play.unity` both depend on
`WorldHUDCanvas.prefab`; neither depends on `HUDManager` or `SquadManagementUI.prefab`. So the entire
`squad-management` overlay (Overview tab, Skills tab, Roster panel, Jobs tab) is built but **not
instantiated by any scene today** — `HUDManager`, its only creator, is in no scene or prefab. The overlay
tabs are wired and verified in isolation but need a scene reference or a provisioner before they are
visible in game.

### Why the card generates its rows

The card was authored with eleven fixed `Stat_<Name>` rows and **twenty-two** hand-written serialized
fields (eleven `TextMeshProUGUI` values, eleven `Button`s) mirroring the stat list. Eighteen stats cannot
be shown by eleven rows, and every future stat would have cost a prefab edit plus two more fields. Those
twenty-two fields are gone; one authored row is now a clone template.

Two constraints were measured rather than assumed, and both bit:

- **A GameObject may hold only one `LayoutGroup`.** The grid's `GridLayoutGroup` cannot be swapped for a
  `VerticalLayoutGroup` in place — Unity refuses the second and returns null. It is disabled instead, and
  the stack lives on a stretched child.
- **`Object.Destroy` is deferred to end of frame**, so the ten surplus authored rows are deactivated
  before being destroyed; otherwise they stay live and laid out beside the generated ones for a frame.

Content height is 412 px against the 422 px the authored six-row grid already occupied, so the taller
card fits the space the card was drawn for.

- The retired `toughness` / `toughnessXp` save keys are ignored on load. Toughness being derived, there
  is nothing to restore.

## Implementation pattern

- Inspector fields: `xxxXpBaseRequirement`, `xxxXpRequirementGrowthPerLevel` — **only on the original
  eleven stats**. Appended stats tune through `AttributeConfiguration` and fall back to
  `DefaultXpBaseRequirement` / `DefaultXpRequirementGrowthPerLevel`.
- Runtime: `[SerializeField] private float xxxExperience`.
- Add XP through a public `Record*` method in `UnitStats.Activities.cs` — never by touching a level.
- Generic access: `GetStatLevel(UnitStatKey)`, `SetStatProgress(UnitStatKey, int, float)`,
  `RecordStatExperience(UnitStatKey, float)`.
- `GetSkillLevel` resolves through a `ref`-returning `switch` (no allocation); `GetStatValue` adds
  equipment bonuses via dictionary lookup. Use the former in hot paths.
