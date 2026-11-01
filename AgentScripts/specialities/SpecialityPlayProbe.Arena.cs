// SpecialityPlayProbe.Arena.cs - the probe's hostile arena and its combat plumbing: find an outdoor
// NavMesh point, warp the player and nearby squad out of the way, spawn the hostile wave (with a
// fallback), equip/fire/melee helpers, swing-state waits and the combat event handlers. Kept out of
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
using Zombera.Combat.Melee;
using Zombera.Core;
using Zombera.Data;
using Zombera.Editor.PlayTest;
using Zombera.Environment;
using Zombera.Inventory;
using Zombera.Systems;

public static partial class SpecialityPlayProbe
{
    // ── Arena / hostile ───────────────────────────────────────────────────────────────────────

    private static ZombieType _zombieType;
    private static int _spawnedByWave, _spawnedByFallback;

    // The rifle window can contain a melee-route swing the player never asked for: a zombie opens an
    // encounter and the manager swings for the (not directly controlled) player. Those hits pay Melee
    // (no melee weapon is equipped, so MeleeSkillKey falls back to Melee) and are counted here from the
    // same CombatTickResolvedEvent OnResolved already receives.
    private static bool _recordingMeleeHits;
    private static int _rifleMeleeHits;
    // An UPPER BOUND on what those hits could pay, not what they did pay: ApplyResolvedDamage returns
    // before AwardMeleeXp when the defender is already dead, yet the event is still published with
    // Damage > 0. The kill credit is read from the defender at event time, so it can also be a kill the
    // swing did not make (a bullet landing during the windup) that pays no melee XP at all.
    private static float _rifleMeleeXpUpperBound;
    private static readonly Dictionary<int, int> _rifleMeleeHitsByTarget = new();
    private static readonly float[] _meleeFalloffMultipliers = { 1f, 0.6f, 0.3f, 0.1f, 0f };

    // Evidence for the rifle row's note: every melee-route event the player attacked with during
    // the window (up to six), captured at event time because the hand and the weapon can change.
    private const int MeleeRouteLimit = 6;
    private static readonly List<MeleeRouteEvent> _rifleMeleeRoutes = new();
    private static float _rifleWindowStart;
    private static bool _rifleEncounterDuringWindow;

    private sealed class MeleeRouteEvent
    {
        public float Seconds;
        public CombatAttackStyle Style;
        public bool DidHit, IsGraze, DefenderDead;
        public float Damage;
        public string Defender, RightHand, WeaponId;
    }

    private static string BuildArena()
    {
        var origin = _player.transform.position;
        if (!TryFindArena(origin, out var arena)) return "REFUSED: no outdoor NavMesh point within 32 m";
        MoveUnit(arena);
        var zombies = UnityEngine.Object.FindFirstObjectByType<ZombieManager>();
        if (zombies == null) return "REFUSED: no ZombieManager in the loaded scene.";
        if (!zombies.IsInitialized) zombies.Initialize();
        _zombieType = zombies.ResolveAmbientZombieTypeForSpawn();
        var spawned = new List<ZombieController>(ZombieCount);
        zombies.SpawnZombieWave(_zombieType, arena, ZombieCount, ZombieRadius, spawned);
        _spawnedByWave = spawned.Count;
        var waveCount = spawned.Count;
        if (spawned.Count < MinimumZombies) SpawnFallback(_zombieType, arena, spawned, MinimumZombies);
        _spawnedByFallback += spawned.Count - waveCount;
        AddZombies(spawned);
        var live = LiveHostiles();
        return live >= MinimumZombies ? null : "REFUSED: only " + live + " zombies spawned";
    }

    /// <summary>
    ///     Tops the arena back up to <see cref="MinimumZombies" /> live hostiles before a case that needs
    ///     one. Spawns through the same <see cref="ZombieSpawner.SpawnZombie" /> route the fallback uses,
    ///     around the player's current position, and tracks every one in <see cref="Zombies" />.
    /// </summary>
    private static void EnsureHostiles()
    {
        var live = LiveHostiles();
        if (live >= MinimumZombies) return;
        if (_zombieType == null)
        {
            var manager = UnityEngine.Object.FindFirstObjectByType<ZombieManager>();
            if (manager != null) _zombieType = manager.ResolveAmbientZombieTypeForSpawn();
        }
        if (_zombieType == null) return;

        var spawned = new List<ZombieController>(MinimumZombies - live);
        SpawnFallback(_zombieType, _player.transform.position, spawned, MinimumZombies - live);
        _spawnedByFallback += spawned.Count;
        AddZombies(spawned);
    }

    private static void AddZombies(List<ZombieController> spawned)
    {
        for (var i = 0; i < spawned.Count; i++)
        {
            if (spawned[i] == null) continue;
            Zombies.Add(spawned[i]);
            _spawnedZombies++;
        }
    }

    private static bool TryFindArena(Vector3 origin, out Vector3 arena)
    {
        for (var r = 0; r < ArenaRings.Length; r++)
            for (var i = 0; i < Bearings; i++)
            {
                var angle = (Mathf.PI * 2f / Bearings) * i;
                var candidate = origin + new Vector3(Mathf.Cos(angle) * ArenaRings[r], 0f, Mathf.Sin(angle) * ArenaRings[r]);
                if (TrySampleOutdoor(candidate, out arena)) return true;
            }
        arena = origin;
        return false;
    }

    private static bool TrySampleOutdoor(Vector3 candidate, out Vector3 point)
    {
        point = candidate;
        if (!NavMesh.SamplePosition(candidate, out var hit, 2f, NavMesh.AllAreas)) return false;
        if (HomeSpawnExclusion.IsExcluded(hit.position, ArenaMargin)) return false;
        point = hit.position;
        return true;
    }

    private static void MoveUnit(Vector3 arena)
    {
        WarpOrPlace(_player, arena);
        var units = UnitManager.Instance;
        if (units == null) return;
        var squad = units.FindNearbyUnits(arena, SquadMoveRadius);
        for (var i = 0; i < squad.Count; i++)
        {
            var unit = squad[i];
            if (unit == null || !unit.IsAlive || unit == _player) continue;
            if (unit.Role != UnitRole.SquadMember && unit.Role != UnitRole.Survivor) continue;
            var angle = (Mathf.PI * 2f / MoveOffsets) * i;
            var near = arena + new Vector3(Mathf.Cos(angle) * MoveRadius, 0f, Mathf.Sin(angle) * MoveRadius);
            if (!TrySampleOutdoor(near, out var point)) point = near;
            WarpOrPlace(unit, point);
        }
    }

    private static void WarpOrPlace(Unit unit, Vector3 point)
    {
        var agent = unit.GetComponent<NavMeshAgent>();
        if (agent == null || !agent.enabled || !agent.Warp(point)) unit.transform.position = point;
    }

    private static void SpawnFallback(ZombieType type, Vector3 center, List<ZombieController> into,
        int targetLiveCount)
    {
        var spawner = UnityEngine.Object.FindFirstObjectByType<ZombieSpawner>();
        if (spawner == null) return;
        for (var i = 0; i < MoveOffsets && LiveCount(into) < targetLiveCount; i++)
        {
            var angle = (Mathf.PI * 2f / MoveOffsets) * i;
            var near = center + new Vector3(Mathf.Cos(angle) * MoveRadius, 0f, Mathf.Sin(angle) * MoveRadius);
            if (!TrySampleOutdoor(near, out var point)) continue;
            var zombie = spawner.SpawnZombie(type, point);
            if (zombie != null) into.Add(zombie);
        }
    }

    private static int LiveHostiles() { return LiveCount(Zombies); }

    private static int LiveCount(List<ZombieController> zombies)
    {
        var count = 0;
        for (var i = 0; i < zombies.Count; i++) if (IsLiveHostile(zombies[i])) count++;
        return count;
    }

    private static bool IsLiveHostile(ZombieController zombie)
    {
        return zombie != null && zombie.Health != null && !zombie.Health.IsDead &&
               zombie.Unit != null && zombie.Unit.IsAlive;
    }

    private static Unit NearestZombie()
    {
        Unit best = null;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < Zombies.Count; i++)
        {
            var zombie = Zombies[i];
            if (!IsLiveHostile(zombie)) continue;
            var distance = Vector3.Distance(_player.transform.position, zombie.Unit.transform.position);
            if (distance >= bestDistance) continue;
            best = zombie.Unit;
            bestDistance = distance;
        }
        return best;
    }

    private static void KeepAlive()
    {
        var health = _player != null ? _player.Health : null;
        if (health != null && !health.IsDead) health.ResetHealthToMax();
    }

    // ── Equip / fire / melee helpers ─────────────────────────────────────────────────────────

    private static string Equip(string itemPath, string label)
    {
        if (_weapon == null) return "no WeaponSystem on the player";
        if (_equipment == null) return "no EquipmentSystem on the player";
        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(itemPath);
        if (item == null) return "missing item asset " + itemPath;
        if (!_equipment.Equip(EquipmentSlot.RightHand, item))
            return "EquipmentSystem.Equip(" + label + ") returned false";
        return _weapon.EquippedWeapon == item.equippedWeaponData
            ? null
            : "equipped WeaponSystem is " + (_weapon.EquippedWeapon != null ? _weapon.EquippedWeapon.name : "<none>") +
              ", expected " + (item.equippedWeaponData != null ? item.equippedWeaponData.name : "<none>");
    }

    private static void FireAt(Unit target)
    {
        var aim = target.transform.position + Vector3.up * 1.0f;
        _weapon.TryFireAt(aim, true);
        _weapon.TryFireAt(aim, false);
    }

    // Why the last HammerMelee stopped, and what it took to get there. A short hit count is reported
    // with its reason instead of looking like a silent failure: "wanted" means it reached the asked-for
    // hits, "deadline" ran out of case time, "noHostile" had no live zombie even after a top-up.
    private static string _hammerStop;
    private static int _hammerRefused, _hammerTopUps;

    /// <summary>
    ///     Swings up to <paramref name="wanted" /> times before the deadline. A missing hostile triggers
    ///     one arena top-up and a wait capped so it cannot pass the deadline, and gives up only when there
    ///     is still no hostile; refused requests and top-ups are counted for the row's diagnostic text.
    /// </summary>
    private static IEnumerator HammerMelee(int wanted, float timeout)
    {
        _meleeHits = 0;
        _meleeHitPending = false;
        _hammerStop = "wanted";
        _hammerRefused = 0;
        _hammerTopUps = 0;
        var deadline = Time.time + timeout;
        while (_meleeHits < wanted)
        {
            KeepAlive();
            if (Time.time >= deadline) { _hammerStop = "deadline"; yield break; }
            var target = NearestZombie();
            if (target == null)
            {
                _hammerTopUps++;
                EnsureHostiles();
                yield return WaitForZombie(Mathf.Max(0f, deadline - Time.time));
                if (NearestZombie() == null) { _hammerStop = "noHostile"; yield break; }
                continue;
            }
            if (_manager.IsUnitSwinging(_player)) { yield return null; continue; }
            _stats.SetStamina(_stats.MaxStamina);
            _meleeHitPending = true;
            if (!_manager.TryRequestSwing(_player, target))
            {
                _hammerRefused++;
                _meleeHitPending = false;
                yield return null;
                continue;
            }
            yield return WaitSwingDone();
        }
    }

    private static IEnumerator WaitSwingDone()
    {
        while (_manager != null && _manager.IsUnitSwinging(_player)) { KeepAlive(); yield return null; }
        yield return null;
    }

    private static IEnumerator WaitForZombie(float timeout)
    {
        var deadline = Time.time + timeout;
        while (NearestZombie() == null && Time.time < deadline) { KeepAlive(); yield return null; }
    }

    // ── Swing animator reads ─────────────────────────────────────────────────────────────────

    private const float AttackStateWaitSeconds = 0.5f;

    /// <summary>
    ///     Waits up to 0.5 s (the cross-fade is 0.04 s) and reads current AND next on layer 0. The attack speed is
    ///     captured only when the expected catalog state is actually the state read; a fallback state's multiplier
    ///     is evidence, never a measurement.
    /// </summary>
    private static IEnumerator WaitAttackState(CombatAttackStyle style)
    {
        _attackSpeed = 0f;
        _attackStateName = "none";
        _attackStateRead = "none";
        _attackFailureReason = null;
        _attackFallbackHash = 0;
        _attackSwingFloat = float.NaN;
        _attackSwingActive = false;
        _attackSameAnimator = false;

        var stateName = CombatSwingCatalog.StateNameFor(style) ?? "<none>";
        var expected = Animator.StringToHash(stateName);
        var animator = ResolveSwingAnimator();
        if (SwingAnimatorResolver == null) _attackFailureReason = "CombatSwingAnimator.ResolveAnimator not found by reflection";
        else if (animator == null) _attackFailureReason = "the swing component resolved no animator";
        else if (!animator.HasState(0, expected)) _attackFailureReason = "state '" + stateName + "' is not on layer 0 of the swing animator";
        _attackSameAnimator = animator != null && ReferenceEquals(animator, _animator);
        if (_attackFailureReason != null) yield break;

        var deadline = Time.time + AttackStateWaitSeconds;
        while (Time.time < deadline)
        {
            if (TryReadAttackState(animator, expected, stateName)) yield break;
            yield return null;
        }
    }

    private static bool TryReadAttackState(Animator animator, int expected, string stateName)
    {
        var current = animator.GetCurrentAnimatorStateInfo(0);
        if (current.shortNameHash == expected)
        {
            CaptureAttackState(animator, current, stateName, "current");
            return true;
        }

        if (animator.IsInTransition(0))
        {
            var next = animator.GetNextAnimatorStateInfo(0);
            if (next.shortNameHash == expected)
            {
                CaptureAttackState(animator, next, stateName, "next");
                return true;
            }
        }

        _attackFallbackHash = current.shortNameHash;
        _attackSwingActive = _swingAnimator != null && _swingAnimator.IsSwingStateActive();
        _attackSwingFloat = ReadSwingSpeedFloat(animator);
        return false;
    }

    private static void CaptureAttackState(Animator animator, AnimatorStateInfo info, string stateName, string read)
    {
        _attackSpeed = info.speedMultiplier;
        _attackStateRead = read;
        _attackStateName = "layer0:" + stateName + ":" + read;
        _attackSwingActive = _swingAnimator != null && _swingAnimator.IsSwingStateActive();
        _attackSwingFloat = ReadSwingSpeedFloat(animator);
    }

    // ── Events ────────────────────────────────────────────────────────────────────────────────

    private static void OnWindup(CombatAttackWindupEvent e)
    {
        if (!_captureWindup || e.Attacker != _player) return;
        _captureWindup = false;
        _windupTime = Time.time;
        _windupSeconds = e.SwingSeconds;
        _windupSpeed = e.SwingSpeed;
        _windupHitAt = e.HitAtSeconds;
        _windupStyle = e.AttackStyle;
    }

    private static void OnResolved(CombatTickResolvedEvent e)
    {
        if (_recordingMeleeHits && e.Attacker == _player)
        {
            RecordRifleMeleeRoute(e);
            RecordRifleMeleeHit(e);
        }
        if (_meleeHitPending && e.Attacker == _player)
        {
            _meleeHitPending = false;
            if (e.DidHit) _meleeHits++;
        }
        if (!_hitPending || e.Attacker != _player) return;
        _hitPending = false;
        _hitSeen = true;
        _hitTime = Time.time;
    }

    /// <summary>Clears the evidence and marks the start the note's "seconds since" is measured from.</summary>
    private static void BeginRifleWindow()
    {
        _rifleMeleeRoutes.Clear();
        _rifleWindowStart = Time.time;
        _rifleEncounterDuringWindow = false;
        PollRifleEncounter();
    }

    /// <summary>
    ///     Reads the public encounter API <see cref="CombatEncounterManager.IsUnitInEncounter" /> so the
    ///     row can say whether a manager-owned swing could have occurred in the window.
    /// </summary>
    private static void PollRifleEncounter()
    {
        if (_manager != null && _manager.IsUnitInEncounter(_player)) _rifleEncounterDuringWindow = true;
    }

    /// <summary>
    ///     Records one melee-route resolution where the player was the attacker. Deliberately unfiltered:
    ///     a miss or a zero-damage event is still the swing the note is meant to expose.
    /// </summary>
    private static void RecordRifleMeleeRoute(CombatTickResolvedEvent e)
    {
        if (_rifleMeleeRoutes.Count >= MeleeRouteLimit) return;
        var rightHand = _equipment != null ? _equipment.GetEquippedItem(EquipmentSlot.RightHand) : null;
        var weapon = _weapon != null ? _weapon.EquippedWeapon : null;
        _rifleMeleeRoutes.Add(new MeleeRouteEvent
        {
            Seconds = Time.time - _rifleWindowStart,
            Style = e.AttackStyle,
            DidHit = e.DidHit,
            IsGraze = e.IsGraze,
            Damage = e.Damage,
            Defender = e.Defender != null ? e.Defender.name : "<none>",
            DefenderDead = e.Defender != null && e.Defender.Health != null && e.Defender.Health.IsDead,
            RightHand = rightHand != null ? rightHand.name : "<none>",
            WeaponId = weapon != null ? weapon.weaponId : "<none>"
        });
    }

    /// <summary>The rifle row's note: Strength paid, encounter state and the captured swings.</summary>
    private static string RifleNote(float dStrength)
    {
        var note = new StringBuilder();
        note.Append("dStrength=").Append(F(dStrength)).Append(" encounterDuringWindow=")
            .Append(Bool(_rifleEncounterDuringWindow)).Append(" meleeRoutes=").Append(_rifleMeleeRoutes.Count);
        if (_rifleMeleeRoutes.Count == 0)
        {
            note.Append(" no melee-route hits");
            return note.ToString();
        }
        for (var i = 0; i < _rifleMeleeRoutes.Count; i++)
        {
            var route = _rifleMeleeRoutes[i];
            note.Append(" #").Append(i + 1).Append(" @").Append(F(route.Seconds)).Append("s style=")
                .Append(route.Style).Append(" hit=").Append(Bool(route.DidHit)).Append(" graze=")
                .Append(Bool(route.IsGraze)).Append(" dmg=").Append(F(route.Damage)).Append(" defender=")
                .Append(route.Defender).Append(" dead=").Append(Bool(route.DefenderDead)).Append(" hand=")
                .Append(route.RightHand).Append(" weaponId=").Append(route.WeaponId);
        }
        return note.ToString();
    }

    /// <summary>
    ///     Mirrors the amounts <c>CombatEncounterManager.AwardMeleeXp</c> would pay for one resolved event:
    ///     the base award comes from <see cref="MeleeXpAwards" />, scaled by the per-target ring in
    ///     <c>TargetXpFalloff</c> (Assets/01_Game/00_Framework/Core/Skills/TargetXpFalloff.cs:18), plus
    ///     the flat kill award. The sum is an UPPER BOUND: only hits that dealt damage AND reach
    ///     AwardMeleeXp pay it, and a hit whose defender was already dead is published but pays nothing.
    /// </summary>
    private static void RecordRifleMeleeHit(CombatTickResolvedEvent e)
    {
        if ((!e.DidHit && !e.IsGraze) || e.Damage <= 0f) return;
        var outcome = e.IsGraze ? MeleeOutcome.Graze : MeleeOutcome.Hit;
        var targetId = e.Defender != null ? e.Defender.GetInstanceID() : 0;
        _rifleMeleeHitsByTarget.TryGetValue(targetId, out var priorHits);
        _rifleMeleeHitsByTarget[targetId] = priorHits + 1;

        var multiplier = priorHits < _meleeFalloffMultipliers.Length ? _meleeFalloffMultipliers[priorHits] : 0f;
        var killed = e.Defender != null && e.Defender.Health != null && e.Defender.Health.IsDead;
        _rifleMeleeXpUpperBound += MeleeXpAwards.MeleeXp(outcome, false) * multiplier;
        if (killed) _rifleMeleeXpUpperBound += MeleeXpAwards.MeleeXpOnKill;
        _rifleMeleeHits++;
    }

    private static void OnWeaponHit(WeaponHitEvent e)
    {
        if (!_recordingWeaponHits || e.Shooter != _player || e.Victim == null) return;
        if (e.Victim.GetComponentInParent<ZombieController>() == null) return;
        _weaponHits++;
    }

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type != LogType.Exception) return;
        _exceptionCount++;
        if (Exceptions.Count < 5) Exceptions.Add(condition);
    }
}
