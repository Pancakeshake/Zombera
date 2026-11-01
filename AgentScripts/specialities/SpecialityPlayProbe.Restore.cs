// SpecialityPlayProbe.Restore.cs - snapshots every stat the probe can touch, then restores stats,
// stamina, the equipped weapon, OutbreakStartDay/the day number, the spawned zombies, the event
// subscriptions, the log hook and the player's position, and verifies each restoration. Kept out of
// the primary file for the 500-line rule.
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
using Zombera.Combat.Firearms;
using Zombera.Core;
using Zombera.Data;
using Zombera.Editor.PlayTest;
using Zombera.Environment;
using Zombera.Inventory;
using Zombera.Systems;

public static partial class SpecialityPlayProbe
{
    private sealed class AmmoSnapshot
    {
        public IAmmoSource Source;
        public string WeaponId;
        public int Ammo, Reserve;
        public bool Valid;
    }

    private static AmmoSnapshot _originalAmmoState;
    // The state a reload case replaced with its test source. Kept so Restore can undo it even when the
    // coroutine is stopped between PrepareReloadSource and the case's own finally.
    private static AmmoSnapshot _activeReloadSnapshot;

    // ── Snapshot / restore ────────────────────────────────────────────────────────────────────

    private static StatSnapshot Snapshot()
    {
        var keys = UnitStatCatalog.TrainableStatKeys;
        var snapshot = new StatSnapshot
        {
            Keys = keys,
            Levels = new int[keys.Length],
            Xp = new float[keys.Length],
            Stamina = _stats.Stamina,
            HadStore = _stats.HasExtendedStore
        };
        for (var i = 0; i < keys.Length; i++)
        {
            snapshot.Levels[i] = _stats.GetStatLevel(keys[i]);
            snapshot.Xp[i] = _stats.GetStatExperience(keys[i]);
        }
        return snapshot;
    }

    private static void Restore()
    {
        // First, so a stopped run releases the controller even if the stats snapshot is missing.
        RestoreAutoEngage();
        if (_stats == null || _snapshot == null) return;
        RestoreStats();
        RestoreWeapon();
        RestoreAmmoState(_activeReloadSnapshot);
        RestoreAmmoState(_originalAmmoState);
        RestoreOutbreak();
        DestroyZombies();
        Unsubscribe();
        if (_player != null) WarpOrPlace(_player, _originalPosition);
        _restoreRan = true;
    }

    /// <summary>
    ///     Puts the private auto-engage hold field back. Nothing was held (no controller or field found) is a
    ///     successful restore: the case only reports autoEngageHeld=false. A captured value that cannot be put
    ///     back sets _autoEngageRestored=false, which fails the overall result rather than being silent.
    /// </summary>
    private static void RestoreAutoEngage()
    {
        if (!_autoEngageCaptured)
        {
            _autoEngageRestored = true;
            return;
        }
        var restored = false;
        try
        {
            _autoEngageField.SetValue(_inputController, _autoEngageOldValue);
            restored = _autoEngageField.GetValue(_inputController) is float value &&
                       Mathf.Abs(value - _autoEngageOldValue) <= 0.0001f;
        }
        catch (Exception exception)
        {
            _failure = "auto-engage restore failed: " + Describe(exception);
        }
        _autoEngageRestored = restored;
        _autoEngageCaptured = false;
        _autoEngageHeld = false;
    }

    private static void RestoreStats()
    {
        var snapshot = _snapshot;
        if (snapshot.HadStore) RestoreEveryKey(snapshot);
        else RestoreNamedKeys(snapshot);
        _stats.SetStamina(snapshot.Stamina);
        _statsRestored = StatsMatch(snapshot);
    }

    private static void RestoreEveryKey(StatSnapshot snapshot)
    {
        for (var i = 0; i < snapshot.Keys.Length; i++)
            _stats.SetStatProgress(snapshot.Keys[i], snapshot.Levels[i], snapshot.Xp[i]);
    }

    private static void RestoreNamedKeys(StatSnapshot snapshot)
    {
        // Restore the named stats, then drop the extended store so reads are level 1 / 0 XP again.
        for (var i = 0; i < UnitStatCatalog.NamedTrainableStatKeys.Length; i++)
        {
            var key = UnitStatCatalog.NamedTrainableStatKeys[i];
            var index = Array.IndexOf(snapshot.Keys, key);
            if (index >= 0) _stats.SetStatProgress(key, snapshot.Levels[index], snapshot.Xp[index]);
        }
        _stats.ResetExtendedStats();
    }

    private static bool StatsMatch(StatSnapshot snapshot)
    {
        for (var i = 0; i < snapshot.Keys.Length; i++)
        {
            if (_stats.GetStatLevel(snapshot.Keys[i]) != snapshot.Levels[i]) return false;
            if (Mathf.Abs(_stats.GetStatExperience(snapshot.Keys[i]) - snapshot.Xp[i]) > 0.0001f) return false;
        }
        return Mathf.Abs(_stats.Stamina - snapshot.Stamina) <= 0.01f;
    }

    private static void DestroyZombies()
    {
        for (var i = 0; i < Zombies.Count; i++)
            if (Zombies[i] != null) UnityEngine.Object.Destroy(Zombies[i].gameObject);
        Zombies.Clear();
    }

    private static void Unsubscribe()
    {
        if (_bus != null)
        {
            _bus.Unsubscribe<CombatAttackWindupEvent>(OnWindup);
            _bus.Unsubscribe<CombatTickResolvedEvent>(OnResolved);
            _bus.Unsubscribe<WeaponHitEvent>(OnWeaponHit);
            _bus = null;
        }
        if (_subscribed) { Application.logMessageReceived -= OnLog; _subscribed = false; }
    }

    private static void RestoreWeapon()
    {
        _weaponRestored = true;
        if (_equipment == null) return;
        var ok = _originalItem != null
            ? _equipment.Equip(EquipmentSlot.RightHand, _originalItem)
            : _equipment.Unequip(EquipmentSlot.RightHand);
        if (!ok) _weaponRestored = false;
        if (_originalWeapon != null && _weapon != null && _weapon.EquippedWeapon != _originalWeapon)
            _weapon.EquipWeapon(_originalWeapon);
        if (_originalWeapon != null && _weapon != null && _weapon.EquippedWeapon != _originalWeapon) _weaponRestored = false;
    }

    /// <summary>Snapshots the active firearm's source, loaded rounds and reserve before any case runs.</summary>
    private static AmmoSnapshot CaptureAmmo()
    {
        var snapshot = new AmmoSnapshot();
        if (_weapon == null || _weapon.EquippedWeapon == null) return snapshot;
        snapshot.WeaponId = _weapon.EquippedWeapon.weaponId;
        snapshot.Ammo = _weapon.CurrentAmmo;
        snapshot.Reserve = _weapon.GetReserveRounds(snapshot.WeaponId);
        snapshot.Source = _weapon.AmmoSource;
        snapshot.Valid = !string.IsNullOrEmpty(snapshot.WeaponId);
        return snapshot;
    }

    /// <summary>
    ///     Puts the ammo source, reserve and loaded rounds back. The ledger is zeroed BEFORE the source is
    ///     restored so the setter's SettleActiveReserve cannot pay anything into the bag on the way back.
    ///     Also used by the reload cases themselves, so a stopped coroutine still leaves no test source.
    /// </summary>
    private static void RestoreAmmoState(AmmoSnapshot snapshot)
    {
        if (snapshot == null || !snapshot.Valid || _weapon == null)
        {
            _ammoRestored = true;
            return;
        }

        CancelActiveReload();
        _weapon.SetReserveRounds(snapshot.WeaponId, 0);
        _weapon.AmmoSource = snapshot.Source;
        _weapon.SetReserveRounds(snapshot.WeaponId, snapshot.Reserve);
        var active = _weapon.EquippedWeapon != null && _weapon.EquippedWeapon.weaponId == snapshot.WeaponId;
        if (active) _weapon.RestoreAmmo(snapshot.Ammo);

        _ammoRestored = ReferenceEquals(_weapon.AmmoSource, snapshot.Source) &&
                        _weapon.GetReserveRounds(snapshot.WeaponId) == snapshot.Reserve &&
                        (!active || _weapon.CurrentAmmo == snapshot.Ammo);
        if (ReferenceEquals(_activeReloadSnapshot, snapshot)) _activeReloadSnapshot = null;
    }

    /// <summary>
    ///     A reload the probe started must not survive into the normal game, where it would take rounds
    ///     from the restored source. There is no public cancel, so the runtime object is reached once.
    /// </summary>
    private static void CancelActiveReload()
    {
        if (_weapon == null || !_weapon.IsReloading) return;
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var firearmField = typeof(WeaponSystem).GetField("_firearm", instance);
        var firearm = firearmField != null ? firearmField.GetValue(_weapon) : null;
        var reloadField = firearm != null ? firearm.GetType().GetField("Reload", instance) : null;
        if (reloadField != null && reloadField.GetValue(firearm) is ReloadState reload) reload.Cancel();
    }

    private static void RestoreOutbreak()
    {
        if (!_outbreakCaptured) { _outbreakRestored = true; return; }
        OutbreakGate.OutbreakStartDay = _outbreakStartDay;
        var clock = DayNightController.Instance;
        if (clock != null && _dayNumber >= 0) clock.SetDayNumber(_dayNumber);
        _outbreakRestored = clock == null || _dayNumber < 0 || clock.DayNumber == _dayNumber;
        _outbreakCaptured = false;
    }
}
