# Government response to wanted players (design, redraft 3)

Status: design only, no code. Owner: Wanted Police. Redraft 3, 2026-11-03, after the user's second round of
answers (§0). First draft: 764ea0e30.
Inputs:
- skill-plan `PLAN.md` §11d (tier table);
- `docs/faction-presence-design.md` and `docs/roaming-groups-design.md` at c058ea463 (branch
  `claude/faction-presence-design`);
- the wanted plan (`artifacts/wanted/PLAN.md`) and the landed wanted core.

## 0. What the user decided (verbatim, via GrandPlan)

- **Q1** "Capture, kill if resisting (Recommended)".
- **Q2** "Lawless city, but I think we should use a bounty system similar to kenshi how escaping star rating or
  killing civilians with witness and police present increase bounty. so if you have a bounty and are detected
  when stealthing or disguising government will attack etc. I think star rating causing police to spawn should
  be disabled later though as society breaks down and replaced with a bounty for each squad member then
  factions becoming evil or friendly will be decided by faction relations which can be improved by doing quest ,
  clearing zombies healing faction members and decreased by attacking, failing assassinations etc"
- **Q3** "Police should be a subset of government but killing police or lower ranks should be worth less
  negetive relations"

Second round:
- **Q1** "Pay or serve (Recommended)".
- **Q2** "Day 8 or police <25% (Recommended)".
- **Q3** "Tiered by bounty but scale by bounty amount Im thinking 1 million should be top bounty area and id like
  bandits and stuff to have bounties so they can be handed into the police"

Third round:
- **Q1** "Both, dead = half (Recommended)".
- **Q2** "They keep it (Recommended)".
- **Q3** "Full value in cash (Recommended)".
- From Population, on jailed NPCs: "perhaps have an acting leader or acting rank so if they do get released they
  take their rank back". So Government cells release people too (§4b).

What changed in redraft 3:
- **Bounty amounts are rescaled to a cap of 1,000,000** per member, and so are the response tiers (§4).
- **Bandits carry bounties too.** The player can hand them in, alive or dead, for the reward (§4b).
- **Prisons hold all captives,** including handed-in NPCs (Prisoners and wardening, §4b).

What changed from the first draft:
- **No army takeover in a fallen city:** it is simply lawless.
- **A per-member bounty** replaces the Government file.
- **A breakdown phase** switches stars off for good.
- **Hostility comes from faction relations,** scaled by the victim's rank.
- **Police are a sub-group of Government,** not an allied faction, so there is no spillover any more.

## 1. Summary

- **Two phases.**
  - In the **law phase**, stars and police work as today, and each squad member also carries a bounty.
  - In the **breakdown phase**, stars and police spawns are off everywhere. Only bounties and faction relations
    remain.
- **Bounty:** cash on one squad member's head.
  - It rises when that member escapes an active star rating, kills a witnessed civilian, or harms Government
    people.
  - Government people who **recognise** a bounty holder act on it. Sneaking or (later) disguise stops the
    recognition until the member is **detected**.
  - Bounties run from 1 to a cap of 1,000,000. Reaching the cap takes a long, deliberate criminal career.
  - **Bandits carry bounties too,** set by tier and rank, with the Warlord at the top. Handing one in to
    Government pays the bounty.
- **Relations:** one standing per faction, for the player's faction. It rises with quests, clearing zombies and
  healing that faction's members, and falls with attacks, kills and failed assassinations. Losses scale with the
  victim's rank. Relations alone decide whether a faction is friendly or hostile.
- **Government** is one faction with three sub-groups: Police, Army and Special Ops. Killing a police officer
  costs the least and killing the General costs the most.
- **Kept and re-based:**
  - the Army quick reaction force (QRF);
  - the Special Ops manhunt, now triggered by bounty;
  - checkpoints, now reading bounty and relations;
  - police and Army patrols.

## 2. What exists today

| Fact | Where |
|---|---|
| Stars 0-5 from heat 10/30/60/100/160, cap 200; police shoot on sight at 4 | `WantedTuning`, `PoliceHostilityRule` |
| Police presence Normal / Strained / Collapsing / Gone per city; Gone shows "No law" and dispatches nothing | `PolicePresenceModel`, wanted PLAN §3.3, §3.6 |
| A case ends in Cooldown when the stars run out unseen; that is the "escape" moment | `WantedPhase`, `CooldownSecondsByStar` |
| Standing -100..100 per faction; Hostile -11 to -60 and AtWar -61 and below are both hostile in combat | `FactionManager` (8ac8adbf2) |
| `law.police` is its own faction today (Neutral 0); `WantedLaw` writes its standing | `FactionIds.cs:10`, `WantedLaw.cs` |
| Cash exists as the item `currency_cash`; `EconomyService` is Money Trade's | `EconomyIds.CurrencyCash`, `EconomyService` |
| Perception keeps awareness per target (`MaxAwarenessOf`, `WorstStateFor`); there is no disguise system | `PerceptionService.cs:280`, Stealth |
| Full outbreak measured at about day 6.14 | wanted PLAN §3.3 |

## 3. The two phases

| | Law phase | Breakdown phase |
|---|---|---|
| Stars and police dispatch | As today, per city by presence | **Off everywhere.** No stars on the HUD, no police spawns |
| A city whose police are Gone | Lawless: no response, and civilian reports go nowhere | All cities are lawless |
| Bounty | Rises from escapes, witnessed killings and harm to Government (§4) | Rises only from crimes a **Government member** sees (§4) |
| Hostility | Relations, plus stars and bounty | Relations, plus bounty |
| Police | Patrol, respond, run stops | **Hold their stations** as Government holdouts. No patrols and no dispatch |
| Army, Special Ops, checkpoints | Active | Active: they become the only law |

**Trigger (§0, Q2, decided):** the breakdown phase starts worldwide at the first of these:
- in-game day 8, about two days after the measured full outbreak;
- police alive world-wide below 25% of the starting staffing.

The switch is one-way and saved.

## 4. Bounty

**What it is:** a cash amount (`currency_cash`) on one squad member. It is keyed by the same save-stable
perpetrator key as the stars. It never moves to another member and it does not decay (§0, Q1).

**Scale:** 1 to a cap of **1,000,000** per member (§0, Q3). Every amount below is 10 times redraft 2's, except
that harm to Government now uses the tier factor as well as the rank factor, as relations do.

**How it rises:**

| Event | Phase | Bounty |
|---|---|---|
| **Escaping a star rating:** a case ends in Cooldown without arrest, fine or bribe | Law | by the case's peak stars: 1★ 500, 2★ 1,500, 3★ 4,000, 4★ 8,000, 5★ 15,000 |
| **Killing a civilian** with a witness who reports it | Law, not in a lawless city | 5,000 each |
| Killing a civilian while a Government member sees it | Both | 10,000 each |
| Assaulting a Government member | Both | 1,500 × tier factor × rank factor (§5) |
| Killing a Government member | Both | 6,000 × tier factor × rank factor |
| Any other crime a Government member sees | Breakdown only | 100 × the crime's base heat (for example, theft 1,000, knockout 3,000) |
| Escaping capture: breaking out of a cell or running from a stop | Both | 3,000 |
| Running a checkpoint barrier (`CheckpointRun`, §9) | Both | 3,000 |

Kill bounties by victim: police officer 6,000; sergeant 12,000; chief 48,000; soldier 9,000; Army lieutenant
18,000; colonel 36,000; the General 72,000; operator 12,000; team leader 24,000; Special Ops commander 48,000.

**How long a career takes** (arithmetic from the table, not measured in play):

| To reach | Five-star escapes alone | Government-witnessed civilian kills alone | Police officer kills alone |
|---|---|---|---|
| 10,000 (attack on sight) | 1 | 1 | 2 |
| 50,000 (QRF) | 4 | 5 | 9 |
| 200,000 (Special Ops) | 14 | 20 | 34 |
| 1,000,000 (the cap) | 67 | 100 | 167 |

- Each five-star escape means holding 5 stars and then shaking them off, so 67 of them is a whole campaign.
- The world has one General and one Special Ops commander, so no single shortcut reaches the cap.

**Recognition** is the question "does this Government member know that this unit carries a bounty?"

| The bounty holder is... | Recognised when... |
|---|---|
| In plain view, walking or running | a Government observer's awareness of them reaches Alerted. Human sight is 18 m, shortened by weather |
| Sneaking | the same: awareness reaches Alerted (detected). Crouching, speed, light and the Stealth skill slow it down |
| Disguised in a Government outfit | recognised only within 18 m × (1 - 0.8 × Disguise/100) of the Alerted observer. A disguise will also feed Stealth's exposure when it exists |
| Stopped at a checkpoint or by a police stop | always, unless disguised: then the chance is clamp(0.9 - (Disguise - observer Vigilance)/100, 0.1, 0.95), rolled once per stop |

- **The Stealth hook** (agreed 2026-11-03): `PerceptionService.Instance.StateChanged(observerId, targetId,
  newState)` filtered to Alerted, debounced per pair, keyed by `ObserverIdOf`. Per-observer reads go through
  `StateOf(observer, target)`. A witnessed crime that forces Alerted also counts.
  - Observers: officers, soldiers and operators are `UnitRole.Survivor`, so they are human observers.
  - Targets: a human observer only tracks units hostile to it, plus the player and the controlled unit. In
    phase 1, recognition therefore covers the player and the controlled unit. For every squad member, Stealth
    will add bountied squad members as candidates for Government observers, filtered by a pure
    `BountyLedger.HasBounty(unitKey)`. That gets booked when bounty B2 lands.
- **The Disguise skill** has a planned id (55 / 49 in skill-plan). It trains for each in-game minute spent
  unrecognised within 18 m of a Government member while carrying a bounty and disguised, with a larger award
  for passing a checkpoint stop unrecognised. There's no XP without a bounty. The rates are 1 XP per in-game minute and 30 per checkpoint passed. On the shared
  curve (scale **129**), level 100 takes about 400 active hours at 1x speed (1,200 real s per game day). This rule was proposed to
  skill-plan, and GrandPlan confirms the id.

**What Government does once it recognises a bounty holder (§0, Q3: tiered, scaled to the 1,000,000 cap):**

| Bounty | Response |
|---|---|
| 1-9,999 | **Arrest:** pay the bounty on the spot or be captured. Resisting means a fight (capture, kill if resisting) |
| 10,000-49,999 | **Attack on sight** to capture; kill if the target resists |
| 50,000-199,999 | Attack on sight, and a **QRF** if an Army site is within 4,000 m (§7) |
| 200,000-999,999 | All of the above, and a **Special Ops manhunt** (§8) |
| 1,000,000 (the cap): **Most Wanted** | All of the above. The Special Ops commander leads the hunt from the start, intel pings come every 5 in-game minutes instead of 10, and a QRF is sent wherever an Army site is within 8,000 m |

The tiers sit roughly a factor of 4-5 apart, so each step up needs about four times the crime of the step
before.

- **Squadmates:** they are not targets for someone else's bounty. If they fight back, their own assaults earn
  their own bounty.

**How it is cleared (§0, Q1: pay or serve):**
- **Pay it in full** at a police station front desk while police exist, at an Army HQ or base gate, or at a
  checkpoint. Paying gives +5 Government relation.
  - Payment goes through Money Trade's `EconomyService.TryCollectFine(payer, amount, payeeKey)`. The cash is
    destroyed (a money sink), not held in a till.
  - **Price scale (decided):** Money Trade found today's prices 20 to 100 times too low for these bounties
    (median item 9, trading income 18 to 30 a day). The user chose to raise all item prices and cash amounts ×20. At 400 to 600 a day, a 1-star escape (500) is about a day's trading, and the top of the
    pay-or-arrest tier about 20. Above that tier, players serve their sentence or earn the money by hunting
    bounties (§4b). Bounty amounts don't change.
  - Stop fines and bribes rise ×10 in Money Trade's price slot, with my OK: `FinePerStar` 50 → 500 and
    `BribePerStar` 100 → 1,000. A fine then never costs more than the bounty for escaping the same stars
    (1★ 500, 2★ 1,500).
- **Be captured** and serve the sentence: in-game hours = bounty / 1,000, capped at 72. This is redraft 2's
  bounty / 100 rescaled, so the cap is still reached in the Special Ops tier.
  - Prisons hold the member (§4b seam). Police captures in the law phase go to the station cells (wanted PLAN
    §6.2); other captures go to the nearest Army site's cells, or to the Special Ops site if Special Ops made the
    capture.
  - Gear is confiscated to that site's locker.
  - The bounty is cleared when the sentence ends. A break-out adds 3,000 instead.
- **No decay.** Kenshi's bounties don't fade, and the user asked for Kenshi.

## 4b. NPC bounties and hand-in

**Who carries one:** Bandit Raiders, by tier and rank, set at world start from the site roster
(`docs/faction-presence-design.md` §4).
- A promoted NPC takes the bounty of their new rank.
- Ironhaven, neutral survivors, Government and zombies carry none.
- An NPC who kills a Government member in front of other Government members gains that kill's bounty from §4,
  the same rule as for the player.

| Tier | Rank and file | Site leader (Lieutenant rank) | Leader |
|---|---|---|---|
| Amateur gang (`bandit.amateur`, members 1-20) | 500 | gang head 2,500 | – |
| Thug gang (`bandit.thug`, 15-35) | 1,500 | boss 7,500 | – |
| Raider crew (`bandit.raider`, 30-50) | 4,000 | captain 20,000 | – |
| Warband (`bandit.warband`, 45-65) | 10,000 | lieutenant (60-75) 50,000 | **Warlord (90-100) 500,000** |

- A whole amateur gang is worth 5,000, a thug gang 18,000 and a raider crew 56,000.
- The stronghold is worth 850,000, of which the Warlord alone is 500,000. That puts the Warlord in the top area
  the user named, with only a capped player above.
- Roaming bandit groups (`docs/roaming-groups-design.md`) are the same people, so they carry the same bounties.

**Handing in:**
- **Where:** a police station front desk while police exist, an Army HQ or base gate, or a checkpoint. The same
  places that take payment (§4). A Special Ops site does not take hand-ins.
- **Alive:** a knocked-out or tied captive carried there pays **the full bounty** in `currency_cash` (§0, round 3
  Q3). Government holds them in its cells (Prisons).
- **Payment:** Money Trade's `EconomyService.PayBounty(receiver, amount, "gov:<siteKey>")` creates new cash
  from Government's treasury. It isn't a trader's till, so the till cap of 2,000 doesn't apply.
  - A cash stack holds 1,000,000, so even the 850,000 stronghold fits one stack.
  - After a city collapses, Government still pays the nominal amount, but the cash is worth less there.
  - Agreed with Money Trade: PayBounty refuses only for an invalid receiver or an amount of 0 or less. Cash
    that doesn't fit is dropped at the receiver's feet as `currency_cash`, and the result reports paid and
    dropped amounts separately. A payment can never fail after the captive is in a cell.
- **Dead:** a carried corpse pays **half** (§0, round 3 Q1).
- **Jail time for a handed-in NPC:** the same rule as a squad member's sentence, bounty / 1,000 in-game hours,
  but **with a 24-hour minimum and no 72-hour cap**, so a leader's absence is felt. Amateur, thug and raider
  people, gang heads, bosses and raider captains all serve 24 hours; warband members also serve 24; a warband
  lieutenant serves 50; and the Warlord serves 500 (about 21 in-game days).
  - While they're jailed, Population puts an **acting** holder in their rank. On release the person takes their
    rank back (Population's rule).
  - **On release, their bounty restarts at 0.** It was paid out once, so a released Warlord cannot be handed
    in again for the same 500,000. It grows again only from new crimes (§4b, "who carries one").
  - **A break-out** gives them back their full rank bounty, plus 3,000. Freeing a Government prisoner is the
    player's crime, under Prisons' rules.
- **Relations:** +1 Government relation per 10,000 of bounty handed in, capped at +5 per hand-in. Wanted reports
  it through NPC Dialogue's `FactionStandingEvents.ReportBountyHandedIn(factionId, bounty)` (kind 17). Tuning:
  `BountyHandedInPerPoint` 10,000 and `BountyHandedInCap` 5. It lands in NPC Dialogue's later patch, not
  72f1498d. The
  capture or kill was already reported against the bandits by NPC Dialogue's combat reporter when it happened, so
  the hand-in costs the bandits nothing more.
- **Refused:** if Government is Hostile or AtWar with the player; if the target has no bounty; or if the
  cells are full (alive only). A refused captive stays with the player.
- **Carrying your own bounty:** a member who walks up to a desk with a bounty is recognised there like
  anywhere else (§4). A hand-in can end in that member's arrest.
- **Recruits:** a recruited bandit keeps their bounty, which becomes that squad member's own (§0, round 3 Q2).
  Government then reacts to them like any bounty holder (§4).

**Seam with Prisoners and wardening** (`docs/prison-wardening-design.md`). Prisons proposed it 2026-11-03, and I
replied with the amendments below. Prisons has not confirmed them yet.

| Wanted owns | Prisons owns |
|---|---|
| The bounty ledger for squad members, and the NPC bounty book keyed on Population PersonId | Cells: admitting and holding captives, including Government custody |
| Hand-in sites, payout through Money Trade, relation reports | The warden job, gear lockers and escapes |
| Sentence length, clearing on release, +3,000 on break-out | Recruiting prisoners; carrying and escorting into the site radius (with Melee) |

- `bool WantedService.TryGetBounty(PersonId id, out long amount)`: a pure query.
- `HandInResult WantedService.TryHandIn(PersonId captive, bool alive, string siteId)`:
  - Wanted checks the site, Government's relation, the bounty, and whether the carrier is recognised.
  - **Alive:** Wanted first calls `PrisonService.TryAdmit(captive, siteId, releaseAtGameHour,
    AdmitReason.HandIn)`, with the uncapped NPC sentence. Prisons moves the row into Government custody. Only if
    that succeeds does Wanted pay and clear the bounty.
  - **Dead:** no admit. Wanted pays half, and Prisons disposes of the corpse.
  - **Results:** Paid, NotHandInSite, GovernmentHostile, NoBounty, CellsFull, CarrierArrested.
- `PrisonService.TryAdmit(captive, siteId, releaseAtGameHour | Indefinite, AdmitReason.Sentence | HandIn |
  Capture)` is also how a captured squad member is jailed.
- `PrisonService.Released(captive, SentenceServed | BrokeOut | Recruited | Died)`:
  - for a squad member, Wanted clears the bounty on SentenceServed and adds 3,000 on BrokeOut;
  - for an NPC, SentenceServed leaves the bounty at 0, and BrokeOut restores the rank bounty plus 3,000;
  - Population restores the released NPC's rank and ends the acting holder's term.
- **Population's side** (proposed by Population, agreed 2026-11-03):
  - Prisons, not Wanted, calls Population's `JailCaptive(CaptiveRef, governmentSiteId, cellAnchor)` on admit,
    which sets `PersonState.Jailed`. On release it calls `ReleaseCaptive(CaptiveRef, x, z)`.
  - Cell poses come from `IHoldPointResolver.TryGetPose`, through Wanted's `GovernmentCellResolver` for
    `HoldSite.GovernmentSite`. Its key follows the site-id rule below: StableId for faction sites, FNV-1a 64
    for police stations.
    - Police station cells come from Wanted's station data.
    - Army and Special Ops cells come from Faction Presence's `cell.N` site-template anchors.
    - It returns false while the tile isn't loaded.
    - HoldIds are `anchor:<govSiteId>:cell.<N>`. Base Building re-places jailed squad members after load
      through this resolver, and falls back to Population's last-known position.
  - **Break-outs:** a jailed squad member's AttemptBreakout (Squad Jobs' `BreakoutRequested`) goes to Prisons,
    which owns escape rules for every cell. Wanted only reacts to `Released`.
  - **Guards:** station police guard the station cells (Prisons' escape and catch rules), in both phases. A
    station in a city whose police are Gone has no guards, so under Prisons' normal escape model its prisoners
    break out within hours. Nothing empties those cells. Army and Special Ops cells are guarded by that site's
    roster.
- **Site ids** are strings that stay the same across saves:
  - police stations: `police.<cityOrdinal>.<stationIndex>`. `stationIndex` is Population's PolicePlacement
    selection order, and 0 is the main station, where the chief lives. Wanted never numbers stations itself.
  - Army and Special Ops sites, and checkpoints: Faction Presence's `FactionSiteRecord.StableId`, a ulong that
    is stable for a given seed (67ed18c61 §7a.3). It's used directly as the key, without re-hashing, and its
    string form is the invariant decimal.
  - Police stations are keyed by FNV-1a 64 of their string. The string is saved alongside every key, so a
    collision shows on load.
  - Cells per site (Faction Presence's suggestion): Army HQ 6, Army base 4, Special Ops 2. One rotating
    rank-and-file guard watches every cell within 8 m, or the Lieutenant if nobody else is home (§7a.1).
  - Not wired on HEAD: the police dispatch ticket's `StationHouseId` is never assigned. In B2b it's filled from
    Population's `TryGetPoliceStation(cityOrdinal, stationIndex, out houseId, out Vector3 door)`.
- A captive in the player's own prison keeps their bounty and can be handed in later.
- **Kidnap:** Stealth appends `WitnessKind.Kidnap`, and Wanted maps it to a new `CrimeKind.Kidnap`.
  - It's appended at the end, so saves stay stable.
  - Heat 45, between Knockout 30 and Murder 60.
  - A kidnapped Government member's relation loss comes from NPC Dialogue, not from Wanted (§5). A witnessed
    kidnap reports `StandingEventKind.Captured` at −3 × tier × rank (a police officer −3, a soldier −5),
    and only that kind, so the act counts once.
  - `WantedTuning.BaseHeatByCrime` is sized by the last enum value, so it must grow with the enum. So must
    `CheckpointRun`.

## 5. Government as one faction, and rank-scaled relations

**Structure:** one faction id, `government`, with sub-group tiers. This replaces `law.police` as a separate
faction.

| Sub-group (tier) | Rank and file | Lieutenant | Vice | Leader |
|---|---|---|---|---|
| Police (`police.officer`) | officer 30-50 | sergeant 45-55 | deputy 50-60 | chief 60-70 |
| Army (`government.army`) | soldier 50-60 | lieutenant 60-70 | colonel 75-85 | **General 95-100**, head of Government |
| Special Ops (`government.specops`) | operator 80-90 | team leader 90-95 | commander 100 | – |

**Rank-scaled losses**, for "killing police or lower ranks should be worth less":
- relation loss = base × tier factor × rank factor, rounded to whole points;
- tier factor: police 1, army 1.5, Special Ops 2;
- rank factor: rank and file 1, lieutenant 2, vice 4, leader 8.

| Victim | Kill (base -5) | Assault (base -2) |
|---|---|---|
| Police officer | -5 | -2 |
| Police sergeant | -10 | -4 |
| Police chief | -40 | -16 |
| Soldier | -8 | -3 |
| Army lieutenant | -15 | -6 |
| Colonel | -30 | -12 |
| General | -60 | -24 |
| Operator | -10 | -4 |
| Special Ops commander | -40 | -16 |

**Migration of the landed `law.police`**, agreed with NPC Dialogue on 2026-11-03:
- **An alias.** Police units keep `FactionMember` id `law.police`, so `PoliceDispatchService` is unchanged.
- **One standing.** `FactionIds.Canonical` maps `law.police` to `government`, and `FactionManager`
  canonicalises in `GetFaction`, the standing calls and the hostility checks. Police and Army share one
  standing.
- **Removed:** the "City Police" built-in definition and the Allied row between the two.
- **Saves:** a saved `law.police` standing merges into `government` on load, and the lower of the two wins.
  NPC Dialogue's follow-up patch does this.
- **Tier:** `police.officer` keeps its id, and its faction becomes `government` (skill-plan).
- **Standing events** (changed 2026-11-03 at NPC Dialogue's request):
  - **NPC Dialogue's combat reporter** reports every player-side assault or kill against any faction,
    Government included, through `FactionStandingEvents.ReportFor`.
    - It listens to Stealth's `PerceptionService.WitnessActResolved`, the same witness pass Wanted reads.
    - Attacked is reported once per victim per minute. Killed is reported only when a human witnessed it.
  - **Wanted makes no Attacked or Killed reports,** for Government victims or any other. Otherwise every police
    kill would count twice. Wanted drops its own -25 and -10 deltas in B3, when the reporter lands.
  - **Wanted still reports** `BountyPaid` and `Intimidated` through `FactionStandingEvents.Report`. Heat and
    bounty stay Wanted's.
  - NPC Dialogue owns the event table, and has adopted §6's weights, caps and factors as defaults the user may
    revise.
  - Its kinds: Assault, Kill, AssassinationFailed, MemberHealed, TheftFromMember, SiteTheftOrTrespass,
    BountyPaid and Intimidated, plus `ReportQuest` and `ReportZombiesCleared`. Prisons' kinds (11-16, including
    Captured) and BountyHandedIn (17, §4b) come in NPC Dialogue's later patch.
- My tests that read `law.police` move with it. The -60 band edge (8ac8adbf2) is unchanged.

## 6. Faction relations: events and weights (proposed to NPC Dialogue)

Relations here mean the player faction's standing with each faction: the `FactionManager` row, scale
-100..100. Its bands decide hostility for **every** faction, not just Government. NPC Dialogue owns the
faction-to-faction table, so the weights below are proposed to it.

| Event | Relation | Cap |
|---|---|---|
| A quest completed for the faction | +5 to +15, set by the quest | – |
| Clearing zombies: kills within 300 m of the faction's site or a member | +1 per 10 kills | +5 per faction per in-game day |
| Healing a member below 50% health | +2 per heal | +6 per faction per day |
| Paying a bounty (Government only) | +5 | – |
| Handing in a bounty (Government only, §4b) | +1 per 10,000 of bounty | +5 per hand-in |
| Assaulting a member | §5 table (base -2, × tier × rank) | – |
| Killing a member | §5 table (base -5, × tier × rank) | – |
| A failed assassination: the target survives, or the attempt is detected | -15 × the victim's rank factor | – |
| A successful assassination nobody detected | 0. The faction loses a member but doesn't know who did it | – |
| A detected pickpocket or theft from a member | -3 | – |
| Theft or trespass inside the faction's site, detected | -5 | – |

**Bands (unchanged):**
- Friendly from +35, Allied from +75: members help, trade and talk.
- Suspicious from -10 to +9.
- Hostile from -11 to -60: members attack on sight.
- AtWar from -61: attack on sight, and checkpoints close.

**Relations and bounty stay separate.** A player can be:
- **Friendly with Government but carry a bounty:** recognition still triggers the §4 response;
- **Hostile with no bounty:** members attack on sight, but there is no QRF and no Special Ops.

## 7. Army quick reaction force (QRF)

**Crew:** a lieutenant and 5 soldiers by truck. They come from the nearest Army site that still has 6 or more
soldiers, and arrive in 60 s plus route length at 12 m/s, capped at 240 s.

**When it is sent:**
- **Law phase:** 4 stars held for 90 s, or straight away if a police officer died in the case (unchanged).
- **Both phases:** a bounty of 50,000 or more is recognised within 4,000 m of an Army site (8,000 m at
  1,000,000).
- **Both phases:** a checkpoint or Army patrol is attacked.

**Limits:** at most 2 QRFs active at once. They search for 180 s after losing sight. Their dead stay dead.

## 8. Special Ops manhunt

**Triggers**, any one of:
- a bounty of 200,000 or more (at 1,000,000 the commander leads from the start);
- killing any Government lieutenant or above;
- attacking the General or the commander.

**The team:** a team leader (90-95) and 4 operators (80-90). Only one team hunts at a time.

**How they hunt:**
- Every 10 in-game minutes they get an intel ping on the target's true position, accurate to 150 m.
- Far from the player they move in data; within 150 m they become bodies.
- They prefer night and cover.

**What they do on contact (Q1):**
- **Capture:** beat the target down, carry them to a cell at the Special Ops site, and take their gear.
- **Kill if resisting:** a target that keeps fighting below 25% health is killed.

**When the hunt ends:**
- the team is wiped out;
- the bounty is cleared, by payment or by serving the sentence;
- the target is dead.

**Losses and the commander:**
- A wiped team is replaced 24 in-game hours later, while the trigger still holds and the site still has a
  team leader and 2 operators.
- When the site is down to its last team, the commander (100) leads it in person.

**Below level 70 this is a nightmare by construction:** every operator's band starts at 80. That is reasoned
from the bands, not measured.

## 9. Checkpoints

**Placement is unchanged:**
- on highways where they cross the metropolis cordon;
- one outside each Army base;
- up to 6 on Large, 4 on Medium, 2 on Small;
- crew: a lieutenant and 4 soldiers.

**What they read:** every visible squad member is recognised at the stop (§4). The strongest matching row wins.

| Condition | Response |
|---|---|
| Government AtWar (-61 or below) | Gates close, shoot on sight, QRF |
| Government Hostile (-11 to -60) | Attack on sight, QRF |
| A member with a bounty of 50,000 or more | Attack that member, QRF |
| A member with a bounty of 10,000-49,999 | Attack that member to capture |
| A member with a bounty of 1-9,999 | **Pay at the barrier** to pass, or that member is arrested |
| Law phase only: 4 or more stars | Shoot on sight |
| Law phase only: 3 stars | Arrest at gunpoint |
| Law phase only: 1-2 stars, or a stolen vehicle | Detained: the stop dialogue (pay a fine, bribe, or run) |
| Clean | Waved through after a 3 s stop |

- **Running the barrier** is the `CheckpointRun` crime: +3,000 bounty and -5 Government relation.
- **Going round it off-road** is allowed.
- **A sneaking or disguised member** who isn't detected passes without being recognised.

## 10. Patrols

As agreed with Faction Presence (`docs/roaming-groups-design.md` §3c-§3d, §4, at c058ea463):
- **Records:** Population owns the group records.
- **Routes:** Wanted authors the police routes; Faction Presence authors the Army routes.
- **Budget:** police bodies come from the city budget.

**Police patrols:**
- foot pairs within 400 m of a station, and one car per station on its `patrolRoute` loop;
- they are instant witnesses and first responders, and they recognise bounties like any Government member;
- in a lawless city and in the breakdown phase, police don't patrol.

**Army truck patrols** (a lieutenant and 3 soldiers per Army site, highways within 3 km) read the checkpoint
table on the move. A clean player is ignored.

**Hand-off in the law phase:** a 4-star case that leaves a city passes to the Army patrols within 1,500 m. The
police stop pursuing at the city edge plus 300 m. In the breakdown phase there is nothing to hand off: the Army
acts on bounty and relations directly.

## 11. Questions for the user (each with the recommendation first)

All three rounds are answered (§0). There are no open questions for the user.

Choices I made inside the answers, which the user may revise:
- the 24-hour minimum and the uncapped sentence for handed-in NPCs;
- a released NPC's bounty restarting at 0;
- a break-out restoring the rank bounty plus 3,000.

## 12. Code fit and phases

| Piece | Owner | Where |
|---|---|---|
| Bounty model: sources, recognition rule, response tiers, sentence | Wanted (pure core, offline tests) | `Core/Wanted`: `BountyModel`, `RecognitionRule`, `BountyResponseRule` |
| NPC bounty table (tier and rank) and hand-in rule | Wanted (pure core) | `NpcBountyTable`, `HandInRule`. It reads the site roster's tier and rank (Faction Presence) |
| Holding captives: cells, release, recruiting | Prisoners and wardening | `PrisonService.TryAdmit` and `Released` (§4b seam, proposed) |
| Carrying a captive or corpse to a hand-in point | Melee | the KO and tie state, plus carry |
| Phase switch | Wanted | `SocietyPhaseRule` (pure). Its inputs are the game day and Population's police headcount |
| Per-city law read for roaming groups | Wanted (B2) | `WantedService.TryGetCityLaw(cityOrdinal, out CityLawView { Presence, Lawless, Breakdown, PolicePatrolBudgetFoot, PolicePatrolBudgetCar })`. Lawless means Gone or breakdown. Faction Presence reads it (roaming-groups §3d, eb0730d48) |
| Bounty save | Wanted | new arrays in `WantedSaveData`; old saves load with no bounties (new keys only) |
| Detection hook ("detected" for a sneaking or disguised unit) | Stealth | being agreed |
| Disguise skill (55 / 49), scale 129 | skill-plan, skills-store | §4 rule accepted (skill-plan PLAN §12). The row lands with the first disguise outfits, not B2: the skill does nothing without an outfit, and per-key scales need skills-store §10 first |
| Rank-scaled relation losses | NPC Dialogue: its combat reporter reports every Attacked and Killed, with weights in a tuning asset. Wanted reports only BountyPaid, Intimidated and the hand-in | §5, §6 |
| `government` faction, the `law.police` alias, merging the save | NPC Dialogue (id, `Canonical`, `FactionManager` canonicalising), skill-plan (tier table) | §5 migration |
| Paying a bounty, and paying out a hand-in | Money Trade | `EconomyService.TryCollectFine` (the cash is destroyed) and `PayBounty` (new cash from Government's treasury), in `currency_cash` |
| Capture and carry | Melee, and the Health refactor (`docs/health-knockout-design.md` §3-4) | Humans at 0 HP are knocked out. Government responders whose job is capture get `UnitCombatIntent` Subdue. They get Default at 4 or more stars, when Government is AtWar, or when the target keeps fighting below 25% health. My arrest patch (`PoliceOfficerBrain.cs:110`) passes `UnitHealth.IsDowned` (knocked out or tied) into `TargetSurrendered`. Until the Health refactor's P1 lands, it uses Melee p7's `UnitIncapacitation.IsDowned(unit)` |
| Police loadouts | Wanted (`PoliceDispatchService` spawn), with item ids from Weapons-guns | A taser first and a pistol second; a car crew's second officer carries a beanbag shotgun. They switch to the pistol at shoot-on-sight |
| Checkpoints, Army sites, Army routes, bodies | Faction Presence and Population | unchanged from the first draft |
| `CheckpointRun` and `Kidnap` crimes | Wanted (Stealth appends `WitnessKind.Kidnap`) | appended to `CrimeKind`; `BaseHeatByCrime` grows with it |

**Phases:**
1. B1, offline: the bounty, NPC bounty, hand-in, recognition, response, phase and relation-weight models, with
   tests.
2. B2: bounty live in the law phase (escapes and witnessed killings), shown on the HUD beside the stars.
3. B2b: NPC bounties and hand-in. It needs Faction Presence's bandit spawns, Melee's carry and Prisons' cells.
4. B3: `government` migration and rank-scaled relations.
5. B4: checkpoints and Army patrols.
6. B5: the QRF.
7. B6: Special Ops.
8. B7: the breakdown switch.

## 13. Not verified

- How long a squad at level 50 or 70 survives Special Ops: reasoned from the bands only.
- Stealth confirmed awareness builds for targets who aren't sneaking. Not yet run: how fast Alerted comes at 18 m
  in plain view.
- Whether a city budget fits the police patrols; and the faction cap of 48 with checkpoints, a QRF and Army HQ in
  range together.
- Any stolen-vehicle data; the in-game hour length; and whether Population can report a world-wide police
  headcount for the phase switch.
- The career table in §4 is arithmetic, not play time. How long a five-star escape takes in play is unmeasured.
- The ×20 price rise is decided but hasn't landed. Daily trading income of 400 to 600 is Money Trade's offline
  estimate, not measured in play.
- Whether Population's acting-rank rule exists yet, and how Population hears that a jailed person was released.
- The Prisons seam: Prisons proposed it and I amended it. They have not confirmed the amendments yet.
