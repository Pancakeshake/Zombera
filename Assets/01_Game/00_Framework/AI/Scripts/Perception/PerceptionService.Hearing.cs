// PerceptionService — hearing: NoiseEvent routing, the direct noise emitters the game lacked (footsteps and
// doors), wall transmission plus a budgeted NavMesh diffraction path, and the anonymous-noise memory.
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Characters.Vehicles;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.Perception;
using Zombera.Systems;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private void TrySubscribeNoise()
        {
            if (_noiseSubscribed) return;

            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            bus.Subscribe<NoiseEvent>(OnNoiseEvent);
            _noiseSubscribed = true;
        }

        private void UnsubscribeNoise()
        {
            if (!_noiseSubscribed) return;

            _noiseSubscribed = false;
            CoreEventBus.Instance?.Unsubscribe<NoiseEvent>(OnNoiseEvent);
        }

        private void OnNoiseEvent(NoiseEvent noiseEvent)
        {
            if (Tuning == null || !IsWorldState(CurrentGameState())) return;

            var kind = MapNoiseType(noiseEvent.NoiseType);
            var radius = noiseEvent.Radius > 0f ? noiseEvent.Radius : NoiseModel.DefaultRadius(kind, Tuning);
            DispatchNoise(noiseEvent.Position, radius, ResolveSourceUnit(noiseEvent.Source));
        }

        private void OnDoorChanged(int houseId, int doorIndex, bool open)
        {
            if (Tuning == null || !IsWorldState(CurrentGameState())) return;
            if (!HouseRegistry.TryGetHouse(houseId, out var house)) return;
            if (!TryResolveDoorCentre(house, doorIndex, out var centre)) return;

            DispatchNoise(centre, NoiseModel.DefaultRadius(NoiseKind.Door, Tuning), null);
        }

        private static bool TryResolveDoorCentre(HouseHandle house, int doorIndex, out Vector3 centre)
        {
            centre = Vector3.zero;
            var instance = house.Instance;
            if (instance == null) return false;

            if (doorIndex < 0) doorIndex = FindFrontDoorIndex(instance);
            return doorIndex >= 0 && instance.TryGetDoorWorld(doorIndex, out centre, out _);
        }

        private static int FindFrontDoorIndex(HouseInstance instance)
        {
            var plan = instance.Plan;
            if (plan?.doors == null || plan.doors.Length == 0) return -1;

            for (var i = 0; i < plan.doors.Length; i++)
            {
                if (plan.doors[i] != null && plan.doors[i].isFront) return i;
            }

            return 0;
        }

        private void TickFootsteps(float now)
        {
            if (now < _nextFootstepAt) return;
            _nextFootstepAt = now + Mathf.Max(0.05f, _footstepIntervalSeconds);

            var manager = UnitManager.Instance;
            if (manager == null) return;

            manager.GetAllActiveUnits(_footstepUnitBuffer);
            for (var i = 0; i < _footstepUnitBuffer.Count; i++)
            {
                var unit = _footstepUnitBuffer[i];
                if (!IsStealthMover(unit)) continue;
                // A seated driver makes engine noise, not footsteps.
                if (VehicleOccupancy.IsSeated(unit)) continue;

                var stats = unit.Stats;
                // Rain masks footsteps only: a shower shortens the radius, it never muffles other noises.
                var radius = WeatherFootstepRadius(NoiseModel.FootstepRadius(
                    ToPerceptionPosture(stats),
                    HorizontalSpeed(unit.Controller),
                    StealthLevel(stats),
                    Tuning));

                if (radius <= 0f) continue;
                DispatchNoise(unit.transform.position, radius, unit);
            }
        }

        private static bool IsStealthMover(Unit unit)
        {
            if (unit == null || !unit.IsAlive) return false;
            return unit.Role == UnitRole.Player || unit.Role == UnitRole.SquadMember;
        }

        /// <summary>Routes one noise to every zombie inside its audible radius, with occlusion and diffraction.</summary>
        private void DispatchNoise(Vector3 position, float radius, Unit sourceUnit)
        {
            // No hearing pass while paused: an event raised behind the pause menu must not spend sight/sound rays.
            if (radius <= 0f || Tuning == null || Time.timeScale <= 0f) return;

            var manager = UnitManager.Instance;
            if (manager == null) return;

            _hearingBuffer.Clear();
            manager.FindNearbyUnits(position, radius, _hearingBuffer);

            var noisePosition = ToPVec2(position);
            var targetId = sourceUnit != null ? TargetIdOf(sourceUnit) : AnonymousTargetId;

            for (var i = 0; i < _hearingBuffer.Count; i++)
            {
                var listener = _hearingBuffer[i];
                if (listener == null || !listener.IsAlive || listener.Role != UnitRole.Zombie) continue;

                var listenerPosition = listener.transform.position;
                var distance = Vector3.Distance(position, listenerPosition);
                var transmission = ResolveSoundTransmission(position, listenerPosition, distance);
                var received = NoiseModel.Received01(radius, distance, transmission, 1f);
                if (received <= 0f) continue;

                var observerId = ObserverIdOf(listener);
                ApplyNoiseTracked(observerId, targetId, received, noisePosition);
                if (targetId == AnonymousTargetId) StoreAnonymousNoise(observerId, position);
            }
        }

        private void ApplyNoiseTracked(int observerId, int targetId, float received01, PVec2 noisePosition)
        {
            var before = Awareness.StateOf(observerId, targetId);
            Awareness.ApplyNoise(observerId, targetId, received01, 1f, noisePosition);
            RaiseIfStateChanged(observerId, targetId, before);
        }

        private void StoreAnonymousNoise(int observerId, Vector3 position)
        {
            // GameTime, not wall time: a noise memory must not expire while the pause menu is open.
            var expiresAt = GameTime + Mathf.Max(0.5f, _anonymousNoiseMemorySeconds);
            _anonymousNoise[observerId] = new NoiseMemory(position, expiresAt);
        }

        /// <summary>Walls first; only a blocked line pays for the NavMesh detour, and the better value wins.</summary>
        private float ResolveSoundTransmission(Vector3 from, Vector3 to, float distance)
        {
            var straight = StraightSoundTransmission(from, to);
            if (straight >= 1f) return 1f;
            if (_noisePathBudget <= 0) return straight;

            _noisePathBudget--;
            var pathLength = SampleNavMeshPathLength(from, to);
            return PerceptionHearingRules.Combine(straight, distance, pathLength);
        }

        private float StraightSoundTransmission(Vector3 from, Vector3 to)
        {
            var origin = from + Vector3.up * _eyeHeight;
            var target = to + Vector3.up * _eyeHeight;
            var delta = target - origin;
            var distance = delta.magnitude;
            if (distance <= 0.01f) return 1f;

            var cast = PerceptionCast.Sound(_occlusionMask);
            var hitCount = Physics.RaycastNonAlloc(
                origin,
                delta / distance,
                _soundHits,
                distance,
                cast.Mask,
                cast.Triggers);

            var blockerCount = CollectBlockers(_soundHits, hitCount, _soundBlockers, _soundBlockerFactors, false);
            return PerceptionOcclusionRules.SoundTransmission(_soundBlockers, _soundBlockerFactors, blockerCount, Tuning);
        }

        private float SampleNavMeshPathLength(Vector3 from, Vector3 to)
        {
            if (_navMeshPath == null) return 0f;
            if (!NavMesh.SamplePosition(from, out var fromHit, 2f, NavMesh.AllAreas)) return 0f;
            if (!NavMesh.SamplePosition(to, out var toHit, 2f, NavMesh.AllAreas)) return 0f;
            if (!NavMesh.CalculatePath(fromHit.position, toHit.position, NavMesh.AllAreas, _navMeshPath)) return 0f;

            var cornerCount = _navMeshPath.GetCornersNonAlloc(_navCornerBuffer);
            if (cornerCount < 2) return 0f;

            var length = 0f;
            for (var i = 1; i < cornerCount; i++)
            {
                length += Vector3.Distance(_navCornerBuffer[i - 1], _navCornerBuffer[i]);
            }

            return length;
        }

        private static NoiseKind MapNoiseType(NoiseType noiseType)
        {
            switch (noiseType)
            {
                case NoiseType.Gunshot: return NoiseKind.Gunshot;
                case NoiseType.Explosion: return NoiseKind.Explosion;
                case NoiseType.Voice: return NoiseKind.Voice;
                case NoiseType.Engine: return NoiseKind.Engine;
                case NoiseType.Horn: return NoiseKind.Horn;
                // A crash is breaking glass and metal.
                case NoiseType.Crash: return NoiseKind.GlassBreak;
                default: return NoiseKind.Generic;
            }
        }

        private static Unit ResolveSourceUnit(GameObject source)
        {
            if (source == null) return null;

            var unit = source.GetComponent<Unit>();
            if (unit == null) unit = source.GetComponentInParent<Unit>();
            return unit != null && unit.IsAlive ? unit : null;
        }
    }
}
