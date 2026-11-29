# NPC dialogue lab (offline)

AI-facing offline lab for the pure `Zombera.Social` core (PLAN §6, §7, §10 "Lab runs"). It links the core
sources **read-only** from `Assets/01_Game/00_Framework/Core/Social/`; it never edits, copies or regenerates
them. No Unity, no network, no git writes. Outputs are JSON + static PNG only.

## Build & run

```powershell
cd tools\offline-world\npc-dialogue-lab
dotnet build -c Release
dotnet run -c Release -- --all
```

`--all` runs all four, default output `artifacts/npc-dialogue/p0b` (inside this worktree). Individual runs and
overrides:

```powershell
dotnet run -c Release -- --census
dotnet run -c Release -- --curves
dotnet run -c Release -- --economy
dotnet run -c Release -- --recruit
dotnet run -c Release -- --all --out <dir> --houses <city-houses.json>
```

Defaults: `--houses` is `A:\Zombera\artifacts\grandplan-live\city-houses.json` (read-only, the live census the
brief names); `--out` is `<worktree>\artifacts\npc-dialogue\p0b`. The worktree root is found by walking up
from the binary directory until a directory containing both `Assets` and `tools` exists, so it works from any
cwd; sample profiles come from `artifacts/npc-dialogue/samples` when present and otherwise from the tracked
`Assets/Tests/EditMode/Social/Fixtures/profiles.sample.json`.

The PNG writer is local (`Lab/Render/PngWriter.cs`), and the build links `Core/Social` and `Core/Factions` read-only (`AssetsDir` defaults to this worktree's `Assets/`).

## Outputs

| File | Contents |
|---|---|
| `census.json` / `census.png` | person counts, house-kind and occupation counts, 10-bin wealth histogram, cash p10/p50/p90, all 20 trait frequencies with flags, exclusive-pair and adult checks, name collisions, `romanceOpen` share |
| `curves.json` | chance table, 4 options × 5 archetypes × skill 1..100 |
| `curves-follow.png`, `curves-beg.png`, `curves-recruit.png`, `curves-seduce.png` | one line chart per option, 5 labelled series, axes in %. PNG ≥ 900 px wide and labelled with a built-in 5×7 font |
| `economy.json` / `economy.png` | begging income per day/skill, success/crit counts, mean $/day, PASS/FAIL against `SCAVENGE_REFERENCE`, cumulative lines |
| `recruit.json` / `recruit.png` | cumulative recruits per day/skill, squad cap, cap day, asks-to-cap, refusals/crits/cap skips |

JSON is fixed-order, invariant-culture and newline-stable; PNGs contain no timestamps. The same arguments
therefore produce **byte-identical** files (verified by SHA-256 across two `--all` runs).

## Models and assumptions (the tunable bits)

- **Census.** Every house in `city-houses.json` gets 1–2 residents (`houseSeed & 1`). A resident's seed is
  `SocialHash.Seed(SocialHash.Seed(1, houseIndex), residentIndex)`, its sex comes from bit 1 of that seed
  (`HumanMale_Census` / `HumanFemale_Census`), and a resident is `NpcWorkKind.Retiree` (age 60–80) when
  `(seed >> 2) % 5 == 0` (20%), otherwise a resident aged 18–75.
  `homePlace` is the house's `settlementId` or `"Unknown"` (the brief fixes this, so no display-place join).
- **Archetype → kind.** `residential→Residential`, `apartment→Apartment`, `commercial→Commercial`,
  `industrial→Industrial`, `citycore→CityCore`, `civic|hospital|school|police|fire|church→Civic`,
  everything else `Other`. The live file only contains Residential, Commercial, Industrial, CityCore and
  Hospital (15), so Civic is the Hospital houses here.
- **Curves.** Five archetypes: the three committed samples (read through `NpcProfileJson`) plus a synthetic
  "friendly loyal neighbour" (trust 50, mood 30, loyal/kind/calm) and "hostile cynic" (trust −60, mood −40,
  cynical/hot-headed/proud). Context: Stranger stage, day 0, no weapon/aiming/witnessed theft/following/
  player-home, no zombies within 30 m. The x axis sets **all four** talker skills to the same level; only
  `SocialCheckModel.ComputeChance` is used (no rolls).
- **Economy.** Fixed point = first settlement centre in the input (Deadspring, 10266.1/8435.0). Pool = the
  200 census persons nearest that point by **door** position, ties by person id. Each day the talker walks
  the list nearest-first and begs the first 30 reachable NPCs, honouring the beg 1-day cooldown; 7 days.
  Fresh state per skill, `XorShiftSocialRandom(SocialHash.Seed(1, negotiation))`. `SCAVENGE_REFERENCE = 1200`
  $/day is an **assumption to tune**, not a measured scavenging rate; the verdict is PASS only if the mean
  at Negotiation 50 is below it.
- **Recruit.** Same 200-person pool, each NPC asked at most once per day; cooldowns, refusals
  (`refusedRecruitUntilDay = day + 3`), trust deltas and state stage credit all come from
  `SocialOptionAvailability` + `SocialConsequenceApplier`. Leadership and Negotiation are both the tested
  level, Charm/Intimidation are 1. A recruit leaves the pool. Squad cap = `6 + floor(level/25)`; the
  `level/25` bonus is a **stand-in** for `GetLeadershipSquadSizeBonus` (PLAN §9), stated as such.

## Project layout

- `Program.cs`, `Lab/LabOptions.cs`, `Lab/LabPaths.cs` — CLI and path resolution.
- `Lab/Data/` — `city-houses.json` reader + archetype mapping, census generation.
- `Lab/Runs/` — `CensusRun`, `CurvesRun`, `EconomyRun`, `RecruitRun`, `ArchetypeProfiles`, `SimPool`.
- `Lab/Render/` — 5×7 `PixelFont`, `ChartCanvas` primitives, one chart per run.
- `Lab/JsonOut.cs`, `Lab/Stats.cs` — deterministic JSON writer and percentile helpers.

Core C# (anything that could move into `Assets/`) stays C# 9-compatible; the lab itself targets `net10.0`.
Every file is under 500 lines. `tests/` and `compile/` belong to other tasks and are not touched.
