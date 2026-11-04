# Capture, prison and wardening — design (phase 1, design only)

Status: DESIGN, 2026-11-03. Prison chat, started by GrandPlan. Nothing in Assets, no editor calls. Facts are read-only from live `A:\Zombera` (branch `chore/deepseek-bridge-blender-pipeline`, `4d1811788`).

**The user, verbatim via GrandPlan:**
- "we should also make it so we can capture and recruit bandits and police with a wardening job and prison management system"
- "we should refactor our health system to allow for being knocked out and eventually waking back up bandits should generally knock the player out unless killed with a critical or knocked out and the player bleeds out they hence usually loot knocked out players of their belongings"
- On captives: "they should still be controllable, so after they recover they can attempt to break out other than that held forever or made to do slave work". That is mirrored here: prisoners can escape, and forced labour is in scope.

Direction is Kenshi-ruthless. Tiers and the recruit rule follow skill-plan PLAN §11d/§11e.

**Seam status:**
- **AGREED** means the owner replied with these names.
- **PROPOSED** means no reply yet, or the reply has not been confirmed back.

My acknowledgements of the AGREED rows are in the shared notes file `prison-wardening.md`; cross-session messaging was paused before they could be sent.

## 0. What exists (live, read only)

- **Knockout:** Melee's `UnitKnockout` (`05_Combat/Core/UnitKnockout.cs`) is the knockout state.
  - On live, `CanTie` is false.
  - Melee's p7 stack (offline-proved, not live) adds:
    - `UnitRestraint` (`IsTied`, `TryTie`, `TryFree`, `ClearSilently`, events `UnitTied`/`UnitFreed`);
    - `UnitKnockout.CanTie => IsOut && !IsRestrained`, `IsRestrained`, `IsGettingUp`;
    - `UnitIncapacitation.IsDowned`.
  - Melee's approved rules: tap E loots, and hold E offers Tie or Kill. A tied unit stays tied after waking until anyone frees it. Killing a KO'd or tied person is ordinary murder. Zombies attack KO'd and tied units.
- **Health:** `UnitHealth` at 0 HP calls `Kill()` (`UnitHealth.cs:110`), so there is no downed state yet. The new **Health refactor chat (health-knockout)** owns KO from damage, bleed-out and waking.
- **Missing:** there is no carry-a-body code anywhere, and no bounty or prison code.
- **Recruiting:** `RecruitService.TryRecruit(Unit, out reason)` is the one recruit entry. The rank gate isn't in it yet; it lands after skills-store's profile overload.
- **Jobs:** Squad Jobs' `JobBoard` has `JobSpec`, standing `GuardPost`s and `ReportSpotted`. Squad Jobs also owns the roster and the park/restore API, so recruiting goes through it.

## 1. Capture

Anyone alive who is human can be captured: bandits of every tier, police, army, Special Ops, Ironhaven, survivors, deserters and civilians. Zombies can't.

### 1.1 Bringing someone down alive
1. **Knockout from damage** (Health refactor `local_840b9318`, **AGREED**). A human at 0 HP goes KO unless a critical kills them or they bleed out.
   - **State to read:** `UnitKnockout.IsOut` means knocked out; `UnitIncapacitation.IsDowned` means out *or* tied ("cannot act").
   - **Health's read-only view:** `UnitVitals` on `UnitHealth` gives `IsBleeding`, `BleedRate`, `Blood` (0–100) and `SecondsToWakeEstimate`, plus `HealthState` {Healthy, Wounded, KnockedOut, BleedingOut, Waking, Dead}. A going-down event `UnitKnockedOut {Target, Cause, By}` is proposed.
   - **Weapon bias** (user, verbatim via GrandPlan: "so logically guns and swords will be aimed at being killing weapons whilst blunts style or electric are aimed to subdue etc"):
     - Blunt, unarmed and electric weapons tend to knock out.
     - Guns and blades tend to kill (more crits, more bleed-out).
     - So taking someone alive is mostly done with clubs, fists or shock weapons.
     - Health owns the numbers. Prison only recommends that the Subdue order is paired with a blunt, unarmed or electric loadout (a HUD hint, not a rule).
   - **Health P0 signatures (final, pure, namespace `Zombera.Health`):**
     - `enum CombatIntent : byte { Default = 0, Subdue = 1, Kill = 2 }`. Subdue means crit 0, so every downing hit is a KO.
     - `KnockoutTargetRules.MayTarget(intent, targetDowned, attackerIsZombie)`: a downed target may only be hit with Kill intent; zombies always may.
     - `VitalsState`: `IsOut`, `OutCause` (`KnockoutCause { Takedown, Trauma, BloodLoss }`), `GroggyLeft` (> 0 means Waking), `IsDead`, `DeathCause`.
     - `HealthStateClassifier.Classify` and `WakeRules.CanWake`.
     - The P1 adapter exposes these on `UnitHealth` (`IsDowned`, `CanWalk`), plus `UnitKnockedOut {Target, Cause, By}`.
   - **Subdue order:** it calls `UnitCombatIntent.Set(unit, CombatIntent.Subdue)` on each squad member (**AGREED**, Health P1 adapter).
     - `UnitCombatIntent` is a component in Zombera.Combat with `Intent`. `Of(unit)` returns Default when the component is absent.
     - `DamageSystem.ApplyHit` fills a Default `ctx.Intent` from the attacker's component; an explicit caller intent wins.
     - Target selection is Squad melee's picker: `KnockoutTargetRules.MayTarget(UnitCombatIntent.Of(attacker), target.Health.IsDowned, attackerIsZombie)`.
   - **Health P1 adapter on `UnitHealth`:** `IsDowned`, `CanWalk`, `UsesVitals`, `State`, events `KnockedOut`/`WokeUp`; global `UnitKnockedOut { Target, Cause, By, Position }`.
     - Default: human AI doesn't target downed humans, but crits can still kill.
     - Subdue: never targets downed humans, and its crits are downgraded to KO, so it lands no lethal hits.
     - Kill: finishes downed targets.
     - Zombies ignore intent.
   - **Bleed-out:** a KO'd captive who is bleeding dies unless treated. Stabilise with `FirstAid.TryTreat(medic, patient)` (Medical skill plus a bandage item): it stops the bleed at Medical 50+, and cuts it by about 60% at L1. Carrying neither pauses nor speeds up the bleed, so stabilise first, then carry.
   - **Waking:** Melee's `KnockoutEnded` fires once the unit is awake (behind Health's wake gate). The prisoner escape model starts on it.
   - **Re-subduing:** an escapee is beaten back to KO through the ordinary 0 HP path, with guards on Subdue intent; there's no special case.
2. **Stealth knockout takedown**, as already designed (Stealth rolls it, Melee applies a 60–180 s KO).
3. **~~Fallback~~ (dropped by user Q4):** `NonLethalGate.Register(owner, Func<Unit attacker, Unit target, bool>)` in Melee's lethal-hit path in `CombatEncounterManager` (**AGREED name**, Melee). Under a Subdue order, a would-kill **Blunt or Unarmed** hit on a human leaves them at 1 HP and calls `UnitKnockout.Apply(120–300 s)`. Firearms and blades never subdue.
   - This is new behaviour, so it needs the user's yes through GrandPlan, and it lands only after Melee's KO round.
   - **Recommendation:** fold it into the Health refactor instead.

### 1.2 Tie up: Melee's, built in its p7 stack. **AGREED.**
- **Action:** hold E on a KO'd human → Tie, through `UnitRestraint.TryTie(restrainer)`. Prison adds no restraint component. It reads `IsTied` and `UnitTied`/`UnitFreed`.
- **In the field:** a tied person stays tied until someone frees them. There's no self-escape in the field; escape rolls happen only at hold pieces (§2.3).
- **Witness** (**AGREED**, Stealth and Wanted):
  - Prison appends `WitnessKind.Kidnap = 12` itself, last in `WitnessKind.cs`, with the explicit value, and refers to it by name.
  - Prison publishes its own `TieUpEvent`. `StealthActionKind` gets nothing, because it covers only acts that Stealth resolves.
  - The witness call is `PerceptionService.Instance.ReportWitnessableAct(actor, WitnessKind.Kidnap, position, victimKey, 0f, VictimAwareness.Unknown, victim)`, the 7-argument overload in Stealth's pending stealth-p9.
    - `victimKey = WitnessKeyMath.VictimKey(PopulationPersonId.Of(victim), victim.gameObject.GetInstanceID())`.
    - Prison reports it only for a non-hostile victim or a police officer.
  - The 4 s tie is cancelled when an observer of that camp or tier changes `StateChanged` → Alerted, checked with `StateOf` per observer (the sneak-rescue pattern).
  - Wanted maps the kind to `CrimeKind.Kidnap`: heat 45 (two stars on its own), at the end of that enum.
  - Standing: Prison never calls `FactionStandingEvents` itself. Stealth's `WitnessActResolved` lets NPC Dialogue's reporter map Kidnap with `HumanWitnesses > 0` → `Captured`; an undetected kidnap costs nothing. **AGREED** with NPC Dialogue, for player-side actors only. NPC Dialogue's prison patch (kinds 11–16, `ReportHandedIn`) builds against Prison's `WitnessKind` append.

### 1.3 Carry: Prison's (`BodyCarry`, new)
- Pick up or put down a KO'd or tied human.
- **While carrying:** walk only, at most 0.6× walk speed, no attack, run, climb or vault. A stagger hit drops the body.
- **Weight:** the body is 70 kg against `CarryCapacity.LimitKg` (Inventory, read only).
- **Stealth** (**AGREED**): a carrier counts as upright for perception even when crouched, with posture factor 1.00 instead of 0.65 (+54%). The seam is `PerceptionService.SetCarrying(Unit carrier, bool carrying)`, which Stealth builds offline once carrying lands; until then a carrier keeps the normal crouch benefit. Footsteps follow from posture through `TickFootsteps`, so Prison publishes no footstep noise of its own.
- **Later:** vehicles (P5) and a carry clip pair (an asset need).

### 1.4 Imprison
A carrier at a free hold point uses **Imprison**. Prison calls Population's `TryTakePrisoner(CaptiveRef, "player.colony", HoldSite{PlayerBase, baseId}, HoldPoint{Piece, structureId})`, then adds its own `PrisonBook` row (§4).

## 2. Prison pieces, zone and escape

### 2.1 Pieces: Base Building's. **AGREED.**
- Category `BuildCategory.Prison = 8`, appended after Farm. Capacity is 1 for each row.

| Row | Restraint quality Q | Notes |
|---|---|---|
| `prison_shackle_post` | 1 | Outdoor. |
| `prison_cage` | 2 | Self-contained. NavMesh blocker. Gate-style door. |
| `prison_shackles_wall` | 3 | Snaps to a wall face. |

- `prison_cell_door` is deferred: a cell built from player walls needs an enclosure check that doesn't exist yet.
- Base Building owns placement, HP, save and materials.
- **Pose** (**AGREED**): Population owns the `IHoldPointResolver` interface in Core. In B4, Base Building registers `StructureHoldPointResolver` for `HoldPoint { Piece, structureId }`.
  - It returns the record's world position and yaw plus a per-row local offset: the cage centre, facing the door; 0.6 m out from the post, facing away; 0.5 m in front of the wall face, facing out.
  - It reads the tile store's record, so it works on unloaded tiles.
  - It returns false for a missing, Broken or non-prison piece. Prison treats false as "hold gone" → `MoveCaptive`, then the escape roll.
  - Anchor hold points stay Faction Presence's.
- **A broken piece:** Base Building appends `StructureLifecycleChange.Broken = 2`, raised whether or not the tile is loaded. Prison reacts with `MoveCaptive(ref, freeHoldPoint)`; if no hold point is free, the prisoner gets an immediate escape attempt at Q0 (§2.3).

### 2.2 Zone and guard coverage
- **No new claim type.** A hold piece counts only inside a claim (`BaseAnchors.TryGetNearest`). Rows key on `baseId`, which Base Building makes stable across loads in B4 (until then, base ids are given out in streaming order).
- **Guards are ordinary Squad Jobs `GuardPost`s** (`JobBoard.AddGuardPost`, Guard column). There's no separate warden guard type (**AGREED**, Squad Jobs).
- **Coverage `C`:** guards on posts within 12 m of the prisoner who are awake and not in combat, divided by the prisoners there, capped at 1.

### 2.3 Escape: pure, once per game hour per prisoner, only once they've recovered (after `KnockoutEnded`)

`p_attempt = 0.04 × restraintFactor[Q] × (1 − 0.85·C) × (1 + desperation) × skillFactor`, clamped to [0, 0.5].
- **restraintFactor:** Q0 1.0 (a broken or missing piece), Q1 0.5, Q2 0.25, Q3 0.08.
- **desperation:** 0.5·hunger01 + 0.5·(1 − mood01).
- **skillFactor:** 0.5 + Lockpicking/100 + Strength/200. Below 30% HP, halve it.
- **Cooldown:** 24 game hours after any attempt.

An attempt has two stages:
1. **Break the restraint:** success chance 0.8 − 0.2·Q (Q0 0.8 … Q3 0.2; P0 tuning, accepted by GrandPlan). On failure, mood −0.1 and resistance +5.
2. **Get out:** the prisoner sneaks for the claim edge using the perception model.
   - **Catch check** (skill-plan's suggestion): each guard in range rolls their Vigilance against the prisoner's Stealth or Agility, clamped the same way as the §12 Disguise roll. So a Vigilance 30 guard can't hold a level 80 raider.
   - **When a guard catches them:** `board.ReportSpotted(AwarenessKind.Alerted, guardWorkerId, point, hour, "prisoner-escape")`, then a squad Follow/Attack order on that guard, then `WorkManager.BackToWork` when it resolves (**AGREED**, Squad Jobs).
   - **Re-imprisoning:** the escapee has to be KO'd again and carried back.
   - **Escaped:** 60 m outside the claim, `ReleaseCaptive(ref, x, z)`. The prisoner's faction now knows where the base is (×2 rescue chance, §7).
- **Offscreen:** the escape resolves in data. Each guard post gives a 70% catch.

**One escape engine for every holder** (**AGREED**, Base Building, Squad Jobs). `PrisonRules` runs escapes for all three hold-site kinds, with a tuning row per holder:

| HoldSite | Attempt input | Restraint | Catch check |
|---|---|---|---|
| `PlayerBase` (player prison) | The formula above | Piece Q | Guard posts, Vigilance roll |
| `GovernmentSite` (station or Army cell) | The formula above | Cell = Q2 | Station police or site roster, Vigilance roll |
| `FactionSite` (bandit camp, player's people held there) | Passive ≈ 5% per day from the captive's skills (Base Building's number), ×2 while the camp is under attack | `captive.N` = Q1; `labour.N` = Q0 (unrestrained) | Faction Presence's camp guard and held-object alert |

- **Requests:** `BreakoutRequested(unitId, holdId)` from Squad Jobs (a player-ordered attempt by a captive squad member) is Prison's for every holder, so nobody filters by holder.
- **On any successful breakout:** Population's `ReleaseCaptive`; Squad Jobs' `ClearCaptive(unitId, at)` for a SquadMember (otherwise the roster keeps them Captive); `Released(..., BrokeOut)` for Government holders.
- **Sentence served:** `ClearCaptive` too.
- **Sentences:** `sentences[]` (timers and release rules) stays in Prison's save. Squad Jobs keeps only the roster status, and the CaptiveBook row is the whole squad-side record.

## 3. Wardening job: Squad Jobs' JobBoard. **AGREED.**

- **Column:** `JobColumns.Warden = "warden"`, appended at index 11, so Count becomes 12. Squad Jobs pads old saves.
- **Owner:** `OwnerKind.Prisoner = 7` (in `Zombera.Jobs`, not Inventory's enum). `OwnerId` is the personId: only Person-kind prisoners get jobs, so it fits in 56 bits. Jobs follow a prisoner who is moved, and all of a prisoner's jobs are cancelled on release, death or escape.

| Type id | Spec | Effect |
|---|---|---|
| `warden.feed` | Repeat, one per prisoner per game day. RequiredItems = 1 food, reserved through Inventory and consumed on the first Tick (the Craft pattern). | Resets hunger. Skipping it is the Kenshi lever (§4.3). |
| `warden.talk` | WorkAmount 30 game-min at skill 0, `HandlerAwardsXp`. | A recruitment talk (§5). Lowers resistance and trains the talk skill. |
| Guarding | An ordinary `GuardPost` at the prison. | Coverage (§2.2). Trains Vigilance through the existing guard XP. |
| Treatment | Later: a Medic-column type with a prisoner owner. | |

**Skill:** skill-plan recommends **option A**: reuse existing skills, with no new id (57/51 stays free).
- Persuasion trains Charm (19/13); breaking trains Intimidation (20/14); guarding trains Vigilance.
- Charm and Intimidation are reserved, not on main. Until NPC Dialogue lands them, talks use its stand-ins (Negotiation, Strength). The prison chat never adds enum values.
- XP goes through `RecordStatExperience(key, xp)` or `SquadWorkerFacts.AwardExperience`, never the kill path.
- Rates are a §10a row on the shared `round(scale × 1.072^(L−1))` curve, so L100 still takes about 400 active hours. That row is owed before P3.
- The board uses `"vigilance"` until the user decides (Q2).

## 4. Prisoner state (saved)

### 4.1 The captive row: Population's `CaptiveBook`, one model shared with Base Building's bandit kidnaps. **AGREED.**
- **Key:** `CaptiveRef { kind (Person | SquadMember), ulong hi, ulong lo }`. A Person's int personId sits in `lo`.
- **Row:** `[CaptiveRef, holderFactionId, HoldSite {FactionSite | PlayerBase, id}, HoldPoint {Anchor | Piece, id}, takenBy?, sinceDay]`. For a player prisoner, the holder is `player.colony` and `takenBy` is empty.
- **Calls:**
  - `TryTakePrisoner` (all or nothing; refuses dead, turned, jailed or already captive people).
  - `ReleaseCaptive(ref, x, z)`, `TransferCaptive`, `MarkCaptiveDead`, `MoveCaptive(ref, HoldPoint)`.
  - `JailCaptive(CaptiveRef, governmentSiteId, cellAnchor)`: keeps the row, with `HoldSite.GovernmentSite = 2` (keyed by site StableId or the FNV-1a 64 of the station id, as in §6; the siteId string is stored too, to catch collisions on load) and `HoldPoint` Anchor = the cell anchor index, whose pose comes from Wanted's resolver. It sets `PersonState.Jailed = 8`, Person kind only. It is **not terminal**. The user, verbatim: "perhaps have an acting leader or acting rank so if they do get released they take their rank back". While jailed, acting holders fill the post; on release the person takes their rank back and the acting holders revert (Population).
- **Events:** `CaptiveChanged`.
- **States:** `PersonState.Captive = 7`. A captive keeps their rank, triggers no promotion and is excluded from the outbreak. Jailed promotes no one: the seat gets an acting holder (Population), as decided by the user.
- **Bodies:** Population's one held-body host spawns every held person through Faction Presence's `Role = Captive` factory whenever the tile is ContentReady, and raises `HeldBodySpawned(ref, Unit)` / `HeldBodyDespawned(ref)`. Prison's prisoner AI attaches to the live body on spawn.

### 4.2 Prisoner record: Prison's `PrisonBook`, keyed by `CaptiveRef`. Nothing goes on Population's row.

| Field | Notes |
|---|---|
| `hunger01` | +1/72 per game hour unfed (72 h to starving; P0 tuning). At 1 the prisoner is starving and loses 2% max HP per hour, so an unfed prisoner dies around hour 122 (day 5). |
| `mood01` | Drifts toward a target set by hunger, injury, Q, days held and talks. |
| `resistance` 0–100 | The start value is tier + rank + traits. Talks, low mood and days held lower it; failed escapes and backfired threats raise it. |
| `injuryHp` | Heals 1% per day while fed. |
| `daysHeld`, `lastFedDay`, `escapeCooldownUntilHour`, `labour` (§5.4) | |
| `knownBounty` | A display cache only. Wanted is the source. |

**Starting resistance:**
- **Tier base:** amateur 20, thug 35, raider 50, deserter 30, survivor or civilian 15, Ironhaven guard 45, police officer 55.
- **Rank add:** Lieutenant +25.
- **Traits:** from TraitTable once Mood lands.

### 4.3 Hourly step (pure)
- `PrisonRules.StepHour(ref record, in context)` runs on `GameHoursAdvanced`. On a `ClockJumped`, the hours are stepped in data, and escapes still resolve.
- **Ruthless levers** (Q3): starvation lowers resistance faster, ×1.5 while `hunger01 > 0.7`, but it can kill (`MarkCaptiveDead`).

### 4.4 Save: the Save chat's rules. **AGREED.**
- **Field:** `public PrisonSaveData prison = new();` on `GameSaveData`.
  - JsonUtility keeps the initializer when the key is missing, so old saves load an empty prison. No `CurrentVersion` bump; the prison carries its own `version` int.
  - Enums have explicit values. There are no dictionaries, properties or nullables, and null never means "absent".
- **Provider:** `PrisonSaveProvider`, priority **25**. That is below Population (500) and PlayerStructure (30), which it resolves against.
  - On load it **clears first**, then drops any row whose captive or hold point no longer resolves, with one warning.
  - `knownBounty` is only a cache.
- **SaveManager:** the prison change moves `EnsureDefaultProvidersPresent` into a `SaveManager.Providers.cs` partial, because `SaveManager.cs` is at 484 lines.
- **Tests:** in-memory `GameSaveData`, or the `SaveFolderRig` pattern. Any Unity step hashes the Saves folder before and after.
- **Contents:** the prisoner save holds ids only. Stats follow the unit through `UnitStatsSaveData`.
- **Squad Jobs' roster rule** (**AGREED**):
  - `prisoners[]` holds only Person-kind people the player holds. A squad member is never in it.
  - A captured or sentenced squad member is a roster status (Squad Jobs), with their location in Population's CaptiveBook.
  - For a Government sentence, the prison block keeps a separate list, `sentences[]`: CaptiveRef, releaseAtGameHour, escapeCooldownUntilHour. It holds no prisoner state, so a save can never hold the same person as both prisoner and Active member.

## 5. Recruitment, labour and ranks you can't recruit

### 5.1 The gate
The gate is skills-store's `IsRecruitable(tierId, rank)`: NPC Dialogue calls it `RankTierBands.IsRecruitable` and skill-plan calls it `RankTierRoll.IsRecruitable`, so the landed name wins. `RecruitService.TryRecruit` applies it, and NPC Dialogue owns the refusal. Prison never hand-codes the bands. For reference (§11d/§11e):
- **Recruitable rank and file:** bandit.amateur, bandit.thug, bandit.raider, police.officer, ironhaven, survivor.group and survivor.deserter.
- **Lieutenants:** recruitable only where their band tops out at 50 or below (amateur and thug heads).
- **Never recruitable:** anyone from bandit.warband, government.army or government.specops, and any vice or leader above the cap.

### 5.2 Converting a prisoner
1. `warden.talk` runs NPC Dialogue's `roles:["prisoner"]` option set through `SocialCheckModel`. The options are `Persuade` (Charm), `Break` (Intimidation), `PromiseRelease` and `Threaten`, appended to `SocialOptionId` (**AGREED in principle**). By outcome, resistance changes by −8 to −15 on success, −2 on failure and +5 on a backfire.
2. At **resistance ≤ 5** (P0 tuning; was 15), **mood01 ≥ 0.3** and **hunger01 < 0.7**, the talk offers **Join us**.
3. Conversion:
   - Prison calls `ReleaseCaptive`, then the normal recruit path (`RecruitService.TryRecruit`, through Squad Jobs' roster), with no special convert call (**AGREED**, Population).
   - Order, all in the same frame: remove the `PrisonBook` row, then `ReleaseCaptive`, then `TryRecruit` → `SquadManager.RegisterMember`.
   - The recruit restores like any recruited survivor: body kind, morale, traits and look are saved (Squad Jobs F1).
   - The recruit keeps their **live** UnitStats, including XP progress. Never call `ApplyRankTier` or `ApplyUniformSkillTier`.
   - Report standing `RecruitedFromCaptivity`.
   - A recruited bandit keeps their bounty as their own (user: "They keep it").

### 5.3 Ranks that can't be recruited (Q1)
Recommended: **hold (with labour), ransom, hand in, release or execute; never recruit.**
- **Hold:** the faction's rescue chance and daily standing loss rise (§7). A held site leader is "occupied but absent", and the strongest present member of the next rank down becomes **acting head**: a command role only, with no promotion (Faction Presence, **AGREED**).
- **Ransom (later, not v1):** the talk option and its lines are NPC Dialogue's; the price and the cash are Money Trade's (confirmed by GrandPlan). Report it as standing `ReleasedCaptive`.
- **Hand in:** §6.
- **Release:** `ReleasedCaptive` (+3 × rank).
- **Execute:** the normal death path, `ExecutedCaptive` (−8 × tier × rank), and a witnessed murder if seen.

### 5.4 Forced labour (user: "made to do slave work"; phase P5)
- **Who and what:** a prisoner set to Labour works only whitelisted columns inside the claim, at 0.6× speed, unarmed and shackled. They never join the roster and can never be directly controlled.
  - In v1 the whitelist is `haul` and `farm`, the only low-skill columns that exist. Mine and Woodcut would be new columns appended after `warden` (index 12+), each a separate design item through GrandPlan.
- **Escape while working:** at Q1 whatever piece they came from, with coverage from guard posts near the work area.
- **XP:** they gain skill XP as normal, which is the Kenshi "prisoner trained by labour" effect.
- **Morale:** mood −0.05 per labour day; resistance −1 per labour day when they're fed.
- **Squad Jobs seam** (**AGREED**; Squad Jobs' parts come after its p9 and a booking):
  - **`PrisonerJobWorker : IJobWorker`** (Prison's assembly), one per labouring body. Its fields:
    - `WorkerId`: from a range that can't clash with squad workers, or Squad Jobs' allocator.
    - `SaveKey`: the personId string.
    - `IsPlayerLeader`: false.
    - `EligibleNow`: false while escaping, fighting, being fed or talking.
    - `BodyWorkMultiplier`: 0.6 × the body's multiplier.
    - `CanUseColumn`: true only for whitelisted columns.
  - **Work area:** `PrisonerJobWorker` also implements Squad Jobs' new optional **`IJobWorkArea { bool Contains(JobVec2 p); }`**, the claim area. The board's picker skips any job outside it.
  - **Reaching the board:** the Prison host is an **`IJobWorkerSource { void AppendWorkers(List<IJobWorker> into); }`**, registered with `WorkManager.AddWorkerSource` / `RemoveWorkerSource`.
  - **Profile:** one per prisoner, with every cell outside the whitelist Off. XP follows each type's `HandlerAwardsXp` as usual.
  - **On escape or release:** `board.Release(workerId, InterruptReason.Cancelled)`, then remove the worker from the source.

## 6. Bounty hand-in: Wanted's ledger, Prison's cells. **AGREED** (Wanted `docs/wanted-government-response.md` §4b).

### Wanted's side
- **Ledger:** keyed on PersonId. `bool WantedService.TryGetBounty(PersonId, out long amount)`. No bounty is alive-only. A dead captive pays half and a live one pays full value, in cash. The user, verbatim: "Both, dead = half".
- **Amounts:** site leaders are worth 5× their rank and file.

  | Tier | Rank and file | Site leader |
  |---|---|---|
  | Amateur | 500 | 2,500 |
  | Thug | 1,500 | 7,500 |
  | Raider | 4,000 | 20,000 |
  | Warband | 10,000 | 50,000 |

  - The Warlord is 500,000.
  - Government members carry no bounty. The player's own bounty caps at 1,000,000.
- **Hand-in:** `HandInResult WantedService.TryHandIn(PersonId, bool alive, string siteId)`. The result is one of `Paid`, `NotHandInSite`, `GovernmentHostile`, `NoBounty`, `CellsFull`, `CarrierArrested`.
  - **Valid sites:** a police station whose city presence is not Gone, an Army HQ or base gate, and a checkpoint. Special Ops sites don't take hand-ins.
  - **Wanted also checks:** that Government isn't Hostile or AtWar with the player, and the carrier's own recognition. A carrier with their own bounty can be arrested.

### Prison's side
- **Calls:**
  - `PrisonService.TryAdmit(captiveKey, siteId, releaseAtGameHour | Indefinite, AdmitReason {Sentence, HandIn, Capture})`
  - `PrisonService.Released(captiveKey, ReleaseReason {SentenceServed, BrokeOut, Recruited, Died})`
- **Alive hand-in:** Wanted calls `TryAdmit(captive, siteId, releaseAtGameHour, AdmitReason.HandIn)` first, and pays only if it succeeds.
  - The sentence is bounty / 1,000 game hours, with a 24-hour minimum and no cap: most people serve 24 h, a warband lieutenant 50 h, the Warlord 500 h (about 21 days).
  - Prison drops its player-prison row and calls Population's `JailCaptive(ref, siteId, cellAnchor)`. Population's held-body host spawns the jailed person at their cell while the station tile is ContentReady, so a breakout is possible under §2.3. Government cells (**AGREED**, Wanted):
    - **Pose:** Wanted's `GovernmentCellResolver : IHoldPointResolver` handles `HoldSite.GovernmentSite`, keyed as below, with a key → siteId table.
      - Police stations (`police.<cityOrdinal>.<stationIndex>`) use Wanted's station data.
      - Army and Special Ops sites use Faction Presence's `cell.N` template anchors.
      - It returns false while the site or tile isn't loaded, so the body waits.
      - Not built yet: it lands with Wanted's B2b station ids.
    - **Keys** (Faction Presence 67ed18c61 §7a.3):
      - Army and Special Ops sites use `FactionSiteRecord.StableId` (a ulong) directly, not re-hashed; its string form is the invariant decimal.
      - Police stations use the FNV-1a 64 of `police.<cityOrdinal>.<stationIndex>`.
      - The saved string catches a clash on load.
    - **Cells:** Army HQ 6 (stockade), Army base 4 (holding block), Special Ops 2 (interrogation rooms). Police station counts come from Wanted's station data.
    - **Guards:** station police are the guards (they still hold stations in the breakdown phase). At Army and Special Ops sites, one rotating rank-and-file guard watches every cell within 8 m, or the site's Lieutenant if nobody else is home (Faction Presence §7a.1). For coverage `C`, that guard counts as one guard post.
    - **Collapsed cities:** a station in a city whose police are Gone has coverage 0. Its cells are not emptied by any rule; the prisoners break out under §2.3 within hours. That is the emergent, Kenshi-style result.
  - **Leaving jail:** `ReleaseCaptive(ref, x, z)` covers a served sentence, a breakout or a pardon. At the release hour Prison releases the person at the station door and raises `Released(captive, SentenceServed)`; a breakout raises `Released(captive, BrokeOut)`. That one call does the whole job for a Jailed Person (**AGREED**, Population): it sets the state to Alive, places the person at x/z, removes the row, restores their substantive rank, reverts every acting holder in that chain (with `RankChanged` for each), then raises `CaptiveChanged(..., Released)`. Releasing someone who isn't held returns false, so a retry is safe. For a sentenced SquadMember row, `ReleaseCaptive` only removes the row and raises the event; Squad Jobs spawns the body, restores the member and owns their rank side.
  - **Wanted on release:** after SentenceServed, the NPC's bounty stays at 0 (it was paid once, so the same Warlord can't be farmed). After `BrokeOut`, they get their rank bounty back plus 3,000.
  - `Indefinite` stays for player-run prisons.
- **Dead hand-in:** there is no admit. Wanted pays half, and Prison disposes of the corpse.
- **Government jail for the player's people:** a squad member arrested by Government gets `TryAdmit(..., releaseAtGameHour, Sentence)`. The sentence is bounty / 1,000 hours, capped at 72.
  - The row is a CaptiveBook row with holder `government` at the station's cell anchor.
  - The member is parked and restored through Squad Jobs' park/restore API. Their sentence is a `sentences[]` row, not a prisoner row (§4.4).
  - They can try to break out under the same §2.3 rules (the user's "attempt to break out"). A jailed squad member is still controllable: the player can choose **AttemptBreakout**, which raises Squad Jobs' `BreakoutRequested`.
    - **Routing:** Prison handles `BreakoutRequested` for every holder (§2.3, one escape engine). Base Building re-places every SquadMember row after a load.
    - **On a successful Government breakout:** Prison calls Squad Jobs' `ClearCaptive(unitId, at)` and Population's `ReleaseCaptive`, then raises `Released(..., BrokeOut)`.
    - A player-chosen attempt skips the hourly `p_attempt` roll and goes straight to stage 1 (break the restraint) and stage 2 (get out, with the catch checks). The 24 h cooldown still applies.
    - Wanted only reacts to `Released(BrokeOut | SentenceServed)`.
  - **Government HoldIds:** `anchor:<govSiteId>:cell.<N>`. `govSiteId` is Faction Presence's StableId in decimal for Army and Special Ops sites, and `police.<cityOrdinal>.<stationIndex>` for a station.
  - `SentenceServed` clears the bounty; `BrokeOut` adds 3,000.
  - This needs an appended `HoldSite` kind for a Wanted site id (`HoldSite.GovernmentSite = 2`, **AGREED** with Population). Gear lockers come in P4.
- A prisoner in the player's own prison keeps their bounty and can be handed in later.

## 7. Faction reactions

### Standing
`StandingEventKind` is appended after the current 0–10 (**AGREED**, NPC Dialogue; the weights land in its later standing patch). Multipliers are Wanted's set: rank 1/2/4/8; tier police 1, army 1.5, Special Ops 2. Standing runs from −100 (completely hostile) to +100 (allied).

| Kind | Default weight |
|---|---|
| `Captured` = 11 | −3 × tier × rank, detection-gated |
| `HeldCaptive` = 12 | −1 per game day, capped at −5 per captive |
| `RecruitedFromCaptivity` = 13 | −3 × rank |
| `ReleasedCaptive` = 14 | +3 × rank (ransom reports this) |
| `ExecutedCaptive` = 15 | −8 × tier × rank |
| `HandedIn` = 16 | Its own call, `ReportHandedIn(captiveFactionId, tier, rank)`: −3 × rank with the captive's faction, +3 with Government |

Escapes and deaths in captivity report nothing.

### Rescue raids
`RescueRaidChance(faction, highestRankHeld, daysHeld, distance, escapeeReturned)` is Prison's pure rule, checked once per game day.
- **Chance:** base 0.03, ×3 for a Lieutenant, ×10 for a Leader, ×2 after an escapee gets home. It falls off beyond 2 km.
- **Bandits** (**AGREED**, Faction Presence and Base Building): there is no new spawn call. When the chance fires, Base Building's raid book runs `BeginBanditRaid(siteId, target, count)` with `RaidGoal { Loot, FreeCaptives }`.
  - Faction Presence musters the party from the site's living rank and file at home; the count is clamped.
  - Population spawns the party through `IFactionBodyFactory`.
  - A FreeCaptives party goes for the hold pieces, breaks them, escorts the freed out and goes home.
  - A held member counts toward neither the raid pool nor the roaming pool.
- **Government captives** are freed by Wanted's police and army dispatch, not by a raid.

## 8. Code shape (new, Prison's)

### Pure core
`Zombera.Core`, namespace `Zombera.Prison`, in `Assets/01_Game/00_Framework/Core/Prison/`. C# 9, no UnityEngine.
- `PrisonerRecord`
- `PrisonBook`
- `PrisonRules`: `StepHour`, `EscapeAttemptChance`, `BreakRestraintChance`, `CatchChance`, `CoverageOf`
- `RescueRules`
- `CarryRules`
- `LabourRules`
- `PrisonTuning`

All randomness goes through the shared `IRandomSource`.

### Runtime
`Zombera.Gameplay`.
- `BodyCarry`
- `PrisonHost`: per base; subscribes to `GameHoursAdvanced`, `StructureLifecycle.Changed (Broken)`, `HeldBodySpawned/Despawned`, `UnitTied/UnitFreed`.
- `PrisonerBrain`: the escape behaviour on the live body.
- `WardenFeedHandler`, `WardenTalkHandler`
- `PrisonService`: `TryAdmit`, `Released`.
- `PrisonSaveProvider`
- `PrisonPanel`: HUD, later.

Every file stays under 500 lines and every method under cognitive complexity 15.

## 9. Hooks in shared files (append-only, one row each)

| # | Hook | Owner | Status |
|---|---|---|---|
| H1 | ~~`NonLethalGate`~~ | Melee | DROPPED (user Q4: KO at 0 HP + Subdue) |
| H2 | KO at 0 HP, `UnitVitals`/`HealthState`, `CombatIntent.Subdue`, `KnockoutTargetRules.MayTarget`, `FirstAid.TryTreat`, `KnockoutEnded` wake gate, `UnitKnockedOut` | Health refactor (`local_840b9318`) | AGREED |
| H3 | `WitnessKind.Kidnap = 12` (appended by Prison); `ReportWitnessableAct` 7-argument overload (stealth-p9); `PerceptionService.SetCarrying` | Stealth | AGREED; p9 and SetCarrying not live yet |
| H4 | `CrimeKind.Kidnap` (heat 45) | Wanted | AGREED |
| H5 | `TryGetBounty`, `TryHandIn`, `HandInResult` | Wanted | AGREED |
| H6 | `BuildCategory.Prison = 8`, 3 rows, `StructureLifecycleChange.Broken = 2`, `RaidGoal.FreeCaptives`, stable baseId (B4) | Base Building | AGREED |
| H7 | `StructureHoldPointResolver` implementing Population's `IHoldPointResolver.TryGetPose` for the prison rows | Base Building (B4) | AGREED |
| H8 | `CaptiveRef`, `TryTakePrisoner`, `MoveCaptive`, `JailCaptive`, `PersonState.Jailed = 8`, held-body host events | Population | AGREED |
| H9 | `HoldSite.GovernmentSite = 2` (site StableId, or FNV-1a 64 for stations), `JailCaptive(ref, siteId, cellAnchor)`, acting holders | Population | AGREED |
| H10 | `JobColumns.Warden` (index 11), `OwnerKind.Prisoner = 7`, `warden.feed`, `warden.talk` | Squad Jobs | AGREED |
| H11 | `IJobWorkArea`, `IJobWorkerSource`, `WorkManager.AddWorkerSource`/`RemoveWorkerSource` (Prison supplies `PrisonerJobWorker`) | Squad Jobs | AGREED (P5, after p9) |
| H12 | `StandingEventKind` 11–16, `ReportHandedIn`, `roles:["prisoner"]` options | NPC Dialogue | AGREED |
| H13 | `prison` root field; `SaveManager.Providers.cs` partial | Save chat | AGREED |
| H14 | Talk XP row in plan §10a | skill-plan | owed before P3 |

## 10. Phases

- **P0 — pure rules, offline only.** The §8 core plus NUnit tests in its own lab at `A:\ZomberaTemp\prison-lab` (own git, absolute paths, offline csproj against live DLLs). No Assets writes.
  - Scenarios:
    - escape by Q × coverage: Q3 with a full guard holds a raider for 30 days ≥ 95%, while Q0 loses ≥ 50% in 24 h;
    - catch: a Vigilance 30 guard against a level 80 raider fails most rolls;
    - starvation death around day 5–6 (P0 measured: hour 122);
    - resistance curves: an amateur recruitable in 2–4 days of talks, a raider in 7–12;
    - rescue chance per rank;
    - a `PrisonSaveData` round trip, plus the "load prisoners, then an empty payload, expect 0" test.
- **P1 — carry and imprison.** After Melee's p7 tie lands and Health's KO design is known: `BodyCarry`, Imprison, H7, H8.
  - Slot: KO, tie, carry 30 m, imprison, then a save and load in memory with the prisoner still held.
- **P2 — prison host and save.** H6, H13, the hourly step, offscreen stepping, Broken → move or escape.
  - Slot: skip a day and hunger rises; break a cage and `MoveCaptive` runs.
- **P3 — warden.** H10, H14, feed and talk handlers, guard coverage, the catch-and-chase flow.
- **P4 — recruitment, hand-in, Government jail, standing.** H5, H9, H12, `PrisonService`, sentences, gear lockers, ransom.
- **P5 — extras.** Forced labour (H11), rescue raids, vehicles, treatment, HUD.

Each phase is proven offline first, then gets one booked Unity slot under the Queue's rules.

## 10a. P0 result (offline, 2026-11-03)

Lab `A:\ZomberaTemp\prison-lab` (tag `p0-metas`). Bridge runs `20261103-133759-45364` (code) and `20261103-134828-13744` (metas). NUnit 74/74 passed, and the netstandard2.1 / C# 9 build had 0 errors and 0 warnings. Measured:
- Q3 cell with a guard holds a raider for 30 days: 97.4%.
- Q0 with no guard loses the prisoner within 24 h: 54%.
- Median days to Join with a skill-25 warden: amateur 4, raider 11.
- A held Leader draws a rescue within 7 days: 100%.

## 11. User decisions (via GrandPlan, 2026-11-03, verbatim)

1. **Unrecruitable ranks:** "Many options (Recommended)". They can be held (with labour), ransomed, handed in, released or executed, and never recruited (§5.3).
2. **Warden skill:** "Reuse skills (Recommended)". Charm, Intimidation and Vigilance; no new id (§3).
3. **Prisoner neglect:** "Ruthless (Recommended)". Hunger breaks resistance faster but can kill (§4.3).
4. **Subdue:** "KO at 0 HP + Subdue (Recommended)". A human at 0 HP goes KO (Health refactor, `local_840b9318`), and the Subdue order stops finishing blows. Melee's `NonLethalGate` (H1) is **dropped**; the seam with the Health refactor is in §1.1.
