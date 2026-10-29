// PerceptionService — line of sight: one budgeted ray per observer-target pair and the collider cache that
// makes the per-hit "is this a Unit, a door or an occluder?" lookup cheap (cached by collider instance id,
// cleared per scene).
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        /// <summary>1 when the eye-to-eye segment is clear, 0 when a solid or closed door leaf crosses it.</summary>
        private float SightTransmission(Vector3 observerPosition, Vector3 targetPosition)
        {
            var origin = observerPosition + Vector3.up * _eyeHeight;
            var target = targetPosition + Vector3.up * _eyeHeight;
            var delta = target - origin;
            var distance = delta.magnitude;
            if (distance <= 0.01f) return 1f;

            var hitCount = Physics.RaycastNonAlloc(
                origin,
                delta / distance,
                _sightHits,
                distance,
                _occlusionMask,
                QueryTriggerInteraction.Ignore);

            var blockerCount = CollectBlockers(_sightHits, hitCount, _sightBlockers, _sightBlockerFactors, true);
            return PerceptionOcclusionRules.SightTransmission(_sightBlockers, _sightBlockerFactors, blockerCount, Tuning);
        }

        /// <summary>
        /// Copies the distinct, non-Unit blocker kinds of a hit buffer into <paramref name="destination" />, with
        /// the occluder factor for the requested sense in <paramref name="factors" /> (1 for every other kind).
        /// </summary>
        private int CollectBlockers(
            RaycastHit[] hits,
            int hitCount,
            PerceptionBlockerKind[] destination,
            float[] factors,
            bool forSight)
        {
            _distinctColliderIds.Clear();

            var written = 0;
            for (var i = 0; i < hitCount && written < destination.Length; i++)
            {
                var collider = hits[i].collider;
                if (collider == null) continue;

                var kind = ClassifyBlocker(collider, forSight, out var factor);
                if (kind == PerceptionBlockerKind.Unit) continue;
                if (!_distinctColliderIds.Add(collider.GetInstanceID())) continue;

                destination[written] = kind;
                factors[written] = factor;
                written++;
            }

            return written;
        }

        private PerceptionBlockerKind ClassifyBlocker(Collider collider, bool forSight, out float factor)
        {
            factor = 1f;
            var instanceId = collider.GetInstanceID();

            if (!_colliderUnits.TryGetValue(instanceId, out var unit))
            {
                unit = collider.GetComponentInParent<Unit>();
                _colliderUnits[instanceId] = unit;
            }

            if (unit != null) return PerceptionBlockerKind.Unit;

            if (!_colliderDoors.TryGetValue(instanceId, out var door))
            {
                door = collider.GetComponentInParent<DoorController>();
                _colliderDoors[instanceId] = door;
            }

            if (door != null) return door.IsOpen ? PerceptionBlockerKind.DoorOpen : PerceptionBlockerKind.DoorClosed;

            if (!_colliderOccluders.TryGetValue(instanceId, out var occluder))
            {
                occluder = collider.GetComponentInParent<IPerceptionOccluder>();
                _colliderOccluders[instanceId] = occluder;
            }

            if (occluder == null) return PerceptionBlockerKind.Solid;

            factor = OccluderFactor(occluder, forSight);
            return PerceptionBlockerKind.Occluder;
        }

        private static float OccluderFactor(IPerceptionOccluder occluder, bool forSight)
        {
            if (occluder.IsOpen) return 1f;

            var value = forSight ? occluder.SightTransmission01 : occluder.SoundTransmission01;
            if (value <= 0f) return 0f;
            return value >= 1f ? 1f : value;
        }
    }
}
