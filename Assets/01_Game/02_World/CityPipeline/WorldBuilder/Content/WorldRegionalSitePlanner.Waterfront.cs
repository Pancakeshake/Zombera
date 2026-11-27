using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Plans small public facilities on dry frontage and spans only independently checked waterways.
    public static partial class WorldRegionalSitePlanner
    {
        private sealed class WaterfrontCandidate
        {
            public RoadPolyline Road;
            public Vector2 Frontage;
            public Vector2 Bank;
            public Vector2 WetEnd;
            public Vector2 Waterward;
            public float WaterDepth;
            public float Score;
        }

        private static void AddWaterfrontSites(in RegionalSiteContext context, List<RegionalSite> result)
        {
            var coast = FindShoreCandidates(in context, result, WorldWaterClass.Ocean);
            if (coast.Count > 0)
            {
                AddCoastalFacilities(in context, result, coast[0]);

            }
            TryAddFerryLandings(in context, result, coast);
            var river = FindShoreCandidates(in context, result, WorldWaterClass.River);
            TryAddPedestrianCrossing(in context, result, river);
        }

        private static List<WaterfrontCandidate> FindShoreCandidates(in RegionalSiteContext context,
            IReadOnlyList<RegionalSite> sites, WorldWaterClass kind)
        {
            var candidates = new List<WaterfrontCandidate>();
            foreach (var road in context.Roads)
            {
                if (road?.pointsXZ is not { Count: >= 2 } || road.isDirtTrack)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    CollectShoreFrontages(in context, sites, road, road.pointsXZ[i - 1], road.pointsXZ[i],
                        kind, candidates);
            }

            candidates.Sort((a, b) => CompareWaterfronts(a, b));
            return candidates;
        }

        private static int CompareWaterfronts(WaterfrontCandidate a, WaterfrontCandidate b)
        {
            var order = a.Score.CompareTo(b.Score);
            if (order != 0)
                return order;
            order = a.Road.id.CompareTo(b.Road.id);
            if (order != 0)
                return order;
            order = a.Bank.x.CompareTo(b.Bank.x);
            return order != 0 ? order : a.Bank.y.CompareTo(b.Bank.y);
        }

        private static void CollectShoreFrontages(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            RoadPolyline road, Vector2 start, Vector2 end, WorldWaterClass kind, List<WaterfrontCandidate> candidates)
        {
            var delta = end - start;
            var run = delta.magnitude;
            if (run < 12f)
                return;
            var forward = delta / run;
            var side = SideOf(forward);
            var count = Mathf.Clamp(Mathf.CeilToInt(run / 44f), 1, 80);
            for (var i = 0; i < count; i++)
            {
                var frontage = start + delta * ((i + 0.5f) / count);
                if (!IsDry(in context, frontage, road.widthMeters * 0.5f) || !HasNearbyWater(in context, frontage))
                    continue;
                for (var bearing = -1; bearing <= 1; bearing++)
                {
                    var direction = RotateCampAxis(side, bearing, 5);
                    TryShoreSide(in context, sites, road, frontage, direction, kind, candidates);
                    TryShoreSide(in context, sites, road, frontage, -direction, kind, candidates);
                }
            }
        }

        private static bool HasNearbyWater(in RegionalSiteContext context, Vector2 point)
        {
            if (!TryWaterAt(in context, point, out var water))
                return false;
            return water.DistanceMeters <= 150f;
        }

        private static void TryShoreSide(in RegionalSiteContext context, IReadOnlyList<RegionalSite> sites,
            RoadPolyline road, Vector2 frontage, Vector2 side, WorldWaterClass kind, List<WaterfrontCandidate> candidates)
        {
            var candidate = new WaterfrontCandidate { Road = road, Frontage = frontage, Waterward = side };
            if (!TraceShore(in context, candidate, kind))
                return;
            candidate.Bank -= candidate.Waterward * 6f;
            if (!IsCampGround(in context, candidate.Bank) || !ClearsRegionalSites(candidate.Bank, sites, 18f))
                return;
            if (!TryFitCampPad(in context, candidate.Bank, side, 5f, 4f, 2.5f, out var pad) ||
                !CampSegmentIsWalkable(in context, frontage, candidate.Bank, 0.34f, 2f))
                return;
            var barriers = CollectCampObstacles(in context, candidate.Bank);
            if (!CampClearsTraffic(candidate.Bank, barriers, 8f) ||
                !ShoreApproachClearsOthers(in context, road, frontage, candidate.Bank))
                return;
            candidate.Score = Vector2.Distance(frontage, candidate.Bank) + pad.Rise * 10f;
            candidates.Add(candidate);
        }

        private static bool TraceShore(in RegionalSiteContext context, WaterfrontCandidate candidate, WorldWaterClass kind,
            int maximumReach = 145)
        {
            var bank = Vector2.zero;
            var firstWet = -1;
            var minimum = candidate.Road.widthMeters * 0.5f + 10f;
            for (var along = 0; along <= maximumReach; along += 3)
            {
                var point = candidate.Frontage + candidate.Waterward * along;
                if (!TryWaterAt(in context, point, out var water))
                    return false;
                if (firstWet >= 0)
                {
                    if (water.Class != kind)
                        return false;
                    if (water.DepthMeters >= 1f && along - firstWet >= 9)
                    {
                        candidate.Bank = bank;
                        candidate.WetEnd = point;
                        candidate.WaterDepth = water.DepthMeters;
                        return true;
                    }
                    continue;
                }

                if (water.Class == kind)
                {
                    if (bank == Vector2.zero || along < minimum)
                        return false;
                    firstWet = along;
                    continue;
                }
                if (water.Class != WorldWaterClass.None || water.DepthMeters > 0f)
                    return false;
                if (along >= minimum && IsDry(in context, point, 6f))
                    bank = point;
            }
            return false;
        }

        private static bool TryWaterAt(in RegionalSiteContext context, Vector2 point, out WorldWaterSample water)
        {
            var local = (point - context.Hydrology.OriginXZ) / context.Hydrology.CellSizeMeters;
            var x = Mathf.FloorToInt(local.x);
            var z = Mathf.FloorToInt(local.y);
            if (!context.Hydrology.TrySampleCell(x, z, out water))
                return false;
            return !context.Hydrology.IsMouthKeepOpen(context.Hydrology.Index(x, z));
        }

        private static bool ShoreApproachClearsOthers(in RegionalSiteContext context, RoadPolyline road,
            Vector2 from, Vector2 to)
        {
            var count = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(from, to) / 4f));
            for (var i = 1; i <= count; i++)
            {
                var point = Vector2.Lerp(from, to, (float)i / count);
                if (!ClearsForeignShoreRoutes(in context, road, point, 2f))
                    return false;
            }
            return true;
        }

        private static bool ClearsForeignShoreRoutes(in RegionalSiteContext context, RoadPolyline road, Vector2 point, float buffer)
        {
            var near = context.ShoreRoads?.Near(point, buffer);
            if (near != null)
            {
                for (var k = 0; k < near.Count; k++)
                {
                    var i = near[k];
                    var candidate = context.Roads[i];
                    if (candidate == null || candidate.id == road.id || candidate.pointsXZ == null)
                        continue;
                    var clearance = candidate.widthMeters * 0.5f + buffer;
                    if (NearShoreRouteBounds(point, context.ShoreRoadBounds[i], clearance) &&
                        !ClearsRegionalLine(point, candidate.pointsXZ, clearance))
                        return false;
                }
            }
            else
            {
                for (var i = 0; i < context.Roads.Count; i++)
                {
                    var candidate = context.Roads[i];
                    if (candidate == null || candidate.id == road.id || candidate.pointsXZ == null)
                        continue;
                    var clearance = candidate.widthMeters * 0.5f + buffer;
                    if (NearShoreRouteBounds(point, context.ShoreRoadBounds[i], clearance) &&
                        !ClearsRegionalLine(point, candidate.pointsXZ, clearance))
                        return false;
                }
            }
            var railClearance = 4f + buffer;
            for (var i = 0; i < context.ShoreRailBounds.Length; i++)
                if (NearShoreRouteBounds(point, context.ShoreRailBounds[i], railClearance) &&
                    !WaterfrontClearsRail(point, context.Railway.Links[i].Centerline, railClearance))
                    return false;
            return true;
        }

        private static bool NearShoreRouteBounds(Vector2 point, Rect bounds, float clearance)
        {
            // Keep the broad phase conservative at floating-point and grid boundaries.
            var margin = Mathf.Abs(clearance) + 0.05f;
            return point.x >= bounds.xMin - margin && point.x <= bounds.xMax + margin &&
                   point.y >= bounds.yMin - margin && point.y <= bounds.yMax + margin;
        }

        private static Rect ShoreRailBoundsXZ(IReadOnlyList<Vector3> points)
        {
            if (points.Count == 0)
                return default;
            var first = points[0];
            var min = new Vector2(first.x, first.z);
            var max = min;
            for (var i = 1; i < points.Count; i++)
            {
                var point = new Vector2(points[i].x, points[i].z);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static bool WaterfrontClearsRail(Vector2 point, IReadOnlyList<Vector3> rail, float buffer)
        {
            for (var i = 1; i < rail.Count; i++)
            {
                var a = rail[i - 1];
                var b = rail[i];
                if (CampDistanceToSegmentSq(point, new Vector2(a.x, a.z), new Vector2(b.x, b.z)) < buffer * buffer)
                    return false;
            }
            return true;
        }

        private static void AddCoastalFacilities(in RegionalSiteContext context, List<RegionalSite> result,
            WaterfrontCandidate first)
        {
            var parts = new List<RegionalSitePart>();
            var waterReach = first.WetEnd - first.Bank;
            var length = waterReach.magnitude;
            if (length <= 45f && WaterfrontSupports(in context, first, first.Bank, first.WetEnd, 2.5f))
            {
                parts.Add(new RegionalSitePart("FishingPier", "Fishing pier deck",
                    GroundOutline((first.Bank + first.WetEnd) * 0.5f, first.Waterward, 4f, length)));
            }
            if (parts.Count > 0)
                result.Add(WaterfrontSite(in context, first, RegionalSiteKind.FishingPier, parts, "FootPath",
                    new[] { first.Frontage, first.Bank }));
            TryAddBoatRamp(in context, result, first);
            TryAddMarina(in context, result, first);
            TryAddLeveePath(in context, result, first);
        }

        private static void TryAddBoatRamp(in RegionalSiteContext context, List<RegionalSite> result,
            WaterfrontCandidate first)
        {
            var side = SideOf(first.Waterward) * 13f;
            var bank = first.Bank + side;
            var wet = first.WetEnd + side;
            var frontage = first.Frontage + side;
            if (!ShoreRampFits(in context, first, frontage, bank, wet))
                return;
            var length = Vector2.Distance(bank, wet);
            var parts = new List<RegionalSitePart>
            {
                new("BoatRamp", "Public boat ramp", GroundOutline((bank + wet) * 0.5f, first.Waterward, 6f, length))
            };
            var site = new WaterfrontCandidate { Road = first.Road, Bank = bank, Frontage = frontage };
            result.Add(WaterfrontSite(in context, site, RegionalSiteKind.BoatRamp, parts, "Driveway",
                new[] { frontage, bank }));
        }

        private static bool ShoreRampFits(in RegionalSiteContext context, WaterfrontCandidate first,
            Vector2 frontage, Vector2 bank, Vector2 wet)
        {
            var length = Vector2.Distance(bank, wet);
            if (length < 6f || length > 32f || !CampSegmentIsWalkable(in context, frontage, bank, 0.16f, 3f))
                return false;
            if (!TryWaterAt(in context, wet, out var end) || end.Class != WorldWaterClass.Ocean ||
                end.DepthMeters < 0.8f)
                return false;
            var grade = (HeightAt(in context, bank) - (end.SurfaceWorldY - 0.8f)) / length;
            return grade >= 0.04f && grade <= 0.18f &&
                   WaterfrontSupports(in context, first, bank, wet, 3.25f);
        }

        private static void TryAddMarina(in RegionalSiteContext context, List<RegionalSite> result, WaterfrontCandidate shore)
        {
            var side = SideOf(shore.Waterward) * -21f;
            var bank = shore.Bank + side;
            var front = shore.Frontage + side;
            var inner = shore.WetEnd + side;
            var outer = inner + shore.Waterward * 12f;
            if (!IsDry(in context, bank, 6f) || !CampSegmentIsWalkable(in context, front, bank, 0.14f, 2f) ||
                !ClearsRegionalSites(bank, result, 5f) || !WaterfrontSupports(in context, shore, bank, outer, 3f) ||
                !MarinaHasNavigableBasin(in context, shore.Waterward, inner))
                return;

            var outline = GroundOutline((bank + outer) * 0.5f, shore.Waterward, 5f, Vector2.Distance(bank, outer));
            result.Add(new RegionalSite(CreateSiteId(context.Seed, RegionalSiteKind.Marina, shore.Road.id),
                RegionalSiteKind.Marina, bank, outline,
                new[] { new RegionalSitePart("Marina", "Public mooring dock", outline) },
                new[] { new RegionalAccess("FootPath", shore.Road.id, new[] { front, bank }) }));
        }

        private static bool MarinaHasNavigableBasin(in RegionalSiteContext context, Vector2 direction, Vector2 inner)
        {
            var side = SideOf(direction);
            for (var along = 0; along <= 4; along++)
            for (var across = -2; across <= 2; across++)
            {
                var q = inner + direction * along * 5f + side * across * 5f;
                if (!SuitableFerryWater(in context, q))
                    return false;
            }

            return true;
        }

        private static void TryAddLeveePath(in RegionalSiteContext context, List<RegionalSite> result,
            WaterfrontCandidate first)
        {
            var side = SideOf(first.Waterward);
            var start = first.Bank - first.Waterward * 7f - side * 22f;
            var end = first.Bank - first.Waterward * 7f + side * 22f;
            if (!CampSegmentIsWalkable(in context, start, end, 0.14f, 2.5f) ||
                !CampSegmentIsWalkable(in context, first.Frontage, start, 0.14f, 2f) ||
                !ShoreApproachClearsOthers(in context, first.Road, start, end))
                return;
            var center = (start + end) * 0.5f;
            var outline = GroundOutline(center, side, 3f, Vector2.Distance(start, end));
            result.Add(new RegionalSite(CreateSiteId(context.Seed, RegionalSiteKind.LeveePath, first.Road.id),
                RegionalSiteKind.LeveePath, center, outline,
                new[] { new RegionalSitePart("LeveePath", "Shore footpath", outline) },
                new[] { new RegionalAccess("FootPath", first.Road.id, new[] { first.Frontage, start, end }) }));
        }

        private static RegionalSite WaterfrontSite(in RegionalSiteContext context, WaterfrontCandidate candidate,
            RegionalSiteKind kind, List<RegionalSitePart> parts, string accessKind, Vector2[] approach) =>
            new(CreateSiteId(context.Seed, kind, candidate.Road.id), kind, candidate.Bank, Envelope(parts),
                parts.AsReadOnly(), new[] { new RegionalAccess(accessKind, candidate.Road.id, approach) });

        private static bool WaterfrontSupports(in RegionalSiteContext context, WaterfrontCandidate candidate,
            Vector2 bank, Vector2 wet, float halfWidth)
        {
            var side = SideOf((wet - bank).normalized) * halfWidth;
            var count = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(bank, wet) / 3f));
            for (var i = 0; i <= count; i++)
            {
                var point = Vector2.Lerp(bank, wet, (float)i / count);
                if (!TryWaterAt(in context, point - side, out _) || !TryWaterAt(in context, point + side, out _) ||
                    !ClearsForeignShoreRoutes(in context, candidate.Road, point, halfWidth + 1f))
                    return false;
            }
            return true;
        }
    }
}
