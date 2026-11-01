// PlanEdgeHitResolver.cs
// Scope: the Unity half of the shared blocker rule. A proxy plan-edge blocker must not absorb a shot, but it must
// still stop one when no real wall stands behind it (compare PlanEdgeBlockerRules, which is the pure decision).
//
// Cost on the hot path: one pooled PlanEdgeHit array is filled per cast, no allocation and no LINQ. The
// HouseWallEdgeBlockers lookup runs only for layer-7 hits, so an ordinary wall or unit pays nothing for it. The
// IDamageable lookup is the expensive one and the rule asks for it at most ONCE per cast: only when the nearest
// hit is a blocker and a non-blocker sits within WallBehindBlockerTolerance behind it. A cast whose nearest hit
// is ordinary asks for none here - its caller does the same single lookup on the chosen hit that HEAD did.
//
// The window fact also runs only for a blocker, and only after its own edge index was read. It asks the Core
// portal set, which owns the plan geometry, for the registered house whose footprint holds the hit and whose
// baked edge is a Window; that answer is the pure rule's PassesWindowOpening. Nothing here looks for the pane.

using UnityEngine;
using Zombera.Characters;
using Zombera.Interiors;

namespace Zombera.Combat
{
    /// <summary>
    ///     A Window-opening blocker the ray crossed strictly inside the opening. <see cref="EdgeIndex" /> is the
    ///     plan edge the blocker was baked for and <see cref="Point" /> is the wall-plane crossing, so the caller
    ///     can break that edge's pane without a second ray or a scene-wide search.
    /// </summary>
    public readonly struct PassedWindow
    {
        public readonly int EdgeIndex;
        public readonly Vector3 Point;

        // Set by the only constructor, so default(PassedWindow) stays invalid. There is deliberately no
        // edge-index sentinel: 0 is a real plan edge, and a constructed window with edge 0 is valid.
        private readonly bool _hasValue;

        public PassedWindow(int edgeIndex, Vector3 point)
        {
            EdgeIndex = edgeIndex;
            Point = point;
            _hasValue = true;
        }

        /// <summary>True only for a value built by the constructor; default(PassedWindow) is invalid.</summary>
        public bool IsValid => _hasValue;
    }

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
        ///     Compatibility overload for callers that do not shoot: no ray direction means no window can be
        ///     crossed, so every blocker stops exactly as it did before the window rule existed.
        /// </summary>
        public static int Select(RaycastHit[] hits, int count, PlanEdgeHit[] buffer, float maxDistance)
        {
            return Select(hits, count, buffer, maxDistance, Vector3.zero, Vector3.zero, out _);
        }

        /// <summary>
        ///     Reduces <paramref name="hits" /> to the pure rule's input and returns the index to use, or -1 when
        ///     there is no hit to use. <paramref name="passedWindow" /> reports the nearest Window-opening blocker
        ///     the ray crossed before that hit, and stays valid when the return is -1 (the shot went through and
        ///     hit nothing). The caller keeps the buffer and passes the same one every cast;
        ///     <paramref name="buffer" /> may be longer than <paramref name="count" />.
        /// </summary>
        /// <remarks>
        ///     The returned index is the FIRST selection. A shot that breaks a pane must call
        ///     <see cref="CompactEnabled" /> and select once more, because the pane's collider is disabled by the
        ///     break and may still be in this cast's hit array. Doing that only after a break keeps an ordinary
        ///     shot and a shot that crossed no window at exactly one selection.
        /// </remarks>
        public static int Select(
            RaycastHit[] hits, int count, PlanEdgeHit[] buffer, float maxDistance,
            Vector3 origin, Vector3 direction, out PassedWindow passedWindow)
        {
            passedWindow = default;
            if (hits == null || buffer == null || count <= 0)
            {
                return -1;
            }

            var limit = Mathf.Min(count, Mathf.Min(hits.Length, buffer.Length));
            var nearestWindow = default(PassedWindow);
            var nearestWindowDistance = float.PositiveInfinity;
            for (var i = 0; i < limit; i++)
            {
                var collider = hits[i].collider;
                var blocker = IsBlocker(collider);
                var window = default(PassedWindow);
                var windowDistance = 0f;
                var passes = blocker &&
                             TryWindowOpening(collider, hits[i].point, origin, direction, out window,
                                 out windowDistance);
                if (passes && windowDistance < nearestWindowDistance)
                {
                    nearestWindow = window;
                    nearestWindowDistance = windowDistance;
                }

                buffer[i] = new PlanEdgeHit(hits[i].distance, blocker, false, passes);
            }

            var selected = PlanEdgeBlockerRules.SelectNearest(buffer, limit, maxDistance,
                PlanEdgeBlockerRules.WallBehindBlockerTolerance, new RaycastHitDamageableLookup(hits),
                out var passedIndex);
            if (passedIndex >= 0) passedWindow = nearestWindow;
            return selected;
        }

        /// <summary>
        ///     True only when this blocker's own edge decodes to Window on a registered plan and the ray crosses
        ///     that opening strictly inside it. Every failure - no component, no part, no house, no plan, a solid
        ///     edge, no quad, a parallel ray, a sill/head/end crossing - returns false, so the blocker stops.
        /// </summary>
        private static bool TryWindowOpening(
            Collider collider, Vector3 hitPoint, Vector3 origin, Vector3 direction, out PassedWindow window,
            out float distance)
        {
            window = default;
            distance = 0f;
            if (direction.sqrMagnitude < 1e-8f || collider == null) return false;

            var blockers = collider.GetComponent<HouseWallEdgeBlockers>();
            if (blockers == null) return false;
            if (!blockers.TryGetEdge(collider, out var edgeIndex, out _)) return false;

            if (!HouseWindowSightPortals.TryRayCrossesWindow(edgeIndex, hitPoint, origin, direction,
                    out _, out distance))
            {
                return false;
            }

            window = new PassedWindow(edgeIndex, origin + (direction * distance));
            return true;
        }

        /// <summary>
        ///     Drops hits whose collider is no longer enabled and compacts the rest in place, returning the kept
        ///     count. Called only after a pane has just broken; the disabled collider is the pane's aperture
        ///     <c>MeshCollider</c>, which this cast already recorded. Allocation-free.
        /// </summary>
        public static int CompactEnabled(RaycastHit[] hits, int count)
        {
            if (hits == null || count <= 0) return 0;

            var limit = Mathf.Min(count, hits.Length);
            var kept = 0;
            for (var i = 0; i < limit; i++)
            {
                var collider = hits[i].collider;
                if (collider == null || !collider.enabled) continue;

                if (kept != i) hits[kept] = hits[i];
                kept++;
            }

            return kept;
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
