# Zombie hordes — zones, roaming, and encounters (design only)

Status: design, no code. Scope: the ZOMBIE side of "roaming groups … zombies should be like hordes in areas". Human
patrols are Faction Presence; people/zombie records are Population Sim. READ = read in `A:\Zombera` at the cited line;
proposed numbers are proposals unless the line already owns them.

## 1. What exists today

**HordeManager — live but blind.** A `MonoBehaviour` (`HordeManager.cs:26`) that is in NO scene (Boot.unity has no
reference to its script guid; "existed in NO scene", `WorldRuntimeProvisioner.cs:164`), created at runtime
(`WorldRuntimeProvisioner.cs:176`), bound (`:185`), and ticked every 10 s (`WorldSimulationManager.cs:35,208`) from
the streaming tick (`WorldManager.Simulation.cs:98-99`). So it runs. It seeds 1–3 hordes of 6–24 per region once
(`HordeManager.cs:30-31,211-266`) or adopts pre-existing `Region.zombieHordes` (`:225-239`); caps abstract population
at 120 per region (`:69-70`, reconciled in `HordeManager.PopulationCeiling.cs:34-51`, deliberately not the entity cap
of 64, `HordeManager.cs:61-65`); grows/shrinks by a logistic step damped by headroom from `region.dangerLevel`
(`:306-324`); drifts as a random walk of 4–20 m per 10 s tick (2–10 m × the 2× tick factor) clamped to the region
bounds (`:326-333`); and migrates on a 0.2 chance per tick (`:34,137`) to a neighbour with headroom (`:362-393`). It
resolves one "horde encounter" against the largest survivor group
in the same region, in data (`:133` → `SurvivorManager.cs:134-172`: strength = population × (0.8 + aggression) vs
memberCount, then percentage casualties). It writes back into `region.zombieHordes` (`:395-410`). The record is five
fields: `hordeId, regionId, population, aggression, worldPosition` (`ZombieHorde.cs:20-27`) — no zone, target, noise,
path, state machine or member identity.

**RegionManager + materialiser — live, and a known non-LOD.** 4×4 grid of 220 m cells (`RegionManager.cs:32-33`), each
seeded `zombiePopulation = Random.Range(8, 35)` (`:462`) until the horde projection overwrites it
(`WorldSimulationManager.cs:187-193`). Full at 80 m / Reduced at 250 m (`WorldSimulationManager.cs:30-32`); Reduced
turns animators off, rigidbodies kinematic, NavMeshAgent off and the brain to 1 s (`RegionManager.cs:399-444`). Region
zombies cap at **64** (`RegionZombieMaterializer.cs:32`), spawn ≤ 4 per evaluation (`RegionManager.cs:64`) at a random
point in the cell (`RegionZombieMaterializer.cs:153`), through the region budget bucket (`:142`), toward
`ceil(population × SpawnRateMultiplier)` (`RegionManager.cs:332-333`; `OutbreakGate.Regions.cs:27-35`).
De-materialising rewrites the alive count into exactly ONE horde at the weighted centre
(`RegionZombieMaterializer.cs:218-233`) and never checks `ActiveZombieCount`, so it can push the total past 260
(`z200-capacity.md:29-30`). `docs/playtest-loop.md:64-72` calls this "NOT a drop-in LOD":
> **It is an alternative zombie MATERIALIZATION architecture, not a throttle over existing zombies.** … enabling it
> would spawn 8–35 zombies into every region within 80 m and again within 80–250 m, *alongside* the `ZombieManager`
> that already spawns them — a large regression, not a win. … Treat those as a **design reference to reimplement
> against the live zombie population**, not as a system to switch on.

**Noise — live at body level only.** `NoiseEvent` carries `Position, Radius, NoiseType` (`GameEvents.cs:206-212`) with
Generic, Gunshot, Explosion, Voice, Work, Engine, Horn, Crash (`:217-227`). Emitters tag Gunshot
(`WeaponSystem.Firearm.Shot.cs:364`), Explosion (`WeaponSystem.Firearm.Explosive.cs:306`) and Engine/Horn/Crash
(`DrivableVehicle.Noise.cs:21,39,50`). `NoiseManager` routes each event to zombie units in radius via the UnitManager
grid (`NoiseManager.cs:42-56`); each `NoiseListener` has a 20 m hearing radius, uses `min(hearing, evt.Radius)` and
sets `Investigate` (`NoiseListener.cs:22,78-83`). Nothing aggregates noise; nothing above one body hears it.

**Outbreak cells — live and staged.** Resumable by person budget (`OutbreakStep.Slice.cs:17-28,95-111`) through
Transitions, Deaths, Seed, Households, Cells, Barricades, Flush (`:113-142`). Cells charges expected infections per
50 m cell from `TurnedCount × ExposedCount × density` (`OutbreakStep.Slice.cs:355-431`; `DensityField.cs:13`). Barricaded households are
overrun when turned density in their cell beats a roll, infecting the whole household at once
(`OutbreakStep.Slice.Overrun.cs:62-70`; `population-groups-design.md:19`). Population exposes per-city counts
including `Turned` (`CityOutbreakView.cs:12-49`), position lookup (`PopulationService.CityReadApi.cs:28,43`) and
materialises turned people as bodies (`ZombiePopulationMaterializer.cs:74-103`).

**Absent — do not assume it.** The horde claim API (`HordeMember`, `TryClaimZombies`) has no matches under
`Assets/01_Game`; it is design only (`population-groups-design.md:115-119`, "Population code does not reference
`HordeManager` today"). `Z200ProbeMath.cs` is not in the live tree: the 25–45 m ring, 260 hard cap and 4/frame spawn
are patch constants (`z200-probe.patch:47,251-252,643-650`). `SiegeSim` is pure arithmetic with no callers
(`SiegeSim.cs:13-85`). The bandit raid book is offline only (`base-building.md:59,65`). The global ceiling is
`maxManagedZombiesHardCap = 260` (`ZombieManager.cs:69`; Boot value per `z200-capacity.md:13`), ramping 200→260 at
+45/90 s (`ZombieManager.cs:67-71`).

## 2. Ownership

**Agreed with Population Sim (2026-11-03):**
- **Population Sim** owns zombie person records (`PersonState.Turned`, X/Z and `CellId` per record), the per-cell index
  (`PopulationIndex` TurnedCount / CellPersons) and the save payload. It does not know what a horde is, and does not
  reference `HordeManager` today.
- **The horde layer (UMA Zombies)** owns zones, horde aggregates, drift, noise response and materialisation. It claims
  **records, not counts**: `TryClaimZombies(cell, n, buffer)` returns ids and sets a `HordeMember` flag (like m13's
  `RaidReserved`); `ReleaseZombies(ids)` clears it. Drift moves each member through `PopulationStore.MovePerson` (the
  m13 `PersonMoved` hook), so the cell index, counts and later spawn positions stay true **by construction**. No horde
  conjures a member, and no kill counts twice (body death already reports back via
  `UnitDeathEvent`/`PopulationPersonId`, `ZombiePopulationMaterializer.cs:240-280`).
- **Where it runs:** a new **Horde** stage in the outbreak tick, after Barricades and before Flush, beside Population's
  survivor Gather: staged, resumable, main thread, with a visit budget per slice. It gets its own enum member and its
  own partial, so the two owners never edit the same file.

**Proposed to Faction Presence (pending reply):** Faction Presence owns patrols and routes and never owns zombie
records. A horde meeting a patrol is resolved by the horde layer against Faction Presence's group strength: in data
when far, live when materialised (§7).

## 3. Horde zones

**Source: settlements first, districts second, cells as density input — never as zone boundaries.** `SettlementRecord`
already has `Id, Name, Named, CenterX/Z, HalfExtentX/Z` (`HouseRecord.cs:81-99`) and is live through
`PopulationService.CityReadApi.cs:28,43`; the live world has 13 named cities (`population.md:38,62`). `CityNamedArea`
already has `districtType, boundsXZ, centerXZ, areaSquareMeters, outlineXZ` (`CityNamedArea.cs:7-31`) and is projected
at build time (`DistrictStateGenerationProjection.cs:12-21`), but there is no runtime district registry. A 50 m
outbreak cell is too small to be a zone (a 220 m region is 16 cells) but is the right "how many turned are here".

Zone = one named settlement, split into 1–4 sub-zones by district type where a district covers ≥ 40 000 m². Proposed
record: `zoneId, cityOrdinal, boundsXZ, districtType, sparseShare, dayOpened, hordeIds[]`. Zones are derived
deterministically from the settlement table + district projection, not authored; no new content pipeline.

**Dense vs sparse.** Target **35 % dense / 65 % sparse by area**, with dense zones holding **~80 %** of a city's
turned population. Sparse is not empty: it is the low-density ring where camps and communities live, so a horde
crossing it is a threat rather than a wall. Dense = CityCore, Commercial, Industrial and dense Residential; sparse =
Park, Hospital grounds, Military perimeter and the outer residential fringe. If the derived split misses 35/65 by more
than 10 points, merge the smallest dense district into sparse — do not move houses.

**Growth with outbreak day.** Per zone, `densityTarget(day) = clamp01(baseDensity + 0.55 × OutbreakProgress)` using
the existing pure rule (`OutbreakGate.Progress.cs:39-49`), where `baseDensity` is the settlement's peak density
(`DensityField.cs:32-64`). Population grows only by infection (Cells/Barricades), never by horde fiat; the horde layer
reads `Turned` per cell and only re-forms aggregates. Before the gate opens progress is 0, so no horde forms (same
rule as Seed, `OutbreakStep.Slice.cs:229-233`).

## 4. Horde record and lifecycle

Fields: `hordeId, zoneId, cityOrdinal, strength (claimed members), positionXZ, targetCell, state
(Forming|Drifting|Attracted|Merging|Dispersing|Materialised), noiseTargetXZ, noiseUntil, aggression, seed,
lastSimTick, claimedIds[]`. A horde holds its claimed record ids for its whole life, and `strength` = `claimedIds.Count`.
Each drift step moves the horde's position and then its members' records through `MovePerson`, within the stage's
per-slice visit budget, so a far horde is still real people standing where the horde is.

**Forming.** Once per horde tick per dense zone, if no horde exists and `TurnedCount` in the zone's cells ≥ 30, claim
`min(120, floor(0.6 × turnedInZone))`, densest cells first, at the population-weighted centre. This replaces the
random 1–3 × 6–24 seeding (`HordeManager.cs:30-31`) with a rule tied to real turned people: a city with 40 turned
cannot field a 120 horde.

**Drifting.** Speed 0.35–0.8 m/s scaled by aggression, one step per 10 s tick (3.5–8 m/tick). In data the horde moves
on the **cell graph**: the adjacent cell with the highest (turned + survivor) weight within the zone, then the zone's
road-adjacent cells; no NavMesh, no per-member path. Outside a zone, straight toward the next zone centre with ±15 %
lateral jitter. Do not reuse `HordeManager.cs:326-333`: its random walk is clamped to region bounds and can never
leave a 220 m cell.

**Noise attraction.** Consume `NoiseEvent` at the horde layer (keep `NoiseManager.cs:42-56` body-level and unchanged):

| NoiseType | Radius | Weight | Note |
|---|---|---|---|
| Explosion | 220 m | 1.0 | loudest; also wakes dormant bodies in radius |
| Gunshot | 120 m | 0.7 | the everyday pull; each shot is one event |
| Crash | 90 m | 0.5 | vehicle wreck |
| Horn | 70 m | 0.4 | deliberate bait |
| Engine | 40 m | 0.2 | passing vehicle, weak |
| Generic / Voice / Work | 0 | 0 | ignored by hordes |

On a noise inside radius: `Attracted` for `clamp(20 + radius/4, 20, 60)` s, target = noise XZ snapped to the nearest
cell centre; keep the target 30 s after expiry (decay), then resume drift. Multiple noises: keep the highest
`weight / distance`, not the nearest. Attraction may pull a horde out of its zone; it then keeps `homeZoneId` and
returns after 2 minutes without noise.

**Dispersing, merging, splitting.** Disperse at `strength < 12`, or when no turned remain in the zone for 5 minutes:
release all ids, remove the record. Merge two hordes of one city within 25 m: larger absorbs smaller, ids concatenated,
strength summed. Split only on materialisation, or when a noise target pulls ≥ 30 % of a horde more than 150 m away —
the detached part becomes a new record with its own claim. Conservation: a city's horde strengths sum to ≤ its
`Turned` count.

## 5. Near the player: materialise into waves

**Hysteresis.** Materialise at **180 m** from the player, dematerialise at **260 m** held for 10 s. 180 m is inside
the existing Reduced ring of 250 m (`WorldSimulationManager.cs:30-32`) so bodies start Reduced, not Full; 260 m is
outside it, so dematerialising never fights the layer system. Never materialise into an unloaded zone.

**Waves, not one dump.** Wave size **20–40**, `min(40, max(20, ceil(strength/3)))`; at most **3 waves** alive or
queued, so **40–80 engaged** at any moment and ≤ **120** committed to one encounter. Ring: reuse Z200 exactly — radius
`clamp(20 + count × 0.075, 25, 45)` m (`z200-probe.patch:643-650`), evenly spaced points, NavMesh-sampled within 12 m
(`:251-252`), 4 spawns per frame (`:47,218-228`). Spawn outside the player's view where possible (new; the probe does
not check visibility). Every spawn asks `ZombieManager` for budget and **must not** exceed
`maxManagedZombiesHardCap = 260` (`ZombieManager.cs:69`). An encounter reserves up to 80 of the 260 and yields to the
existing ambient/nearby guarantees (8 within 70 m, `ZombieManager.cs:78-80`). Region top-ups must stop bypassing the
check (`RegionZombieMaterializer.cs:107-174` is today's escape hatch). Between waves: 20–30 s or when the live wave
falls below 30 %, whichever is first; the next wave spawns at the ring, never on the player. Target ~5 minutes at 200
total, matching the locked brief.

**Z200 measurement sets the numbers.** The probe measures per-LOD cost and engaged count for a forced ring
(`z200-probe.patch:476-524`). Its result decides the sustainable engaged count (start 80; drop to 60/40 if GPU ms
rises), whether 40 or 30 is the wave ceiling, and whether the 260 cap can be spent on one fight at all. Do not ship a
fixed number here before that run exists.

## 6. Sweeps through camps and bases

- **Camps / communities — data overrun.** A camp is Population households plus a Base Building community claim. When
  horde strength exceeds defenders × 1.5, resolve in data on the horde tick: camp loses 35–75 % of members (existing
  roll range, `SurvivorManager.cs:152`), horde loses 5–25 % (`:153`), camp marked overrun. Use the barricade precedent:
  an overrun household infects every exposed member at once (`OutbreakStep.Slice.Overrun.cs:62-70`). Communities are
  overrun in data and **never** sieged live (`population-groups-design.md:126`); zombie sieges stay player-only.
- **Player base — live, warned.** Never overrun in data. A horde entering the base claim radius becomes a **siege**:
  reuse the pure hourly rules (`SiegeSim.cs:13-85` — arrival distance, damage per raider hour weakest-first on the
  approach side, traps/towers kill raiders) and the same 64-per-city spawn/eviction discipline agreed for raids (spawn
  ring 90–150 m, never evict in combat or within 25 m; `population.md:71-73`; `base-building.md:59`). The player is
  **always warned**: a warning on `Attracted` with approach direction and ETA, then a second 60 s before arrival. If
  away/asleep, resolve hourly in data but never destroy the claim flag or the player's house.

## 7. Horde vs patrol (agreed with Faction Presence 2026-11-03; its side is docs/roaming-groups-design.md §5)

**Agreed:** one shared pure Core class, `RoamingEncounterRules` (Faction Presence writes it and its tests; Population calls
it from its data tick). Square law: A wins with probability A²/(A²+B²); the loser loses 60–100 %, the winner
30 % × B/A. Patrol strength is Faction Presence's cached `RoamingGroupRecord.Strength` (Σ RankTierRoll.Strength ÷ 100:
level-1 ≈ 0.09, a 50–60 soldier ≈ 5). Horde strength = `claimedIds.Count × zombieWeight × aggression`, with
`zombieWeight = 0.05` provisional (calibrate against squad-melee D17) and aggression 0.8–1.2 per horde. The horde keeps
its own record and its claimed ids (§2) — it is not a `RoamingGroupRecord` with a bare count. `RoamingEncounterRules`
returns casualty COUNTS per side; each caller picks which ids die, seeded (the horde layer for its claimed zombie ids,
Population for human groups). A killed-and-turned human becomes a Turned record (Population's change C), which the horde
layer may then claim with `TryClaimZombies`.
Patrol routes avoid horde zones through a zone read API the horde layer publishes. A far firearm fight emits a data noise
event (radius 800 m); hordes follow it only within **250 m**, so one fight does not pull a whole city's hordes.

The far/near split below is the agreed behaviour:

- **Far (both in data).** Compare horde `strength` to the patrol's Faction Presence group strength. One deterministic
  roll per engagement, not per member: odds = `strength / (strength + patrolStrength)`. Loser takes 10–30 % casualties,
  winner 0–10 %; horde losses are released ids, patrol losses are reported to Faction Presence. No bodies spawn. The
  exchange raises a Gunshot noise at the patrol, which can pull a second horde.
- **Near (player present).** The patrol materialises through Faction Presence's spawner, not the horde ring; the horde
  materialises its waves per §5. Combat is ordinary Unit combat; the horde layer only tracks live ids and releases
  survivors when the encounter ends. Neither layer commandeers the other's bodies.
- **Who wins the record.** If the player arrives mid-data-fight, freeze the roll, materialise both sides at current
  strengths, resolve live. Open point: may a patrol kite a horde into the player's base? Recommended yes — the
  interesting emergent case — but the base warning still fires.

## 8. Save and load

Persist in the Population save (versioned payload `PopulationSavePayload.cs:32`, city deltas `:27`): the zone table
(derived id, `dayOpened`, `sparseShare`), horde records (`hordeId, zoneId, cityOrdinal, strength, positionXZ, state,
homeZoneId, aggression, seed, lastSimTick`), claimed id lists, the `HordeMember` flags, and the encounter reservation.
Do **not** save materialised bodies, wave queues, ring positions or `ZombieManager` budget state: re-derive them on
load from `strength` and player distance, as region entities already are (`Region.cs:33-37` marks runtime buffers
`[NonSerialized]`). On load: validate per city that `sum(strength) ≤ Turned`, drop hordes whose zone is gone, release
orphaned claims, restore materialised hordes only inside the 180 m ring. Old saves without horde fields load with no
hordes, then re-form from `Turned` next tick — no migration needed.

## 9. Phasing

**H0 — data and zones (offline-testable in `Zombera.Core`).** Zone derivation, horde record, forming/merge/disperse, conservation, save round-trip; no Unity, no bodies. Retires `HordeManager`'s random seeding, random walk and its `SurvivorManager` encounter (§1) in favour of the Horde stage, so there is one horde system, not two. Tests: `zones_cover_every_named_settlement`; `dense_sparse_area_ratio_35_65` (±10 pts); `no_horde_before_outbreak`; `horde_strength_never_exceeds_turned`; `forming_uses_densest_cells_first`; `merge_preserves_total`; `disperse_below_12`; `save_round_trip_identical`; `old_save_loads_with_no_hordes`.

**H1 — drift and noise.** Cell-graph drift, noise table, attraction/decay, horde tick. Tests: `drift_stays_on_cell_graph`; `explosion_pulls_from_220_gunshot_from_120`; `generic_noise_never_attracts`; `attraction_expires_after_60s`; `highest_weight_over_distance_wins`; `returns_home_after_2min_quiet`; `drift_speed_within_0_35_0_8`.

**H2 — materialise into waves.** 180/260 hysteresis, wave queue, Z200 ring, 260 reservation, camp/base hand-off. Tests: `materialise_at_180_dematerialise_at_260`; `wave_size_20_40_three_waves`; `engaged_never_over_80`; `ring_radius_25_45_on_navmesh`; `global_cap_260_never_exceeded`; `next_wave_waits_for_30pct`; `dematerialise_returns_ids`; `no_double_claim_on_reentry`.

**H3 — camp and base sweeps.** Data camp overrun, player-base siege hand-off, warnings, patrol resolution. Tests: `camp_overrun_only_at_1_5x`; `overrun_conserves_records`; `player_base_never_data_overrun`; `warning_on_attracted_and_60s_before`; `siege_uses_hourly_steps`; `patrol_data_fight_deterministic`; `player_arrival_freezes_and_materialises`; `no_community_live_siege`.

## 10. User decisions (answered 2026-11-03, via GrandPlan; all three took the recommendation)

- Q1 siege while away: **"No live siege (Recommended)"**.
- Q2 map: **"Once scouted (Recommended)"**.
- Q3 NPC camps: **"Yes, in data (Recommended)"**.

The questions as asked:

1. **May a horde pull the player's base into a live siege while the player is away?** *Recommended: no — resolve hourly in data, never destroy the claim flag, and report it on return; "always warned" stays meaningful.*
2. **Should the player see horde zones and roaming hordes on the map, or discover them?** *Recommended: dense zones show
   as danger shading once a squad member has scouted that area, and a roaming horde appears only while it is seen or heard
   (with the base warning in §6 always firing) — so scouting matters and the map never lies.*

(Settled, not a user question: horde size is capped by turned people per city by construction, because hordes claim
real records — §2.)
3. **Do hordes overrun NPC camps, or ignore them and only threaten the player?** *Recommended: overrun NPC camps in data — it makes the dense/sparse map matter and matches the "communities are overrun in data" ruling.*
