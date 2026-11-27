// DeathTurnService.cs
// Runtime glue for the death-to-turn flow: subscribes to UnitDeathEvent, queues one PendingTurn per
// eligible corpse, and spawns a zombie when the seeded delay elapses. The queue and the rules are pure
// (TurnScheduler/TurnRules); this file owns the Unity lifecycle and the save seam.

#region


using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Data;
using Zombera.Sim;
using Zombera.Systems;


#endregion

namespace Zombera.AI.Turning
{
    /// <summary>
    ///     Anyone who dies turns 5-30 s later unless their head was destroyed. Pending turns survive a save
    ///     round-trip; a restored turn has no corpse and spawns at its saved position and yaw.
    /// </summary>
    public sealed partial class DeathTurnService : MonoBehaviour
    {
        private const int InitialCapacity = 64;

        [Header("Dependencies")]
        [SerializeField] private ZombieSpawner _spawner;
        [SerializeField] private ZombieType _turnedZombieType;

        [Header("Timing")]
        [Tooltip("Uniform delay range in seconds, seeded per dead unit.")]
        [SerializeField, Min(0f)] private float _minTurnDelaySeconds = 5f;
        [SerializeField, Min(0f)] private float _maxTurnDelaySeconds = 30f;
        [SerializeField] private bool _turnPlayerOnDeath;

        [Header("Runtime")]
        [Tooltip("Seconds between queue checks. The queue itself is allocation-free.")]
        [SerializeField, Min(0.01f)] private float _tickInterval = 0.25f;
        [Tooltip("0 derives one seed when the service is first enabled.")]
        [SerializeField] private int _sessionSeed;
        [SerializeField] private bool _logTurns;

        // Reused every tick: CollectDue appends here, so a quiet tick allocates nothing.
        private readonly List<PendingTurn> _dueTurns = new(InitialCapacity);
        private readonly TurnScheduler _scheduler = new(InitialCapacity);

        // The corpse each live pending turn came from. A restored (corpse-free) turn has no entry.
        private readonly Dictionary<string, GameObject> _corpses = new(InitialCapacity);
        private readonly HashSet<string> _corpseFreeTurns = new(InitialCapacity);

        private int _derivedSeed;
        private float _tickAccumulator;
        private bool _warnedMissingSpawner;

        private void OnEnable()
        {
            _tickAccumulator = 0f;
            CoreEventBus.Instance?.Subscribe<UnitDeathEvent>(OnUnitDeath);
        }

        private void Start()
        {
            // A runtime-added service is wired right after AddComponent (OnEnable runs first), so the
            // missing-spawner warning waits until Start instead of firing for a service that is fine.
            if (_spawner == null) WarnMissingSpawner();
        }

        private void OnDisable()
        {
            CoreEventBus.Instance?.Unsubscribe<UnitDeathEvent>(OnUnitDeath);
        }

        /// <summary>
        ///     Wires the spawner a runtime-added service must use. Idempotent; a later explicit wiring
        ///     replaces the previous one, which is how the manager forwards its resolved spawner.
        /// </summary>
        public void SetSpawner(ZombieSpawner spawner)
        {
            if (spawner == null || _spawner == spawner) return;

            _spawner = spawner;
            _warnedMissingSpawner = false;
        }

        private void Update()
        {
            if (_spawner == null) return;

            _tickAccumulator += Time.deltaTime;

            var interval = Mathf.Max(0.01f, _tickInterval);

            if (_tickAccumulator < interval) return;

            _tickAccumulator -= interval;
            if (_tickAccumulator < 0f) _tickAccumulator = 0f;

            Tick();
        }

        /// <summary>Queues the turn for one death. Filtering happens here, not in the tick.</summary>
        private void OnUnitDeath(UnitDeathEvent gameEvent)
        {
            if (_spawner == null)
            {
                WarnMissingSpawner();
                return;
            }

            if (!TurnRules.RoleTurns(gameEvent.Role, _turnPlayerOnDeath)) return;

            var corpse = gameEvent.UnitObject;
            if (corpse == null) return;

            var unitId = ResolveUnitId(gameEvent, corpse);
            if (string.IsNullOrEmpty(unitId)) return;

            var eligibility = corpse.GetComponent<TurnEligibility>();
            if (eligibility != null && !TurnRules.CanTurn(eligibility.HeadDestroyed, eligibility.AlreadyTurned))
                return;

            var delay = TurnRules.DelaySeconds(
                unitId, EnsureSessionSeed(), _minTurnDelaySeconds, _maxTurnDelaySeconds);

            var turn = new PendingTurn(
                unitId,
                Time.timeAsDouble + delay,
                corpse.transform.position.ToSim(),
                corpse.transform.eulerAngles.y,
                ResolveBodyHint(corpse),
                gameEvent.PersonId);

            if (!_scheduler.Schedule(turn)) return;

            _corpses[unitId] = corpse;
            _corpseFreeTurns.Remove(unitId);

            if (_logTurns) Debug.Log($"[DeathTurnService] '{unitId}' turns in {delay:0.0} s.", this);
        }

        private void Tick()
        {
            _dueTurns.Clear();

            // A turned body is still a zombie: before the outbreak opens, due turns stay pending and the corpse
            // keeps lying there, so they rise when the gate opens instead of being lost.
            if (!OutbreakGate.AllowsSpawning) return;

            if (_scheduler.CollectDue(Time.timeAsDouble, _dueTurns) == 0) return;

            for (var i = 0; i < _dueTurns.Count; i++) ProcessTurn(_dueTurns[i]);

            _dueTurns.Clear();
        }

        /// <summary>Appends every pending turn as a save payload; the scheduler owns the clock maths.</summary>
        public void CaptureSaveState(List<PendingTurnSave> output)
        {
            if (output == null) return;

            _scheduler.Snapshot(Time.timeAsDouble, output);
        }

        /// <summary>Replaces the pending queue from a save. Restored turns have no corpse to release.</summary>
        public void RestoreSaveState(IReadOnlyList<PendingTurnSave> saved)
        {
            _scheduler.Restore(Time.timeAsDouble, saved);

            _corpses.Clear();
            _corpseFreeTurns.Clear();
            if (saved == null) return;

            for (var i = 0; i < saved.Count; i++)
            {
                var save = saved[i];
                if (save == null || string.IsNullOrEmpty(save.unitId)) continue;

                _corpseFreeTurns.Add(save.unitId);
            }
        }

        private int EnsureSessionSeed()
        {
            if (_sessionSeed != 0) return _sessionSeed;

            if (_derivedSeed == 0)
            {
                _derivedSeed = System.Environment.TickCount;
                if (_derivedSeed == 0) _derivedSeed = 1;
            }

            return _derivedSeed;
        }

        private static string ResolveUnitId(UnitDeathEvent gameEvent, GameObject corpse)
        {
            if (!string.IsNullOrEmpty(gameEvent.UnitId)) return gameEvent.UnitId;

            var unit = corpse.GetComponent<Unit>();
            return unit != null ? unit.UnitId : null;
        }

        private static string ResolveBodyHint(GameObject corpse)
        {
            var baked = corpse.GetComponent<BakedBodyId>();
            return baked != null && !string.IsNullOrEmpty(baked.BodyId) ? baked.BodyId : string.Empty;
        }

        private void WarnMissingSpawner()
        {
            if (_warnedMissingSpawner) return;

            _warnedMissingSpawner = true;
            Debug.LogWarning("[DeathTurnService] No ZombieSpawner wired; death turns are disabled.", this);
        }
    }
}
