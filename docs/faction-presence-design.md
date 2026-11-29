# Faction presence design: bandits, Ironhaven and Government

Status: phase 1 design, 2026-11-03. Proposals only; no code or assets yet.
Code refs are against live `A:\Zombera` at `0c6c82be3`.
Bands, tiers and recruit rules come from `artifacts/skill-plan/PLAN.md` §9 and §11b-§11c. That tier table is skill-plan's; this doc does not invent bands.
User decisions are in §10. Seam replies are in §11.

## 1. Summary

- **The gap.** No spawner creates a bandit, an Ironhaven person or a soldier.
  - Bandits and Ironhaven exist only as built-in definitions (`FactionManager.cs:358-374`) and HUD placeholder rows (`HudDevPlaceholderData.cs:26,35`).
  - `UnitRole.Bandit` exists (`UnitController.cs:441`) and maps to `bandit.raiders` (`UnitFaction.cs:30`), but nothing spawns a unit with it.
  - There is no Government faction at all.
  - So the user's ranked sub-groups can never appear.
- **Proposed fix:**
  - A new World Builder stage, `PlaceFactionSites` (id 58, reserved by World Lab, §3), places every faction site:
    - a bandit stronghold and gang camps of three variants;
    - Ironhaven and its trading posts;
    - the Army HQ, Army bases and a Special Ops site.
  - Each site has a fixed roster of slots. Each slot sets the person's **tier** (skill-plan's sub-group id) and **rank** (§4).
  - The people live in Population Sim's person store. Population runs the spawn host, and Faction Presence builds the bodies (§6).
  - Stats come from `UnitStats.ApplyRankTier` (skills-store), keyed on the slot's world-start tier and rank. That is why a promoted person keeps their stats (§5).
- **One top leader per faction**, at its headquarters:
  - the bandit **Warlord** in the stronghold;
  - the Ironhaven **leader** in the hall;
  - the **General** at Army HQ. Special Ops has its own **commander**, a sub-group head under the General.
  - Every other site is run by a site leader at Lieutenant rank.
- **A difficulty gradient from the player's start.** Amateur gangs (members at 1-20) sit nearest the start. Thug gangs come next, then raider crews. The warband stronghold and Special Ops are farthest away (§3).
- **Large-map totals:** 17 sites and 227 people alive at world start, plus 194 reserve records for the slow trickle back (§4).

## 2. What the code has today

| Fact | Where |
|---|---|
| Six faction ids: `player.colony`, `zombie.horde`, `bandit.raiders`, `survivor.neutral`, `settlement.ironhaven`, `law.police`. No `government` | `Assets/01_Game/01_Core/Factions/FactionIds.cs` |
| Bandit Raiders: category Raider, Hostile, standing -60. Ironhaven: category Trader, Friendly, +40, `isPlayableContact` | `FactionManager.cs:358-374`, `FactionDefinition.cs:53` |
| `FactionCategory` is Survivor, Infected, Raider, Settlement or Trader. There is no Military | `FactionCategory.cs` |
| `NpcProfile.Faction` is a free string set only to `"survivors"` or `"civilians"`. Those are not `FactionIds` values | `NpcProfile.cs:40`, `NpcProfileGenerator.FactionFor` |
| `NpcProfileRegistry.Build` returns a registered source's profile before generation | `NpcProfileRegistry.cs:90-104` |
| Wilderness POIs are planned from `WorldPoiProfile` entries (density, slope, road distance, spacing, max per map) and published to `IWorldPoiSink` and world state | `PlaceWildernessPoisStage.cs`, `WorldPoiProfile.cs:10-24` |
| Map tiers: Small 4×4 km, 3 city sites. Medium 8×8 km, 10 sites. Large 10×10 km core, 1 metropolis + 2 cities + 10 towns/villages = 13 sites | `WorldMapSizeSettings.asset` |
| Population person ids: `(ordinal << 20) \| local`, with the ordinal in 10 bits. Materialise exit radius 120 m. T2 caps: civilians 40, zombies 64. A store cannot add records after generation | population notes m5, `MaterializationZones.cs:14`, Population Sim replies |
| Population's m13 `RaidBook` is the zombie siege on the player base. It requires Turned records | `population-m13-raids.patch`, Population Sim reply |

## 3. Placement: the `PlaceFactionSites` stage

World changes go through the pipeline, never through the scene. The stage follows the POI stage's shape: plan from a seed, write a stage output, and publish to a sink and to world state.

### Registration in `WorldBuildStageRegistry` (agreed with World Lab)

| Field | Value |
|---|---|
| Id | `PlaceFactionSites = 58`, from World Lab's ledger (`artifacts/offline-world/runall-1/RESUME.md`, "Stage id reservations"). 54-57 are wildlife, world map, VFX and terrain grass; 48 is retired; 59 is the next free id |
| Group / label | `"Wilderness"`, `"Place Faction Sites"` |
| Wilderness order | `PlaceWildernessPois` → **`PlaceFactionSites`** → `PlaceWildernessNature` → `PlaceWildlifeHabitats` (54) |
| Hard prerequisites | `PlaceWildernessPois`, `SelectCitySitesAndLandmarks`, `ClassifyBiomesAndBuildability`, `SyncInfrastructureSurfaces` |
| Outputs | `"factionSites"` |
| Pulled in by | `PlaceWildernessNature` lists it as a **hard** prerequisite, so trees avoid the footprints. `GroupContentByWorldTile` also lists it, so site content is grouped per tile |
| Invalidated by | `ApplyCityPads`: add it beside `PlaceWildernessPois` and `PlaceWildernessNature`, so moving a pad regenerates the sites |
| Seed | `WorldSubsystemSeeds.Derive(seed, profileVersion, WorldSubsystemSeeds.FactionSites)`, a new name `"faction-sites"`. It must not shift the existing derived seeds |
| Test | `WorldBuildStageSectionContiguityTests.Wilderness_FollowsRoads_BeforeCity`: the Wilderness count goes from 3 (after wildlife) to 4, and the test asserts the order above |
| Landing | Written against HEAD + World Lab's combined-B (`artifacts/offline-world/runall-1/combined/expected`), after 54-57. Every new `.cs` gets a sibling `.meta` with a fresh 32-hex GUID. The patch goes to World Lab, which wires it, compiles it offline, runs META-GATE and books the slot |

**Why id 58 still runs:** `RunRange` filters by byte value, so an id above `ValidateAndPublish` (41) is skipped by a plain range loop. It runs because `PlaceWildernessNature` (32) lists it as a hard prerequisite, the same route ids 49, 51, 52 and 53 take (`WorldBuildStageRegistry.cs:336`).

### The difficulty gradient

- The stage measures each valid candidate spot's distance from the **initial play-area centre**, then ranks every candidate on the map by that distance, as a percentile.
- Each site kind may only use its percentile window, with an absolute minimum distance as well.
- Percentiles, rather than fixed metres, keep the gradient the same on all three map sizes.
- **The anchor is known at build time** (World Lab). It is the centre of the map's centre tile: `origin + (TilesPerSide / 2 + 0.5) × TileSizeMeters` on both axes, from `WorldManager.BuildInitialPlayScope` (`WorldManager.Initialization.cs:182-213`). It uses no PlayerSpawner input, seed or save, and it follows the map size.
  - Distance is measured on XZ, in metres, from that point. The ranking stays stable when `InitialPlayAreaRadiusTiles` changes.
  - The formula is not copied into the stage. Instead, one small static helper (`WorldPlayArea.CenterXZ(session)`) goes in the World Builder core, and `BuildInitialPlayScope` and `PlaceFactionSites` both call it. It ships in this design's stage patch, and World Lab wires it.
  - The player's actual start house is chosen at runtime within that area, so the anchor is not the spawn point. For a difficulty ring that doesn't matter.

| Site kind | Tier | Percentile window | Minimum from start |
|---|---|---|---|
| Amateur gang | `bandit.amateur` | 0-35% | 800 m |
| Thug gang | `bandit.thug` | 25-65% | 1,500 m |
| Raider crew | `bandit.raider` | 55-90% | 2,500 m |
| Bandit stronghold | `bandit.warband` | 75-100% | 3,500 m (Small: farthest valid spot) |
| Special Ops site | `government.specops` | 75-100% | 3,500 m (absent on Small) |
| Army HQ, Army base | `government.army` | not ranked; tied to cities | 2,500 m (HQ), 2,000 m (base) |
| Ironhaven, trading post | `ironhaven.*` | not ranked; tied to highways | none |

### Placement rules: bandit sites

Distances are metres from the site centre. "City edge" is the city site's footprint edge. Every site keeps the POI's exclusion radius + 30 m from wilderness POIs and at least 30 m from water.

| Rule | Stronghold (warband) | Amateur gang | Thug gang | Raider crew |
|---|---|---|---|---|
| Footprint | 90 × 90 | 25 × 25 | 35 × 35 | 40 × 40 |
| Biomes | Forest, Hills, Scrubland | Plains, Scrubland, Forest | Plains, Scrubland | Forest, Scrubland, Plains |
| Max slope | 10° | 12° | 10° | 12° |
| Distance to nearest road | 250-700 (hidden but near) | 60-300 | 40-250 | 120-500 (watching a road) |
| Distance to a city edge | ≥ 1,500 | ≥ 400 | 150-700 (street gangs on the outskirts) | ≥ 800 |
| Spacing | ≥ 1,500 to any bandit site | ≥ 1,000 to any bandit site | ≥ 1,000 to any bandit site | ≥ 1,500 to any bandit site |

### Placement rules: Ironhaven and Government sites

| Rule | Ironhaven (town) | Trading post | Army HQ | Army base | Special Ops site |
|---|---|---|---|---|---|
| Footprint | 160 × 160, walled | 40 × 30 | 200 × 160, fenced | 120 × 100, fenced | 60 × 60 |
| Biomes | Plains, Scrubland | Plains, Scrubland, Forest | Plains, Scrubland | Plains, Scrubland, Hills | Hills, Mountains, Forest |
| Max slope | 6° | 8° | 5° | 6° | 12° |
| Distance to nearest road | 40-150; the gate faces the road | 20-80, at a highway | 50-250, on a highway | 50-250 | 400-1,500 |
| Distance to a city | ≥ 1,200 from any edge; ≥ 2,500 from the metropolis | ≥ 1,000 | 1,500-3,000 from the **metropolis** edge (the cordon) | 1,000-2,500 from another city's edge | ≥ 3,000 from the metropolis edge (Director default 2026-11-29; footprint clearance from every city) |
| Water | 60-600 to fresh water | ≥ 30 | ≥ 30 | ≥ 30 | ≥ 30 |
| Spacing | ≥ 2,000 to any bandit site | ≥ 2,500 between posts; ≥ 2,000 to any bandit site | ≥ 3,000 to any bandit site and to Ironhaven | ≥ 3,000 between Government sites | ≥ 3,000 to every other faction site |

### How the sites are placed

1. **Placement order:** hardest fit first.
   1. Ironhaven.
   2. Army HQ.
   3. The bandit stronghold.
   4. Special Ops.
   5. Army bases, then trading posts. Each post sits near the midpoint of a highway between two city sites, and posts prefer different highways.
   6. Raider crews, thug gangs, then amateur gangs. Each one prefers a different highway from the others of its variant.
2. **Search:** 64 seeded candidates per site, inside the kind's percentile window, scored by how well each sits inside its ranges. Deterministic for a given seed and profile version.
3. **Fallbacks:**
   - A gang, crew, base or post with no valid spot is dropped. The stage logs that once, and the count shrinks.
   - A headquarters (stronghold, Ironhaven, Army HQ) relaxes once: slope +4°, city distance −25%, the fresh-water maximum doubled, and the percentile window widened by 10 points.
   - A ranked headquarters (the stronghold) that still fails takes the farthest valid spot under the relaxed rule, as on Small: window and start minimum dropped, record flagged `Farthest` (Director default 2026-11-29, real Large seed 2: the farthest valid spots sit at p61-63).
   - If a headquarters still fails, the stage throws a `WorldBuildStageException`. A faction with no headquarters has nowhere for its top leader.
4. **Terrain and props:** each footprint is flattened the way lot terrain is, with a 6 m skirt. Site props come from existing kits: fence and wall kits, cabins and shacks, tents, crates and barrels. Army sites use fences and the vehicle props already in the project. A kitbash list is a phase-3 task.
5. **Content grouping:** props and slot anchors are tile content, grouped by `GroupContentByWorldTile`, so a site activates with its tile.

### Stage output

```text
FactionSiteRecord
  ulong   StableId          // seed-derived; also the site's save key
  string  FactionId         // bandit.raiders, settlement.ironhaven or government
  FactionSiteKind Kind      // Stronghold, AmateurGang, ThugGang, RaiderCrew, Town, TradingPost, ArmyHq, ArmyBase, SpecOps
  int     SiteIndex         // 0..n-1 within the map; population ordinal = 768 + SiteIndex (§6)
  Vector2 PositionXZ; float YawDegrees; Vector2 FootprintMeters
  FactionSlot[] Slots       // fixed roster (§4)
  int     ReserveCount      // rank-and-file reserve records, generated "absent" (§6)
  string  MapMarkerId       // Ironhaven and Army HQ start discovered; every other site does not
```

```text
FactionSlot
  int         SlotIndex
  string      BaseTierId    // skill-plan tier id, e.g. "bandit.amateur", "government.specops"
  FactionRank BaseRank      // RankAndFile / Lieutenant / Vice / Leader (Zombera.Factions, Core)
  string      Role          // "warlord", "general", "commander", "colonel", "head", "captain", "guard", "trader", "worker", "member", ...
  string      Background    // §9 background for §9-rolled slots (ironhaven.resident); empty otherwise
  string      AnchorId      // the home spot (§5): "leader.seat", "vice.0", "gate", "stall.2", "bed.7", ...
  Vector3     AnchorLocal; float AnchorYaw   // site-local, from the site template
```

- The site template (one `ScriptableObject` per kind, under `Assets/01_Game/02_World/Factions/Sites/`) owns the layout, anchors and slot table. The stage only places and rotates it.
- The counts per map size live on a new `WorldFactionSiteProfile` asset, referenced by `WorldGenerationProfile`.

## 4. How many sites and people

### Sites per map size (default, user may revise; §10 Q4)

| Map | Stronghold | Amateur gangs | Thug gangs | Raider crews | Ironhaven | Trading posts | Army HQ | Army bases | Special Ops |
|---|---|---|---|---|---|---|---|---|---|
| Small (16 km²) | 1 | 1 | 1 | 0 | 1 | 0 | 1 | 0 | 0 |
| Medium (64 km²) | 1 | 2 | 2 | 1 | 1 | 2 | 1 | 1 | 1 |
| Large (100 km²) | 1 | 3 | 3 | 2 | 1 | 3 | 1 | 2 | 1 |

- On Large, the bandits get the "more" shape: a stronghold plus 8 camps.
- Ironhaven keeps a town plus 3 posts.
- Government is one HQ, 2 bases and 1 Special Ops site.

### Roster per site, with skill-plan's bands (§11b)

Ranks are the four `FactionRank` values. A site leader is the Lieutenant rank of their tier (§11c).

| Site | Tier | Leader | Vice | Lieutenant | Rank and file | Total | Reserve |
|---|---|---|---|---|---|---|---|
| Bandit stronghold | `bandit.warband` | Warlord ×1, 90-100 | – | ×3, 60-75 | ×20, 45-65 | **24** | 20 |
| Amateur gang | `bandit.amateur` | – | – | gang head ×1, 20-30 | ×5, 1-20 | **6** | 5 |
| Thug gang | `bandit.thug` | – | – | boss ×1, 35-45 | ×7, 15-35 | **8** | 7 |
| Raider crew | `bandit.raider` | – | – | captain ×1, 50-65 | ×9, 30-50 | **10** | 9 |
| Ironhaven | `ironhaven.guard`, plus `ironhaven.resident` | leader ×1, 60-80 | – | guard captain ×3 (gate, market, caravan), 45-59 | 12 guards at 20-40, plus 24 residents on the §9 roll (8 traders with the `Trader` background, 16 workers) | **40** | 36 |
| Trading post | `ironhaven.guard`, plus `ironhaven.resident` | – | – | guard captain ×1, 45-59 | 3 guards at 20-40, plus 4 residents (2 traders, 2 workers) | **8** | 7 |
| Army HQ | `government.army` | General ×1, 95-100 | colonel ×1 (base commander), 75-85 | ×3, 60-70 | ×25, 50-60 | **30** | 25 |
| Army base | `government.army` | – | colonel ×1, 75-85 | ×2, 60-70 | ×15, 50-60 | **18** | 15 |
| Special Ops site | `government.specops` | – | commander ×1, 100 | team leader ×2, 90-95 | ×8, 80-90 | **11** | 8 |

- **Stats in band**, as in §11: all 5 attributes, Melee, Shooting (and their specialities), Vigilance and Leadership. Every other skill comes from the §9 background roll.
- **The reserve** is one full turnover of each site's rank and file (GrandPlan accepted this inside the user's "Slow trickle" answer). It exists because a population store cannot add records after generation (§6).
- **Recruitable** (skill-plan's rule: the band tops out at 50 or below):
  - amateur members and gang heads;
  - thug members and bosses;
  - raider crew members;
  - Ironhaven guards and residents.
  - Never recruitable: raider captains, anyone in the warband, every Government rank, Ironhaven captains and the leader.
- **Special Ops commander:** Vice rank of `government.specops`, banded at 100, under the General. Skill-plan confirmed this (PLAN §11d addendum). Bands are per tier, so it doesn't clash with the army colonel's Vice band (75-85).
- Bandits and Ironhaven have no Vice band, so their Vice column is empty.
- This doc follows skill-plan's final, user-accepted table (PLAN §11d, 2026-11-03).

### Totals (Large map)

| Faction | Sites | Leader | Vice | Lieutenants | Rank and file | Alive at start | Reserve |
|---|---|---|---|---|---|---|---|
| Bandit Raiders | 9 | 1 | 0 | 3 + 3 + 3 + 2 = 11 | 20 + 15 + 21 + 18 = 74 | **86** | 74 |
| Ironhaven | 4 | 1 | 0 | 3 + 3 = 6 | 36 + 21 = 57 | **64** | 57 |
| Government | 4 | 1 | 1 + 2 + 1 = 4 | 3 + 4 + 2 = 9 | 25 + 30 + 8 = 63 | **77** | 63 |
| **All** | **17** | 3 | 4 | 26 | 194 | **227** | **194** |

- On Large that is 421 records in ordinals 768-784.
- Medium: 62 + 56 + 59 = 177 alive.
- Small: 38 + 40 + 30 = 108 alive.

### Difficulty check

- **Amateur gang:** one head at 20-30 and five members at 1-20. This is the new player's first human fight. Skill-plan's §11b note puts it around squad-melee's L25 row.
- **Thug gangs and raider crews** are the mid game. A raider captain at 50-65 is the first person nobody can recruit.
- **The stronghold** (Warlord 90-100, three at 60-75, twenty at 45-65) and **Special Ops** (eleven people at 80-100) are late-game. The Army HQ's General at 95-100 stands behind thirty soldiers.
- Promoted people keep their own stats (§5). Killing ranks therefore wears a faction down even though its slots refill.

## 5. Leaders' home spots and succession

### Home spots

Each ranked slot has a fixed anchor in its site template. A ranked NPC returns to it when not in combat, fleeing or on an owner-driven task (a raid or caravan, §7).

| Site | Anchor | Who | What it is |
|---|---|---|---|
| Bandit stronghold | `leader.seat` | the Warlord | The Warlord's hut: a raised seat by the fire inside the largest shack. The bed is in the same hut |
| | `lieutenant.gate`, `lieutenant.door.0`, `lieutenant.door.1` | warband lieutenants | The main gate, and either side of the hut door |
| Amateur, thug or raider camp | `lieutenant` | head, boss or captain | The camp fire, facing the approach road |
| Ironhaven | `leader.seat` | the leader | The leader's hall: the dais at the back of the largest building inside the wall |
| | `lieutenant.gate`, `lieutenant.market`, `lieutenant.caravan` | guard captains | Main gate, market square, caravan yard |
| Trading post | `lieutenant` | guard captain | The counter |
| Army HQ | `leader.seat` | the General | The operations table in the command building |
| | `vice.0` | colonel (HQ base commander) | The commander's office |
| | `lieutenant.gate`, `lieutenant.motorpool`, `lieutenant.tower` | lieutenants | Gate, motor pool, watchtower |
| Army base | `vice.0` | colonel | The base commander's office |
| | `lieutenant.gate`, `lieutenant.tower` | lieutenants | Gate, watchtower |
| Special Ops site | `vice.0` | commander | The briefing room |
| | `lieutenant.0`, `lieutenant.1` | team leaders | The entrance and the overwatch point |

- Rank and file have `bed.N` plus a work anchor: `guard.N`, `stall.N` or `work.N`.
- Day and night routines are out of scope; anchors are enough for phase 2.

### Succession

The user's rule is that when a leader dies, the strongest vice takes over and keeps their stats. The rules below are the user's answers relayed through GrandPlan. GrandPlan ruled that **Population Sim owns promotion**: current `Rank` (saved in the population delta), the `Strength` call, `RankChanged`, and reconcile on load.

1. **What triggers a promotion.**
   - A ranked member who is **Dead** or **Turned** opens their rank.
   - One who has **Fled** does not: the rank stays theirs. If they were the top leader, the faction is leaderless until they return or die.
2. **Fill upward.** Every rank slot is refilled:
   - the strongest living vice becomes leader;
   - the strongest living lieutenant becomes vice;
   - the strongest living rank and file becomes lieutenant.
   - **Factions with no Vice band** (bandits, Ironhaven): a leader vacancy draws the strongest living Lieutenant of the faction directly. Raised with Population (§11).
3. **"Strongest"** is skills-store's `RankTierRoll.Strength`: the sum of the in-band stats, rolled from the person's `BaseTierId` and `BaseRank`. Ties go to the lowest person id.
   - Bandits: the strongest lieutenant is normally a warband lieutenant (60-75), ahead of any gang head.
   - Government: the strongest vice is normally the Special Ops commander (100), ahead of the colonels.
4. **Stats are kept.** Stats are seed-regenerated at each materialise, so they are always rolled from `BaseTierId` + `BaseRank`, never the current rank. A promoted person keeps exactly the stats they had. An amateur head who somehow became Warlord would still fight at 20-30.
5. **Home spot. Population moves the record, and Faction Presence moves the live body.**
   - In the same step as the promotion, Population sets `Rank`, moves the record to the new slot's home anchor and raises `RankChanged`.
   - If a body is live, Faction Presence's AI walks it there on `RankChanged`. Nobody teleports a live body.
6. **Refill pool** (accepted by Population; with GrandPlan for a ruling):
   - A vice or leader vacancy draws from the whole faction.
   - A lieutenant vacancy draws from the rank and file of **that lieutenant's own site**, so every camp keeps its head on site.
   - If that site has no living rank and file, the slot stays empty.
7. If nobody of a faction is left alive, its sites stand empty and nothing spawns a new leader.

## 6. Spawning, streaming and saves

### Who owns the people

- Faction members live in Population Sim's person store, so death, turning, LOD tiers and the save already work.
- Each site is a population settlement of a new kind, `FactionSite`: one record per slot plus its reserve. It has no houses, bedrooms, work mix, traffic or crowd.
- **Person ids:** `ordinal = 768 + SiteIndex` (Population's reserved block, 768-1023). The local index is `SlotIndex` for a roster slot and `Slots.Length + n` for reserve record n.
- A slot's tier and rank become the record's `BaseTierId` and `BaseRank`, in the same column police use. Nothing is rolled for rank.
  - Population stores `BaseTierId` as a byte index into one shared tier table, not as a string per record. `FactionSpawnRequest` carries the string id.
  - Agreed with Population: that index order is the order of NPC Dialogue's Core `FactionTierIds` (skill-plan's §11d order), append-only. There is one canonical table, and no list lives in this doc.
- The profile comes from a new `FactionSiteNpcProfileSource : INpcProfileSource` on the `p:<personId>` key.
  - It fills `FactionId`, `BaseTierId`, `BaseRank` and `HomePlace` (the site name) from the slot.
  - It fills `Rank` from Population's current rank.
  - NPC Dialogue reads rank and tier by person id.

### Streaming and the spawn host

- Site props load with their world tile, through `GroupContentByWorldTile` and `WorldTileStreamSource` / `IWorldTileGameplayEvents`.
- A site materialises when its tile is **ContentReady** and the player is inside the **site radius**:
  - 200 m for a headquarters (stronghold, Ironhaven, Army HQ);
  - 150 m for every other site.
  - Ranked slots come first.
- **The faction site host is Population Sim's** (assigned by GrandPlan). It uses the same split as zombies.
  - **Population owns:**
    - who materialises, when and where, under a **separate faction T2 cap of 48**. Ranked slots go first, then the nearest. Nobody is evicted in combat or within 25 m of the player;
    - stamping `PopulationPersonId` and the despawn write-back;
    - death and turning through `UnitDeathEvent` / `UnitTurnedEvent`;
    - `RequestReplenish`, rank, promotion and the save.
    - A record in data sits at its slot's bed anchor, and that is where its body spawns.
  - **Faction Presence owns** `IFactionBodyFactory`, registered at runtime:
    - `GameObject Create(in FactionSpawnRequest)` and `Release(GameObject)`.
    - The request carries `PersonId`, `SiteId`, `SlotIndex`, `FactionId`, `BaseTierId`, `Role`, `BaseRank`, `Rank`, position and yaw.
    - The factory picks the prefab and sets `UnitRole`, `FactionMember`, the stats and the AI, and it pools bodies.
    - With no factory registered, sites stay in data.
- **Units:**
  - Bandits are `UnitRole.Bandit` with `FactionMember` set to `bandit.raiders`.
  - Ironhaven people are `UnitRole.Survivor` with `FactionMember` forced to `settlement.ironhaven`.
  - Soldiers and operators are `UnitRole.Survivor` with `FactionMember` forced to `government`.
  - Check for phase 2: `CoarseFactionFromFactionId` must map `government`.
- **Stats on materialise:**
  - Every slot with a band: `UnitStats.ApplyRankTier(personId, worldSeed, BaseTierId, BaseRank)`. It reads `Zombera.Factions.RankTierBands.TryGet(tierId, rank, out min, out max)` (PLAN §11d) and is not capped at 50. Then the §9 background for the other skills.
  - Ironhaven residents and traders: `ApplyPersonBlock` from `PersonSkills.Roll(personId, worldSeed, background, age)`, with the `Trader` background or `FromOccupation`.
- **Budget:** the largest single site is Ironhaven (40) or Army HQ (30), both inside the cap of 48.
- Nothing materialises in `MainMenu` (AGENTS.md §3).

### Saves

| What | Saved where | Notes |
|---|---|---|
| Site layout, slots, anchors | Not saved. Regenerated from seed by the stage | World output, like POIs |
| Alive, dead or turned; last known position | `populationState` (Population) | As for civilians |
| Current rank after promotion | Population delta (GrandPlan ruling) | `BaseTierId` and `BaseRank` are never saved; they come from the stage |
| Replenishment clock and reserve use per site | `populationState` (Population) | Population owns every write to the store |

### Replenishment (user: "Slow trickle")

- While a site has at least one living member of its faction, it regains 1 dead rank-and-file slot every 2 game days.
  - Faction Presence asks with `RequestReplenish(siteId, rank)`; Population decides, and the rate limits are Population's.
  - The next "absent" reserve record is turned on. It is a new person with their own id and roll, taking the dead slot's role, tier and anchors.
- When the reserve is spent, the site stops replenishing.
- Ranked slots refill only by promotion (§5). So replenished rank and file are also the pool future site leaders come from.

## 7. What each faction does (stub; owners only)

| Behaviour | Faction | Owner | Seam this design provides |
|---|---|---|---|
| Guard the site, hold the anchors | all | Faction Presence (phase 2) | Slot anchors, home-spot return |
| Patrols along nearby highways | bandits | **Not assigned** (GrandPlan) | Site position, nearest highway segment |
| Raids on the player's base | bandits | Base Building (rules), Population Sim (spawning), assigned by GrandPlan | The bandit raid book (§7a) |
| Ambush travellers and caravans | bandits | not assigned | – |
| Trade with the player | Ironhaven | Money Trade (`EconomyService`) | Trader slots (`stall.N`), each with the `Trader` background |
| Caravans between Ironhaven and its posts | Ironhaven | not assigned (later) | Caravan captain and caravan-yard anchor |
| Checkpoints, trespass response, escalation when the police fail | Government | Wanted Police (GrandPlan routing; design-only brief) | Army base positions, the HQ cordon around the metropolis |
| Talk, recruit and refusal | all | NPC Dialogue | Tier and rank, read by person id |
| Standing and hostility | all | `FactionManager` (no owner) | Bandits Hostile -60, Ironhaven Friendly +40. Government proposed Neutral 0, starts discovered |

### 7a. Bandit raid book (agreed with Population Sim)

- **Base Building owns the rules:** when, which site, how many and the target. It calls `BeginBanditRaid(siteId, target, count) -> raidId` and `EndBanditRaid(raidId)`.
- **Population Sim:**
  - flags living rank and file from that site as raid-reserved;
  - moves them toward the target in data (`MovePerson`);
  - spawns them through `IFactionBodyFactory` near the base when the player is in range, raising `RaiderSpawned(raidId, GameObject)`;
  - writes the dead;
  - on `EndBanditRaid`, returns survivors to their anchors and clears the flag.
- **Faction Presence:** the factory, and the raiders' AI once spawned.
- `RaidBook` stays zombie-only.
- **Every bandit variant raids, amateurs included** (user, via Base Building: "No, they raid too"). Each site's raid-eligible pool is its living rank and file who are at home: not out in a roaming group and not already raid-reserved. The site's lieutenant (head, boss or captain) stays home, and so does the Warlord at the stronghold.

  | Site | Rank and file | Largest raid party |
  |---|---|---|
  | Amateur gang | 5 | 5 |
  | Thug gang | 7 | 7 |
  | Raider crew | 9 | 9 |
  | Stronghold | 20 + 3 lieutenants | 20 |

  A requested `count` above the pool is clamped to it, and `BeginBanditRaid` reports the count it actually reserved. A party of 0 opens no raid. A roaming group (roaming doc §3a) and a raid can't both draw on the same members. Members who are out roaming return home before they become eligible again.

### 7a.1 Kidnap and captives (user: "Kill or kidnap")

- **Raid party sizes:** amateur gangs raid in parties of 2-3, which is Base Building's beginner tuning, at a 0.5 chance multiplier against a player claim. Nothing in the site rules forbids it: 5 rank and file, so 2-3 stay home with the head.
- **Kidnap (Base Building's rule):** a blow that would kill may instead take the victim, who is then held at the raiding site.
- **Anchors (accepted):** each site template gets `captive.N` anchors, each a cage or post. Every camp (amateur, thug, raider) gets 2, and the stronghold gets 4. They're part of the layout templates (phase 2b), not stage 58's records: captives aren't faction slots, so the planner doesn't change.
- **Bodies (accepted, with Population):** captives are Population records of the victim's own faction, moved to the site's `captive.N` anchor. When a site materialises, the site host spawns them through `IFactionBodyFactory` as `FactionSpawnRequest { Role = Captive }`: held, non-combat, not recruitable while held, and outside the site's faction. They use **their own pool**, not the cap of 48 (Population and Base Building), so a rescue can never fail because a full site dropped its captives. The pool is capped by the site's `captive.N` anchors (2 per camp, 4 at the stronghold), so it adds at most 4 bodies per site. Captives are never evicted while the player is inside the site radius. The crowd host never spawns a captive.
- **Guard duty (Faction Presence's camp AI, accepted):**
  - One rank-and-file guard watches the captive anchors, rotating among those at home. If no rank and file is home, the site lieutenant watches.
  - A rescue (a captive freed, the cage damaged, or the guard downed) alerts the whole site, which then fights to retake or kill the captive. Stealth's sneak-rescue hook can free a captive without the alert.
  - A freed captive becomes a normal record of its own faction and walks home.
  - **Perception (for Stealth's sneak rescue):** all four bandit variants share the faction id `bandit.raiders`, which is Hostile to `player.colony` at standing -60 by default (`FactionManager.cs:358-374`). So `PerceptionService.StateOf(raider, rescuer)` has rows for squad rescuers and for squad captives. Toll and posture are AI choices and never change that standing. A captive from another faction, such as `survivor.neutral`, gets no hostile row of its own. The guard AI tracks it as a held object and treats it leaving its anchor as the rescue trigger.
- **Captive rules (Base Building's, agreed):** ransom, execution and the hold timer are part of the raid economy, so they sit with whoever owns the raid and kidnap rules. Ransom prices come from Money and Trade. Recruiting a freed captive goes through the normal recruit path. This design only spawns, holds and guards.

- **Update (user answers, via Base Building, 2026-11-03):**
  - **No execution timer.** Captives are held until they're rescued, ransomed or break out.
  - **Squad captives are player Units**, not `Role = Captive` pool bodies. Squad Jobs owns the roster. The Unit is placed at a `captive.N` anchor, and the guard AI treats it like any held captive. The player can order a breakout.
  - **Kidnap now comes from knockout.** The Health refactor chat owns knockout and waking. The anchors and pool caps are unchanged.
- **Forced labour (accepted, camp AI):**
  - Each camp gets `labour.N` anchors: 2 per camp, 4 at the stronghold. They're placed within 8 m of the `captive.N` anchors, so the one captive guard covers both.
  - Each anchor carries `LabourChore { Haul, Chop, Dig }`. Camps get Haul + Chop; the stronghold gets Haul, Chop, Dig, Dig.
  - The chore plays as a looped work clip on a 3 m leash around its anchor. Leaving the leash is the breakout trigger (held-object path), the same as leaving a `captive.N` anchor.
  - The guard rotates captives between their `captive.N` anchors and free `labour.N` anchors by day, and returns everyone to the restraint anchors at night. A breakout from labour gets Base Building's bonus.
  - The effect (+10% site refill rate per labouring captive, capped at +30%) is Base Building's and Population's number. The camp AI only reports which captives are labouring.
- **How the guard finds its captives (Base Building and Population):**
  - It reads Population's `CaptiveBook`. Each row holds a `CaptiveRef`, the hold site and `HoldPoint { Anchor = captive.N | labour.N }`. `CaptiveChanged` fires on Taken and Released.
  - Moving a captive between restraint and labour goes through `MoveCaptive`, so the camp AI never keeps its own copy.
  - For a squad captive, the `CaptiveRef` carries a UnitId, and Squad Jobs' `bool TryGetUnit(string unitId, out Unit unit)` returns the live body. Squad Jobs owes no event. **`false` means "not spawned" (the hold's tile isn't loaded), never "escaped".** Escape is signalled only by the held-object leash alert or by Population's `CaptiveChanged(Released)`.
  - **Squad captives (Squad Jobs, option A):**
    - They stay registered with `SquadMemberStatus.Captive` and remain selectable. They accept only Wait and AttemptBreakout, and spawn at their hold point when its tile loads.
    - Moving one to `labour.N` and back takes two calls: Population's `MoveCaptive` updates the book, and Squad Jobs' `TrySetCaptive(unitId, CaptiveHold { HoldId, Point })` moves the body.
    - HoldId format: `anchor:<siteStableId>:<anchorName>`, e.g. `anchor:4411:labour.2`.
    - A player breakout order goes from Squad Jobs' `BreakoutRequested` to Base Building. A loaded body then leaves its leash, and the held-object alert fires.

### 7a.2 Members held by the player (with Prison/Wardening)

- **Rescue chance (Prison/Wardening's rule):** `RescueRaidChance(prisonerFaction, highestRankHeld, daysHeld, distanceToNearestSite)` is checked once per game day.
- **The rescue party is a bandit raid with a goal, not a new spawn path.** It goes through Base Building's raid book (§7a) with `Goal = FreeCaptives`. Population spawns it through `IFactionBodyFactory`, exactly like a raid.
  - Its pool is the site's living rank and file at home, clamped like any raid. Reserve records are vacancies, not people, and never form a party.
  - Faction Presence's raid AI handles the FreeCaptives goal: reach the cells, break the lock or cage, escort the freed members out, then return home.
- **Government prisoners** are freed through Wanted's police and Army response, not a raid.
- **A held member is "occupied but absent":**
  - Capture triggers no promotion. That matches the user's rule that only Dead and Turned promote. The seat stays theirs until they're freed, killed, or handed in. Handed in follows Prison/Wardening's rule; if it ends in death, death succession runs then.
  - While absent, the member counts toward neither the site's raid pool nor its roaming pool.
  - If the held member is the site's leader or lieutenant, the site's AI takes orders from the strongest present member of the next rank down as **acting** head. That is a command role only, not a rank change, and it ends when the holder returns.

### 7a.3 Government cells (with Wanted Police and Prisons)

- **Cell anchors (phase-2b layout data):** `cell.0` … `cell.N` on Government site templates, posed like `leader.seat`. Prisons' `GovernmentCellResolver` (an `IHoldPointResolver`, Wanted's) reads their poses.

  | Site | Cells | Why |
  |---|---|---|
  | Army HQ | 6 | the main stockade |
  | Army base | 4 | a holding block |
  | Special Ops | 2 | interrogation rooms |

- **Guards:** cells are guarded by the site's own roster, which Prisons' escape rules read. The captive-guard rule from §7a.1 applies: one rotating rank-and-file guard watches every cell within 8 m, or the site's Lieutenant if none is home.
- **Site id for keys:** `FactionSiteRecord.StableId` is a `ulong`, not a string. It's a hash of the `faction-sites` subsystem seed, the site kind and the per-kind ordinal, so the same world seed and profile version always produce the same id. Use the ulong directly. Where a string is needed, use its invariant decimal form, as `HoldId` does (`anchor:<siteStableId>:<anchorName>`). Re-hashing it with FNV-1a adds nothing.

### 7a.4 Knockouts, loadouts and looting (with Health refactor)

- **Intent:** bandits fight on Default intent. They don't finish off downed humans, so deaths come only from crits and bleed-out (user: bandits "generally knock the player out" and "usually loot knocked out players"). Rescue and raid parties use the same intent.
  - The Army and Special Ops use Kill intent, but only once they're already hostile. A clean player is still ignored (roaming doc §4).
  - Police intent is Wanted's. Ironhaven guards use Default.
- **Loadout mix by tier** (blunt or unarmed : blades : guns; default, user may revise). The factory rolls each body's weapon from this table at spawn, seeded per person, so a person keeps the same weapon class every time they materialise.

  | Tier | Blunt / unarmed | Blades | Guns |
  |---|---|---|---|
  | `bandit.amateur` | 70 | 30 | 0 |
  | `bandit.thug` | 50 | 50 | 0 |
  | `bandit.raider` | 30 | 55 | 15 |
  | `bandit.warband` | 20 | 50 | 30 |

- **Loot the downed (Faction Presence AI, phase 3):** after a fight, the group loots each downed enemy (bag, equipped weapon, armour, money) through Melee's ko_body loot service. Then comes Base Building's capture roll, then the group returns to its anchor or route.
  - The group only loots once no awake hostile, zombies included, is within 30 m. Otherwise it disengages first and looting is skipped.
  - Bandits never bandage strangers.
- **Downed raiders and replenishment:** a knocked-out member wakes later (Constitution-scaled, Health's rule) unless someone finishes them. Replenishment and succession count only **Dead** and **Turned**. Knocked-out and player-held members (§7a.2) still occupy their slot. A knocked-out member who is finished off counts as Dead from then.

### 7b. The new Government faction

- **Faction id:** `FactionIds.Government = "government"`. It is one faction with two tiers (§11c): a single standing and a single top leader, the General.
- **Definition:** proposed as a built-in `FactionDefinition`, "Government":
  - a new `FactionCategory.Military`, appended (the enum is append-only);
  - Neutral, standing 0, starts discovered.
- **Who owns it:**
  - NPC Dialogue adds the id, `FactionIds.Government = "government"`, in its patch, beside its Core `FactionTierIds`. This design does not carry it.
  - The `FactionDefinition` (name, lore, attitude) goes to **NPC Dialogue** (GrandPlan routing), which owns `FactionIds` and `FactionDefinition`: `FactionCategory.Military`, Neutral, starts discovered. It is not in this design's phase 2.
- **Police** is now a **Government sub-group**, tier id unchanged, `police.officer`, with its faction now `government` (user, via GrandPlan; PLAN §11e). This replaces the earlier Q13 answer of a separate allied faction.
  - The bands are unchanged: officers 30-50, a sergeant per station 45-55 (Lieutenant), deputy 50-60 (Vice), a chief per city 60-70 (Leader). Only officers can be recruited.
  - Police placement stays Population Sim's and behaviour stays Wanted Police's. This design places no police sites.
  - Police stations and police patrols count as **Government presence** (GrandPlan). For example, deserters' doubled spawn chance near Government sites includes stations.
  - When society breaks down, cities whose police are gone become lawless, and per-member bounties replace star-based police spawns (Wanted Police's). Police patrol density already falls with Wanted's city presence state: Strained halves foot patrols, and Collapsing or Gone means none. A city is lawless only at Gone, or anywhere during Wanted's breakdown phase. Collapsing still has a capped 2-star response (roaming doc §3d).
  - **Top leader:** the General (Leader of `government.army`, at Army HQ) stays the faction's one top leader. City chiefs are Leader rank of their own tier, but they are sub-group heads under the General, like the Special Ops commander.
  - **Succession:** "the faction's top leader" means the Leader slot at the faction's HQ site. When the General dies, the strongest living Vice of the whole faction takes over: normally the Special Ops commander (100), ahead of colonels (75-85) and police deputies (50-60). **Agreed with Population:** a city chief's vacancy is site-local. The city's strongest living deputy becomes chief, or its strongest sergeant if no deputy is alive. Each rank vacated that way is then filled from the rank below in the same city, so a sergeant post is filled from that station's officers. The Army is never involved. A chief's death never touches the General's slot, and the reverse holds too. City chiefs hold site Leader slots and are never candidates for General.
  - **Settled by GrandPlan (NPC Dialogue's):** `law.police` becomes an alias of `government`, so Wanted's heat keeps the id and standing resolves to Government. The per-tier and per-rank standing weights live in `FactionStandingEvents.Report`, with police at ×0.5 ("killing police or lower ranks should be worth less negative relations").
- **Deserters** (Q14, answered) are a `survivor.deserter` tier under `survivor.neutral`, at 40-50 and recruitable.
  - They have no site, so Population spawns them, not this design.
  - They are always alone, about 2% of neutral-survivor spawns, with at most 3 alive.
  - The spawn chance doubles within 1 km of a Government site. Population reads those positions from this stage's site records.

### 7c. Content drafts (for the user's approval; NPC Dialogue writes the definitions)

**The `government` faction: Federal Response Command (default, user may revise).** The user skipped the naming question, so GrandPlan set the recommended draft as the default. NPC Dialogue writes the `FactionDefinition` from this text.

| Field | Draft |
|---|---|
| Display name | **Federal Response Command** |
| Lore | "What is left of the national government: the army units that held a line around the metropolis when the outbreak broke, and now rule it under martial law. They keep order with checkpoints and curfews, quarantine anything that moves, and treat survivors as a risk to contain rather than people to save. Behind them, a Special Operations detachment answers only to the General and does the work the Army will not admit to." |
| Attitude to the player | Neutral, standing 0, starts discovered (Army HQ on the map). `FactionCategory.Military` |
| City Police | Allied. Police handle crime inside the cities, and when the police fail, the case goes up to the Command. The escalation rules are Wanted Police's |
| How the Army presents | Fatigues, helmets and vests, rifles. Sandbagged gates, watchtowers and parked military vehicles at bases. They challenge a trespasser before they shoot. Display name "Army"; ranks Private, Lieutenant, Colonel, General |
| How Special Ops presents | Dark gear, masks, no insignia. Never at checkpoints, rarely seen outside their site, and they shoot without a challenge. Display name "Special Operations"; ranks Operator, Team Leader, Commander |

Alternatives for the user:

- **"Emergency Government":** a civilian-led cabinet using the Army. The tone is bureaucratic rather than military.
- **"The Directorate":** an unaccountable security state, more sinister. It suits Special Ops but makes the Army feel less like a real army.

**Bandit sub-group names** (drafts, user may revise; each site takes one name from its variant's pool by seed, with no repeats per map)

| Tier | Display name | Site name pool | Ranks shown |
|---|---|---|---|
| `bandit.amateur` | Scavenger gang | Rust Rats, Ditch Dogs, Tin Can Crew, Scrap Kids, Gutter Rats, Mudlarks | Member, Gang Head |
| `bandit.thug` | Street gang | Southside Kings, Brick Boys, Iron Knuckles, Red Hand, Concrete Saints, Pit Dogs | Thug, Boss |
| `bandit.raider` | Raider crew | Dust Riders, Road Wolves, Blacktop Crew, Ashen Hand, Highway Reapers, Grey Fang | Raider, Captain |
| `bandit.warband` | The Warband | one site, "the Warlord's Hold" | Warband, Lieutenant, Warlord |

- Ironhaven's names are unchanged: Ironhaven Traders; Resident, Guard, Guard Captain, Leader.
- City Police is Population's and Wanted's.

## 8. Seams with other chats

| Chat | Seam | Status |
|---|---|---|
| **World Lab** | Stage id 58, Wilderness order, `ApplyCityPads` invalidation, contiguity test, landing order (§3). Gradient anchor at the centre tile through a shared `WorldPlayArea.CenterXZ` helper | **Agreed** |
| **NPC Dialogue** | `NpcProfile` gains `FactionId` (a `FactionIds` value), `BaseTierId`, `BaseRank` and the current `Rank`. The recruit refusal reads skills-store's Core `RankTierBands.IsRecruitable(tierId, rank)`: true when the rank has no band or its band tops out at 50 or below. So the §4 list falls out of the table. NPC Dialogue owns the reason strings, `FactionTierIds` and `FactionIds.Government` | **Agreed** |
| **Population Sim** | Person store, `FactionSite` kind, ordinals 768 + SiteIndex, cap 48, reserves, `RequestReplenish`, promotion, the site host, the bandit raid book | Agreed. New: a leader vacancy in a faction with no Vice band draws a Lieutenant (§5) |
| **skills-store** | `ApplyRankTier` keyed on tier + rank with person id and world seed. `FactionSize` is cut | Agreed. The `Raider` and `Guard` backgrounds are **no longer needed**: every bandit tier and `ironhaven.guard` now has a band |
| **skill-plan** | Tier table, final in PLAN §11d | Received and applied. The commander as Vice of `government.specops` is confirmed |
| Money Trade | Ironhaven traders are its shopkeepers | Named |
| Base Building | Bandit raids on the base | Agreed through Population and GrandPlan |

## 9. Build phases

| Phase | What | Where |
|---|---|---|
| 1 | This doc | `docs/` |
| 2 | Offline, in the World Lab:<br>• `FactionSitePlanner` (pure), with seeded tests over 50 seeds × 3 map sizes, checking every §3 rule, the percentile windows and the §4 counts<br>• site templates as data<br>• `FactionSiteNpcProfileSource`<br>• profile fields (NPC Dialogue)<br>• the Population `FactionSite` kind and site host<br><br>The stage patch is written against HEAD + combined-B and handed to World Lab | `tools/offline-world`, lab trees under `A:\ZomberaTemp` |
| 3 | One Unity slot, booked by World Lab:<br>• register the stage<br>• Run All on the hub<br>• render a map with the sites marked and their percentile ring<br>• a play probe at the nearest amateur gang: 6 people materialise, the head reads 20-30 in band, and the members read 1-20 | the Queue |
| 4 | Succession probe:<br>• kill the Warlord in play<br>• check the strongest warband lieutenant moves to `leader.seat` with unchanged stats, and a warband member becomes lieutenant<br>• save, reload and check again<br>• control: a Warlord who has Fled opens nothing | the Queue |

## 10. User decisions (via GrandPlan, 2026-11-03)

- **Q1 (how many).** The user, verbatim: "more but we need sub groups as well like different variants of bandits with different stats like amateurs from 1-20 that players can take on etc also we need army/ government faction so police maybe wont be level 100 but 30-50 in most stats then army 50-60 with level with level 100sih leader, special ops 80-90 with level 100 leader". That answer is applied in §3-§4, with skill-plan's tier table.
- **Q2:** one top leader per faction (Recommended), applied in §5.
- **Q3:** slow trickle (Recommended). The reserve of one full turnover per site was accepted within this answer.
- **Q4 (variant mix):** the user skipped it, and GrandPlan will not ask again. The recommended balanced mix is the **default, and the user may revise it**:
  - a stronghold, 3 amateur gangs, 3 thug gangs and 2 raider crews;
  - Ironhaven with 3 posts;
  - Army HQ with 2 bases and 1 Special Ops site.
  - That is 17 sites and 227 people on Large.
  - The counts live on `WorldFactionSiteProfile`, so a revision is a data change, not a code change.
- Skill-plan's Q13 and Q14 are answered, and neither changes this layout (§7b):
  - Police was first its own allied faction (Q13). The user has since made it the `police.officer` sub-group of `government` (PLAN §11e, §7b).
  - Deserters are a lone `survivor.deserter` tier that Population spawns.

### 10a. Placeholders cleared by NPC Dialogue's bb2da9395 (2026-11-03)

- The landed code matches the stage 58 patch's placeholders exactly:
  - Core `FactionRank` (RankAndFile 0, Lieutenant 1, Vice 2, Leader 3);
  - Core `FactionTierIds` (the same eleven strings, in the same order);
  - `FactionIds.Government = "government"`, with built-in "Federal Response Command" and `FactionCategory.Military`. The name is a default the user may revise. `law.police` is an obsolete alias that folds into `government`.
- At the rebase World Lab will ask for, a DeepSeek brief replaces three placeholders: `FactionSiteRanks` → `FactionRank`, `FactionSiteTierIds` → `FactionTierIds`, and the `"government"` literal → `FactionIds.Government`. Those are `TODO(faction-rank-enum)`, `TODO(faction-tier-ids)` and `TODO(faction-id-government)`. No value changes, so no seed, record or save moves.

## 11. Seam replies (2026-11-03)

- **World Lab:**
  - Id 58, not 54; 54-57 are reserved. The order is POIs → faction sites → nature → wildlife.
  - `PlaceWildernessNature` takes it as a hard prerequisite, and it goes on `ApplyCityPads`'s invalidation list.
  - The Wilderness contiguity test goes from 3 to 4.
  - The patch is written against HEAD + combined-B with `.meta` files. World Lab wires it, compiles it, runs META-GATE and books it.
- **NPC Dialogue:**
  - The field is named `BaseRank`.
  - Also refuse a recruit when the faction is unknown.
  - Relayed user answers: Dead and Turned promote, Fled does not; fill upward; vacated slots are refilled; stats are kept; strongest by `RankTierRoll.Strength`, ties to the lowest id.
  - GrandPlan ruling: Population owns promotion, and NPC Dialogue only reads rank.
  - After the tier table:
    - The profile gets `FactionId`, `BaseTierId`, `Rank` and `BaseRank`.
    - The refusal reads `RankTierBands.IsRecruitable(tierId, rank)`.
    - NPC Dialogue adds `FactionIds.Government` with its `FactionTierIds`. Faction Presence doesn't carry it.
    - The Government definition is with GrandPlan.
- **Population Sim:**
  - Person store and `FactionSite` kind, with ordinals 768-1023 (10-bit ordinal).
  - Rank by slot, in the police column.
  - A separate faction cap of 48; `RequestReplenish`; the separate bandit raid book; the site-local lieutenant refill (to GrandPlan).
  - Population moves the promoted record, and Faction Presence's AI moves the live body.
  - A store cannot add records after generation, so each site has "absent" reserves.
  - It owns the site host (GrandPlan), and Faction Presence registers `IFactionBodyFactory`.
  - Highway patrols are not assigned.
- **skills-store:**
  - The caller passes the world-start rank, the person id and the world seed.
  - `FactionSize` is cut: by the user's sub-group rule, `ApplyRankTier` keys on tier instead.
  - Rank and file without a band use §9 only.
- **skill-plan:** the tier table is in PLAN §11b-§11c. Its answers:
  - `government` is one faction with Army and Special Ops tiers.
  - Ten tier ids; the in-band stats are the §11 list.
  - Every tier's rank and file has a band, except `ironhaven.resident` and `survivor.group`.
  - The recruitable list is as in §4.
  - Four bandit variants (amateur, thug, raider, warband), with amateurs nearest the start.
  - `ApplyRankTier` keys on (tierId, rank, seed).
  - Police's 30-50 is the officer rank and file only.
  - Final table (PLAN §11d), user-accepted: Police is its own faction, allied with Government (Q13); `survivor.deserter` is Population's (Q14); Ironhaven's leader is 60-80.
  - The commander is Vice of `government.specops` at 100, and takes over when the General dies.
- **NPC Dialogue (Government definition):**
  - It is building the definition from §7c: Federal Response Command, Military, Neutral 0, discovered at start.
  - `FactionRelations` has police and Government Allied, and `survivor.deserter` Hostile to Government.
  - It owns `FactionTierIds` as the append-only byte-index table. Order 0-10: amateur, thug, raider, warband, police.officer, army, specops, survivor.deserter, ironhaven.resident, ironhaven.guard, survivor.group.
- **Population Sim (site id):** `siteId = FactionSiteRecord.StableId` everywhere. Population maps it to its store ordinal internally and never exposes the ordinal, so save keys use StableId.
- **GrandPlan:**
  - Population owns the site host.
  - Base Building owns the bandit raid rules, and Population the spawning.
  - The `Raider` and `Guard` backgrounds were approved, but this redraft no longer needs them (§8).
- **skill-plan (PLAN §11e):**
  - Police is now the `police.officer` sub-group of `government`, with bands unchanged; the tier id stays `police.officer` (the rename to `government.police` was withdrawn), and only its faction changes.
  - The General stays the top leader, and city chiefs and the Special Ops commander sit under him.
  - Only officers can be recruited.
  - `law.police` becomes an alias of `government`, and the standing weights per tier and rank (police ×0.5) live in NPC Dialogue's `FactionStandingEvents.Report`.
