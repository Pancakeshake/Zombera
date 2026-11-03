# Offline logic tests: report

**Status: done.** Five no-Unity suites link the real game code: 635 tests pass and none fail. All 276 mutations were killed, so every suite is proven to fail when its logic breaks. The suites found 5 real bugs, and their owners have fixed all 5. No game code was changed from here.

Base: `b510e5860` on the live line. The suites were last updated for live `bb2da9395` (see **Update for bb2da9395** below).

## Commands

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File tools/offline/logic-tests/Run-All.ps1
```

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File tools/offline/logic-tests/Run-Mutations.ps1
```

`Run-All.ps1` ends in one line, last result: `LOGIC-TESTS suites=10 pass=700 fail=0 knownBug=0 skip=0 verdict=PASS`. The other five suites (door-exit, door-link-border, navmesh-bake-lifetime, seam-slope, wasd-seam) were added on live by other sessions; the five in the table below come to 635.

`Run-Mutations.ps1` waits before each mutation until CPU reads under `-MaxCpu` (default 70) and while `artifacts/offline-tests/PAUSE` exists. `-Suite` and `-OnlyId` narrow a run. Harness builds run one at a time on one node; start them at idle priority while Unity slots are active. No Unity, and nothing is written under `Assets/`.

**A build error is not a game bug.** The suites link real files, so a new dependency in game code can stop a suite building until it is relinked. This happened twice while the suites were being written. `Run-All.ps1` reports it as `build-error=` on the suite's line and `verdict=FAIL`.

## Counts per suite

| Suite | Pass | Fail | KnownBug | Mutations killed | Covers |
|---|---|---|---|---|---|
| firearm | 176 | 0 | 0 | 116 of 116 | Magazines, reloads, ammo reserve, out-of-ammo, damage falloff, blast, shot planning, accuracy, recoil, cadence |
| melee-skill | 131 | 0 | 0 | 35 of 35 | Melee damage, strength, accuracy, block, takedown, XP; skill curve and XP cost; swing clock |
| inventory-craft | 92 | 0 | 0 | 29 of 29 | Crafting transactions, queue entries, recipes; loot transfer, capacity, equip slots, confiscation |
| stats-damage | 86 | 0 | 0 | 43 of 43 | `UnitStats`, stat catalog, `UnitHealth`, `DamageSystem` |
| wanted-faction-save | 150 | 0 | 0 | 53 of 53 | Faction standing and hostility, the police-to-government alias, wanted save data and stars, save-data round trips |
| **Total** | **635** | **0** | **0** | **276 of 276** | |

**How the breakage check was done:** each mutation breaks one line in a scratch copy under the suite's `out/` folder, never under `Assets/`, and the script hashes the real file before and after. Per-mutation results are in `artifacts/offline-tests/mutations.json`.

**When each ran:** inventory-craft, stats-damage and wanted-faction-save mutations ran at `9d91575eb`. Firearm and melee-skill ran earlier, on the live line from around `f92de5daa`, apart from one firearm rerun. None were repeated at the base commit, but the full test run was, and it passed.

**Mutations removed, 8 in total:**
- `encounter-zero-engage-still-computes`: no test can catch it, because `Math.Min` still returns 0.
- `toughness-slot-renumbered` and `constitution-slot-renumbered`: the compiler rejects them, so a renumbering collision can't ship.
- 5 for the retired `CraftingService` queue, which no longer exists.

## Update for bb2da9395

Two live changes broke three suites; neither is a bug. DeepSeek made the test changes in the lab (`A:\ZomberaTemp\offline-tests-lab`, brief 06), and the 8 new or changed mutations were all killed there.
- **Skill XP curve** (`2fe60f79b`, skill plan §8b): `XpToNext(L)` is now `round(339 × 1.072^(L−1))`. The melee-skill and stats-damage XP expectations were replaced with values computed independently from that formula, and two mutations were added for the scale and the growth. stats-damage also links the new `UnitStats.Leveled.cs` with a `SkillLeveledEvent` stand-in.
- **Government replaces City Police** (`bb2da9395`): `law.police` is now an alias that FactionManager maps to `government`, and a saved police row folds into the government row on load. wanted-faction-save links `FactionManager.Aliases.cs` and three new Jobs files, and adds 11 tests in `FactionAliasTests` covering the definition, the alias, five fold cases, the clamp and the null-restore notification. Five mutations were added for the fold, `Canonical` and `GetFaction`.
- **Mutation runs:** only these 8 were rerun, at `bb2da9395`. The others keep their earlier results.

## Bugs found

All five reproduced here as failing tests, and each was fixed by its owner on live. No test is tagged `KnownBug` now. Their tests stay as normal tests unless noted.

| Bug | Was at | Fixed in | By | Test |
|---|---|---|---|---|
| Loading a save rewrote the stamina pool from current stamina | `UnitStats.Skills.cs:275` | `55117cbe2` | Skills | Dropped; its own tests are in `Assets/Tests/EditMode/Skills/UnitStatsStaminaSaveTests.cs` |
| Damage popups showed the amount before Toughness | `UnitHealth.cs:102` | `46c8942db` | Weapons | `HealthTests.UnitDamagedEventAmount_IsThePostToughnessAmount` |
| Bandits seeded Hostile at -60, but any standing write turned them AtWar | `FactionManager.cs:406` | `8ac8adbf2` | Wanted | `FactionManagerTests.SetStanding_ReproducesTheSeededBanditRow` |
| Restoring a save skipped the -100..100 clamp | `FactionManager.cs:315` | `8ac8adbf2` | Wanted | `FactionManagerTests.RestoreStandings_ClampsStandingToTheDocumentedScale` |
| Null arrays threw on load | `WantedSaveData.cs:134` | `8ac8adbf2` | Wanted | `WantedSaveDataTests.ToSnapshot_NullArrays_AreSafe` |

Line numbers are from when each bug was found. New mutations prove the popup, band edge, clamp and null-array fixes: undoing any of them makes a test fail.

### Open questions, not called bugs

The stated intent is unclear, so these have no failing test. Details are in each suite's `BUGS.md`.

- `Assets/01_Game/05_Combat/Core/Melee/MeleeAccuracyModel.cs:92`: `roll == hit` is a graze, but melee PLAN §3 says both `<` and `<=`.
- Melee and skill clamps let NaN through (`SkillProgressionCurve.Normalize`, `CombatSwingClock.TryBeginSwing`, `CombatSwingProfile`).
- `FactionManager.RestoreStandings` trusts the saved diplomacy state instead of deriving it from standing.
- `ResolveDiplomacyFromStanding`: writing a neutral-band value turns a Neutral row Suspicious, for example `law.police` at 0.
- `WantedSaveData.ToSnapshot`: a hand-edited save with non-zero counts and null or short arrays still copies its counts as they are, according to the Wanted session. Not tested here.
- `Assets/01_Game/06_Inventory/Containers/ContainerLootTransfer.cs:26`: the doc says "instances", but the return value is units.
- `Assets/01_Game/06_Inventory/Containers/ContainerSessionCache.cs:61`: a re-own into a smaller store silently drops the remaining stacks. This could lose items if that path is reachable; it was not tested.
- `Assets/01_Game/06_Inventory/Containers/ContainerKindSupport.cs:29`: numeric strings parse, so `"99"` becomes an undefined kind.

## Left out, and why

- **`CraftingService` and its 29 tests:** removed when the queue retired (`CraftingService.cs:50`). Execution moved to the board handlers, which have their own tests in `Assets/Tests/EditMode/Crafting`.
- **Grip and animator maths** (`TrueSizeGripMath`, `GripAttachMath`, `SupportSlideMath`, `FirearmAnimatorBindings`): only visible in visuals.
- **`PlayerSaveProvider`:** it needs the whole save and inventory graph, so the real load path isn't linked here.
- **`ItemContainer`, `ItemTransactions`, `WantedSystem`:** already covered by `Assets/Tests/EditMode`.
- **Real JsonUtility:** not available offline. Save round trips use a reflection stand-in that follows its field rules and fails on fields it would drop, so a real save file is not proven here.
- **Tests on other branches:** "untested" was judged on the live line only, so unmerged worktrees may hold overlapping suites.

## Limits of these checks

- **Shims:** stats-damage and inventory-craft use small stand-ins for `UnityEngine` and for neighbouring classes such as `Unit` and `WeaponSystem`. Unity's real behaviour is not tested.
- **Crafting save types:** wanted-faction-save uses stand-ins with the same fields as `CraftingWorldState` and `CraftBillBookState`, because the real types need the whole jobs core. `CraftingSaveData` itself is real, but those field copies can drift from the real types.
- **Cognitive complexity:** `tools/offline/lint` doesn't scan `tools/`, so I used a rough script instead. It found 2 methods at 15 or above, both fixed; the highest was then 10. It is an estimate, not the real metric, and wasn't repeated after the last relink.
- **Line limit:** the largest `.cs` is 472 lines.
- **Mutations prove the tested lines, not coverage:** they don't show that every branch of a file is tested.

## Harness bugs found and fixed

Both failed loudly, so no result was falsely reported as passing.
- PowerShell 5.1 collapsed a multi-item `mutations.json` into one `invalid` entry. A one-item probe had hidden this.
- A new `-Id` parameter clashed with the loop's `$id`, because PowerShell variable names ignore case, and aborted the results merge. It is now `-OnlyId`.

## Decisions taken

- Moved this worktree off its unrelated old root onto the live line before writing any tests.
- Put the suites in `tools/offline/logic-tests/`, following the `save-tests` pattern, rather than adding them to the UMA gate `tools/offline/Run-All.ps1`.
- Force-added this report and `mutations.json`, because `artifacts/` is gitignored.
- Deleted the `CraftingService` tests instead of shimming `Zombera.Work`, after checking the source: the code they covered is gone.
