# BUGS — melee-skill

No `KnownBug` tests. The suite asserts the documented formulas; the two ambiguities below are
recorded as questions rather than failures because the stated intent is not single-valued.

## Questions

- `MeleeAccuracyModel.Roll` (`Assets/01_Game/05_Combat/Core/Melee/MeleeAccuracyModel.cs:92`) treats
  `roll == hit` as a graze because it uses `roll < hit`. PLAN.md §3 says both
  `roll < hit01 -> Hit` (formula block) and "`<= hit01` hit, `hit01 < roll <= hit01+graze01` graze"
  (boundary paragraph). The tests follow the source comment's strict `<`; if the boundary paragraph
  is the intent, the equality point is inverted. A uniform `[0,1)` draw can land exactly on it.
- NaN inputs to the float clamps are not defined. `SkillProgressionCurve.Normalize(NaN)` returns NaN
  (neither `t < 0` nor `t > 1` fires), `CombatSwingClock.TryBeginSwing(..., NaN, ...)` is accepted
  because `NaN <= 0` is false, and `CombatSwingProfile` keeps a NaN hit fraction because
  `Clamp01(NaN)` returns NaN. The comments say the values are clamped/bounded, but do not say what a
  NaN should become, so no test pins one behaviour.
