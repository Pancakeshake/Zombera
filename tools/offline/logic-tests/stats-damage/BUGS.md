# BUGS — stats-damage

One `KnownBug` test. It asserts the documented intent, so it fails today.

## Fixed: save load rebased the stamina pool

`UnitStats.Skills.cs:275` (`SetStamina`), replayed by `PlayerSaveProvider.Stats.cs:110`. Fixed on live in `55117cbe2` by the skills session: the load path now uses `UnitStats.RestoreStamina(pool, current)`, and the fix has its own tests in `Assets/Tests/EditMode/Skills/UnitStatsStaminaSaveTests.cs`. The two tests here called `SetStamina` directly, which still sets pool and current by design, so they were dropped.

## UnitDamagedEvent.Amount is the raw amount, not the post-Toughness amount

- **File:** `Assets/01_Game/03_Characters/Stats/UnitHealth.cs:102`.
- **Test:** `KnownBug_UnitDamagedEventAmount_IsThePostToughnessAmount`.
- **Expected:** with Constitution 100 (50% Toughness) and a 40 damage hit, the event's `CurrentHealth`
  is 80 and its `Amount` is the 20 that actually landed.
- **Actual:** `CurrentHealth` is 80, but `Amount` is 40 (the incoming value) because the initializer
  assigns `Amount = amount` instead of `actualAmount`.
- **Intent quoted from the source:**
  ```csharp
  var actualAmount = _cachedStats != null ? _cachedStats.ApplyToughnessDamageReduction(amount) : amount;
  CurrentHealth = Mathf.Max(0f, CurrentHealth - actualAmount);
  Damaged?.Invoke(actualAmount);
  DamagedWithSource?.Invoke(actualAmount, source);
  ```
  The `Damaged`/`DamagedWithSource` events and the reduced `CurrentHealth` both carry the post-Toughness
  amount; the bus event is published in the same block and must agree.

## Questions

None. The intended behaviour above is stated in the linked code.
