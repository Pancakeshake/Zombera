# Wildlife and livestock design

Status: phase 1 design, 2026-11-03. Proposals only; no code or assets yet. The open questions in §9 go to the user through GrandPlan.
Code refs (`path:line`) are against live `A:\Zombera` at `5570c0864`. Pack facts come from an offline read of the pack's `.prefab`, `.controller`, `.mat` and `.fbx.meta` files.

## 1. Summary

- The pack is `Assets/Animal pack deluxe`.
  It holds 36 animal prefabs, 25 animation controllers, 137 Generic FBX files and 54 materials.
  No prefab carries a gameplay component.
- Proposed: three tiers.
  Tier W (wild game and hostile wildlife) and Tier L (livestock) are full `Unit`s.
  Tier A (ambient critters) is cosmetic only.
- What blocks it today: every material is built-in Standard (magenta in URP), and every controller is a parameterless demo cycle.
  No prefab has a collider, Rigidbody, NavMeshAgent or script.
  There is no animal faction (`UnitFaction.cs:6-11`), hearing is zombie-only (`PerceptionService.Hearing.cs:126-130`), no fishing exists (owners §12), and no farming code is live (owners §6).
- Proposed: the phase plan in §7.
  Phase 1 is this doc, phase 2 is offline data and state logic, phase 3 is one Unity slot that builds assets and runs a play probe, phase 4 adds livestock, phase 5 adds ambient critters; fishing stays parked.
- The pack folder is never edited.
  Proposed: all new assets live under `Assets/01_Game/02_World/Wildlife/`.

## 2. The pack as imported

Counts: 36 prefabs, 25 controllers, 137 FBX files (all Generic, `animationType: 2`), 112 animation clips, 0 `.anim` files, 54 materials.

Blockers:

- All 54 materials use the built-in Standard shader (guid `0000000000000000f000000000000000`, fileID 46), so all render magenta under URP.
- All 25 controllers have 0 AnimatorParameters and only exit-time transitions with empty conditions: a demo cycle, not usable for gameplay.
- Every prefab root has only Transform + Animator (no collider, Rigidbody, NavMeshAgent or script), and root motion is off on all 36.
- `loopTime` is 0 on `Iron_age_pig_idle`, `Rat_walk`, `Snail_idle` and every `*_Eat` clip; `Crab_idle` is a single frame at 0.03 s; the snail controller has only `New State`, with `Snail_walk` and `Snail_die` imported but unwired.
- The size column is mesh AABB × root scale and ignores the large child FBX scales (bear 72x, wolf 32x): all sizes are rough and must be measured in a Unity slot; the great white shark reads 0.32 m, which is clearly wrong.
- `yellow_fattail_scorpion` is a reskin of `scorpion`, and `Cattle_male` is a reskin of `Cattle`; each pair shares its rig and controller. `golden_eagle` and `goliath_grouper` textures have no model.
- `Scripts/MoveCamera.cs` is demo-only and `Scenes/demo_scene.unity` is the only scene; neither is used by this design.
- 36 of the 54 materials are referenced by prefabs; the other 18 are import leftovers under `Models/Materials`, `Animations/Materials` and `Materials/default.mat`.

## 3. Clip inventory per animal

One row per animal, variants merged. Prefab names drop the `_prefab` suffix. Rough size is the largest mesh AABB axis × root scale, not a measured body length. Clip names are the controller state motions and FBX clip names. `(no loop)` marks a loopTime-0 idle or locomotion clip.

| Animal | Prefabs | Rough size (m) | Idle | Walk | Run | Attack | Death | Eat | Other | Gaps |
|---|---|---|---|---|---|---|---|---|---|---|
| brown_bear | Brown_bear | 2.51 | `Bear_idle` | `Bear_walk` | `Bear_run` | `Bear_attack` | `Bear_die` | `Bear_eat` | — | None; all six classes present. |
| butterfly | Butterfly | 0.06 | — | — | — | — | — | — | `Butterfly_fly` | Fly only; cosmetic hover, no idle or death. |
| cattle | Cattle, Cattle_male | 2.89 | `Cattle_idle` | `Cattle_walk` | `Cattle_run` | `Cattle_attack` | `Cattle_die` | `Cattle_eat` | — | None; both variants share every clip. |
| chicken | Chicken, Chicken_v2, Chicken_v3 | 0.65 | `Chicken_idle` | `Chicken_walk` | `Chicken_run` | — | `Chicken_die` | `Chicken_eat` | — | No attack; use `Chicken_eat` as a peck. |
| common_frog | Common_frog, Common_frog_v2, Common_frog_v3 | 0.20 | `Common_frog_idle` | `Common_frog_walk` | `Common_frog_run` | — | `Common_frog_die` | — | — | No attack or eat; hop cycle only. |
| crab | Crab | 0.13 | `Crab_idle` | `Crab_walk` | `Crab_run` | — | `Crab_die` | — | — | Idle is one frame at 0.03 s, so the crab is static in idle; no attack or eat. |
| crocodile | Crocodile | 4.95 | `Crocodile_idle` | `Crocodile_walk` | `Crocodile_run` | `Crocodile_attack` | `Crocodile_die` | — | — | No eat; attack is `Crocodile_attack`. |
| deer | Deer, Deer_male | 1.78 | `Deer_idle` | `Deer_walk` | `Deer_run` | — | `Deer_die` | `Deer_eat` | — | No attack; flee only. |
| fire_salamander | Fire_salamander | 0.48 | `Fire_salamander_idle` | `Fire_salamander_walk` | `Fire_salamander_run` | — | `Fire_salamander_die` | — | — | No attack or eat. |
| goat | goat | 1.61 | `Goat_idle`, `goat_idle 2` | `Goat_walk` | `Goat_run` | `Goat_attack` | `Goat_die` | `Goat_eat` | — | None. `goat_idle 2` is a second idle. |
| great_white_shark | Great_white_shark | 0.32 | — | — | `Great_shark_fastswim` | `Great_shark_attack` | — | — | `Great_shark_swim` | No idle, walk, death or eat; AABB is wrong for the species. |
| ibex | Ibex | 1.81 | `Ibex_idle` | `Ibex_walk` | `Ibex_run` | `Ibex_attack` | `Ibex_die` | `Ibex_eat` | — | None. |
| iron_age_pig | Iron_age_pig, Iron_age_pig_v2 | 0.76 | `Iron_age_pig_idle` (no loop) | `Iron_age_pig_walk` | — | — | `Iron_age_pig_die` | `Iron_age_pig_eat` | — | No run (walk at 1.6x) and no attack; flee only. |
| octopus | Octopus, Octopus_v2 | 0.33 | — | `Octopus_walk` | `Octopus_run` | — | `die` | — | — | No idle, attack or eat; the death clip is literally named `die`. |
| perch_fish | Perch_fish | 0.28 | — | — | `Perch_fish_fastswim` | — | — | — | `Perch_fish_swim` | Swim and fastswim only; no idle, walk, attack or death. |
| pike | Pike | 0.28 | — | — | `Pike_fastswim` | — | — | — | `Pike_swim` | Swim and fastswim only; no idle, walk, attack or death. |
| rat | Rat | 0.24 | `Rat_idle` | `Rat_walk` (no loop) | — | — | `Rat_die` | — | — | No run, attack or eat; `Rat_walk` holds its last frame. |
| salmon | Salmon, Salmon_old | 0.26 | — | — | `Salmon_fastswim` | — | — | — | `Salmon_swim` | Swim and fastswim only; no idle, walk, attack or death. |
| scorpion | scorpion | 0.50 | `Scorpion_idle` | `Scorpion_walk` | `Scorpion_run` | `Scorpion_attack` | `Scorpion_die` | — | — | No eat. |
| snail | Snail | 0.11 | `Snail_idle` (no loop) | `Snail_walk` (unwired) | — | — | `Snail_die` (unwired) | — | — | No run, attack or eat; walk and death are imported but the controller only has `New State`. |
| swan_goose | Swan_goose | 0.33 | `Swan_goose_idle` | `Swan_goose_walk` | `Swan_goose_run` | — | `Swan_goose_die` | `Swan_goose_eat` | — | No attack; use `Swan_goose_eat` as a peck. |
| viper | Viper | 1.51 | `Viper_idle` | `Viper_glide` | `Viper_fastglide` | `Viper_attack` | `Viper_die` | — | `Viper_hiss`, `Viper_sleep` | No eat; `Viper_hiss` can serve as a warning. |
| wild_boar | Wild_boar | 1.90 | `WildBoar_idle` | `WildBoar_walk` | `WildBoar_run` | `WildBoar_attack` | `WildBoar_die` | `WildBoar_eat` | — | None; all six classes present. |
| wild_rabbit | Wild_rabbit, Wild_rabbit_v2 | 0.70 | `WildRabbit_idle` | `WildRabbit_walk` | `WildRabbit_run` | — | `WildRabbit_die` | `WildRabbit_eat` | — | No attack; flee only. |
| wolf | Wolf | 1.70 | `Wolf_idle A`, `Wolf_idle B`, `Wolf_idle C` | `Wolf_walk` | `Wolf_run` | `Wolf_attack` | `Wolf_die` | `Wolf_eat` | `Wolf_howl` | None; three idles give variation. |
| yellow_fattail_scorpion | yellow_fattail_scorpion | 0.50 | `Scorpion_idle` | `Scorpion_walk` | `Scorpion_run` | `Scorpion_attack` | `Scorpion_die` | — | — | Reskin of scorpion: same rig, controller and clips; no eat. |

Table notes:

- `—` means that clip class is absent.
- All `*_Eat` clips have loopTime 0; treat them as one-shot grazes.
- The only clips reused across different animal names are the five scorpion clips on `yellow_fattail_scorpion`.
- `die` on the octopus is the only clip whose name does not start with the animal name.

## 4. Proposed roster

All rows are proposals. Sizes come from §3 and are not final.

| Animal | Tier | Role in game | Ships in v1? | Reason |
|---|---|---|---|---|
| Deer (+ male) | W — prey | Main wild meat and hide source; flees the player. | Yes | Complete clip set; easiest first hunting loop. |
| Wild rabbit | W — prey | Small game; food and hide. | Yes | Small, cheap prey; no attack clip, so flee only. |
| Wild boar | W — prey | Defensive; charges when cornered or hit. | Yes | Complete set; gives a risky hunt. |
| Ibex | W — prey | Mountain and rocky biomes only. | Yes | Complete set; habitat-limited. |
| Wolf | W — predator | Packs of 2-4; attacks survivors and livestock. | Yes | Complete set; supports packs of 2-4. |
| Brown bear | W — predator | Solitary; defensive near its site, attacks inside 8 m. | Yes | Complete set; a rare, local threat. |
| Viper | W — predator | Static ambush; bites when stepped near; damage only. | Yes | Small footprint, no poison system needed. |
| Crocodile | W — predator | Only if a swamp or hot biome exists; otherwise parked. | Conditional | Large, water-bound, and the biome is not confirmed. |
| Chicken (+ v2, v3) | L — livestock | Eggs and meat; starter pen animal. | Yes (v1-v3) | Three variants, fast cycle, no attack. |
| Cattle (+ male) | L — livestock | Milk, meat and hide. | Yes | Complete set; large pen animal. |
| Iron-age pig (+ v2) | L — livestock | Meat. | Yes (v1-v2) | No run or attack, so it stays in a pen. |
| Goat | L — livestock | Milk, meat and hide. | Yes | Complete set; works on poor ground. |
| Swan goose | L — livestock | Eggs, feathers and meat. | Yes | Complete set except attack. |
| Butterfly | A — ambient | Cosmetic flutter near flowers. | Yes | One fly clip is enough. |
| Common frog (+ v2, v3) | A — ambient | Cosmetic hop near water. | Yes | Hop cycle only; no interaction. |
| Rat | A — ambient | Cosmetic scamper near buildings. | Yes | Cheap; no run or attack. |
| Snail | A — ambient | Cosmetic crawl on wet ground. | Yes | Needs the unwired walk clip wired or a slide fake. |
| Fire salamander | A — ambient | Cosmetic ground critter. | Yes | Hop/walk cycle only. |
| Crab | A — ambient | Optional; near water only. | Optional | Static idle and no attack; low value. |
| Perch | Parked | Fish. | No | No fishing exists (owners §12). |
| Pike | Parked | Fish. | No | No fishing exists (owners §12). |
| Salmon (+ old) | Parked | Fish. | No | No fishing exists (owners §12). |
| Great white shark | Parked | Sea predator. | No | No sea gameplay; scale is wrong. |
| Octopus (+ v2) | Parked | Sea ambient. | No | No sea gameplay; no idle. |
| Scorpion (+ yellow fattail) | Parked | Desert threat. | No | Only with a desert biome. |

Proposed rules:

- Tier W prey never attacks first; a hit or a corner turns the boar defensive; a bear is defensive near its site.
- Tier W predators are the only animals allowed to open an attack on survivors.
- Tier L never initiates combat; cattle and goats may charge when cornered.
- Tier L is owned by a base, not by the wild spawner.
- Tier A never enters combat, save or the job board.
- A parked species has no prefab variant and no species asset until its gate is met.

## 5. Architecture

### 5.1 Three tiers

Proposed: Tier W and Tier L animals are full `Unit`s (`Assets/01_Game/03_Characters/Core/Unit.cs:16-21`).
Zombie acquisition (`UnitManager.FindNearbyEnemies`, `UnitManager.cs:394-411`, owners §7), combat (`UnitCombat`/`UnitHealth`, `UnitCombat.cs:16,122`; `UnitHealth.cs:17`, owners §3), death events and corpse drops (`UnitLootDropper.cs:22-30`, owners §5) then work with no parallel system.
The cost is that each animal carries `UnitController`, `UnitHealth`, `UnitCombat` and `UnitStats`; the caps below keep the count low.

Proposed: Tier A is cosmetic only.
It has no `Unit`, no collider, no `NavMeshAgent`, no health and no save.
It lives in a pooled ring around the camera, uses simple scripted hops or flutters with a ground raycast, and is culled by distance.

Proposed alternative, rejected for W and L: a horse-style non-`Unit` `IDamageable` (`RideableHorse.cs:20`).
Zombies and `CombatEncounterManager` only see `Unit`s, so this would need a parallel targeting path.
It is recorded as open question 3.

### 5.2 Species data

Proposed: one `WildlifeSpeciesDef` config asset or JSON row per species. Fields:

- identity: species id, display name, tier, prefab, variant list;
- temperament: Prey, Defensive, Predator, Livestock or Ambient;
- stats: health, walk speed, run speed, flee speed;
- combat: attack damage, range, cooldown and attack hit time as a normalized clip time (we cannot add animation events: they live in the pack's `.fbx.meta`);
- perception: awareness radius, flee radius, noise sensitivity;
- social: herd size range, pack role, aggression distance;
- habitat: biomes, max distance to water, min distance to roads and cities;
- yields: meat, hide, bone, feather, egg and milk amounts;
- animation: clip mapping into the shared controller.

Proposed: values live in this asset, not in code, per AGENTS.md "Tuning" (`AGENTS.md:332-334`).

Proposed starting values for the v1 roster (to tune in phase 3):

| Species | Health | Walk / Run (m/s) | Attack damage | Range (m) | Cooldown (s) |
|---|---|---|---|---|---|
| Deer | 60 | 1.5 / 6.5 | — | — | — |
| Wild rabbit | 20 | 1.2 / 5.0 | — | — | — |
| Wild boar | 110 | 1.4 / 5.5 | 18 | 1.6 | 1.4 |
| Ibex | 80 | 1.4 / 5.8 | 10 | 1.4 | 1.6 |
| Wolf | 70 | 1.8 / 7.0 | 12 | 1.6 | 1.0 |
| Brown bear | 220 | 1.6 / 6.0 | 30 | 2.2 | 1.8 |
| Viper | 25 | 0.4 / 1.2 | 8 | 1.0 | 2.0 |
| Chicken | 15 | 0.8 / 2.2 | — | — | — |
| Cattle | 140 | 1.2 / 3.8 | 14 | 1.8 | 2.0 |
| Iron-age pig | 90 | 1.0 / 1.6 | — | — | — |
| Goat | 55 | 1.2 / 4.0 | 8 | 1.2 | 1.8 |
| Swan goose | 20 | 0.9 / 2.5 | — | — | — |

### 5.3 Animation

Proposed: the pack controllers are unusable and are not edited.
One shared generic `Animal_Base.controller` carries the parameters `Speed` (float), `Attack` (trigger), `Hit` (trigger), `Dead` (bool) and `Eat` (bool).
It has seven states.

| State | Entry | Exit |
|---|---|---|
| Idle | `Speed` below 0.1 | `Speed` reaches 0.1, or `Eat` |
| Walk | `Speed` 0.1 to the run threshold | `Speed` below 0.1, or reaches the run threshold |
| Run | `Speed` at or above the run threshold | `Speed` below the run threshold |
| Attack | `Attack` trigger | Clip end |
| Hit | `Hit` trigger | Clip end |
| Death | `Dead` true | None |
| Eat | `Eat` true while stationary | `Eat` false |

Proposed: one `AnimatorOverrideController` per species maps that species' pack clips onto the base states.
Variants that share a rig share one override controller.

Proposed: for the loopTime-0 clips, an editor tool in a Unity slot extracts `.anim` copies into our folder with loop on.
The same tool can wire `Snail_walk` and `Snail_die` into a snail override.

Proposed: all new assets live under a new folder, `Assets/01_Game/02_World/Wildlife/`, split into `Animation/`, `Materials/`, `Prefabs/` and `Data/`.
The pack folder is never edited.

### 5.4 Materials and prefabs

Proposed: make URP/Lit copies of the 36 referenced materials in our folder, mapping `_MainTex` to `_BaseMap`, `_Color` to `_BaseColor`, and normal and metallic maps if present.
The other 18 pack materials are not copied because no prefab uses them.

Proposed: make one prefab variant per used pack prefab in our folder.
The variant overrides materials and controller and adds the `Unit` components, a `CapsuleCollider`, a `NavMeshAgent` and the animal brain.
It does not modify the pack prefab.

Proposed: an editor tool creates both sets during a Unity slot.
Every new `.meta` gets a `[guid]::NewGuid().ToString('N')` GUID checked absent from HEAD and from the pack.

### 5.5 Brain and tick

Proposed: a new `WildlifeBrain` state machine.

| State | Behaviour | Exit |
|---|---|---|
| Idle | Stand, scan awareness radius | Threat or noise, or wander timer |
| Graze | Play eat loop, keep awareness | Threat, or graze timer |
| Wander | Pick a point inside the habitat, walk | Arrive, threat, or timer |
| Alert | Face the threat, no move | Threat leaves, or flee range reached |
| Flee | Run away from the threat to the herd edge | Threat lost, or safe distance |
| Chase | Run at the target (predators only) | Target lost, or attack range |
| Attack | Stop and play the attack state | Target dead, or cooldown |
| Dead | Play death pose, disable brain | Never |

Proposed: the brain drives movement through `UnitController`'s NavMeshAgent mover (`UnitController.cs:12-15`), so animals inherit the same placement and readiness holds.

Proposed: a new `WildlifeTickManager` ticks brains at 4 Hz with a staggered offset, and at 1 Hz for the far LOD.
It is not `AITickManager`, which is typed to `List<ZombieController>` and calls `ForceTickAI` (`AITickManager.cs:20-22`).

Proposed: animators use `CullUpdateTransforms`.
Starting caps from the species data: 24 live Tier W animals, 30 livestock per base, 40 pooled Tier A critters.

### 5.6 Gating

Proposed: spawning and ticking run only in `GameState` `LoadingWorld`, `Playing` and `Paused`, per AGENTS.md §3 (`AGENTS.md:310-314`).
Nothing spawns or ticks in `MainMenu`.
The spawner also checks the gate before it subscribes, so a menu scene cannot build a herd list.

## 6. Links to existing systems

### 6.1 World spawning

- Owner: `WorldBuildStageRegistry.BuildDefaultDescriptors` owns stage order (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Core/WorldBuildStageRegistry.cs:178-351`).
- What we hook: Proposed: a new World Builder stage `PlaceWildlifeHabitats` after `PlaceWildernessNature` (`WorldBuildStageRegistry.cs:293-294`).
  It emits deterministic habitat sites (species, herd size, centre, radius) from biome, hydrology distance and distance to roads and cities.
  It writes data only, no GameObjects.
  It can read `context.Artifacts.Biomes` (`WorldBuildContext.cs:14`; `WorldBuildArtifacts.cs:13`) and `context.Artifacts.Hydrology.DistanceToWaterMeters` (`HydrologyPlan.cs:104`).
- What must change: the World Builder chat owns the stage id and the registry entry; owners §1 records 53 as the next unused byte (`WorldBuildStageId.cs:4,57-64`), and this doc does not claim it.
  Order and prereqs go only in `WorldBuildStageRegistry`, including the hard prereq in `GroupContentByWorldTile` (`WorldBuildStageRegistry.cs:335-348`).
- What we hook, runtime: Proposed: a `WildlifeSpawner` subscribes to `TileAppliedForGameplay` (`IWorldTileGameplayEvents.cs:12`) through `WorldTileStreamSourceUtility.SubscribeTileApplied` (`WorldTileStreamSourceUtility.cs:23-30`), materializes herds near the player on ContentReady tiles at most one animal per frame, and despawns unowned wild animals on `BeforeTileReset` (`WorldTileStreamSource.cs:16`).
  Precedent: `HorseStraySpawner` (`HorseStraySpawner.cs:167-182,239-244`).
- Data: one habitat site per cell, stored as plain structs in the world-build artifact; no prefab references in the artifact.
- Risk: double spawn on re-applied tiles, non-deterministic sites, and herd churn at the streaming edge.
  The spawner must never edit `World.unity`.

### 6.2 NavMesh

- Owner: `StreamingNavMeshTileService` bakes per-tile NavMesh (`StreamingNavMeshTileService.BakeSync.cs:255-279`); with `usePrimaryAgentTypeOnly` on by default it bakes only the primary agent type.
- What we hook: Proposed: v1 uses the existing primary humanoid agent type for every ground animal, with no extra per-tile bake.
  Small animals fit; bear and cattle may clip in tight gaps.
  Tier A uses no NavMesh.
- What must change: no code changes in v1.
  A large-animal agent type would cost one extra build, data set and cache entry per streamed tile, and belongs to the NavMesh/streaming owner.
- Data: one `agentTypeID` field in the species asset, defaulted to the primary type.
- Risk: clipping for large animals.
  Add the extra agent type only if a probe shows it.

### 6.3 Combat

- Owner: `CombatEncounterManager` (`CombatEncounterManager.cs:18`); attacker `UnitCombat` (`UnitCombat.cs:16,122`); target `IDamageable` (`UnitInterfaces.cs:17-23`), usually `UnitHealth` (`UnitHealth.cs:17`); hostility `FactionManager.IsHostile` (`FactionManager.cs:188-191`) and `CombatPermission.CanAttack` (`Assets/01_Game/05_Combat/Permission/CombatPermission.cs:14-33`).
- What we hook: Proposed: append `UnitRole.Animal` and `UnitFaction.Wildlife` (both append-only).
  Add faction ids `wildlife.prey`, `wildlife.predator` and `wildlife.livestock`.
  Hostility is decided in `FactionManager.IsHostile` by faction id: predators are hostile to survivors, bandits and zombies; prey and livestock are hostile to nobody.
  Hunting prey is an explicit attack order only, never squad auto-engage.
  Wolves attack through `UnitCombat` → `CombatEncounterManager`; deer flee.
- What must change: the Combat/Factions chat owns the enum members, faction ids and hostility rules, and must audit every `switch` on `UnitRole` before it lands.
  Note the trap: `UnitFactionUtility.DefaultFactionIdFromRole` falls through to `PlayerColony` for unknown roles and `CoarseFactionFromFactionId` coerces unknown ids to Survivor (`UnitFaction.cs:26-44`), so `Animal` needs explicit cases.
- Data: one `isPredator` bit per species, plus the faction id; both live in the species asset.
- Risk: a missed fallback makes animals allies, and an animal attack may not pass the encounter gate.

### 6.4 Loot, meat, crafting, cooking

- Owner: loot tables and item creation (`LootTable.cs:59-78`, `ItemFactory.cs:42`); death and corpse drop (`UnitHealth.cs:143`; `UnitLootDropper.cs:22-30`).
- What we hook: Proposed: on `UnitDeathEvent` a W or L animal leaves a carcass using `UnitLootDropper`'s container path, with a `Butcher` interaction.
  A knife is required; time scales with size; Cooking covers Butchery by design decision, because no Butchery key exists (`UnitStatTypes.cs:27-108`).
  Yields come from the species asset into existing `mat_meat` (`Assets/02_Shared/ScriptableObjects/Items/Crafting/Materials/mat_meat.asset:15`) and new items `mat_hide`, `mat_bone`, `mat_feather`, `food_egg` and `food_milk`.
  New recipe rows: tan hide into existing `mat_leather` (`Assets/02_Shared/ScriptableObjects/Items/Crafting/Materials/mat_leather.asset:15`); `food_cooked_meat` is referenced by `recipes.json` but has no item asset today (`recipes.json:221,234`), and the Farming chat offered to author it.
- What must change: Inventory/Crafting owns the items and recipes; we send rows, we do not write them.
  Farming-Cooking authors `food_cooked_meat`.
- Data: yield table per species, and one `butcher` interaction definition per body size.
- Risk: `ItemFactory.Create` throws on an unknown id (`ItemFactory.cs:42`).
  `LootBodyInteractionProvider` only offers a dead `Unit` with no inventory and `PopulationPersonId >= 0` (`LootBodyInteractionProvider.cs:72-80`), so a wild carcass needs its own provider or a valid id.

### 6.5 Farming and livestock

- Owner: farming is not on live (owners §6); only `farm_plot` (`BuildCatalog.Farming.cs:14-18`, walkable per `StructureFootprint.cs:74`) and the job-column mapping exist (`JobColumns.cs:85-108`).
  Squad Jobs owns one `JobBoard` (`WorkManager.cs:15-16`; `JobBoard.cs:7`).
- What we hook: Proposed: livestock live in base pens added through Base Building (`animal_pen`, `chicken_coop` rows).
  They are fed crops or feed and water, produce eggs (chicken, goose) and milk (cattle, goat) on game time, and can be butchered by the existing Cook column `butcher` job.
  Sources are rural farmsteads (the habitat stage emits `livestock` sites next to farm houses) and Money/Trade.
  A captured animal joins the base by being led (follow order) into a pen.
- What must change: Farming-Cooking owns feed, products and butchery; Base Building owns pen rows; Squad Jobs owns a livestock tending job; Money/Trade owns prices.
- Data: one pen record per owned animal, one product timer, and one feed item id.
- Risk: no farming runtime exists, so this depends on phase 4 and on three other chats landing their rows.

### 6.6 Zombies

- Owner: zombie acquisition (`ZombieController.cs:324-332`), nearest hostile scan (`UnitManager.cs:394-411`), coarse hostility (`UnitFaction.cs:39-54`).
- What we hook: Proposed: zombies attack animals.
  Once a wildlife `Unit` exists with a non-zombie faction, `FindNearbyEnemies` targets it, because `UnitFaction.AreHostile` makes Zombie hostile to every non-zombie coarse faction; no zombie code changes.
  Every animal flees zombies inside its awareness radius; wolves and bears fight back.
  Livestock in a base become a zombie lure.
  No zombified animals.
- What must change: Combat/Factions must make `UnitFaction.Wildlife` a real coarse faction and keep it hostile to Zombie.
- Data: a `fleesZombies` flag per species; wolves and bears set it false.
- Risk: livestock lure can pull a horde onto a base; flee logic must not fight the NavMesh hold.

### 6.7 Noise and perception

- Owner: hearing is zombie-only today (`PerceptionService.Hearing.cs:126-130`, `NoiseManager.cs:42-55`).
  `NoiseType` is append-only with explicit values (`GameEvents.cs:214-227`); radius defaults come from `NoiseModel.DefaultRadius` (`NoiseModel.cs:50-64`).
- What we hook: Proposed: animals do not join `PerceptionService`.
  `WildlifeBrain` reads `NoiseEvent` from `CoreEventBus` directly, so gunshots scare wildlife inside `NoiseModel.DefaultRadius`.
  On its tick it checks nearby survivors and zombies, and shrinks the awareness radius by the player's posture and `StealthSkillModel.VisibilityMultiplier` (`StealthSkillModel.cs:15`) so crouching hunters get closer.
- What must change: the Stealth chat adds `NoiseType.Animal` (the enum is append-only and Stealth allocates values) for panicked herds, livestock and predator growls, so zombies hear them.
- Data: one `hearingSensitivity` multiplier in the species asset.
- Risk: `NoiseType` is mapped to `NoiseKind` inside `PerceptionService`; an unmapped member falls back to a generic radius.

### 6.8 Save/load

- Owner: `ISaveProvider` (`ISaveProvider.cs:8-24`); `SaveManager` collects provider components on its object and children and runs them by descending priority (`SaveManager.cs:173-227,427-429,478-481`).
- What we hook: Proposed: three parts.
  (a) Wild herds are regenerated from the world seed and habitat sites; a `WildlifeSaveProvider` child of `SaveManager` saves only deltas per site (remaining count, regrowth timer), like Population's delta codec (`PopulationService.cs:276-292`; `PopulationDeltaCodec.cs:24-39`).
  Individual live wild animals and carcasses are not saved.
  (b) Owned livestock are saved individually (species, variant, name, pen, position, health, hunger, product timer), like `HorseSaveProvider` (`HorseSaveProvider.cs:15-18`).
  (c) Tier A is never saved.
- What must change: we add the provider component as a child of `SaveManager` in a Unity slot (scene-visible wiring, AGENTS.md §3), not auto-added at runtime.
  Priority sits between Population (500) and horses (60); pick the exact value when it lands.
- Data: one delta record per habitat site, and one owned-animal record per pen.
- Risk: load order and deltas can duplicate or lose a herd; owned livestock need a stable pen id.

### 6.9 Skills

- Owner: `UnitStatKey` has no Hunting, Fishing, Leatherworking or Butchery (`UnitStatTypes.cs:27-108`); production rows are only Pistols, Rifles, Shotguns, Blades, Blunt and Riding (`UnitStatCatalog.Definitions.cs:8-39`).
  Hunting (48), Fishing (49) and Leatherworking (45) exist only as NPC population stats (`PersonStatKeys.cs:162,165,166`).
- What we hook: Proposed: Hunting XP on killing Tier W raises butcher yield and lowers awareness radius; Leatherworking XP on tanning.
- What must change: the Skills chat owns the ids and adds the `UnitStatKey` plus definition rows; request them through GrandPlan.
- Data: XP amounts per species tier and per yield action.
- Risk: no Butchery key exists, so Cooking covers Butchery by decision, not by data.

### 6.10 Riding

- Owner: horses are `RideableHorse`, an `IDamageable` that holds a `Unit` rider but is not itself a `Unit` (`RideableHorse.cs:20,90`).
- What we hook: Proposed: out of v1.
  The pack has no horse. Later, wolves may attack horses, but that needs an explicit target path because horses are not in `UnitManager`.
- What must change: the Riding chat would own that target path.
- Data: none in v1.
- Risk: without it, wolves ignore horses entirely.

### 6.11 Population sim

- Owner: `PopulationService` keeps unloaded records as data and applies deltas (`PopulationService.cs:276-292`).
- What we hook: Proposed: out of v1.
  Later, NPC hunters could deplete habitat sites off-screen.
- What must change: Population chat owns the simulation and its save payload.
- Data: a habitat-site id would have to be shared with the population record.
- Risk: two deer-count owners would fight; keep wildlife sites out of Population until then.

## 7. Phase plan

Proposed order, with an exit check per phase:

- Phase 1, now: this doc.
  No code, no assets.
- Phase 2, offline: species table, `WildlifeBrain` pure state logic, faction rule and habitat placement, with lab tests in the offline World lab (`tools/offline-world`).
  No live writes.
  Exit: the tests cover flee, chase, attack, death, herd regrowth and the faction fallbacks.
- Phase 3, one Unity slot: the editor tool builds URP materials, override controllers, loop-fixed clip copies and prefab variants into our folder.
  Measure real sizes.
  Run a play probe where a deer flees the player, a wolf attacks, a zombie kills a chicken, and a carcass is butchered.
  Exit: all four probe cases pass and no asset outside our folder changed.
- Phase 4: livestock with Farming and Base Building.
  Pens, feed, products and the butcher job.
  Exit: a bought or led animal enters a pen, produces, and is butchered.
- Phase 5: ambient critters.
  Exit: the pooled ring appears and culls without a frame spike.
- Fishing stays parked.

## 8. Requests to other chats

| Chat | Request |
|---|---|
| World Builder | Add the `PlaceWildlifeHabitats` stage id and registry entry after `PlaceWildernessNature`; add it as a `GroupContentByWorldTile` prereq. |
| Stealth | Add `NoiseType.Animal` with the next value, for panicked herds, livestock and predator growls. |
| Combat/Factions | Append `UnitRole.Animal` and `UnitFaction.Wildlife`; add faction ids `wildlife.prey`, `wildlife.predator`, `wildlife.livestock`; add explicit cases in `DefaultFactionIdFromRole` and `CoarseFactionFromFactionId`. |
| Inventory/Crafting | Add `mat_hide`, `mat_bone`, `mat_feather`, `food_egg`, `food_milk`, and the tan-hide-to-`mat_leather` recipe. |
| Farming-Cooking | Author `food_cooked_meat`; add feed and the egg and milk products; confirm Cooking covers Butchery. |
| Base Building | Add `animal_pen` and `chicken_coop` placeable rows. |
| Squad Jobs | Add a livestock tending job (feed, water, collect eggs and milk) to the Farm column; `butcher` already maps to Cook (`JobColumns.cs:85-108`). |
| Skills | Add Hunting (48) and Leatherworking (45) as `UnitStatKey` rows. |
| Money/Trade | Add livestock and product prices. |
| Riding | Nothing in v1; later, accept wolf attacks on horses. |

## 9. Open questions

1. Which animals ship in v1? — Recommended: the roster in §4; park fish, shark, octopus and crab; crocodile and scorpions only if a swamp or desert biome exists.
2. The pack's 54 materials are built-in Standard and render magenta in URP. — Recommended: make URP copies and prefab variants in our own folder and leave the pack untouched (the alternative is running Unity's converter on the pack in place, which edits your import).
3. Wild animals and livestock as full `Unit`s, or light horse-style agents? — Recommended: full `Unit`s, so zombies, combat and loot work unchanged; ambient critters stay cosmetic.
4. Do zombies attack animals, and do animals flee zombies? — Recommended: yes to both; wolves and bears fight back; base livestock become a zombie lure.
5. Should the squad auto-engage animals? — Recommended: only predators that attack or come within a few metres; prey is hunted only on an explicit attack order.
6. Fishing does not exist. — Recommended: park the fish prefabs; fishing is its own feature later.
7. Where does livestock come from? — Recommended: found at rural farmsteads and led home, and bought through trade; kept in pens built in Base Building.
8. What does livestock give? — Recommended: eggs from chickens and geese, milk from cattle and goats, and meat, hide, bone or feathers when butchered; hungry animals produce less but do not die in v1.
9. Butchering: on the spot, or carry the carcass home? — Recommended: on the spot with a knife; the time scales with size and Cooking (which covers Butchery) improves the yield.
10. Do hunted animals come back? — Recommended: herds regrow slowly per habitat (about one animal per two game days up to the site's cap), and the depletion is saved.
11. Should animal noise attract zombies? — Recommended: yes, through a new `Animal` noise type from Stealth, for panicked herds, livestock and predator growls.
12. NavMesh for big animals? — Recommended: reuse the humanoid agent type in v1 at no extra bake cost; add a large-animal type only if bears or cattle clip in a play probe.
