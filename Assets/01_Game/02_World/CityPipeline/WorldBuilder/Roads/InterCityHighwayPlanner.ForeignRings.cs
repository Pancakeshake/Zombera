using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Brief 41 — inter-city highways must not drive through a THIRD city's arterial ring.
    ///     <para>
    ///     The ring rects come from the same <see cref="InterCityHighwayPlanner.ResolvePlateauRect"/> the
    ///     highway anchor uses (the city layout template, region seed and site index), so no scene lookup and
    ///     no second ring source is introduced. A link blocks every city's ring except its own two on the cost
    ///     field for the duration of its A* call, which turns a through-city shortcut into a detour.
    ///     </para>
    /// </summary>
    public sealed partial class InterCityHighwayPlanner
    {
        /// <summary>Fallback clearance beyond the anchor ring when the profile leaves it unset.</summary>
        public const float DefaultForeignRingClearanceMeters = 20f;

        /// <summary>
        ///     Collects the ring rects of every city except the link's own two, inflated by the settings'
        ///     clearance. Returns a fresh list (one per link).
        /// </summary>
        public static List<Rect> CollectForeignRingRects(
            IReadOnlyList<WorldCitySite> cities,
            InterCityHighwayAnchorSource anchors,
            LandformProfile landforms,
            RoadNetworkSettings settings,
            int siteIndexA,
            int siteIndexB)
        {
            var rings = new List<Rect>(8);
            CollectForeignRingRects(cities, anchors, landforms, settings, siteIndexA, siteIndexB, rings);
            return rings;
        }

        /// <summary>Fills <paramref name="into"/> with the link's foreign ring rects (cleared first).</summary>
        public static void CollectForeignRingRects(
            IReadOnlyList<WorldCitySite> cities,
            InterCityHighwayAnchorSource anchors,
            LandformProfile landforms,
            RoadNetworkSettings settings,
            int siteIndexA,
            int siteIndexB,
            List<Rect> into)
        {
            if (into == null)
                return;
            into.Clear();
            if (cities == null || settings == null || settings.disableForeignCityRingAvoidance)
                return;

            var clearance = settings.highwayForeignRingClearanceMeters > 0f
                ? settings.highwayForeignRingClearanceMeters
                : DefaultForeignRingClearanceMeters;
            for (var i = 0; i < cities.Count; i++)
            {
                if (i == siteIndexA || i == siteIndexB)
                    continue;
                var site = cities[i];
                if (site == null)
                    continue;
                if (!ResolvePlateauRect(anchors, i, site, landforms, out var ring))
                    continue;
                if (ring.width <= 1f || ring.height <= 1f)
                    continue;

                into.Add(Rect.MinMaxRect(
                    ring.xMin - clearance,
                    ring.yMin - clearance,
                    ring.xMax + clearance,
                    ring.yMax + clearance));
            }
        }

        /// <summary>True when the segment passes through any rect (endpoints on the boundary count).</summary>
        public static bool SegmentCrossesAnyRect(Vector2 a, Vector2 b, IReadOnlyList<Rect> rects)
        {
            for (var i = 0; rects != null && i < rects.Count; i++)
                if (SegmentIntersectsRect(a, b, rects[i]))
                    return true;
            return false;
        }

        /// <summary>True when any polyline segment passes through any rect.</summary>
        public static bool PathCrossesAnyRect(IReadOnlyList<Vector2> path, IReadOnlyList<Rect> rects)
        {
            if (path == null || rects == null || rects.Count == 0)
                return false;
            for (var i = 1; i < path.Count; i++)
                if (SegmentCrossesAnyRect(path[i - 1], path[i], rects))
                    return true;
            return false;
        }

        /// <summary>
        ///     Routes a straight chord around every rect it would cross, or returns false when no clear
        ///     corner bypass exists. With no rects the chord is returned unchanged (two points).
        /// </summary>
        public static bool TryBuildRingAvoidingChord(
            Vector2 start,
            Vector2 end,
            IReadOnlyList<Rect> rings,
            out List<Vector2> points)
        {
            points = new List<Vector2>(8) { start };
            if (rings == null || rings.Count == 0 || !SegmentCrossesAnyRect(start, end, rings))
            {
                points.Add(end);
                return true;
            }

            var guard = 0;
            while (guard++ < 12)
            {
                var from = points[points.Count - 1];
                if (!TryFindCrossedRing(from, end, rings, out var ring))
                {
                    points.Add(end);
                    return !PathCrossesAnyRect(points, rings);
                }

                if (!TryAppendCornerBypass(points, ring, end) || points.Count > 64)
                    return false;
            }

            return false;
        }

        /// <summary>
        ///     Plan-then-clear wrapper: blocks the link's foreign rings, routes exactly as
        ///     <see cref="Plan"/> does (forced chord, pinned A*, infrastructure fallback) with ring-aware
        ///     fallbacks, then restores the cost field.
        /// </summary>
        internal static void RouteLinkWithForeignRings(
            WorldCitySite siteA,
            WorldCitySite siteB,
            IReadOnlyList<WorldCitySite> cities,
            int indexA,
            int indexB,
            WorldGenerationProfile profile,
            RoadNetworkSettings settings,
            TerrainRoadCostField costField,
            IWorldTerrainQuery terrainQuery,
            LandformProfile landforms,
            LandformField landformField,
            OrogenPlan orogen,
            IWorldHydrologyQuery hydrologyQuery,
            InterCityHighwayAnchorSource anchors,
            HashSet<ulong> forceChordKeys,
            out Vector2 start,
            out Vector2 end,
            out List<Vector2> routed,
            out string failReason)
        {
            start = default;
            end = default;
            routed = null;
            failReason = null;

            var rings = CollectForeignRingRects(cities, anchors, landforms, settings, indexA, indexB);
            if (rings.Count > 0 && costField != null && costField.IsValid)
                costField.BlockCellsInRects(rings);

            try
            {
                RouteLinkCore(
                    siteA, siteB, cities, indexA, indexB, profile, settings, costField, terrainQuery,
                    landforms, landformField, orogen, hydrologyQuery, anchors, forceChordKeys, rings,
                    out start, out end, out routed, out failReason);
            }
            finally
            {
                if (rings.Count > 0 && costField != null && costField.IsValid)
                    costField.ClearBlockedCells();
            }
        }

        private static void RouteLinkCore(
            WorldCitySite siteA,
            WorldCitySite siteB,
            IReadOnlyList<WorldCitySite> cities,
            int indexA,
            int indexB,
            WorldGenerationProfile profile,
            RoadNetworkSettings settings,
            TerrainRoadCostField costField,
            IWorldTerrainQuery terrainQuery,
            LandformProfile landforms,
            LandformField landformField,
            OrogenPlan orogen,
            IWorldHydrologyQuery hydrologyQuery,
            InterCityHighwayAnchorSource anchors,
            HashSet<ulong> forceChordKeys,
            IReadOnlyList<Rect> rings,
            out Vector2 start,
            out Vector2 end,
            out List<Vector2> routed,
            out string failReason)
        {
            start = default;
            end = default;
            routed = null;
            failReason = null;
            var forcedChord = ShouldForceInfrastructureChord(forceChordKeys, indexA, indexB) &&
                TryRouteTerrainValidatedInfrastructure(
                    siteA, siteB, profile, terrainQuery, landforms, landformField, orogen, hydrologyQuery,
                    out start, out end, out routed, out failReason,
                    anchors, indexA, indexB, rings);
            if (!forcedChord)
            {
                if (!TryRoutePinnedHighway(
                        siteA, siteB, settings, costField, terrainQuery, landforms,
                        out start, out end, out routed, out failReason,
                        anchors, indexA, indexB, rings))
                {
                    var astarFailReason = failReason;
                    if (!TryRouteTerrainValidatedInfrastructure(
                            siteA, siteB, profile, terrainQuery, landforms, landformField, orogen,
                            hydrologyQuery,
                            out start, out end, out routed, out var fallbackFailReason,
                            anchors, indexA, indexB, rings))
                    {
                        failReason = astarFailReason + "/" + fallbackFailReason;
                    }
                    else
                    {
                        failReason = null;
                    }
                }
            }

            if (routed != null && routed.Count >= 2)
                routed = AvoidAllCityRings(routed, cities, anchors, landforms, settings, indexA, indexB);
        }

        /// <summary>
        ///     Final geometric gate: walks the routed polyline and reroutes any segment that still enters a
        ///     city ring. Foreign rings use the configured clearance; the link's own two use the anchor rect
        ///     itself (their endpoint anchors sit exactly on that boundary), so a pinned-endpoint excursion
        ///     cannot survive.
        /// </summary>
        public static List<Vector2> AvoidAllCityRings(
            List<Vector2> path,
            IReadOnlyList<WorldCitySite> cities,
            InterCityHighwayAnchorSource anchors,
            LandformProfile landforms,
            RoadNetworkSettings settings,
            int siteIndexA,
            int siteIndexB)
        {
            if (path == null || path.Count < 2 || cities == null || settings == null)
                return path;

            var foreignClearance = settings.highwayForeignRingClearanceMeters > 0f
                ? settings.highwayForeignRingClearanceMeters
                : DefaultForeignRingClearanceMeters;
            // The anchor rect is the arterial ring PLUS the city's flat margin, so an own-city rect is the
            // anchor rect shrunk back to the ring the metric reads. That leaves the endpoint anchor ~30 m
            // outside it, which is what lets a corner bypass start there.
            var ownInset = CityPadCoreUtility.FlatMarginMeters(landforms);
            var rects = new List<Rect>(cities.Count);
            for (var i = 0; i < cities.Count; i++)
            {
                if (cities[i] == null ||
                    !ResolvePlateauRect(anchors, i, cities[i], landforms, out var ring))
                    continue;
                if (ring.width <= 1f || ring.height <= 1f)
                    continue;
                if (i == siteIndexA || i == siteIndexB)
                {
                    var x0 = ring.xMin + ownInset;
                    var y0 = ring.yMin + ownInset;
                    var x1 = ring.xMax - ownInset;
                    var y1 = ring.yMax - ownInset;
                    if (x1 - x0 <= 1f || y1 - y0 <= 1f)
                        continue;
                    rects.Add(Rect.MinMaxRect(x0, y0, x1, y1));
                    continue;
                }

                rects.Add(Rect.MinMaxRect(
                    ring.xMin - foreignClearance, ring.yMin - foreignClearance,
                    ring.xMax + foreignClearance, ring.yMax + foreignClearance));
            }

            if (rects.Count == 0)
                return path;

            var output = new List<Vector2>(path.Count + 8) { path[0] };
            for (var i = 1; i < path.Count; i++)
            {
                var from = output[output.Count - 1];
                var to = path[i];
                if (!SegmentCrossesAnyRect(from, to, rects))
                {
                    output.Add(to);
                    continue;
                }

                if (!TryBuildRingAvoidingChord(from, to, rects, out var detour))
                    return path;
                for (var k = 1; k < detour.Count; k++)
                    output.Add(detour[k]);
            }

            return output;
        }

        /// <summary>
        ///     Removes a path's excursions through its OWN endpoint cities' rings. The pinned endpoint cells are
        ///     inward (toward the city centre), so A* can legitimately touch the ring it is leaving from or
        ///     arriving at; the metric counts that as through-city traffic because both endpoints are outside
        ///     the ring. The excursion is replaced by a corner bypass around the ring.
        /// </summary>
        internal static List<Vector2> TrimOwnRingExcursions(
            List<Vector2> path,
            InterCityHighwayAnchorSource anchors,
            int siteIndexA,
            WorldCitySite siteA,
            int siteIndexB,
            WorldCitySite siteB,
            LandformProfile landforms)
        {
            if (path == null || path.Count < 3)
                return path;

            if (ResolvePlateauRect(anchors, siteIndexA, siteA, landforms, out var ringA))
                path = TrimRingExcursionFromStart(path, ringA);
            if (ResolvePlateauRect(anchors, siteIndexB, siteB, landforms, out var ringB))
                path = TrimRingExcursionFromEnd(path, ringB);
            return path;
        }

        private static List<Vector2> TrimRingExcursionFromStart(List<Vector2> path, Rect ring)
        {
            var firstOutside = -1;
            for (var i = 1; i < path.Count; i++)
            {
                if (ring.Contains(path[i]))
                    continue;
                firstOutside = i;
                break;
            }

            if (firstOutside <= 1)
                return path;
            if (!TryBuildRingAvoidingChord(path[0], path[firstOutside], new[] { ring }, out var bypass))
                return path;

            var merged = new List<Vector2>(bypass.Count + path.Count - firstOutside);
            merged.AddRange(bypass);
            for (var i = firstOutside + 1; i < path.Count; i++)
                merged.Add(path[i]);
            return merged;
        }

        private static List<Vector2> TrimRingExcursionFromEnd(List<Vector2> path, Rect ring)
        {
            var lastOutside = -1;
            for (var i = path.Count - 2; i >= 1; i--)
            {
                if (ring.Contains(path[i]))
                    continue;
                lastOutside = i;
                break;
            }

            if (lastOutside < 0 || lastOutside >= path.Count - 2)
                return path;
            if (!TryBuildRingAvoidingChord(
                    path[lastOutside], path[path.Count - 1], new[] { ring }, out var bypass))
                return path;

            var merged = new List<Vector2>(lastOutside + bypass.Count);
            for (var i = 0; i <= lastOutside; i++)
                merged.Add(path[i]);
            for (var i = 1; i < bypass.Count; i++)
                merged.Add(bypass[i]);
            return merged;
        }

        /// <summary>
        ///     Same validation the reroll loop uses, but with the link's foreign rings blocked so a reroll
        ///     never accepts an edge the final plan cannot route.
        /// </summary>
        public static bool TryValidateEdgeAvoidingForeignRings(
            IReadOnlyList<WorldCitySite> cities,
            int siteIndexA,
            int siteIndexB,
            RoadNetworkSettings settings,
            TerrainRoadCostField costField,
            IWorldTerrainQuery terrainQuery,
            LandformProfile landforms,
            InterCityHighwayAnchorSource anchors)
        {
            if (cities == null || siteIndexA < 0 || siteIndexB < 0 ||
                siteIndexA >= cities.Count || siteIndexB >= cities.Count)
                return false;

            var siteA = cities[siteIndexA];
            var siteB = cities[siteIndexB];
            if (siteA == null || siteB == null || settings == null)
                return false;

            var rings = CollectForeignRingRects(cities, anchors, landforms, settings, siteIndexA, siteIndexB);
            if (rings.Count == 0 || costField == null || !costField.IsValid)
            {
                return TryRoutePinnedHighway(
                    siteA, siteB, settings, costField, terrainQuery, landforms,
                    out _, out _, out _, out _, anchors, siteIndexA, siteIndexB);
            }

            costField.BlockCellsInRects(rings);
            try
            {
                return TryRoutePinnedHighway(
                    siteA, siteB, settings, costField, terrainQuery, landforms,
                    out _, out _, out _, out _, anchors, siteIndexA, siteIndexB, rings);
            }
            finally
            {
                costField.ClearBlockedCells();
            }
        }

        /// <summary>
        ///     Routes one synthetic/product link with the foreign-ring blocks in force. A thin public entry
        ///     point over <see cref="TryRoutePinnedHighway"/> so a test can exercise the same A* the stage runs.
        /// </summary>
        public static bool TryRoutePinnedHighwayAvoidingForeignRings(
            IReadOnlyList<WorldCitySite> cities,
            int siteIndexA,
            int siteIndexB,
            RoadNetworkSettings settings,
            TerrainRoadCostField costField,
            out Vector2 start,
            out Vector2 end,
            out List<Vector2> routed,
            out string failReason)
        {
            start = default;
            end = default;
            routed = null;
            failReason = "uninitialized";
            if (cities == null || siteIndexA < 0 || siteIndexB < 0 ||
                siteIndexA >= cities.Count || siteIndexB >= cities.Count)
            {
                failReason = "bad_indices";
                return false;
            }

            var siteA = cities[siteIndexA];
            var siteB = cities[siteIndexB];
            if (siteA == null || siteB == null || settings == null)
            {
                failReason = "bad_sites_or_settings";
                return false;
            }

            var rings = CollectForeignRingRects(
                cities, default, null, settings, siteIndexA, siteIndexB);
            if (rings.Count == 0 || costField == null || !costField.IsValid)
            {
                return TryRoutePinnedHighway(
                    siteA, siteB, settings, costField, null, null,
                    out start, out end, out routed, out failReason,
                    default, siteIndexA, siteIndexB);
            }

            costField.BlockCellsInRects(rings);
            try
            {
                return TryRoutePinnedHighway(
                    siteA, siteB, settings, costField, null, null,
                    out start, out end, out routed, out failReason,
                    default, siteIndexA, siteIndexB, rings);
            }
            finally
            {
                costField.ClearBlockedCells();
            }
        }

        private static bool SegmentIntersectsRect(Vector2 a, Vector2 b, Rect rect)
        {
            if (rect.width <= 0f || rect.height <= 0f)
                return false;

            // Treat the rect boundary as clear: a corner bypass runs along the blocked rect's edge, which is
            // already `clearance` metres outside the city ring. Only a real entry (more than 0.5 m) counts.
            var inset = Mathf.Min(0.5f, Mathf.Min(rect.width, rect.height) * 0.25f);
            rect = Rect.MinMaxRect(
                rect.xMin + inset, rect.yMin + inset, rect.xMax - inset, rect.yMax - inset);

            if (rect.Contains(a) || rect.Contains(b))
                return true;

            var t0 = 0f;
            var t1 = 1f;
            var d = b - a;
            if (!ClipSlab(a.x, d.x, rect.xMin, rect.xMax, ref t0, ref t1))
                return false;
            if (!ClipSlab(a.y, d.y, rect.yMin, rect.yMax, ref t0, ref t1))
                return false;
            return t1 >= 0f && t0 <= 1f;
        }

        private static bool ClipSlab(
            float origin, float direction, float min, float max, ref float t0, ref float t1)
        {
            if (Mathf.Abs(direction) < 1e-6f)
                return origin >= min && origin <= max;

            var inv = 1f / direction;
            var near = (min - origin) * inv;
            var far = (max - origin) * inv;
            if (near > far)
                (near, far) = (far, near);
            t0 = Mathf.Max(t0, near);
            t1 = Mathf.Min(t1, far);
            return t0 <= t1;
        }

        private static bool TryFindCrossedRing(
            Vector2 from, Vector2 to, IReadOnlyList<Rect> rings, out Rect ring)
        {
            for (var i = 0; i < rings.Count; i++)
            {
                if (!SegmentIntersectsRect(from, to, rings[i]))
                    continue;
                ring = rings[i];
                return true;
            }

            ring = default;
            return false;
        }

        /// <summary>
        ///     Appends the shortest corner sequence around one rect. Corners sit on the blocked rect's own
        ///     boundary, which is already clear of the city ring by the configured clearance.
        /// </summary>
        private static bool TryAppendCornerBypass(
            List<Vector2> points, Rect ring, Vector2 target)
        {
            var from = points[points.Count - 1];
            var corners = new[]
            {
                new Vector2(ring.xMin, ring.yMin),
                new Vector2(ring.xMax, ring.yMin),
                new Vector2(ring.xMax, ring.yMax),
                new Vector2(ring.xMin, ring.yMax)
            };
            var inset = InsetRect(ring);

            var bestLength = float.MaxValue;
            Vector2[] best = null;
            for (var dir = -1; dir <= 1; dir += 2)
            {
                for (var startIndex = 0; startIndex < 4; startIndex++)
                {
                    for (var count = 1; count <= 3; count++)
                    {
                        var candidate = new Vector2[count];
                        var ok = true;
                        for (var k = 0; k < count && ok; k++)
                        {
                            candidate[k] = corners[WrapCorner(startIndex + dir * k)];
                            var segStart = k == 0 ? from : candidate[k - 1];
                            ok = !SegmentIntersectsRect(segStart, candidate[k], inset);
                        }

                        if (ok && !SegmentIntersectsRect(candidate[count - 1], target, inset))
                        {
                            var length = PathLength(from, candidate, count) + Vector2.Distance(
                                candidate[count - 1], target);
                            if (length >= bestLength)
                                continue;
                            bestLength = length;
                            best = candidate;
                        }
                    }
                }
            }

            if (best == null)
                return false;
            points.AddRange(best);
            return true;
        }

        private static Rect InsetRect(Rect rect)
        {
            var inset = Mathf.Min(0.25f, Mathf.Min(rect.width, rect.height) * 0.1f);
            return Rect.MinMaxRect(
                rect.xMin + inset, rect.yMin + inset, rect.xMax - inset, rect.yMax - inset);
        }

        private static int WrapCorner(int index) => ((index % 4) + 4) % 4;

        private static float PathLength(Vector2 from, Vector2[] corners, int count)
        {
            var length = 0f;
            var previous = from;
            for (var i = 0; i < count; i++)
            {
                length += Vector2.Distance(previous, corners[i]);
                previous = corners[i];
            }

            return length;
        }
    }
}



