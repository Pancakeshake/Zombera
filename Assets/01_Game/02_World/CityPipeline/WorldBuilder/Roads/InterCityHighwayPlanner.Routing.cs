using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Pinned highway routing and approach-grade checks.</summary>
    public sealed partial class InterCityHighwayPlanner
    {
        internal static bool TryRoutePinnedHighway(
            WorldCitySite siteA,
            WorldCitySite siteB,
            RoadNetworkSettings settings,
            TerrainRoadCostField costField,
            IWorldTerrainQuery terrainQuery,
            LandformProfile landforms,
            out Vector2 start,
            out Vector2 end,
            out List<Vector2> routed,
            out string failReason,
            InterCityHighwayAnchorSource anchors = default,
            int siteIndexA = 0,
            int siteIndexB = 0,
            IReadOnlyList<Rect> foreignRings = null,
            bool expandMajorAnchors = false)
        {
            start = default;
            end = default;
            routed = null;
            failReason = "uninitialized";

            if (settings == null)
            {
                failReason = "missing_settings";
                return false;
            }
            anchors = anchors.WithSettings(settings);
            if (!HasOrganicSiteAnchors(anchors, siteIndexA, siteA) ||
                !HasOrganicSiteAnchors(anchors, siteIndexB, siteB))
            {
                failReason = "no_city_highway_terminal";
                return false;
            }
            var routeObstacles = IncludeOrganicCityFootprints(foreignRings, anchors, landforms,
                siteIndexA, siteA, siteIndexB, siteB);
            var inwardPinCells = anchors.Template?.UseOrganicStreetLayout == true ? 0 : 3;

            if (costField == null || !costField.IsValid)
            {
                if (settings.fallbackToStraightPathWhenPathfindingFails)
                {
                    if (!TryResolveSafeSiteAnchor(anchors, siteIndexA, siteA, siteB.CenterXZ,
                            landforms, terrainQuery, 0, foreignRings, out start) ||
                        !TryResolveSafeSiteAnchor(anchors, siteIndexB, siteB, siteA.CenterXZ,
                            landforms, terrainQuery, 0, foreignRings, out end) ||
                        !TryBuildFallbackChord(start, end, routeObstacles, out routed))
                    {
                        failReason = "foreign_ring_chord_blocked";
                        return false;
                    }

                    failReason = null;
                    return true;
                }

                failReason = "missing_cost_field";
                return false;
            }

            var maxSlope = Mathf.Max(1f, settings.maxHighwayRoadSlopeDegrees);
            // Large regional MST edges need more expansions than local city roads.
            var routeSettings = ResolveHighwayRouteSettings(settings);
            var ownsRouteSettings = !ReferenceEquals(routeSettings, settings);
            var faceCount = expandMajorAnchors ? MaxFaceRetries * 2 : MaxFaceRetries;
            try
            {
                for (var faceA = 0; faceA < faceCount; faceA++)
                {
                    for (var faceB = 0; faceB < faceCount; faceB++)
                    {
                        // Keep retries cheap: primary pairs first, then one-sided alternates.
                        if (SkipHighwayFacePair(faceA, faceB, expandMajorAnchors))
                            continue;

                        if (!TryResolveSafeSiteAnchor(anchors, siteIndexA, siteA, siteB.CenterXZ,
                                landforms, terrainQuery, faceA, foreignRings, out start) ||
                            !TryResolveSafeSiteAnchor(anchors, siteIndexB, siteB, siteA.CenterXZ,
                                landforms, terrainQuery, faceB, foreignRings, out end))
                        {
                            failReason = "foreign_city_highway_lead";
                            continue;
                        }

                        if ((start - end).sqrMagnitude < 1f)
                        {
                            failReason = "degenerate_anchors";
                            continue;
                        }

                        costField.ClearPinnedCells();
                        costField.TryPinEndpoint(start, siteA.CenterXZ, inwardPinCells);
                        costField.TryPinEndpoint(end, siteB.CenterXZ, inwardPinCells);

                        var path = TerrainRoadPathfinder.FindPath(
                            costField, start, end, RoadClass.Highway, routeSettings, pinEndpoints: true);
                        if (path == null || path.Count < 2)
                        {
                            failReason = "astar_failed";
                            continue;
                        }

                        path = TerrainRoadPathfinder.PostProcessPath(path, settings);
                        TerrainRoadPathfinder.EnforcePinnedEnds(path, start, end);

                        // Pinned endpoint cells are inward, so A* may touch its own city's ring on the way
                        // in/out; the ring metric cannot tell that from through traffic, so trim it here.
                        path = TrimOwnRingExcursions(
                            path, anchors, siteIndexA, siteA, siteIndexB, siteB, landforms);

                        // Simplification can shave a corner back into a foreign ring; reject that candidate
                        // instead of shipping a through-city highway.
                        if (PathCrossesAnyRect(path, routeObstacles))
                        {
                            failReason = "foreign_ring_path";
                            continue;
                        }

                        if (!MeetsApproachGrade(path, costField, maxSlope, ApproachGradeMeters))
                        {
                            failReason = "approach_grade";
                            continue;
                        }

                        routed = path;
                        failReason = null;
                        costField.ClearPinnedCells();
                        return true;
                    }
                }

                if (settings.fallbackToStraightPathWhenPathfindingFails)
                {
                    var ok = TryResolveSafeSiteAnchor(anchors, siteIndexA, siteA, siteB.CenterXZ,
                                 landforms, terrainQuery, 0, foreignRings, out start) &&
                             TryResolveSafeSiteAnchor(anchors, siteIndexB, siteB, siteA.CenterXZ,
                                 landforms, terrainQuery, 0, foreignRings, out end) &&
                             TryBuildFallbackChord(start, end, routeObstacles, out routed);
                    failReason = ok ? null : "foreign_ring_chord_blocked";
                    costField.ClearPinnedCells();
                    return ok;
                }

                costField.ClearPinnedCells();
                return false;
            }
            finally
            {
                if (ownsRouteSettings && routeSettings != null)
                    Object.DestroyImmediate(routeSettings);
            }
        }

        private static bool SkipHighwayFacePair(int faceA, int faceB, bool expanded)
        {
            if (!expanded)
                return faceA > 0 && faceB > 0;

            return faceA + faceB >= MaxFaceRetries * 2;
        }

        /// <summary>
        ///     A fallback is only allowed to be a straight chord when it does not cross a foreign ring;
        ///     otherwise it is routed around the ring's corners (brief 41).
        /// </summary>
        private static bool TryBuildFallbackChord(
            Vector2 start,
            Vector2 end,
            IReadOnlyList<Rect> foreignRings,
            out List<Vector2> routed)
        {
            if (foreignRings == null || foreignRings.Count == 0)
            {
                routed = new List<Vector2>(2) { start, end };
                return true;
            }

            return TryBuildRingAvoidingChord(start, end, foreignRings, out routed);
        }

        /// <summary>
        /// Raises A* expansion budget for inter-city MST edges without mutating the shared asset permanently.
        /// </summary>
        private static RoadNetworkSettings ResolveHighwayRouteSettings(RoadNetworkSettings settings)
        {
            const int highwayMinExpandedNodes = 80000;
            if (settings.pathfindingMaxExpandedNodes >= highwayMinExpandedNodes)
                return settings;

            var clone = Object.Instantiate(settings);
            clone.pathfindingMaxExpandedNodes = highwayMinExpandedNodes;
            return clone;
        }

        private static bool MeetsApproachGrade(
            IReadOnlyList<Vector2> path,
            TerrainRoadCostField field,
            float maxSlopeDegrees,
            float approachMeters)
        {
            if (path == null || path.Count < 2 || field == null || !field.IsValid)
                return false;

            var maxRatio = Mathf.Tan(Mathf.Max(1f, maxSlopeDegrees) * Mathf.Deg2Rad);
            return MeetsApproachGradeAtEnd(path, field, maxRatio, approachMeters, fromStart: true) &&
                   MeetsApproachGradeAtEnd(path, field, maxRatio, approachMeters, fromStart: false);
        }

        private static bool MeetsApproachGradeAtEnd(
            IReadOnlyList<Vector2> path,
            TerrainRoadCostField field,
            float maxSlopeRatio,
            float approachMeters,
            bool fromStart)
        {
            var remaining = Mathf.Max(8f, approachMeters);
            if (fromStart)
            {
                for (var i = 0; i < path.Count - 1 && remaining > 0f; i++)
                {
                    if (!SegmentWithinGrade(path[i], path[i + 1], field, maxSlopeRatio, ref remaining))
                        return false;
                }

                return true;
            }

            for (var i = path.Count - 1; i > 0 && remaining > 0f; i--)
            {
                if (!SegmentWithinGrade(path[i], path[i - 1], field, maxSlopeRatio, ref remaining))
                    return false;
            }

            return true;
        }

        private static bool SegmentWithinGrade(
            Vector2 a,
            Vector2 b,
            TerrainRoadCostField field,
            float maxSlopeRatio,
            ref float remaining)
        {
            var segLen = Vector2.Distance(a, b);
            if (segLen < 0.01f)
                return true;

            if (!field.TryWorldToCell(a, out var ax, out var az) ||
                !field.TryWorldToCell(b, out var bx, out var bz))
                return false;
            if (!field.TryGetHeight(ax, az, out var ha) || !field.TryGetHeight(bx, bz, out var hb))
                return false;

            var slope = Mathf.Abs(hb - ha) / segLen;
            if (slope > maxSlopeRatio * 1.35f)
                return false;

            remaining -= segLen;
            return true;
        }
    }
}
