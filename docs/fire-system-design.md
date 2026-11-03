# Fire system: design for review

Status: **decided 2026-11-03.** The user's answer to §10 was *"Accept all (Recommended)"*, so all ten recommended
answers are locked. Phase 2 (F0 offline core, then F1 in a Unity slot) has started. No live code exists yet.
Written 2026-11-03 against live `5570c0864`. The research notes come from four read-only DeepSeek runs (`pack`,
`owners-a`, `owners-b`, `notes-digest`) and are in `A:\ZomberaTemp\fire-lab\findings\`. Live `Assets` was checked
before and after the runs. Every claim below about existing code comes from those notes, which give `file:line`, and
the load-bearing ones were re-read by hand.

The ask: link the user's imported pack `Assets/Vefects/Free Fire VFX URP` to the game's systems. **The pack is the
user's, it stays untracked, and nothing in it is ever edited, moved or committed.** Everything below wraps the pack
from our own folders.

---

## 1. The short version

- **A lot of what fire needs already exists, but nothing burns yet.** There is a `campfire` build piece and cook station.
  Cook recipes need a `campfire` and consume a `fuel`-tagged item. There is a `DamageType.Fire` with a real resistance
  slot, a stealth point-light table, a `Rain01` weather value, a looping 3D SFX API and a throwable projectile path.
  What's missing is the piece in the middle: **something that is lit, burns for a while, gives light and heat, hurts,
  and goes out.** Today "lit" exists nowhere. Fuel is only a recipe input.
- **The proposal is one reusable `FireSource`**, driven by a single `FireDirector` on a low-rate tick. Each fire has a
  size tier (Small, Medium, Big, Floor), a burn clock in game time, an intensity value, and an optional damage and
  ignite zone. Its visual, its realtime light and its distance LOD run on the **VFX foundation chat's shared pool and
  budget**. Fire builds no pool or light culler of its own. Fire owns the gameplay: tiers, burning, damage, rain,
  audio, stealth light and noise, and save/load.
- **Gameplay never depends on the visual.** When the budget culls a fire's particles or takes its point light, the
  fire still burns, hurts, lights stealth and plays its audio. Stealth reads the fire's *logical* light, not a
  `Light` component.
- **GPU is the frame limiter** (24.3 ms of a 29.5 ms frame, `docs/playtest-loop.md`), so the rules are tight. Fire
  uses our own prefab variants of the pack: no particle-spawned lights, no `AudioSource`, no broken systems, **no
  heat haze by default**, and `_Simple` beyond 25 m. It allows **at most 4 fire point lights and 6 full-detail
  fires**.
- **Consumers, in build order:** campfire lighting and cooking heat, then molotov, then fire damage and burning,
  then rain, then world-dressing fires through the World Builder pipeline. Most of each consumer's change lives in
  another chat's files, so §9 lists what fire asks of each owner.

## 2. What the pack actually contains

From `findings/pack.md`, checked against the YAML.

| Family | Systems plain / `_Simple` / `_Smoke` | Audio loop (in prefab) | Notes |
|---|---|---|---|
| `VFX_Fire_01_Big` | 8 / 5 / 11 | `SFX_FireBig_L`, 15 m | `_Smoke` adds a smoke column, the far-visible landmark |
| `VFX_Fire_01_Medium` | 8 / 5 / 11 | `SFX_FireMedium_L`, 10 m | **2 systems reference materials missing from the pack** |
| `VFX_Fire_01_Small` | 8 / 5 / 9 | `SFX_FireSmall_L`, 5 m | **same 2 missing materials** |
| `VFX_Fire_Floor_01/02` | 6 / 4 / 9 | `SFX_FireSmall_L`, 5 m | ground spill: molotov pool, burning floor |

- **Every prefab spawns its own realtime light.** One particle system per prefab has the Lights module on
  (`maxLights 1`), which instantiates `Lights/VFX_Point_Light.prefab`: point, range 10, intensity 47.7, no shadows.
  The budget can't see or cap a light the particle system creates, so **our variants turn that module off** and
  take a light from the budget instead.
- **Every prefab has exactly one Heat_Haze draw.** `SH_..._Heat_Haze_01` samples the opaque texture.
  `Fire_Flames` and `Particles_Erosion` sample scene depth for depth fade.
- **Every prefab carries a play-on-awake looping `AudioSource`.** Our variants remove it, and audio goes through
  `SfxService` so the 24-voice cap and steal policy apply.
- **The Medium and Small families have two dangling material GUIDs** (`00d262aa…` on `Lights`, `e9703a91…` on
  `Sparkles Handler`). Those systems have no material. Our variants disable them. This is a pack defect, not ours to
  fix in the pack.
- `maxNumParticles` is 1000 on all 108 systems. That is a ceiling. Real alive counts follow the 25–128/s emission
  rates and 0.3–1.6 s lifetimes, so expect a few hundred particles per fire, not thousands.
- Audio: three 9.98 s mono 44.1 kHz loops, Vorbis, Decompress On Load. Textures: 16, all 256 or 512 px. They're
  cheap.

**Project URP** (`Zombera_HighQuality_URPAsset`, used by both quality levels): Forward path, per-pixel additional
lights, **per-object light limit 4**, opaque texture and depth texture **already on**, soft particles off in
QualitySettings, render scale 1. The opaque copy is already paid for by other features, so the extra cost of haze is
its own full-screen-ish transparent overdraw, not the copy.

## 3. The fire source

### 3.1 Pieces

| Piece | Kind | Job |
|---|---|---|
| `FireDef` | ScriptableObject, one per use | tier, variant set key, burn minutes per fuel unit, light radius and intensity, damage per second, ignite radius, noise radius, rain behaviour, `Sheltered` default |
| `FireTier` | enum | `Small, Medium, Big, Floor` → pack families |
| `FireState` | pure C# struct | `Igniting → Burning → Dying → Out`, plus `Intensity01`, `BurnEndGameHour`, `RainExposure01`. Unity-free and offline-testable |
| `FireSource` | MonoBehaviour on the owner (campfire root, molotov impact anchor, world-dressing anchor) | holds `FireDef` + `FireState`, registers with the director on enable, releases everything on disable |
| `FireDirector` | one scene-visible MonoBehaviour | ticks all fires, owns the burn table (§3.4) and hazard queries (§3.5). Gated to `LoadingWorld` / `Playing` / `Paused` |
| `FireSaveProvider` | `ISaveProvider` | persists free-standing fires and lit state (§3.6) |

`FireSource` is the API other chats call: `Ignite(FireDef def, float fuelUnits)`, `AddFuel(float units)`,
`Extinguish(FireOutReason reason)`, `IsLit`, `Intensity01`, plus `FireIgnited` / `FireExtinguished` events on
`CoreEventBus`. Static helpers spawn a free-standing fire: `FireDirector.SpawnAt(FireDef def, Vector3 pos, float
seconds, GameObject source)` for molotovs and burning floors.

### 3.2 Tick

There is no generic tick service. `AITickManager` accepts only `ZombieController`. So `FireDirector` runs its own
round-robin on a **0.25 s base interval**, scaled by `SimulationLod.CadenceScale(position)` (×1 / ×3 / ×8 at 45 m and
140 m), and **with no per-frame work**. Each tick it advances the burn clock in game hours. It also applies rain
(§7.6), resolves damage and ignition for fires with a zone, updates `Intensity01`, and pushes intensity to the VFX
handle, the light slot, the SFX loop volume and the stealth light. Burn clocks use absolute game-hour stamps (the
power chat's catch-up shape). A fire on an unloaded tile needs no tick: on load it computes `now ≥ BurnEndGameHour`
and goes out, or resumes.

### 3.3 Visual, light and audio

- **Visual:** a long-lived handle from the VFX foundation (§6): `Acquire(variantSetKey, pos, rot, priority)`, then
  `SetIntensity` / `Release(fadeOut)`. The foundation swaps plain, `_Simple` and off by distance under the same
  handle. Fire registers the variant sets, built from **our own prefab variants** in
  `Assets/01_Game/…/Fire/Prefabs/` (folder to be fixed at implementation). Those variants have the Lights module
  off, the `AudioSource` removed, the two dangling-material systems disabled, and the Heat_Haze system disabled
  (§8.3). New `.meta` files take real `[guid]::NewGuid().ToString('N')` GUIDs that are absent from HEAD and from the
  pack.
- **Light:** a budgeted point-light slot from the foundation with fire's priority. Range and intensity come from
  `FireDef`, with **shadows always off**, and a cheap flicker on the fire tick rather than per frame. When the slot
  is revoked, the fire stays emissive-only.
- **Audio:** `SfxService.StartLoop(cue, transform, "fire")`, then `SetLoopParams(handle, volume, pitch)` from
  intensity, then `StopLoop`. Three new `SfxCue`s (fire small, medium, big) use the pack's loops, with `MaxInstances`
  capping concurrent fire loops at **4** of the 24 voices. They need the SFX chat's approval as a mapping addition.

### 3.4 Damage, burning and ignition

- **Zone damage:** a fire with `DamagePerSecond > 0` runs `Physics.OverlapSphereNonAlloc` on its tick into a reused
  buffer, like `WeaponSystem.Firearm.Explosive` does for blast victims. It calls
  `DamageSystem.ApplyDamage(victim, dps * dt * falloff, DamageType.Fire, sourceGameObject)`. `UnitHealth` already
  scales Fire through its resistance index 4. Campfires default to **no** zone damage. Molotov pools and burning
  wrecks have one.
- **Burning status:** no damage-over-time or status system exists anywhere. Fire adds a small **burn table** inside
  `FireDirector`: unit → (remaining seconds, dps, source). A unit that stands in a zone gets 5 s of burning. The
  director ticks the table with the same `DamageSystem` call and attaches a pooled `VFX_Fire_01_Small_Simple` handle
  to the burning unit at low priority. This is a table, not a component per unit, and it is cleared on death or on
  water. If a general status-effect system is built later, the table moves into it.
- **Ignition:** `FireDef.IgniteRadius` lets a fire light other `FireSource`s, such as a molotov hitting an unlit
  campfire, and put units into the burn table. **No spread to buildings, terrain or grass in v1** (Q4).
- **Encounters:** `CombatEncounterManager` gates melee pairs, not area damage. Fire damage goes through
  `DamageSystem`, the same funnel the encounter resolution uses. When a unit leaves fire mid-encounter (§7.4), fire
  calls `CombatEncounterManager.TryDisengageUnit(unit, "fire")`.

### 3.5 Hazard queries

`FireDirector.IsInsideFire(Vector3 pos, out FireHazard hazard)` and `NearestSafePoint(Vector3 from)` read the director's
live list of fires with a zone. Squad AI uses them to step out and to reject move targets inside a fire. Long-lived
fires (campfire, wreck) get a carved `NavMeshObstacle` the way `StructureNavMeshHost.EnsureCarve` does it. Short ones
(molotov, about 15 s) carve nothing, because a carve rebuild for a 15 s fire isn't worth it, and they rely on the
query instead. No NavMesh area costs: every path solve uses `NavMesh.AllAreas` today, so adding costs would be a
change for the navmesh chat.

### 3.6 Save and load

- **Structure fires (campfire, fireplace):** lit state is `{ structureId, defId, burnEndGameHour, fuelUnits }` in
  `FireSaveProvider`, keyed by `StructureRecord.StructureId`. That keeps base-building's record format untouched.
  The other route, new fields on `StructureRecord`, is base-building's call (§9).
- **Free-standing fires** (molotov pools, burning floors): saved only if they still have more than 10 s to burn,
  with `{ defId, worldPos, burnEndGameHour }`.
- **World-dressing fires:** deterministic from the world seed, so nothing is saved except an optional
  "extinguished" set keyed by the tile and prop index.
- Load gate: the provider stages records and applies them as the owning tile streams in, the same pattern as
  `PlayerStructureSaveCache.TryGetRecords`. Expired fires are dropped on load. Offline tests cover a round trip and
  the expiry arithmetic. The saves folder is copied before any probe (see the save-list flush incident).

## 4. Campfire, fireplace and cooking heat

**Today:** `campfire` is a `BuildPieceDef` (`BuildCatalog.Stations.cs:12`, 0.8 × 0.4 × 0.8 m, 4 planks + 2 logs,
noise radius 10, station type `campfire`). `cooking_stove` is a second cook station. `CraftRules.StationSatisfied`
checks only that the **station type matches**. There is no heat flag. The `food_roast_potato` and
`food_vegetable_soup` recipes need `campfire` tier 1 plus one `fuel`-tagged item. `StructurePerceptionHost` attaches
a `StructurePointLight` to light pieces **whenever the piece exists**. So today an unlit campfire already lights
stealth. The campfire still has no model (farming-cooking's Blender kit plans it).

**Proposal:**
- A built campfire gets a `FireSource` (`FireDef` campfire: Small tier, light 6 m, no damage zone, burn 2 game
  hours per fuel unit).
- **Lighting (Q1):** a cook bill at a campfire lights it for the bill plus a 30 game-minute linger. It uses the fuel
  item the recipe already consumes, so no double charge. A player or worker "Light fire" action consumes one
  `fuel`, `mat_wood` or `mat_plank` and burns 2 game hours. An unlit campfire fails the cook gate with a new
  `CraftBlockReason.StationUnlit`, which fire reports through `IHeatSource.IsLit(stationId)`. That is a crafting
  change, asked of crafting in §9.
- The stealth light follows the fire: `StructurePointLight` registers **only while lit** (a base-building change)
  and takes its intensity from `Intensity01`.
- **Fireplace (Q2):** a new `fireplace` build piece. It is indoor and wall-snapped, uses station type `campfire` so
  the existing recipes work, burns Medium tier, and is **sheltered** (rain never reaches it). The base-building chat
  adds the row. Fire supplies the `FireDef`.
- `cooking_stove` stays a stove with no visible flame and no `FireSource` in v1. Found stoves (`FoundStationTable`)
  are unchanged.

## 5. World dressing: burning wrecks and barrels

**Today:** the StreetDressing block of `WorldBuildStageRegistry` runs `GenerateRoadMarkings → GenerateTrafficLights
→ GenerateStreetSigns → GenerateStreetLamps → GeneratePowerLines → GenerateStreetFurniture → GenerateParkedCars`.
That order is quoted from the registry, not invented. Street furniture is benches, mailboxes, hydrants and trash
cans only. **No wreck, barrel or clutter placer exists, and no wreck or barrel art exists.** Dressing is plain
GameObjects grouped into `Tile_X_Z` buckets, and `WorldTileContentStreamer` turns each bucket on or off between
1500 m and 2000 m.

**Proposal (Q8, phase F4, after the art exists):**
- Generated content gets **no fire visuals baked in**. A placer drops a lightweight `FireAnchor` (a `FireSource`
  with a world-dressing `FireDef`) on chosen props. The anchor acquires its pooled handle in `OnEnable` and
  releases it in `OnDisable`, so streaming and the foundation's distance LOD decide what is drawn. A 1500 m stream
  ring can never mean 1500 m of fire.
- Selection: a deterministic, seeded share of `CityParkedCarPlacer` cars become burnt wrecks, a fraction of those
  burning (Big, `_Smoke` near for the column), plus burning barrels (Medium) from a barrel model added to
  `CityStreetscapeConfig`. Whether that is a new stage or an option on `GenerateParkedCars` /
  `GenerateStreetFurniture` is for the World Builder owner to decide in `WorldBuildStageRegistry` (§9). **Never by
  editing `World.unity`**: the world is regenerated in the hub.
- Wreck fires burn without a fuel clock, have a damage zone, dim in rain and never go out (Q7).

## 6. VFX foundation contract (pool, budget, LOD)

Fire uses the foundation chat's pool, budget and distance LOD and builds none of its own. On 2026-11-03 the
foundation agreed to all six of fire's asks. The names below are its draft names, final once
`docs/vfx-foundation-design.md` lands and is approved. Where §3 says `Acquire` / `Release` / `SetIntensity`, read
these.

1. **Long-lived handles.** `VfxHandle VfxService.Acquire(VfxKey key, Vector3 pos, Quaternion rot, VfxPriority
   priority, IVfxGrantListener listener = null)`. `VfxHandle` is a struct (slot + generation), so a stale handle is a
   no-op. Then `Move(h, pos, rot)`, `SetScale(h, s)`, `Release(h, fadeOutSeconds)`, `IsVisible(h)` and
   `HasLight(h)`. `PlayOneShot(...)` is the separate fire-and-forget path, which fire uses only for the molotov
   break burst. Fire expresses intensity through `SetScale` plus the light.
2. **Variant sets.** One `VfxEffectDefinition` asset per key, with Near / Mid / Far prefab slots (an empty Far means
   visual off) and the LOD distances. The swap keeps the same handle, with a short crossfade. Fire registers one key
   per family from our variants, e.g. `Fire_01_Medium`: near plain, mid `_Simple`, far none. The §8.2 bands become
   those assets' distances.
3. **Priorities.** `VfxPriority { Critical, PlayerBase, ActiveCombat, Ambient, WorldDressing }`, and a squeeze
   culls from the bottom up. Fire maps campfire and fireplace → `PlayerBase`, molotov and burning units →
   `ActiveCombat`, and wrecks and barrels → `WorldDressing`. A cull only hides the visual, and
   `IVfxGrantListener.OnVfxGrantChanged(VfxHandle h, VfxGrant grant)` (flags `Visual`, `Light`) reports it.
   `FireSource` implements the listener, and its gameplay keeps running.
4. **Lights.** `VfxService.RequestLight(h, VfxPriority)`. The budget grants or revokes through the same callback,
   under a global point-light cap. When revoked, the fire is emissive-only. Stealth reads fire's logical value.
5. **Heat haze.** `VfxQualityState.HeatHazeEnabled` (Zombera.Core), global, default off, owned by the foundation (landed d929343f7).
6. **Tick.** The foundation's LOD and budget run on its own ~0.25 s round-robin with no per-frame scan. Fire pushes
   state on its 0.25 s tick.

Audio loops stay out of the VFX budget and go through `SfxService` (§3.3).

## 7. Who uses it

### 7.1 Base building and cooking
See §4.

### 7.2 World dressing
See §5.

### 7.3 Molotov and incendiary (weapons and throwing)
**Today:** `WeaponCategory.Throwable` exists. `WeaponSystem.ThrowAt` spawns a pooled `Projectile` and calls
`InitializeArc`. `Projectile.HandleImpact` applies `DamageType.Ranged`. **There is no impact policy, no incendiary
flag, no molotov item** (only a UI placeholder string), and no ignition item (lighter or matches). The weapons chat
says throwables are not theirs.
**Proposal (Q9):** a projectile impact policy hook. When an incendiary projectile hits anything, it calls
`FireDirector.SpawnAt(molotovDef, point, 15 s, thrower)` instead of applying Ranged damage. That spawns a Floor tier
fire with a 3 m zone at 10 Fire damage per second, puts units into the burn table, and publishes a glass-break
`NoiseEvent` (20 m). Add an `ItemDefinition` `molotov` and a recipe (`mat_fuel` + bottle + cloth, no station).
**Owner (GrandPlan, 2026-11-03):** fire owns a minimal throw-and-impact hook for v1, inside fire's own files. A
general throwables owner comes later and may absorb it.

### 7.4 Zombies and units: fire damage and fleeing
**Today:** `ZombieStateMachine` has no flee or avoid state. Squad units have no hazard avoidance, only `Passive`
stance and the out-of-ammo `RetreatStandoff`.
**Proposal (Q3):**
- **Zombies don't flee.** They walk through fire, take damage, catch fire and keep coming. A burning zombie dies in
  about 10 s at default numbers. That is cheap and readable, and a molotov becomes a crowd tool.
- **Squad units step out.** On the fire tick, a squad unit found inside a hazard gets one step-out move to
  `NearestSafePoint` (disengaging any encounter). Move orders and job targets inside a fire are refused. The
  directly controlled unit is never moved for the player.
- Animals flee fire; that is the wildlife chat's behaviour, and it reads the same hazard query.

### 7.5 Stealth: light and noise
- **Light:** while lit, a fire registers `PerceptionService.RegisterPointLight(id, pos, radius, intensity01)` from
  its `FireDef` and intensity, and unregisters when out. This is logical light, independent of the realtime-light
  budget. The stealth table holds 64. Fire keeps under 16 entries by registering only fires within the near
  simulation ring plus every lit base fire.
- **Noise:** `NoiseType` is append-only and stealth assigns its members. Fire asks stealth for `NoiseType.Fire`.
  Ignition publishes once (Small 4 m, Medium 6 m, Big 10 m), and Big fires republish every 5 s while the near ring
  holds a zombie. Molotov breakage uses the existing glass-break radius. SFX plays nothing on fire noise events
  (the double-play rule).

### 7.6 Weather: rain dims or puts out fire
**Today:** `GameEnvironment.Rain01` (0–1) and `WeatherChanged`. There is no wetness model.
**Proposal (Q7):** fire keeps its own `RainExposure01` per fire. Each tick, an unsheltered fire adds
`Rain01 * dt / douseGameMinutes`, and the value decays at four times that rate when dry. Intensity falls with
`1 − 0.5 · Rain01` from the first drop. Outdoor campfires and molotovs go out when exposure reaches 1 (about 10 game
minutes of heavy rain). Fireplaces and fires under a roof are immune. A fire is sheltered by its `FireDef`, or by
one upward raycast at ignition. World wreck fires dim but never go out.

## 8. GPU budget

### 8.1 Starting point
Built player: **24.3 ms GPU of a 29.5 ms frame**, and the main thread is not the limiter. Every fire costs
transparent overdraw (flames, smoke, haze) and, if it has a realtime light, per-pixel lighting on everything inside
10 m. With Forward and a per-object limit of 4, a fifth light near the same renderers is dropped anyway, so a fifth
fire light buys nothing.

### 8.2 Variants by distance (proposed bands, applied by the foundation's LOD)

| Distance | Small / Medium / Floor | Big | Big wreck (`_Smoke` family) |
|---|---|---|---|
| ≤ 25 m | plain (ash and sparkles) | plain | `_Smoke` |
| 25–60 m | `_Simple` | `_Simple` | `_Simple` + smoke column only if the foundation can keep one system |
| 60–150 m | off (light and audio keep logical state) | `_Simple` | `_Simple` |
| > 150 m | off | off | off (fog at 120–300 m hides it anyway) |

`_Smoke` is used only for Big world fires near the camera, never for campfires (11 systems for a campfire is waste).

### 8.3 Heat_Haze (Q5)
**Off everywhere in v1.** Every pack prefab has one haze draw: a screen-space transparent quad that samples the
opaque texture, hitting the most expensive pixels (near camera, overdraw-stacked). The foundation's global switch
can later allow it **near only (≤ 15 m), Big fires only, at most 2 at once, High quality only**, if a measured
`gpuMs` delta says it is affordable.

### 8.4 Caps (Q6)

| Resource | Cap | Note |
|---|---|---|
| Fire realtime point lights | **4** | matches the per-object limit and `maxConcurrentMuzzleLights` 4; shadows off; budget slots from the foundation |
| Full-detail fires (plain or `_Smoke`) | **6** | the rest drop to `_Simple` |
| Visible fires (any variant) | **12** | the rest are culled to logical-only |
| Fire audio loops | **4** | `SfxCue.MaxInstances`, out of 24 voices |
| Stealth light entries from fire | **16** | out of the 64-entry table |
| Burning-unit attached VFX | **6** | lowest priority class |

### 8.5 How the budget is proven
These are proposed numbers, not measurements. Before the caps are signed off: in a built player with vsync off
(`docs/playtest-loop.md` rules), compare `gpuMs` for a baseline, 4 near fires and 12 mixed-distance fires, then
probe with `-zomberaProbe=halfres` to see fill cost. **Acceptance: 4 near fires add ≤ 1.0 ms `gpuMs`, and 12 mixed
fires add ≤ 2.0 ms.** If they don't, the bands in §8.2 tighten before the caps change.

## 9. Asks of other chats (through GrandPlan)

| Owner | Ask |
|---|---|
| VFX foundation | §6 contract agreed 2026-11-03 (draft names); fire adapts once `docs/vfx-foundation-design.md` is approved |
| Base building | `fireplace` row; `StructurePointLight` registers only while lit (driven by `FireSource`); confirm lit state in `FireSaveProvider` rather than `StructureRecord` |
| Crafting / farming-cooking | `CraftBlockReason.StationUnlit` via `IHeatSource.IsLit(stationId)`; cook bill lights the campfire using its own fuel input; campfire model from the Blender kit |
| Stealth | `NoiseType.Fire` appended; confirm the 16-entry share of the light table |
| (none) | molotov throw-and-impact hook: fire owns it in v1, in fire's own files (GrandPlan 2026-11-03) |
| Squad AI / navmesh | step-out move and move-target rejection via `FireDirector.IsInsideFire` |
| SFX | three fire loop cues as a mapping addition |
| World Lab (parked until art) | where burning-wreck and barrel selection sits in `WorldBuildStageRegistry`; wreck and barrel art (prop chat) |
| Wildlife | animals read the hazard query and flee |

## 10. Decisions (user, 2026-11-03: "Accept all (Recommended)")

Each *Rec* below is now the decision.

1. **How does a campfire get lit?** *Rec:* both. A cook bill auto-lights it using the fuel the recipe already
   takes, and a "Light fire" action burns one fuel, log or plank for 2 game hours. An unlit campfire can't cook.
2. **Add a fireplace build piece?** *Rec:* yes. It is indoor, wall-snapped, counts as a `campfire` cook station,
   and rain never reaches it.
3. **Do zombies flee fire?** *Rec:* no. They walk through, catch fire, keep coming and die in about 10 s. Squad
   units step out of fire and avoid it, and animals flee.
4. **Can fire spread to buildings, grass or terrain?** *Rec:* not in v1. Only fire to fire (a molotov lights a
   campfire) and fire to unit (burning).
5. **Allow Heat_Haze?** *Rec:* off everywhere in v1. Revisit near-only, Big-only, max 2 after a measured `gpuMs`
   test.
6. **Caps?** *Rec:* 4 fire point lights (no shadows), 6 full-detail fires, 12 visible, 4 fire audio loops.
7. **Rain?** *Rec:* rain dims every fire from the first drop. Outdoor campfires and molotovs go out after about 10
   game minutes of heavy rain. Fireplaces and roofed fires are immune. World wreck fires dim but never go out.
8. **Burning wrecks and barrels in the world: how common, and when?** *Rec:* later (phase F4, after the wreck and
   barrel art exists), rare: about 5% of parked cars as burnt wrecks, a third of those burning, plus occasional
   barrels.
9. **Molotov: craftable, loot, or both?** *Rec:* both. Craftable with no station (fuel, bottle, cloth) and rare
   loot. It makes a 3 m fire for 15 s at 10 damage per second, plus 5 s of burning.
10. **Does fire hurt your own squad?** *Rec:* yes, fire is fire. AI squadmates step out and avoid it, so only
    misplaced throws or player-driven units get hurt.

## 11. Phases

| Phase | Content | Where |
|---|---|---|
| F0 | `FireState`, burn and rain arithmetic, burn table, save codec, hazard query: pure C# with NUnit | offline lab `A:\ZomberaTemp\fire-lab` |
| F1 | our prefab variants, `FireSource`, `FireDirector` on the foundation API, SFX loops, stealth light | one Unity Queue slot after F0 is green offline |
| F2 | campfire lighting and cooking gate, fireplace | with base-building and crafting |
| F3 | molotov, burning, squad step-out | after the throwables owner is settled |
| F4 | world-dressing fires through the pipeline | after the art; World Builder owner |
| F5 | `gpuMs` budget run (§8.5) | built player, Unity Queue slot |

## 12. Agreed seams (2026-11-03, replies to §9)

| Owner | Agreed |
|---|---|
| VFX foundation | §6 names (draft until `docs/vfx-foundation-design.md` is approved) |
| Stealth | `NoiseType.Fire = 9`, added by fire as the last member with an explicit value (8 is Crafting's `Trap`); heard as generic noise. Up to 16 light entries, id = the fire component's `GetInstanceID()`, unregistered when out and in `OnDisable` / `OnDestroy` |
| Base building | `fireplace` row (piece id literal `"fireplace"`, station type `StationCampfire`, `SnapKind.HouseFace`, `mat_stone`, light rule beside the campfire's). `StructurePointLight.SetLit(bool lit, float intensity01)` with a needs-lit flag for campfire and fireplace only. **Fire calls building**, never the reverse, and `FireSource` re-pushes `SetLit` from `OnEnable`, because roots are rebuilt on stream-in and proxy swaps. **Structure fires register no stealth light of their own.** `FireSource` also implements `Zombera.Building.IStructureLitSource { IsLit; Intensity01 }` for pull. Fire makes placeholder `campfire.prefab` and `fireplace.prefab` in `Assets/02_Shared/Prefabs/Building/Building_Player_Pieces/` in its slot; building adds the catalog rows after. `FireSaveProvider` keyed by `StructureId`, dropping entries whose record is gone or `Broken` |
| Crafting | `IStationFire { bool IsBurning(string stationId); bool IsFuel(string itemId); void LightForCraft(string stationId, string recipeId, float workGameMinutes); }` on the optional `CraftingService.StationFire` (null means always burning). `StationTypes.NeedsFire` covers `campfire` only. `CraftBlockReason.StationUnlit` unless the recipe carries fuel. Fire lights for work + 30 game minutes and charges nothing. Crafting skips campfire in `StationLitTracker`. Lands after crafting's C4–C6 |
| SFX | SFX creates `Fire.Small/Medium/Big` cues (SFX bus, 30 m, MaxInstances 4 per cue). Fire caps 4 loops in total itself (nearest four), treats a 0 handle as "no loop now" and retries only on a band change, passes intensity × cue volume to `SetLoopParams`, and holds `[SerializeField] SfxCue` fields wired after SFX's commit |
