# Squad melee, Mount & Blade / Chivalry style: design for review

Status: **decided 2026-11-03** (user's answers in §9, blood and gore included). S0 and S1 build next, offline first;
G0 follows. No live code exists yet.
Written 2026-11-03 against live `8ac2296a3`. Research notes (five read-only DeepSeek runs, Assets status checked
before and after) are in `A:\ZomberaTemp\squad-melee-research\findings\`, and the clip measurements are in
`anim_ranges.csv` beside them. Every claim below about existing code comes from those notes, with `file:line` there.

The user's ask: *"this is an interesting concept can we make the game more of a mount and blade chivalry system
where our squad member auto battle but use real attack and reactions can you investigate this"*.

---

## 1. The short version

- **Today a melee hit is a dice roll, not a collision.** When a swing starts, one random draw decides hit, graze or
  miss. Melee skill, Strength and the defender's Agility shape the odds. A clock then applies the result at the
  clip's "hit fraction", which is a placeholder number. There are no animation events (0 in all 245 clips measured),
  no weapon colliders and no hitboxes. The only physics on the melee path is a line-of-sight `Linecast`.
- **Guns are already physical** (raycasts per pellet). **Riding's lance already does what this design needs**: it
  sweeps the lance tip from last frame to this frame as a segment and tests it against unit circles. Candidates come
  from `UnitManager`'s spatial grid, with no Physics. It is cheap, deterministic, and the template for melee.
- **A lot of the M&B vocabulary exists in name but not in behaviour.** Block, parry window, dodge with i-frames and
  stamina all work, but **only for the directly controlled unit**: AI never blocks. Blocks check a 120° facing arc,
  never an attack *direction*. Parry stuns the attacker, with no riposte, and its lockout field is never read.
  `StaggerDurationSeconds` has no callers. Fights are **1v1 pairs that take turns** every 1.65 s, any number of
  zombies may attack one survivor at once, and **no hostile human fights in melee** (police shoot only).
- **The animations are better than expected for attacks and worse for defence.** The UAL sword set already ships
  separate **attack and recovery clips** (`Sword_Light_A` 0.37 s + `Sword_Light_A_Rec` 0.50 s, and so on for Light,
  Regular and Heavy). That is exactly the wind-up/release + recovery split a Chivalry state machine needs.
  Hit-reaction clips by body area exist, and so do heavy staggers and knockdowns. **Missing:** directional blocks,
  zombie grab and break-free, mounted swings and a couched-lance pose. Nothing must be bought for the first slice.
- **What fits a squad survival game against mostly zombies** is not a duelling game. Zombies don't block, so the
  M&B layer that matters most is **spacing, reach, swing arcs that can hit two zombies (or a squadmate), staggers,
  knockdowns, shoves and grabs**. Full duelling (directional blocks, feints, ripostes) matters against humans:
  raiders, police and factions, and berserk squadmates.
- **Proposal:** each unit runs one real-time **melee action state machine** (ready, wind-up, release, recovery,
  block, parry, stagger, grabbed, down). Hits are found by **baked swing traces**: each clip's weapon path is
  measured once, then swept at runtime against two or three body capsules per unit, the lance's method in 3D. The
  existing dice roll is **kept as the off-screen fallback**, tuned to the same damage per second. It lives in
  `CombatEncounterManager`, which owns attack resolution.
- **Blood and gore (§10):** both third-party packs are already in the project but nothing uses them.
  - **Gore Simulator** can cut **zombies**, because their UMA bodies are baked prefabs with fixed meshes. It
    cannot cut **live UMA humans**, whose mesh is rebuilt at runtime.
  - **KriptoFX blood** ships built-in-pipeline shaders, and its URP patch would collide with the installed copy.
  - So: blood for everyone and dismemberment for zombies only. The trace's hit point and zone drive both, and the
    existing `BloodAndGore` setting (Off/Reduced/Full) gates them.
- **Smallest playable slice (S1):** one squad member with a katana against one zombie. Four swing directions from
  the UAL set, a hit decided by the trace, the zombie staggered light or heavy by where and how hard it was hit, and
  the zombie's swipe traced the same way. One offline lab, then one Unity slot. Nothing else changes for other units.

---

## 2. What exists today

### 2.1 From "wants to attack" to damage

| Step | Where | Behaviour |
|---|---|---|
| Encounter | `CombatEncounterManager.cs:237-318` | A **pair** of units (`UnitA`, `UnitB`, one `CurrentAttacker`, one pending swing). Many pairs may share a defender; no total cap |
| Turn clock | `CombatTickScheduler.cs:16-56` | Each encounter starts at most one swing per **1.65 s**, then hands the turn to the defender (`Resolution.cs:227-248`) |
| Roll | `CombatEncounterManager.Melee.cs:299-358`, `MeleeAccuracyModel.cs:58-83` | `hit = clamp(base + perSkill·Eased(Melee) + 0.05·Eased(Str) − 0.15·Eased(Agi), 0.20, 0.95)`, graze band, the rest miss. Crit 5% ×1.5. Agility can turn a hit into a dodge. **Rolled at swing start, before any contact** |
| Contact time | `CombatSwingClock.cs:18-29`, `CombatSwingProfile.cs:139-165` | `HitAt = SwingSeconds × HitFraction`. Fractions are marked placeholder (`CombatSwingCatalog.cs:18-24`) |
| Final gate | `Resolution.cs:272-340` | Facing dot, **planar centre-to-centre reach**, LOS linecast; then block/parry, then `DamageSystem.ApplyDamage` |
| Squad route | `SquadAutoEngage.cs` → `UnitCombat.Attack` → `TryRequest(Direct)Swing` (`Swing.cs:30-165`) | Same clock and roll without an encounter; 0.5 s cooldown; scan every 0.5 s |
| Zombie route | `ZombieStateMachine.Combat.cs:94-145` | Starts an encounter at 1.45 m; Scratch 80% / Bite 20% per wind-up |
| Knockback | `Resolution.cs:360-372` | A "stagger" roll adds a Rigidbody impulse; no stagger *state* |

**Answer to "rolls, animation events or physics?": rolls**, applied on a clock at a placeholder fraction of the
clip. Animation only presents what was rolled. `CombatSwingAnimator` plays the announced row, and the zombie side
plays it only within 1.6 m.

### 2.2 Defence, stamina and reactions

| Piece | Where | State |
|---|---|---|
| Block | `UnitDirectDefense`, `DirectDefenseState.cs`, `MeleeDefenseRules.cs` | Directly controlled unit only (RMB). Arc dot ≥ 0.5. 50→65% reduction by Melee. 8/14 stamina per light/heavy hit, 2/s hold. Breaks: 0.5 s stun, 1.0 s lockout. **AI never blocks** |
| Parry | `MeleeDefenseRules.cs:96-101,161-171` | First 0.10→0.20 s after raising the block: 0 damage, attacker stunned 0.6 s through a **reflection call to the AI** (allocates per parry). No riposte. `LockoutSeconds` never read |
| Dodge | `UnitDirectDefense.cs:146-226` | Space, 12 stamina scaled by Agility, 3 m over 0.35 s, 0.30 s melee i-frames |
| Feint / chamber / attack direction | none | `CombatAttackStyle` (Jab…SwordHeavyB, ZombieBite/Scratch) only picks a clip |
| Stamina | `UnitStats.cs:97-103`, `MeleeClassProfile.cs` | Pool 100 × Endurance; swing costs per class (Blade 6/14, Blunt 12/22…); melee regen at walk rate (user decision, option A) |
| Hit reaction | `CombatSwingCatalog.cs:119-164`, `ZombieAnimationController.CombatEvents.cs:219-441` | Area (Chest/Head/ShoulderL/R/Stomach/Legs) chosen **by attack style and time**, not by where the hit landed. The zombie picks a weighted clip; the player animator ignores the area. No stagger, knockdown or get-up state in `Player_Default.controller` |
| Zombie stun | `ZombieStateMachine.cs:224-230` | 1.0 s (max 1.2 s), **only when the player hits it** |

### 2.3 AI

| Brain | Tick | Melee decision |
|---|---|---|
| `SquadAutoEngage` | 0.5 s | Nearest visible enemy within 12 m, at most 2 members per target, stop at reach, `UnitCombat.Attack`. Once in reach it only swings: no defence, footwork or skill variable |
| `ZombieController` | 0.4 s via `AITickManager` (20 ticks/frame) | Chase, then attack at 1.0 m. `ZombieAttackSlotManager` always says yes, so attack slots are **unlimited**. No grab |
| `PoliceOfficerBrain` | staggered | Ranged only. **No hostile human melee AI exists** |
| Off-screen | | Only *animation* is throttled by distance (`AnimatorRuntime.cs:92-118`). AI and combat run at full rate everywhere |

### 2.4 Guns, riding, bodies, save

- **Guns:** `Physics.Raycast`/`RaycastNonAlloc` per pellet with a random cone (`WeaponSystem.Firearm.Shot.cs:206-228`). Unchanged by this design.
- **Lance:** a swept tip segment against unit circles from `UnitManager.FindNearbyUnits`. It is 2D, with height
  ignored. Gated at 5 m/s, damage × (speed/13)^1.5, 1 s re-hit cooldown (`RidingService.Lance.cs:66-184`).
  **Trample** uses the front half of an oriented box at 6 m/s or more. Neither uses colliders.
- **Bodies:** one root `CapsuleCollider` per unit, no per-limb hitboxes. Zombie ragdoll bodies are switched off while
  the zombie is alive. No unit layer routing.
- **Save:** health and stamina are saved. KO state, weapon wear and encounters are not (fine for seconds-long fights; see §7).

---

## 3. Animation reality check

Measured offline from the `.anim` YAML: 245 clips, curve **range** = max − min of keyframes, never curve existence.
The parser control `Jog_Fwd_Loop` reads body range 3.26, so the parser works. The body range includes root motion,
so it is an upper bound on how much a clip moves. Directions below come from clip **names**; a swing's real arc needs
the hand path measured (S0).

| Need | Status | Best candidates |
|---|---|---|
| Attack + recovery pairs | **Exists, moving** | UAL `Sword_Light_A/B` (0.37/0.43 s) + `_Rec` (0.50/0.57 s); `Sword_Regular_A/B` (0.43/0.53) + `_Rec` (0.97/1.03); `Sword_Heavy_A/B/C` (0.73/0.50/0.70) + `_Rec`; `Light_C/D`, `Regular_C`, `Heavy_D` without `_Rec` |
| Left / right / overhead / thrust | Exists by name, direction **unmeasured** | Meshy `Left_Slash` 3.2 s, `Right_Hand_Sword_Slash` 1.5 s, `Charged_Axe_Chop` 7.7 s, `Thrust_Slash` 3.0 s are long and need trimming; the UAL set is the better source once each clip's arc is classified |
| Generic block | Exists | UAL `Sword_Block` 1.23 s (only clip with moving fingers on the player side); Meshy `Block1-10` |
| **Directional blocks** | **Missing** | Nothing labelled. Make them with an IK/additive guard layer on `Sword_Block`, or buy |
| Parry | Exists | Meshy `Sword_Parry_Backward_2` 0.57 s (moving 1.42); `Sword_Parry` reads only 0.31, `_Backward_1` 0.03 (barely moves) |
| Riposte | Weak | `Counterstrike` 6.5 s, `Dodge_and_Counter` 9.3 s are too long; a fast `Light_A` after a parry does the job |
| Hit react by area | Exists | Zombie `Hit_Chest/Head/Shoulder_Left/Shoulder/Stomach_Light` (0.33–0.67 s); UAL FBX `Hit_Shoulder_R`, `Hit_Head`, `Hit_Stomach` (names only) |
| Heavy stagger / knockdown | Exists | `Hit_Blown_Away_Heavy` 0.83 s, `Hit_Knocked Down` 0.83 s, Meshy `Knock_Down`, UAL2 `Hit_Knockback` |
| Get-up | FBX names only | UAL2 `KipUp`, `LayToIdle`; Meshy `Stand_Up1-10` unmeasured |
| Shove / kick | Exists | `Spartan_Kick` 1.43 s, `Shield_Push_Left`, UAL1 `Kick`, `Push_*` |
| Zombie swipe / bite | Exists | `Zombie_Scratch` 1.8 s, `Zombie_Bite` 1.5 s |
| **Zombie grab + break-free** | **Missing** | The ZombieFemale `GrabBiteTakeDown*` paired set failed on UMA in the melee P3 slot (970 Generic curves) |
| **Mounted swing L/R, couched lance** | **Missing** | Riding uses a placeholder horse; no rider-swing clips |

- **Fingers:** the Meshy ExtractedClips have finger curves, but every one has a range of 0.000 across 135 measured
  clips, so the hands never close. 46 of the 90 `UAL_Converted` clips move their fingers. Grips therefore come from
  the weapon grip layer (`WeaponGripCatalog`), not from Meshy clips.
- **UAL clip count:** the metas list **127 + 135 named sub-clips**. `AGENTS.md`'s "254 + 270" is exactly double,
  probably because each name appears twice in a meta. Worth correcting by whoever owns `AGENTS.md`.
- **Purchase:** not needed for S1–S3. Directional blocks, mounted swings and a lance couch are the real gaps; see D7.

---

## 4. How Mount & Blade and Chivalry do it

- **Attack state machine.** Ready → wind-up (M&B: hold to keep it chambered; Chivalry: fixed wind-up) → release
  (the only window that does damage) → recovery. Getting hit during wind-up interrupts it ("hit-stun") unless the
  attack is a heavy with hyper-armour. Bannerlord adds a **speed bonus**: damage scales with how fast the blade moves
  relative to the target at impact, and with where on the blade it lands.
- **Hit detection.** Swept weapon traces. Chivalry samples several points along the blade, sweeps each from last
  frame to this frame, and hits whatever the sweep crosses: enemy, friend or wall. A blade that hits a wall during
  release bounces and the attack ends. M&B tests the weapon against the agent's skeleton capsules (head, torso, limbs).
- **Blocking.** Four directions in M&B (left, right, overhead, thrust). A block holds only if its direction matches
  the attack. Shields block every direction. Heavy overheads with enough weight **crush through**. Chivalry:
  parry = a timed block, then a fast **riposte**; **feint** = cancel a wind-up into another attack (costs stamina);
  blocking drains stamina, and at zero you are disarmed or staggered.
- **Chamber block.** Attack in the same direction as the incoming swing, timed to it: your swing blocks theirs and
  continues. It is a high-skill trick.
- **AI.** Every tick the M&B AI reads the opponent's attack direction once the wind-up shows. It blocks the right
  direction with a probability set by its weapon skill and the difficulty, after a **reaction delay**. It attacks in
  the openings after a blocked or missed swing, and picks directions partly at random and partly to beat the guard.
  Bannerlord AI also keeps **spacing** to its weapon's sweet spot and avoids swinging through allies.
- **Formations.** Line, shield wall, loose, square, wedge; units keep slots until "charge", then fight individually.
  Morale makes broken units rout.

### What fits this game

| M&B / Chivalry feature | Fit | Why |
|---|---|---|
| Wind-up / release / recovery, interrupts | **Yes, core** | Makes every swing readable and every hit earned, in auto-battle too |
| Swept weapon traces | **Yes, core** | Real reach, real arcs, multi-hit and friendly fire. Baked, not physics (§5.2) |
| Body zones (head, torso, legs) | **Yes** | Drives the hit reaction, stagger power and head damage. Three capsules, not a skeleton |
| Stagger / knockdown / shove | **Yes, core vs zombies** | The survival loop: make space, stop the swipe, stop the grab |
| Directional block + match | **Yes, vs humans** | Zombies never block. Human duels get it in S4 |
| Parry → riposte, feint | **Yes, vs humans, skill-gated** | AI skill shows here; low-skill units never feint |
| Chamber block | **Later / maybe** | Hard to read from an RTS camera; a skill-100 flourish at most (D8) |
| Crush-through | **Yes** | Sledgehammer overhead breaks a guard: gives Strength a melee role |
| Speed bonus | **Yes, mounted** | Lance already scales with speed; riding swings get the same rule |
| Formations / morale | **Already partly here** | `FormationController` and Formations tab exist; morale is the mood chat's breaks (Panic, Freeze, Berserk) |

---

## 5. Proposed design

### 5.1 One state machine per fighter

A plain C# state per unit, `MeleeActionState`, owned and ticked by `CombatEncounterManager` and used by squad,
zombies, humans and the directly controlled unit alike. Only the **decider** differs: AI or input.

```
Ready ──attack(dir, kind)──► Windup ──t ≥ releaseAt──► Release ──t ≥ releaseEnd──► Recovery ──► Ready
  │                            │  feint (stamina) ► Ready             │ hit wall ► Recovery (bounced)
  ├─block(dir)─► Guard ◄───────┘  (cancel)                            │ parried ► Staggered(light)
  │                │ first 0.10–0.20 s = Parry window
  │                └─ stamina gone / crush-through ► GuardBroken (0.5 s)
  ├─ any state ─ hit during Windup (non-heavy) ─► Staggered(light | heavy) ─► Ready
  ├─ heavy hit / shove / horse ────────────────► Down ─► GettingUp ─► Ready
  └─ zombie grab ──────────────────────────────► Grabbed ─(break free | rescued | bitten)─► Ready
```

- **Timings come from the clips**, not a fixed clock: UAL attack clip = wind-up + release, `_Rec` clip = recovery.
  S0 measures each clip's release window from its hand-speed peak. That window replaces the placeholder
  `HitFraction`, and `CombatSwingRow` gains `Direction`, `ReleaseStart`, `ReleaseEnd` and a trace id.
- **Encounters stay, turn-taking goes (D4).** `CombatEncounterStarted/Ended` stay as the bookkeeping that mood,
  Wanted, SFX and XP listen to. On the new path, a unit's swings come from its own state machine, so both sides can
  swing at once and the faster or longer weapon wins the exchange. The 1.65 s scheduler stays for the off-screen
  path.
- **Code layout** (each file under 500 lines, methods under complexity 15):

| Type | Assembly / folder | Job |
|---|---|---|
| `MeleeActionState`, `MeleeActionRules` | Core, `05_Combat/Core/Melee/Actions/` (pure C#) | States, transitions, timers, interrupts |
| `SwingTrace`, `SwingTraceSet` (+ `swing-traces.json`) | same | Baked weapon path per clip; evaluate tip and base at a normalised time |
| `BodyZones`, `MeleeContactRules` | same | Two to three capsules per unit; segment-sweep versus capsule gives zone, depth and graze |
| `GuardRules` | same | Direction match, parry window (existing `ParryWindowSeconds`), crush-through, chamber (later) |
| `MeleeDuelBrain` | same, pure | AI decisions (§5.3) |
| `ZombieGrabRules` | same | Grab chance, hold, break-free, rescue |
| `CombatEncounterManager.Actions.cs`, `.Traces.cs`, `.Lod.cs` | `05_Combat/Management/` | Ticks the states, runs traces within budget, routes on- versus off-screen (§5.6) |
| `MeleeActionPresenter` | `05_Combat/Visuals/` beside `CombatSwingAnimator` | Plays state → animator; no rules |

### 5.2 Hit detection: baked swing traces

- **Bake once (S0, one Unity slot or headless Blender).** For each attack clip, sample on the UMA reference avatar
  the weapon base (hand) and tip (hand + weapon axis × weapon length) relative to the unit root, at 30 samples per
  second. Store the samples in `swing-traces.json`. That is about 40 clips × 30 samples × 2 points: a few KB.
- **At runtime**, a unit in Release sweeps the tip-to-base segment from last tick's pose to this tick's pose, the
  lance's method in 3D. Each defender is two or three capsules (legs, torso, head) built from root position, height
  and stance. **Not Physics colliders**, so it costs no layer work, works with the animator culled, and runs in the
  offline lab.
- **Candidates** come from `UnitManager.FindNearbyUnits(root, reach + 1 m, buffer)` into a reused buffer, with
  **friends included** (D6). Walls: one `Physics.Linecast` from the hand to the tip per active swing per tick
  (NonAlloc, static environment layers). A hit there ends the release as "bounced" (S3).
- **Outcome is geometry plus a little skill noise.**
  - The trace is jittered by the attacker's aim error, which comes from the existing `MeleeAccuracyModel`, so its
    tuning still means something.
  - Crossing the torso or head capsule is a hit. Clipping the edge is a **graze**. Missing every capsule is a miss.
  - The zone decides the hit reaction (head, chest, shoulder L/R, legs) and a damage multiplier (head ×1.5).
  - Hand speed at impact (from the trace) scales damage and **stagger power**.
  - A horizontal swing keeps going after the first hit with reduced damage, so it can hit two zombies. M&B stops on
    the first body; making it continue is a decision (D6).
- **Budget.** Rules run at a fixed 30 Hz combat tick, not per frame, with a hard cap of 96 active swing sweeps per
  tick (spill-over waits a tick, logged once). Each sweep tests at most 8 candidates × 3 capsules, which is about
  2,300 segment-capsule tests per tick at the cap. No allocation: structs, reused arrays, no LINQ, no closures in
  the tick. The parry's reflection call is replaced by an `IMeleeStunnable` interface.

### 5.3 The AI duel brain

`SquadAutoEngage` keeps owning **whom** to fight and the approach; `ZombieController` keeps zombies. Once a unit
is within reach + 1 m of a foe, `MeleeDuelBrain` decides **how** to fight, ticked by `AITickManager` at **0.1 s** while
engaged (idle otherwise, so the cost is only for units in melee). Per tick it reads what a person would see:

| Input | Source |
|---|---|
| Foes' states and their wind-up **direction**, *after a reaction delay* | `MeleeActionState` of units within 3 m |
| Own stamina, health, weapon reach and sweet spot | `UnitStats`, weapon row |
| Allies inside the planned swing arc | candidate buffer |
| Skill, traits, fatigue, break state | `UnitStats.GetEffectiveLevel(Melee/speciality)`, `TraitTable`, `FatigueModel`, mood's `IsBreaking` |

| Decision | Rule (all numbers tunable data) |
|---|---|
| Reaction delay | `0.40 s → 0.12 s` by Eased(Melee); +25% when exhausted (D9); +0.1 s for each extra attacker beyond the first |
| Block or parry | Seen a wind-up, then guard. P(correct direction) = `0.35 → 0.95` by skill; zombies' swipes need no direction (any raised guard holds) |
| Attack | In the foe's recovery or after a parry (riposte), at the sweet spot; direction weighted away from the foe's guard |
| Feint | Only at skill ≥ 40 and vs humans; chance by skill and trait (hot-headed more) |
| Footwork | Step back to the weapon's sweet spot; shove when two or more zombies are within 1 m; disengage at low HP if cowardly |
| Ally safety | Skip a swing whose arc crosses an ally; skill-scaled, so low skill sometimes doesn't |

**Vs zombies** the brain mostly spaces, swings, shoves and blocks the swipe. **Vs humans** it duels. The human
enemy side (raiders, factions, police batons) needs a melee-capable hostile brain, which doesn't exist; it reuses the
same `MeleeDuelBrain` (S4).

### 5.4 Zombies

- **Attack** = a traced swipe or bite with a release window. Zombies **never block, parry or feint**.
- **Stagger by power.**
  - A light hit interrupts a zombie's wind-up and pushes it back half a metre.
  - A heavy or fast hit (speed × weapon mass × Strength) gives a heavy stagger.
  - A head hit above the threshold, or a shove into a second zombie, knocks it down.
  - The 1.0 s stun becomes these states, and **every attacker can cause them**, not just the player.
- **No attack cap (user, D10).** Every zombie in reach piles on, as today (`ZombieAttackSlotManager` always says
  yes). That is much deadlier, so the defender's tools carry it:
  - shoves and arcs that hit two zombies;
  - staggers that interrupt a swipe;
  - the reaction delay growing with each extra attacker;
  - the one-grabber rule (D8).

  S1 proves a pile-on of 10–20 zombies on one unit for both frame time and readability. If the pile-on makes S1
  unwinnable even with grabs and break-free, that goes to the user; the design adds no cap on its own.
- **Grab (S2, D8).** A zombie whose swipe connects from the front or back can **grab**: the survivor is pinned and
  a bite roll comes at the end of the hold, using the existing bite and turning path. The survivor breaks free with
  Strength and stamina; a squadmate's hit on the grabber staggers it and frees them. Grab animations are missing
  (§3), so S2 starts with a held-pose placeholder.

### 5.5 Direct control vs auto

One state machine; the directly controlled unit swaps `MeleeDuelBrain` for input. The current bindings (LMB attack,
RMB block, Space dodge) stay.

| Action | Proposal (D5) |
|---|---|
| Attack direction | **Click = auto** (the game picks the direction away from the target's guard, like the AI). **Drag LMB** left, right, up or down = choose. The click path already has a drag threshold (`DirectControl.Actions.cs:85-99`) |
| Block | **Hold RMB = timing is yours, direction is automatic** (Bannerlord's "auto-block" option). Readable from a top-down camera |
| Parry | Raise the block late, inside the window, as today |
| Feint | RMB during your own wind-up (Chivalry's binding) |
| Shove | Space + LMB, or a free key; to agree with Direct Control (`local_6c0e8707`) |
| Hold-to-charge | Holding LMB keeps the wind-up chambered (M&B); releasing swings. Heavy = long hold |

### 5.6 Many units: simulation LOD

| Level | Who | What runs |
|---|---|---|
| **L0** | Directly controlled, or on screen within ~40 m of the camera focus | Full state machine, 30 Hz traces, duel brain 10 Hz, animator plays every state |
| **L1** | On screen, farther away | State machine and brain at half rate; traces sampled only inside release windows |
| **L2** | Off screen | **Today's dice-roll resolver**, kept as is: 1.65 s turns, hit/graze/miss from `MeleeAccuracyModel`, no traces, no animator |

- A fight crossing L0 to L2 keeps health, stamina and current target, and drops in-flight swings to Ready.
- **Calibration test (offline):** a seeded lab fights the same matchups (skill 1/50/100 × katana, sledge, pan ×
  1–5 zombies) at L0 and L2. Time-to-kill and damage taken must agree within ±10%, or L2 is retuned. Without this,
  fights you look away from would play out differently from fights you watch.
- Selection for L0 uses `Camera.main` once per combat tick and the existing `UnitManager` grid. No
  `FindObjectsByType`.

### 5.7 Skills, traits, mood

- **Melee (or the weapon speciality):** reaction delay, guard-direction accuracy, parry window (existing), aim jitter,
  feint and riposte use, swing speed (existing speciality hook).
- **Strength:** damage (existing), stagger power, crush-through, shove, grab break-free.
- **Agility:** recovery speed, stagger recovery, dodge (existing).
- **Endurance:** stamina pool (existing).
- **Traits** (existing `TraitTable`, data rows): brave/cowardly (spacing and retreat HP), hot-headed/calm (feint and
  reckless attacks against patient guarding), cruel (finishes downed foes), loyal (rescues grabbed squadmates first).
- **Mood (owned by the mood chat, `docs/mood-traits-design.md`):** mood never changes stats (their D5). Breaks plug in
  as follows:
  - *Panic*: the duel brain hands over to the break movement.
  - *Freeze*: guard never raised; stays in Staggered until the break ends.
  - *Berserk*: a duel-brain profile that never guards, always attacks, and targets the nearest living unit, squad
    included. It needs a `CombatPermission` override. Agree the hook with `local_ff903977`.
  - Any break, any time, mid-fight included (user's D3).
- **Fatigue** (Squad Jobs' `FatigueModel`): a reaction-delay penalty when exhausted, if the user accepts D9.

### 5.8 Mounted combat (Riding)

The lance stays on Riding's own swept test, already the right model. Later (S6), mounted **swings** use the same
traces with a **speed bonus** from horse velocity; the rider's hand trace is baked on a seated pose. The couched-lance
pose and mounted swing clips are missing (§3). Riding's horse root box already blocks ground melee
(`riding.md`), so traces must ignore the rider's own mount.

### 5.9 Save and load

Fights last seconds, so nothing in-flight is saved by design. On load every unit starts in Ready, and grabs are
released. Health and stamina are already saved. No new save block; mood's per-member block is unaffected.
(KO state and weapon wear being unsaved are existing gaps owned by Melee and Inventory, not this design.)

---

## 6. Phased plan, smallest playable slice first

Offline first (a `tools/offline-squad-melee` lab linking the real Core files, as `tools/offline-melee` does), then
one Unity Queue slot per proof. Old behaviour stays the default until S3: the new path is opt-in per unit
(`useActionMelee`).

| Phase | What | Proof |
|---|---|---|
| **S0** measure | Bake swing traces for about 24 UAL sword clips and 4 Meshy clips. Classify each as L, R, overhead or thrust from the hand path. Measure release windows. Confirm on UMA the clips with no animator state yet (`Sword_Regular_*` and every `_Rec`) | One short slot (or headless Blender on UAL FBX, Blender cap rules). Output `swing-traces.json` + a direction table, numbers only |
| **S1** slice | One squad unit with a katana vs one zombie. State machine, 4 directional swings, traced hits on 3 capsules, zombie light/heavy stagger + knockdown from existing clips, the zombie's swipe traced, AI guard (no direction vs zombie). Plus an uncapped **pile-on** of 10–20 zombies (D10) | Lab: state-machine tests; trace geometry; a control that must fail (old roll path); a pile-on sim over skills 1/50/100 reporting survival time and sweeps per tick. Slot: play probe, 20 exchanges, every damage event matched to a trace contact, stagger states seen, 0 exceptions; then a 10- and a 20-zombie pile with frame time and screenshots |
| **S2** crowd + skill | Crowds of 1–20 with no cap (D10): multi-hit arcs, shove, grab + break-free + rescue (placeholder pose), friendly fire per D6. **Tune survivor skill to the D17 table (§6.1)**: wind-up speed, reaction delay, parry window and timing, poise, footwork that keeps few zombies in reach, cleave on horizontal heavies, stamina efficiency. Zombies stay fixed. L2 fallback + **calibration lab** | Lab: level × crowd matrix (20 seeds per cell) before and after tuning, every cell within the §6.1 tolerance; L2 calibration ±10%. Slot: one level-100 survivor vs 20, and one level-50 squad of 3 vs 10, with frame time vs today |
| **S3** squad default | All squad members on the new path; L0/L1/L2 switch; `SquadAutoEngage` hand-off; XP awards on traced hits (Melee's `RecordConfirmedHit`); wall bounce | Play-test harness run vs baseline (interleaved A/B, per-frame numbers) |
| **S4** humans | Directional guard + match, parry → riposte, feint, crush-through; a hostile human melee brain (raiders/factions; police batons with Wanted) and berserk profile with Mood | Lab duels by skill matrix; slot: skill-100 vs skill-1 duel outcome |
| **S5** direct control | Drag-direction attack, hold-to-charge, auto-direction block, feint, shove binding | With Direct Control's chat; one slot |
| **S6** mounted + polish | Mounted swings with a speed bonus, lance ties in; hit-stop, SFX cues (SFX chat), directional block art (D7) | Riding's slot |

### 6.1 Skill target (D17, locked 2026-11-03, Kenshi-style revision)

The user, in order: "we should test with different levels eg a lvl 100 swordsman can beat 20 zombies etc"; "basically a
level 100 should feel god like its a hard achievement to get to"; then "the player should start at level 1 for
everything level 50 should be the max for a specialist recruit like ex soldier , medic builder etc but most should be
lvl 1. the game should be ruthless like kenshi. a player at level 1 should lose to a zombie at level 30 it should beat
zombies level 50 should beat a few in melee 100 should defeat 20+ and soak up alot of combat time block alot dodge
combo etc not get overwhelmed", and picked "Coin-flip at level 1" for the bottom row.

Win % over 20 seeds, tolerance ±10 points. Rows are Melee level, columns the number of zombies. Only survivor skill
effects scale; zombies stay as they are. Level 1 is therefore WEAKER than today (it beats one zombie 100% of the time
now): low skill means a slow wind-up, misses and grazes, low poise and poor guarding, and skill removes those
penalties on a curve that rises late (most of the jump is between 75 and 100). The lab copy is
`A:\ZomberaTemp\squad-melee-s2\sim	argets.json`.

**Solo**

| Level | 1 | 3 | 5 | 10 | 20 |
|---:|---:|---:|---:|---:|---:|
| 1 | 50 | 0 | 0 | 0 | 0 |
| 25 | 85 | 10 | 0 | 0 | 0 |
| 30 | 90 | 25 | 5 | 0 | 0 |
| 50 | 100 | 80 | 40 | 5 | 0 |
| 75 | 100 | 100 | 85 | 50 | 15 |
| 100 | 100 | 100 | 100 | 100 | 95 |

**Squad of 3, same level**

| Level | 1 | 3 | 5 | 10 | 20 |
|---:|---:|---:|---:|---:|---:|
| 1 | 95 | 40 | 10 | 0 | 0 |
| 25 | 100 | 85 | 50 | 5 | 0 |
| 30 | 100 | 95 | 70 | 15 | 0 |
| 50 | 100 | 100 | 100 | 70 | 15 |
| 75 | 100 | 100 | 100 | 100 | 60 |
| 100 | 100 | 100 | 100 | 100 | 100 |

A lost fight must still last: median survival on a loss ≥ 4 / 6 / 8 / 12 / 20 / 40 s at level 1 / 25 / 30 / 50 / 75 /
100. Specialist recruits are capped at level 50 (skill plan), so a specialist alone beats about three zombies and a trio
of them beats ten about 70% of the time.

**Level 100 vs 20 feel targets** (medians): the fight lasts 30–90 s and the survivor is never overwhelmed (≤ 3 zombies
in reach); ≥ 40% health left; ≥ 50% of the swipes that reach the survivor are blocked or parried; ≥ 1 dodge or
step-back per 10 s; ≥ 30% of swings are part of a combo; ≤ 1 grab and no bites.

Where S1 left it (round E sim, zombie 8 damage per swipe and 50 HP; katana 18 × 1.66): every level beats one zombie,
loses to 5 or more, and skill barely changes crowd outcomes; a level-100 squad did worse than level 1 against 10
because a skilled fighter called off every swing with an ally in the arc.

### 6.2 Combined-arms target (locked 2026-11-03)

The user: "then when using a mix of explosions , guns , formations, tactics that when a team should truly shine being
able to take out 200+ zombies", then "Use this target (Recommended)".

- **Team:** 6 survivors at about level 75: 2 melee-wall fighters (Melee 75–100), 3 gunners (shooting 50–75), 1
  grenadier/support. **Fight:** 200 zombies in waves of 20–40 over about 5 minutes. **Win:** every zombie dead with at
  least 4 of 6 alive.
- **Prepared** (chokepoint + firing line + melee wall + grenades): win ≥ 90%, median losses ≤ 1. Kill share about
  50% guns, 30% melee wall, 20% explosives.
- **Controls:** the same team in open ground with no preparation wins about 30%; melee only at the choke holds about
  60–80 zombies, then wears down; guns only with no wall holds about 100, then is overrun during reloads and grabs.

What each part adds: the **chokepoint** (gap ≤ 3 m) caps contact at 2–3 zombies per wall fighter, which is the
"never overwhelmed" state of §6.1, so the wall can hold; the **melee wall** keeps grabs and swipes off the gunners;
the **firing line** kills at range and cuts each wave to what the wall can hold; **grenades into clusters** clear the
pile-up at the choke. Melee alone at level 100 handles 20+; the full team holds 200+.

Inputs still to come: weapons-guns (time to kill, accuracy, magazine, reload, ammo per kill, firing past the wall,
grenade radius and kills per grenade) and uma-zombie-refactor (live-zombie cap, waves vs all at once). This chat
measures melee-wall throughput at a choke in the sim after the §6.1 tuning.

---

## 7. Risks

- **The animator must match the trace.** If a clip plays at a different speed or crossfade from what was baked, the
  blade on screen and the hit disagree. Mitigation: `MeleeActionPresenter` drives the clip's normalised time from
  the state, not the reverse. S1's probe checks state match, as Melee's probe already does (stateMatch ≥ 95%).
- **The RTS camera hides directions.** From high up, L/R/overhead read poorly. Auto-battle doesn't care. For the
  player, the reaction clips and hit-stop carry it. Directional guards (S4) are for human duels only.
- **Many fights cost CPU.** The L2 fallback and the 96-sweep cap bound it; S2 and S3 must show frame time against
  today with the play-test harness (interleaved runs, per-frame numbers, `AGENTS.md` §9).
- **Two resolvers drifting apart.** L0 and L2 must stay calibrated; the lab test is permanent, not one-off.
- **Shared files.** `CombatEncounterManager` partials, `UnitCombat` and `SquadAutoEngage` are edited by Melee,
  Specialities, Direct Control, Wanted and Riding. Every phase is a stacked diff with `apply --check` against live,
  as those chats do now.
- **Grab feel.** A pin you can't escape reads as unfair. Break-free must work for a solo player, and grabs must be
  rare enough (cap one grabber per target).
- **Uncapped pile-ons (D10).** Twenty zombies within reach means up to twenty swipe sweeps plus the defender's own.
  That fits inside the 96-sweep cap, but the 10 Hz duel brains and the stagger and knockback resolution scale with the
  pile, so S1 measures them. A unit that cannot survive a 10-zombie pile at any skill is a balance finding for the
  user, not a reason to add a cap quietly.

---

## 8. Asks of other chats (only after the user approves)

- **Melee (`local_8af65f68`)**: a `CombatSwingRow` with `Direction`, `ReleaseStart`/`End` and a trace id; XP via
  `RecordConfirmedHit` on a traced hit; the parry reflection call replaced by an interface.
- **Direct Control (`local_6c0e8707`)**: the input mapping in §5.5; `UnitDirectDefense` feeds `MeleeActionState`.
- **Mood (`local_ff903977`)**: Panic, Freeze and Berserk hooks; the berserk targeting override in `CombatPermission`.
- **Riding (`local_99489f8a`)**: mount exclusion in traces; mounted swings in S6.
- **Combat Specialities (`local_6c77d8d0`)**: swing-speed scaling must also scale the release window.
- **Wanted (`local_c4b85908`)**: police melee (batons) in S4, through `CombatPermission`.
- **SFX (`local_614a298e`)**: new events: `UnitStaggeredEvent`, `UnitGrabbedEvent`, `SwingBouncedEvent`, `FeintEvent`.

---

## 9. Decisions for the user

Answered by the user through GrandPlan on 2026-11-03:
- D5: "Click/drag + RMB block (Recommended)".
- D6: "Yes, half damage to friends (Recommended)".
- **D10: "No cap"**, which overrides the 3-cap recommendation.
- D1–D4, D7–D9, D11: "Accept all (Recommended)".

Blood and gore (§10), answered the same day:
- D12: "Off / blood / +limbs (Recommended)".
- D13: "Blood all, limbs zombies (Recommended)".
- D14: folded into D12; reuse the existing setting.
- D15: "Gore Simulator first (Recommended)".
- **D16: "Keep untracked"**, which overrides the recommendation (§10.5).

Skill scaling, answered the same day:
- D17: "we should test with different levels eg a lvl 100 swordsman can beat 20 zombies etc", then "Use this table
  (Recommended)", then the Kenshi-style revision with "Coin-flip at level 1" (§6.1).

| # | Decision | Recommendation (the user's answer where it differs) |
|---|---|---|
| D1 | Scope and order | **Crowd melee vs zombies first (S1–S3), human duels after (S4)** |
| D2 | How hits are found | **Baked swing traces vs body capsules** (lance method), not Physics colliders on UMA bones |
| D3 | Keep the dice roll for off-screen fights | **Yes**, as L2, calibrated to the same time-to-kill ±10% |
| D4 | Drop the 1.65 s turn-taking on the new path | **Yes**: both sides swing in real time; encounters stay as bookkeeping |
| D5 | Direct-control attack/block input | **Click = auto direction, drag = chosen direction; hold RMB = auto-directed block (you time it)**; RMB in wind-up = feint |
| D6 | Melee friendly fire and multi-hit | **Yes**: horizontal arcs can hit two foes and can clip squadmates at half damage; AI avoids by skill |
| D7 | Buy animations? | **Not now.** S0–S3 use what exists. Decide at S4 whether to buy a directional-guard + mounted pack, or use an IK guard layer |
| D8 | Zombie grabs | **Yes**: pin, then a bite roll at the end, with break-free by Strength/stamina and squadmate rescue; one grabber per target |
| D9 | Tiredness slows reactions | **Yes, fatigue only** (+25% reaction delay when exhausted); mood stays break-only (Mood's D5) |
| D10 | Cap zombies attacking one target | Recommended 3. **User: "No cap"**: every zombie in reach attacks (§5.4) |
| D11 | Who builds it | **This investigation chat orchestrates S0–S1, offline first, DeepSeek implements**; Melee reviews every shared-file diff |
| D12 | What the gore levels mean (§10) | **Off** = none. **Reduced** (today's default) = blood bursts and decals. **Full** = Reduced plus zombie dismemberment |
| D13 | Gore on humans as well as zombies? | **Blood on everyone; dismemberment on zombies only.** Live UMA humans can't be cut, and squadmates' deaths stay readable |
| D14 | Settings toggle | **Reuse the existing `BloodAndGore` setting** (General tab, Off/Reduced/Full); no new toggle |
| D15 | Which blood art | **Gore Simulator's URP-native blood first.** KriptoFX bursts only after a side-by-side look and a URP port of its one blood shader. Never import KriptoFX's `URP.unitypackage` |
| D16 | The two packs are untracked in git | Recommended tracking them. **User: "Keep untracked"**: the packs stay out of git and are re-imported from the Asset Store; our code must work without them (§10.5) |
| D17 | How strongly skill scales in crowds | **The §6.1 table** (Kenshi-style): level 1 is a coin flip against one zombie, level 50 beats a few, level 100 beats 20+ without being overwhelmed; survivor skill only, zombies fixed |

---

## 10. Blood and gore

The user asked: *"i am also pretty sure that we have a blood and gore third party asset can we investigate using
it?"* Yes, there are two. Both are imported but unused: no first-party `.cs` references either, and neither folder
is tracked in git. Research (three read-only DeepSeek runs; the packages' code and PDF read in place, nothing
imported) is in `A:\ZomberaTemp\squad-melee-research\gore\findings\` (`kripto-blood.md`, `gore-sim.md`,
`gore-hooks.md`).

### 10.1 What the two packs are

| | **KriptoFX Volumetric Blood Fluids** (`Assets/03_ThirdParty/KriptoFX/VolumetricBloodFX`) | **Pampel Games Gore Simulator** (`Assets/03_ThirdParty/PampelGames/GoreSimulator`) |
|---|---|---|
| What it does | Blood bursts as vertex-animated meshes (positions/normals baked into EXR textures), plus box decals. 35 prefabs, no particles | Cuts a skinned character at a bone, detaches chunks (with caps), explodes bodies, ragdolls; URP blood particles and skinned decals |
| Render pipeline | **Built-in.** All 3 shaders are `CGPROGRAM` + `UnityCG.cginc` with no URP tag. Their queues sit inside URP's opaque range. No material uses a Unity built-in shader, so nothing is pink because of a material, but the shaders themselves are fragile under URP 17 | **URP-native.** All 5 Shader Graphs target `UniversalTarget`; the project's Shader Graph 17.3.0 matches |
| URP patch | `URP.unitypackage` would add 49 assets at `Assets/KriptoFX/...`: **a second copy**, not an in-place update. Those assets **reuse the installed GUIDs and class names**, causing GUID conflicts and duplicate-class compile errors. It covers 18 of 35 prefabs, and its blood shader is still `CGPROGRAM`. Its only real URP piece is a `DecalProjector` + decal Shader Graph | Not needed |
| Decals | Installed: a depth-texture box decal. It needs `_CameraDepthTexture`, which is on in `Zombera_HighQuality_URPAsset` and **off** in the Build Profiles asset. Patch: URP `DecalProjector` | `SkinnedDecal` graph on the body |
| Lifetime and cost | **No pooling, and effects are never destroyed**: every hit leaks a GameObject and **two** material instances, and `BFX_DecalSettings` keeps updating every frame forever. No per-frame allocation | Pooled (`PGPool`, `PooledMesh.prefab`); `DespawnDetachedObjects` / `ResetCharacter` clean up; no `Update` in the core |
| Dependencies | None | Burst 1.8.28 and Collections 2.6.2 present; Mathematics transitive |

The project's high-quality renderer (`Zombera_HighQuality_Renderer.asset`) already has an active
`DecalRendererFeature`, so URP `DecalProjector` decals will draw.

### 10.2 Can Gore Simulator cut our characters?

- **How it works.** An editor-only **Initialize** step bakes one `SO_Storage` asset per unique mesh and bone set,
  holding chunk meshes, cut-index tables and vertex remaps (the demo's storage is 2.5 MB).
  - It needs one **Read/Write-enabled** `SkinnedMeshRenderer`; other renderers are only baked, never cut.
  - It needs at least 2 bones; per-bone capsules and a ragdoll are optional.
  - At runtime each cut re-bakes the *pose* with `BakeMesh`, but the *topology* must match the baked mesh exactly.
  - There is **no runtime bake API**: `Initialize()` only reloads an existing storage.
- **Zombies: yes, with work.** Zombies spawn from **baked UMA body prefabs**: 16 twins, each with a fixed mesh. They
  are pooled and reused but never rebuilt (`ZombieSpawner`, `ZombieBodySource`), so one storage per body prefab
  works. Caveats:
  - The twins have **LOD groups** and only one renderer is cut, so a gored corpse must be pinned to LOD0.
  - Meshes must be Read/Write, which keeps a CPU copy of each mesh in memory.
  - 16 storages of several MB each: measure in G0.
  - Clothing on separate renderers isn't cut unless it is merged.
- **Live humans (squad, civilians, police): no.** They are live `DynamicCharacterAvatar`s. Clothes, wardrobe and race
  changes rebuild them with `BuildCharacter()`, which replaces the mesh and the bones. That makes a baked storage
  stale, and there is no runtime way to re-bake one. A human who dies and turns becomes a *separate* zombie prefab
  (`DeathTurnService`), and that prefab *can* be cut.
- **Cost per cut:** synchronous main-thread work; its Burst jobs complete immediately. The remaining body is
  rebuilt **from the whole original mesh**, with new vertex, normal, tangent, weight and UV arrays, a LINQ `Sum` and
  `ToArray` copies. That breaks `AGENTS.md` §5's no-allocation rule unless cuts are rare and capped. It must be
  measured (G0).

### 10.3 Proposed design

- **Rules decide, presentation shows.** `CombatEncounterManager` and the other damage callers decide a hit, and a
  presentation bridge spawns the blood and gore. No gore code goes in the rules.
- **One hit context for every source.** Today the global `UnitDamagedEvent` / `UnitDeathEvent` carry no hit point,
  normal, direction or damage type. A fatal hit also publishes death *before* the gun's `WeaponHitEvent`.
  - Add an optional `in HitContext` to `DamageSystem.ApplyDamage`: point, normal, direction, zone, damage type,
    weapon class, can-sever, lethal.
  - `DamageSystem` publishes `UnitWoundedEvent` **before** `TakeDamage`, so it arrives before any corpse cleanup.

| Source | Where its context comes from |
|---|---|
| Melee | The swing trace (§5.2): contact point, capsule normal, swing direction, zone. Can-sever = blade or axe at release speed above a threshold |
| Guns | `WeaponSystem.Firearm.Shot.cs` already holds `_victimPoints` / `_victimNormals`; pass them in |
| Explosives | `_blastPoints` / `_blastNormals` (`WeaponSystem.Firearm.Explosive.cs:160-163`) |
| Lance | The sweep tip (`RidingService.Lance.cs:131-135`) and horse velocity |
| Trample, car run-over | Root position + velocity; no sever, blunt blood only |

- **`GorePresenter`** (beside `SfxGameplayBridge`) subscribes to `UnitWoundedEvent`. It reads
  `GameSettings.BloodAndGore` through the same adapter `WeaponVfxPool` uses and gives the three levels meaning:
  today Reduced and Full behave the same, while here Reduced = blood and Full adds dismemberment.
  - It plays blood from a pre-warmed **`GoreFxPool`**: bursts and URP `DecalProjector`s, animated with a
    `MaterialPropertyBlock`, with no material instance per decal.
  - On Full, a lethal can-sever hit on a zombie in L0 range calls `GoreSimulator.ExecuteCut(boneName, point,
    force)`. The bone comes from the zone: head to neck, arms and legs by the side the trace hit.
  - On Full, an explosive lethal hit calls `ExecuteExplosion`.
  - Gun blood moves here from `WeaponVfxPool`'s blood branch (an ask of Weapons), so it can know about lethal hits.
- **Corpses and pooling.**
  - Corpses return to the spawner pool after 45 s and come back as *living* zombies, so `ZombieSpawner.ReturnToPool`
    must call `ResetCharacter()` and `DespawnDetachedObjects()`.
  - Detached limbs and decals live in **world space**, never under the corpse.
  - Gore Simulator's own ragdoll and collider setup stays **off**: zombies already have a ragdoll rig
    (`ZombieAnimationController.Utils`).
- **Budget.** The GPU is already the limiter (`docs/playtest-loop.md`).
  - Caps: 12 live blood bursts; 32 decals (oldest recycled, 30 m draw distance, at most 3 per body); 16 detached
    limbs (they shrink away after 20 s); at most 1 cut per frame and 4 per second.
  - Off-screen (L2, §5.6) hits spawn nothing; beyond 40 m only a decal.
  - Everything is pre-warmed, with no `Instantiate` per hit.
  - Dismemberment is a rare, capped event. Its per-cut allocation is acceptable only if G0 measures it under ~2 ms
    on a LOD0 body.
- **KriptoFX.** Never import its URP patch. Its bursts do look volumetric, so it stays an option for **G3**: port
  `BFX_Blood`, one vertex-animation-texture shader, to a URP Shader Graph, reuse its meshes and EXRs, and drive them
  from `GoreFxPool` instead of its own scripts. Only if the user prefers its look side by side.
- **Save.** Nothing to save. Dead zombies and corpses are not saved today (`ZombieSaveProvider` skips them), and
  Gore Simulator has no severed-state persistence. After a load, corpses and limbs are gone, as now.

### 10.4 Phases

These are independent of S1–S6, except that G2 wants the melee trace for blade severs.

| Phase | What | Proof |
|---|---|---|
| **G0** | One short slot. Render both packs' demo prefabs under URP 17 (pink check, screenshot for the user). Gore Simulator Initialize on **one** zombie twin's LOD0 in a scratch prefab: storage size, ms and GC bytes per cut | Numbers + screenshots; scratch assets deleted after |
| **G1** | Blood for every source: `HitContext`, `UnitWoundedEvent`, `GorePresenter`, `GoreFxPool` (Gore Simulator's URP blood + `DecalProjector`); Off/Reduced honoured | Lab: budget and pool tests, no allocation per hit after warm-up. Slot: gun, melee and car hits show blood; frame time against today |
| **G2** | Full level: storages for the 16 twins, cut by zone on lethal sever-capable hits, LOD0 pin, `ResetCharacter` on pool return | Slot: 20 kills; a pooled zombie reappears whole; cut cost within budget |
| **G3** (optional) | KriptoFX look: URP port of `BFX_Blood`, shown side by side with G1's blood | The user's verdict |

### 10.5 Working without the packs (D16: they stay untracked)

A clean checkout has neither pack, so nothing first-party may need them to compile, load or play.
- **Code isolation.** All Gore Simulator calls live in one small adapter assembly, `Zombera.Gore.PampelAdapter`, with
  `defineConstraints: ["ZOMBERA_GORE_PAMPEL"]` and a `versionDefines`/`define` set only when `PG.GoreSimulator` is present.
  - Rules and presentation talk to an `IDismemberer` interface in `Zombera.Core`. With no adapter it resolves to a
    no-op, which means blood only, never an error.
  - KriptoFX is never referenced from code (G3 would port its shader into our own folder).
- **Asset isolation.** No tracked prefab or asset of ours references a pack asset by GUID.
  - The Gore Simulator component and its `SO_Storage` per zombie twin are **not** baked into the twin prefabs.
  - The adapter adds the component at spawn from a storage table loaded by name from an untracked folder. A missing
    table or storage means no dismemberment for that body, logged once.
  - Blood materials and particle prefabs are loaded the same way. When absent, `GoreFxPool` falls back to its own
    tracked quad and decal, as `WeaponVfxPool` already does.
- **Proof.** The offline compile gate builds every first-party assembly twice, with and without the pack folders
  present, and both must give 0 errors. A pack-absent play probe in a G-slot checks blood still shows and no errors log.
- **Commits.** Commits never stage pack paths or anything under `Assets/03_ThirdParty/KriptoFX` or
  `Assets/03_ThirdParty/PampelGames`, and the staged set is checked before every commit.

Asks of other chats (only after approval):
- Weapons: move gun blood to `GorePresenter` and pass the hit context.
- UMA zombies (`local_9f060ed5`): Read/Write on the 16 twin meshes, and the LOD0 pin.
- Riding and Vehicles: the hit context.
- Settings owner: the `BloodAndGore` description already mentions dismemberment; nothing new is needed.
