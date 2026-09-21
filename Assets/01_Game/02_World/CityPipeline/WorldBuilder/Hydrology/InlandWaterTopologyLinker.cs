using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Links routed rivers to the lakes they leave or run into, so the two bodies of water meet as one surface
    /// instead of being separated by a bank.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE LINK IS GEOMETRIC, THE EFFECT IS A ROLE. A river no longer carries a flag saying "I start at a lake";
    ///     what it carries is <see cref="RiverPolyline.SourceLakeStableId" /> or
    ///     <see cref="RiverPolyline.JoinLakeStableId" />, and
    ///     <c>InlandWaterFootprintPlan.MarkRiverRoles</c> turns either into
    ///     <c>PointRole.LakeConnection</c> on the control at that end. That role is what suppresses the concealed
    ///     bank at the junction - without it the carve raises a wall of ground exactly where the lake and the river
    ///     are supposed to be continuous.
    ///     </para>
    ///     <para>
    ///     Nothing else in the pipeline writes these fields, which is why a lake could never be connected to a river
    ///     before: the lake's own downstream control was already tagged <c>LakeConnection</c> by the footprint plan,
    ///     but the RIVER side of the same junction was never tagged, so the junction had a bank on one side only.
    ///     </para>
    ///     <para>
    ///     A river that reaches the SEA is deliberately left alone: its terminal control's neighbour is the ocean,
    ///     not a lake, so it keeps no lake link and the mouth-keep-open machinery handles it instead.
    ///     </para>
    /// </remarks>
    public static class InlandWaterTopologyLinker
    {
        /// <summary>
        ///     Links every river endpoint that lies on a lake to that lake, publishes each lake's outlet, and returns
        ///     how many links were made.
        /// </summary>
        public static int Link(HydrologyPlan plan)
        {
            if (plan?.Rivers == null || plan.Rivers.Length == 0)
                return 0;
            if (plan.Lakes == null || plan.Lakes.Length == 0)
                return 0;

            // A tolerance of one planning cell, because a routed course is snapped to the grid it was traced on and
            // its endpoint can therefore sit just outside the ring the author drew rather than inside it.
            var tolerance = Mathf.Max(1f, plan.CellSizeMeters);
            var links = 0;
            for (var r = 0; r < plan.Rivers.Length; r++)
                links += LinkRiver(plan.Rivers[r], plan.Lakes, tolerance);

            if (links > 0)
                PublishLakeOutlets(plan);

            return links;
        }

        /// <summary>
        ///     Tags one river's ends. Upstream is where a river LEAVES a lake; the mouth end is where it runs INTO
        ///     one. An end that carries a link already is left as authored.
        /// </summary>
        private static int LinkRiver(RiverPolyline river, LakeRecord[] lakes, float tolerance)
        {
            if (river?.PointsXZ == null || river.PointsXZ.Length < 2)
                return 0;

            var last = river.PointsXZ.Length - 1;
            var links = 0;
            if (river.SourceLakeStableId == 0)
            {
                var source = FindLakeAt(lakes, river.PointsXZ[0], tolerance);
                if (source != null)
                {
                    river.SourceLakeStableId = source.StableId;
                    links++;
                }
            }

            if (river.JoinLakeStableId == 0)
            {
                var mouth = FindLakeAt(lakes, river.PointsXZ[last], tolerance);
                if (mouth != null)
                {
                    river.JoinLakeStableId = mouth.StableId;
                    links++;
                }
            }

            return links;
        }

        /// <summary>
        ///     Publishes each linked lake's outlet and inlets from the rivers that reference it.
        /// </summary>
        /// <remarks>
        ///     The outlet is the river that LEAVES the lake - the course the lake drains by - and that is the one a
        ///     later feature will want when it asks "where does this lake go?". The first such river wins when a lake
        ///     has several, so the answer is stable rather than whichever happened to be routed last.
        /// </remarks>
        private static void PublishLakeOutlets(HydrologyPlan plan)
        {
            for (var l = 0; l < plan.Lakes.Length; l++)
            {
                var lake = plan.Lakes[l];
                if (lake == null)
                    continue;

                List<ulong> inlets = null;
                for (var r = 0; r < plan.Rivers.Length; r++)
                {
                    var river = plan.Rivers[r];
                    if (river?.PointsXZ == null || river.PointsXZ.Length < 2)
                        continue;

                    if (river.SourceLakeStableId == lake.StableId)
                    {
                        if (!lake.HasOutlet)
                        {
                            lake.HasOutlet = true;
                            lake.OutletXZ = river.PointsXZ[0];
                            lake.OutletRiverStableId = river.StableId;
                            lake.ConnectedRiverSystemStableId = river.RiverSystemStableId;
                        }

                        continue;
                    }

                    if (river.JoinLakeStableId != lake.StableId)
                        continue;

                    inlets ??= new List<ulong>(2);
                    inlets.Add(river.StableId);
                }

                if (inlets != null)
                    lake.InletRiverStableIds = inlets.ToArray();
            }
        }

        /// <summary>The lake whose ring contains <paramref name="pointXZ" />, or passes within the tolerance of it.</summary>
        private static LakeRecord FindLakeAt(LakeRecord[] lakes, Vector2 pointXZ, float tolerance)
        {
            var toleranceSq = tolerance * tolerance;
            for (var i = 0; i < lakes.Length; i++)
            {
                var lake = lakes[i];
                var ring = lake?.OutlineXZ;
                if (ring == null || ring.Length < 3)
                    continue;
                if (CityNamedAreaPolygonUtility.ContainsPoint(ring, pointXZ))
                    return lake;
                if (DistanceToRingSqr(ring, pointXZ) <= toleranceSq)
                    return lake;
            }

            return null;
        }

        /// <summary>Squared distance from a point to the nearest point on the ring's edges.</summary>
        private static float DistanceToRingSqr(IReadOnlyList<Vector2> ring, Vector2 pointXZ)
        {
            var best = float.PositiveInfinity;
            var count = ring.Count;
            for (var i = 0; i < count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % count];
                best = Mathf.Min(best, DistanceToSegmentSqr(pointXZ, a, b));
            }

            return best;
        }

        private static float DistanceToSegmentSqr(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq < 1e-6f)
                return (point - a).sqrMagnitude;

            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return (point - (a + ab * t)).sqrMagnitude;
        }
    }
}
