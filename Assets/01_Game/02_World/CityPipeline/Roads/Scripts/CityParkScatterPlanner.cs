using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Pure park prop scatter: turns a park block's HUB-SHIFTED bounds into tree and bench poses
    ///     (XZ, yaw, scale). The builder owns the two things the planner cannot know offline — the ground
    ///     height sample and the prefab instantiation — so the placement maths can be called by the
    ///     offline checks instead of being transcribed.
    /// </summary>
    /// <remarks>
    ///     The old loops sampled <c>marker.BoundsXZ</c> (template space, so every prop landed off the
    ///     block when the hub was shifted) at <c>y = 0</c> and never rejected an overlapping prop. This
    ///     takes the already-shifted rect, rejects a tree closer than 2 m to another tree and a bench
    ///     closer than 1.5 m to a tree trunk, and never invents a Y. A rejected sample is redrawn, so the
    ///     rng stream is not the pre-patch one for the accepted items; a seed still reproduces its park.
    /// </remarks>
    internal static class CityParkScatterPlanner
    {
        /// <summary>Minimum trunk-to-trunk distance between two park trees.</summary>
        internal const float MinTreeSpacingMeters = 2f;

        /// <summary>Minimum tree-trunk to bench-centre distance.</summary>
        internal const float MinBenchTreeSpacingMeters = 1.5f;

        // Same attempt budget the pre-patch tree loop used; benches inherit it so a rejection retries
        // instead of silently reducing the bench count.
        private const int AttemptsPerProp = 8;

        internal readonly struct TreePose
        {
            internal readonly Vector2 Position;
            internal readonly float YawDeg;
            internal readonly float Scale;
            internal readonly int PrefabIndex;

            internal TreePose(Vector2 position, float yawDeg, float scale, int prefabIndex)
            {
                Position = position;
                YawDeg = yawDeg;
                Scale = scale;
                PrefabIndex = prefabIndex;
            }
        }

        internal readonly struct BenchPose
        {
            internal readonly Vector2 Position;
            internal readonly float YawDeg;

            internal BenchPose(Vector2 position, float yawDeg)
            {
                Position = position;
                YawDeg = yawDeg;
            }
        }

        /// <summary>
        ///     Plans up to <c>treeCountMax</c> trees inside <paramref name="hubShiftedBounds" />. The
        ///     returned positions are world XZ; the caller supplies the Y.
        /// </summary>
        internal static List<TreePose> PlanTrees(
            Rect hubShiftedBounds, CityParkScatterSettings settings, int treePrefabCount,
            System.Random rng, StreetPlacementGrid placementGrid = null)
        {
            var poses = new List<TreePose>();
            if (settings == null || rng == null || treePrefabCount <= 0)
                return poses;

            var count = rng.Next(settings.treeCountMin, settings.treeCountMax + 1);
            if (count <= 0)
                return poses;

            var rect = InsetRect(hubShiftedBounds, settings.loopPathInsetMeters + 1f);
            var minSpacingSq = MinTreeSpacingMeters * MinTreeSpacingMeters;
            var attempts = count * AttemptsPerProp;
            for (var i = 0; i < attempts && poses.Count < count; i++)
            {
                // Same draw order as the pre-patch loop: x, z, prefab, yaw, scale.
                var position = RandomPoint(rect, rng);
                var prefabIndex = rng.Next(treePrefabCount);
                var yawDeg = (float)(rng.NextDouble() * 360d);
                var scale = Mathf.Lerp(settings.treeScaleMin, settings.treeScaleMax, (float)rng.NextDouble());
                if (HasTreeWithin(poses, position, minSpacingSq))
                    continue;
                if (!StreetPlacementRules.TryPlace(placementGrid, position,
                        StreetPlacementRules.ParkPropRadiusMeters, StreetLayer.Park,
                        StreetLayer.None, StreetPlacementRules.BlockedStreetFlags))
                    continue;

                poses.Add(new TreePose(position, yawDeg, scale, prefabIndex));
            }

            return poses;
        }

        /// <summary>
        ///     Plans benches inside <paramref name="hubShiftedBounds" />, keeping every bench at least
        ///     <see cref="MinBenchTreeSpacingMeters" /> from each accepted tree trunk.
        /// </summary>
        internal static List<BenchPose> PlanBenches(
            Rect hubShiftedBounds, CityParkScatterSettings settings, IReadOnlyList<Vector2> treeTrunks,
            System.Random rng, StreetPlacementGrid placementGrid = null)
        {
            var poses = new List<BenchPose>();
            if (settings == null || rng == null)
                return poses;

            var count = rng.Next(settings.benchCountMin, settings.benchCountMax + 1);
            if (count <= 0)
                return poses;

            var rect = InsetRect(hubShiftedBounds, settings.loopPathInsetMeters + 0.5f);
            var minSpacingSq = MinBenchTreeSpacingMeters * MinBenchTreeSpacingMeters;
            var attempts = count * AttemptsPerProp;
            for (var i = 0; i < attempts && poses.Count < count; i++)
            {
                var position = RandomPoint(rect, rng);
                var yawDeg = (float)(rng.NextDouble() * 360d);
                if (HasTrunkWithin(treeTrunks, position, minSpacingSq))
                    continue;
                if (!StreetPlacementRules.TryPlace(placementGrid, position,
                        StreetPlacementRules.ParkPropRadiusMeters, StreetLayer.Park,
                        StreetLayer.None, StreetPlacementRules.BlockedStreetFlags))
                    continue;

                poses.Add(new BenchPose(position, yawDeg));
            }

            return poses;
        }

        internal static Rect InsetRect(Rect rect, float inset)
        {
            return new Rect(
                rect.xMin + inset, rect.yMin + inset,
                Mathf.Max(0f, rect.width - inset * 2f),
                Mathf.Max(0f, rect.height - inset * 2f));
        }

        private static Vector2 RandomPoint(Rect rect, System.Random rng)
        {
            return new Vector2(
                (float)(rect.xMin + rng.NextDouble() * rect.width),
                (float)(rect.yMin + rng.NextDouble() * rect.height));
        }

        private static bool HasTreeWithin(List<TreePose> trees, Vector2 point, float minDistanceSq)
        {
            for (var i = 0; i < trees.Count; i++)
                if ((trees[i].Position - point).sqrMagnitude < minDistanceSq)
                    return true;

            return false;
        }

        private static bool HasTrunkWithin(IReadOnlyList<Vector2> trunks, Vector2 point, float minDistanceSq)
        {
            if (trunks == null)
                return false;

            for (var i = 0; i < trunks.Count; i++)
                if ((trunks[i] - point).sqrMagnitude < minDistanceSq)
                    return true;

            return false;
        }
    }
}
