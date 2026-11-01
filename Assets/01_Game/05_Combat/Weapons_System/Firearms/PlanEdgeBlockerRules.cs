// PlanEdgeBlockerRules.cs
// Scope: the ONE decision "which of this ray's hits should a weapon use?" when a proxy plan-edge blocker is
// among them.
//
// WHY. House plans bake one BoxCollider per ground-storey edge onto the proxy's PlanEdges object and index them
// with HouseWallEdgeBlockers. That object is on the NavMeshBlocker layer (7) and carries no IDamageable, so a gun
// that takes it as the nearest hit does no damage at all - the measured breach bug (PlanEdges at 2.75 m, the
// wall at 2.91 m, nearestIDamageable=none). Fences are also layer 7 but carry StructureHealth, so the layer alone
// must never be the reason to skip a hit.
//
// THE RULE. Let b be the nearest hit and n the nearest hit that is not a plan-edge blocker.
//   * b is not a blocker          -> use b. Nothing changes.
//   * b is a blocker, and n exists within WallBehindBlockerTolerance of b, and n resolves to an IDamageable
//                                 -> use n. The bullet reaches the real wall behind its blocker.
//   * b is a Window-opening blocker the ray crosses strictly inside the opening -> b is passed, and the next
//                                 hit decides. No hit behind it is a pass, not a stop.
//   * otherwise                   -> use b. It stops there, no damage. An unloaded house still stops bullets.
// A breached wall's collider is disabled, so it is not in the hits at all and the bullet passes the gap.
//
// The window fact is decided before this rule runs (PlanEdgeHitResolver -> HouseWindowSightPortals), because it
// needs a plan, a world quad and the ray. This file only consumes the answer, so it stays Unity-free and every
// unresolved case arrives as false, which stops - the same fail-closed default as an unloaded house.
//
// The tolerance is a ray-distance gap, not a perpendicular one: the measured 0.16 m (2.75 -> 2.91) is the
// 0.0995 m perpendicular gap between a 0.20 m blocker and a 0.10 m wall at the measured ray's 53 degree
// incidence (0.0995 / cos 53 = 0.166 m). 0.20 m clears that case, covers the same 0.0995 m gap up to 60
// degrees, and is still ~14x below the 2.9 m of clear space between wall faces (the 3.0 m plan cell less the two
// 0.05 m wall offsets) so it cannot reach a second wall. Evidence: offline scan of all 48 S0 house prefabs,
// 1350 tagged walls, in stage-br amend2-report.
//
// This file is Unity-free on purpose: the offline NUnit host links it directly. The Component lookup that cannot
// be pure is injected as IPlanEdgeDamageableLookup and asked at most once, only for the candidate the rule reads;
// PlanEdgeHitResolver supplies the Unity implementation behind the layer-7 gate.

namespace Zombera.Combat
{
    /// <summary>
    ///     Supplies the one fact the rule cannot compute without Unity: whether the hit at <paramref name="index" />
    ///     resolves to an IDamageable. Injected so the rule asks lazily - only for the non-blocker it is about to use
    ///     as the wall behind a blocker - and so an ordinary cast pays for no component lookup at all.
    /// </summary>
    public interface IPlanEdgeDamageableLookup
    {
        bool ResolvesToDamageable(PlanEdgeHit[] hits, int index);
    }

    /// <summary>One ray hit reduced to what the blocker rule needs; no UnityEngine type, so it is unit-testable.</summary>
    public readonly struct PlanEdgeHit
    {
        /// <summary>Ray distance from the cast origin, in metres.</summary>
        public readonly float Distance;

        /// <summary>True when this hit is a proxy plan-edge blocker (layer 7 + HouseWallEdgeBlockers).</summary>
        public readonly bool IsPlanEdgeBlocker;

        /// <summary>True when this hit resolves to an IDamageable. Only consulted for the wall behind a blocker.</summary>
        public readonly bool ResolvesToDamageable;

        /// <summary>
        ///     True only when this blocker's own edge is a Window on a registered plan AND the ray crosses the
        ///     wall plane strictly inside that opening. A solid edge, a sill or head crossing, a parallel ray and
        ///     every unresolved case stay false, so the blocker stops.
        /// </summary>
        public readonly bool PassesWindowOpening;

        public PlanEdgeHit(float distance, bool isPlanEdgeBlocker, bool resolvesToDamageable)
            : this(distance, isPlanEdgeBlocker, resolvesToDamageable, false)
        {
        }

        public PlanEdgeHit(
            float distance, bool isPlanEdgeBlocker, bool resolvesToDamageable, bool passesWindowOpening)
        {
            Distance = distance;
            IsPlanEdgeBlocker = isPlanEdgeBlocker;
            ResolvesToDamageable = resolvesToDamageable;
            PassesWindowOpening = passesWindowOpening;
        }
    }

    /// <summary>Layer + component rule, and the nearest-hit choice that uses it.</summary>
    public static class PlanEdgeBlockerRules
    {
        /// <summary>Layer 7 is NavMeshBlocker, the bake's membership layer (see StreamingNavMeshBlockerSources).</summary>
        public const int NavMeshBlockerLayer = 7;

        /// <summary>
        ///     Maximum ray-distance gap from a plan-edge blocker to the damageable wall that is allowed to stand in
        ///     for it. Derived in the header: measured 0.16 m, worst perpendicular gap 0.0995 m, second wall >= 2.9 m.
        /// </summary>
        public const float WallBehindBlockerTolerance = 0.20f;

        /// <summary>
        ///     Slack on the tolerance comparison only, to absorb float representation at the boundary (0.1 mm).
        ///     Far below the 0.16 m measured case and far below the 2.9 m to a second wall.
        /// </summary>
        private const float ToleranceEpsilon = 0.0001f;

        /// <summary>
        ///     True only for a NavMeshBlocker-layer hit that carries <c>HouseWallEdgeBlockers</c>. A fence or any
        ///     other layer-7 collider without the component stays hittable, and a blocker component on another
        ///     layer is not a plan-edge blocker.
        /// </summary>
        public static bool ShouldSkip(int layer, bool hasPlanEdgeBlockers) =>
            hasPlanEdgeBlockers && layer == NavMeshBlockerLayer;

        /// <summary>
        ///     True when the aim pre-pass may trust its single <c>Physics.Raycast</c> result. Every ordinary hit is
        ///     conclusive; a plan-edge blocker is not, because the damageable wall that may stand in for it is behind
        ///     it, where one Raycast cannot see. A miss or a shooter hit never reaches this test: the caller returns
        ///     for both before asking whether the hit is a blocker, exactly as HEAD did.
        /// </summary>
        public static bool AimRaycastIsConclusive(bool hitIsPlanEdgeBlocker) => !hitIsPlanEdgeBlocker;

        /// <summary>
        ///     Index into <paramref name="hits" /> of the hit the weapon must use, or -1 when there is no hit within
        ///     <paramref name="maxDistance" />. Unsorted input is the norm: RaycastNonAlloc does not sort. Equal
        ///     distances keep the first entry, so a wall seen first is used directly and a blocker seen first yields
        ///     the wall at that same distance behind it.
        /// </summary>
        public static int SelectNearest(
            PlanEdgeHit[] hits, int count, float maxDistance, float tolerance)
        {
            return SelectNearest(hits, count, maxDistance, tolerance, default(BufferedDamageableLookup), out _);
        }

        /// <summary>
        ///     The same decision, but the damageable fact comes from <paramref name="lookup" /> and is asked at most
        ///     once, only for the non-blocker the rule actually reads. A struct lookup keeps the call allocation-free;
        ///     the overload above answers from <see cref="PlanEdgeHit.ResolvesToDamageable" />.
        /// </summary>
        public static int SelectNearest<TLookup>(
            PlanEdgeHit[] hits, int count, float maxDistance, float tolerance, TLookup lookup)
            where TLookup : struct, IPlanEdgeDamageableLookup
        {
            return SelectNearest(hits, count, maxDistance, tolerance, lookup, out _);
        }

        /// <summary>
        ///     The full decision. <paramref name="passedBlockerIndex" /> is the nearest Window-opening blocker the
        ///     ray actually crossed before the chosen hit, or -1. When every hit is a passed window it is the
        ///     nearest such window and the return is -1: the shot goes through and hits nothing, which is still a
        ///     pass (the caller breaks that pane). A passed window behind the chosen hit is not reported.
        /// </summary>
        public static int SelectNearest<TLookup>(
            PlanEdgeHit[] hits, int count, float maxDistance, float tolerance, TLookup lookup,
            out int passedBlockerIndex)
            where TLookup : struct, IPlanEdgeDamageableLookup
        {
            passedBlockerIndex = -1;
            if (hits == null || count <= 0) return -1;

            var limit = count < hits.Length ? count : hits.Length;
            var nearest = FindNearest(hits, limit, maxDistance, false, out var passedWindow);
            if (nearest >= 0 && passedWindow >= 0 && hits[passedWindow].Distance >= hits[nearest].Distance)
                passedWindow = -1;
            passedBlockerIndex = passedWindow;
            if (nearest < 0) return -1;
            if (!hits[nearest].IsPlanEdgeBlocker) return nearest;

            var wall = FindNearest(hits, limit, maxDistance, true, out _);
            if (wall < 0) return nearest;
            if (hits[wall].Distance - hits[nearest].Distance > tolerance + ToleranceEpsilon) return nearest;
            return lookup.ResolvesToDamageable(hits, wall) ? wall : nearest;
        }

        /// <summary>Reads the fact the caller already buffered, for callers that have no Unity lookup to offer.</summary>
        private readonly struct BufferedDamageableLookup : IPlanEdgeDamageableLookup
        {
            public bool ResolvesToDamageable(PlanEdgeHit[] hits, int index) => hits[index].ResolvesToDamageable;
        }

        /// <summary>
        ///     Nearest hit within range, skipping blockers only for the non-blocker search. A blocker whose own
        ///     edge admits the ray at this height is not a hit at all; the nearest such window is reported through
        ///     <paramref name="nearestPassedWindow" /> so the caller can break its pane.
        /// </summary>
        private static int FindNearest(
            PlanEdgeHit[] hits, int limit, float maxDistance, bool skipBlockers, out int nearestPassedWindow)
        {
            nearestPassedWindow = -1;
            var best = -1;
            var bestDistance = float.PositiveInfinity;
            var passedDistance = float.PositiveInfinity;
            for (var i = 0; i < limit; i++)
            {
                var hit = hits[i];
                if (hit.Distance > maxDistance) continue;

                if (hit.IsPlanEdgeBlocker && hit.PassesWindowOpening)
                {
                    if (hit.Distance >= passedDistance) continue;
                    passedDistance = hit.Distance;
                    nearestPassedWindow = i;
                    continue;
                }

                if (skipBlockers && hit.IsPlanEdgeBlocker) continue;
                if (hit.Distance >= bestDistance) continue;
                best = i;
                bestDistance = hit.Distance;
            }

            return best;
        }
    }
}
