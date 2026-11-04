// KoFlowProbe.Zombie.cs - limit 13: one real zombie spawned by the game's own p6 spawn path next to a
// KO'd person, then a second one next to the SAME person once it is tied. The probe never injects a
// chase target: perception, chase and the attack are the zombie's own. It records the states actually
// observed, every damage tick that lands on the subject, and the seconds from spawn to first damage.
//
// Bounded wait derivation (stated, not guessed):
//   ZombieController.aiTickInterval = 0.4 s        (ZombieController.cs:25) - first Chase decision
//   ZombieStateMachine.attackRange  = 1.0 m         (ZombieStateMachine.cs:29) - spawn at 0.8 m, no travel
//   longest catalogued swing        = 2.3333335 s   (CombatSwingCatalog.Melee.cs:17) - windup + hit
//   => 3 AI ticks + one full swing = 3.533 s code bound; 10 s is ~2.8x it, and two phases fit in 190 s.
// The subject is healed below 60% so the zombie cannot kill it before the tie phase and the later
// scenarios that borrow it; every heal is counted, never hidden.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.AI;
using Zombera.AI;
using Zombera.AI.Perception;
using Zombera.Characters;
using Zombera.Combat;

public static partial class KoFlowProbe
{
    private const float ZombieSpawnOffsetMeters = 0.8f;
    private const float ZombieFirstAttackWaitSeconds = 10f;
    private const float ZombieHealBelowFraction = 0.6f;
    private const float ZombieClearSubjectMeters = 4f;

    private sealed class ZombiePhase
    {
        public string Label = string.Empty;
        public bool Spawned;
        public string SpawnApi = "(none)";
        public float SecondsToFirstAttack = -1f;
        public int DamageEvents;
        public bool TargetInjected;
        public bool SubjectAliveAtEnd;
        public string Subject;
        public string Error = string.Empty;
        public float SpawnDistanceToSubject = -1f;
        public string NearestOtherEnemy = "<none>";
        public float NearestOtherEnemyDistance = -1f;
        public bool NearerOtherEnemy;
        public string Placement = "notMoved";
        public int UnitTiedAtStart;
        public int UnitFreedAtStart;
        public readonly List<string> States = new List<string>(8);
        public readonly List<string> Damage = new List<string>(8);
        // Every resolved swing this zombie took, INCLUDING a 0-damage (blocked/positioning) hit and a hit
        // on a unit other than the watched subject. Without this, "0 damage" cannot tell no swing from a
        // blocked swing from a swing on a different target.
        public readonly List<string> Resolved = new List<string>(12);
        // 1c: the CAUSE, measured. One row at spawn and at every state change: the zombie's perception state
        // and raw awareness VALUE for the subject, and the identity of the chase target at that instant.
        // Stored here, not in Events, so the 24-entry Events cap can never drop a row.
        public readonly List<string> Sight = new List<string>(16);
    }

    private static ZombiePhase _zombieFall, _zombieTie, _zombieCurrent;
    private static ZombieController _zombieControllerA, _zombieControllerB;
    private static Unit _zombieSubject;
    private static int _zombieHeals;
    private static float _zombieSpawnedAt;
    private static string _zombieStage = "none";

    /// <summary>Phase 1 entry (after the kill scenario): KO this scenario's own subject, spawn zombie A.</summary>
    private static void BeginZombieKoPhase()
    {
        _phase = "zombie_ko";
        _next = Time.time + HoverSeconds;
        _zombieFall = new ZombiePhase { Label = "zombie-near-ko", UnitTiedAtStart = _unitTied, UnitFreedAtStart = _unitFreed };
        _zombieCurrent = _zombieFall;
        if (!EnsureScenarioSubject(ref _zombieSubject, "scenario5 zombie"))
        {
            _zombieFall.Error = "no fourth world-spawned human for the zombie scenario (pool exhausted)";
            Gaps.Add("scenario5 zombie: " + _zombieFall.Error);
            return;
        }
        _zombieFall.Subject = NameOf(_zombieSubject);
        // Limit 2: place the subject clear of every other live unit BEFORE the KO, by the game's normal
        // agent warp. Otherwise the 0.8 m spawn can be nearer a neighbour on the 1.8 m subject grid and
        // the zombie (which picks the nearest enemy) attacks that neighbour instead.
        PlaceSubjectClear(_zombieSubject, _zombieFall);
        if (!KnockOutSubject(_zombieSubject))
        {
            _zombieFall.Error = "TryResolveMeleeTakedown did not put the zombie subject out";
            Gaps.Add("scenario5 zombie: " + _zombieFall.Error);
            return;
        }
        SpawnZombieFor(_zombieFall, _zombieSubject, out _zombieControllerA);
        _zombieSpawnedAt = Time.time;
        RecordZombieSight(_zombieFall, _zombieControllerA, "spawn");
        _zombieStage = "ko-wait";
    }

    /// <summary>Phase 1 wait: sample states, wait for the first damage or the stated bound, then tie.</summary>
    private static void TickZombieKoPhase()
    {
        if (_zombieFall == null) { FinishZombieKoPhase(); return; }
        if (!_zombieFall.Spawned) { FinishZombieKoPhase(); return; }
        TickZombieWait(_zombieFall, _zombieControllerA);
        if (_zombieFall.SecondsToFirstAttack < 0f && Time.time - _zombieSpawnedAt < ZombieFirstAttackWaitSeconds) return;
        if (_zombieFall.SecondsToFirstAttack >= 0f &&
            Time.time - _zombieSpawnedAt < _zombieFall.SecondsToFirstAttack + 1.5f) return;
        if (_zombieFall.SecondsToFirstAttack < 0f)
        {
            _zombieFall.Error = "no damage inside the derived " + F(ZombieFirstAttackWaitSeconds) + " s bound";
            Gaps.Add("scenario5 zombie: " + _zombieFall.Error + "; states=" + string.Join(",", _zombieFall.States.ToArray()));
        }
        FinishZombieKoPhase();
    }

    private static void FinishZombieKoPhase()
    {
        _zombieFall.SubjectAliveAtEnd = _zombieSubject != null && _zombieSubject.IsAlive;
        ReleaseZombieA();
        _phase = "zombie_tie";
        _next = Time.time + HoverSeconds;
        BeginZombieTiePhase();
    }

    /// <summary>Phase 2: tie the same subject (it is still out) and spawn a fresh zombie beside it.</summary>
    private static void BeginZombieTiePhase()
    {
        _zombieTie = new ZombiePhase { Label = "zombie-near-tied", UnitTiedAtStart = _unitTied, UnitFreedAtStart = _unitFreed };
        _zombieCurrent = _zombieTie;
        if (_zombieSubject == null || !_zombieSubject.IsAlive)
        {
            _zombieTie.Error = "phase 1 subject did not survive to the tie phase";
            Gaps.Add("scenario5 zombie: " + _zombieTie.Error);
            return;
        }
        _zombieTie.Subject = NameOf(_zombieSubject);
        PlaceSubjectClear(_zombieSubject, _zombieTie);
        // Limit 5: a tie is on an unconscious person. Phase 1 should have left it out; ask the real
        // takedown again if it did not, so TryTie is never called on a conscious unit (which threw).
        if (!KnockOutSubject(_zombieSubject))
        {
            _zombieTie.Error = "the zombie subject is not out; TryResolveMeleeTakedown did not put it out for the tie";
            Gaps.Add("scenario5 zombie: " + _zombieTie.Error);
            return;
        }
        var restraint = GetRestraint(_zombieSubject);
        var tied = InvokeBool(restraint, "TryTie", _player);
        Events.Add("zombie tie applied=" + Bool(tied) + " isTied=" + Bool(GetBool(restraint, "IsTied")));
        if (!tied)
        {
            _zombieTie.Error = "UnitRestraint.TryTie refused the zombie subject";
            Gaps.Add("scenario5 zombie: " + _zombieTie.Error);
            return;
        }
        SpawnZombieFor(_zombieTie, _zombieSubject, out _zombieControllerB);
        _zombieSpawnedAt = Time.time;
        RecordZombieSight(_zombieTie, _zombieControllerB, "spawn");
        _zombieStage = "tie-wait";
    }

    private static void TickZombieTiePhase()
    {
        if (_zombieTie == null) { FinishZombieTiePhase(); return; }
        if (!_zombieTie.Spawned) { FinishZombieTiePhase(); return; }
        TickZombieWait(_zombieTie, _zombieControllerB);
        if (_zombieTie.SecondsToFirstAttack < 0f && Time.time - _zombieSpawnedAt < ZombieFirstAttackWaitSeconds) return;
        if (_zombieTie.SecondsToFirstAttack >= 0f &&
            Time.time - _zombieSpawnedAt < _zombieTie.SecondsToFirstAttack + 1.5f) return;
        if (_zombieTie.SecondsToFirstAttack < 0f)
        {
            _zombieTie.Error = "no damage inside the derived " + F(ZombieFirstAttackWaitSeconds) + " s bound";
            Gaps.Add("scenario5 zombie: " + _zombieTie.Error + "; states=" + string.Join(",", _zombieTie.States.ToArray()));
        }
        FinishZombieTiePhase();
    }

    /// <summary>Per-tick observation shared by both phases; never a target injection.</summary>
    private static void TickZombieWait(ZombiePhase phase, ZombieController controller)
    {
        SampleZombieStates(phase, controller);
        KeepZombieSubjectAlive();
    }

    private static void FinishZombieTiePhase()
    {
        _zombieTie.SubjectAliveAtEnd = _zombieSubject != null && _zombieSubject.IsAlive;
        ReleaseZombieB();
        _zombieCurrent = null;
        _zombieStage = "done";
        _phase = "panel";
        _next = Time.time + HoverSeconds;
        BeginPanelScenario();
    }

    /// <summary>
    ///     Moves the subject to a point at least <see cref="ZombieClearSubjectMeters" /> from every other
    ///     live unit, through the game's normal agent warp. The zombie then spawns 0.8 m away and is the
    ///     nearest enemy by construction; a nearer other enemy is a named fail at spawn.
    /// </summary>
    private static void PlaceSubjectClear(Unit subject, ZombiePhase phase)
    {
        if (subject == null) return;

        var agent = subject.GetComponent<NavMeshAgent>();
        var origin = subject.transform.position;
        var best = origin;
        var bestClearance = ClearanceAt(origin, subject);
        for (var ring = ZombieClearSubjectMeters; ring <= 20f && bestClearance < ZombieClearSubjectMeters; ring += 2f)
        {
            for (var step = 0; step < 12; step++)
            {
                var angle = step * Mathf.PI * 2f / 12f;
                var candidate = origin + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ring;
                if (!NavMesh.SamplePosition(candidate, out var hit, 2f, NavMesh.AllAreas)) continue;
                var clearance = ClearanceAt(hit.position, subject);
                if (clearance <= bestClearance) continue;
                best = hit.position;
                bestClearance = clearance;
            }
        }

        if (bestClearance < ZombieClearSubjectMeters)
        {
            phase.Error = "no point at least " + F(ZombieClearSubjectMeters) +
                          " m from every other live unit (best " + F(bestClearance) + " m)";
            Gaps.Add("scenario5 zombie (" + phase.Label + "): " + phase.Error);
            return;
        }

        var moved = Vector3.Distance(origin, best);
        var warped = agent != null && agent.enabled;
        if (warped) agent.Warp(best);
        else subject.transform.position = best;
        if (!warped) Gaps.Add("scenario5 zombie (" + phase.Label + "): no enabled NavMeshAgent; moved by transform");

        phase.Placement = "moved=" + F(moved) + " m; clearance=" + F(bestClearance) + " m; api=" +
                          (warped ? "NavMeshAgent.Warp" : "Transform.position");
        Events.Add(phase.Label + " placement: " + phase.Placement);
    }

    private static float ClearanceAt(Vector3 point, Unit subject)
    {
        var all = UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsSortMode.None);
        var nearest = float.MaxValue;
        for (var i = 0; i < all.Length; i++)
        {
            var other = all[i];
            if (other == null || !other.IsAlive || other == subject) continue;
            var distance = Vector3.Distance(point, other.transform.position);
            if (distance < nearest) nearest = distance;
        }

        return nearest;
    }

    private static Unit NearestOtherLiveUnit(Unit a, Unit b, out float distance)
    {
        var all = UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsSortMode.None);
        Unit nearest = null;
        distance = float.MaxValue;
        for (var i = 0; i < all.Length; i++)
        {
            var other = all[i];
            if (other == null || !other.IsAlive || other == a || other == b) continue;
            var d = Vector3.Distance(other.transform.position, a.transform.position);
            if (d < distance) { distance = d; nearest = other; }
        }

        return nearest;
    }

    /// <summary>The game's own p6 spawn path: ZombieManager wave first, ZombieSpawner as the fallback.</summary>
    private static void SpawnZombieFor(ZombiePhase phase, Unit subject, out ZombieController controller)
    {
        controller = null;
        var manager = ZombieManager.Instance != null
            ? ZombieManager.Instance
            : UnityEngine.Object.FindFirstObjectByType<ZombieManager>();
        if (manager == null)
        {
            phase.Error = "no ZombieManager in the loaded scene";
            Gaps.Add("scenario5 zombie: " + phase.Error);
            return;
        }
        if (!manager.IsInitialized) manager.Initialize();
        EnableOutbreak();
        var type = manager.ResolveAmbientZombieTypeForSpawn();
        var wanted = subject.transform.position + subject.transform.forward * ZombieSpawnOffsetMeters;
        if (!NavMesh.SamplePosition(wanted, out var hit, 2f, NavMesh.AllAreas)) hit.position = subject.transform.position;
        var spawned = new List<ZombieController>(1);
        manager.SpawnZombieWave(type, hit.position, 1, 0f, spawned);
        phase.SpawnApi = "ZombieManager.SpawnZombieWave(count=1, radius=0)";
        if (spawned.Count == 0)
        {
            var spawner = UnityEngine.Object.FindFirstObjectByType<ZombieSpawner>();
            if (spawner != null)
            {
                var one = spawner.SpawnZombie(type, hit.position);
                if (one != null) spawned.Add(one);
            }
            phase.SpawnApi += " + ZombieSpawner.SpawnZombie(fallback=" + spawned.Count + ")";
        }
        controller = spawned.Count > 0 ? spawned[0] : null;
        if (controller == null || controller.Unit == null || !controller.Unit.IsAlive)
        {
            phase.Error = "the spawn path returned no live zombie Unit";
            Gaps.Add("scenario5 zombie: " + phase.Error);
            return;
        }
        controller.enabled = true;
        controller.SetActive(true);
        phase.Spawned = true;
        phase.TargetInjected = false; // no SetChaseTarget / DirectToPosition call anywhere in this file
        var zombiePosition = controller.Unit.transform.position;
        phase.SpawnDistanceToSubject = Vector3.Distance(zombiePosition, subject.transform.position);
        var nearestOther = NearestOtherLiveUnit(subject, controller.Unit, out var nearestOtherDistance);
        phase.NearestOtherEnemy = nearestOther != null ? nearestOther.name : "<none>";
        phase.NearestOtherEnemyDistance = nearestOther != null ? nearestOtherDistance : -1f;
        phase.NearerOtherEnemy = nearestOther != null && nearestOtherDistance <= phase.SpawnDistanceToSubject;
        if (phase.NearerOtherEnemy)
        {
            phase.Error = "a different live unit is nearer at spawn: " + nearestOther.name +
                          " at " + F(nearestOtherDistance) + " m vs subject " + F(phase.SpawnDistanceToSubject) + " m";
            Gaps.Add("scenario5 zombie (" + phase.Label + "): " + phase.Error);
        }
        Events.Add(phase.Label + " spawned at dist=" + F(phase.SpawnDistanceToSubject) +
                   " nearestOther=" + phase.NearestOtherEnemy + "@" + F(phase.NearestOtherEnemyDistance) +
                   " api=" + phase.SpawnApi);
    }

    private static void SampleZombieStates(ZombiePhase phase, ZombieController controller)
    {
        if (phase == null || controller == null || controller.StateMachine == null) return;
        var state = controller.StateMachine.CurrentState.ToString();
        if (phase.States.Contains(state)) return;
        phase.States.Add(state);
        RecordZombieSight(phase, controller, "state=" + state);
        if (Events.Count < 24) Events.Add(phase.Label + " state=" + state + " t=" + F(Time.time - _zombieSpawnedAt));
    }

    /// <summary>
    ///     1c: measures the cause instead of deriving it. <c>StateOf</c> and the raw awareness meter value for the
    ///     watched subject, plus the chase target's identity, at spawn and at every state change. Uncapped.
    /// </summary>
    private static void RecordZombieSight(ZombiePhase phase, ZombieController controller, string at)
    {
        if (phase == null) return;
        var perception = PerceptionService.Instance;
        var zombie = controller != null ? controller.Unit : null;
        var prefix = at + " t=" + F(Time.time - _zombieSpawnedAt);
        if (perception == null || zombie == null)
        {
            phase.Sight.Add(prefix + " perception=" + (perception == null ? "absent" : "present") +
                            " zombie=" + (zombie == null ? "absent" : "present"));
            return;
        }

        var state = perception.StateOf(zombie, _zombieSubject);
        var observerId = perception.ObserverIdOf(controller);
        var targetId = _zombieSubject != null ? _zombieSubject.gameObject.GetInstanceID() : 0;
        var value = -1f;
        if (perception.Awareness != null)
        {
            var index = perception.Awareness.Find(observerId, targetId);
            if (index >= 0) value = perception.Awareness.At(index).Value;
        }

        var chase = controller.StateMachine != null ? GetInstance(controller.StateMachine, "_chaseTarget") as Unit : null;
        phase.Sight.Add(prefix + " stateOf=" + state + " awareness=" + F(value) +
                        " chase=" + NameOf(chase) + " chaseIsSubject=" + Bool(chase != null && chase == _zombieSubject));
    }

    /// <summary>Test-only: keeps the zombie subject above 60%; counted. A death here would void the phases.</summary>
    private static void KeepZombieSubjectAlive()
    {
        if (_zombieSubject == null || _zombieSubject.Health == null) return;
        var max = Mathf.Max(1f, _zombieSubject.Health.MaxHealth);
        if (_zombieSubject.Health.IsDead) return;
        if (_zombieSubject.Health.CurrentHealth / max >= ZombieHealBelowFraction) return;
        _zombieSubject.Health.ResetHealthToMax();
        _zombieHeals++;
        _heals++;
    }

    private static void ReleaseZombieA()
    {
        if (_zombieControllerA == null) return;
        DestroyZombie(_zombieControllerA);
        _zombieControllerA = null;
    }

    private static void ReleaseZombieB()
    {
        if (_zombieControllerB == null) return;
        DestroyZombie(_zombieControllerB);
        _zombieControllerB = null;
    }

    private static void ReleaseZombies()
    {
        ReleaseZombieA();
        ReleaseZombieB();
        _zombieCurrent = null;
    }

    private static void DestroyZombie(ZombieController controller)
    {
        if (controller == null) return;
        if (controller.Unit != null) UnityEngine.Object.Destroy(controller.Unit.gameObject);
        else UnityEngine.Object.Destroy(controller.gameObject);
    }

    private static Unit ZombieUnitA() => _zombieControllerA != null ? _zombieControllerA.Unit : null;
    private static Unit ZombieUnitB() => _zombieControllerB != null ? _zombieControllerB.Unit : null;

    /// <summary>CombatTickResolvedEvent: one damage event per swing that actually landed on the subject.</summary>
    private static void OnZombieDamage(CombatTickResolvedEvent e)
    {
        var phase = _zombieCurrent;
        if (phase == null || !phase.Spawned) return;
        var zombie = _zombieStage == "ko-wait" ? ZombieUnitA() : ZombieUnitB();
        if (zombie == null || e.Attacker != zombie) return;
        if (phase.Resolved.Count < 12)
            phase.Resolved.Add("t=" + F(Time.time - _zombieSpawnedAt) + " defender=" + NameOf(e.Defender) +
                               " watched=" + Bool(e.Defender == _zombieSubject) + " didHit=" + Bool(e.DidHit) +
                               " damage=" + F(e.Damage) + " style=" + e.AttackStyle);
        if (e.Defender != _zombieSubject) return;
        if (e.Damage <= 0f) return;
        phase.DamageEvents++;
        _zombieDamage++;
        if (phase.SecondsToFirstAttack < 0f)
            phase.SecondsToFirstAttack = Time.time - _zombieSpawnedAt;
        if (phase.Damage.Count < 12)
            phase.Damage.Add("t=" + F(Time.time - _zombieSpawnedAt) + " damage=" + F(e.Damage) +
                             " style=" + e.AttackStyle);
        if (Events.Count < 24)
            Events.Add(phase.Label + " damage=" + F(e.Damage) + " t=" + F(Time.time - _zombieSpawnedAt));
    }

    private static void ZombieJson(System.Text.StringBuilder json)
    {
        json.AppendLine("  \"zombie\": {");
        json.AppendLine("    \"waitSeconds\": " + F(ZombieFirstAttackWaitSeconds) + ",");
        json.AppendLine("    \"waitDerivation\": \"3 x aiTickInterval 0.4 s + longest swing 2.3333335 s = 3.533 s code bound; 10 s is ~2.8x\",");
        json.AppendLine("    \"targetInjected\": false,");
        json.AppendLine("    \"healsApplied\": " + _zombieHeals + ",");
        json.AppendLine("    \"subject\": \"" + Escape(_zombieSubject != null ? _zombieSubject.name : "<none>") + "\",");
        json.AppendLine("    \"phases\": [" + ZombiePhaseJson(_zombieFall) + ", " + ZombiePhaseJson(_zombieTie) + "]");
        json.AppendLine("  },");
    }

    private static string ZombiePhaseJson(ZombiePhase phase)
    {
        if (phase == null) return "null";
        var text = "{ \"label\": \"" + Escape(phase.Label) + "\", \"spawned\": " + Bool(phase.Spawned) +
                   ", \"spawnApi\": \"" + Escape(phase.SpawnApi) + "\", \"subject\": \"" + Escape(phase.Subject) +
                   "\", \"secondsToFirstAttack\": " + F(phase.SecondsToFirstAttack) +
                   ", \"damageEvents\": " + phase.DamageEvents +
                   ", \"unitTiedDelta\": " + (_unitTied - phase.UnitTiedAtStart) +
                   ", \"unitFreedDelta\": " + (_unitFreed - phase.UnitFreedAtStart) +
                   ", \"spawnDistanceToSubject\": " + F(phase.SpawnDistanceToSubject) +
                   ", \"nearestOtherEnemy\": \"" + Escape(phase.NearestOtherEnemy) + "\"" +
                   ", \"nearestOtherEnemyDistance\": " + F(phase.NearestOtherEnemyDistance) +
                   ", \"nearerOtherEnemy\": " + Bool(phase.NearerOtherEnemy) +
                   ", \"placement\": \"" + Escape(phase.Placement) + "\"" +
                   ", \"targetInjected\": " + Bool(phase.TargetInjected) +
                   ", \"subjectAliveAtEnd\": " + Bool(phase.SubjectAliveAtEnd) +
                   ", \"error\": \"" + Escape(phase.Error) + "\", \"statesSeen\": [";
        for (var i = 0; i < phase.States.Count; i++) text += (i > 0 ? ", " : "") + "\"" + Escape(phase.States[i]) + "\"";
        text += "], \"damage\": [";
        for (var i = 0; i < phase.Damage.Count; i++) text += (i > 0 ? ", " : "") + "\"" + Escape(phase.Damage[i]) + "\"";
        text += "], \"resolved\": [";
        for (var i = 0; i < phase.Resolved.Count; i++) text += (i > 0 ? ", " : "") + "\"" + Escape(phase.Resolved[i]) + "\"";
        text += "], \"sight\": [";
        for (var i = 0; i < phase.Sight.Count; i++) text += (i > 0 ? ", " : "") + "\"" + Escape(phase.Sight[i]) + "\"";
        return text + "] }";
    }
}
