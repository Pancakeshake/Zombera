// PerceptionService — squad observers registered by Squad Jobs. A registered unit observes zombies and hostile
// units through the same sight path as humans, at High (0.25 s) or Low (1 s) priority, with a 4x distance LOD.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Factions;
using Zombera.Perception;
using Zombera.Systems;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        [Header("Squad observers")]
        [SerializeField] [Min(0)] private int _squadObserverCapacity = 32;
        [SerializeField] [Min(0f)] private float _observerLodDistance = 60f;
        [SerializeField] [Min(0.05f)] private float _squadObserverHighInterval = 0.25f;
        [SerializeField] [Min(0.1f)] private float _squadObserverLowInterval = 1f;
        [SerializeField] [Min(1)] private int _maxSquadLinecastsPerFrame = 16;

        private readonly List<Unit> _squadCandidateBuffer = new(16);
        private readonly PerceptionRoundRobin _squadRoundRobin = new();
        private SquadObserverEntry[] _squadObservers;
        private int _squadObserverCount;
        private bool _squadObserverFullLogged;

        /// <summary>
        ///     Registers (or re-configures) one squad observer. Idempotent per unit; a full table refuses a new unit
        ///     and logs once rather than growing or silently dropping it.
        /// </summary>
        public void RegisterObserver(Unit unit, ObserverPriority priority, float rangeMeters)
        {
            if (unit == null) return;
            if (_squadObservers == null) AllocateSquadObservers();

            var index = FindSquadObserver(unit);
            if (!ObserverSchedule.HasCapacity(index >= 0, _squadObserverCount, _squadObservers.Length))
            {
                if (_squadObserverFullLogged) return;
                _squadObserverFullLogged = true;
                Debug.LogWarning(
                    $"[PerceptionService] squad observer table full ({_squadObservers.Length}); '{unit.name}' is not observed.",
                    this);
                return;
            }

            if (index < 0)
            {
                index = ClaimSquadSlot();
                if (index < 0) return;
                _squadObserverCount++;
            }

            _squadObservers[index] = new SquadObserverEntry
            {
                Unit = unit,
                Priority = priority,
                Range = Mathf.Max(0.1f, rangeMeters),
                NextTurnAt = 0f,
                LastTurnAt = 0f,
                Occupied = true
            };
        }

        /// <summary>Unregisters a squad observer and drops its awareness rows. Unknown units are ignored.</summary>
        public void UnregisterObserver(Unit unit)
        {
            if (unit == null || _squadObservers == null) return;

            var index = FindSquadObserver(unit);
            if (index < 0) return;

            _squadObservers[index] = default;
            _squadObserverCount--;
            RemoveObserver(ObserverIdOf(unit));
        }

        /// <summary>Last-known point for an observer-target id pair. XZ is authoritative; Y is 0 for this overload.</summary>
        public bool TryGetLastKnown(int observerId, int targetUnitId, out Vector3 position)
        {
            position = Vector3.zero;
            if (Awareness == null) return false;
            if (!Awareness.TryGetLastKnown(observerId, targetUnitId, out var known)) return false;

            position = new Vector3(known.X, 0f, known.Z);
            return true;
        }

        private void AllocateSquadObservers()
        {
            _squadObservers = new SquadObserverEntry[Mathf.Max(0, _squadObserverCapacity)];
            _squadObserverCount = 0;
            _squadObserverFullLogged = false;
        }

        private void TickSquadObservers(float now)
        {
            if (_squadObservers == null || _squadObserverCount == 0) return;

            var budget = new PerceptionLinecastBudget(_maxSquadLinecastsPerFrame);
            var visited = 0;
            while (visited < _squadObservers.Length && !budget.IsExhausted)
            {
                var index = _squadRoundRobin.Next(_squadObservers.Length);
                visited++;
                if (index < 0) break;

                ObserveSquadSlot(index, now, ref budget);
            }
        }

        /// <summary>One round-robin slot: validate, advance its turn clock, then run the budgeted sight pass.</summary>
        private void ObserveSquadSlot(int index, float now, ref PerceptionLinecastBudget budget)
        {
            ref var entry = ref _squadObservers[index];
            if (!entry.Occupied || entry.Unit == null || !entry.Unit.IsAlive) return;
            if (now < entry.NextTurnAt) return;

            var interval = ResolveSquadInterval(in entry);
            var delta = now - entry.LastTurnAt;
            if (delta < 0f) delta = 0f;
            if (delta > interval * 2f) delta = interval * 2f;

            entry.LastTurnAt = now;
            entry.NextTurnAt = now + interval;

            ObserveSquadUnit(entry.Unit, entry.Range, delta, ref budget);
        }

        private float ResolveSquadInterval(in SquadObserverEntry entry)
        {
            var distanceSquared = DistanceSquaredToPlayerReference(entry.Unit.transform.position);
            var beyondLod = ObserverSchedule.IsBeyondLod(distanceSquared, _observerLodDistance);
            return ObserverSchedule.EffectiveInterval(
                entry.Priority, beyondLod, _squadObserverHighInterval, _squadObserverLowInterval);
        }

        private void ObserveSquadUnit(Unit observer, float range, float delta, ref PerceptionLinecastBudget budget)
        {
            var manager = UnitManager.Instance;
            if (manager == null) return;

            var observerId = ObserverIdOf(observer);
            var observerPosition = observer.transform.position;
            var sense = new ObserverSense
            {
                Id = observerId,
                Position = ToPVec2(observerPosition),
                FacingYawDegrees = YawDegrees(observer.transform.forward),
                SightRange = Mathf.Max(0.1f, WeatherSightRange(range)),
                PerceptionMultiplier = HumanPerceptionMultiplier(observer.Stats),
                HearingMultiplier = 1f
            };

            _squadCandidateBuffer.Clear();
            manager.FindNearbyUnits(observerPosition, sense.SightRange, _squadCandidateBuffer);
            _seenTargetIds.Clear();

            for (var i = 0; i < _squadCandidateBuffer.Count; i++)
            {
                var target = _squadCandidateBuffer[i];
                if (!IsSquadHostileTarget(observer, target)) continue;

                var targetId = TargetIdOf(target);
                if (_seenTargetIds.Contains(targetId)) continue;

                var exposure = BuildExposure(target);
                var visibility = ResolveVisibility(
                    in sense, in exposure, observerPosition, target.transform.position, ref budget);
                ApplySightTracked(observerId, targetId, visibility, exposure.Position, delta);
                _seenTargetIds.Add(targetId);
            }

            DecayUnseenPairs(observerId, delta);
        }

        private static bool IsSquadHostileTarget(Unit observer, Unit candidate)
        {
            if (candidate == null || candidate == observer || !candidate.IsAlive) return false;
            if (candidate.Role == UnitRole.Zombie) return true;
            return FactionManager.AreUnitsHostile(observer, candidate);
        }

        private float DistanceSquaredToPlayerReference(Vector3 position)
        {
            var reference = ResolvePlayerOrControlled();
            if (reference == null) return 0f;
            return (reference.transform.position - position).sqrMagnitude;
        }

        private int FindSquadObserver(Unit unit)
        {
            for (var i = 0; i < _squadObservers.Length; i++)
            {
                if (!_squadObservers[i].Occupied) continue;
                if (ReferenceEquals(_squadObservers[i].Unit, unit)) return i;
            }

            return -1;
        }

        private int ClaimSquadSlot()
        {
            for (var i = 0; i < _squadObservers.Length; i++)
            {
                if (!_squadObservers[i].Occupied) return i;
            }

            return -1;
        }

        private void ResetSquadObserverState()
        {
            if (_squadObservers != null)
            {
                for (var i = 0; i < _squadObservers.Length; i++) _squadObservers[i] = default;
            }

            _squadObserverCount = 0;
            _squadObserverFullLogged = false;
            _squadCandidateBuffer.Clear();
        }

        /// <summary>One registered squad observer. A struct array keeps registration allocation-free.</summary>
        private struct SquadObserverEntry
        {
            public Unit Unit;
            public ObserverPriority Priority;
            public float Range;
            public float NextTurnAt;
            public float LastTurnAt;
            public bool Occupied;
        }
    }
}
