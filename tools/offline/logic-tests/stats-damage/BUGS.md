# BUGS — stats-damage

No `KnownBug` tests: both bugs this suite found are fixed.

## Fixed: save load rebased the stamina pool

`UnitStats.Skills.cs:275` (`SetStamina`), replayed by `PlayerSaveProvider.Stats.cs:110`. Fixed on live in `55117cbe2` by the skills session: the load path now uses `UnitStats.RestoreStamina(pool, current)`, and the fix has its own tests in `Assets/Tests/EditMode/Skills/UnitStatsStaminaSaveTests.cs`. The two tests here called `SetStamina` directly, which still sets pool and current by design, so they were dropped.

## Fixed: UnitDamagedEvent.Amount was the raw amount

`UnitHealth.cs:102`. Fixed on live in `46c8942db` by the weapons session. The test stays as a normal test: `HealthTests.UnitDamagedEventAmount_IsThePostToughnessAmount`.

## Questions

None. The intended behaviour above is stated in the linked code.
