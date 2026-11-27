// CityLotProfilePlanner partial: where a fallback service row stands (dry, gentle ground near the centre).
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityLotProfilePlanner
    {
        private const float ServiceSiteReachMeters = 400f;
        // Each 1 % of slope under the row's worst lot costs as much as 10 m of extra walk from the centre.
        private const float ServiceSiteSlopeCostMeters = 10f;
        private const float ServiceSiteMaxSlopePercent = 12f;
        private const float ServiceSiteSteepPenalty = 10000f;
        private const float ServiceRowRoadClearanceMeters = 25f;
        private const float ServiceRowLotClearanceMeters = 15f;

        public static int ServiceCount(CitySiteType siteType) => RequiredServices(siteType).Length;

        /// <summary>Grid cells a fallback service row must not stand on: within 25 m of a road centreline, or within 15 m of an existing lot.</summary>
        public static bool[] ServiceBlockedMask(LandformField ground, IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<CityGroundLot> lots)
        {
            if (ground == null)
                return null;
            var mask = new bool[ground.Width * ground.Height];
            MarkRoads(ground, roads, mask, ServiceRowRoadClearanceMeters);
            MarkLots(ground, lots, mask, ServiceRowLotClearanceMeters);
            return mask;
        }

        /// <summary>Grid cells a lot fronting a road must keep off: the road edge plus 1 m, and 5 m round existing lots.</summary>
        private static bool[] FrontageBlockedMask(LandformField ground, IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<CityGroundLot> lots, IReadOnlyList<CityGroundLot> others = null)
        {
            if (ground == null)
                return null;
            var mask = new bool[ground.Width * ground.Height];
            MarkRoadFrontage(ground, roads, mask);
            MarkLots(ground, lots, mask, FrontageLotClearanceMeters);
            MarkLots(ground, others, mask, FrontageLotClearanceMeters);
            return mask;
        }

        private static void MarkRoads(LandformField ground, IReadOnlyList<RoadPolyline> roads, bool[] mask,
            float clearance)
        {
            if (roads == null)
                return;
            for (var r = 0; r < roads.Count; r++)
                MarkRoad(ground, roads[r], mask, clearance);
        }

        private static void MarkRoadFrontage(LandformField ground, IReadOnlyList<RoadPolyline> roads, bool[] mask,
            float extra = 1f)
        {
            if (roads == null)
                return;
            for (var r = 0; r < roads.Count; r++)
                if (roads[r] != null)
                    MarkRoad(ground, roads[r], mask, RoadHalfWidth(roads[r]) + extra);
        }

        private static void MarkRoad(LandformField ground, RoadPolyline road, bool[] mask, float clearance)
        {
            var points = road?.pointsXZ;
            if (points == null || points.Count < 2)
                return;
            for (var i = 1; i < points.Count; i++)
                MarkRoadSegment(ground, points[i - 1], points[i], mask, clearance);
        }

        private static void MarkRoadSegment(LandformField ground, Vector2 a, Vector2 b, bool[] mask, float clearance)
        {
            var x0 = Mathf.Clamp(GridX(ground, Mathf.Min(a.x, b.x) - clearance), 0, ground.Width - 1);
            var x1 = Mathf.Clamp(GridX(ground, Mathf.Max(a.x, b.x) + clearance), 0, ground.Width - 1);
            var z0 = Mathf.Clamp(GridZ(ground, Mathf.Min(a.y, b.y) - clearance), 0, ground.Height - 1);
            var z1 = Mathf.Clamp(GridZ(ground, Mathf.Max(a.y, b.y) + clearance), 0, ground.Height - 1);
            var reachSq = clearance * clearance;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                if (PointSegmentDistanceSq(ground.CellCenterXZ(x, z), a, b) <= reachSq)
                    mask[z * ground.Width + x] = true;
            }
        }

        private static void MarkLots(LandformField ground, IReadOnlyList<CityGroundLot> lots, bool[] mask,
            float clearance)
        {
            if (lots == null)
                return;
            for (var i = 0; i < lots.Count; i++)
            {
                var bounds = lots[i]?.Bounds;
                if (bounds == null || bounds.Length != 4)
                    continue;
                MarkLot(ground, bounds, mask, clearance);
            }
        }

        private static void MarkLot(LandformField ground, float[] bounds, bool[] mask,
            float clearance)
        {
            var minX = bounds[0] - clearance;
            var minZ = bounds[1] - clearance;
            var maxX = bounds[2] + clearance;
            var maxZ = bounds[3] + clearance;
            var x0 = Mathf.Clamp(GridX(ground, minX), 0, ground.Width - 1);
            var x1 = Mathf.Clamp(GridX(ground, maxX), 0, ground.Width - 1);
            var z0 = Mathf.Clamp(GridZ(ground, minZ), 0, ground.Height - 1);
            var z1 = Mathf.Clamp(GridZ(ground, maxZ), 0, ground.Height - 1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var c = ground.CellCenterXZ(x, z);
                if (c.x >= minX && c.x <= maxX && c.y >= minZ && c.y <= maxZ)
                    mask[z * ground.Width + x] = true;
            }
        }

        private static int GridX(LandformField ground, float worldX) =>
            Mathf.FloorToInt((worldX - ground.OriginXZ.x) / ground.CellSize);

        private static int GridZ(LandformField ground, float worldZ) =>
            Mathf.FloorToInt((worldZ - ground.OriginXZ.y) / ground.CellSize);

        private static float PointSegmentDistanceSq(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            var t = lengthSq > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSq) : 0f;
            return (p - (a + ab * t)).sqrMagnitude;
        }

        /// <summary>Nearest gentle dry ground that fits the whole row, else the settlement centre.</summary>
        private static Vector2 ServiceSite(LandformField ground, Vector2 center, float seaLevel, Vector2 axis,
            int count, bool[] blocked = null, IReadOnlyList<RoadPolyline> roads = null)
        {
            if (ground == null)
                return center;
            // A village inside a city's fringe may find no clear ground within 400 m: look twice as far before giving up.
            return ServiceSite(ground, center, seaLevel, axis, count, blocked, ServiceSiteReachMeters, out var site, roads) ||
                   ServiceSite(ground, center, seaLevel, axis, count, blocked, 2f * ServiceSiteReachMeters, out site, roads)
                ? site
                : center;
        }

        private static bool ServiceSite(LandformField ground, Vector2 center, float seaLevel, Vector2 axis, int count,
            bool[] blocked, float reachMeters, out Vector2 best, IReadOnlyList<RoadPolyline> roads = null)
        {
            var reach = Mathf.CeilToInt(reachMeters / ground.CellSize);
            best = center;
            var bestScore = float.MaxValue;
            for (var dz = -reach; dz <= reach; dz++)
            for (var dx = -reach; dx <= reach; dx++)
            {
                var offset = new Vector2(dx, dz) * ground.CellSize;
                var distance = offset.magnitude;
                if (distance > reachMeters)
                    continue;
                var site = center + offset;
                var score = CandidateScore(ground, site, distance, seaLevel, axis, count, blocked);
                // The mask holds only town roads; a row across a world road is no site (R67 s2 Village_15 on arterial 10017).
                if (score >= bestScore || CrossesRoad(new FrontageSite(site, axis, new Vector2(-axis.y, axis.x)),
                        new Vector2(0.5f * (count - 1) * ServiceRowSpacingMeters + 8f, 12f), roads))
                    continue;
                bestScore = score;
                best = site;
            }

            return bestScore < float.MaxValue;
        }

        private static float CandidateScore(LandformField ground, Vector2 site, float distance, float seaLevel,
            Vector2 axis, int count, bool[] blocked)
        {
            var worst = RowSlopePercent(ground, site, seaLevel, axis, count, blocked);
            if (worst == float.MaxValue)
                return float.MaxValue;
            return distance + worst * ServiceSiteSlopeCostMeters +
                   (worst > ServiceSiteMaxSlopePercent ? ServiceSiteSteepPenalty : 0f);
        }

        private static float RowSlopePercent(LandformField ground, Vector2 site, float seaLevel, Vector2 axis,
            int count, bool[] blocked)
        {
            var worst = 0f;
            for (var i = 0; i < count; i++)
            {
                var p = site + axis * ((i - (count - 1) * 0.5f) * ServiceRowSpacingMeters);
                var s = CellSlopePercent(ground, p, seaLevel, blocked);
                if (s == float.MaxValue)
                    return float.MaxValue;
                worst = Mathf.Max(worst, s);
            }

            return worst;
        }

        private static float CellSlopePercent(LandformField ground, Vector2 p, float seaLevel, bool[] blocked = null)
        {
            var x = Mathf.FloorToInt((p.x - ground.OriginXZ.x) / ground.CellSize);
            var z = Mathf.FloorToInt((p.y - ground.OriginXZ.y) / ground.CellSize);
            if (x < 1 || z < 1 || x > ground.Width - 2 || z > ground.Height - 2)
                return float.MaxValue;
            if (blocked != null && blocked[z * ground.Width + x])
                return float.MaxValue;
            var h = ground.WorldHeights;
            var w = ground.Width;
            if (h[z * w + x] < seaLevel + 0.5f)
                return float.MaxValue;
            var gx = (h[z * w + x + 1] - h[z * w + x - 1]) / (2f * ground.CellSize);
            var gz = (h[(z + 1) * w + x] - h[(z - 1) * w + x]) / (2f * ground.CellSize);
            return Mathf.Sqrt(gx * gx + gz * gz) * 100f;
        }
    }
}
