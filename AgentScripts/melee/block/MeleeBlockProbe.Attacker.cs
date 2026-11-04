// MeleeBlockProbe.Attacker.cs - keeps the attacker alive and records why it stopped being alive.
//
// P6e (2026-11-01, second live run): the zombie was still a live Unit object (its stamina read and refilled
// through UnitStats) but Unit.IsAlive was false from `at` 37.987 on, so every later request refused with
// `attacker-dead` and PARRIED/BREAK spent their ten attempts on it. Unit.IsAlive is !UnitHealth.IsDead, so
// this is a real death, not a destroy or a pool return. This partial subscribes to the existing death event
// (UnitHealth.Died, plus UnitDeathEvent for the source), restores health through the public
// UnitHealth.ResetHealthToMax after every round, and replaces a destroyed/pooled body through the same
// ZombieManager.SpawnZombieWave path. Bounded at MaxAttackerReplacements; past that the run stops with the
// reason in the report. A refusal caused by a missing attacker spends no scenario attempt.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Data;
using Zombera.Systems;

public static partial class MeleeBlockProbe
{
    private const int MaxAttackerReplacements = 5;

    private sealed class AttackerDeathRecord
    {
        public float At;
        public string Kind;
        public string Unit;
        public float Health;
        public float LastDamageAt;
        public float LastDamageAmount;
        public float DamageTotal;
        public string DamageSource;
        public string DamageSourceRole;
        public string DamageSourceUnitId;
        public string EventDamageSource;
    }

    private static readonly List<AttackerDeathRecord> _attackerDeaths = new List<AttackerDeathRecord>(8);
    private static ZombieType _zombieType;
    private static ZombieManager _zombies;
    private static bool _attackerHooked, _attackerDeathRecorded, _attackerVanishRecorded;
    private static int _attackerReplacements, _attackerHeals, _attackerRefusalsUncounted;
    private static float _lastDamageAt, _lastDamageAmount, _damageTotal;
    private static string _lastDamageSource = string.Empty, _lastDamageSourceRole = string.Empty,
        _lastDamageSourceUnitId = string.Empty;
    private static string _stopReason = string.Empty;

    private static void ResetAttackerTracking()
    {
        _attackerDeaths.Clear();
        _attackerDeathRecorded = _attackerVanishRecorded = false;
        _attackerReplacements = _attackerHeals = _attackerRefusalsUncounted = 0;
        _lastDamageAt = _lastDamageAmount = _damageTotal = 0f;
        _lastDamageSource = _lastDamageSourceRole = _lastDamageSourceUnitId = string.Empty;
        _stopReason = string.Empty;
    }

    /// <summary>Same spawn path Start uses, so a replacement is the same attacker the run was built on.</summary>
    private static bool SpawnAttacker(ZombieType zombieType, ZombieManager zombies, out string error)
    {
        error = null;
        _zombies = zombies;
        _zombieType = zombieType;
        var spawned = new List<ZombieController>(1);
        zombies.SpawnZombieWave(zombieType, _arena, 1, 0f, spawned);
        _spawnApi = "ZombieManager.SpawnZombieWave(count=1, radius=0)";
        if (spawned.Count == 0) SpawnFallback(zombieType, spawned);
        _zombieController = spawned.Count > 0 ? spawned[0] : null;
        if (_zombieController == null)
        {
            error = "could not spawn the attacker zombie.";
            return false;
        }

        _zombie = _zombieController.Unit;
        if (_zombie == null || !_zombie.IsAlive)
        {
            error = "spawned zombie has no live Unit.";
            return false;
        }

        _zombieController.enabled = false; // probe forces every swing through the manager
        HookAttacker();
        return true;
    }

    /// <summary>Per-zombie death event; the source is the last UnitDamagedEvent for this body.</summary>
    private static void HookAttacker()
    {
        UnhookAttacker();
        var health = _zombie != null ? _zombie.Health : null;
        if (health == null) return;
        health.Died += OnAttackerDied;
        _attackerHooked = true;
        _attackerDeathRecorded = false;
        _attackerVanishRecorded = false;
    }

    private static void UnhookAttacker()
    {
        if (!_attackerHooked) return;
        var health = _zombie != null ? _zombie.Health : null;
        if (health != null) health.Died -= OnAttackerDied;
        _attackerHooked = false;
    }

    /// <summary>Last damage on the attacker: name, role and unit id of whoever did it.</summary>
    private static void OnAttackerDamaged(UnitDamagedEvent e)
    {
        if (_zombie == null || e.UnitObject != _zombie.gameObject) return;
        _lastDamageAt = Time.time;
        _lastDamageAmount = e.Amount;
        _damageTotal += e.Amount;
        var source = e.DamageSource;
        _lastDamageSource = source != null ? source.name : "<none>";
        var unit = source != null ? source.GetComponent<Unit>() : null;
        _lastDamageSourceRole = unit != null ? unit.Role.ToString() : (source != null ? "non-unit" : "<none>");
        _lastDamageSourceUnitId = unit != null ? unit.UnitId : string.Empty;
    }

    /// <summary>UnitHealth.Died for the probe's own body: the death the run must explain.</summary>
    private static void OnAttackerDied()
    {
        if (_attackerDeathRecorded || _zombie == null) return;
        _attackerDeathRecorded = true;
        var record = new AttackerDeathRecord
        {
            At = Time.time,
            Kind = "died",
            Unit = _zombie.name,
            Health = _zombie.Health != null ? _zombie.Health.CurrentHealth : 0f,
            LastDamageAt = _lastDamageAt,
            LastDamageAmount = _lastDamageAmount,
            DamageTotal = _damageTotal,
            DamageSource = _lastDamageSource,
            DamageSourceRole = _lastDamageSourceRole,
            DamageSourceUnitId = _lastDamageSourceUnitId
        };
        _attackerDeaths.Add(record);
    }

    /// <summary>Fills the event's DamageSource when the bus publishes it after Died.</summary>
    private static void OnUnitDied(UnitDeathEvent e)
    {
        if (_zombie == null || e.UnitObject != _zombie.gameObject) return;
        if (_attackerDeaths.Count > 0 && _attackerDeaths[_attackerDeaths.Count - 1].At >= Time.time - 0.5f)
            _attackerDeaths[_attackerDeaths.Count - 1].EventDamageSource =
                e.DamageSource != null ? e.DamageSource.name : "<none>";
    }

    /// <summary>Destroyed or pooled without Died: that is a vanish, not a kill, and is recorded as such.</summary>
    private static void DetectAttackerDestruction()
    {
        if (!_recording || _attackerVanishRecorded) return;
        if (_zombie == null || _zombieController == null)
        {
            RecordVanish("destroyed");
            return;
        }
        if (!_zombieController.gameObject.activeInHierarchy) RecordVanish("deactivated");
    }

    private static void RecordVanish(string kind)
    {
        _attackerVanishRecorded = true;
        _attackerDeaths.Add(new AttackerDeathRecord
        {
            At = Time.time,
            Kind = kind,
            Unit = _zombie != null ? _zombie.name : "<destroyed>",
            Health = _zombie != null && _zombie.Health != null ? _zombie.Health.CurrentHealth : -1f,
            LastDamageAt = _lastDamageAt,
            LastDamageAmount = _lastDamageAmount,
            DamageTotal = _damageTotal,
            DamageSource = _lastDamageSource,
            DamageSourceRole = _lastDamageSourceRole,
            DamageSourceUnitId = _lastDamageSourceUnitId
        });
    }

    /// <summary>
    ///     Called before every round. Revives a dead body through the public health path; replaces a body that
    ///     was destroyed or pooled through the same SpawnZombieWave path. False means the run must stop.
    /// </summary>
    private static bool EnsureAttackerAvailable(out string reason)
    {
        reason = null;
        if (_zombie != null && _zombieController != null && _zombieController.gameObject.activeInHierarchy)
        {
            if (_zombie.IsAlive) return true;
            HealAttacker();
            if (_zombie.IsAlive) return true;
        }

        DetectAttackerDestruction();
        if (_attackerReplacements >= MaxAttackerReplacements)
        {
            _stopReason = "attacker unavailable after " + _attackerReplacements +
                          " replacement(s); not replacing again";
            reason = _stopReason;
            return false;
        }

        DestroyOldAttacker();
        if (SpawnAttacker(_zombieType, _zombies, out var spawnError))
        {
            _attackerReplacements++;
            _stopReason = string.Empty;
            return true;
        }

        _stopReason = "attacker replacement " + (_attackerReplacements + 1) + " failed: " + spawnError;
        reason = _stopReason;
        return false;
    }

    /// <summary>Public restore, same call the player-side path uses; never a revive/reflection shim.</summary>
    private static void HealAttacker()
    {
        if (_zombie == null || _zombie.Health == null) return;
        _zombie.Health.ResetHealthToMax();
        _attackerHeals++;
        _lastDamageAt = 0f;
        _lastDamageAmount = 0f;
    }

    private static void DestroyOldAttacker()
    {
        if (_zombieController == null && _zombie == null) return;
        if (_manager != null && _zombie != null) _manager.TryDisengageUnit(_zombie, "p6-probe-attacker-replaced");
        UnhookAttacker();
        if (_zombieController != null) UnityEngine.Object.Destroy(_zombieController.gameObject);
        else if (_zombie != null) UnityEngine.Object.Destroy(_zombie.gameObject);
        _zombieController = null;
        _zombie = null;
    }

    /// <summary>The report block: deaths, replacements, heals, uncounted refusals and the stop reason.</summary>
    private static void AppendAttackerJson(StringBuilder json)
    {
        json.AppendLine("  \"attackerReplacements\": " + _attackerReplacements + ",");
        json.AppendLine("  \"attackerHeals\": " + _attackerHeals + ",");
        json.AppendLine("  \"attackerRefusalsUncounted\": " + _attackerRefusalsUncounted + ",");
        json.AppendLine("  \"stopReason\": \"" + Escape(_stopReason) + "\",");
        json.AppendLine("  \"attackerDeaths\": [");
        var autoBefore = float.IsNaN(_autoEngageBefore) ? -1f : _autoEngageBefore;
        var autoAfter = float.IsNaN(_autoEngageAfter) ? -1f : _autoEngageAfter;
        json.AppendLine("  \"suppressAutoEngageUntilAt\": { \"before\": " + F(autoBefore) +
                        ", \"after\": " + F(autoAfter) + ", \"restored\": " +
                        Bool(_autoEngageObserved && Mathf.Abs(_autoEngageBefore - _autoEngageAfter) < 0.0001f) + " },");
        json.AppendLine("  \"playerAutoCombat\": { \"found\": " + _playerAutoCombatFound +
                        ", \"disabled\": " + _playerAutoCombatDisabled +
                        ", \"restored\": " + AutoCombatCount("restored") +
                        ", \"mismatch\": " + AutoCombatCount("mismatch") +
                        ", \"destroyed\": " + AutoCombatCount("destroyed") +
                        ", \"missing\": " + AutoCombatCount("missing") +
                        ", \"readBack\": " + Bool(_playerAutoCombatReadBackDone) +
                        ", \"safetyGate\": " + Bool(PlayerAutoCombatGatePassed()) +
                        ", \"off\": " + Bool(_playerAutoCombatOff) +
                        ", \"wasOff\": " + Bool(_playerAutoCombatWasOff) +
                        ", \"components\": [");
        for (var i = 0; i < _playerAutoCombatReadbacks.Count; i++)
        {
            var r = _playerAutoCombatReadbacks[i];
            json.Append("    { \"component\": \"" + Escape(r.Component) + "\", \"instanceId\": " + r.InstanceId +
                        ", \"enabledBefore\": \"" + r.EnabledBefore + "\", \"enabledAfter\": \"" + r.EnabledAfter +
                        "\", \"disabledByProbe\": " + Bool(r.DisabledByProbe) + ", \"state\": \"" + r.State + "\" }" +
                        (i < _playerAutoCombatReadbacks.Count - 1 ? "," : ""));
            json.AppendLine();
        }
        json.AppendLine("  ] },");
        for (var i = 0; i < _attackerDeaths.Count; i++)
        {
            var d = _attackerDeaths[i];
            json.Append("    { \"at\": " + F(d.At) + ", \"kind\": \"" + Escape(d.Kind) +
                        "\", \"unit\": \"" + Escape(d.Unit) + "\", \"health\": " + F(d.Health) +
                        ", \"lastDamageAt\": " + F(d.LastDamageAt) +
                        ", \"lastDamageAmount\": " + F(d.LastDamageAmount) +
                        ", \"damageTotal\": " + F(d.DamageTotal) +
                        ", \"damageSource\": \"" + Escape(d.DamageSource) +
                        "\", \"damageSourceRole\": \"" + Escape(d.DamageSourceRole) +
                        "\", \"damageSourceUnitId\": \"" + Escape(d.DamageSourceUnitId) +
                        "\", \"deathEventDamageSource\": \"" + Escape(d.EventDamageSource) + "\" }" +
                        (i < _attackerDeaths.Count - 1 ? "," : string.Empty));
            json.AppendLine();
        }
        json.AppendLine("  ],");
    }
}
