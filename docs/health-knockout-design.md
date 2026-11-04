# Health, knockout and bleeding, Kenshi style: design for review

Status: **decided 2026-11-03 (Q1-Q7 answered, 15 owners agreed), design only.** Nothing is built. P0 (pure rules and offline tests) waits for GrandPlan's go.
Written against live `chore/deepseek-bridge-blender-pipeline` @ `4d1811788`. Research notes from three read-only
DeepSeek runs are in `A:\ZomberaTemp\health-ko-research\findings\` (`core.md`, `combat.md`, `medsave.md`). Every
`file:line` below comes from those notes. Melee Weapons' unlanded p7 KO stack is read from
`melee-weapons-da2553\artifacts\melee\p7\` (`p7a.diff`, `p7c.diff`, `p7c-report.txt`).

The user's ask: *"we should refactor our health system to allow for being knocked out and eventually waking back up
bandits should generally knock the player out unless killed with a critical or knocked out and the player bleeds out
they hence usually loot knocked out players of their belongings"*.

Decided already, via GrandPlan:
- **"KO at 0 HP + Subdue".** A human at 0 HP is knocked out, not killed. A Subdue order stops finishing blows.
  Death comes only from a **critical hit**, **damage while knocked out**, or **bleeding out**.
- **Weapons:** *"guns and swords will be aimed at being killing weapons whilst blunts style or electric are aimed
  to subdue"*.
- **Captives:** *"they should still be controllable, so after they recover they can attempt to break out other than
  that held forever or made to do slave work"*.
- **User answers 2026-11-03:** Q5 hit point + tables, Q6 no amputation now, Q7 zombies head only (all Recommended).
  Q1 lethality by weapon (Recommended). Q2 no game over while any roster member
  lives, the game goes on at the selected speed, game over when everybody dies. Q3 squad members killed by zombies
  rise (Recommended). **Q4 "Per limb now"** (not the recommendation): §2 is per-limb.
- **Kidnap** = knock out, loot, then maybe carry off (Base Building). Standing runs -100 to +100.
- **Hybrid weapons, negative blood, re-knockout** (on the spiked bat): *"so it would knock them out but inflict an
  amount of bleeding etc so the bleeding while knocked out would kill them eventually unless medical attention is
  given. toughness should offset whether a player can wake up at large negative blood levels and heal themselves.
  another hit would knock them out again for a set time etc"*. "Toughness" here is Constitution (Toughness is
  retired; skill plan agrees).

---

## 1. What exists today

### 1.1 The short version

- **HP is one number and 0 means dead.** `UnitHealth.TakeDamage` subtracts, then `if (CurrentHealth <= 0f) Kill();`
  (`UnitHealth.cs:110`). There is no regeneration, no bleeding, no injury and no per-limb health anywhere.
- **A knockout component exists but does almost nothing.** Live `UnitKnockout` (`05_Combat/Core/UnitKnockout.cs`,
  77 lines) is a timer flag set only by the stealth takedown chain, and that chain has no caller
  (`StealthActions.TryTakedown`, no call site). Nothing reads `IsOut` to stop movement, AI or combat.
  Melee Weapons' **p7 stack** (offline-proved, not live; the slot passed every KO, tie, kill and zombie limit and
  failed only the get-up pose) makes it real: orders refused, agent stopped, `UnitRestraint` (tie and free),
  `UnitIncapacitation.IsDowned`, `TryKillIncapacitated`, and the `ko_body` E interaction (tap loots, hold offers
  Tie or Kill). **This design builds on p7; it adds no second KO state.**
- **Criticals exist only in melee**: a flat 5% × 1.5 damage (`CombatEncounterManager.cs:39-40`,
  `.Melee.cs:311-318`). Guns have none.
- **Medicine exists as items with nothing that uses them.** Eight `med_*` assets carry `healAmount`;
  `UnitInventory.ConsumeItem` has zero callers. The Medical skill (key 3) scales `Heal` and pays XP per point healed.
  There is no first aid, no medic job and no stop-bleeding concept.
- **Bandits do not exist as actors yet** (Faction Presence is designing them). Police are the only hostile humans,
  and they shoot at 4 stars or arrest. No AI loots a body. **The "40% capture on a killing blow" is a design rule
  in Base Building's doc, not code.**
- **Zombie bites are a clip name.** Zombie damage is the unarmed melee row; nothing infects. Every eligible human
  corpse turns in 5-30 s (`DeathTurnService`), because `HeadDestroyed` is never set.
- **Saves hold HP only.** `health` on `PlayerSaveData` / `SquadMemberSaveData`; `SetHealth(0)` marks a unit dead
  silently on load. KO state is not saved.

### 1.2 Files and owners

| Area | Files (live) | Owner chat |
|---|---|---|
| HP, death, resistance | `03_Characters/Stats/UnitHealth.cs` (257 lines), `UnitInterfaces.cs:17-23` (`IDamageable`) | **this chat** after the refactor (unowned today) |
| Max HP and damage reduction | `UnitStats.Health.cs:23-45` (Str × Con), `UnitStats.Effects.cs:42-47` (Constitution reduction up to 50%) | Skill plan |
| Damage routing | `05_Combat/Core/DamageSystem.cs` (19 call sites; ranged XP at 174-198) | **this chat** for routing; Weapons-guns for ranged XP |
| Melee resolution, crits, takedowns | `CombatEncounterManager.{Melee,Resolution,Takedown}.cs` | Squad melee (resolution); Melee Weapons (Melee/Takedown/KoBody partials) |
| Knockout, tie, downed query, kill-the-downed, `ko_body` | `UnitKnockout.cs` + p7: `UnitRestraint`, `UnitIncapacitation`, `KoBodyRules`, `KoBodyInteractionProvider` | Melee Weapons |
| Guns, projectiles, explosives | `WeaponSystem.Firearm.Shot.cs:270-293`, `Projectile.cs:309`, `.Explosive.cs:200` | Weapons-guns |
| Stealth takedown entry, KO memory | `StealthActions.cs`, `PerceptionService.Knockout.cs`, `MeleeDownedQuery.cs` | Stealth |
| Zombie attack, turning, collapse | `ZombieStateMachine.Combat.cs`, `DeathTurnService*.cs`, `OutbreakCollapseDirector.cs:201` | UMA Zombies |
| Corpse loot, body loot | `DeathDropsBehaviour.cs`, `UnitLootDropper.cs`, `LootBodyInteractionProvider.cs`, `EconomyService.cs:50,250-272` | Inventory, Money trade |
| Medical items, heal | `ItemDefinition.cs:155` (`healAmount`), `med_*.asset` ×8, `UnitInventory.ConsumeItem:170` | Inventory, Crafting |
| Squad roster, dead member | `SquadMember.cs:29-36,151-154,240-245`, `SquadManager.cs:139-164,445-461` | Squad Jobs |
| Saves | `PlayerSaveData.cs:38,53`, `PlayerSaveProvider.{Load,Save}.cs`, `SaveMigrationService.cs:11` (v6) | Save chat |
| Person records | `PopulationStore.cs`, `PersonState` (Alive..Sheltering, no captive, no health) | Population Sim |
| Police | `PoliceOfficerBrain.cs`, `WantedService.cs:446-463` | Wanted Police |
| Vehicles, riding damage | `DrivableVehicle.RunOver.cs:93`, `.Collision.cs:211`, `RideableHorse*.cs` | Vehicle Driving, Riding |
| HUD downed flag | `HUDManager.cs:189` (reads `IsDead`) | HUD |

### 1.3 Faults found on the way (fix as part of this work)

1. `Revive` sets `IsDead = true` for 1.5 s to fake invulnerability (`UnitHealth.cs:248-255`).
2. `SetHealth(0)` marks a unit dead without `Died` or `UnitDeathEvent` (`UnitHealth.cs:211-215`). With KO, effective
   HP ≤ 0 is a living state, so this must change before saves carry KO.
3. Direct `TakeDamage` callers skip resistance (applied only in `DamageSystem.cs:47`). Units are reached only through
   `DamageSystem` today, so this is latent.
4. `EconomyService.RegisterDownedQuery` is never registered (`EconomyService.cs:50`). p7's `ko_body` path replaces it.
5. A dead human keeps its `NavMeshAgent` enabled (`UnitController.cs:242-249`) and stays on the roster as
   `SquadUnitState.Dead`.
6. The melee knockback roll runs after a lethal hit with no alive check (`Resolution.cs:360-372`).

---

## 2. Body parts and states

**Per-limb health from the start** (user, Q4: "Per limb now"). Six body parts each carry their own HP. Damage
on each part is split into **wound** and **stun**: stun comes back in seconds, wounds take hours and bleed. That
split is what makes blunt weapons knock out and blades kill. Blood and bleeding stay body-wide.

| `BodyPart` (byte, explicit values, append-only; `None = 255` means "resolve it", never saved) | Max HP (× MaxHp / 100) | At ≤ 0 effective HP |
|---|---:|---|
| Head (0) | 35 | **knocked out**; decides death with Torso |
| Torso (1) | 45 | **knocked out**; decides death with Head |
| LeftArm (2) | 35 | crippled |
| RightArm (3) | 35 | crippled (the weapon arm) |
| LeftLeg (4) | 40 | crippled |
| RightLeg (5) | 40 | crippled |

The sizes keep **time to knockout close to today's single 100 HP pool**. With the hit spread in §2.3 (torso 40%),
the torso falls after ~112 total damage. Squad melee re-checks D17 with the limb model (§6).

```
                 hit, head and torso > 0                 first aid / clotting
  Healthy ───────────────────────► Wounded ◄──────────────────────────────┐
     ▲                               │  head or torso ≤ 0 (no crit)         │
     │ every part ≥ 50%, blood ≥ 70  │  or blood ≤ 40                        │
     │                               ▼                                       │
     │                         KnockedOut ──── projected blood < death line ─► BleedingOut
     │                          │   │  ▲                                  │   │
     │       wake gate passes   │   │  └──────── treated ─────────────────┘   │
     └──── Waking ◄─────────────┘   │                                         │
           (get-up + groggy)        │ head/torso damage while out past floor   │ blood ≤ death line
                                    ▼                                         ▼
                                   Dead ◄── critical on the downing hit ───── (any conscious state)
```

`HealthState` (pure, `Zombera.Core`): `Healthy = 0, Wounded = 1, KnockedOut = 2, BleedingOut = 3, Waking = 4,
Dead = 5`. It is a **derived view**, never stored. Crippled limbs are flags derived the same way.

### 2.1 Vitals

| Field | Meaning | Default |
|---|---|---|
| `MaxHp` | today's `maxHealth` (Strength × Constitution scaled, `UnitStats.Health.cs:28-30`); scales every part | 100 |
| `PartWound[6]`, `PartStun[6]` | lasting and temporary damage per part | 0 |
| `BloodLost` | 0 up; blood = 100 - lost, so blood **can go negative** (stored as *lost* so an old save reads full blood) | 0 |
| `BleedRate` | body-wide blood per second, decays by clotting | 0 |
| `Splinted` | 6 bits: a splint on a crippled limb | 0 |
| Part HP | `partMax - wound - stun` | |
| `CurrentHealth` (legacy readers, HUD summary) | `MaxHp × min(head01, torso01)` | |

`con` below is `SkillProgressionCurve.Eased(Constitution)` (0 at L1, 1 at L100). Toughness is retired
(`UnitStatTypes.cs:38-52`); Constitution carries these, as the skill plan agreed.

### 2.2 Rules

| Rule | Value (P0 starting point, tuned by the §6 sim) |
|---|---|
| **KO line** | head or torso part HP ≤ 0, or blood ≤ 40 |
| **Death floor** | head or torso `wound ≥ partMax × (1 + lerp(0.5, 1.0, con))` |
| **The downing hit never kills** unless it is a critical | it clamps the part's wound to one below its death floor |
| **Critical** | rolled once, only on the hit that would take a conscious human's head or torso to ≤ 0. A crit kills outright. Head ×2 chance |
| **Limb hits** | never down and never crit. A limb at ≤ 0 is **crippled**. Wound past `-partMax` on a limb spills half into the torso (no amputation, Q6 decided; later) |
| **Stun from limb hits** | half stays on the limb, half goes to the torso as shock; **Electric** puts all its stun on the torso, wherever it hits. **Blunt/Unarmed to the head**: stun share +0.2 (the knockout blow) |
| **Damage while out** | wound × the weapon's *downed multiplier* (§3), stun × 0.25 counts as wound. Head or torso past its floor = dead |
| **Bleeding** | each hit adds `wound × bleedPerWound × bleedMultiplier` (§3) to the body-wide `BleedRate`. Blood falls by `BleedRate` per second |
| **Clotting** | `BleedRate` halves every `lerp(120, 60, con)` s; below 0.01/s it stops |
| **Bleed-out** | dead at blood ≤ `-lerp(0, 40, con)`: a tough body has a reserve below zero. *BleedingOut* = out, and `blood - BleedRate × halfLife / ln 2` is below that death line |
| **Stun recovery** | `lerp(1.0, 2.0, con)` HP/s per part, always |
| **Recovery while out** | head and torso wound heal `lerp(0.25, 0.6, con)` HP/s while out and not bleeding (the body's "second wind"); limbs heal at the normal rate |
| **Wake gate** | out at least the minimum (`lerp(60, 30, con)` s for trauma; the timer for takedowns), head and torso ≥ 5% of their max, blood ≥ `lerp(30, -20, con)`. A tough one wakes at deeply negative blood, still bleeding, and can **bandage themselves** |
| **Self-treatment on waking** | a woken unit that is still bleeding and carries a bandage treats itself first (squad: automatic; the player can cancel), if it has a working arm |
| **Re-knockout** | a downing hit on someone who woke in the last 5 min knocks them out again for a set `lerp(45, 20, con)` s minimum (on top of the gate); the crit roll still applies |
| **Waking** | p7's get-up clip, then *groggy* 20 s: ×0.7 move, no sprint, no attack |
| **Wounded** | any part < 50% or blood < 70. Wounds heal `lerp(10, 25, con)`% of part max per game hour when not bleeding; ×3 in a bed (later) |
| **Crippled → usable** | a crippled limb works again when its wound heals back to 30% of its max. A **splint** (`med_splint`, first aid) makes it usable at half strength while it heals |
| **Blood regen** | 5 per game hour when not bleeding |
| **Zombies** | single HP, die at 0, never KO, never bleed (p7 `NoKnockoutOnZombie`). Q7 decided: `HitLocationRules` runs for zombies too, and a Head hit deals ×1.5; no other part matters. Crawlers later |
| **Animals** | out of scope; Wildlife decides (default: zombie rules) |

### 2.3 Where a hit lands

Pure `HitLocationRules` (Core) returns a `BodyPart` from one of these inputs. No new colliders (Q5, decided).

| Source | Input | Rule |
|---|---|---|
| Guns, projectiles, lance | the hit point on the unit's capsule | height on the capsule (0 = feet, 1 = top): ≥ 0.86 Head; 0.50-0.86 Torso, or an Arm when the point is more than 55% of the radius off the centre line (side from the defender's right vector, flipped when hit from behind); < 0.50 a Leg by side (near centre: either, seeded) |
| Melee (dice today, traces after Squad melee's S2) | swing style + attacker skill + seed | Overhead: head 25, torso 45, arms 30. Horizontal: head 10, torso 45, arms 35, legs 10. Thrust: head 10, torso 60, arms 15, legs 15. Low sweep: torso 20, arms 10, legs 70. Zombie swipe: head 10, torso 40, arms 35, legs 15. Zombie bite: head 10, torso 40, arms 50. Animal bite (Wildlife's call; suggested): torso 20, arms 30, legs 50. Skill aims (dice path only): head and torso weight × (1 + 0.5 × Eased(skill)). Once baked traces exist they give a point, and the point rule is used |
| Squad melee's traced path (S1 action core) | `MeleeActions.BodyZone` + `HitSide` | Head → Head; Legs → the leg on that side (Front/Back → the attacker's weapon side); Torso with Left/Right → that arm 50% of the time, otherwise Torso; Torso Front/Back → Torso. S2 adds real arm capsules and drops the 50% rule. Skill acts through the brain's swing choice, not the weight multiplier |
| A downed body | seed | head 25, torso 55, arms 10, legs 10 |

Style rows (Squad melee's `CombatAttackStyle`): **Overhead** SwordHeavyA/B, BluntHeavy, ImprovisedHeavy, Uppercut; **Horizontal** SwordSlash, SwordLightB/C/D, BluntLight, ImprovisedLight, Hook, Combo; **Thrust** Jab, Cross; **Low sweep** LowKick, Knee; **Zombie swipe** ZombieScratch, Unknown; **Zombie bite** ZombieBite. `HitLocationRules` is pure and allocation-free, with a caller-owned `uint` RNG state (the sim runs 20 seeds per cell). A caller that already knows the part (the traced path) sets `HitContext.Part`, and resolution is skipped; there is one damage route, `DamageSystem.ApplyHit`, not a second part-aware overload. CEM's private `ApplyResolvedDamage` gains a last optional `BodyPart part = BodyPart.None` forwarded into `HitContext.Part`. **A zero-damage contact** (a parried hit) passes through for events and reactions but creates no wound, no bleeding, no lethality roll, and does not count as a hit for the re-KO window.

Average spread in a straight fight: about head 10%, torso 40%, arms 30%, legs 20%. Shotgun pellets already merge
into one hit per victim per shot; the part comes from the **first pellet's** hit point (one stored field; a majority vote isn't worth it in v1).

**Cost of the alternative**, six limb colliders per unit on bones: ~200 visible units × 6 = 1,200 bone-following
colliders synced every frame, a new physics layer for every gun and lance query, per-avatar setup on live UMA
humans (rigs differ), and nothing for melee, which is a dice roll until S2's traces. The point rule costs one
transform and a few compares per hit, works for melee, and needs no physics. Revisit colliders only if the
player's direct-control aiming needs exact limbs.

### 2.4 What damaged limbs do

| Part state | Effect |
|---|---|
| Leg damaged | move × (0.8 + 0.2 × leg01) for the worse leg |
| One leg crippled | limp: × 0.4, no sprint, no dodge |
| Both legs crippled | **cannot walk**: crawl × 0.15, can still be carried |
| Weapon arm damaged | attack speed and melee damage × (0.8 + 0.2 × arm01); gun spread cone × (1 + 0.25 × (1 - arm01)) |
| Weapon arm crippled | **drops the weapon** to the ground as a lootable, saved pickup (inventory drop path, `PickupSaveProvider`); guns then run the out-of-ammo state with reason `ArmCrippled` (melee swap or retreat). Until the off-hand phase, the unit **fights unarmed with the good arm**: WoundKind Unarmed, the good arm's factor, ×0.7 off-hand. Draw and hold are gated on `LimbCrippled`/`LimbRestored`. **Off-hand phase (Weapons-guns, after `ApplyHit`):** one-handed weapons in the left hand, `WeaponSystem.InOffHand`; pistols -30% (cone), melee ×0.7 hit and damage |
| Off arm crippled | no two-handed weapons, no shield, no carrying bodies |
| Both arms crippled | no attacks, no first aid on others, no carrying, no looting |
| Head damaged | gun spread cone ÷ (0.85 + 0.15 × head01) (up to ×1.18 wider); perception × (0.85 + 0.15 × head01) |
| Torso damaged | stamina regen × (0.7 + 0.3 × torso01) |

All of it is pure (`LimbEffects` in Core). Movement owners read one multiplier set per unit; nothing per frame.
Owners: Melee applies the arm factor, the ×0.7 off-hand multiplier, the two-handed rule (`MeleeWeaponData.twoHanded`:
SledgeHammer, Spear and SpikedBat today) and "no attacks" in its pure model. Dropping the weapon on a
crippled arm and the off-hand state are WeaponSystem's (Weapons-guns); the equip refusal is Inventory's: a pure
`IEquipGate.Allows(EquipSlot, bool twoHanded)` in Core, implemented by the health component from `LimbEffects`, checked
in `UnitEquipment.Equip` (`EquipResult.DeniedByLimb`). On `LimbCrippled` Inventory unequips what is no longer allowed
into the bag, except the right-hand weapon, which Weapons-guns drops. Two-handed comes from `MeleeWeaponData.twoHanded`
and `WeaponData.TwoHanded` (Weapons-guns, after P1): read-only, derived from the firearm class (Rifle, Shotgun, LMG,
50_Cal, RPG and the crossbow true; pistols, Revolver and Uzi false) with an optional serialized override. Melee reads `WeaponSystem.InOffHand`. The left-hand grip is the hand-pose chat's: `HandPoseInput.OffHand` mirrors one-hand grips
(Melee1H Grip, Pistol TriggerGrip) to the left hand, planned once Weapons exposes the flag.

### 2.5 Worked examples

MaxHp 100, Constitution 1, no first aid:

- **Clubbed by an amateur bandit:** blunt 12 per hit, 60% stun. Arm hits numb the arms, torso hits stack shock.
  Down after ~9-10 hits, often with a numb arm; bleeding 0.08/s clots in ~2 min. Wakes after 60-90 s, robbed.
- **Cut down by a raider's machete:** blade 18. Down after ~6 hits; one arm usually deep-cut, often crippled.
  Bleeding ~1.0/s: **BleedingOut**, dead in ~90 s unless bandaged.
- **Shot three times:** bullets are 95% wound. One 35 leg hit leaves the leg at 5 HP (limping hard); a second cripples it.
  Bleeds out in about 80 s untreated. A head shot that downs has a 12% crit chance at L1.
- **Spiked bat (hybrid):** Blunt with bleed ×8. Knocks out like a club, bleeds ~0.7/s. A Constitution-1 victim dies in
  about 5 minutes untreated; a Constitution-100 victim wakes after ~30 s still bleeding and can bandage themselves.
- **Downed by zombies:** three zombies feeding at 8 per swipe, 80% of it on head and torso: past the torso floor in
  about 3 s.

---

## 3. Lethal and subduing weapons

Every damage source carries a **`WoundKind`** (new, pure, `Zombera.Core`; append-only byte). It is separate from
`DamageType`, which stays the resistance index (`Generic, Melee, Ranged, Explosion, Fire`).

| WoundKind (value) | Stun share | Bleed per wound HP | Crit on the downing hit, L1 → L100 | Downed × | Bias |
|---|---:|---:|---:|---:|---|
| Generic (0) | 0.30 | 0.005 | 3% → 10% | 1.0 | legacy callers, mixed |
| Blunt (1) | 0.60 | 0.002 | 1% → 5% | 0.75 | **subdue** |
| Blade (2) | 0.10 | 0.010 | 4% → 15% | 1.5 | **kill** |
| Pierce (3): spear, arrow, bolt | 0.10 | 0.012 | 4% → 15% | 1.5 | **kill** |
| Bullet (4) | 0.05 | 0.012 | 6% → 20% (Shooting) | 2.0 | **kill** |
| Explosive (5) | 0.30 | 0.008 | always inside 40% of the radius, else 10% | 1.5 | kill |
| Fire (6) | 0 | 0 | 0 | 1.0 | burns, no bleed |
| Unarmed (7) | 0.80 | 0 | 0.5% → 2% | 0.5 | **subdue** |
| Electric (8): stun baton, taser | 1.00 | 0 | 0 | 0 (cannot kill a downed person) | **subdue only** |
| ZombieClaw (9) | 0.25 | 0.004 | 0 | 1.0 | zombies kill by feeding |
| ZombieBite (10) | 0 | 0.010 | 0 | 1.5 | |
| Impact (11): run-over, trample, crash | 0.50 | 0.003 | crit when the source says so (e.g. vehicle > 40 km/h) | 1.0 | |

Crit chance uses the attacker's **effective** level (`UnitStats.GetEffectiveLevel(key)`, speciality-aware) through
`SkillProgressionCurve.Eased`, looked up by one helper `WeaponSkillKeys.For(category)`: Blades 29, Blunt 30 (Melee);
Pistols 26, Rifles 27, Shotguns 28 (Shooting); polearms and fists use Melee, bows and thrown items Shooting/Melee,
until their claimed keys land. Squad melee's damage crit (5% × 1.5) stays a **separate** roll: it is rolled first
and decides whether the hit downs the target, then the lethality roll runs only on the downing hit.

**One shared type.** `WoundKind` is the only per-weapon tag. Its profile carries the lethal/subdue bias
(`WoundProfile.Bias`, read-only, for UI), so there is no weapon-level `HarmIntent` or `DamageIntent`; both proposals
are dropped (Melee and Weapons-guns agreed). The **attacker's** choice is the separate `CombatIntent` below.

**Per-weapon bleed (hybrids).** `MeleeWeaponData` and `WeaponData` gain two optional fields: `woundKind` (override
of the class default) and `bleedMultiplier` (default 1, scales the kind's bleed per wound HP). The spiked bat is
Blunt × 8: it knocks out like a club and bleeds like a blade. A machete with a blunt back stays Blade.

**Mapping (agreed with the weapon owners):** `MeleeClass` Blade → Blade, Blunt → Blunt, Lance → Pierce, Improvised
→ Blunt, Unarmed → Unarmed; the live Spear (class Blade) gets the Pierce override; all firearms → Bullet (one hit and
one crit roll per shot per victim, as `ShotVictimAggregator` already merges pellets); bows, crossbows and thrown items
→ Pierce; RPG/grenade → Explosive; zombie scratch → ZombieClaw, bite clip → ZombieBite (ratio stays 80/20).

**New content:** stun baton (Melee: `MeleeClass.Blunt` + `woundKind` Electric; model and item from Weapons/Crafting,
later), taser (Weapons-guns: single shot, 7 m, Electric 60 stun, 2 s reload, `ammo_taser_cartridge`), beanbag
shotgun (Weapons-guns: `woundKind` Blunt, own ammo). The pure rules handle all of them from P0.

**Intent** (attacker-side: enum `CombatIntent { Default = 0, Subdue = 1, Kill = 2 }` in Core, held by a
`UnitCombatIntent` component on the attacker; absent = Default). Faction sets the default (bandits Default, Army and
Special Ops Kill once hostile, police Subdue below shoot-on-sight); squad orders override it. One pure predicate,
`KnockoutTargetRules.MayTarget(intent, targetDowned, attackerIsZombie)`, is used by every target picker; zombies
always may. A Subdue hit never kills a conscious target directly (crit 0), but its bleeding can still kill later;
Electric can never kill.

| Intent | Targets a downed human? | Crit on the downing hit | Who uses it |
|---|---|---|---|
| Default | no, moves on (stray hits still land) | as the table | bandits, civilians, the squad by default |
| Subdue | never | **0**: every downing hit is a KO | squad on the Subdue order, police, prison guards |
| Kill | yes, finishes them | ×2, capped at 50% | squad on a Kill order, government army, vendettas |

Subdue with a sword still cuts, so the target can bleed out. The order panel warns when a Subdue squad holds blades
or guns. Melee Weapons' planned `NonLethalGate` (blunt/unarmed clamp to 1 HP) is **superseded**: Blunt/Unarmed/Electric
profiles plus Subdue intent do the same job inside one rule.

**Bandits favour blunt.** They fight on Default intent (no finishing blows), so how lethal a bandit group is comes
from its loadout. Proposed for Faction Presence's tiers, matching their distance gradient:

| Tier | Blunt or unarmed | Blades | Guns |
|---|---:|---:|---:|
| Amateur gangs (0-35%) | 70% | 30% | 0 |
| Thugs | 50% | 50% | 0 |
| Raider crews | 30% | 55% | 15% |
| Warband stronghold | 20% | 50% | 30% |

So near the start a lost fight usually means waking up robbed; far out it usually means bleeding to death.

---

## 4. Who knocks out, who kills, and what happens next

| Attacker | On the downed | Then |
|---|---|---|
| **Bandits** | Default intent: no finishing blows | once no awake hostile (zombies included) is within 30 m, **loot** every downed enemy (bag, equipped weapon, armour and money, through p7's `ko_body` loot service); otherwise they disengage without looting. Then Base Building's carry-off roll (`CarryOffChance` 0.5 per KO'd victim, caps 1 per 2 living raiders and 4 per site), then back to the anchor. They never bandage strangers; a carried captive who bleeds out dies on the way. Captives are carried as data and wake at the camp |
| **Police and capture-duty Government** | Subdue intent (Default at 4+ stars, AtWar, or a target fighting on below 25% HP); taser, then pistol; beanbag in car crews | a downed or tied suspect is arrested (Wanted owns jail and stop) |
| **Government army** | Kill intent | finish, loot later |
| **Zombies** | always attack downed humans (p7 rule) | **feed**: damage while out kills in seconds, then `ZombieState.Feed` (appended at the end of the enum) for 20-40 s, ignoring targets beyond ~6 m. A feeding zombie breaks off at once when it takes damage or a living unit comes within ~2 m. Feeding zombies count as engaged in the Z200 budget. The corpse turns per UMA Zombies' rules |
| **The squad** | Default | the player chooses: loot (tap E), tie or kill (hold E), treat an ally (new `Treat` choice) |

**Zombies (proposal for UMA Zombies):** no infection mechanic now. A zombie hit is ordinary damage
(ZombieClaw/ZombieBite); a human downed by zombies is eaten (damage while out) and then turns like any other corpse.
Today's "squad is excluded from turning" default should flip for the Kenshi feel: a squad member killed by
zombies rises as a zombie (Q3). Cost (UMA Zombies): a squad member is a live UMA avatar, not a baked twin, so it
needs a runtime zombie look (the approved grey skin as a shared colour plus one regenerate). That is new work for
UMA Zombies: `ZombieTurnLook.TryApplyToLiveAvatar(Unit)` (false → generic baked zombie), with the skin maths moved
from its Editor assembly into Core so bake and live share one function. Health owns the squad-member branch in
`DeathTurnService` (brain and component swap, stacked and reviewed by UMA Zombies). Squad members only; the player
follows `TurnRules`' `_turnPlayerOnDeath`. A killing head hit on a human sets `TurnEligibility.HeadDestroyed`.

**A downed leader is downed, not dead,** when the player wins too: the player chooses loot, tie, kill or capture
(Squad melee, Prison).

**Capture starts from KO.** Base Building's "a killing blow becomes a capture 40% of the time" is re-based: a raid's
capture roll runs on **knocked-out** victims after looting, never on a death. Prison and Population's `captured`
list takes knocked-out victims only.

**First aid.** `FirstAidRules.Treat(medicLevel, kitKind, bleedRate)` (pure):

| | L1 | L50 | L100 |
|---|---:|---:|---:|
| Time (bandage) | 12 s | 6 s | 4 s |
| Bleed removed | 60% | 95% | 100% |
| Medkit | as bandage, plus heals `healAmount × GetMedicalHealMultiplier` over 30 s | | |

- Needs a medical item from the medic's or patient's bag: `med_bandage`, `med_gauze` (×0.7), `med_medkit`,
  `med_suture_kit` (×1.2, removes all bleeding at any level). With no item, a torn shirt does ×0.5 (later).
- Self-treatment only while conscious. Treating a knocked-out ally makes them stop BleedingOut; they still wake on
  the wake gate.
- Medical XP goes through the existing `RecordHealApplied`, after converting bleeding stopped into HP-equivalent
  units (1 blood/s stopped = 20 HP healed, to be checked against skill plan §10a so L100 still takes ~400 active
  hours). Anti-farm: no XP for treating a wound you caused, and XP falls off when the same patient is treated again
  within 5 minutes.
- **No XP for being knocked out**, nor for time spent out. Constitution keeps its existing XP from surviving damage
  (`UnitHealth.cs:95`); nothing is added on top.
- Carrying a body neither pauses nor speeds bleeding.
- Entry points:
  - `ko_body` hold-E `Treat` on an ally (Melee Weapons' `KoBodyInteractionProvider`). Treat is first-focused for
    allies (squad members or the same faction); Cancel is always there and Kill is never first-focused.
  - A `Treat` order.
  - A **`treat` board job** in the job board's existing Medic column (Squad Jobs). It is posted when a squad member
    goes down or starts bleeding and cancelled when they recover or die. The bandage is reserved through Inventory.
    Who treats follows the player's Medic priorities.
  - The board gives no work to units in combat, so **no treating during a fight**: it starts when the fight ends
    (recommended default; mid-fight medics would need a combat reaction, which is later).

---

## 5. Control, captives and the squad wipe

**Controllability.** While out: selectable, orders refused (p7), HUD shows the state, blood and a wake estimate.
When the wake gate passes, `KnockoutEnded` fires and control returns after the get-up. The same holds for:

- **A tied unit:** awake, still restrained (p7: tie outlives wake). It can only `Struggle` (Prison owns the chance;
  proposal Strength + Agility vs the tier who tied it) or wait to be freed.
- **A captive in a cage** (Squad Jobs' `SquadMemberStatus.Captive`, Prison's hold): controllable once awake, with
  breakout and wait orders only, exactly as agreed with Prison.
- **Roster while out:** knocked out is a **flag, not a status** (a captive can be knocked out too). The roster reads
  `IsKnockedOut` from the health state: set on `UnitKnockedOut`, cleared on `KnockoutEnded`, and recomputed from
  `koSecondsLeft > 0` on load. `SquadMemberStatus` value 2 stays reserved and is never written. The order gate is
  Captive OR knocked out; `HasMemberAbleToAct` counts Active and not knocked out.
  The unit stays selectable, every order is refused, its board claims are released
  (`InterruptReason.Suspended`), auto-engage and formations skip it, and it still counts against the cap.
- **Dead members** are unregistered on `UnitDeathEvent` (Squad Jobs raises `MemberDied(unitId, name)`), not kept as
  a status. A fallen-members list for UI is a later save record.
- **`UnitHealth.CanWalk`** (false with both legs crippled): the job board treats it as not eligible for any job (every
  job needs travel); a crawler's claims stay released until it can walk. The treat job prefers splinting it.
- **Cheap downed check:** `UnitHealth.IsDowned` is a cached bool (set on KO, tie, wake and free events), so hot paths
  such as Squad melee's brain don't call component lookups.
- **Carried and wakes:** dropped. Free unless tied (Prison/Population carry seam).

**Squad wipe (decided, Q2).** Inputs from Squad Jobs: `SquadManager.HasLivingMember()`,
`SquadManager.HasMemberAbleToAct()` and `event Action<bool> AbleToActChanged` (no polling). When no member of the
**active squad** can act (every one is downed, tied, captive or dead):

1. The camera stays on them and **time runs at the speed the player has selected** (no forced speed-up; user, Q2).
2. The world resolves it Kenshi-style: bandits loot everyone and carry some off; zombies eat them; police arrest; if
   nobody is there, they lie there until the wake gate or bleed-out decides.
3. **No game over while any roster member lives**, captives included: someone at the base, or a captive who can try a
   breakout, keeps the game going.
4. **Game over only when everybody is dead**, with "continue as a new survivor in this world" (keeps the world and
   standing) or load. No autosave on a wipe.

---

## 6. Effect on combat tuning (D17 and §12)

- **The KO line sits exactly where death used to be (HP 0).** So the D17 win table (vs zombies) does not move: a
  "loss" becomes *downed*, and zombies then feed, so the result is the same death a few seconds later. The
  median-survival column measures time to downed.
- **Bleeding during a fight can knock someone out early** (blood ≤ 40) and would move D17. Constraint for the sim:
  ZombieClaw bleed stays small enough that the L100 vs 20 fight (30-90 s, ≥ 40% HP) never reaches blood 40. Squad
  melee re-checks the table with the blood model in S2's sim (P5 below).
- **Limbs change fights** (user, Q4). Part sizes keep the time to knockout near today's 100 HP, but crippled arms
  lower damage and crippled legs stop footwork, so long fights (L100 vs 20) and low-level fights move. Squad melee expects time to KO about +12% and the mid-level
  crowd cells (L30-L50 vs 5-10) to drop, because a crippled weapon arm snowballs; it reports that rather than tuning it
  away. Squad melee
  re-runs D17 and §12 with `HitLocationRules` + `LimbEffects` linked from P0, and reports every cell that moves by
  more than its ±10 tolerance before anything is retuned. Feed constraint for L100 vs 20: no arm crippled in the
  median run.
- **Fights vs humans (§12 leader targets)**: a loss is a KO. The new number is the **death share of lost fights**.
  Targets for the lethality sim (1v1, L1 defender, no first aid, Default intent):

| Attacker's weapon | Attacker L1 | L50 | L100 | With a bandage within 60 s |
|---|---:|---:|---:|---:|
| Unarmed | 0% | 0% | 2% | 0% |
| Blunt | 2% | 4% | 8% | ≤ 5% |
| Electric | 0% | 0% | 0% | 0% |
| Blunt + bleed (spiked bat ×8) | 30% | 40% | 50% | ≤ 8% |
| Blade | 40% | 50% | 65% | ≤ 15% (crits only) |
| Bullet | 50% | 60% | 75% | ≤ 20% |
| Zombies (any) | 100% unless the fight is won around them | | | |

  A leader's win over the player is therefore a KO plus robbery with blunt, and usually death with blades or guns
  unless the squad bandages them. Agreed with Squad melee (§9).

---

## 7. Saves and migration

- **Squad and player** (`PlayerSaveData`, `SquadMemberSaveData`), additive fields, JsonUtility defaults are safe:
  `healthModel` (int, 0 = legacy), `partWound` and `partStun` (float[6], indexed by `BodyPart`), `splinted` (int bits),
  `bloodLost`, `bleedRate`, `koSecondsLeft` (0 = awake),
  `koCause` (byte, explicit values `Takedown = 0, Trauma = 1, BloodLoss = 2`), plus Melee's `tied` (bool).
  `dead` (bool) goes on `PlayerSaveData` only: Squad Jobs unregisters dead members, so a squad row is never dead.
  - `healthModel` 0 (old save): the old fraction `health / max` goes onto the torso (torso wound = (1 - fraction) ×
    torso max), every other part whole, everything else 0; `health ≤ 0` means dead (today's meaning). **Legacy is
    decided by `healthModel`, never by array length**; the arrays have no initializer. JsonUtility turns null into a
    length-0 array on every round trip, so tests cover length 0 as well as null. A longer array (a future 7th part)
    is accepted and the extra entries ignored.
  - `BodyPart` values are part of the save format: explicit `= 0..5`, never reordered, append-only.
    The max must be the restored max: this provider runs after the stats provider (descending `Priority`).
  - `healthModel` 2: head or torso ≤ 0 with `koSecondsLeft > 0` restores **knocked out** with the saved seconds left.
    `SetHealth` stops inferring death. Both directions go through one struct: `UnitHealth.CaptureVitals(out VitalsSave)`
    and `UnitHealth.RestoreVitals(in VitalsSave)`. Squad Jobs' apply order: body spawn, id, stats (max HP),
    `RestoreVitals`, then roster status (which reads `IsKnockedOut` afterwards).
  - **One source of truth:** the health fields decide knocked out (and, for the player, dead). Squad Jobs' saved
    `status` keeps Captive and Active; on load, `KnockedOut` is recomputed from `koSecondsLeft`, never read from
    `status`.
  - Times are saved as seconds left, never `Time.time`.
  - `npcKey` and `npcProfileJson` on `SquadMemberSaveData` keep no initializers (NPC Dialogue's test).
  - Tests that need files use the `SaveFolderRig` pattern (`Assets/Tests/EditMode/Save`), never the real Saves folder.
- **Owners:** Save chat owns only the `SaveSystem` file layer and agreed the fields. `PlayerSaveProvider` (the
  provider-side restore) is **Squad Jobs'** (GrandPlan). `PlayerSaveData` and the provider are in `Zombera.Gameplay`
  (no asmdef under `01_Core`), and so is `VitalsSave`, next to `UnitHealth`.
- **Zombies** (`ZombieSaveData`): unchanged.
- **NPCs off-screen** (Population): KO is not persisted and there is no flag (8 is taken by `RaidReserved`; a future
  marker would be 16). A despawning NPC reports `alive = true` through `PersonDespawned` unless it is BleedingOut,
  in which case it resolves as dead (`alive = false`, which triggers promotion). This applies to every NPC, not
  only captives. For a carried captive, the raid puts the id in `killed` instead of `captured`.
- Save version: no bump; `SaveMigrationService.CurrentVersion` stays 6 (Save chat agreed).

---

## 8. Phased plan, pure rules first

| Phase | What | Proof |
|---|---|---|
| **P0 pure rules** (offline) | `Assets/01_Game/00_Framework/Core/Health/` (`Zombera.Core`, ns `Zombera.Health`): `VitalsState`, `BodyPart`, `BodyPartTable`, `HitLocationRules`, `LimbEffects`, `WoundKind`, `WoundProfile` + table, `CombatIntent`, `HitInput`/`HitOutcome`, `HealthRules.ResolveHit`, `HealthRules.Tick`, `WakeRules`, `CriticalRules`, `FirstAidRules`, `KnockoutTargetRules`, `HealthStateClassifier`, `SquadWipeRules`, `VitalsSaveMapping` (legacy → model 2). Every file < 500 lines, every method < 15 complexity, 0 allocations per tick | lab `A:\ZomberaTemp\health-ko-p0`, NUnit offline: each rule in §2.2-§2.4 and §3 has a failing-first test; hit spreads within ±3 points of §2.3 over 10,000 seeds; the three death routes are the only routes; old-save mapping; plus a **lethality sim** that must hit §6's table within ±10 points over 200 seeds |
| **P1 adapter** | `UnitHealth.Vitals.cs` / `.Knockout.cs` partials; a `VitalsTicker` that ticks only units with bleeding, stun, KO or a deficit at 2 Hz (no per-unit `Update`); `DamageSystem.ApplyHit(UnitHealth, in HitContext)` carrying WoundKind, intent, attacker skill, and a hit point or a swing style for `HitLocationRules`; `LimbEffects` read by movement and weapon owners; old overloads map `DamageType` → Generic/Explosion/Fire. Melee's stacked p7 edits (§10). Faults 1-2 and 6 fixed | offline compile + apply --check on live; one Unity slot: probe KO at 0 HP, crit death, wake, bleed-out, zombie feeding, exactly one `UnitDeathEvent` per death |
| **P2 first aid** | `FirstAid.TryTreat(Unit medic, Unit patient)`, self-treatment on waking, `Treat` on `ko_body` hold-E, item tags (Inventory), `treat` board job (Squad Jobs) | offline; slot shares P3's |
| **P3 AI** | `UnitCombatIntent`; human target filter skips downed unless Kill (Squad melee / AI owners); bandit loot-the-downed and carry-off (Faction Presence, Base Building, Prison); police Subdue (Wanted); zombie feeding (UMA Zombies) | per owner, offline first |
| **P4 saves** | §7 fields (Save chat, Squad Jobs restore, Population) | offline round trip of every state; 15 user saves hash-checked in the slot |
| **P5 tuning** | Squad melee re-runs D17 and §12 with the blood and limb models; WoundKind numbers retuned to §6 | sim tables |
| **P6 squad wipe + HUD** | §5 wipe flow, HUD blood bar and wake estimate | slot |
| Later | electric content, amputation and prosthetics (Q6), limb colliders if aiming needs them (Q5), infection, beds | |

P0 needs no Unity slot and touches no live file.

---

## 9. Seams

| Owner | Agreed (2026-11-03) |
|---|---|
| Melee Weapons | **Agreed, re-confirmed for per-limb.** p7 stays authoritative (`UnitKnockout.IsOut`, `UnitIncapacitation.IsDowned`). Health ships, stacked on p7's squashed stack: `Apply(minSeconds, KnockoutCause, Unit by)`, `IKnockoutWakeGate` (reads head and torso), `UnitKnockedOut {Target, Cause, By}` once per Apply. Full-HP takedown timings unchanged, proved offline. `TryKillIncapacitated` stays lethal past the torso floor (one death, source = killer). WoundKind + `woundKind`/`bleedMultiplier`; Spear → Pierce; baton = Blunt + Electric; `Treat` on hold-E. Melee passes a hit location (`FromSwing` now, a point later) and owns the arm factor, off-hand ×0.7, two-handed rule and no-attacks in its pure model |
| Prison | **Agreed** (their hook H2): `IsOut`/`IsDowned`, `HealthState`, Subdue = `UnitCombatIntent`, `FirstAid.TryTreat` before carrying, escape starts on `KnockoutEnded`, re-subdue is the ordinary 0 HP path with Subdue intent. |
| Squad melee | **Agreed, re-confirmed for per-limb.** KO at the old death line; S2 sim models feeding, blood and limbs once P0 exists, and reports every cell outside ±10 before any retune; §12 gets a death-share column; damage crit and lethality crit stay separate (damage first); owns the P3 target filter via Core's `KnockoutTargetRules.MayTarget`; needs `UnitHealth.IsDowned` (cached). Traced zones map to parts (§2.3); its core reads `LimbEffects` for attack speed, damage, the dodge gate and footwork |
| Weapons-guns | **Agreed, re-confirmed for per-limb.** WoundKind, attacker intent, `ApplyHit` on every gun, thrown and close-range path (one hit and one crit per shot per victim); taser and beanbag shotgun. HitContext carries the hit point (first pellet for shotguns) and the shooter position. Arm and head effects on the spread cone (§2.4); a crippled weapon arm drops the weapon as a saved pickup, then the out-of-ammo state (reason `ArmCrippled`); `WeaponSystem.InOffHand` and off-hand pistols (left-hand grips per race, mirrored hold) are their own phase after `ApplyHit`. Explosives split across all 6 parts (torso 40%, the rest even). After P1: read-only `WeaponData.TwoHanded` from the firearm class, with an optional override, for Inventory's `IEquipGate` |
| Base Building | **Agreed.** `CarryOffChance` 0.5 on KO'd victims after looting, never on death; candidates from `UnitKnockedOut` filtered by `IsOut`/`IsDowned` when the party leaves; no bandaging; captives carried as data, wake at camp. Off-screen raids: KO share of "downed" defenders by tier (from §6 and §3's mix): amateur 0.85, thugs 0.75, raiders 0.65, warband 0.60, then a bleed-out roll per captive of 0.3 × the tier's blade + gun share. Bed occupancy `TryGetBedAt` later for ×3 healing. |
| Faction Presence | **Agreed** (their §7a.4): Default intent for bandits; Army/Special Ops Kill once hostile; §3 mix adopted per person at spawn; loot only with no awake hostile within 30 m; KO'd members keep their slot, a finished one counts as Dead. |
| UMA Zombies | **Agreed.** `ZombieState.Feed` appended, with break-off on damage or a living unit within ~2 m; ordinary damage, no infection; supports flipping squad turning, with a runtime-look cost (§4, Q3). P3 after Z200. |
| Skill plan | **Agreed.** Constitution drives everything in §2.2; no XP for being out; Medical XP via `RecordHealApplied` in HP-equivalent units, anti-farm; crits read `GetEffectiveLevel` through one `WeaponSkillKeys` helper. |
| Squad Jobs | **Agreed with their counters:** knocked out is a roster flag read from health (value 2 reserved, never written), §5; a `treat` board job in the Medic column instead of `MemberRolePreference.Medic`; dead members unregistered; `HasLivingMember`, `HasMemberAbleToAct`, `AbleToActChanged`. No treating during combat (board rule). |
| Save chat | **Agreed** with the corrections in §7. |
| Population | **Agreed, re-confirmed for per-limb:** no change. Person records carry no health, NPC KO is not persisted, BleedingOut on despawn resolves dead for every NPC, and crippled limbs are not kept off-screen (a despawned NPC comes back whole) |
| Stealth | **Agreed.** The timed takedown KO uses the `Apply` overload (cause Takedown); the call is in Melee's `CombatEncounterManager.Takedown`, so Stealth changes nothing. Assassinate stays on the same `DamageSystem` route inside the takedown window, so `StealthActions.IsRecentTakedownVictim` keeps skipping it as Murder. A witnessed Trauma KO is **not** reported again: the hits were already reported as Assault, and a BloodLoss KO is nobody's act. Stealth won't subscribe to `UnitKnockedOut`. **Keep working, and announce any rename before the patch lands:** `UnitKnockout.IsOut` true for every cause; `KnockoutEnded` on every wake, any cause; lazy `UnitKnockout` add. |
| Wanted | **Agreed** with amendments. Officers get Subdue below 4 stars and Default at 4+. Every Government responder whose job is capture (police, soldiers, Army QRF, Special Ops at the pay-or-arrest and attack-on-sight bounty tiers) also gets Subdue, switching to Default when the target fights on below 25% HP, when relations are AtWar, or at 4+ stars in the law phase; Wanted sets it at dispatch and on each change. A downed or tied suspect counts as surrendered (`PoliceOfficerBrain.cs:110`) and is arrested through ResolveStop/jail, read via `UnitHealth.IsDowned` (until P1: p7's `UnitIncapacitation.IsDowned`). Loadouts: patrol taser first, then pistol at shoot-on-sight; a car crew's second officer carries the beanbag. Looting a downed non-hostile = `CrimeKind.Pickpocket` (heat 10) if witnessed, never a new robbery kind; killing a downed person stays Murder (60). |

---

## 10. Decisions for the user (via GrandPlan)

Answered 2026-11-03:

| # | Question | Answer |
|---|---|---|
| Q1 | How deadly is losing to bandits with no first aid? | **By weapon** (Recommended): the §6 table, including the death floor |
| Q2 | What happens on a squad wipe? | No game over while any roster member lives; **the game goes on at the selected speed**; game over when everybody dies |
| Q3 | Do squad members killed by zombies rise? | **Yes** (Recommended). UMA Zombies builds the runtime look for live squad avatars |
| Q4 | One HP pool or per-limb? | **Per limb now** (§2) |

Answered 2026-11-03, all three as recommended:

| # | Question | Answer |
|---|---|---|
| Q5 | How do we tell which limb a hit lands on? | **Hit point + tables** (Recommended). **From the hit point on the existing capsule, plus swing tables for melee** (§2.3): no physics cost, works for melee today. Alternative: six bone colliders per unit (~1,200 synced colliders at 200 units, per-avatar setup, nothing for dice melee) |
| Q6 | Can limbs be lost? | **Not now** (Recommended): **crippled limbs heal** (a splint helps). Amputation and prosthetics later, since they need UMA mesh work and new animations. Alternative: Kenshi amputation now |
| Q7 | Do zombies get per-limb health too? | **Head only** (Recommended): zombies keep one HP pool; head hits deal ×1.5, and a killing head hit stops the corpse rising (`TurnEligibility.HeadDestroyed`). Full zombie limbs (crawling zombies) later. Alternative: full limbs now |
