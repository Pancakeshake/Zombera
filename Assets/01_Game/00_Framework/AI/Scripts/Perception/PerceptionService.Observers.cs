// PerceptionService — observer refresh and the budgeted sight pass (round-robin, one ray per due candidate).
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Factions;
using Zombera.Perception;
using Zombera.Systems;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private readonly List<ZombieController> _observers = new(64);
        private readonly HashSet<int> _observerIds = new();
        private readonly Dictionary<int, ObserverTrack> _observerTracks = new();
        private readonly Stack<ObserverTrack> _observerTrackPool = new();
        private readonly List<int> _staleObserverIds = new();
        private readonly List<Unit> _zombieTargets = new(32);
        private float _nextObserverRefreshAt;

        /// <summary>Per-observer scheduling clock; allocated once per observer, never per frame.</summary>
        private sealed class ObserverTrack
        {
            public float LastTurnAt;
            public float NextTurnAt;
        }

        private void RefreshObservers(float now)
        {
            if (now < _nextObserverRefreshAt) return;
            _nextObserverRefreshAt = now + Mathf.Max(0.1f, _observerRefreshSeconds);

            _observers.Clear();
            _observerIds.Clear();
            var zombies = RuntimeAiRegistry.Zombies;
            for (var i = 0; i < zombies.Count; i++)
            {
                var zombie = zombies[i];
                if (zombie == null || !zombie.isActiveAndEnabled || !zombie.IsActive) continue;

                var unit = zombie.Unit;
                if (unit == null || !unit.IsAlive) continue;

                _observers.Add(zombie);
                _observerIds.Add(ObserverIdOf(zombie));
            }

            PruneObserverTracks();
            RefreshZombieTargets();
        }

        // Zombie sight only wants non-zombie units. The grid query around a 500-zombie horde returned the
        // whole horde to every observer and then List.RemoveAt-filtered it, O(horde^2) per observer (O6 perf).
        // Membership refreshes with the observer list, so a new unit is seen at most one refresh late.
        private void RefreshZombieTargets()
        {
            _zombieTargets.Clear();
            var manager = UnitManager.Instance;
            if (manager == null) return;
            manager.GetAllActiveUnits(_zombieTargets);
            var kept = 0;
            for (var i = 0; i < _zombieTargets.Count; i++)
            {
                var unit = _zombieTargets[i];
                if (unit == null || unit.Role == UnitRole.Zombie) continue;
                _zombieTargets[kept++] = unit;
            }

            _zombieTargets.RemoveRange(kept, _zombieTargets.Count - kept);
        }

        /// <summary>Same filter as UnitManager.FindNearbyEnemies (3D radius, FactionManager hostility) over the cached targets.</summary>
        private void CollectZombieTargets(Unit observerUnit, float radius)
        {
            var origin = observerUnit.transform.position;
            var radiusSqr = radius * radius;
            for (var i = 0; i < _zombieTargets.Count; i++)
            {
                var target = _zombieTargets[i];
                if (target == null || target == observerUnit) continue;
                if ((target.transform.position - origin).sqrMagnitude > radiusSqr) continue;
                if (FactionManager.AreUnitsHostile(observerUnit, target)) _candidateBuffer.Add(target);
            }
        }

        private void PruneObserverTracks()
        {
            _staleObserverIds.Clear();
            foreach (var entry in _observerTracks)
            {
                if (!_observerIds.Contains(entry.Key)) _staleObserverIds.Add(entry.Key);
            }

            for (var i = 0; i < _staleObserverIds.Count; i++)
            {
                var id = _staleObserverIds[i];
                // A dead/disabled/pooled observer must not keep a stale Alerted row: WorstStateFor is global.
                Awareness.RemoveObserver(id);
                ReturnObserverTrack(id);
                _anonymousNoise.Remove(id);
            }
        }

        private ObserverTrack GetOrCreateTrack(int observerId)
        {
            if (_observerTracks.TryGetValue(observerId, out var track)) return track;

            track = RentObserverTrack();
            _observerTracks[observerId] = track;
            return track;
        }

        /// <summary>A warm observer slot comes from the pool; only the very first observers allocate.</summary>
        private ObserverTrack RentObserverTrack()
        {
            return _observerTrackPool.Count > 0 ? _observerTrackPool.Pop() : new ObserverTrack();
        }

        /// <summary>Drops one observer's track and recycles it for the next observer of either kind.</summary>
        private void ReturnObserverTrack(int observerId)
        {
            if (!_observerTracks.TryGetValue(observerId, out var track)) return;

            _observerTracks.Remove(observerId);
            RecycleObserverTrack(track);
        }

        /// <summary>World exit: every live track goes back to the pool instead of becoming garbage.</summary>
        private void ResetObserverTracks()
        {
            foreach (var track in _observerTracks.Values) RecycleObserverTrack(track);
            _observerTracks.Clear();
        }

        private void RecycleObserverTrack(ObserverTrack track)
        {
            if (track == null) return;

            track.LastTurnAt = 0f;
            track.NextTurnAt = 0f;
            _observerTrackPool.Push(track);
        }

        private void TickObservers(float now)
        {
            if (_observers.Count == 0) return;

            var budget = new PerceptionLinecastBudget(_maxLinecastsPerFrame);
            var visited = 0;
            while (visited < _observers.Count && !budget.IsExhausted)
            {
                var index = _roundRobin.Next(_observers.Count);
                visited++;
                if (index < 0) break;

                var zombie = _observers[index];
                if (zombie == null) continue;

                var observerId = ObserverIdOf(zombie);
                var track = GetOrCreateTrack(observerId);
                if (now < track.NextTurnAt) continue;

                var delta = now - track.LastTurnAt;
                if (delta < 0f) delta = 0f;
                var maxDelta = Mathf.Max(0.05f, _observerIntervalSeconds) * 2f;
                if (delta > maxDelta) delta = maxDelta;

                track.LastTurnAt = now;
                track.NextTurnAt = now + Mathf.Max(0.05f, _observerIntervalSeconds);

                ObserveZombie(zombie, observerId, delta, ref budget);
            }
        }

        private void ObserveZombie(
            ZombieController zombie,
            int observerId,
            float delta,
            ref PerceptionLinecastBudget budget)
        {
            var observerUnit = zombie.Unit;
            var manager = UnitManager.Instance;
            if (observerUnit == null || manager == null) return;

            var observerPosition = observerUnit.transform.position;
            var sense = new ObserverSense
            {
                Id = observerId,
                Position = ToPVec2(observerPosition),
                FacingYawDegrees = YawDegrees(observerUnit.transform.forward),
                SightRange = Mathf.Max(0.1f, WeatherSightRange(zombie.DetectionRange)),
                PerceptionMultiplier = ResolvePerceptionMultiplier(observerUnit.Stats),
                HearingMultiplier = 1f
            };

            _candidateBuffer.Clear();
            CollectZombieTargets(observerUnit, sense.SightRange);

            _seenTargetIds.Clear();
            for (var i = 0; i < _candidateBuffer.Count; i++)
            {
                var target = _candidateBuffer[i];
                if (target == null || target == observerUnit || !target.IsAlive) continue;

                var targetId = TargetIdOf(target);
                var targetPosition = target.transform.position;
                var exposure = BuildExposure(target);
                var visibility = ResolveVisibility(in sense, in exposure, observerPosition, targetPosition, ref budget);
                ApplySightTracked(observerId, targetId, visibility, exposure.Position, delta);
                _seenTargetIds.Add(targetId);
            }

            DecayUnseenPairs(observerId, delta);
        }

        private float ResolveVisibility(
            in ObserverSense sense,
            in TargetExposure exposure,
            Vector3 observerPosition,
            Vector3 targetPosition,
            ref PerceptionLinecastBudget budget)
        {
            // A target outside the cone (and outside proximity sense) cannot be seen even with a clear line,
            // so it must not spend one of the frame's rays.
            if (SightModel.ConeFactor(in sense, exposure.Position, 1f, Tuning) <= 0f) return 0f;

            // Over budget: keep the last computed visibility instead of dropping the pair or paying a ray.
            if (!budget.TryConsume()) return LastVisibilityOf(sense.Id, exposure.Id);

            var transmission = SightTransmission(observerPosition, targetPosition, ref budget);
            return ApplyWeatherFog(SightModel.Visibility(in sense, in exposure, transmission, Tuning));
        }

        private float LastVisibilityOf(int observerId, int targetId)
        {
            var index = Awareness.Find(observerId, targetId);
            return index < 0 ? 0f : Awareness.At(index).LastVisibility;
        }

        private void ApplySightTracked(
            int observerId,
            int targetId,
            float visibility,
            PVec2 targetPosition,
            float delta)
        {
            var before = Awareness.StateOf(observerId, targetId);
            Awareness.ApplySight(observerId, targetId, visibility, targetPosition, delta);
            RaiseIfStateChanged(observerId, targetId, before);
        }

        private void DecayUnseenPairs(int observerId, float delta)
        {
            // Walk only this observer's pairs: a full table scan per observer made the pass O(observers x pairs).
            for (int i = Awareness.FirstOfObserver(observerId), next; i >= 0; i = next)
            {
                next = Awareness.NextOfObserver(i);
                ref var pair = ref Awareness.At(i);
                if (_seenTargetIds.Contains(pair.TargetId)) continue;

                var targetId = pair.TargetId;
                var lastKnown = pair.LastKnown;
                ApplySightTracked(observerId, targetId, 0f, lastKnown, delta);
            }
        }

        /// <summary>Light is sampled per target at most once per refresh window: TryGetHouseAt is a registry scan.</summary>
        private void PrepareLightCache(float now)
        {
            if (now < _targetLightCacheExpiresAt) return;

            _targetLightCacheExpiresAt = now + Mathf.Max(0.1f, _observerRefreshSeconds);
            _targetLightCache.Clear();
        }

        private float SampleTargetLight(Unit target)
        {
            var targetId = TargetIdOf(target);
            if (_targetLightCache.TryGetValue(targetId, out var cached)) return cached;

            var sampled = SampleLight01(target.transform.position);
            _targetLightCache[targetId] = sampled;
            return sampled;
        }

        private TargetExposure BuildExposure(Unit target)
        {
            var stats = target.Stats;
            var position = target.transform.position;
            return new TargetExposure
            {
                Id = TargetIdOf(target),
                Position = ToPVec2(position),
                Posture = ToPerceptionPosture(stats),
                SpeedMps = HorizontalSpeed(target.Controller),
                StealthLevel = StealthLevel(stats),
                Light01 = SampleTargetLight(target)
            };
        }

        private static PerceptionPosture ToPerceptionPosture(UnitStats stats)
        {
            var posture = stats != null ? (int)stats.CurrentPosture : (int)PostureState.Upright;
            if (posture < (int)PerceptionPosture.Upright) return PerceptionPosture.Upright;
            if (posture > (int)PerceptionPosture.Crawling) return PerceptionPosture.Crawling;
            return (PerceptionPosture)posture;
        }

        private static float HorizontalSpeed(UnitController controller)
        {
            if (controller == null) return 0f;
            var velocity = controller.WorldVelocity;
            return new Vector2(velocity.x, velocity.z).magnitude;
        }

        private static int StealthLevel(UnitStats stats)
        {
            return stats != null ? stats.GetSkillLevel(UnitSkillType.Stealth) : UnitStats.MinSkillLevel;
        }

        private static float ResolvePerceptionMultiplier(UnitStats stats)
        {
            return stats != null ? stats.GetPerceptionDetectionMultiplier() : 1f;
        }
    }
}
