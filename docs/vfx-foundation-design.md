# VFX foundation and in-house effects: design

Status: **design, 2026-11-03.** Nothing is built yet. Open questions are in §8 and have been sent to GrandPlan.
Owner: the VFX chat. Research (read-only DeepSeek runs against live `A:\Zombera` @ `5570c0864`) is in
`A:\ZomberaTemp\vfx-lab\research\r1.md` (pools, weapons, melee, events), `r2.md` (surfaces, footsteps, vehicles,
building, water, weather) and `r3.md` (RTS, zombies, perf, offline test pattern). File references below come from
those notes; re-check the line numbers before editing, because live moves fast.

## 0. Summary

- **One service, `VfxService`**, owns every non-UI effect: a pooled spawner, a global and per-category budget,
  distance LOD, a surface lookup and a provider registry. Callers use `PlayImpact`, `PlayOneShot`, or `Acquire` for
  long-lived effects (a fire, a wheel dust emitter).
- **Contracts go in `Zombera.Core`** (`00_Framework/Core/Vfx/`), so weapons (`Zombera.Gameplay`), building and
  vehicles (`Zombera.World`) and fire can call it without asmdef changes. The runtime lives in a new **`Zombera.Vfx`**
  assembly, which registers itself behind the Core facade.
- **Packs are data providers.** A provider is a ScriptableObject that maps our effect keys to a pack's prefabs. A
  missing pack means missing prefab references, and resolution falls back to the next provider and in the end to our
  own effect. No pack's code is ever referenced by game code; gore adapters are define-gated (§5.3).
- **Explosions v1 = Vefects Explosions** (imported; 66 Shuriken prefabs, 11 WAVs); lightning = Vefects Zap; the
  DAVFX 6D seam is kept; muzzle stays on `WeaponVfxPool` (§6).
- **The GPU is the limiter** (24.3 of 29.5 ms, §2). VFX gets **1.5 ms steady and 2.5 ms during a spike** at
  1080p, split by category, and enforced by counts, overdraw classes and LOD. A built-player slot measures it.
- **Today:** the only first-party pools are `WeaponVfxPool` (procedural quads: muzzle, tracer, dust, blood) and
  `CasingFlightPool`. There are **0 first-party particle prefabs** under `01_Game`/`02_Shared`; the explosion hook
  (`explosionVfxPrefab`) is `Instantiate`/`Destroy` and unassigned; no game code uses decals, although URP's
  `DecalRendererFeature` (DBuffer) is active.

## 1. What exists (from research)

| Area | Today | Source |
|---|---|---|
| Weapon VFX | `WeaponVfxPool.Shared`: lazy static singleton, DDOL root, `ObjectPool` per kind (prewarm 6/8/8/8, max 64), procedural quads + `LineRenderer`, muzzle lights capped at 4. Items count their own life in `Update`. Takes only point/normal/onUnit | `05_Combat/Weapons_System/Firearms/Vfx/WeaponVfxPool.cs` |
| Hit data | `ResolvePelletHit` holds the full `RaycastHit` + collider + `IDamageable` victim. VFX plays **before** damage | `WeaponSystem.Firearm.PlanEdgeBlocker.cs:51-94`, `.Shot.cs:122-129` |
| Explosions | `PlayBlastVfx`: pooled dust + `Instantiate(explosionVfxPrefab)`, prefab null everywhere | `WeaponSystem.Firearm.Explosive.cs:321-331` |
| Casings | `CasingFlightPool`: 64 analytic flight slots, `CasingLandedEvent` for SFX | `Firearms/Core/CasingFlightPool.cs` |
| Melee | Block/parry/break via `MeleeDefenseRules`; `UnitBlockedHitEvent{Defender,Attacker,Position,DamageAfterBlock,Parried}`; `MeleeClass{Blade,Blunt,Improvised,Unarmed,Lance}`; no hit point on `CombatTickResolvedEvent` | `CombatEncounterManager.Melee.cs`, `DirectControlEvents.cs` |
| Event bus | `CoreEventBus` is **not allocation-free**: about 3 `Delegate[]` per publish (`GetInvocationList`) | `00_Framework/Core/Events/CoreEventBus.cs:167,196,198` |
| Surfaces | Only `SfxSurface{Concrete,Dirt,Wood}`: terrain → Dirt, house interior → Wood, else Concrete. No PhysicsMaterials anywhere. Terrain palette: 32 named layers (`WorldSurfacePalette`) | `Audio/Bridges/SfxSurfaceClassifier.cs`, `WorldBuilder/Profiles/WorldSurfacePalette.cs:34-65` |
| Footsteps | Procedural in `SfxFootstepTracker` (20 Hz poll, stride 0.75/0.6 m, one down-ray per step). Horses: a looping clip by speed. No animation events | `SfxFootstepTracker.cs`, `Riding/HorseAudio.cs` |
| Vehicles | Kinematic, four-point ground sample, `BoxCastNonAlloc` collision, `VehicleHitEvent`. No WheelCollider, no skid event | `Vehicles/DrivableVehicle.*.cs` |
| Building | `PlacementConfirmed` (before the build); `StructureLifecycle.Placed` (on completion **and** on save/tile load); `StructureHealth.Destroyed`; work tick 1/s/builder (noise only). Crafting has no work events | `Building/**`, `07_Building/**` |
| Water | `ZomberaWater.shader`: no rain/ripple/wetness inputs. `IWorldWaterVolumeQuery.TrySample/SampleSurfaceHeight` via `WorldWaterQueryRegistry.ResolveActive()`. Units don't know they're in water (horses do, via `HorseWaterQuery`) | `02_World/Water/**` |
| Weather | `GameEnvironment.Rain01` (static) is the gameplay rain value; Enviro's rain is never read back | `Core/Environment/GameEnvironment.cs:23` |
| RTS | Selection = emission tint (`UnitSelectionVisual`, indicator root never authored); move ghosts = capsule primitives; no attack marker; **no skill level-up event** | `01_Core/RTS/**`, `UnitStats.Skills.cs:229-244` |
| Zombies | UMA baked twins on `UMASRP_CutoutDiffuseNormalMetallic` (shared materials, no MPB); no infected tint | `ZombieSpawner*.cs`, `00_Inbox/Characters/UmaZombies/Twins` |
| Gore packs | KriptoFX and Pampel Gore Simulator on disk under `Assets/03_ThirdParty/` (gitignored, untracked, no defines, no references). Owned by the squad-melee design §10 (D12–D16) | `docs/squad-melee-design.md` |
| URP | Opaque + depth textures on, MSAA off, render scale 1, 4 additional lights per object, decals DBuffer (`technique: 1`) | `Assets/Settings/Zombera_HighQuality_*.asset` |
| Packages | URP 17.3.0, Shader Graph 17.3.0, **no VFX Graph** | `Packages/manifest.json` |

## 2. GPU budget

Measured (`docs/playtest-loop.md:188-193`, dev build `20260930-134451`, 1920×1080): **gpuMs 24.3 on a 29.5 ms
uncapped frame**; CPU main thread ~13 ms busy. VFX may not push the GPU past the frame: the cap is set so that, in
the worst normal case, VFX costs no more than the margin we can claw back elsewhere.

**Totals: steady ≤ 1.5 ms GPU; spike (explosion, ≤ 1.5 s) ≤ 2.5 ms; ≤ 64 active particle systems; ≤ 6 VFX point
lights (URP's per-object limit is 4, so lights also keep ≥ 6 m apart).** These are budgets to be proven, not
measurements (§7.3 says how).

Overdraw is counted in **screen-fills**: the sum of each effect's estimated on-screen quad area × its layer count,
divided by the screen area. Each `VfxEffectDefinition` declares an overdraw class (`Tiny` 0.002, `Small` 0.01,
`Medium` 0.05, `Large` 0.2, `Huge` 0.6 screen-fills at 10 m, scaled by 1/d² with a floor) and the budget sums them
on its tick.

| Category | Max active | Max new / frame | Overdraw cap (screen-fills) | GPU budget | Notes |
|---|---:|---:|---:|---:|---|
| `Impact` (bullet, melee, blocked spark) | 32 | 12 | 0.3 | 0.25 ms | One per shot per surface; shotgun pellets collapse to ≤ 3 |
| `Weapon` (muzzle, tracer, smoke, casings) | 24 | 8 | 0.2 | 0.15 ms | Casings: one mesh-particle system per caliber, instanced |
| `Blood` (squad-melee's art) | 24 + 64 decals | 6 | 0.2 | 0.2 ms | Gated by `BloodAndGore` |
| `Decal` (holes, scorch, footprints) | 96 ring | 12 | n/a | 0.15 ms | DBuffer; oldest recycled; fade past 40 m |
| `Movement` (foot, hoof, wheel) | 24 | 6 | 0.15 | 0.1 ms | Near band only (≤ 25 m) |
| `Fire` (fire chat) | 12 visible, 4 near-full | 2 | 0.5 | 0.4 ms | Priority classes from fire (§5.2) |
| `Explosion` | 2 full + 4 simple | 2 | 1.2 (spike) | 1.0 ms spike | One large explosion in Near at a time (§6.1) |
| `Building` (puff, sawdust, sparks, debris) | 12 | 3 | 0.2 | 0.1 ms | |
| `Ambient` (motes, flies, steam, embers, columns) | 20 | 2 | 0.2 | 0.15 ms | Off at low quality |
| `Water` (splash particles; shader ripples) | 8 + 16 ripple sources | 4 | 0.1 | 0.1 ms + shader | Ripple cost is inside the water pass |
| `Rts` (rings, markers, level-up) | 40 decals + 4 pulses | 8 | 0.05 | 0.1 ms | Never culled by priority; only by count |

The rows sum to more than 1.5 ms because they never peak together. The budget enforces the total as well as each
category, and a squeeze drops the lowest `VfxPriority` first (§3.3).

Global rules that hold the overdraw down: soft particles only where they show (the depth texture is already on);
no full-screen distortion (heat haze off by default, global switch `VfxSettings.HeatHazeEnabled`); flipbooks capped
at 2048² per sheet; additive or premultiplied blending in one material per effect family so the SRP batcher and
GPU instancing hold; `ParticleSystemRenderer.maxParticleSize` ≤ 0.5 screen; LOD drops to `_Simple` well before
an effect fills the screen.

## 3. Foundation

### 3.1 Layout

```
Assets/01_Game/00_Framework/Core/Vfx/          (assembly Zombera.Core: contracts only, no MonoBehaviour)
  VfxService.cs        static facade: forwards to the registered IVfxBackend, no-ops when none is registered
  VfxHandle.cs         struct { int Slot; int Generation; } stale handles are no-ops
  VfxKey.cs            struct { int Id; } resolved once from a string id ("impact.bullet.concrete")
  VfxPriority.cs       Critical, PlayerBase, ActiveCombat, Ambient, WorldDressing
  VfxCategory.cs       Impact, Weapon, Blood, Decal, Movement, Fire, Explosion, Building, Ambient, Water, Rts
  VfxGrant.cs          [Flags] None, Visual, Light
  IVfxGrantListener.cs void OnVfxGrantChanged(VfxHandle handle, VfxGrant grant)
  SurfaceKind.cs       §3.5
  ImpactClass.cs       Bullet, Pellet, Blade, Blunt, Blocked, Parried, Explosion, VehicleScrape, Footstep,
                       Hoof, Wheel, Splash, Placement, Destruction
  VfxImpact.cs         readonly struct request (§3.2)
  IVfxBackend.cs, IImpactSoundSink.cs, IVfxWaterProbe.cs, VfxQualityState.cs (gore level, quality tier)
  IFootstepListener.cs void OnFootstep(Vector3 position, Collider ground, bool zombie); ground may be null.
                       VfxService.FootstepListener is what SFX's tracker reads (once per resolve). In Core, so
                       Zombera.Audio.Bridges needs no Zombera.Vfx reference; Zombera.Vfx never references Audio
  SurfaceMarker.cs     MonoBehaviour { SurfaceKind kind } (in Core so building/vehicles add it without a Vfx ref)
  SurfaceKinds.cs      FromMaterialClass: Wood→Wood, ScrapMetal/SheetMetal→Metal, ConcreteBrick→Concrete

Assets/01_Game/00_Framework/Vfx/               (new assembly Zombera.Vfx: refs Zombera.Core, URP Runtime, RP Core,
  Zombera.Vfx.asmdef                            Zombera.World.Water; nothing references it except bootstrap)
  VfxDirector.cs (+ .Tick, .Spawn, .Handles, .Lights partials)
  Pool/      VfxPool.cs, VfxInstance.cs, VfxExpiryQueue.cs
  Budget/    VfxBudget.cs, VfxCategoryCaps.cs, OverdrawClass.cs
  Lod/       VfxLodPolicy.cs, VfxLodBand.cs
  Surfaces/  SurfaceResolver.cs, ColliderSurfaceCache.cs, TerrainSurfaceCache.cs, VfxSurfaceTable.cs
             (Zombera.Vfx never references Zombera.World, Zombera.Gameplay or building assemblies: callers
             only see the Core contracts, so there is no cycle)
  Impacts/   SurfaceImpactTable.cs, DecalRing.cs
  Providers/ VfxProviderRegistry.cs, VfxPackProvider.cs, VfxEffectDefinition.cs, InHouseProvider.cs
  Water/     WaterProbeAdapter.cs, RippleSourceBuffer.cs
  Resources/VfxSettings.asset (caps, LOD bands, provider order, tables)
Assets/Editor/Vfx/                              recipes that generate the in-house prefabs/materials/textures
tools/offline-vfx/                              NUnit tests for the pure core (§7)
```

Pure logic (budget admission and eviction, LOD band and hysteresis, handle table, expiry queue, surface tables,
provider resolution, decal and ripple rings) lives in plain classes with no `MonoBehaviour`, so the offline lab
tests it without Unity. The director is the thin Unity shell around it. Each file stays under 500 lines and each
method under complexity 15, following the partial-class pattern in AGENTS.md §2.

### 3.2 API

```csharp
// Fire-and-forget. Returns false when culled (budget, LOD, off-screen) or when no backend is registered.
bool VfxService.PlayImpact(in VfxImpact impact);
bool VfxService.PlayOneShot(VfxKey key, Vector3 position, Quaternion rotation, VfxPriority priority, float scale = 1f);

// Long-lived (fire, wheel dust, hoof dust, vent steam, flies, rings).
VfxHandle VfxService.Acquire(VfxKey key, Vector3 position, Quaternion rotation, VfxPriority priority,
                             IVfxGrantListener listener = null);
void VfxService.Move(VfxHandle h, Vector3 position, Quaternion rotation);
void VfxService.SetScale(VfxHandle h, float scale);
void VfxService.SetRate(VfxHandle h, float rate01);          // emitters driven by speed (wheels, hooves)
void VfxService.Release(VfxHandle h, float fadeOutSeconds = 0.5f);
bool VfxService.IsVisible(VfxHandle h);
bool VfxService.RequestLight(VfxHandle h, VfxPriority priority);   // grant/revoke via the listener
bool VfxService.HasLight(VfxHandle h);
VfxKey VfxService.Key(string id);                             // resolve once in Awake; cache the struct

public readonly struct VfxImpact {
    public readonly Vector3 Point, Normal;
    public readonly Collider Collider;        // may be null (melee contact, footstep from a known surface)
    public readonly SurfaceKind Surface;      // Unknown = resolve from Collider/Point
    public readonly ImpactClass Class;
    public readonly float Strength01;         // damage/speed → scale and particle count
    public readonly VfxPriority Priority;
}
```

- `PlayImpact` resolves the surface (§3.5), looks up `SurfaceImpactTable[surface, class]` → effect key, decal key,
  sound cue, then spawns the effect, writes the decal and hands the cue to the registered `IImpactSoundSink` (the SFX
  bridge implements it; see Q3). One call does all three, so callers never pick effects themselves.
- **No per-frame allocation:** requests are structs, handles are structs, listeners are interfaces (no delegates
  or closures), and keys are ints. Pools are pre-warmed from each definition's `prewarm` count; growth is allowed up
  to its `max` and logged once.
- **No `CoreEventBus` on the hot path.** The bus allocates about three arrays per publish (r1 §3), so systems call
  `VfxService` directly. VFX still listens to a few low-rate events (`UnitBlockedHitEvent`, `UnitDeathEvent`,
  `VehicleHitEvent`) where the owner doesn't call it.
- **World gate:** `VfxService` no-ops unless `WorldSessionGate.IsAllowed`. Core can't see `Zombera.Vfx`, so the
  runtime registers a backend factory with `VfxService` from a `[RuntimeInitializeOnLoadMethod]` (statics reset at
  `SubsystemRegistration` for domain-reload-off, as `WeaponVfxPool` does). The facade calls the factory on the
  first use in a world session, and it creates the director (Q2): idempotent, logs once, and clears every pool on
  world-session end.

### 3.3 Pool and budget

- One `VfxPool` per resolved prefab (near, mid and far variants are separate pools). Instances are deactivated
  GameObjects under one DDOL root, `ParticleSystem.Stop(true, StopEmittingAndClear)` on return, and
  `Play()` on reuse. `Simulate`/`Clear` are called only on spawn and release, never per frame.
- One-shot lifetime is computed once per prefab at prewarm (max of `main.duration + startLifetime.constantMax`
  across child systems) and pushed onto `VfxExpiryQueue`, a binary heap keyed by end time. The director pops expired
  entries in its `LateUpdate`, so **no per-instance `Update`** (unlike `WeaponVfxPooledItem` today).
- `VfxBudget.TryAdmit(category, priority, overdraw)`:
  1. Global or category count/overdraw/new-per-frame below cap → admit.
  2. Else evict the **lowest-priority, oldest one-shot** of that category if it ranks ≤ the request; else reject.
  3. Long-lived handles are never evicted by a one-shot. On the budget tick their visuals are culled from the
     bottom up (`WorldDressing` first, `Critical` never), and the listener gets `OnVfxGrantChanged`. Gameplay keeps
     running off the handle (fire damage, stealth light value).
- **Lights:** `RequestLight` puts the handle in a light queue ordered by priority, then by camera distance. On
  each budget tick the top 6 hold lights; others are revoked (emissive-only). Muzzle flashes use a separate 2-slot
  flash pool with a 60 ms life, so gunfire never steals a fire's light.
- **Off-screen:** one-shots outside the camera frustum (planes cached once per frame via
  `GeometryUtility.CalculateFrustumPlanes(camera, planes)`) with priority below `ActiveCombat` are rejected. Decals
  are still written.

### 3.4 Distance LOD

- Each `VfxEffectDefinition` has bands: **Near** (full prefab), **Mid** (`_Simple` variant), **Far** (impostor
  or none), and **Cull**. Defaults: Near < 25 m, Mid < 60 m, Far < 150 m, Cull beyond. Per definition overrides are
  allowed (smoke columns are Far-only; impacts cull past 60 m).
- Distance = camera position to effect, so RTS zoom-out downgrades as it should. One-shots pick a band at spawn.
- Long-lived handles are re-banded on the director tick: **0.25 s round-robin, ≤ 32 handles per tick**, with a
  10 % hysteresis so effects don't flicker at the edge. A band change swaps the instance under the same handle,
  with a 0.3 s crossfade (old instance stops emitting, new one starts).
- The quality tier (`GameSettings.QualityLevel`, pushed into `VfxQualityState` by UI) scales the bands (×0.6 on
  low) and turns `Ambient` off at the lowest tier.

### 3.5 Surface lookup

```csharp
public enum SurfaceKind : byte { Unknown = 0, Concrete = 1, Brick = 2, Plaster = 3, Metal = 4, Wood = 5,
    Dirt = 6, Grass = 7, Sand = 8, Water = 9, Glass = 10, Flesh = 11, Zombie = 12, Mud = 13, Snow = 14 }
```

Values are explicit and append-only, because tables serialize them. `Mud` and `Snow` are added (Q14): the terrain
palette has `SwampMud`, `Snow`, `Ice`, `FrozenLake`, and movement needs mud.

`SurfaceResolver.Resolve(in VfxImpact)` stops at the first that answers:

1. `impact.Surface != Unknown`. Callers that know set it: a victim's `IDamageable` → Flesh or Zombie, melee on a
   unit, a footstep on a known water sample.
2. **Water probe:** when the point lies under a water surface (`IVfxWaterProbe`, backed by
   `IWorldWaterVolumeQuery.TrySample`; one call, only for bullet and splash classes), the result is Water at the
   surface height.
3. **`SurfaceMarker` component** on the collider or its parents. Looked up once per collider and cached in
   `ColliderSurfaceCache` (`Dictionary<int, SurfaceKind>` by instance id, cap 4096, cleared on tile unload and
   session end). This is how building pieces (from `MaterialClass`), city props and vehicles get their kind.
4. `Collider.sharedMaterial` name → `VfxSurfaceTable.physicsMaterials`. None exist today; the seam is there for later.
5. **`TerrainCollider`** → `TerrainSurfaceCache`: a per-terrain **byte map of the dominant layer**, built lazily on
   the first query from `GetAlphamaps` in 64×64 blocks (one allocation per block per terrain, never per hit) at half
   alphamap resolution, and dropped on tile unload. The layer index → kind mapping is built from each
   `TerrainLayer.name` against `VfxSurfaceTable.terrainLayerRules` (substring rules: `Grass`/`Meadow`/`Jungle` →
   Grass; `Sand`/`Desert` → Sand; `Dirt`/`ForestFloor`/`BlackDirt` → Dirt; `SwampMud` → Mud;
   `Asphalt`/`Concrete` → Concrete; `Cliff`/`Rock`/`Lava` → Concrete (stone); `Snow`/`Ice`/`Frozen` → Snow). Rain
   promotes Dirt/Grass to Mud when `GameEnvironment.Rain01 > 0.35`.
6. Unity layer → kind (`VfxSurfaceTable.layerDefaults`; layer 4 `Water` → Water).
7. `VfxSurfaceTable.fallback` (Concrete).

City buildings get **no prefab edit** (World Lab, 2026-11-03: `Buildings_Modular_Complete` is generated output that
bakes rewrite and the slot kit rolls back). Instead, step 3 has a sub-step **3b**: when a collider has no
`SurfaceMarker`, the resolver takes the first `Renderer` on it or its parent (once per collider), matches its
`sharedMaterial.name` against `VfxSurfaceTable.materialNameRules` (substring: `Brick` → Brick, `Plaster`/`Stucco`/
`Drywall` → Plaster, `Concrete`/`Cement`/`Stone` → Concrete, `Metal`/`Steel`/`Iron`/`Tin`/`Car`/`Paint`/`Chrome`/`Vehicle` → Metal, `Glass`/`Window`
→ Glass, `Wood`/`Plank`/`Timber` → Wood; no `SurfaceMarker` on car prefabs either, as agreed with traffic and vehicles) and caches the result in `ColliderSurfaceCache`. The cost is one lookup per
collider per session, never per hit.

`SurfaceImpactTable` (ScriptableObject) is a dense `[SurfaceKind × ImpactClass]` array of
`{ VfxKey effect; VfxKey decal; string sfxCue; float scale; }`, resolved to ints at load. Defaults:

| Surface | Bullet effect | Decal | Melee blunt / blocked | Footstep / hoof / wheel |
|---|---|---|---|---|
| Concrete, Brick, Plaster | grey chip puff (brick: red-brown; plaster: white) | chip hole | dust puff / spark if metal-on-metal | none dry; splash if Rain01 > 0.35 |
| Metal | spark burst + tiny flash (no light) | dent | spark | none |
| Wood | splinters (mesh particles) + sawdust | splinter hole | dust | none |
| Dirt, Mud | dirt kick (Mud: dark clump + splat) | none (dirt), splat (mud) | dust | dust / mud clumps |
| Grass | dirt kick + grass bits | none | dust | none walking; dust at a run or on wheels |
| Sand, Snow | sand / snow spray | none | puff | puff |
| Water | splash column + ripple source | none | splash | wading splash |
| Glass | glass shards (mesh) | crack | shards | none |
| Flesh, Zombie | blood provider (squad-melee §10; Zombie = darker, gore-gated) | blood decal (gated) | blood / dust | none |

### 3.6 Providers

```csharp
public interface IVfxProvider {
    string ProviderId { get; }
    bool TryResolve(VfxKey key, VfxLodBand band, out VfxEffectDefinition definition);
}
```

- **`VfxPackProvider`** (ScriptableObject) is the only kind a pack needs: a list of
  `{ string key; GameObject near, mid, far; Material decal; OverdrawClass overdraw; VfxCategory category; int prewarm, max; }`.
  It holds plain asset references. When the pack is absent (fresh clone, or the user never bought it), Unity loads
  those references as null and the entry is skipped.
- `VfxSettings.providers` is an ordered list: purchased packs first, then `InHouseProvider` last, which covers
  every key. Resolution runs **once per world session**, producing `VfxEffectDefinition[]` indexed by `VfxKey.Id`.
  Spawning is then an array read.
- An editor validator (`Assets/Editor/Vfx/VfxProviderReport.cs`, AI-facing, writes JSON to
  `artifacts/vfx/provider-report.json`) lists, per key, which provider won, missing references, overdraw class, and
  any material whose shader is not URP. It is run after every pack import.
- Packs with code (Gore Simulator, KriptoFX) get **adapter assemblies** with `defineConstraints`
  (`ZOMBERA_GORESIM`, `ZOMBERA_KRIPTOFX`). A small editor detector sets or clears those defines from folder
  presence. The game never references the pack directly; an absent pack leaves the define off and the adapter
  uncompiled.

## 4. In-house effects

Every effect is a `VfxEffectDefinition` in `InHouseProvider`, generated by an editor **recipe** under
`Assets/Editor/Vfx/Recipes/` (code that builds the prefab, material and procedural texture), so prefabs are
reproducible, diffable and need no art from outside. Textures are procedural (noise puffs, a soft circle, spark
streak, a 4×4 smoke flipbook rendered from noise, a decal atlas of holes and cracks). Packs upgrade them later.
Shuriken only; **no VFX Graph**.

### 4.1 Movement

- **Footsteps:** SFX's `SfxFootstepTracker` already decides each step and raycasts its surface. Ask SFX to expose
  an allocation-free hook (`IFootstepListener.OnFootstep(Vector3 pos, Collider ground, bool zombie)`, registered
  once) so VFX can reuse that ray (Q5). VFX then plays dust (Dirt/Sand/Snow, at a run), mud (Mud) or a wading
  splash (water probe depth ≥ 0.05 m). Near band only, `Movement` cap 24, player/squad first, zombies only within 15 m.
- **Hooves:** a long-lived dust handle on each ridden horse, rate from horse speed, surface re-sampled on the
  director tick at the horse's position; it switches to splash when `HorseWaterQuery.WaterDepthAt` > 0.05.
- **Wheels:** one long-lived handle per rear wheel pair on `DrivableVehicle` (player and the nearest 4 traffic
  cars), rate = speed × surface factor (asphalt 0 dry / spray when wet, dirt and sand full); `VehicleHitEvent` →
  `PlayImpact(VehicleScrape)` (metal sparks and dust).

### 4.2 Weapons

- **Muzzle flash and tracers:** keep weapons-guns' procedural muzzle and tracer, moved behind the foundation as the
  in-house weapon provider (Q4). The budget and LOD then cover them, and packs can replace them.
- **Shell casings as mesh particles:** one world-space `ParticleSystem` per caliber (mesh render mode, GPU
  instancing, 1 draw per caliber). Each shot calls `Emit(EmitParams)` with the ejection port velocity (no
  allocation), lifetime 4 s, collision module `World` at `Low` quality with `maxCollisionShapes` 64, Near band only.
  `CasingFlightPool` stays as the gameplay/SFX source of `CasingLandedEvent`; it just stops drawing.
- **Barrel smoke:** a soft wisp at the muzzle after a burst (≥ 3 rounds in 1.5 s) or the last shot of a shotgun,
  Near only, `Weapon` category.
- **Explosion hook:** `explosionVfxPrefab` gives way to `VfxService.PlayOneShot(Key("explosion.small"), ...)`,
  which is pooled. A pack provides the art (§6.1); in-house is a flash, a dust ring and debris.

### 4.3 Melee

- **Blocked spark:** `PlayImpact(Class = Blocked or Parried)` at the contact point. Metal-on-metal (Blade, Lance
  and metal Improvised) → sparks, plus a 50 ms light when the budget grants one; Unarmed/Blunt-wood → dust. Parry =
  1.5× scale. Melee calls this directly with `MeleeClass` (Q5). As a fallback until then, VFX listens to
  `UnitBlockedHitEvent` and plays generic sparks at `Position`.
- **Blunt dust:** a Blunt hit on a unit → a dust puff at the hit point, plus blood per gore level (squad-melee).
- **Agreed with melee (2026-11-03):** melee has no physics contact, so its point is the defender collider's
  `ClosestPoint` from the attacker's chest (fallback: defender + 1.2 m up + 0.3 m toward the attacker), with the
  normal pointing defender→attacker. The class map is Blade/Lance → Blade, Blunt/Improvised → Blunt, and Unarmed →
  Blunt at ×0.4. A block sets Surface Metal when the attacker is Blade or Lance, else Unknown (dust). A block break
  is Blocked at 1.0; an out-of-stamina break plays nothing. A graze plays at 0.3.

### 4.4 Building and crafting

- **Placement puff:** on build completion only (`ConstructionWorkHost.ApplyCompletion`, **not**
  `StructureLifecycle.Placed`, which also fires on save/tile load). Size from the piece's cached bounds, tint from
  `MaterialClass` (Wood tan, ConcreteBrick grey, Metal → sparks instead).
- **Sawdust and hammer sparks:** on `ConstructionWorkHost.OnWorkTicked` (1/s/builder): Wood → sawdust; ScrapMetal
  and SheetMetal → hammer sparks; ConcreteBrick → grit. Crafting (agreed 2026-11-03): its
  `StationVfxAdapter` listens to `CraftBoardHandler.StationWorked` (crafting's C4) and calls `PlayOneShot` with key
  `craft.<typeId>` (cached per type) at the station position, at most once per station per second, skipping
  `campfire`. VFX registers `craft.workbench`, `craft.forge`, `craft.sawhorse` and `craft.ammo_press`; types
  without a key are no-ops.
- **Agreed with base-building (2026-11-03):** work-tick puffs are capped at one per site per second, at the
  worker's position. Debris plays only on placed player pieces (house walls and `BreakableWindow` keep their own
  paths). `SurfaceMarker` goes on the structure root at spawn.
- **Destruction debris:** `StructureHealth.Destroyed` → a debris burst (mesh particles from 3 generic chunk meshes
  per `MaterialClass`) + a dust cloud scaled by bounds; `Building` category, `ActiveCombat` priority when in combat.

### 4.5 Ambient

- **Dust motes:** one camera-attached emitter (≤ 150 particles, Tiny overdraw), on only when the camera is low
  (direct control or close zoom) and brighter indoors (`HouseRegistry`).
- **Flies:** over corpses (VFX listens to `UnitDeathEvent`, attaches a handle after 20 s within 30 m, cap 6) and
  over garbage anchors. 10 to 16 dark particles with the noise module; the buzz goes through SFX.
- **Vent steam:** plumes on AC/vent prop anchors, Near and Mid only.
- **Embers:** an optional `fire.embers` key the fire chat may attach to its fires (`Ambient` priority).
- **Distant smoke columns:** Far-only impostors: a camera-facing tall quad with a scrolling flipbook, depth-faded,
  ≤ 6. Fed by large fires past 150 m (fire's far tier) and by "burning city" anchors.
- Garbage, vent and burning-city anchors come from the **World Builder** pipeline (an `AmbientVfxAnchor` list per
  tile, from prop names such as `SM_Dumpster*`, `SM_TrashBin*`, `Garbage_Pile*`, `SM_AirCond*`, `SM_Air_Vent*`,
  `SM_Hvac*`). VFX registers them on the world tile stream's `ContentReady` event (`IWorldTileGameplayEvents`) and
  drops them on unload. That stage is the world chats' work (Q11); until then, ambient runs on corpses and the
  camera only.

### 4.6 Water (our shaders only, never Crest)

- `ZomberaWater.shader` gains `_RainRippleStrength` and `_RippleTex` (a procedural 4×4 ring flipbook, tiled), with
  intensity from a global `_ZomberaRain01` that VFX sets from `GameEnvironment.Rain01` on its tick. Rain-on-puddle
  is this effect on shallow water bodies.
- **Interaction ripples:** `RippleSourceBuffer`, a 16-entry ring of `float4(x, z, startTime, strength)` pushed as a
  global vector array (`_ZomberaRipples`) when a splash, footstep-in-water, hoof or wheel spray happens. The shader
  sums analytic expanding rings only for the sources within range, and only when `_QualityTier ≥ 1`.
- **Wading splashes:** particles at the water surface from footstep, hoof and wheel hooks when the probe says the
  depth is ≥ 0.05 m; bullet splash columns via `PlayImpact` (surface Water).
- **Water shader edit (World Lab, 2026-11-03):** VFX makes it in its own slot after runall-3. Tier 0 must render
  byte-identically: new properties default off (`_RainRippleStrength = 0`) and the ripple code is skipped below
  `_QualityTier 1`. The water and ocean materials that `BuildWaterSurfaces`/`BuildOceanSurfaces` generate are never
  re-saved. The shader diff goes to World Lab before booking.

### 4.7 RTS readability

- **Selection rings:** pooled `DecalProjector` rings (3 materials: selected, hovered, enemy target), sized to the
  unit radius, kept with the emission highlight. `Rts` category, never priority-culled.
- **Move and attack markers:** on order commit, a 0.6 s ground ring pulse at each destination (green) or on the
  target (red). The capsule ghosts stay as the drag preview.
- **Level-up pulse:** a rising ring + additive column, no light. It needs a `SkillLeveledEvent{UnitId, SkillKey,
  NewLevel, Position}`, which doesn't exist (only a private `onLevelUp` callback in `UnitStats.Skills.cs`). Ask the
  skills chat (Q5).

### 4.8 Zombies: infected tint

- A Shader Graph `Zombera/Zombie/InfectedSkin`, a copy of the UMA `CutoutDiffuseNormalMetallic` graph with every
  source property name kept. GrandPlan's ruling (2026-11-03): **skin only**, through `_InfectedMask` (R8, default
  black = no effect), which the bake writes from UMA's atlas rects. The **user-approved F14e grey skin is the
  baseline and doesn't change**: no extra desaturation or tint. The shader adds variation only, all in object
  space and seeded by `_InfectedSeed`: veins (`_VeinColor`, `_VeinStrength` 0.35, `_VeinScale` 12), bruising
  (`_BruiseColor`, `_BruiseStrength` 0.3, `_BruiseScale` 4), wounds (`_WoundColor`, `_WoundStrength` 0.2,
  `_WoundScale` 6), hue jitter (`_HueJitter` 0–0.1, default 0.03), wet sheen (`_WetSheen` 0.25), and a pulse
  (`_PulseStrength` 0 × global `_ZomberaInfectedPulse`).
- The user makes a look call on a before/after sheet before any re-bake. Scheduled after `Zombera.Vfx` is live.
- **Seam (uma-zombie):** `UmaCivilianBaker.ModifyBakedMaterial(request, clone, rendererIndex, materialIndex)`, a
  partial method called before `CreateAsset`, with the zombie half in `UmaCivilianBaker.Zombie.Material.cs`. It
  swaps the shader only where the source is `CutoutDiffuseNormalMetallic` and writes per-twin values from the seed
  through `UmaZombieLook`. The 16 twins need one re-bake slot.
- Applied **at bake time** to the baked twin materials in the uma-zombie pipeline (Q9), not with a runtime
  `MaterialPropertyBlock`, which takes the renderer out of SRP batching. Zero runtime cost beyond the shader.

## 5. Integration with what exists

### 5.1 weapons-guns

- `WeaponVfxPool` turns into the **in-house weapon provider**: its procedural muzzle, tracer and impact quads
  become `VfxEffectDefinition`s, and its muzzle-light cap merges into the budget's flash pool.
- In weapons-guns' own files (they make the change, after the foundation lands): `PlayShotVfx` calls
  `VfxService.PlayImpact(new VfxImpact(point, normal, hit.collider, victim ? Flesh/Zombie : Unknown, Bullet/Pellet, …))`
  per victim and once per world hit; `PlayBlastVfx` calls `PlayOneShot(Key("explosion.<size>"))`. The blood quad
  stays gated by gore level.
- `BloodAndGore` is read by reflection today (`WeaponVfxPool.cs:376-423`). Replace it with `VfxQualityState.GoreLevel`
  in Core, which UI pushes on settings apply (Q13).

### 5.2 fire-vfx (agreed by message, 2026-11-03)

- Fire uses `Acquire`/`Move`/`SetScale`/`Release(h, fade)`, with variant sets as definitions (near `plain` or
  `_Smoke`, mid `_Simple`, far none) for `Fire_01 Small/Medium/Big` and `Fire_Floor_01/02` from Vefects Free Fire.
- Priority: `PlayerBase` (base campfire/fireplace) > `ActiveCombat` (molotov, burning unit) > `WorldDressing`
  (wrecks, barrels). A cull removes only the visual; fire gets `OnVfxGrantChanged`, and its gameplay runs off the handle.
- Lights via `RequestLight`; when revoked, fire goes emissive-only, and stealth reads fire's logical value, not the
  `Light`. Heat haze is a global VFX switch, off by default. LOD runs on the VFX tick; fire ticks at 0.25–0.5 s.
  Fire audio stays with SFX.

### 5.3 Blood and gore packs (KriptoFX, Gore Simulator)

- Ownership stays with squad-melee's §10 (D12–D16). VFX provides the slot: Flesh and Zombie rows of
  `SurfaceImpactTable` point at `blood.burst.*` and `blood.decal.*` keys; the decal ring holds blood decals under
  the `Blood` cap.
- Providers: `GoreSimBloodProvider` (data provider over Gore Simulator's URP blood prefabs, D15's first choice) and
  an optional `KriptoBloodProvider` only after its blood shader is ported to URP. Dismemberment is code (Gore
  Simulator's API), so it goes in an adapter assembly `Zombera.Gore.GoreSim` behind `ZOMBERA_GORESIM`, owned by
  squad-melee. Both packs are gitignored, so a fresh clone falls back to the in-house blood quad and decals.
- Verify on first use whether each pack ships an `.asmdef`. Without one, its scripts compile into
  `Assembly-CSharp` and an adapter asmdef can't reference them; the adapter would then live in a plain folder under
  `Assets/03_ThirdParty-Adapters/` (Assembly-CSharp), calling into `Zombera.Core` contracts.

## 6. Purchased packs (optional providers)

Imported by the user on 2026-11-03 (untracked, never modified, moved or committed by us): **Vefects Explosions VFX
URP** and **Vefects Zap VFX URP**. War FX is not on disk yet; DAVFX 6D is not bought. Muzzle effects stay on
weapons-guns' `WeaponVfxPool` until the user picks a muzzle pack.

### 6.1 Explosions v1: Vefects "Explosions VFX URP" (imported, read from disk)

`Assets/Vefects/Explosions VFX URP/` (552 files):

- **66 Shuriken prefabs** (`ParticleSystem` in each, **no VFX Graph**) in 11 families under `Explosions VFX/<family>/Particles/`:
  Artillery (Tiny/Small/–/Large), Black Body (Tiny/Small/–/Large, each with `_Aerial`), Gas Grenade (Small/–, `_Aerial`),
  Gasoline (Tiny/Small/Medium/Large, `_Aerial`), Generic (Tiny/Small/–/Large, `_Aerial`), Grenade (–/Large, `_Aerial`),
  Molotov (5: `_02`, `_Dark`, `_Aerial`, `_Aerial_Dark`), Sci-Fi electric (4 sizes, `_Aerial`), Thermite
  (`_01/_02`, `_5s` and `_Looped`), Toxic Hellfire (Tiny/Small/Medium/Large, `_Fast`, `_Aerial`), Water (–/Big).
- **Code:** two demo scripts only (`Demo/Resources/Scripts/SC_Vefects_Delete_After_Time.cs`, `SC_Vefects_Easy_Spawn.cs`);
  the effect prefabs don't use them. Nothing to adapt: a pure `VfxPackProvider`.
- **Shaders:** 24 URP `.shader` files (`Shared/Shaders/SH_Vefects_URP_VFX_Pyro_MV*` flipbooks with motion-vector
  frame blending, `Thin_Smoke`, `Flash`, `Dirt_Debris`, `Sprite_Debris`, `Concrete`, `Fake_Decal`,
  `Distortion_Mesh`, `Distortion_Shockwave`; Sci-Fi EMP and lightning; water splash and ring).
- **Weight:** about 12.4 particle systems per prefab on average, 18 at most (Artillery). **59 of 66 prefabs carry a
  `Light`**; **46 use the distortion shockwave materials** (they read the opaque texture, which is on in our URP
  asset). Flipbooks: four 4096², three 2048²; most texture metas already import at max 2048.
- **Includes what DAVFX lacked:** debris (24 FBX meshes + debris shaders), a scorch mark (`M_VFX_Scorch_Mark_01`, a
  fake-decal mesh shader, not a URP `DecalProjector`), molotov, gasoline, gas cloud, thermite, water explosions.
- **Sounds:** 11 WAVs in `Audio/WAV/` (one per family: Artillery, Black, Electric, Gas, Gasoline, Generic, Grenade,
  Hellfire, Incendiary, Thermite, Water). No prefab has an `AudioSource`, so they go to SFX through
  `SurfaceImpactTable`/explosion rows (`sfxCue`).

How the provider uses it:

| Our key | Near | Mid (40–100 m) | Far |
|---|---|---|---|
| `explosion.small` / `.medium` / `.large` | Generic `_Small` / – / `_Large` (Grenade for thrown) | same prefab, **stripped** | in-house flash + column |
| `explosion.vehicle` | Gasoline `_Large` + in-house debris | stripped | column |
| `molotov.burst` | Molotov (then fire chat's `Fire_Floor` handle) | stripped | none |
| `gas.cloud`, `thermite`, `explosion.water`, `artillery` | Gas Grenade, Thermite `_5s`/`_Looped`, Water/`_Big`, Artillery | stripped | column / none |
| `explosion.*.aerial` | the `_Aerial` variants (no ground dust or scorch) | stripped | flash |

- **Stripped** = at prewarm, the pool makes a second instance set of the same prefab with the children that use
  distortion materials and every `Light` disabled, and with emission rates ×0.5. Vefects ships no `_Simple`
  explosion variants, so this stands in for one.
- **Lights:** pack `Light` components are always disabled at prewarm. The director grants one budget light per
  explosion (`ActiveCombat`, 0.4 s), so 59 pack lights can never stack.
- **Distortion:** on only in the Near band and only when `VfxSettings.HeatHazeEnabled` (default off).
- **Cap:** one Large/Artillery/Hellfire explosion in Near at a time; extra ones drop to stripped. That keeps the
  draw count to about 18 systems in the worst case, inside the 1.0 ms spike budget (to measure, §7.3).
- **Scorch:** the pack's fake-decal mesh is used as-is near; the decal ring writes an in-house URP scorch decal for
  persistence past the effect's life.

**Zap** (`Assets/Vefects/Zap VFX URP/`, 130 files): 7 Shuriken prefabs `VFX_Zap_01_Red` … `07_Black` (6 with a
`Light`), shaders `SH_Vefects_Zap_URP`, `SH_Vefects_Extra_Particles_URP`, `SH_Vefects_Grid_01`, 5 WAVs (Big ×2,
Medium ×2, Small). Keys: `electric.zap.<color>` (power system, traps), `lightning.strike` (white or blue, scaled,
for storms). Same light rule.

### 6.2 DAVFX "Realistic 6D Lighting Explosions Pack" (user preference; seam kept, not imported)

What the store and publisher pages state (2026-11-03): **17 explosion effects**, a **custom 6D lighting shader**
that reacts to scene lighting, motion vectors, heat-wave distortion, separate fire/smoke intensity and colour,
drag-in prefabs; **URP and HDRP, not Built-in**; v2.2.1 (16 Feb 2026), originally built in 2022.3.14; **724.5 MB**;
$16. The store keywords include "particle system". The description, technical details and package-content tabs
did not render to text, so these are **unconfirmed until import**: Shuriken vs VFX Graph, texture sizes, the shader's
texture count, LOD/simple variants, sounds, decals, debris. A reviewer reports blur at about 2× scale and material
conflicts when it is installed next to the sister "Aerial Explosions" pack.

1. **GPU and overdraw.** Six-way lit smoke typically samples two packed lightmap textures (six directions) plus
   emission/alpha per pixel and does per-pixel lighting, so a covered pixel costs roughly **2–3× an unlit
   additive flipbook**. This is an estimate from the technique, not a measurement. An explosion near the camera is a
   `Huge` overdraw class. Rules: **one full 6D explosion at a time**; a second concurrent one, or any past 40 m,
   uses its `_Simple`/far form: an in-house unlit flipbook smoke + flash + dust ring at about ⅓ the per-pixel cost;
   past 150 m, a smoke column impostor. Heat distortion is off (it needs the opaque texture pass, and the global
   haze switch is off); motion vectors are off unless TAA/motion blur are on (they aren't today). Import with max
   texture size 2048 via an import preset. Measure in the built-player slot (§7.3) against the 1.0 ms spike budget.
2. **VFX Graph.** The foundation needs none. If the pack turns out to need `com.unity.visualeffectgraph`, adding
   it is a separate user decision (Q7): VFX Graph adds compute work on the GPU we're short of, and every other path
   here is Shuriken.
3. **Gaps against our needs:** molotov, gas can, vehicle explosion, debris, scorch decal and sounds are not stated as
   included. With Vefects Explosions imported (§6.1), all of these are covered. If DAVFX is bought later, it
   becomes a higher-order provider for `explosion.small/medium/large` only, Vefects keeps the special types, and
   the same one-full-at-a-time rule applies.

### 6.3 Other candidates

| Pack | Plugs in as | Keys | Notes |
|---|---|---|---|
| "Bullet Impact VFX and Bullet Hole Decals With Sounds" (Asset Store 70064) | `VfxPackProvider` + its clips in `SurfaceImpactTable.sfxCue` | `impact.bullet.<surface>`, `decal.hole.<surface>` | Map its surface list to `SurfaceKind`; clips go to SFX via the sound sink. Verify URP decals vs mesh quads on import |
| War FX (free; not on disk yet) | `VfxPackProvider` | `muzzle.*`, `impact.*`, `explosion.small` | Older pack: check its shaders are URP before mapping; the validator rejects non-URP materials. Muzzle stays on `WeaponVfxPool` until the user chooses |

An import is the user's step (an editor action in a Queue slot); then the provider asset is filled in and the
validator report checked. Nothing about a pack changes the API.

## 7. Phase 2: build and prove

### 7.1 Scope

Foundation only: Core contracts (§3.1), `Zombera.Vfx` (director, pool, budget, LOD, surfaces, providers, decal
and ripple rings), `VfxSettings.asset`, and three in-house recipes (generic dust puff, spark burst, decal atlas) so
there is something to spawn. Integration in other chats' files comes after, by those chats.

### 7.2 Offline proof (lab `A:\ZomberaTemp\vfx-lab`, no junctions, absolute paths)

- `tree/` is a copy of the new sources; `tools/offline-vfx/Zombera.Vfx.Tests.csproj` follows
  `tools/offline/uma-tests` (net10.0, NUnit 3.14.0, references `UnityEngine.CoreModule.dll` etc. from
  `C:\Program Files\Unity\Hub\Editor\6000.3.10f1-x86_64\Editor\Data\Managed\UnityEngine\`). A compile of the new
  asmdefs uses the offline compile harness pattern against a `.cs` mirror of live, never live `Assets`.
- Tests: budget admission, eviction order, caps and per-frame caps; light grant order and revocation; LOD bands and
  hysteresis; handle generation (stale handle no-op); expiry heap; surface rules (all 32 palette names → expected
  kind; rain → Mud); impact table lookups; provider fallback (missing prefab → next provider → in-house);
  decal and ripple ring recycle; **0 bytes allocated** (`GC.GetAllocatedBytesForCurrentThread`) across 10,000
  admit/spawn/release/tick cycles of the pure core; a source lint for < 500 lines/file, no LINQ, and no
  `FindObjectsByType` in `Zombera.Vfx`.

### 7.3 Unity slots (booked through the Queue)

1. **Compile + play probe** (the one Unity-only need): apply the new files, recompile, EditMode tests, then a
   ~90 s Boot play probe that spawns 500 impacts across 6 surfaces, 8 long-lived handles through band changes, and a
   light squeeze. Pass: 0 compile errors, 0 exceptions (read `Editor.log`, not only the report), `GC.Alloc` = 0 B
   per frame in `VfxDirector` markers after warm-up, caps never exceeded, every handle's listener calls matching
   the expected sequence, a screenshot.
2. **Built-player GPU check** (later, after in-house effects): the `playtest-loop` capture with an A/B of a
   scripted combat scene (VFX on / VFX off). Pass: steady delta ≤ 1.5 ms and spike ≤ 2.5 ms `gpuMs`.

## 8. Open questions (sent to GrandPlan; each has a recommendation)

1. **Assemblies:** contracts in `Zombera.Core`, runtime in a new `Zombera.Vfx` asmdef (refs Core, URP, RP Core,
   Zombera.World.Water). Callers need no asmdef change. *Rec: yes.*
2. **How the director appears:** lazy, idempotent, log-once creation on first use in a world session (like
   `WeaponVfxPool`/`CasingFlightPool`), settings from `Resources/VfxSettings.asset`, because `World.unity` is
   pipeline-generated. *Rec: lazy.*
3. **Impact sounds:** `SurfaceImpactTable` carries the cue and VFX hands it to an `IImpactSoundSink` that SFX
   implements; SFX then drops its own `BulletImpactWorld/Flesh` on `WeaponHitEvent` so nothing plays twice.
   *Rec: yes; ask SFX.*
4. **weapons-guns migration:** `WeaponVfxPool` becomes the in-house weapon provider; weapons-guns changes its own
   `PlayShotVfx`/`PlayBlastVfx` to call `VfxService` after the foundation lands. Casings draw as mesh particles
   while `CasingFlightPool` keeps `CasingLandedEvent`. *Rec: yes; weapons-guns edits its files.*
5. **Hooks from other chats:** direct `VfxService` calls rather than new bus events (the bus allocates on every
   publish): melee (`PlayImpact` with `MeleeClass` on hit and block), base-building (completion puff, work tick,
   destroyed), vehicles (wheel handles), SFX (an allocation-free footstep listener), crafting (a work tick), skills
   (a new `SkillLeveledEvent`). *Rec: yes; each chat edits its own files once the API is live.*
6. **GPU budget gate:** VFX ≤ 1.5 ms steady / ≤ 2.5 ms spike at 1080p in a built player, with the per-category caps
   in §2. *Rec: accept as the gate.*
7. **Explosions:** Vefects Explosions (imported, Shuriken) is the v1 provider: pack lights off and budget-granted,
   distortion near-only behind the haze switch, a "stripped" mid variant, one large near at a time; its 11 WAVs go to
   SFX. DAVFX 6D keeps a provider seam for `explosion.small/medium/large` if bought; adding VFX Graph would still
   need the user's go. *Rec: Vefects for v1; no DAVFX purchase needed now.*
8. **Bullet Impact pack 70064:** our procedural decal atlas and table cover all surfaces cheaply. *Rec: defer;
   reconsider after the user sees the in-house impacts.*
9. **Infected tint:** a bake-time shader on baked twin materials (uma-zombie pipeline), not a runtime MPB, which
   breaks SRP batching. *Rec: yes; needs the uma-zombie chat.*
10. **Water shader ownership:** VFX adds rain ripples and the 16-source interaction ripples to
    `ZomberaWater.shader` in its own slot, coordinated with whoever owns the water stack. *Rec: VFX does it.*
11. **Ambient anchors and building surface markers** come from a World Builder stage (prop-name → anchor list;
    building material → `SurfaceMarker`), not runtime scans. *Rec: yes; a world chat adds the stage; until then
    corpses and camera only, buildings → fallback.* **Settled with World Lab:** anchors are a new data-only stage,
    `PlaceAmbientVfxAnchors = 56`, in Finalize before `GroupContentByWorldTile`. VFX writes the patch against
    HEAD + combined-B after runall-3, 54 and 55; World Lab compiles, runs META-GATE and books it. Buildings get no
    prefab edit and use the cached material-name lookup (§3.5 step 3b).
12. **Selection rings:** decal rings in addition to the emission highlight, plus move/attack pulses; the capsule
    ghosts stay as the drag preview. *Rec: yes.*
13. **Gore level read:** replace the reflection read of `GameSettings.BloodAndGore` with `VfxQualityState` in
    Core, pushed by UI on apply. *Rec: yes (small UI change, by the UI owner).*
14. **Surface list:** the 12 requested kinds plus `Mud` and `Snow`; asphalt and stone map to Concrete.
    *Rec: yes.*
