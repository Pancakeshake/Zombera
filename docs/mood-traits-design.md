# Mood, traits, tiredness and mental breaks: design for review

Status: **decided 2026-11-03** (user answers in §8). M0–M1 build next, offline first. No code exists yet.
Written 2026-11-03 against live `d2ee2b5d2`. Research notes (read-only DeepSeek runs) are in
`A:\ZomberaTemp\mood-research\findings\`; every claim below about existing code was read there or checked by hand.

The user's ask: *"id like to investigate adding a mood, traits, tired system similar to how rimworld works as well
as mental breaks etc"*.

---

## 1. The short version

- **About half the foundation already exists.** Tiredness exists as `MemberJobProfile.Fatigue01`, with a work-speed
  penalty and rest rules. Twenty personality traits exist (`TraitTable`), three per NPC, and recruits keep theirs.
  The game clock publishes game-hour ticks, and the event bus already carries deaths, damage, combat and turning.
- **Three things are missing:** a mood value, a thought list, and a break state. These are new.
- **Some inputs belong to other chats and are not on live:** hunger and thirst (Farming F1, `Core/Needs/BodyModel`,
  branch only), beds (no bed system, and Base Building has not planned one), and a kill event that names the killer.
- **Morale was removed once before.** It was an old *stat* that changed accuracy, evasion and speed, and
  `docs/attributes.md` records it as "deliberately removed" without a reason. This proposal deliberately differs:
  mood drives **behaviour** (breaks and inspirations), not a constant stat penalty. The user should confirm that
  difference (§8, D5).
- **Smallest playable slice (M1):** 8 thoughts fed from events that already exist, a mood bar on the squad HUD, one
  minor break (*Sulk*: refuses work) and one major break (*Panic*: runs from the threat), saved per member. That is
  one Unity slot after an offline proof.
- **User's answers:** the player's own character has **no mood**. Breaks are **harsh, RimWorld-like**: units can walk
  out for good, and berserk units attack anyone nearby, squad included. **Any break can happen at any time**,
  mid-fight included.

---

## 2. What already exists

### 2.1 Squad members, identity and save

| Piece | Where | What matters for mood |
|---|---|---|
| `SquadMemberSaveData` | `01_Core/Systems/SaveData/PlayerSaveData.cs:47-62` | One record per member. A new nested `mood` block goes here, beside `stats` |
| `UnitStatsSaveData` | same file `:64-149` | The pattern to copy: nested, additive, a `has…Data` presence flag for old saves |
| `PlayerSaveProvider.CaptureUnitState` / `ApplyUnitState` | `02_World/SaveIntegration/PlayerSaveProvider.Save.cs:137-177`, `.Load.cs:223-250` | One capture line and one apply line per block |
| `NpcMemberSaveBridge` | `02_World/NpcDialogue/NpcMemberSaveBridge.cs:12-47` | The static bridge to copy: `Capture(Unit, data)` / `Apply(Unit, data)` |
| Identity key | `SquadMemberSaveData.unitId` | Key mood by **`unitId`**, never `SquadMember.MemberId`: MemberId is not saved and is overwritten on load (`SquadMember.cs:202-208,225-236`) |
| Player | `PlayerSaveData` (`PlayerSaveData.cs:34-44`) | The player is **not** in `squad`. The player has no mood (D1), so `PlayerSaveData` is untouched |
| Envelope version | `SaveMigrationService.CurrentVersion = 6` | Per-member blocks are versionless and additive; an absent block must read as "no data", not as mood 0 |

**Hazard (Squad Jobs p9, open):** on load, one recruit can end up held by two units (a squad prefab and a population
`Survivor(Clone)`), and save writes two rows for it. The 2026-11-03 slot showed it (FAIL 6/7, restored). Mood would
be restored twice onto the duplicate. **No mood slot until p9 lands.** Mood is not built on the duplicate behaviour.

### 2.2 Tiredness, schedules and work (Squad Jobs)

- `FatigueModel` (`00_Framework/Core/Jobs/FatigueModel.cs`) is pure and static. State lives in
  `MemberJobProfile.Fatigue01` (0..1). It rises at 1/16 per game hour awake, falls at 1/6 per hour in bed and at 1/10
  on the ground. At 1.0 it latches `FatigueStopped`, which clears below 0.7.
- `NeedsMultiplier`: work speed is 1.0 up to fatigue 0.3, then falls to 0.6 at 1.0.
- **Beds don't exist.** `SquadWorkerFacts.IsInBed => false` (`03_Characters/Work/SquadWorkerFacts.cs:168`), so every
  sleeper recovers at the ground rate.
- **Schedules** are per member, 24 slots of Work, Sleep, Free or Any (`DaySchedule.cs`).
- **Work speed:** `WorkSpeed.DtWork = minutes × (1 + skill) × fatigue × body` (`WorkSpeed.cs:7-23`). The body term
  is reserved for Farming's hunger multiplier. This is the single place a work-speed effect would go.
- **Where a break plugs in:** `JobBoard.CanClaimNow` / `SquadWorkerFacts.EligibleNow` refuses *new* work.
  `WorkerBrain.PassesActivationGate` releases a current claim, as direct control already does.
  `WorkerBrain`'s `HandleAlert` slot takes movement ownership for a break that needs to move
  (`WorkerBrain.Lifecycle.cs:95-137`, `WorkerBrain.AlertFallback.cs:27-65`).
- **Tick:** the job board advances on `GameEnvironment.GameHoursAdvanced`, and `WorkManager` schedules every 0.5 s.
  `AITickManager` is for zombies only.

### 2.3 Traits and the social layer (NPC dialogue)

- `TraitTable` (`00_Framework/Core/Social/TraitTable.cs`) holds **20 traits: 8 exclusive pairs and 4 free traits**,
  three per profile, held as an `int` mask (12 free bits). The pairs are brave/cowardly, greedy/generous,
  suspicious/trusting, flirtatious/shy, hot-headed/calm, kind/cruel, talkative/quiet and proud/humble. The free
  traits are pious, cynical, loyal and opportunist.
- Today traits change dialogue only: trust, fear, mood and attraction base stats, voice, line choice and prices.
- **Recruits keep their profile:** `npcKey` and `npcProfileJson` are saved per member, and the profile is pinned in
  the registry on load (`NpcMemberSaveBridge.cs:31-47`).
- **A second trait list exists.** `SurvivorController.traits` holds strings such as "Loyal", "Distrustful" and
  "Desperate", plus `morale = 50`, and is used only for the recruit-chance roll (`SurvivorController.cs:26-62`).
  The squad UI reads this list. A trait system must merge the two lists, not add a third.
- `NpcSocialState` has a 0..100 `Mood`, `Fear` and `Trust`, but these are the NPC's feelings **toward the player**,
  not a mental state. Don't reuse that field for squad mood.
- **There are no unit-to-unit relationships.** "Friend died" can only mean "squadmate died" until a relationship
  model exists.
- **Flee:** civilians have a run gait (`CivilianWalker.SetFleeing`, `CrowdSimulation` Flee release), but it is
  crowd-sim specific. Squad units are NavMeshAgents, so a squad *Panic* break needs its own movement. It reuses the
  pattern, not the code.

### 2.4 Health, combat and events

| Event | Raised by | Thought it can feed |
|---|---|---|
| `UnitDeathEvent` (UnitId, PersonId, Role, Position, DamageSource) | `UnitHealth.Die` | Squadmate died, saw someone die |
| `UnitDamagedEvent` (amount, current/max HP, source) | `UnitHealth.TakeDamage` | Got hurt, badly wounded |
| `UnitTurnedEvent` (DeadUnitId, ZombieUnitId, PersonId) | `DeathTurnService` | Squadmate came back as a zombie |
| `CombatEncounterStarted/Ended` (winner, loser, reason) | `CombatEncounterManager` | In a fight, won a fight |
| `UnitBlockBrokenEvent`, `KnockoutEnded` | direct defence / knockout | Later: a "rattled" memory thought |
| `SquadRosterChangedEvent` | squad | New face joined, someone left |

Gaps:

- **No killer attribution.** `UnitDeathEvent` has a raw `DamageSource` GameObject only. `UnitStats.RecordKill` knows
  the killer (melee: `CombatEncounterManager.Melee.cs:390`, guns: `WeaponSystem.Firearm.Shot.cs:291`) but raises
  nothing. "Killed a zombie" needs a small `UnitKilledEvent { KillerUnitId, VictimUnitId, VictimRole }` from the
  Combat and Weapons owners.
- **Health is HP only.** There are no wounds, bleeding, pain or infection. A bite is an animation, not an infection.
  Thoughts can say "badly hurt", not "lost an arm".
- **Food:** `UnitInventory.ConsumeItem` heals by `healAmount` and passes `mealQuality` to Constitution XP only.
  There is no raw/cooked flag and no hunger on live. Farming F1 adds energy, weight and hydration in `Core/Needs`.

### 2.5 Time, indoors and UI

- **Clock:** `DayNightController.Instance`: `CurrentHour`, `DayNumber`, and
  `CurrentPhase` (Night is `<5` or `≥21`). `GameEnvironment.GameHoursAdvanced` carries deltas and
  `GameEnvironment.ClockJumped` carries jumps. The default is **1200 real seconds per game day** (one game hour is
  about 50 real seconds). The rate has no getter, so code must accumulate deltas.
- **Indoors:** only `GameEnvironment.InteriorFocusInside`, and that is *camera* focus, not where a unit stands.
  There is no per-unit "inside" or "in my room". `HousePropRole` has a Bed role on props.
- **Squad HUD row** (`SquadMemberRowView`): name, health bar, selected, downed. Pushed by `HUDManager`, not polled.
  Stamina shows in the portrait strip (`SquadPortraitStrip`, refreshed about every 0.1 s).
- **Jobs tab** rows show status text and progress from `WorkManager.GetStatus` → `UiWorkerStatus`, with a 0.5 s
  poll plus a `Changed` event.
- **Squad management** has ten tabs: Squad, Inventory, Crafting, Skills, Overview, Formations, Jobs, Factions, Map
  and Missions.

---

## 3. How RimWorld does it (brief)

- **Mood is a sum of thoughts.** Each *thought* (moodlet) has a mood offset and either a timer (event memories such
  as "ate a fine meal" or "saw a corpse") or a live condition (situational ones such as "hungry", "in darkness" or
  "slept outside"). Identical memories stack, with diminishing weight and a cap. The current mood drifts toward the
  sum over hours instead of jumping.
- **Needs feed mood as thoughts.** Food, rest, recreation, comfort, beauty, outdoors and room quality each have
  levels such as Tired and Exhausted, and each level is a situational thought. Rest needs sleep, and sleep quality
  depends on the bed: ground, bedroll, bed or a shared room give different thoughts.
- **Break thresholds:** minor, major and extreme, at roughly 35%, 20% and 5% mood. Below one, a random break of that
  severity becomes likely over time. Traits shift the thresholds.
- **Break types:** minor breaks are a sad wander, food binge, hiding in a room or an insult spree. Major breaks are a
  tantrum, a drug binge, leaving the colony or a corpse obsession. Extreme breaks are berserk (attacks anyone), fire
  starting, running wild or a catatonic collapse. During a break the pawn is uncontrollable. Afterwards a
  **catharsis** thought (a large positive for a few days) prevents chain breaks.
- **Traits** are permanent modifiers. Some move baseline mood (Optimist/Pessimist), some move the thresholds
  (Iron-willed, Nervous, Volatile), some reweight specific thoughts (Kind, Psychopath, Bloodlust, Ascetic), and some
  change work or sleep (Industrious, Lazy, Night owl). Several form spectrums where only one end can be held.
- **Recreation** is a need filled by activities. Using the same activity repeatedly raises tolerance.
- **Inspiration** is the reverse of a break: at high mood, a chance of a temporary boon such as inspired creativity,
  trade or recruitment, or a shooting frenzy.
- **Expectations and wealth** raise the bar as the colony gets richer. **Opinions between pawns** drive social
  fights, romance and "my friend died" thoughts.

### What fits Zombera, and what doesn't

| RimWorld idea | Fit | Why |
|---|---|---|
| Mood = sum of timed and situational thoughts | **Yes, core** | Data-driven, cheap, testable offline, readable in UI |
| Mood drifts toward its target | **Yes** | Stops one hit from flipping a unit; reads as fair in real time |
| Minor/major/extreme thresholds, trait-shifted | **Yes** | Clear tension curve |
| Uncontrollable for a whole day | **Change** | Game days are 20 real minutes, so a day-long break is too long. Use break lengths in game hours (§4.4) |
| Breaks mid-firefight | **Yes (user, D3)** | Any break, any time. The HUD warning and toast carry the fairness load |
| Berserk attacks squadmates | **Yes (user, D2)** | Harsh, RimWorld-like: berserk attacks anyone nearby |
| Rest need and bed quality | **Yes, already half built** | `Fatigue01` *is* the rest need. Bed thoughts wait for beds |
| Recreation and tolerance | **Later or skip** | Needs a building catalogue and joy activities, which don't exist (D6) |
| Room beauty, expectations, wealth | **Skip for now** | No per-unit room truth, and base value isn't tracked |
| Inspirations | **Yes, later (M5)** | Positive counterweight; the unused `GetLeadershipAuraRadiusMultiplier` could carry a "Rally" boon |
| Pawn-to-pawn opinions | **Later (M6)** | No relationship model. M1 treats all squadmates alike |
| Player as one of the pawns | **No (user, D1)** | The player's own character has no mood. Squadmates under direct control: §4.6 |

---

## 4. Proposed design

### 4.1 Where it lives

Copy the shape of Squad Jobs and Crafting: pure rules in `Zombera.Core`, testable offline, with a thin Unity host.

| Code | Assembly / folder | Owns |
|---|---|---|
| `MoodBoard`, `MemberMoodState`, `MoodMath`, `BreakRules`, `ThoughtCatalog`, `TraitMoodEffects` | `00_Framework/Core/Mood/` (Zombera.Core, ns `Zombera.Mood`) | All mood rules; no `UnityEngine` beyond what Jobs already uses |
| `thoughts.json`, `breaks.json` | `Assets/Resources/Zombera/Mood/` (beside `Crafting/recipes.json`) | Tunable numbers. Promoted to data per AGENTS.md §3 |
| `MoodHost` (MonoBehaviour) | `03_Characters/Mood/` (Zombera.Gameplay) | Subscribes to the clock and events, adapts `Unit` → member id, drives the board |
| `MoodEventFeed` | same | Turns game events into `AddThought` calls |
| `BreakDriver` | same | Applies a break's behaviour to a unit (claim gate, order gate, movement) |
| `MoodMemberSaveBridge` | `02_World/SaveIntegration/` or `03_Characters/Mood/` | Copy of the `NpcMemberSaveBridge` pattern |

**Ownership table row (new):** `MoodHost` → `MoodBoard` owns per-unit mood, thoughts, traits' mood effects and break
state. Other systems **read** `IsBreaking(unitId, out BreakKind)` and `Mood01(unitId)` and never write.

### 4.2 Data model

```text
MemberMoodState                          (one per squad member, never the player's character; keyed by unitId)
  float  Mood            0..100, current; drifts toward Target
  float  Target          recomputed each mood tick (not saved)
  ActiveThought[] Memories   fixed-capacity array (16), no per-tick allocation
       short DefIndex   index into ThoughtCatalog (saved by string id)
       float HoursLeft
       byte  Stacks
  BreakState Break
       BreakKind Kind   None | Sulk | Hide | Binge | Wander | Panic | Freeze | RefuseOrders | Berserk | Catatonic | WalkOut
       float HoursLeft
  float  CatharsisHours
  int    MoodTraitMask  extra mood-only traits (see 4.5); dialogue traits come from the NpcProfile
  uint   RngState       per-member seeded stream, so break rolls replay in offline tests
```

**Needs are not copied.** Rest is read from `MemberJobProfile.Fatigue01`. Hunger and thirst will be read from
Farming's `BodyModel`. Mood only turns them into *situational thoughts*.

**Two kinds of thought.**
- **Memory:** added by an event. It has a duration and a stack limit, and each extra stack counts half (×1, ×0.5,
  ×0.25…).
- **Situational:** rebuilt every mood tick from conditions such as tired, badly wounded or out after dark. Never
  saved, because it is recomputed.

**Mood math, per mood tick.**
`Target = 50 + traitBaseline + Σ memory offsets (stack-weighted, trait-scaled) + Σ situational offsets + catharsis`,
clamped to 0..100. `Mood` moves toward `Target` at 10 points per game hour, about 1 point per 5 real seconds.

### 4.3 Thoughts and what feeds them

Offsets are on the 0..100 scale and durations are in game hours (1 game hour ≈ 50 real seconds). All numbers are
starting values for the offline balance lab, not settled.

| Id | Kind | Source (existing unless marked) | Offset | Duration / stack | Phase |
|---|---|---|---|---|---|
| `squadmate_died` | memory | `UnitDeathEvent`, Role SquadMember or Player; every squad member | −12 | 72 h, 3 | **M1** |
| `saw_squadmate_die` | memory | same, plus within 25 m | −8 | 24 h, 3 | **M1** |
| `saw_death` | memory | `UnitDeathEvent` of a civilian or NPC within 20 m | −3 | 12 h, 5 | **M1** |
| `got_hurt` | memory | `UnitDamagedEvent` on self, ≥10% of max HP | −3 | 4 h, 3 | **M1** |
| `badly_wounded` | situational | HP < 35% | −8 | — | **M1** |
| `tired` / `exhausted` | situational | `Fatigue01 ≥ 0.7` / `FatigueStopped` | −4 / −10 | — | **M1** |
| `won_fight` | memory | `CombatEncounterEndedEvent`, Winner = self | +3 | 6 h, 5 | **M1** |
| `catharsis` | memory | a break ended | +20 | 24 h, 1 | **M1** |
| `squadmate_turned` | memory | `UnitTurnedEvent`, DeadUnitId was squad | −10 | 48 h, 2 | M2 |
| `new_face` | memory | `SquadRosterChangedEvent` added | +2 | 24 h, 2 | M2 |
| `killed_zombie` | memory | **new** `UnitKilledEvent` (Combat/Weapons) | +1 | 6 h, 10 | M2 |
| `fought_for_life` | memory | `CombatEncounterStartedEvent` on self | −2 | 1 h, 5 | M2 |
| `out_after_dark` | situational | Night phase and away from base (**needs** a base anchor, not on live) | −4 | — | M3 |
| `slept_in_bed` | memory | woke from sleep with `IsInBed` (**needs** beds) | +4 | 12 h, 1 | M3 |
| `hungry` / `starving` / `thirsty` | situational | Farming `BodyModel` (**branch only**) | −6 / −20 / −8 | — | M3 |
| `ate_meal` | memory | `ConsumeItem` → `mealQuality` | +2 to +8 | 8 h, 1 | M3 |
| `ate_raw` | memory | needs a raw flag on food items (Farming) | −5 | 6 h, 1 | M3 |

**No "slept on the ground" penalty until beds exist.** Today every sleep is on the ground, so the thought would hit
every member permanently. It arrives with beds, as a pair with `slept_in_bed`.

**Example:** a tired member watches a squadmate die next to them: 50 − 12 − 8 − 4 = **26**, inside the minor break
band. If they were also badly hurt: **18**, inside the major band. That is the intended tension.

### 4.4 Breaks

**Thresholds:** minor < 35, major < 20, extreme < 5, shifted by traits.

**Chance:** while below a threshold, the mean time to a break is 8 game hours for minor, 4 for major and 1.5 for
extreme. That is about 6.5, 3.3 and 1.2 real minutes. Each mood tick rolls `p = dt / meanTime` on the member's
seeded stream. When a break starts, the kind is weighted by traits (below), and catharsis follows when it ends.

| Severity | Break | What the unit does | Plugs into | Length | Phase |
|---|---|---|---|---|---|
| Minor | **Sulk** | Drops its job and claims none; still follows orders and defends itself | `CanClaimNow` + `PassesActivationGate` (Squad Jobs) | 3 h | **M1** |
| Minor | Hide | Walks to the nearest house or base and stays put | break movement slot | 3 h | M4 |
| Minor | Binge | Eats extra food from stores (needs Farming F1) | Inventory take | one meal | M4 |
| Minor | Wander | Walks aimlessly near base, ignores jobs | break movement slot | 2 h | M4 |
| Major | **Panic** | Runs away from the nearest threat and won't fight or take orders | break movement slot + order gate | 0.3 h (~15 s) | **M1** |
| Major | Freeze | Cowers on the spot; can't fight or move; takes extra damage | order gate + combat | 0.2 h | M4 |
| Major | Refuse orders | Ignores RTS commands, keeps defending itself | `CommandSystem` gate (owner TBD) | 2 h | M4 |
| Extreme | Berserk | Attacks the nearest living unit, **squadmates included** (D2), ignores orders and cover | combat targeting + hostility override | 0.5 h | M4 |
| Extreme | Catatonic | Collapses as if knocked out; carry them home | knockout path | 4 h | M4 |
| Extreme | Walk out | Leaves the squad **for good** (D2): drops off the roster, walks away with their gear, and is never re-recruitable | roster + population | permanent | M4 |

**Combat rule (D3):** any break can start at any time, mid-fight included. A Sulk mid-fight still lets the unit
defend itself; it only drops work and job claims.

**Trait weighting:** cowardly → Panic ×3; hot-headed → Berserk and Refuse orders ×3; calm → never Berserk; proud →
Refuse orders ×2; loyal → never Walk out.

### 4.5 Traits

Reuse the 20 dialogue traits. Every recruit already has three, and they are saved. Give them mood meaning in
`TraitMoodEffects` (data, not code):

| Trait | Mood effect |
|---|---|
| brave / cowardly | thresholds −5 / +5; `fought_for_life` ×0.5 / ×1.5; cowardly favours Panic |
| calm / hot-headed | thresholds −5 / +3; calm never Berserk; hot-headed favours Berserk and Refuse orders |
| kind / cruel | death thoughts ×1.25 / ×0.5; cruel `killed_zombie` ×2 |
| loyal | squadmate thoughts ×1.5; never Walk out |
| cynical | baseline −3 |
| pious | baseline +2; `squadmate_died` ×0.75 |
| proud / humble | proud favours Refuse orders; humble `got_hurt` ×0.75 |
| trusting / suspicious | `new_face` ×1.5 / gives −2 instead |
| greedy, opportunist | Walk out more likely at extreme; later: loot thoughts |
| generous, flirtatious, shy, talkative, quiet | none in M2. They wait for relationships and recreation |

**Optional new mood-only traits (D4):** optimist/pessimist (baseline +6/−6), iron-willed/nervous (thresholds
−8/+8) and night owl (no `out_after_dark`, tires slower at night). They would use 5 of the 12 free mask bits and
need dialogue weights of 0.

**Who gets traits:** recruits keep their `NpcProfile` traits. Squad prefab members (no profile) get three traits
rolled once from their `unitId` seed and saved in `MoodTraitMask`. The player's character gets none (D1).

**Merging `SurvivorController.traits`:** map its strings onto `TraitTable` (Loyal → loyal, Distrustful →
suspicious; Desperate has no match, so it stays recruit-only) so the squad UI shows one list. This is a separate
small change for the NPC dialogue owner.

### 4.6 The player's own character, and direct control

**User's answer (D1): "No mood for player".** The open point was whether that means the player's own character, or
whichever unit is under direct control at the time. **My call: mood belongs to the unit, not to whoever holds the
controls.**

- **The player's own character** (`UnitRole.Player`, the leader) has **no mood, no thoughts, no traits and no
  breaks**, ever. `MoodHost` never registers it, it has no mood bar, and it is the one unit that can always be relied
  on. Its death still feeds `squadmate_died` to everyone else.
- **A squadmate under direct control keeps its mood.** Thoughts still arrive and mood still drifts, so taking control
  is not a way to launder a bad mood. While controlled, **no new break starts**: the roll is skipped, because a break
  would take the controls from the player. On release, rolls resume on the next mood tick. If mood is still below a
  threshold, a break can follow quickly.
- **A unit already in a break can't be taken under direct control.** The acquire is refused with a toast ("Maria is
  panicking"), the same way RimWorld won't let you draft a breaking pawn. Walk out ends the unit's membership, so
  there is nothing left to control.
- Why not "whoever is controlled has no mood"? Then switching control onto a squadmate would wipe or freeze its
  mood, and switching away would bring it back. Players would hop control to dodge breaks, and the state would be
  hard to save. Unit-owned mood avoids both.
- **No continuous mood penalty to stats** (D5). The removed morale stat did exactly that. Only *breaks* touch
  combat. The "shaken" debuff in the first draft is dropped: with D1 there is no controlled-unit break to convert.

### 4.7 Player-facing UI

| Where | What | Data path |
|---|---|---|
| Squad portrait strip (`SquadPortraitStrip`) | Thin code-built mood bar under stamina, tinted by band (green / amber / red / magenta while breaking) | The strip's existing 0.1 s `TickBars` reads `MoodBoard.Mood01`. Not `SquadMemberRowView`: that HUD row is legacy and wired nowhere (no prefab references it) |
| Squad tab, member detail | Mood number and target arrow; **thought list** (label, offset, time left, ×stacks); **trait tags** with tooltips | Poll `MoodBoard` every 0.5 s while open (as the Jobs tab does) |
| Jobs tab status | "Sulking", "Panicking" and so on, from `UiWorkerStatus` | Add `BreakKind` to `UiWorkerStatus` (Squad Jobs) |
| Toast | "Maria is panicking" | M1 uses the existing `AlertController.ShowAlert` (no production caller yet). Click-to-focus needs a new alert hook: M2 |

No auto-pause on breaks by default (D8).

### 4.8 Save and load

- New `[Serializable] MemberMoodSaveData mood` inside `SquadMemberSaveData` only. `PlayerSaveData` is untouched
  (D1). Fields: `hasMoodData`, `mood`, `memories[] {id string, hoursLeft, stacks}`, `breakKind` (string),
  `breakHoursLeft`, `catharsisHours`, `moodTraitMask`, `rngState`.
- Thoughts are saved by **string id**, so reordering `thoughts.json` never corrupts a save. Unknown ids are dropped
  with one log line.
- **Old saves:** `hasMoodData == false` means mood 50, no memories, no break, and traits rolled from the seed. This
  is the `staminaPool` lesson: an absent block must not read as mood 0, which would be an instant extreme break.
- Capture and apply go through one `MoodMemberSaveBridge.Capture/Apply` call each, in
  `PlayerSaveProvider.CaptureUnitState` and `ApplyUnitState` (priority 100). `MoodHost` must exist before that
  pass, or the apply has nowhere to go. Copy the `NpcSocialSaveProvider` (110) ordering lesson.
- Situational thoughts and `Target` are not saved; they are recomputed on the first tick.
- Clock jumps credit nothing. `GameEnvironment.ClockJumped` carries no reason, so a load can't be told from a
  sleep or a debug `SetHour`. Elapsed time comes from `GameHoursAdvanced` only. (`MoodBoard.AgeOnly` exists for
  when an "own sleep jump" signal is armed; today nothing calls `WorkManager.BeginOwnSleepJump`.)

### 4.9 Performance (AGENTS.md §5)

- **No `Update` per unit.** `MoodHost` subscribes once to `GameHoursAdvanced` and accumulates. It runs a mood tick
  every 0.1 game hour (about 5 real seconds) over all members, which is a few dozen thoughts in total.
- **Events don't allocate:** `AddThought(unitId, defIndex)` writes into a fixed `ActiveThought[16]`. When the array
  is full, the weakest memory is evicted.
- **Witness checks** ("within 25 m") loop over the squad, which is capped and small, with squared distances, and
  only on a death event. There are no physics queries.
- Situational inputs read already-cached values: `Fatigue01`, HP ratio and phase. Nothing calls `FindObjectsByType`.
- The UI polls only while its panel is open. HUD rows update on a band change.

---

## 5. Things needed from other chats

| Need | Owner | Blocks |
|---|---|---|
| p9 roster fix (one unit per recruit id) | Squad Jobs | Any mood Unity slot |
| `IsBreaking` read in `CanClaimNow` / `PassesActivationGate`; `BreakKind` in `UiWorkerStatus` | Squad Jobs | M1 Sulk |
| A movement owner for break moves (Panic), the same slot as Alert fallback | Squad Jobs (WorkerBrain) | M1 Panic |
| Order refusal gate in the RTS `CommandSystem` | RTS / direct control owner | M1 Panic, M4 Refuse orders |
| `UnitKilledEvent { KillerUnitId, VictimUnitId, VictimRole }` from `RecordKill` call sites | Combat + Weapons | M2 `killed_zombie` |
| `BodyModel` hunger, thirst and weight states; raw flag on food | Farming (F1, branch only) | M3 food thoughts, Binge |
| Beds, and `IsInBed` per sleeper | Base Building (not planned yet) | M3 bed thoughts |
| A base anchor at runtime (`BaseAnchors.TryGetNearest`, agreed, not on live) | Base Building | M3 `out_after_dark` |
| Map `SurvivorController.traits` onto `TraitTable` | NPC dialogue | M2 one trait list in UI |
| Mood and trait icons | HUD Icons | M1 HUD bar, M2 tags |

---

## 6. Phased build plan

Each phase ends offline (a `tools/offline-mood` lab, modelled on `tools/offline-crafting`) before any Unity slot.
Files stay under 500 lines, with complexity under 15.

| Phase | What | Proof |
|---|---|---|
| **M0** | Pure core: `MoodBoard`, `ThoughtCatalog` + `thoughts.json`, `MoodMath` (stacking, drift), `BreakRules` (thresholds, seeded roll, catharsis), save DTO round trip including the absent block | NUnit offline. The §4.3 example lands in the right band. A seeded break replays. An old save reads 50, not 0. A control that must fail |
| **M1** (smallest playable) | `MoodHost`, `MoodEventFeed` for the 8 M1 thoughts, `BreakDriver` for **Sulk** and **Panic**, HUD mood bar, toast, squad save bridge, direct-control rules (no roll while controlled, no acquire while breaking), player never registered | Offline compile gate, then **one Unity slot**: a squadmate dies beside a tired member, mood falls, a break fires (forced seed), Sulk drops the job, Panic runs and recovers, then save and load keeps mood, memories and break time. The player has no mood row |
| **M2** | Traits: `TraitMoodEffects`, seeded traits for non-NPC members, trait tags and thought list in the Squad tab; `squadmate_turned`, `new_face`, `fought_for_life`; `killed_zombie` once the event exists | Offline trait tables; one slot for the UI |
| **M3** | Needs: Farming's hunger, thirst and food quality; bed thoughts when beds exist; `out_after_dark` when the base anchor is live | Tied to Farming F8/F9 and Base Building slots |
| **M4** | Remaining breaks: Hide, Wander, Binge, Freeze, Refuse orders, Berserk (attacks squadmates too), Catatonic, Walk out (permanent) | One slot per movement-owning break family |
| **M5** | Inspirations at mood > 80 (Second wind: no fatigue gain for 6 h; Focused: +50% on one job column; Steady aim; Rally through the leadership aura); optional recreation | Offline + one slot |
| **M6** | Relationships: friend/rival opinions, "friend died" vs "squadmate died", social fights | Separate design pass |

---

## 7. Risks

- **Feels random in real time,** especially with harsh, any-time breaks (D2, D3). A break the player didn't see
  coming reads as a bug, and a Walk out or a berserk squad kill can't be undone. Mitigations: the HUD bar turns
  amber well before minor, a toast says why ("thoughts: saw Ana die −8, exhausted −10"), and durations are short.
  The balance lab (below) must show breaks are rare in a well-run base before M4 ships the permanent kinds.
- **Interaction with direct control and orders.** The order gate touches RTS command code nobody in this group
  owns yet, so it needs an owner before M1 Panic.
- **Duplicate units on load (p9).** Mood restores onto whichever unit holds the id.
- **Game-day length.** Every duration here assumes 1200 s per day. If the user changes day length, the hour-based
  numbers scale with it, which is intended.
- **Balance needs a lab run.** A 60-game-day squad simulation, like Farming's F3, must show breaks are rare in a
  well-run base and common in a starving, sleepless one.

---

## 8. Decisions for the user

Answered by the user through GrandPlan on 2026-11-03.

| # | Decision | User's answer |
|---|---|---|
| D1 | Does the player's own character have mood and breaks? | **"No mood for player."** Only the rest of the squad has mood and breaks. Interpretation in §4.6: the player's character only; a directly controlled squadmate keeps its mood |
| D2 | How harsh are breaks? | **"Harsh, RimWorld-like."** Walk out is permanent and on by default. Berserk attacks anyone nearby, squad included |
| D3 | Can breaks start mid-combat? | **"Any break, any time."** Minor breaks too |
| D4 | How many traits? | Accepted: reuse the 20 dialogue traits (3 per person) and add 5 mood-only ones (optimist/pessimist, iron-willed/nervous, night owl) |
| D5 | Should low mood also lower stats continuously? | Accepted: no. Mood drives breaks and inspirations only |
| D6 | Recreation need? | Accepted: not now; revisit after M5 |
| D7 | Friend/rival relationships? | Accepted: later (M6) |
| D8 | Pause the game when someone breaks? | Accepted: no auto-pause; a click-to-focus popup plus an optional setting |
| D9 | Who builds it? | Accepted: the investigation chat builds M0–M1, offline first; no Unity slot before Squad Jobs p9 lands |
