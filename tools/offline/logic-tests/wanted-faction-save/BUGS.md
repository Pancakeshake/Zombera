# Known bugs and questions — wanted-faction-save

## Known bugs

| file:line | test | expected | actual | stated intent |
|---|---|---|---|---|
| `Assets/01_Game/01_Core/Factions/FactionManager.cs:315` | `FactionManagerTests.RestoreStandings_ClampsStandingToTheDocumentedScale` | A restored standing is clamped to `[-100, 100]` | `RestoreStandings` stores the saved value verbatim (a save with `standingValue = 500` restores as 500) | `SetStanding` clamps with `Mathf.Clamp(standingValue, -100, 100)` (`FactionManager.cs:124`); the save path is `FactionSaveProvider.OnLoad -> RestoreStandings`, so external file data bypasses the only clamp. |
| `Assets/01_Game/01_Core/Factions/FactionManager.cs:406` | `FactionManagerTests.SetStanding_ReproducesTheSeededBanditRow` | `SetStanding("bandit.raiders", -60)` yields `FactionDiplomacyState.Hostile`, the pair the seed row publishes | Re-deriving the band yields `AtWar`, so a no-op `AdjustStanding(0)` flips an untouched seeded faction from Hostile to AtWar | `SeedBuiltInDefinitions` creates `FactionIds.BanditRaiders` with `FactionDiplomacyState.Hostile, -60` (`FactionManager.cs:359`); the same pair must survive a write through the public setter. |
| `Assets/01_Game/01_Core/Wanted/WantedSaveData.cs:134` | `WantedSaveDataTests.ToSnapshot_NullArrays_AreSafe` | A payload with `perpetrators`/`groups`/`reports` set to null loads without throwing | `ToSnapshot` calls `UnpackKeys()`, which dereferences `perpetrators.Length`, and throws `NullReferenceException` | The same method explicitly tolerates a null group array: `if (groups == null \|\| groups.Length == 0) return snapshot;` (`WantedSaveData.cs:93`). The payload is deserialised from a save file, so a missing array must be safe. |

## Questions

- `FactionManager.RestoreStandings` (line 315) trusts the saved `diplomacyState` instead of re-deriving it
  from `standingValue`. A save whose diplomacy field is missing (enum default `Unknown`) or out of band
  therefore loads as non-hostile even when its standing is in the Hostile/AtWar band. Nothing in the code
  or the plan says whether the saved state or the derived band is authoritative on load.
- `ResolveDiplomacyFromStanding` is not idempotent for a row already inside the neutral band: with
  `standingValue` in `[-10, 10)` and `current != Unknown` it returns `Suspicious`. `SetStanding` on the
  seeded `law.police` row (0 / `Neutral`) therefore turns it `Suspicious` without changing its standing.
- `WantedTuning.LawAtWarThreshold = -50` is unused, and `ResolveDiplomacyFromStanding` makes -50 the last
  `Hostile` value (`>= -50`) with `AtWar` starting at -51. If the constant means "at or below -50 the law
  is at war", the band is off by one. Intent is not stated anywhere.
