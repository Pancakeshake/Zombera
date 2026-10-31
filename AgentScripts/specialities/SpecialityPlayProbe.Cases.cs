// SpecialityPlayProbe.Cases.cs - the probe's seven behavioural cases: day-one reads, rifle XP,
// blade XP, improvised XP, bow (not driven), reload timing, swing stamina and swing speed. Each
// case owns one report row; the coroutine driver lives in the primary file. Kept out of the primary
// file for the 500-line rule.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Core;
using Zombera.Data;
using Zombera.Editor.PlayTest;
using Zombera.Environment;
using Zombera.Inventory;
using Zombera.Systems;

public static partial class SpecialityPlayProbe
{
    // ── Cases ─────────────────────────────────────────────────────────────────────────────────

    private static void CaseDayOne()
    {
        var row = AddRow("day1", "GetEffectiveLevel(Rifles) == GetStatValue(Shooting); five specialities level 1 unless a save says otherwise");
        var shooting = _stats.GetStatValue(UnitStatKey.Shooting);
        var rifles = _stats.GetStatLevel(UnitStatKey.Rifles);
        var expected = rifles == 1 ? shooting : SpecialityRules.EffectiveLevel(shooting, rifles);
        var actual = _stats.GetEffectiveLevel(UnitStatKey.Rifles);
        var levels = new StringBuilder();
        var allOne = true;
        var keys = SpecialityKeys();
        for (var i = 0; i < keys.Length; i++)
        {
            var level = _stats.GetStatLevel(keys[i]);
            if (level != 1) allOne = false;
            if (i > 0) levels.Append(", ");
            levels.Append(keys[i]).Append('=').Append(level).Append("/xp=").Append(F(_stats.GetStatExperience(keys[i])));
        }
        var pass = actual == expected;
        SetRow(row, pass, "effective=" + actual + " expected=" + expected + " [shooting=" + shooting + "] specialities: " + levels,
            allOne ? "all five at level 1" : "a loaded save set at least one speciality; printed as found");
    }

    private static IEnumerator CaseRifle()
    {
        var row = AddRow("rifle.xp", "Rifles dXP == Shooting dXP > 0; Melee dXP 0 when no melee-route hit, else 0..the melee-route upper bound; Pistols, Shotguns, Blades, Blunt dXP 0");
        var equip = Equip(M14ItemPath, "M14");
        if (equip != null) { SetRow(row, false, equip); yield break; }
        SetLevels(UnitStatKey.Shooting, 50, UnitStatKey.Rifles, 50, UnitStatKey.Pistols, 50,
            UnitStatKey.Shotguns, 50, UnitStatKey.Melee, 50, UnitStatKey.Blades, 50, UnitStatKey.Blunt, 50);
        EnsureHostiles();
        var before = XpOf(UnitStatKey.Shooting, UnitStatKey.Rifles, UnitStatKey.Pistols, UnitStatKey.Shotguns,
            UnitStatKey.Melee, UnitStatKey.Blades, UnitStatKey.Blunt, UnitStatKey.Strength);
        yield return WaitForZombie(HostileWaitSeconds);
        if (NearestZombie() == null) { SetRow(row, false, "no live hostile for the rifle window"); yield break; }
        _weaponHits = 0;
        _rifleMeleeHits = 0;
        _rifleMeleeXpUpperBound = 0f;
        _rifleMeleeHitsByTarget.Clear();
        BeginRifleWindow();
        _recordingWeaponHits = true;
        _recordingMeleeHits = true;
        var deadline = Time.time + RifleWindowSeconds;
        while (_weaponHits < 3 && Time.time < deadline)
        {
            KeepAlive();
            PollRifleEncounter();
            var target = NearestZombie();
            if (target == null) { yield return null; continue; }
            FireAt(target);
            yield return null;
        }
        PollRifleEncounter();
        _recordingWeaponHits = false;
        _recordingMeleeHits = false;
        var dShooting = _stats.GetStatExperience(UnitStatKey.Shooting) - before[0];
        var dRifles = _stats.GetStatExperience(UnitStatKey.Rifles) - before[1];
        var dPistols = _stats.GetStatExperience(UnitStatKey.Pistols) - before[2];
        var dShotguns = _stats.GetStatExperience(UnitStatKey.Shotguns) - before[3];
        var dMelee = _stats.GetStatExperience(UnitStatKey.Melee) - before[4];
        var dBlades = _stats.GetStatExperience(UnitStatKey.Blades) - before[5];
        var dBlunt = _stats.GetStatExperience(UnitStatKey.Blunt) - before[6];
        var dStrength = _stats.GetStatExperience(UnitStatKey.Strength) - before[7];
        var meleeOk = _rifleMeleeHits == 0
            ? dMelee == 0f
            : dMelee >= 0f && dMelee <= _rifleMeleeXpUpperBound + 0.0001f;
        var pass = _weaponHits >= 3 && dRifles > 0f && Mathf.Abs(dRifles - dShooting) < 0.0001f &&
                   dPistols == 0f && dShotguns == 0f && dBlades == 0f && dBlunt == 0f && meleeOk;
        SetRow(row, pass, "hits=" + _weaponHits + " dRifles=" + F(dRifles) + " dShooting=" + F(dShooting) +
                          " dPistols=" + F(dPistols) + " dShotguns=" + F(dShotguns) +
                          " dBlades=" + F(dBlades) + " dBlunt=" + F(dBlunt) +
                          " meleeHits=" + _rifleMeleeHits + " meleeXpUpperBound=" + F(_rifleMeleeXpUpperBound) +
                          " dMelee=" + F(dMelee), RifleNote(dStrength));
    }

    private static IEnumerator CaseBlade()
    {
        var row = AddRow("blade.xp", "Blades dXP == Melee dXP > 0; Blunt dXP 0; Strength dXP > 0");
        var equip = Equip(KatanaItemPath, "Katana");
        if (equip != null) { SetRow(row, false, equip); yield break; }
        SetLevels(UnitStatKey.Blades, 50, UnitStatKey.Melee, 50, UnitStatKey.Blunt, 50, UnitStatKey.Strength, 50);
        EnsureHostiles();
        var before = XpOf(UnitStatKey.Blades, UnitStatKey.Melee, UnitStatKey.Blunt, UnitStatKey.Strength);
        yield return WaitForZombie(HostileWaitSeconds);
        if (NearestZombie() == null) { SetRow(row, false, "no live hostile for the swing"); yield break; }
        yield return HammerMelee(3, MeleeCaseSeconds);
        var dBlades = _stats.GetStatExperience(UnitStatKey.Blades) - before[0];
        var dMelee = _stats.GetStatExperience(UnitStatKey.Melee) - before[1];
        var dBlunt = _stats.GetStatExperience(UnitStatKey.Blunt) - before[2];
        var dStrength = _stats.GetStatExperience(UnitStatKey.Strength) - before[3];
        var pass = _meleeHits >= 3 && dBlades > 0f && Mathf.Abs(dBlades - dMelee) < 0.0001f &&
                   dBlunt == 0f && dStrength > 0f;
        SetRow(row, pass, "hits=" + _meleeHits + " dBlades=" + F(dBlades) + " dMelee=" + F(dMelee) +
                          " dBlunt=" + F(dBlunt) + " dStrength=" + F(dStrength));
    }

    private static IEnumerator CaseImprovised()
    {
        var row = AddRow("improvised.xp", "Frying Pan pays Melee only; all five specialities dXP 0");
        var equip = Equip(FryingPanItemPath, "Frying Pan");
        if (equip != null) { SetRow(row, false, equip); yield break; }
        SetLevels(UnitStatKey.Blades, 50, UnitStatKey.Blunt, 50, UnitStatKey.Pistols, 50,
            UnitStatKey.Rifles, 50, UnitStatKey.Shotguns, 50);
        EnsureHostiles();
        var keys = SpecialityKeys();
        var before = new float[keys.Length];
        for (var i = 0; i < keys.Length; i++) before[i] = _stats.GetStatExperience(keys[i]);
        yield return WaitForZombie(HostileWaitSeconds);
        if (NearestZombie() == null) { SetRow(row, false, "no live hostile for the swing"); yield break; }
        yield return HammerMelee(3, MeleeCaseSeconds);
        var deltas = new StringBuilder();
        var pass = _meleeHits >= 3;
        for (var i = 0; i < keys.Length; i++)
        {
            var delta = _stats.GetStatExperience(keys[i]) - before[i];
            if (delta != 0f) pass = false;
            if (i > 0) deltas.Append(", ");
            deltas.Append(keys[i]).Append('=').Append(F(delta));
        }
        SetRow(row, pass, "hits=" + _meleeHits + " " + deltas);
    }

    private static void CaseBow()
    {
        var row = AddRow("bow.xp", "a bow/crossbow hit pays Shooting and no speciality");
        row.Pass = true;
        row.Status = "NOT RUN";
        row.Actual = "NOT RUN: the crossbow fires through WeaponSystem.TryAttackTarget's arc projectile path, " +
                     "not TryFireAt; driving and timing a projectile hit is not the simple equip this case allows.";
    }

    private static string _reloadRefusal;
    // Ammo-source evidence for every reload measurement. The instance check, not just the type name,
    // decides "served by the test source": another IAmmoSource of the same type would still be wrong.
    private static ProbeAmmoSource _reloadTestSource;
    private static string _reloadSourceBefore, _reloadSourceAfter;
    private static int _reloadReserveBefore, _reloadLoadedBefore, _reloadLoadedAfter, _reloadSourceRoundsAfter;
    private static bool _reloadServedByTestSource;

    private static IEnumerator CaseReload()
    {
        var row = AddRow("reload", "M14 reload: Rifles 100 = 2.2s x 0.80, Rifles 1 = 2.2s; tol = expected x 5% + 2 x max frame delta; high < low");
        var equip = Equip(M14ItemPath, "M14");
        if (equip != null) { SetRow(row, false, equip); yield break; }
        if (_weapon == null || _weapon.EquippedWeapon == null) { SetRow(row, false, "no WeaponSystem/firearm after equip"); yield break; }
        CancelActiveReload();
        var original = CaptureAmmo();
        if (!original.Valid) { SetRow(row, false, "no firearm ammo state to snapshot"); yield break; }

        try
        {
            _stats.SetStat(UnitStatKey.Rifles, 100);
            if (!PrepareReloadSource(original, 100)) { SetRow(row, false, "cannot install the test ammo source"); yield break; }
            yield return ReloadOnce();
            var high = _reloadSeconds;
            var highFrame = _reloadMaxFrameDelta;
            var highServed = _reloadServedByTestSource;
            var highEvidence = ReloadEvidence();
            if (high < 0f)
            {
                SetRow(row, false, "TryReload(true) refused at Rifles 100: " + _reloadRefusal +
                                   " [" + highEvidence + "]");
            }
            else
            {
                _stats.SetStat(UnitStatKey.Rifles, 1);
                if (!PrepareReloadSource(original, 100)) { SetRow(row, false, "cannot install the test ammo source"); yield break; }
                yield return ReloadOnce();
                var low = _reloadSeconds;
                var lowFrame = _reloadMaxFrameDelta;
                var lowServed = _reloadServedByTestSource;
                var lowEvidence = ReloadEvidence();
                var expectedHigh = 2.2f * 0.80f;
                // The reload runs on Time.timeAsDouble and the coroutine sees its end up to a frame late,
                // so each measurement gets two of its own slowest frames on top of the flat 5%.
                var highTolerance = expectedHigh * 0.05f + 2f * highFrame;
                var lowTolerance = 2.2f * 0.05f + 2f * lowFrame;
                var highOk = Mathf.Abs(high - expectedHigh) <= highTolerance;
                var lowOk = low >= 0f && Mathf.Abs(low - 2.2f) <= lowTolerance;
                SetRow(row, highOk && lowOk && high < low && highServed && lowServed,
                    "rifles100=" + F(high) + "s expected=" + F(expectedHigh) + "s tol=" + F(highTolerance) +
                    "s maxFrame=" + F(highFrame) + "s [" + highEvidence + "] rifles1=" + F(low) +
                    "s expected=2.200s tol=" + F(lowTolerance) + "s maxFrame=" + F(lowFrame) +
                    "s high<low=" + Bool(high < low) + " [" + lowEvidence + "]" +
                    (low < 0f ? " lowRefused=" + _reloadRefusal : string.Empty));
            }
        }
        finally
        {
            RestoreAmmoState(original);
        }
    }

    /// <summary>
    ///     Starts a reload and waits on frames (the tick runs in LateUpdate) for it to finish. Measured in
    ///     game time, the same clock TryReload starts on and the reload ticks on, and the largest frame
    ///     delta seen during the wait is kept so the caller can widen its tolerance for a slow frame.
    /// </summary>
    private static IEnumerator ReloadOnce()
    {
        _reloadSeconds = -1f;
        _reloadClipFraction = -1f;
        _reloadMaxFrameDelta = 0f;
        _reloadRefusal = null;
        var sourceBefore = _weapon.AmmoSource;
        var sourceRoundsBefore = TestSourceRounds();
        _reloadSourceBefore = SourceName(sourceBefore);
        _reloadReserveBefore = _weapon.ReserveRounds;
        _reloadLoadedBefore = _weapon.LoadedRounds;
        if (!_weapon.TryReload())
        {
            _reloadRefusal = ReloadGuard();
            MeasureReloadAfter(sourceBefore, sourceRoundsBefore);
            yield break;
        }
        var started = Time.timeAsDouble;
        while (_weapon.IsReloading && Time.timeAsDouble - started < ReloadTimeoutSeconds)
        {
            yield return null;
            _reloadMaxFrameDelta = Mathf.Max(_reloadMaxFrameDelta, Time.deltaTime);
        }
        _reloadSeconds = (float)(Time.timeAsDouble - started);
        _reloadClipFraction = ReadFirearmClipFraction();
        MeasureReloadAfter(sourceBefore, sourceRoundsBefore);
        if (_weapon.IsReloading) _reloadRefusal = "timed out still reloading after " + F(_reloadSeconds) + "s";
    }

    /// <summary>
    ///     Reads the state after <c>TryReload</c> and decides whether the reload was served by the bound
    ///     test source. Served means the same instance was bound before and after, rounds actually moved
    ///     into the magazine, and the test source lost exactly that many.
    /// </summary>
    private static void MeasureReloadAfter(IAmmoSource sourceBefore, int sourceRoundsBefore)
    {
        _reloadLoadedAfter = _weapon.LoadedRounds;
        var sourceAfter = _weapon.AmmoSource;
        _reloadSourceAfter = SourceName(sourceAfter);
        _reloadSourceRoundsAfter = TestSourceRounds();
        var moved = _reloadLoadedAfter - _reloadLoadedBefore;
        _reloadServedByTestSource = _reloadTestSource != null &&
                                    ReferenceEquals(sourceBefore, _reloadTestSource) &&
                                    ReferenceEquals(sourceAfter, _reloadTestSource) &&
                                    moved > 0 && _reloadSourceRoundsAfter == sourceRoundsBefore - moved;
    }

    private static string SourceName(IAmmoSource source) { return source != null ? source.GetType().Name : "<null>"; }

    private static int TestSourceRounds() { return _reloadTestSource != null ? _reloadTestSource.Rounds : -1; }

    private static string ReloadEvidence()
    {
        return "source=" + _reloadSourceBefore + " reserve=" + _reloadReserveBefore +
               " loaded=" + _reloadLoadedBefore + "->" + _reloadLoadedAfter +
               " sourceAfter=" + _reloadSourceAfter + " testSourceLeft=" + _reloadSourceRoundsAfter +
               " servedByTestSource=" + Bool(_reloadServedByTestSource);
    }

    /// <summary>The exact guards TryReload reads, so a refusal is never reported as a bare false.</summary>
    private static string ReloadGuard()
    {
        var ledger = _weapon.TryGetActiveReserve(out _, out var owed) ? owed : -1;
        return "hasFirearm=" + Bool(_weapon.HasFirearmEquipped) + " reloading=" + Bool(_weapon.IsReloading) +
               " loaded=" + _weapon.LoadedRounds + "/" + _weapon.MagazineSize +
               " reserve=" + _weapon.ReserveRounds + " ledger=" + ledger;
    }

    /// <summary>How far through its clip the Firearm layer is, read when the hand regrips (reload end).</summary>
    private static float ReadFirearmClipFraction()
    {
        if (_animator == null) return -1f;

        var layer = _animator.GetLayerIndex("Firearm");
        return layer < 0 ? -1f : _animator.GetCurrentAnimatorStateInfo(layer).normalizedTime;
    }

    /// <summary>
    ///     Measure only, but never a PASS without a measurement: the left hand regrips when the reload
    ///     timer ends and the clip does not follow the timer, so the row reports the clip fraction at that
    ///     moment for the Glock, the shortest reload. seconds=-1 or clip=-1 is a FAIL.
    /// </summary>
    private static IEnumerator CaseReloadRegrip()
    {
        var row = AddRow("reload.regrip", "measure only: Glock clip fraction at regrip, Pistols 1 and 100");
        var equip = Equip(GlockItemPath, "Glock");
        if (equip != null) { SetRow(row, false, "NOT RUN: " + equip); yield break; }
        CancelActiveReload();
        var original = CaptureAmmo();
        if (!original.Valid) { SetRow(row, false, "no firearm ammo state to snapshot"); yield break; }

        var actual = new StringBuilder();
        var pass = true;
        try
        {
            foreach (var level in new[] { 1, 100 })
            {
                _stats.SetStat(UnitStatKey.Pistols, level);
                if (!PrepareReloadSource(original, 100)) { pass = false; actual.Append("no test ammo source; "); continue; }
                yield return ReloadOnce();
                if (_reloadSeconds < 0f || _reloadClipFraction < 0f || !_reloadServedByTestSource) pass = false;
                actual.Append("pistols").Append(level).Append(": seconds=").Append(F(_reloadSeconds))
                    .Append(" clip=").Append(F(_reloadClipFraction)).Append(" [").Append(ReloadEvidence()).Append(']');
                if (_reloadRefusal != null) actual.Append(" refused=").Append(_reloadRefusal);
                actual.Append("; ");
            }
            SetRow(row, pass, actual.ToString());
        }
        finally
        {
            RestoreAmmoState(original);
        }
    }

    private sealed class ProbeAmmoSource : IAmmoSource
    {
        private int _rounds;

        public ProbeAmmoSource(int rounds) { _rounds = Mathf.Max(0, rounds); }

        public int Rounds => _rounds;

        public int CountAvailable(string ammoId) { return _rounds; }

        public int Take(string ammoId, int count)
        {
            var take = Mathf.Clamp(count, 0, _rounds);
            _rounds -= take;
            return take;
        }
    }

    /// <summary>
    ///     Reaches a real reload without touching the bag: the ledger entry is zeroed BEFORE the test
    ///     source is bound, so TryReload's RetrySettleActiveReserve has nothing to pay and the setter's
    ///     own SettleActiveReserve is a no-op. The source then owns CountAvailable/Take for the reload.
    /// </summary>
    private static bool PrepareReloadSource(AmmoSnapshot original, int rounds)
    {
        if (original == null || !original.Valid || _weapon == null) return false;
        _activeReloadSnapshot = original;
        _reloadTestSource = new ProbeAmmoSource(rounds);
        _weapon.SetReserveRounds(original.WeaponId, 0);
        _weapon.AmmoSource = _reloadTestSource;
        _weapon.RestoreAmmo(0);
        return true;
    }

    // Blades 1 then Blades 100: one measured cost and one try count per request.
    private static int _staminaTries;
    private static float _staminaCost;
    private static string _staminaRefusal;

    private static IEnumerator CaseStamina()
    {
        var row = AddRow("stamina", "Blades 100: one swing spends the level-1 cost x 0.85 (2%)");
        // Before EnsureHostiles, as swing.speed does: the hostiles are warped inside the 2 m auto-engage.
        HoldAutoEngage();
        var equip = Equip(KatanaItemPath, "Katana");
        if (equip != null) { SetRow(row, false, equip + " autoEngageHeld=" + Bool(_autoEngageHeld)); yield break; }
        EnsureHostiles();
        yield return WaitForZombie(HostileWaitSeconds);
        var levels = new[] { 1, 100 };
        var costs = new float[levels.Length];
        var tries = new int[levels.Length];
        for (var i = 0; i < levels.Length; i++)
        {
            yield return MeasureSwingCost(levels[i]);
            if (_staminaCost < 0f)
            {
                SetRow(row, false, _staminaRefusal + " at Blades " + levels[i] +
                                   " autoEngageHeld=" + Bool(_autoEngageHeld));
                yield break;
            }
            costs[i] = _staminaCost;
            tries[i] = _staminaTries;
        }
        yield return WaitSwingDone(); // let the last measured swing resolve before swing.speed re-equips
        var expected = costs[0] * 0.85f;
        var pass = costs[0] > 0f && Mathf.Abs(costs[1] - expected) <= Mathf.Max(0.0001f, expected * 0.02f);
        SetRow(row, pass, "cost@Blades1=" + F(costs[0]) + " cost@Blades100=" + F(costs[1]) +
                          " expected=" + F(expected) + " tries@Blades1=" + tries[0] +
                          " tries@Blades100=" + tries[1] + " autoEngageHeld=" + Bool(_autoEngageHeld));
    }

    /// <summary>
    ///     One Blades swing measured across frames. A busy swing clock (an encounter round, or our own
    ///     previous swing) refuses TryRequestSwing, so the try is retried until a 3 s deadline. Each try
    ///     re-picks a live target, tops stamina up and reads before/after in the SAME frame: only the
    ///     synchronous spend of an accepted request can become the cost, never a later encounter hit.
    /// </summary>
    private static IEnumerator MeasureSwingCost(int bladesLevel)
    {
        _staminaTries = 0;
        _staminaCost = -1f;
        _staminaRefusal = null;
        _stats.SetStat(UnitStatKey.Blades, bladesLevel);
        var deadline = Time.time + SwingRetrySeconds;
        Unit target = null;
        while (true)
        {
            target = NearestZombie();
            if (target != null)
            {
                KeepAlive();
                _stats.SetStamina(_stats.MaxStamina);
                var before = _stats.Stamina;
                _staminaTries++;
                if (_manager.TryRequestSwing(_player, target))
                {
                    _staminaCost = before - _stats.Stamina;
                    yield break;
                }
            }
            if (Time.time >= deadline) break;
            yield return null;
        }
        _staminaRefusal = target == null ? "no live hostile after " + _staminaTries + " tries" : SwingRefusal(target);
    }

    private static IEnumerator CaseSwingSpeed()
    {
        var row = AddRow("swing.speed", "Blades100: SwingSpeed 1.10, SwingSeconds authored/1.10, animator speedMultiplier 1.10, hit +-2 frames; Blades1: 1.00");
        // Before EnsureHostiles: the hostiles are warped to 1 m inside the controller's 2 m auto-engage.
        HoldAutoEngage();
        var equip = Equip(KatanaItemPath, "Katana");
        if (equip != null) { SetRow(row, false, equip + " autoEngageHeld=" + Bool(_autoEngageHeld)); yield break; }
        if (_swingAnimator == null || !_swingAnimator.SupportsSwingSpeed)
        {
            SetRow(row, false, "SupportsSwingSpeed=false; SwingSpeed=1 (the controller has no SwingSpeed float) autoEngageHeld=" +
                               Bool(_autoEngageHeld));
            yield break;
        }
        EnsureHostiles();
        yield return WaitForZombie(HostileWaitSeconds);
        var target = NearestZombie();
        if (target == null) { SetRow(row, false, "no live hostile for the swing autoEngageHeld=" + Bool(_autoEngageHeld)); yield break; }

        yield return MeasureHighSwing(target);
        if (_swingHighRefused) { SetRow(row, false, "TryRequestSwing refused at Blades 100 autoEngageHeld=" + Bool(_autoEngageHeld)); yield break; }

        target = NearestZombie();
        if (target == null) { SetRow(row, false, _swingHighActual + "; no live hostile for the Blades 1 swing"); yield break; }
        yield return OneSwing(target, 1);
        var lowRefused = _windupStyle == CombatAttackStyle.Unknown;
        var speed1 = _windupSpeed;
        if (!lowRefused) yield return WaitSwingDone(); // let the low swing resolve before Restore changes the stats back

        var lowOk = !lowRefused && Mathf.Abs(speed1 - 1.00f) <= 0.01f;
        SetRow(row, _swingHighOk && lowOk, _swingHighActual + "; low speed=" + (lowRefused ? "refused" : F(speed1)) +
                                           " autoEngageHeld=" + Bool(_autoEngageHeld));
    }

    /// <summary>Starts one forced sword swing and captures its windup synchronously, then completes.</summary>
    private static IEnumerator OneSwing(Unit target, int bladesLevel, bool placeInsideGate = false)
    {
        yield return WaitSwingDone();
        if (placeInsideGate && target != null && !PlaceInsideWindupGate(target))
            _swingPlacementFailure = "could not place the target inside the " + F(_windupGate) + "m windup gate";
        _stats.SetStat(UnitStatKey.Blades, bladesLevel);
        _stats.SetStamina(_stats.MaxStamina);
        _captureWindup = true;
        _hitPending = true;
        _hitSeen = false;
        _windupStyle = CombatAttackStyle.Unknown;
        var delta = target != null ? target.transform.position - _player.transform.position : Vector3.zero;
        delta.y = 0f;
        _swingRequestDistance = target != null ? delta.magnitude : -1f;
        if (!_manager.TryRequestSwing(_player, target)) { _captureWindup = false; _hitPending = false; }
        yield return null;
    }
}
