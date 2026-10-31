# Offline logic tests: report

**Status: done.** Five no-Unity suites link the real game code: 650 tests pass, 0 fail unexpectedly, and 3 are known-bug tests that fail on purpose. All 269 mutations were killed, so every suite is proven to fail when its logic breaks. No game code changed.

Base: `46c8942db` on the live line, merged into this branch.

## Commands

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File tools/offline/logic-tests/Run-All.ps1
```

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File tools/offline/logic-tests/Run-Mutations.ps1
```

`Run-All.ps1` ends in one line, last result: `LOGIC-TESTS suites=5 pass=650 fail=0 knownBug=3 skip=0 verdict=PASS`.

`Run-Mutations.ps1` waits before each mutation until CPU reads under `-MaxCpu` (default 70) and while `artifacts/offline-tests/PAUSE` exists. `-Suite` and `-OnlyId` narrow a run. Harness builds run one at a time on one node; start them at idle priority while Unity slots are active. No Unity, and nothing is written under `Assets/`.

## Counts per suite

| Suite | Pass | Fail | KnownBug | Mutations killed | Covers |
|---|---|---|---|---|---|
| firearm | 176 | 0 | 0 | 116 of 116 | Magazines, reloads, ammo reserve, out-of-ammo, damage falloff, blast, shot planning, accuracy, recoil, cadence |
| melee-skill | 131 | 0 | 0 | 33 of 33 | Melee damage, strength, accuracy, block, takedown, XP; skill curve and XP cost; swing clock |
| inventory-craft | 121 | 0 | 0 | 34 of 34 | Crafting transactions, queue, recipes, service; loot transfer, capacity, equip slots, confiscation |
| stats-damage | 86 | 0 | 0 | 43 of 43 | `UnitStats`, stat catalog, `UnitHealth`, `DamageSystem` |
| wanted-faction-save | 136 | 0 | 3 | 43 of 43 | Faction standing and hostility, wanted save data and stars, save-data round trips |
| **Total** | **650** | **0** | **3** | **269 of 269** | |

**How the breakage check was done:** each mutation breaks one line in a scratch copy under the suite's `out/` folder, never under `Assets/`, and the script hashes the real file before and after. Per-mutation results are in `artifacts/offline-tests/mutations.json`.

The mutations for firearm, melee-skill and inventory-craft ran one fast-forward before the base commit. No file those mutations target changed in that move, and all three suites still pass at the base commit; inventory-craft only needed relinking to the split stat catalog. The firearm flinch mutation and all of wanted-faction-save and stats-damage ran one merge before the base commit, and the `UnitHealth` mutation ran at it.

Mutations removed as unusable, 3 in total:
- `encounter-zero-engage-still-computes`: no test can catch it, because `Math.Min` still returns 0.
- `toughness-slot-renumbered` and `constitution-slot-renumbered`: the compiler rejects them, so a renumbering collision can't ship.

## Bugs found

Each has a test tagged `[Category("KnownBug")]`, left failing and unfixed.

| file:line | Failing test | Expected vs actual | Reach |
|---|---|---|---|
| `Assets/01_Game/01_Core/Factions/FactionManager.cs:406` | `FactionManagerTests.SetStanding_ReproducesTheSeededBanditRow` | Bandits seed as Hostile at -60 (`:359`), but any standing write re-derives AtWar. | Normal play. Gameplay effect not checked. |
| `Assets/01_Game/01_Core/Factions/FactionManager.cs:315` | `FactionManagerTests.RestoreStandings_ClampsStandingToTheDocumentedScale` | `SetStanding` clamps to -100..100 (`:124`), but restore stores 500 as 500. | Corrupt or edited saves only. |
| `Assets/01_Game/01_Core/Wanted/WantedSaveData.cs:134` | `WantedSaveDataTests.ToSnapshot_NullArrays_AreSafe` | Null arrays should load safely, as `:93` tolerates for groups, but `UnpackKeys` throws. | Low. Field initialisers keep a missing JSON field empty, so only an explicit null reaches it. |

Line numbers are at the base commit. I read each one in the source.

**Already fixed elsewhere:** the stamina pool bug (`UnitStats.Skills.cs:275`, bug hunt #1) reproduced here. The Skills session fixed it on live in `55117cbe2` with its own tests in `Assets/Tests/EditMode/Skills/UnitStatsStaminaSaveTests.cs`, so I dropped my two tests.

**Also fixed elsewhere:** damage popups showing the amount before Toughness (`UnitHealth.cs:102`, bug hunt #28) reproduced here too. Weapons fixed it on live in `46c8942db`. The test is now a normal test, `HealthTests.UnitDamagedEventAmount_IsThePostToughnessAmount`, with a mutation proving it fails if the fix is undone.

### Open questions, not called bugs

The stated intent is unclear, so these have no failing test. Details are in each suite's `BUGS.md`.

- `Assets/01_Game/05_Combat/Core/Melee/MeleeAccuracyModel.cs:92`: `roll == hit` is a graze, but melee PLAN §3 says both `<` and `<=`.
- Melee and skill clamps let NaN through (`SkillProgressionCurve.Normalize`, `CombatSwingClock.TryBeginSwing`, `CombatSwingProfile`).
- `FactionManager.RestoreStandings` trusts the saved diplomacy state instead of deriving it from standing.
- `ResolveDiplomacyFromStanding`: writing a neutral-band value turns a Neutral row Suspicious.
- `WantedTuning.LawAtWarThreshold = -50` is unused, and the band makes -50 Hostile, which may be off by one.
- `Assets/01_Game/06_Inventory/Containers/ContainerLootTransfer.cs:26`: the doc says "instances", but the return value is units.
- `Assets/01_Game/06_Inventory/Containers/ContainerSessionCache.cs:61`: a re-own into a smaller store silently drops the remaining stacks. This could lose items if that path is reachable; it was not tested.
- `Assets/01_Game/06_Inventory/Containers/ContainerKindSupport.cs:29`: numeric strings parse, so `"99"` becomes an undefined kind.

## Left out, and why

- **Grip and animator maths** (`TrueSizeGripMath`, `GripAttachMath`, `SupportSlideMath`, `FirearmAnimatorBindings`): only visible in visuals.
- **`PlayerSaveProvider`:** it needs the whole save and inventory graph, so the real load path isn't linked here.
- **`ItemContainer`, `ItemTransactions`, `WantedSystem`:** already covered by `Assets/Tests/EditMode`.
- **Real JsonUtility:** not available offline. Save round trips use a reflection stand-in that follows its field rules and fails on fields it would drop, so a real save file is not proven here.
- **Tests on other branches:** "untested" was judged on the live line only, so unmerged worktrees may hold overlapping suites.

## Limits of these checks

- **Shims:** stats-damage and inventory-craft use small stand-ins for `UnityEngine` and for neighbouring classes such as `Unit` and `WeaponSystem`. Unity's real behaviour is not tested.
- **Cognitive complexity:** `tools/offline/lint` doesn't scan `tools/`, so I used a rough script instead. It found 2 methods at 15 or above, both fixed; the highest of 729 is now 10. It is an estimate, not the real metric.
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
