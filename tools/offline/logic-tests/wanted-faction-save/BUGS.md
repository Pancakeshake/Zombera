# Bugs and questions — wanted-faction-save

## Fixed

All three bugs this suite found were fixed on live in `8ac8adbf2` by the wanted session, and their tests are now normal tests:

- `FactionManagerTests.SetStanding_ReproducesTheSeededBanditRow`: the Hostile band now reaches -60, so -60 is the last Hostile value and -61 is AtWar.
- `FactionManagerTests.RestoreStandings_ClampsStandingToTheDocumentedScale`: restore now clamps to -100..100.
- `WantedSaveDataTests.ToSnapshot_NullArrays_AreSafe`: `UnpackKeys` now tolerates null arrays.

## Questions

- `FactionManager.RestoreStandings` trusts the saved `diplomacyState` instead of re-deriving it
  from `standingValue`. A save whose diplomacy field is missing (enum default `Unknown`) or out of band
  therefore loads as non-hostile even when its standing is in the Hostile/AtWar band. Nothing in the code
  or the plan says whether the saved state or the derived band is authoritative on load.
- `ResolveDiplomacyFromStanding` is not idempotent for a row already inside the neutral band: with
  `standingValue` in `[-10, 10)` and `current != Unknown` it returns `Suspicious`. `SetStanding` on the
  seeded `government` row (0 / `Neutral`) therefore turns it `Suspicious` without changing its standing.
- A hand-edited save with non-zero counts and null or short arrays still copies its counts as they are (`WantedSaveData.ToSnapshot`), according to the wanted session. Not tested here.
