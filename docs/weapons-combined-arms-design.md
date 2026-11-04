# Weapons in the combined-arms fight: guns, grenades, ammo, firing past the wall

Status: **design only** (no product code, no `Assets` edits). Scope lock: `artifacts/weapons/briefs/p3a-layer-check-ammo-probe.md`.
LIVE facts are read at **LIVE HEAD `0c6c82be3`**; a path starting `Assets/` is repo-root, the rest are relative to
`Assets/01_Game/`. The target is `docs/squad-melee-design.md` @ `d23718eb4` §6.2 (locked 2026-11-03). `known` = read from
code/asset; `proposed` = a design number with its arithmetic shown. Nothing here is measured in Unity yet.

## 1. Budget

Target: 200 zombies, 5 min, 6 survivors at about level 75. Kill share: **100 guns / 60 melee / 40 explosives** (§6.2).
Melee-wall throughput is the melee chat's; this section budgets only guns and explosives, and states the mix it assumes.

**Zombie mix (proposed, hp known from `04_Zombies/Assets/**/ZT_*.asset:17`).** The mix is the one assumption every
shots-to-kill number below uses; change it and the budget moves with it.

| type | hp | weight | hp×w |
|---|---:|---:|---:|
| Patient Sprinter | 45 | 0.20 | 9.0 |
| Civilian Shambler | 50 | 0.35 | 17.5 |
| Nurse Stalker / Tier1 | 55 | 0.15 | 8.25 |
| Farmer Reaper | 65 | 0.10 | 6.5 |
| Firefighter Rusher | 80 | 0.08 | 6.4 |
| Construction Brute | 90 | 0.05 | 4.5 |
| Hazmat Tank | 95 | 0.03 | 2.85 |
| Military Hunter | 100 | 0.02 | 2.0 |
| SWAT Juggernaut | 130 | 0.02 | 2.6 |
| **weighted** | | **1.00** | **59.6** |

**Firing line = 52 m.** That is today's AI ranged standoff, `0.8 × effectiveRange` = `0.8 × 65` (`SquadAutoEngage.cs:56-59`,
`:300-303`; M14/LMG `effectiveRange: 65`, `Rifle/*/Data/*_WeaponData.asset:19`). It is not a free design number; a gunner
ordered to hold a line 30 m out would change the whole budget (see the sensitivity line at the end of this section).

**Damage scales with the Shooting stat, not with unit level**: `base × Lerp(1, 1.5, (Shooting−1)/99)`
(`UnitStats.Effects.cs:106-110`, `UnitStats.cs:145`, `UnitStats.Utility.cs:201-211`). Shooting 50 → ×1.247; 75 → ×1.374.

**Shots to kill** (mix-weighted ceiling of hp/damage, `known` base damage):

| gun | dmg @50 / @75 | E[shots] @50 | E[shots] @75 |
|---|---:|---:|---:|
| M14 (28 base) | 34.9 / 38.5 | 2.22 (2×0.80 + 3×0.18 + 4×0.02) | 2.22 |
| LMG (22 base) | 27.4 / 30.2 | 2.59 (2×0.55 + 3×0.33 + 4×0.10 + 5×0.02) | 2.39 (2×0.70 + 3×0.23 + 4×0.05 + 5×0.02) |
| shotgun pellet (40 base) | 49.9 / 54.95 | 1.84 pellets | 1.47 pellets |

**Hit chance** uses p3cw's method: `P = cap × min(1, (1−cos φ)/(1−cos θ))`, `φ = atan(0.25/52) = 0.2754°`, target
radius 0.25 m, rifle cap 0.90 (`FirearmAccuracyPresets.cs:19-25`). Cone `θ` is `FirearmAccuracyModel.cs:54`; skill enters
through `SkillProgressionCurve.cs:26-31`; crouch is ×0.75 (`FirearmAccuracyTuning.cs:14-15`). At 52 m:

| skill | stance | cone θ | P(hit) | M14 rpk | LMG rpk |
|---:|---|---:|---:|---:|---:|
| 50 | standing | 0.583° | 0.201 | 11.06 | 12.90 |
| 50 | crouched | 0.437° | 0.357 | 6.22 | 7.26 |
| 75 | standing | 0.428° | 0.373 | 5.95 | 6.41 |
| 75 | crouched | 0.321° | 0.663 | 3.35 | 3.61 |

rpk = E[shots] / P(hit). **Bloom is ~0 in sustained fire** and the no-bloom cone is the correct planning cone: M14 adds
0.3×Lerp(1.15,0.75,0.887)=0.238° per 0.2 s = 1.19°/s vs 5°/s recovery; LMG adds 0.159° per 0.092 s = 1.72°/s vs 4°/s
(`WeaponSystem.Firearm.Shot.cs:297-310`, `WeaponSystem.Firearm.cs:360-362`, `RecoilBloom.cs:24-33`). Recovery exceeds
the add rate for these three guns, so accumulated bloom never grows; p3cw's no-bloom table is right for sustained fire.

**Likeliest loadout** (proposed split by role: M14 = precision, LMG = volume, shotgun = the choke backup):

| gunner | gun | Shooting | kills | rpk | rounds | carried (mag+reserve) | short |
|---|---|---:|---:|---:|---:|---:|---:|
| A | M14 | 75 | 40 | 5.95 | 238 → **240** | 20+60 = 80 | 160 |
| B | LMG | 50 | 40 | 12.90 | 516 → **520** | 100+200 = 300 | 220 |
| C | shotgun | 75 | 20 | 0.20 shells | **4 shells** | 6+24 = 30 | 0 |
| | | | **100** | | **764 rounds** | **410** | **380 rifle** |

Per role over 5 min: 8 gun kills/min (M14), 8/min (LMG), 4/min (shotgun); 6/min per wall fighter (30 each); grenadier
3 throws (14 kills each, §2). Time check: 240 M14 rounds at 300 rpm = 48 s of trigger time + 11 reloads × 1.84 s = 20 s;
520 LMG rounds at 650 rpm = 48 s + 5 reloads × 3.9 s = 20 s. All inside 300 s.

**Shotgun arithmetic (proposed):** at 6 m behind the gap the pellet pattern is `3.5 × Lerp(1,0.62,0.887) = 2.32°` →
0.243 m radius ≈ the 0.25 m target, so `p_pellet ≈ 0.97` (cap, `ShotPattern.cs:32-65`); 8 pellets/shell; E[pellets/kill]
= 1.47 at 75 (one 54.95-damage pellet kills 45/50 hp but **not** the 55 hp Nurse: 0.55 of the mix; the 0.05 shortfall is
exactly the breakpoint); kills/shell = 8×0.97/1.47 = 5.3; 20 kills = 3.8 → 4 shells. At 52 m the same gun is near-useless
(pattern 2.32° → 2.1 m radius at 52 m, p≈0.01), hence "at the choke".

**Prepared stance is the lever.** Crouched (behind a parapet) the same kills need 134 M14 + 290 LMG = 424 rifle rounds
(+4 shells), i.e. 44 over the 380 rifle rounds carried — a 44-round top-up, not the standing 380. Standing needs
764 and the full 380-round resupply. Moving the line from 52 m to 30 m roughly thirds the rifle bill (M14 11.06→3.68,
LMG 12.90→4.29 rpk), which is why the standoff is a tuning value, not flavour.

### 1a. Revision: the held line fires at about 25 m (squad-melee, 2026-11-03)

Squad-melee's hold-line order (theirs, drafted after S2) puts the wall in the choke and the gunners 4-8 m behind it in
lanes to either side, raised where the ground allows. They fire into the approach funnel at ≤ 30 m, and most shots land
at 10-25 m. The 52 m standoff is free engagement only. **The held-line budget is planned at 25 m**, and it replaces the
52 m table above for this scenario.

At 25 m, `φ = atan(0.25/25) = 0.573°`. Shooting 50 standing (cone 0.583°): `P = 0.90 × (0.573/0.583)² ≈ 0.87`.
Shooting 75 at any stance (cone ≤ 0.428° < φ): `P = 0.90`, the rifle cap. So:

| gunner | gun | Shooting | kills | rpk | rounds | carried | short |
|---|---|---:|---:|---:|---:|---:|---:|
| A | M14 | 75 | 40 | 2.22/0.90 = 2.47 | **99** | 80 | **19** × 7.62 |
| B | LMG | 50 | 40 | 2.59/0.87 = 2.98 | **119** | 300 | 0 (181 spare 5.56) |
| C | shotgun | 75 | 20 | — | **4 shells** | 30 | 0 |
| | | | **100** | | **218 rifle + 4 shells** | 410 | **19** |

The rifle bill falls from 764 to 218 rounds. One fight is nearly covered by what the gunners carry, and the only gap is
19 × 7.62 for the M14. Hold-fire at +11 % makes it 110 + 132, and the M14 is then 30 short. Sustain is therefore a
between-fights problem (loot and crafting restock the bags), not an in-fight one; see the §4 revision. This still assumes
the modelled hit chance, which nothing has measured in play yet; the G5 run measures it.

## 2. Frag grenade (proposed)

**Spec** (all `proposed`):

| field | value | arithmetic / note |
|---|---:|---|
| item | `grenade_frag`, 0.6 kg, max stack 4 | item def, `ammoId`-style defId; weight is a design pick |
| damage at centre | 100 | flat, no Shooting/level scaling in v1 |
| blast radius | 4.5 m | `blastMinDamageMultiplier` 0.25 → 25 at the rim |
| lethal radius | 2.46 m mix-weighted | `d(hp) = (100 − hp)/16.67`; 50 hp → 3.0 m, 65 → 2.10 m, 80 → 1.20 m, 100 → centre only, 130 → survives |
| kills per grenade | **14** | ASSUMES a pile-up packed at 2 zombies/m² (about 0.7 m apart); the choke density must come from squad-melee's sim, and at 1/m² this halves to 7; packed 2 zombies/m²; 3 m-wide choke apron: area of the 2.46 m circle inside the corridor = `2∫₀^1.5 √(2.46²−x²)dx = 6.9 m²`; 6.9×2 = 13.8 → 14 |
| fuse | 3.0 s | 1.25 s flight (25 m at the 20 m/s projectile speed, `Projectile.cs:18`) + 1.75 s ground dwell |
| throw range | 25 m | AI must be within it; player same |
| carry | 4 | 3 thrown for 40 kills (`40/14 = 2.86`), 1 spare for a miss/partial |
| cooldown | 10 s | 4 throws fit inside 300 s |
| VFX | `VFX_Explosion_Grenade.prefab` | `Assets/Vefects/Explosions VFX URP/Explosions VFX/Grenade/Particles/` |
| SFX | `SfxCueKind.GunExplosion` | existing cue, see below |

The falloff is reused, not re-invented: `damage(d) = 100 × ExplosiveBlast.FalloffMultiplier(d, 4.5, 0.25)`
(`Firearms/Core/ExplosiveBlast.cs:17-33`); the 32-root cap, `IsBlockedByGeometry` and `LosBackoff/LosSkin` come from the
same type (`:10`, `:36-77`). If the apron opens to 4 m the lethal area is 8.6 m² → 17 kills, so 14 is conservative.

**Revision: where the grenade can land (squad-melee, 2026-11-03).** The geometric cap is about 2.4 zombies/m²: hex
packing at ≥ 0.70 m centre spacing from the 0.35 m NavMeshAgent radius. But the 6.5 m ally gate means a grenade can
never land on the pile against the wall, which is within 2-3 m of it. It lands on the queue in the funnel mouth, 7-12 m
out: a 3 m-wide funnel moving at 1.6 m/s, at about 1 zombie/m². A 2.46 m lethal disc across that funnel is about 7 kills
per grenade, and the wave size (20-40) also caps it. To keep explosives at 20% (40 kills), adopt squad-melee's
**fallback throw**: on a call, the wall steps back from the choke and the grenade lands on the pile at about
2 zombies/m², for about 14 kills. **Superseded by the user's Q1 decision (§7): the fallback throw keeps the 6.5 m
ally gate, so the wall steps back ≥ 5 m, not 3.5-4 m.** (Proposed before that answer: a 0.5 m margin for a halted wall,
so ≥ 5.0 m from the point and a ≥ 3.5 m step-back.) The wall's side of the order is
squad-melee's; weapons owns the throw and its gate. Budget: 3 fallback throws × 14 = 42 kills, and funnel throws
(about 7 each) are the fallback. Carry stays 4, plus 2 spare for funnel throws, so **6 carried** (3.6 kg) for a
grenadier who may not get the fallback call. The real choke density will come from squad-melee's formation sim.

**Fallback-throw names (squad-melee hold-line draft, `docs/squad-melee-design.md` §11 @ c9d59e202).**
`SquadCommandType.HoldLine` with `HoldLineOrder { LineId, Anchor, Facing, Width, Members[] (Role, Slot), FireLanes[] }`;
`HoldLineFallbackEvent { LineId, StepBackMeters, AimPoint }`, raised by the grenadier AI when the pile holds 6+ and a
grenade is ready, or by the player's Fall Back key; `HoldLineReformEvent { LineId }` 1.0 s after the blast, or 3 s
with no throw.

**The pile follows the wall.** Zombies chase the stepped-back wall at about 1.6 m/s. A lob with a 2 m apex
(`ResolveBallisticVelocity(target, 2f, gravity)`) flies about `2√(2·2/9.81) ≈ 1.28 s` at any range, so the pile closes
about 2 m during the flight. A 3 s fuse would let it close about 4.8 m, landing the blast on the wall. Proposed for the
fallback throw only:
1. **Impact detonation** (no fuse dwell);
2. **Aim lead**: the aim point is the pile's position plus its velocity × flight time;
3. **The 6.5 m gate is checked against that predicted detonation point**, not the pile's current position;
4. ~~`StepBackMeters` = 7~~. **Agreed instead (squad-melee §11.4):** the whole line backpedals together at 4.0 m/s
   and keeps walking until the blast, capped at `StepBackMeters` = 12 (3 s). Zombies stop 0.85 m out and chase at
   1.6 m/s, so the gap grows 2.4 m/s. The grenadier releases as soon as the gate passes, with the predicted blast point
   checked against every ally's predicted position at detonation. Gap at the blast = `0.85 + 2.4·(t_release + 1.3) ≥ 6.5`
   → release at about 1.05 s and blast at about 2.35 s, with the wall travelling about 9.4 m. If the path behind is
   blocked or the cap is reached first, there's no throw and the line reforms at the 3 s timeout.

Funnel throws keep the 3 s fuse. Two things the sim must also show: the throw is made while backpedalling, and the
chasing pile may stretch out, which would cut the 14 kills per throw at 2/m².

**Throw mechanics: `InitializeArc` + a fuse, not an impact listener.** `Projectile.InitializeArc` already builds the
ballistic arc with `ResolveBallisticVelocity(target, 2f, gravity)` (`05_Combat/Projectiles/Projectile.cs:177-194`), and
the throw path already calls it (`WeaponSystem.AttackFlow.cs:309-315`). But `HandleImpact` resolves exactly one
`IDamageable` with `DamageType.Ranged` and despawns on the first impact (`Projectile.cs:296-311`, `:319-326`) — wrong
damage type, wrong target count, and a grenade that clips a zombie's shoulder must not detonate there. A fuse lets it
land, bounce or airburst, and its arithmetic is pure and testable offline. The fire chat's
`IProjectileImpactListener` is a molotov seam and is not in LIVE yet (grep 0). Its shape is agreed with fire
(2026-11-03): cached in `Awake`, called in `HandleImpact` before the despawn/stick branch with `hit.point`/`hit.normal`,
or `transform.position`/`Vector3.up` for a proximity impact; it lands in fire's own slot.
Enabling change is additive: `InitializeFusedArc` next to `:177`, same velocity line, `_embedOnWorldImpact = true`; the
prefab carries a `GrenadeFuse` component that ticks on its own `Update` and calls `FragGrenade.Detonate(transform.position)`.
The fuse must **not** live in `Projectile.Update`: after impact that method only waits out `_destroyAtTime` and returns
(`Projectile.cs:52-58`), so a fuse field there would stop counting the moment the grenade lands. The projectile's own
`_damage` is 0, so `HandleImpact`'s single-target Ranged call (`Projectile.cs:307-311`) would land as a zero-damage hit;
the fused path skips that block and the blast is the only damage. Blast resolution is a new `FragGrenade` using `Physics.OverlapSphereNonAlloc` and fixed arrays, copying the
shape of `WeaponSystem.Firearm.Explosive.cs:101-125, 173-207` and reusing `ExplosiveBlast` for every scalar.

**Squad-AI throw rule: a pure helper.** Code home: new `SquadAutoEngage.Grenade.cs` partial on the existing 0.5 s scan
(`SquadAutoEngage.cs:44`), plus a Unity-free `GrenadeThrowDecision` in `05_Combat/Thrown/`.

```
struct GrenadeThrowInputs {
  int zombiesInLethalRadius;   // count at the candidate point, 2.46 m
  float nearestAllyDistance;   // metres, wall fighters and the thrower included
  float blastRadius;           // 4.5
  float allyMargin;            // 2.0
  bool  hasArcClearance;       // line + 2 m apex sample
  float throwerToPoint;        // <= throwRange
  float throwRange;            // 25
  float secondsSinceLastThrow;
  float cooldownSeconds;       // 10
  bool  isPlayerOrdered;
}
bool ShouldThrow(in GrenadeThrowInputs i)
```

Player: true when range and arc clearance hold (no ally gate). AI: `zombies ≥ 6` AND `nearestAlly ≥ 4.5 + 2.0 = 6.5 m`
AND arc clearance AND cooldown AND range. The 6 is because six rifle kills cost 36-75 rounds while one grenade costs a
0.6 kg item; the 2 m margin is 0.5 s of ally walk + the blast skin (`ExplosiveBlast.LosSkin = 0.05`). Arc clearance is a
`Physics.Linecast` plus the 2 m apex point, once per scan, no allocation. Wall fighters are allies: a throw that clips
the wall line is refused even if the zombies are dense.

**Friendly fire (proposed rule).** Keep full FF, exactly as the RPG has it today — every root in the sphere takes
`Explosion` damage, the shooter included, with no team filter (`WeaponSystem.Firearm.Explosive.cs:167-176`). The AI rule
above is the only protection: it never throws when any ally is inside `blastRadius + margin = 6.5 m` of the aim point.
Player throws are unrestricted (the player may cook a bad throw). Damage at 1 / 2 / 3 / 4 / 4.5 m = 83 / 67 / 50 / 33 / 25:
a 50 at 3 m is a kill on a 50 hp ally, which is why the margin is 2 m and not 0.5 m. An alternative — AI throws allowed
but allied blast damage halved (matching melee D6) — is Q1.

**Effects and sound.** VFX by the VFX foundation's seam: `VfxService.Acquire(VFX_Explosion_Grenade, point,
VfxPriority.ActiveCombat)` and `Release(handle, fade)`; `IVfxGrantListener`/`RequestLight` if the pack's built-in light
survives (`docs/vfx-foundation-design.md` @ db7784ec4 — **seam owned by VFX foundation, not yet in LIVE**). Do not copy
the RPG's `explosionVfxPrefab` field, which is null and Instantiate/Destroy (`Explosive.cs:32-37`). Sound is already
wired: publish `WeaponExplosionEvent { Shooter, Point, Radius, VictimCount }` (`WeaponEvents.cs:66-72`) and the existing
bridge plays `SfxCueKind.GunExplosion` (`SfxGameplayBridge.Weapons.cs:79-82`, `SfxCueLibrary.cs:60`). No new SFX cue.

## 3. Molotov — a hook only

Weapons supplies the delivery; fire supplies the burn. Nothing in this section is implemented by weapons.

| weapons owns (proposed) | fire owns (seam names as written, **not yet defined in LIVE**) |
|---|---|
| item `molotov`, 0.8 kg, carry 2, throw arc via `Projectile.InitializeArc`, 20 m range | `IProjectileImpactListener` (fire note; grep 0 in LIVE) |
| AI decision shape: same `ShouldThrow` with fire radius 2.5, margin 2.0 → 4.5 m ally clearance, min cluster 3, cooldown 15 s | `FireSource.Ignite/AddFuel/Extinguish/IsLit/Intensity01` |
| impact position handed to fire; no damage call from weapons | `FireDirector.SpawnAt(def, pos, seconds, source)`, `FireDirector.IsInsideFire(pos, out hazard)`, `NearestSafePoint(from)` |
| item/stack/carry/throw numbers | patch radius, burn duration, `DamageType.Fire` tick and the DoT consumer (today `DamageType.Fire` (`05_Combat/Core/DamageType.cs:11`) has zero consumers; grep 0) |

Weapons must not implement a fire volume or a tick scheduler. The contract is one call: on impact, fire's listener calls
`FireSource.Ignite` (or `FireDirector.SpawnAt`) at the impact point; weapons keeps no state. AI rule: never throw at the
wall line, only at the approach clump, and never when an ally is within 4.5 m of the impact point.

## 4. Ammo supply for ≈200 kills, team of 6

**Requirement** (§1, standing at 52 m): 240 × 7.62, 520 × 5.56, 4 × 12-gauge, 3 frags thrown (4 carried). Carried is
410 rounds/shells (80 + 300 + 30), so the **shortfall is 380 rifle rounds** (160 × 7.62 + 220 × 5.56), 6.2 kg of loose
ammo (160×0.025 + 220×0.01) plus 2.4 kg of grenades. Crouched, it needs 424 rifle rounds — 44 over the 380 carried.

| option | shape | pros | cons |
|---|---|---|---|
| (a) shared squad pool | new `SquadAmmoSource : IAmmoSource` (`Firearms/Core/IAmmoSource.cs:6-12`) over a squad `IItemStore`, same pattern as `InventoryAmmoSource.cs:18-59` | no AI; every reload works | distance-free reloads erase the reload/overrun control; needs a squad container and save/load; the support loses its job |
| (b) resupply action | unit walks to a crate/support, `IItemStore.TryRemove`/`TryAdd` (same API as `InventoryAmmoSource.cs:23,37,55`), 5-10 s off the line | keeps scarcity and the support role; fixes exactly the 380-round gap | ~10 s of one gunner's fire |
| (c) bigger loadouts | raise `startingReserveRounds` (`WeaponData.cs:83-85`): M14 60→220, LMG 200→400 | no code | +6 kg and no scavenging loop; the fight becomes a loadout check |

**Revision (held line at 25 m, §1a):** one fight needs 218 rifle rounds against 410 carried, and only the M14 is short
(19-30 × 7.62). So in-fight resupply is no longer the gap. **Revised recommendation: (c) small**: raise the M14
`startingReserveRounds` 60 → 100 (+1 kg), keep the others, and restock between fights through loot and crafting into
the bags (reload already reads the bag). (b), the resupply action, moves to a later phase for longer sieges; (a) stays
rejected. The text below is the original 52 m reasoning, kept for free engagement.

**Original recommend (b)**, code home `SquadAutoEngage.OutOfAmmo.cs` — the retreat branch already exists at `:20-25` and `:90-100` —
plus a new `SquadAutoEngage.Resupply.cs` partial and a pure `ResupplyDecision` (needs rounds, crate within 10 m, no
hostile within 15 m, cooldown). (c) is the fallback if the lab shows the walk costs >10 % of gun uptime. Loot and
crafting feed the crate, so the loop stays: scavenge → stock → prepare → fight.

**Loot tables** (`06_Inventory/Data/Resources/Inventory/loot_tables.json` shape, `:161-170`). Two new tables; all
weights/chances/counts are `proposed`, expected values are per table opening.

| table (kind, rolls) | entry | weight | qty | chance | expected |
|---|---|---|---:|---:|---:|
| `military_crate` (Crate, 5) | `ammo_762` | 20 | 40-80 | 0.6 | 62 (5×20/58×0.6×60) |
| | `ammo_556` | 20 | 40-80 | 0.6 | 62 |
| | `ammo_12_gauge` | 8 | 8-16 | 0.4 | 3.3 |
| | `ammo_50bmg` | 6 | 5-10 | 0.3 | 1.2 |
| | `ammo_rocket` | 4 | 1 | 0.25 | 0.09 (≈1 per 12 crates) |
| `police_locker` (Locker, 4) | `ammo_357` | 20 | 12-24 | 0.5 | 12 |
| | `ammo_12_gauge` | 20 | 8-16 | 0.5 | 8 |
| | `ammo_556` | 10 | 20-40 | 0.4 | 8 |
| | `ammo_9mm` | 10 | 10-25 | 0.5 | 5.8 |

Sizing: 3 military crates per session = 186 × 7.62 + 186 × 5.56 + 10 × 12-gauge; three sessions = 558 of each rifle
calibre, which covers the 240 + 520 standing budget with one spare 7.62 load. That is "a few sessions, not one raid".
The rocket is deliberately a trophy (≈1 per 12 crates, and the RPG reserve is 4 with a 2-round stack, `ammo_rocket.asset`
`maxStack: 2`). The .50 is a sniper curiosity, not in the 200-kill budget.

**Ammo crafting.** Blocked today in `06_Inventory/Crafting/Data/recipes.blocked.json` (`blockedUntil: "weapons-p3"`):
`ammo_9mm` (`:6-26`, 5 brass + 2 lead + 1 powder, ammo_press L1, 15 min, output 1), `ammo_12_gauge` (`:27-48`, 2 brass
+ 3 lead + 2 powder + 2 plastic, 18 min, output 1), `ammo_crossbow_bolt` (`:49-69`, 2 wood + 1 scrap + 1 cloth,
workbench L1, 10 min, output 1). Proposed seam — **weapons owns** each ammo item's `ammoId` (= `itemId`, e.g.
`ammo_762`), stack size (known: 100/90/60/60/40/20/2, `Assets/02_Shared/ScriptableObjects/Items/Consumables/Ammo/*.asset`
`maxStack`) and the recipe's **output count**; **Crafting owns** inputs, station, `workMinutes`, `minLevel`, discovery
and UI. Proposed output counts: **9 mm 20, 12-gauge 8, crossbow bolt 10** per craft (9 mm: 4 rounds per brass; 12-gauge:
4 shells per brass; bolt: 10 per scrap).

**Agreed with Crafting System (2026-11-03, `artifacts/weapons/research/p3cx-crafting-seam.md`).** The rows stay in
crafting's `recipes.json` and crafting writes them; weapons sends the output id and rounds per craft, and crafting
rebalances the inputs per batch (today's inputs are costed for one round). A batch is one stack add
(`"qty": 20`); spill past the stack size is crafting's test before unparking. Skill stays `crafting`; discovery
becomes Starter, because `book_reloading` has no item. What still blocks crafting is on crafting's side: a placed
`ammo_press` registers as a station only from C4, and the crafting tab is C5. Reload already consumes bag rounds at HEAD
(`WeaponSystem : IAmmoReserveLedger`, `WeaponSystem.Firearm.AmmoLedger.cs:13`; `EquipmentSystem.cs:62` →
`EquipmentSystem.AmmoBinding.cs:20-35`, inferred, not measured in play), so crafted and looted rounds are usable as soon
as they're in the bag. `ammo_crossbow_bolt` has no item yet: weapons adds it before the bolt row unparks.
5.56/7.62/.50/rocket recipes do not exist today; do not add them in this pass.

## 5. Firing past the melee wall

**Today.** Each pellet picks the nearest hit; only the shooter's own colliders are removed
(`WeaponSystem.Firearm.PlanEdgeBlocker.cs:20-35`; `WeaponSystem.Firearm.Shot.cs:248-257`; nearest selection
`PlanEdgeHitResolver.cs:67-119`), and there is no penetration. An ally in the lane takes the full per-pellet damage and
stops the round. The AI only checks occlusion to the target (`SquadAutoEngage.cs:319-336`), not allies in the cone.

| option | shape | cost | effect |
|---|---|---|---|
| (a) lanes | `FormationController` slots (`:96-144`): wall at the choke (fighters' body centres at ±1.2 m), gunners 52 m back at ±4 m; the right fighter is 1.2 m lateral of the gap centre at 52 m → outside the 0.53 m cone + 0.5 m margin (1.03 m); angular offset `atan(2.8/52)=3.08°` vs a 0.58° cone | one layout, computed on order change (never per frame; `CalculateFormationSlots` allocates a `List` at `:100`) | clears the wall; a zombie grappling a wall fighter is still unshootable |
| (b) hold-fire | pure cone test before the shot; `SquadAutoEngage` sets `HoldFire`, the weapon checks it per shot | ~25 flops/shot, no alloc | without lanes it blocks the choke shots, so most of the 100 gun kills are lost; with lanes ~10 % blocked (estimate) |
| (c) both | lanes make the shot, hold-fire is the interlock for strays | both of the above | recommended |

**Recommend (c).** Code home: `SquadAutoEngage` scan/target (`:319-336`) sets `WeaponSystem.HoldFire`; `FormationController`
gets a `FiringLine` layout; the pure test lives in `Firearms/Core/AllyFireCone.cs`:

```
bool AllyInCone(in FireConeInputs i) // muzzle, dir, coneHalfAngle, allyPos, allyRadius, maxRange
```

Perp distance = `|(ally−muzzle) − dir·dot|`; blocked when `0 ≤ along ≤ maxRange` and
`perp ≤ allyRadius + along·tan(cone) + 0.5 m`. Cost: ≤8 allies × ~5 flops = 25 flops per shot (LMG worst case 11 shots/s),
zero allocation; ally positions live in a fixed `Vector3[8]` refreshed on the 0.5 s scan, and the 0.5 m margin covers
the scan staleness (a walk is ~0.5 m in 0.5 s).

**Cost to the §1 budget.** Hold-fire with lanes blocks ~10 % of trigger opportunities (estimate; the lab measures it), so
100 gun kills need `100/0.9 = 111` kill-equivalents: **+11 % rounds** (M14 240→267, LMG 520→577), which fits inside the
380-round resupply.
If ammo is not increased instead, guns fall to 90 and the wall/explosives must take 10 more (melee 65, explosives 45);
that breaks the locked 50/30/20 share, so pay the +11 %.

## 5a. Out of ammo, guns disabled, and the melee swap (user Q2, 2026-11-03)

**What exists today.** Out of ammo already runs: reload (real rounds) → equip a real melee weapon through
`EquipmentSystem` → otherwise retreat 10 m, and it swaps back to the gun when rounds arrive
(`Firearms/Core/OutOfAmmoResponse.cs:38-90`, `03_Characters/Squad/SquadAutoEngage.OutOfAmmo.cs`; committed 375eecc0f).
There is **no** gun on/off setting. `MemberStance` (Aggressive / Defensive / Passive, `03_Characters/Squad/SquadMember.cs:15-17`)
decides *whether* a member engages, not *with what*; `FireMode` is the trigger mode. Neither can disable guns.

**Decided reading of "using guns disabled":** a player setting that forbids firearm use, per member and as a squad-wide
order (the order sets every member's flag). Uses: noise discipline, saving ammo, or a fight at the wall where the player
wants blades only. Shape:
- `SquadMember.GunsAllowed` (bool, default true, saved with the member), and a squad order `Guns: free / hold` that sets it
  on every selected member. The UI is the squad panel's existing stance row.
- When false, `SquadAutoEngage` treats the gunner exactly as out of ammo, except that resupply is skipped: equip melee,
  otherwise retreat. Turning it back on swaps back to the gun as the out-of-ammo path already does.
- The player's own direct-control unit is not gated; the player chooses their own weapon.

**Order in a fight when the gun can't fire:**
1. Out of ammo, guns allowed, a crate or support within 10 m and no zombie within 5 m → **resupply** (G4). (5 m is
   squad-melee's gate: in a held line the wall is 4-8 m ahead, so a 15 m gate would never let a gunner resupply.)
2. Otherwise → **melee swap** (today's path).
3. No melee weapon → **retreat** (today's path, the earlier user decision).

**Where the swapped gunner fights (agreed with squad-melee, 2026-11-03).** Weapons raises "swapped to melee" on the
unit; the hold-line order (squad-melee's) owns everything after that.
- Inside a held line: the gunner moves to a reserve slot behind the wall and fights only zombies that leak to it.
- It steps into an open wall slot (a fighter down or off the line) only if its Melee is ≥ 50. A weaker one stays in
  reserve, because by the D17 Kenshi rows a level 1-30 fighter loses to 3+ zombies.
- Outside a held line: it fights where it stands.
- A reserve-slot fighter counts as an ally in the other gunners' hold-fire cones (§5).

**What weapons exposes (proposed):**
- (a) a read-only `OutOfAmmoState` per member (today's enum, `OutOfAmmoResponse.cs:15`, with a new `Reason`:
  `OutOfAmmo` / `GunsDisabled`), plus `GunnerSwappedToMeleeEvent { Unit, Reason }` and `GunnerResumedGunEvent { Unit }`
  on the event bus, published only on a state change, never per scan.
- (b) The melee weapon is a real `MeleeWeaponData` item the unit owns, in hand or in the bag; `meleeOwned` excludes
  bare fists (`OutOfAmmoResponse.cs:50-65`), so a unit with no melee item retreats instead of swapping. The swap goes
  through `EquipmentSystem`'s equip transaction; its time is **unmeasured**, so the sim uses 1.0 s as a planning value
  until the G4 slot measures it. In the sim, count the gunner as melee at their own Melee level with that weapon.

## 5b. Hit events for blasts and projectiles (agreed with NPC Dialogue, 2026-11-03)

Today only the bullet and pellet path publishes `WeaponHitEvent` (`WeaponSystem.Firearm.Shot.cs:333-341`: `Shooter`,
`Victim`, `Point`, `Normal`, `Kind`, `HitUnit`, `PelletCount`). Blast victims (`WeaponSystem.Firearm.Explosive.cs:200`)
and `Projectile.cs:309` hits publish none, so faction standing (NPC Dialogue's reporter) and
`PerceptionService.CombatWitness` never see them; deaths still arrive through `UnitDeathEvent`.
**G1 adds one `WeaponHitEvent` per blast victim and per projectile hit,** with the same fields filled the same way (the
shooter's `Unit`, the victim, the hit point), without touching `DamageSystem`. A blast reports each victim root once
(the existing dedupe), and a frag uses the same path. NPC Dialogue gets the G1 hash when it lands.

## 5c. Lethal vs subdue, and wound kinds (agreed with Health refactor, 2026-11-03)

The user: "guns and swords will be aimed at being killing weapons whilst blunts style or electric are aimed to
subdue". Health refactor owns the rules (`docs/health-knockout-design.md` §3 on its branch). For guns:
- **Wound kinds:** firearms are `Bullet`, bows and crossbows `Pierce`, RPG and grenade `Explosive` (crit inside 40% of
  the radius). There's an optional `woundKind` override on `WeaponData`.
- **Crit:** guns get a lethality crit, rolled once per shot and only on the shot that would down a conscious human:
  6% at Shooting 1 rising to 20% at 100, eased. Subdue intent sets it to 0. Pellets stay merged per victim per shot,
  so it's one roll per shot.
- **Seam:** `DamageSystem.ApplyHit(health, in HitContext)` (wound kind, attacker skill, intent) replaces the
  `ApplyDamage` calls at `Shot.cs:285`, `Explosive.cs:200`, `Projectile.cs:309` and the ranged/thrown fallbacks in
  `WeaponSystem.AttackFlow.cs:212-305`. Intent is the attacker's override (Wanted's police Subdue) if set, otherwise
  the weapon's default. The shared intent type's name is Health's choice.
- **New subdue weapons (GrandPlan approved):** a taser (single shot, 7 m, Electric stun 60, can't kill) and a beanbag
  shotgun (Subdue, its own ammo). There's no ammo switching on existing guns.
These land after Health's `ApplyHit`.

**Final names (Health refactor, 2026-11-03), which supersede the above where they differ:**
- **One shared type, `WoundKind` (Core).** Its profile carries the lethal/subdue bias, so `HarmIntent` and Melee's
  `DamageIntent` are dropped. `WeaponData` gets two optional fields: `woundKind` (override) and
  `float bleedMultiplier = 1`. No `DamageType.Electric` for now.
- **Intent belongs to the attacker:** `CombatIntent { Default, Subdue, Kill }` on a `UnitCombatIntent` component,
  absent = Default. Weapons reads `UnitCombatIntent.Intent` from the shooter.
- **Subdue never kills directly:** the crit is 0, so a downing hit is a KO. A bullet under Subdue still bleeds, so it
  can kill later. Electric never kills at all.
- **Beanbag = `WoundKind.Blunt`; taser = `WoundKind.Electric`.**
- **Seam:** `DamageSystem.ApplyHit(UnitHealth, in HitContext)` with {amount, DamageType, WoundKind, bleedMultiplier,
  attacker Unit, attacker effective skill level, intent, forceCrit}. It lands in Health's P1; weapons wires the gun
  paths after that hash.
- **`WeaponSystem.AttackFlow.cs:325/338` (`TryApplyCloseRangeHit`, the close-range melee fallback) are weapons'.**
  Melee's route is `CombatEncounterManager`. They move to `ApplyHit` with the rest. `WoundKind` comes from the
  equipped melee weapon's `MeleeClass` (Blade→Blade, Blunt/Improvised→Blunt, Lance→Pierce), or Unarmed with nothing
  equipped, and `bleedMultiplier` from `MeleeWeaponData`. Weapons calls Melee's single static resolver (the
  `MeleeWeaponData.woundKind` override wins over the class default) rather than keeping its own mapping. Melee will
  name the resolver when it ships on p7. Until then the stand-in is Unarmed for null melee data, else Blunt.
- **Per-limb health (user's choice; Health doc §2.3-2.4), proposed by weapons and awaiting Health's OK:**
  - **Hit point:** `HitContext` carries the hit point and the shooter position; shotguns pass the first pellet's point
    per victim.
  - **Arm damage:** a damaged weapon arm multiplies the cone by `1 + 0.25·(1 − arm01)`.
  - **Head damage:** the cone is divided by `0.85 + 0.15·head01`, up to ×1.18.
  - **Crippled weapon arm (agreed, replacing "holster to bag"):** on `LimbCrippled {Unit, BodyPart}` the equipped
    weapon drops as a lootable item through the existing inventory drop path (`InventoryPanelActionLayer.TryDrop`,
    persisted by `PickupSaveProvider`). The out-of-ammo path then runs with Reason `ArmCrippled`. Equip rules:
    - one-handed weapons may be re-equipped in the left hand;
    - two-handed weapons (rifles, shotguns, `MeleeWeaponData.twoHanded`) are refused while either arm is crippled;
    - nothing can be equipped with both arms crippled.

    WeaponSystem gates the draw and hold; the equip refusal sits in `EquipmentSystem` (Inventory's file, to confirm).
    `LimbRestored` lifts the gates.
  - **Settled with Health (2026-11-03):** v1 drops the weapon as a saved pickup, then runs the out-of-ammo state with
    `ArmCrippled`, with the draw and hold gated on `LimbCrippled`/`LimbRestored`. The off-hand pistol is its own phase
    after `ApplyHit`. Until then a crippled-arm unit fights unarmed with its good arm (Melee's side). Health is asking
    Inventory about the `EquipmentSystem` refusal.
  - **Off-hand:** WeaponSystem exposes read-only `bool InOffHand` (`WeaponSystem.InOffHand`, which hand-pose's
    `HandPoseInput.OffHand` reads). Melee applies ×0.7 from it, and guns apply −30% as a
    cone factor for an off-hand pistol. Cost on weapons' side: a left-hand grip entry per pistol per race in
    `WeaponGripCatalog`, solved offline, and a mirrored PistolHold/PistolAim (Humanoid mirror). Fingers are
    hand-pose's. It's its own phase after Health's `ApplyHit`.
  - **Explosives:** damage is split across the 6 parts, torso 40% and the rest even.

## 6. Phases

Small, reviewable, offline-first. Each phase names the one thing only Unity can prove.

| phase | what | offline proof | the one Unity-only thing |
|---|---|---|---|
| **G1** frag core + throw | `GrenadeBlastModel` (falloff, lethal radius, 14 kills), `Projectile.InitializeFusedArc`, `FragGrenade` prefab + item | NUnitLite: falloff at 0/2.46/4.5 m, kill count at 2/m², 0 alloc; fuse time arithmetic | 20 play-mode throws at a dummy: 20 detonations, damage events match the model, no exceptions |
| **G2** AI grenade + FF | `SquadAutoEngage.Grenade.cs`, `GrenadeThrowDecision`, wall-inclusive margin | decision table: cluster 5 vs 6, ally 6.4 vs 6.5 m, cooldown, player override | one squad vs 20: AI throws ≥1, zero ally damage, no throw with an ally at 6 m |
| **G3** lanes + hold-fire | `FormationController.FiringLine`, `AllyFireCone`, `HoldFire` flag | cone cases (inside/outside/behind/out of range), budget recompute at +11 % | gunners behind a wall, 100 shots: 0 ally hits, kill count and held-shot count logged |
| **G4** ammo supply | `SquadAutoEngage.Resupply.cs`, `ResupplyDecision`, loot rows, craft output counts | loot expected-value table, recipe output validation, resupply decision table | one crate resupply in play: reserve rises 160/200, gunner returns, no bag duplication |
| **G5** full fight | §6.2 scenario wiring only | budget check: 200 dead, shares 50/30/20 | 5-min, 200-zombie run: win, median losses ≤1, kill shares, frame time vs today |

## 7. User decisions (2026-11-03, via GrandPlan, verbatim)

- **Q1: "AI keeps 6.5 m clear (Recommended)".** Full friendly fire stays. The AI never throws with any ally within
  6.5 m of the aim point; player throws are unrestricted. This also binds the fallback throw: it does NOT get the
  0.5 m halted-wall margin proposed in §2. The wall must step back until every ally is ≥ 6.5 m from the aim point,
  i.e. **≥ 5 m** with the pile centre about 1.5 m from the wall.
- **Q2 (revised question, final answer): "Both and then swap to melee when out of ammo or using guns disabled".** This
  supersedes the earlier "Resupply action (Recommended)".
  1. Raise the M14 `startingReserveRounds` 60 → 100, and restock between fights from loot and crafting into the bags.
  2. Keep the resupply action (walk to a crate or support unit, about 10 s off the line) for long or back-to-back fights.
     It is phase G4.
  3. A gunner swaps to their melee weapon when out of ammo, or when guns are disabled; see §5a.
- **Q3: "Lanes plus hold-fire (Recommended)".** The formation gives gunners lanes, plus a hold-fire rule when an ally is
  in the cone, for about 11% more ammo. Squad-melee owns the formation side (lanes in the hold-line order); weapons owns
  `AllyFireCone` and `HoldFire`.

## 7a. User questions (as asked)

Only the three choices the document cannot make for the user. Recommendation first.

**Q1 — AI friendly fire.** A) **Recommend:** full FF kept, AI hard-refuses any throw with an ally inside 6.5 m; player
throws unrestricted. B) AI may throw, but allied blast damage is halved (matches melee D6). C) No margin, full FF,
AI may clip allies. (A is the cleanest rule and the cheapest to test; B changes damage globally.)

**Q2 — Ammo sustain (revised after §1a).** A) **Recommend:** carry enough for one held-line fight (M14 reserve
60 → 100) and restock between fights from loot and crafting. B) A resupply action inside the fight, walking to a crate
or support unit. C) A shared squad pool with instant reloads. (At 25 m one fight needs 218 rifle rounds against 410
carried, so sustain is a between-fights problem.)

**Q3 — Firing past the wall.** A) Lanes only. B) Hold-fire only. C) **Recommend:** both — lanes to make the shot,
hold-fire as the interlock. (B alone suppresses the choke and costs most of the gun share.)

## 8. Landed in Unity (2026-11-04)

Both changes were proven in a Queue slot and committed. Nothing from slot49 was committed.

**Slot B: `b64cfff6b` (slot `weapons-slotB52`, PASS).**
- **Rifle (M14):** the Kevin clips are `HumanM@Rifle_AimPrecise01` (aim) and `HumanM@Rifle_Reload01` (reload).
- **Glock:** its own `PistolReload` state, which plays the Meshy `Animation_Standing_Reload`.
- **Reload speed:** `FirearmReloadSpeed = 0.9 * 1.7 / WeaponSystem.EquippedReloadSeconds`. That is the
  **skill-scaled** reload time `ReloadState.TryStart` receives: `reloadTimeSeconds * ReloadSecondsMultiplier(level)`,
  which is 0.80 at level 100. The commit message says the speed comes from the grip catalog; **that is wrong**.
- **Grip catalog:** `WeaponGripCatalog` holds only the support-hand grip values. The 5 male rifle rows come from the
  slot48 AimPrecise01 t=0 play solve.
- **Measured in play:**
  - Rifles level 1: the reload lasts 2.200 s, equal to the prediction.
  - Speed 0.695; the state exits at normalized 0.912, 0.104 s from the timer.
  - Support-hand reach 0 mm, muzzle 0°.
  - The Glock's exit moved by only 0.013 s against the unpatched pass.
- **Measurement note:** a probe that times a gameplay timer must use the game clock (`Time.timeAsDouble`) and the
  timer's own stored duration. A realtime stopwatch read one editor frame short (2.139 s against 2.2 s). That offset
  also produced slot49's retracted "level 13" fit.

**Firearm layer check: `ebd23bee8` (slot `weapons-layercheck53`, PASS).**
- **The rule:** `FirearmLayerBuildCheck` now accepts layers after `Firearm` that are finger-only. Such a layer has an
  AvatarMask, its active body parts are a non-empty subset of {LeftFingers 7, RightFingers 8}, and it has no
  transform paths. Any other layer after `Firearm` still fails, and the problem names the layer and why.
- **On the real `Player_Default.controller`:** the old check gave 1 "not last" problem; the new check gives 0.
- **The skip variable:** `ZOMBERA_SKIP_FIREARM_LAYER_CHECK` stays as an escape hatch. Nothing sets it.
