// PerceptionService — line of sight: one budgeted ray per observer-target pair, plus the collider cache that
// makes the per-hit "is this a Unit, a door or an occluder?" lookup cheap (keyed by collider instance id,
// cleared per scene).
//
// Sight portals are answered by POINT, not by collider: SightPortalRegistry holds the one active provider for
// both focused house chunks and proxy shells, in world space. So a solid hit is queried at hit.point and nothing
// here looks a portal set up on a parent transform or caches one per collider.
//
// RaycastNonAlloc reports at most one face per collider, and a wall has an entry and an exit face. When the
// forward pass found a portal-passed hit, one reversed ray (same mask/trigger rule, same per-frame budget)
// supplies the far face. The far face of the SAME collider is the same wall crossing and is skipped
// (SightPortalCombine.MaxWallThickness); a far face on a DIFFERENT wall is classified — window-in / wall-out
// blocks, window-in / window-out multiplies once per wall.
using System.Collections.Generic;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Perception;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private readonly HashSet<int> _sightPortalIds = new();
        private RaycastHit[] _portalHits;
        private int _sightHitCount;
        private int _sightPortalCrossings;
        private float _sightPortalFactor = 1f;

        /// <summary>1 when the eye-to-eye segment is clear, 0 when a solid or closed door leaf crosses it.</summary>
        private float SightTransmission(
            Vector3 observerPosition,
            Vector3 targetPosition,
            ref PerceptionLinecastBudget budget)
        {
            var origin = observerPosition + Vector3.up * _eyeHeight;
            var target = targetPosition + Vector3.up * _eyeHeight;
            var delta = target - origin;
            var distance = delta.magnitude;
            if (distance <= 0.01f) return 1f;

            var cast = PerceptionCast.Sight(_occlusionMask);
            var hitCount = Physics.RaycastNonAlloc(
                origin,
                delta / distance,
                _sightHits,
                distance,
                cast.Mask,
                cast.Triggers);

            _sightHitCount = hitCount;
            _sightPortalIds.Clear();
            _sightPortalCrossings = 0;
            _sightPortalFactor = 1f;
            var blockerCount = CollectBlockers(_sightHits, hitCount, _sightBlockers, _sightBlockerFactors, true);
            if (_sightPortalCrossings > 0)
            {
                // The far face of a structure the ray entered through an opening is unknown to the forward cast
                // (one hit per collider). One reversed cast (the same budget) resolves it; when the budget is spent
                // the structure stays a wall rather than leaking sight it cannot prove.
                if (!budget.TryConsume()) return 0f;
                CollectReversePortalCrossings(origin, target, distance);
            }

            var transmission = PerceptionOcclusionRules.SightTransmission(
                _sightBlockers, _sightBlockerFactors, blockerCount, Tuning);
            return _sightPortalCrossings > 0
                ? SightPortalCombine.Combine(transmission, _sightPortalFactor)
                : transmission;
        }

        /// <summary>
        /// Copies the distinct, non-Unit blocker kinds of a hit buffer into <paramref name="destination" />, with
        /// the occluder factor for the requested sense in <paramref name="factors" /> (1 for every other kind).
        /// A hit whose world point answers as a sight portal is not de-duplicated: every crossing of a structure is
        /// folded into <see cref="_sightPortalFactor" /> instead, because a second face of the same collider is a
        /// second obstruction. Everything else keeps the one-blocker-per-collider rule.
        /// </summary>
        private int CollectBlockers(
            RaycastHit[] hits,
            int hitCount,
            PerceptionBlockerKind[] destination,
            float[] factors,
            bool forSight)
        {
            _distinctColliderIds.Clear();
            var portals = forSight ? SightPortalRegistry.Current : null;

            var written = 0;
            for (var i = 0; i < hitCount; i++)
            {
                var hit = hits[i];
                var collider = hit.collider;
                if (collider == null) continue;

                var instanceId = collider.GetInstanceID();
                var unit = ResolveUnit(instanceId, collider);
                var door = ResolveDoor(instanceId, collider);
                var occluder = ResolveOccluder(instanceId, collider);
                var kind = ClassifyBlockerHit(hit, unit, door, occluder, portals, forSight, out var factor,
                    out var portalSet);
                if (kind == PerceptionBlockerKind.Unit) continue;
                if (portalSet)
                {
                    CollectPortalCrossing(collider, factor);
                    continue;
                }

                if (!_distinctColliderIds.Add(instanceId)) continue;
                if (written >= destination.Length) continue;

                destination[written] = kind;
                factors[written] = factor;
                written++;
            }

            return written;
        }

        private void CollectPortalCrossing(Collider collider, float factor)
        {
            _sightPortalIds.Add(collider.GetInstanceID());
            _sightPortalCrossings++;
            _sightPortalFactor = SightPortalCombine.Combine(_sightPortalFactor, factor);
        }

        /// <summary>
        /// Folds the far faces of the portal-passed structures the forward ray already crossed into
        /// <see cref="_sightPortalFactor" />. Filtered to those colliders so a reversed hit on anything else is not
        /// a second blocker list; a reversed hit on the OTHER face of the SAME wall is not a second crossing (see
        /// IsSameCrossing): a wall has two faces 0.10/0.20 m apart, and counting the inner face as well turned one
        /// window into 0.7 x 0.7 = 0.49. A far point that is a DIFFERENT wall (metres away, its own collider) is
        /// still classified: not an opening means the structure's wall and contributes 0, so window-in / wall-out
        /// blocks.
        /// </summary>
        private void CollectReversePortalCrossings(Vector3 observer, Vector3 target, float distance)
        {
            var cast = PerceptionCast.Sight(_occlusionMask);
            var direction = (observer - target) / distance;
            var hitCount = Physics.RaycastNonAlloc(
                target,
                direction,
                _portalHits,
                distance,
                cast.Mask,
                cast.Triggers);

            for (var i = 0; i < hitCount; i++)
            {
                var hit = _portalHits[i];
                var collider = hit.collider;
                if (collider == null) continue;
                if (!_sightPortalIds.Contains(collider.GetInstanceID())) continue;
                if (IsSameCrossing(hit, distance)) continue;

                var kind = ClassifyBlocker(hit, true, out var factor, out _);
                if (kind == PerceptionBlockerKind.Unit) continue;

                var crossing = kind == PerceptionBlockerKind.Solid || kind == PerceptionBlockerKind.DoorClosed
                    ? 0f
                    : factor;
                CollectPortalCrossing(collider, crossing);
            }
        }

        private bool IsSameCrossing(in RaycastHit reverseHit, float distance)
        {
            return IsSameCrossing(reverseHit, _sightHits, _sightHitCount, distance);
        }

        /// <summary>
        ///     True when a reversed hit reported the wall a forward hit already counted, so it is one crossing and not
        ///     two. The caller's collider-id check limits this to hits on the SAME collider; the distance rule treats
        ///     the two faces of that wall as one crossing when they are at most
        ///     <see cref="SightPortalCombine.MaxWallThickness" /> apart. Public for the same reason as
        ///     <see cref="ClassifyBlockerHit" />: the parity probe must not decide this differently.
        /// </summary>
        public static bool IsSameCrossing(
            in RaycastHit reverseHit,
            RaycastHit[] forwardHits,
            int forwardCount,
            float distance)
        {
            var colliderId = reverseHit.collider.GetInstanceID();
            for (var i = 0; i < forwardCount; i++)
            {
                var forwardHit = forwardHits[i];
                if (forwardHit.collider == null || forwardHit.collider.GetInstanceID() != colliderId) continue;
                if (SightPortalCombine.IsSameCrossing(forwardHit.distance, reverseHit.distance, distance)) return true;
            }

            return false;
        }

        private PerceptionBlockerKind ClassifyBlocker(
            RaycastHit hit,
            bool forSight,
            out float factor,
            out bool portalSet)
        {
            var collider = hit.collider;
            var instanceId = collider.GetInstanceID();
            var unit = ResolveUnit(instanceId, collider);
            var door = ResolveDoor(instanceId, collider);
            var occluder = ResolveOccluder(instanceId, collider);
            var portals = forSight ? SightPortalRegistry.Current : null;
            return ClassifyBlockerHit(hit, unit, door, occluder, portals, forSight, out factor, out portalSet);
        }

        private Unit ResolveUnit(int instanceId, Collider collider)
        {
            if (_colliderUnits.TryGetValue(instanceId, out var unit)) return unit;

            unit = collider.GetComponentInParent<Unit>();
            _colliderUnits[instanceId] = unit;
            return unit;
        }

        private DoorController ResolveDoor(int instanceId, Collider collider)
        {
            if (_colliderDoors.TryGetValue(instanceId, out var door)) return door;

            door = collider.GetComponentInParent<DoorController>();
            _colliderDoors[instanceId] = door;
            return door;
        }

        private IPerceptionOccluder ResolveOccluder(int instanceId, Collider collider)
        {
            if (_colliderOccluders.TryGetValue(instanceId, out var occluder)) return occluder;

            occluder = collider.GetComponentInParent<IPerceptionOccluder>();
            _colliderOccluders[instanceId] = occluder;
            return occluder;
        }

        /// <summary>
        ///     The <see cref="RaycastHit" /> overload of <see cref="ClassifyBlockerPoint" />, reading the point and the
        ///     trigger flag off the hit. Public because <c>LosParityProbe</c> must classify with the same code.
        /// </summary>
        public static PerceptionBlockerKind ClassifyBlockerHit(
            RaycastHit hit,
            Unit unit,
            DoorController door,
            IPerceptionOccluder occluder,
            ISightPortalSet portals,
            bool forSight,
            out float factor,
            out bool portalSet)
        {
            var isTrigger = hit.collider != null && hit.collider.isTrigger;
            return ClassifyBlockerPoint(hit.point, isTrigger, unit, door, occluder, portals, forSight, out factor,
                out portalSet);
        }

        /// <summary>
        ///     The per-hit blocker rule. The tick path resolves these components from the collider caches first; this
        ///     is public so <c>AgentScripts/Stealth/LosParityProbe.cs</c> classifies a point with the same code, not a
        ///     copy. Order: a trigger that carries no occluder is ignored (sight only), then Unit, then the door leaf,
        ///     then <see cref="IPerceptionOccluder" /> (which wins over a portal), then the world-space
        ///     <see cref="ISightPortalSet" /> opening. A point on the structure's wall classifies Solid; sound ignores
        ///     portals entirely and treats the structure as a wall.
        /// </summary>
        public static PerceptionBlockerKind ClassifyBlockerPoint(
            Vector3 point,
            bool isTrigger,
            Unit unit,
            DoorController door,
            IPerceptionOccluder occluder,
            ISightPortalSet portals,
            bool forSight,
            out float factor,
            out bool portalSet)
        {
            factor = 1f;
            portalSet = false;
            if (forSight && isTrigger && occluder == null) return PerceptionBlockerKind.Unit;
            if (unit != null) return PerceptionBlockerKind.Unit;
            if (door != null) return door.IsOpen ? PerceptionBlockerKind.DoorOpen : PerceptionBlockerKind.DoorClosed;

            if (occluder != null)
            {
                factor = OccluderFactor(occluder, forSight);
                return PerceptionBlockerKind.Occluder;
            }

            if (!forSight || portals == null) return PerceptionBlockerKind.Solid;
            if (!SightPortalCombine.TryCrossingFactor(portals, point.x, point.y, point.z, out var crossing))
                return PerceptionBlockerKind.Solid;

            factor = crossing;
            portalSet = true;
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
