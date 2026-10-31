// PlanEdgeHitResolver.cs
// Scope: the Unity half of the shared blocker rule. A proxy plan-edge blocker must not absorb a shot, but it must
// still stop one when no real wall stands behind it (compare PlanEdgeBlockerRules, which is the pure decision).
//
// Cost on the hot path: one pooled PlanEdgeHit array is filled per cast, no allocation and no LINQ. The
// HouseWallEdgeBlockers lookup runs only for layer-7 hits, so an ordinary wall or unit pays nothing for it. The
// IDamageable lookup is the expensive one and the rule asks for it at most ONCE per cast: only when the nearest
// hit is a blocker and a non-blocker sits within WallBehindBlockerTolerance behind it. A cast whose nearest hit
// is ordinary asks for none here - its caller does the same single lookup on the chosen hit that HEAD did.

using UnityEngine;
using Zombera.Characters;
using Zombera.Interiors;

namespace Zombera.Combat
{
    /// <summary>Fills the pure rule's input from real hits and returns the chosen index.</summary>
    public static class PlanEdgeHitResolver
    {
        /// <summary>True only for a proxy plan-edge blocker: NavMeshBlocker layer plus the blocker component.</summary>
        public static bool IsBlocker(Collider candidate)
        {
            if (candidate == null)
            {
                return false;
            }

            var target = candidate.gameObject;
            var hasBlockers = target.layer == PlanEdgeBlockerRules.NavMeshBlockerLayer &&
                              target.GetComponent<HouseWallEdgeBlockers>() != null;
            return PlanEdgeBlockerRules.ShouldSkip(target.layer, hasBlockers);
        }

        /// <summary>
        ///     Reduces <paramref name="hits" /> to the pure rule's input and returns the index to use, or -1 when
        ///     there is no hit within <paramref name="maxDistance" />. The caller keeps the buffer and passes the
        ///     same one every cast; <paramref name="buffer" /> may be longer than <paramref name="count" />.
        /// </summary>
        public static int Select(RaycastHit[] hits, int count, PlanEdgeHit[] buffer, float maxDistance)
        {
            if (hits == null || buffer == null || count <= 0)
            {
                return -1;
            }

            var limit = Mathf.Min(count, Mathf.Min(hits.Length, buffer.Length));
            for (var i = 0; i < limit; i++)
            {
                buffer[i] = new PlanEdgeHit(hits[i].distance, IsBlocker(hits[i].collider), false);
            }

            return PlanEdgeBlockerRules.SelectNearest(buffer, limit, maxDistance,
                PlanEdgeBlockerRules.WallBehindBlockerTolerance, new RaycastHitDamageableLookup(hits));
        }

        /// <summary>The Unity answer to the rule's one damageable question, asked only for the hit it reads.</summary>
        private readonly struct RaycastHitDamageableLookup : IPlanEdgeDamageableLookup
        {
            private readonly RaycastHit[] _hits;

            public RaycastHitDamageableLookup(RaycastHit[] hits)
            {
                _hits = hits;
            }

            public bool ResolvesToDamageable(PlanEdgeHit[] ignored, int index)
            {
                var collider = _hits[index].collider;
                return collider != null && collider.GetComponentInParent<IDamageable>() != null;
            }
        }
    }
}
