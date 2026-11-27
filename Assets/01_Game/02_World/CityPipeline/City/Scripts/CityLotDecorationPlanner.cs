using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    public enum LotDecorationCategory
    {
        Tree = 0,
        Foliage = 1,
        Prop = 2
    }

    /// <summary>
    ///     One decoration candidate: the position, catalog index and per-instance transform the
    ///     live scatter draws before it asks its caller to instantiate a prefab.
    /// </summary>
    public readonly struct Pick
    {
        public readonly Vector2 Point;
        public readonly int PrefabIndex;
        public readonly float Yaw;
        public readonly float Scale;

        public Pick(Vector2 point, int prefabIndex, float yaw, float scale)
        {
            Point = point;
            PrefabIndex = prefabIndex;
            Yaw = yaw;
            Scale = scale;
        }
    }

    /// <summary>
    ///     Scene-free lot-decoration decision: the same rng draws the live scatter used, so the
    ///     offline city preview can rebuild tree placements without instantiating Unity objects.
    /// </summary>
    public static class CityLotDecorationPlanner
    {
        /// <summary>
        ///     Builds the lot's scatter regions and returns its own rng, or null when the lot is too
        ///     small or has no region. The area rng advances only for a lot that will scatter.
        /// </summary>
        public static System.Random BeginLot(
            Rect lotRect,
            Rect? buildingBounds,
            BlockFace streetFace,
            float frontYardDepthMeters,
            CityLotDecorationScatterSettings settings,
            System.Random areaRng,
            List<YardScatterRegion> regions)
        {
            regions.Clear();
            if (lotRect.width < 4f || lotRect.height < 4f)
                return null;

            CityLotYardRegionUtility.BuildScatterRegions(
                lotRect,
                buildingBounds,
                streetFace,
                frontYardDepthMeters,
                settings.buildingClearanceMeters,
                settings.lotEdgeMarginMeters,
                regions);
            if (regions.Count == 0)
                return null;

            return new System.Random(areaRng.Next());
        }

        /// <summary>
        ///     Draws up to <paramref name="targetCount" /> placements and calls <paramref name="place" />
        ///     for each. Draw order is PickRegion, TryPickPoint, prefab index, yaw, scale.
        /// </summary>
        public static int Scatter(
            LotDecorationCategory category,
            int prefabCount,
            int targetCount,
            List<YardScatterRegion> regions,
            Rect? buildingBounds,
            CityLotDecorationScatterSettings settings,
            System.Random rng,
            List<Vector2> placed,
            Func<Vector2, bool> allow,
            Func<Pick, bool> place)
        {
            if (prefabCount <= 0 || targetCount <= 0 || regions == null || regions.Count == 0)
                return 0;

            var spacing = settings.minSpacingMeters;
            var maxAttempts = targetCount * settings.maxPlacementAttemptsPerItem;
            var placedCount = 0;

            for (var attempt = 0; attempt < maxAttempts && placedCount < targetCount; attempt++)
            {
                var region = PickRegion(regions, category, rng);
                if (!TryPickPoint(region.Bounds, settings.positionJitterMeters, rng, out var point))
                    continue;

                if (IsBlocked(point, buildingBounds, settings, spacing, placed))
                    continue;

                if (allow != null && !allow(point))
                    continue;

                var prefabIndex = rng.Next(prefabCount);
                var yaw = ResolveDecorationYaw(settings, rng);
                // shortcut: yaw/scale are drawn before place() runs; live used to skip them for a null prefab, which the catalog loader never yields.
                // Trees are the one category whose size varies naturally, so they draw a per-instance
                // scale. Drawn from the SAME rng as position and yaw, so a given seed still reproduces
                // the same street exactly.
                var scale = ResolveScale(category, settings, rng);

                if (!place(new Pick(point, prefabIndex, yaw, scale)))
                    continue;

                placed.Add(point);
                placedCount++;
            }

            return placedCount;
        }

        /// <summary>
        ///     The building whose footprint overlaps the lot most. Pure: bounds are measured once by
        ///     the live scatter, so the offline check can call this selection directly.
        /// </summary>
        public static Rect? FindBestBuildingBounds(IReadOnlyList<Rect> buildingBounds, Rect lotRect)
        {
            if (buildingBounds == null)
                return null;

            Rect? bestBounds = null;
            var bestOverlap = 0f;
            for (var i = 0; i < buildingBounds.Count; i++)
            {
                var overlap = ComputeOverlapArea(buildingBounds[i], lotRect);
                if (overlap <= bestOverlap)
                    continue;

                bestOverlap = overlap;
                bestBounds = buildingBounds[i];
            }

            return bestBounds;
        }

        public static float ResolveHeightOffset(
            LotDecorationCategory category, CityLotDecorationScatterSettings settings) =>
            category switch
            {
                LotDecorationCategory.Tree => settings.treeHeightOffsetMeters,
                LotDecorationCategory.Foliage => settings.foliageHeightOffsetMeters,
                _ => settings.propHeightOffsetMeters
            };

        private static YardScatterRegion PickRegion(
            List<YardScatterRegion> regions,
            LotDecorationCategory category,
            System.Random rng)
        {
            if (regions.Count == 1)
                return regions[0];

            var frontCandidates = new List<YardScatterRegion>(regions.Count);
            var otherCandidates = new List<YardScatterRegion>(regions.Count);
            for (var i = 0; i < regions.Count; i++)
            {
                var region = regions[i];
                if (region.Kind == YardRegionKind.FrontYard || region.Kind == YardRegionKind.FullLot)
                    frontCandidates.Add(region);
                else
                    otherCandidates.Add(region);
            }

            var preferFront = category is LotDecorationCategory.Tree or LotDecorationCategory.Foliage;
            if (preferFront && frontCandidates.Count > 0 && rng.NextDouble() < 0.7d)
                return frontCandidates[rng.Next(frontCandidates.Count)];

            var pool = otherCandidates.Count > 0 ? otherCandidates : frontCandidates;
            return pool[rng.Next(pool.Count)];
        }

        private static bool TryPickPoint(Rect region, float jitterMeters, System.Random rng, out Vector2 point)
        {
            point = default;
            if (region.width < 0.5f || region.height < 0.5f)
                return false;

            point = new Vector2(
                region.xMin + (float)rng.NextDouble() * region.width,
                region.yMin + (float)rng.NextDouble() * region.height);

            if (jitterMeters > 0f)
            {
                point.x += (float)((rng.NextDouble() * 2d - 1d) * jitterMeters);
                point.y += (float)((rng.NextDouble() * 2d - 1d) * jitterMeters);
            }

            return region.Contains(point);
        }

        private static bool IsBlocked(Vector2 point, Rect? buildingBounds,
            CityLotDecorationScatterSettings settings, float spacing, List<Vector2> placed) =>
            (buildingBounds.HasValue &&
             IsInsideBuilding(point, buildingBounds.Value, settings.buildingClearanceMeters))
            || !HasClearance(point, spacing, placed);

        private static float ResolveScale(
            LotDecorationCategory category, CityLotDecorationScatterSettings settings, System.Random rng) =>
            category == LotDecorationCategory.Tree
                ? Mathf.Lerp(settings.treeScaleMin, settings.treeScaleMax, (float)rng.NextDouble())
                : 1f;

        private static bool IsInsideBuilding(Vector2 point, Rect buildingBounds, float clearanceMeters)
        {
            var inflated = new Rect(
                buildingBounds.xMin - clearanceMeters,
                buildingBounds.yMin - clearanceMeters,
                buildingBounds.width + clearanceMeters * 2f,
                buildingBounds.height + clearanceMeters * 2f);
            return inflated.Contains(point);
        }

        private static bool HasClearance(Vector2 point, float minSpacing, List<Vector2> placed)
        {
            var minDistSq = minSpacing * minSpacing;
            for (var i = 0; i < placed.Count; i++)
            {
                var delta = point - placed[i];
                if (delta.sqrMagnitude < minDistSq)
                    return false;
            }

            return true;
        }

        private static float ResolveDecorationYaw(
            CityLotDecorationScatterSettings settings, System.Random rng)
        {
            var yaw = (float)(rng.NextDouble() * 360d);
            if (settings.yawJitterDegrees > 0f)
                yaw += (float)((rng.NextDouble() * 2d - 1d) * settings.yawJitterDegrees);

            return yaw;
        }

        private static float ComputeOverlapArea(Rect a, Rect b)
        {
            var xMin = Mathf.Max(a.xMin, b.xMin);
            var yMin = Mathf.Max(a.yMin, b.yMin);
            var xMax = Mathf.Min(a.xMax, b.xMax);
            var yMax = Mathf.Min(a.yMax, b.yMax);
            if (xMax <= xMin || yMax <= yMin)
                return 0f;

            return (xMax - xMin) * (yMax - yMin);
        }
    }
}
