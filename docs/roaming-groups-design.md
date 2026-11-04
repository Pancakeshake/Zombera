# Roaming groups design: patrols, caravans and ranging parties

Status: phase 1 design, 2026-11-03. Proposals only; no code or assets yet. The user questions in §8 go through GrandPlan.
Sibling of `docs/faction-presence-design.md` (sites, rosters, tiers), which this doc builds on.
The user, verbatim via GrandPlan: "id also like roaming groups of bandits and zombies, police etc like kenshi that patrol areas and zombies should be like hordes in areas".

## 1. Summary

- **Groups leave their sites and move through the world**, Kenshi-style:
  - far from the player they move **as data**;
  - near the player they become **bodies**.
- **Ownership:**
  - Faction Presence leads the human side and authors bandit, Ironhaven and Army routes.
  - Wanted Police authors police routes and owns police behaviour.
  - UMA Zombies leads zombie hordes.
  - Population Sim owns the group records, the data movement and the spawn host.
- **One shared group and route shape** for every roaming kind, zombies included (§2). Every author writes the same `RoamingRoute`.
- **Large map, at once:**
  - Faction groups (§3): 9 bandit groups, 2 caravans, 3 Army patrols, so about 14 groups and about 57 people.
  - Police patrols: per city (§3d).
  - Zombie hordes: per UMA Zombies.
- **Encounters far from the player are resolved in data** by one shared pure rules class (§5). Near the player they are fought live.

## 2. The shared shape (agreed by owners in §7)

All three types live in Core, so every assembly can read them. Population owns the records, and route authors fill `RoamingRoute`.

```text
RoamingGroupRecord                  // Population's store; saved in populationState
  int        GroupId                // stable, Population-assigned
  RoamingGroupKind Kind             // BanditRoamers, WarbandRanging, Caravan, ArmyPatrol, PoliceFoot, PoliceCar
  string     FactionId              // bandit.raiders, settlement.ironhaven, government (Army and police are both Government sub-groups)
  ulong      HomeSiteId             // FactionSiteRecord.StableId (police use their station id)
  int[]      MemberPersonIds        // population person ids; always set (human groups only)
  RoamingRoute Route
  float      RouteProgress          // metres along the route, or wander phase
  Vector2    PositionXZ             // where the group is in data
  RoamingGroupState State           // AtHome, OutOnRoute, Returning, Fleeing, Engaged, Destroyed
  float      Strength               // cached, see §5; recomputed when a member dies or joins
```

```text
RoamingRoute
  RoamingRouteShape Shape           // Loop, Shuttle (A -> B -> A), Wander (radius around a centre)
  Vector2[]  Waypoints              // Loop / Shuttle; road-snapped where the author wants roads
  Vector2    WanderCentre; float WanderRadius
  float      SpeedMetresPerSecond   // walking 1.4, vehicle 8 on roads (data speed)
  float      DwellSeconds           // pause at each waypoint
  float      DutyOnHours, DutyOffHours // out for N game hours, home for M
```

- **Saved** as a new root field `roaming` in the population save. Records cover **human groups only**. Zombie hordes are individual zombie records in UMA Zombies' horde layer (claimed by id, flagged HordeMember, moved through `MovePerson`); if a horde needs a route, it reuses the Core `RoamingRoute` type, not this record (Population, change A).
- **Movement in data:** Population advances `RouteProgress` and the group's `PositionXZ` on its existing tick. It needs no NavMesh: positions interpolate between waypoints, and wander picks a seeded next point within the radius. Member records move through `MovePerson` only when the group crosses a cell, and at the hand-off, so the cell index and spawn positions stay right without a write per member per tick (change B).
- **Hand-off to bodies:** when a group's `PositionXZ` comes within **150 m** of the player and its tile is ContentReady, Population spawns its members through the right host:
  - Faction Presence's `IFactionBodyFactory` for bandits, Ironhaven and Army;
  - Population's police host for police;
  - the zombie spawner for hordes.
  - The live group then follows the same route with NavMesh agents. When every member is beyond 200 m (hysteresis), the bodies despawn and the record resumes from the leader's position.
- **One group, one record:** a member on a roaming group is not at its site. A member reserved for a bandit raid (Base Building's book) cannot also roam. Raid reservation wins: a roaming group gives up its members to a raid only once it is back home.

## 3. Groups per faction (Large map; Medium ×0.6 and Small ×0.3, rounded, at least one of each that has a site)

### 3a. Bandits

| Group | Comes from | Size and tier mix | Route | At once (Large) |
|---|---|---|---|---|
| Amateur roamers | each amateur gang | 2-3 `bandit.amateur` members, no head | Wander, radius 600 m around the camp, prefer roads | 3 (one per gang) |
| Thug roamers | each thug gang | 3-4 `bandit.thug` members, no boss | Wander, radius 900 m, biased toward the nearest city's outskirts | 3 |
| Raider crew run | each raider crew | 4-5 `bandit.raider` members; the captain stays | Loop of 3-4 road waypoints within 1.5 km of the camp | 2 |
| Warband ranging party | the stronghold | 1 warband lieutenant + 5 warband members | Loop of 4 highway waypoints within 4 km of the stronghold | 1 |

- Duty cycle: out 2 game hours, home 4 (the warband: out 4, home 8).
- A camp always keeps at least 2 rank and file home, and the stronghold keeps at least 8, so roaming and raids draw on the same pool. Site leaders never roam; the Warlord never leaves.

### 3b. Ironhaven caravans

| Group | Size and tier mix | Route | At once |
|---|---|---|---|
| Trade caravan | the caravan guard captain, 3 `ironhaven.guard`, 2 `ironhaven.resident` traders (`Trader` background) | Shuttle: town → one trading post → town, by road; next run to the next post | Large 2, Medium 1, Small 0 (no posts) |

- Speed is walking (1.4 m/s), with a dwell of 1 game hour at the post.
- A caravan is a moving shop: the traders trade with the player through Money Trade, the same as at a stall.
- If the caravan captain dies, the strongest guard leads the way home, and that caravan route is suspended for 2 game days.

### 3c. Government (Army); agreed with Wanted Police's §5a

| Group | Size and tier mix | Route | At once |
|---|---|---|---|
| Army truck patrol | 1 `government.army` lieutenant + 3 soldiers | Loop on highways within 3 km of its Army site, passing the nearest checkpoint road | one per Army site: Large 3, Medium 2, Small 1 |
| Special Ops | – | none: they keep to their site. Any hunter teams belong to Wanted's escalation | 0 |

- Data speed is 8 m/s on roads (truck); on foot near the player.
- Vehicles are a phase-3 concern. Until then the patrol is a foot patrol at 1.4 m/s.

### 3d. City Police (owned by Wanted Police, from its §5a; recorded here so all roaming groups are in one place)

| Group | Size | Route | At once |
|---|---|---|---|
| Foot patrol | 2 officers | Loop within 400 m of the station | `max(1, officers / 10)` pairs per city |
| Car patrol | 2 officers | Loop of 1-2 km along road samples flagged `patrolRoute` | one per station |

- Patrol density (Wanted confirmed): Normal is full; Strained halves foot patrols; Collapsing and Gone have no patrols. In Wanted's breakdown phase, every city has no patrols.
- **Lawless** = presence Gone, or the breakdown phase. Collapsing is not lawless: it still has police response, capped at the 2-star package with no armed response (wanted PLAN §3.3).
- **The read** (Wanted's, proposed and landing with bounty work B2): `bool WantedService.TryGetCityLaw(int cityOrdinal, out CityLawView view)` with `CityLawView { PolicePresence Presence; bool Lawless; bool Breakdown; int PolicePatrolBudgetFoot; int PolicePatrolBudgetCar; }`. The budgets carry Wanted's §5a counts, so Population doesn't recompute them. It returns false before the world has cities. Until it lands, read nothing and assume Normal.
- Army trucks may pass through lawless cities. They don't police them, but they still act on bounty recognition and Government relations wherever they are. There is no army takeover (user Q2).
- Police patrols use Population's city budget, not the faction cap of 48 (§6).

### 3e. Zombie hordes

These are owned and sized by UMA Zombies. They are individual zombie records in its horde layer, not `RoamingGroupRecord`s. They may reuse the Core `RoamingRoute` type for wandering, and they are drawn by noise (§5).

## 4. Who meets whom

| | Bandits | Ironhaven | Army | Police | Hordes | Player |
|---|---|---|---|---|---|---|
| **Bandits** | ignore (one faction) | attack a caravan if stronger ×1.2, else shadow it | flee if weaker, else ambush (rare) | flee if weaker, else fight | fight if cornered, else avoid | §4a |
| **Ironhaven** | defend; flee to home or the nearest post if weaker ×0.5 | ignore | ignore (Neutral) | ignore | flee / defend | trade (§4a) |
| **Army** | attack | ignore | ignore | same faction (police are `police.officer` under `government`): join a police fight | attack | Wanted's §5 table: a clean player is ignored; a patrol stops only on a detain-or-worse row |
| **Police** | attack; the Army joins if in range (allied) | ignore | allied | – | defend, retreat | Wanted's rules |
| **Hordes** | attack | attack | attack | attack | merge (UMA Zombies) | attack |

- **Detection:** a group sees another at **120 m** in data (foot) or **250 m** (vehicle). The lead's Vigilance adds 1 m per level.
- **Avoidance:** a group whose strength is under **0.5×** the other's, and that detects first, re-routes away by 300 m and does not engage. Routes add cost near known horde zones (UMA Zombies publishes the zones).

### 4a. Meeting the player (near, live)

- **Bandit roamers:**
  - If their strength is at least 1.5× the player's party, they **demand a toll**: hand over a share of money and goods, or fight (§8 Q2). The dialogue goes through NPC Dialogue.
  - Between 0.75× and 1.5×, they posture and attack only if the player comes within 20 m.
  - Under 0.75×, they flee to their camp.
- **The warband ranging party** always attacks a weaker party, and posts a toll demand only to a stronger one.
- **Ironhaven caravans** are Friendly. They stop to trade if the player is not hostile, and defend if attacked. Attacking one is a crime against Ironhaven (standing).
- **Army and police** use Wanted Police's rules. Heat exists only for the player and squad. A roaming Army patrol ignores a clean player (0 stars, file under 25, Government not Hostile) and stops one only on a detain-or-worse row. Attacking an Ironhaven caravan in the countryside still raises heat if a human witness reports it, and checkpoints and Army patrols read those stars.
- **Hordes** use UMA Zombies' rules.

## 5. Far resolution (data, away from the player)

- **Strength** of a human group = the sum over living members of skills-store's `RankTierRoll.Strength` (in-band stat sum) ÷ 100. So a level-1 member is about 0.09, a 50-60 soldier about 5, and a Warlord about 9.5. Members on a §9 roll use the same sum.
- **Horde strength** = `members × zombieWeight × aggression`, from UMA Zombies:
  - `zombieWeight` = **0.05**, provisional until it is calibrated against squad-melee's D17 rows;
  - `aggression` = 0.8-1.2 per horde.
  - Sanity checks: 100 zombies (5.0) against one 50-60 soldier (5) is a coin flip. 120 zombies (6.0) against five level-30s (about 12.5) is a squad win about 81% of the time, and 200 zombies (10) about 61%. That fits the locked "team shines against 200+" target.
- **Raids use the same scale (Base Building, agreed):** party threat = Σ `RankTierRoll.Strength` ÷ 100. Mid-band values are about 0.6 for an AmateurGang, 2.5 ThugGang, 5.5 RaiderCrew and 14 Stronghold. Before the party exists, the planner estimates size × 0.09 × mean level, then switches to the real members after `BeginBanditRaid`. Claim value changes party size, never per-member threat.
- **Casualties are counts, applied to specific ids by the caller.** `RoamingEncounterRules` returns how many each side loses. Population (human groups) and the horde layer (claimed zombie ids) pick which ids die, seeded.
- **The fight:** a seeded draw. Side A wins with probability `A² / (A² + B²)` (square law, so numbers matter).
  - The loser loses 60-100% of its members (seeded).
  - The winner loses `30% × (B / A)` of its members, at least 0.
  - Deaths go through Population's death path, so succession fires (doc §5). A member killed and turned becomes a Turned record at its position, and the horde layer may then claim it with `TryClaimZombies`. Nothing joins a horde directly from these rules (Population, change C).
- **Noise:** a far fight with firearms emits a data noise event at the fight position, with an 800 m event radius. Hordes respond only within 250 m (UMA Zombies' rule), so one fight can't pull a whole city.
- **Who runs it:** a pure static class `RoamingEncounterRules` in Core. It has no Unity objects, takes two strength numbers and a seed, and returns the outcome. Faction Presence writes it and its tests. Population calls it from its data tick when two hostile groups are within detection range. UMA Zombies supplies `zombieWeight`.
- **Near the player** nothing is resolved in data: both sides materialise and fight live, under the existing fight budgets (UMA Zombies' Z200 ring for hordes, the faction cap of 48 for faction bodies).

## 6. Caps and budgets

| Who | Cap | Owner |
|---|---|---|
| Faction bodies (site + roaming bandits, Ironhaven, Army) | the faction T2 cap of 48. Ranked first, then the nearest; never evict in combat or within 25 m | Population |
| Police bodies | Population's city budget, not 48 | Population, Wanted |
| Zombie bodies | the zombie cap and Z200 ring | Population, UMA Zombies |

On Large, the 9 bandit groups, 2 caravans and 3 Army patrols hold about **57 people in data** (bandits about 33, caravans 12, Army 12). Only the groups within 150 m become bodies, typically 1-2 groups (4-12 bodies) at a time.

## 7. Seams

| Chat | What | Status |
|---|---|---|
| Population Sim | `RoamingGroupRecord` and `RoamingRoute` in Core, data movement on its tick, hand-off at 150 m / 200 m, the save (root field `roaming`), calling `RoamingEncounterRules` | **Agreed**, with changes A-D (§9) |
| Wanted Police | Police routes and behaviour; its §5a numbers are adopted in §3c-§3d; authors routes into `RoamingRoute` | Its questions are answered (§9) |
| UMA Zombies | Hordes use the same record. `zombieWeight` and horde zones come from UMA Zombies. Turned members join the horde. Noise pulls hordes | Its questions are answered (§9) |
| Base Building | Raid parties and roaming draw on one pool; raid reservation wins | Told |
| Money Trade | Caravans are moving shops | Named |
| NPC Dialogue | The bandit toll demand line (§4a) | Named; depends on §8 Q2 |

## 8. Questions for the user (via GrandPlan)

1. **How busy should the roads be?**
   - Recommended, Large map: about 14 faction groups out at once (9 bandit, 2 caravans, 3 Army), plus police patrols in each city and UMA Zombies' hordes.
   - Alternatives: quieter (about half), or busier (about double, which needs a bigger body cap).
2. **What do bandits do when they meet a weaker player?**
   - Recommended, Kenshi-style: stronger bandits demand a toll (hand over money and goods, or fight). Evenly matched ones posture, and weaker ones flee.
   - Alternative: bandits always attack on sight.
3. **Do groups fight each other when the player isn't there?**
   - Recommended: yes. Far fights are resolved in data, so factions lose people off-screen, camps can be weakened by the Army, and caravans can be lost.
   - Alternative: only fights the player can see happen; far groups pass through each other.

**User answers (2026-11-03, via GrandPlan, verbatim):** Q1 "~14 groups (Recommended)"; Q2 "Toll, posture, flee (Recommended)"; Q3 "Yes, in data (Recommended)". The design stands as drafted. Amateur gangs also raid the player's base (faction-presence doc §7a).

## 9. Answers sent (2026-11-03)

- **Wanted Police:**
  - Q1: Population owns the group records. Wanted authors police routes as `RoamingRoute` and reads position, members and kind from Population.
  - Q2: Police patrols use Population's city budget, not the faction cap of 48.
  - Q3: Yes, one shared shape: `RoamingGroupRecord` + `RoamingRoute` (§2).
- **UMA Zombies:**
  - Q1: Yes, every group has a cached `Strength` and a `RoamingRoute` you can read.
  - Q2: Turned patrol members join the horde.
  - Q3: The far resolution goes in one shared pure Core class, `RoamingEncounterRules`. Faction Presence writes it, Population calls it, and UMA Zombies supplies `zombieWeight` and the horde zones.
- **Population Sim** agreed the shape, with four changes:
  - A: no `HordeCount`. Records cover human groups only, saved as root field `roaming`; hordes stay in UMA Zombies' horde layer.
  - B: the group carries `PositionXZ`, and members move through `MovePerson` only on a cell change and at hand-off.
  - C: a killed and turned member becomes a Turned record that the horde layer may claim; nothing joins a horde directly.
  - D: one site id, `FactionSiteRecord.StableId`, everywhere (CountRaidable, BeginBanditRaid, HomeSiteId, Base Building's read). Population maps it to its store ordinal internally and never exposes the ordinal, so save keys use StableId.
  - Also agreed: one place at a time, the cap of 48 for faction roamers, and police on the city budget.
- **UMA Zombies** agreed (1)-(3):
  - `RoamingEncounterRules` is the shared resolver.
  - Hordes keep their own records and claimed ids, not a `RoamingGroupRecord`, so casualties kill specific ids.
  - `zombieWeight` 0.05 (provisional) × aggression 0.8-1.2.
  - Hordes respond to noise within 250 m.
  - It will publish a horde-zone read API for route avoidance. Its side is `docs/zombie-hordes-design.md` §7.
- **Wanted Police** adopted §2 and §3c-§3d in its §5a, and §4 doesn't cross its escalation. Two wording fixes are applied in §4 and §4a:
  - Police-vs-bandit fights never call the Army through heat; the Army joins only when it's in range.
  - Army patrols ignore a clean player.
