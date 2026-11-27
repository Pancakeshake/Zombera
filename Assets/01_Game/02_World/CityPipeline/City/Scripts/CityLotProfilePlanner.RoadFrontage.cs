// CityLotProfilePlanner partial: a lot that stands on its own (edge open space, service row) fronts a road, as a real one does.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityLotProfilePlanner
    {
        private const float FrontageStepMeters = 20f;
        // The lot's front edge stands this far off the road edge.
        private const float FrontageGapMeters = 3f;
        private const int FrontageSamples = 5;
        private const float FrontageLotClearanceMeters = 5f;
        private const float RowStreetWidthMeters = 7f;

        private readonly struct FrontageSite
        {
            public readonly Vector2 Centre;
            public readonly Vector2 Axis;
            public readonly Vector2 Across;

            public FrontageSite(Vector2 centre, Vector2 axis, Vector2 across)
            {
                Centre = centre;
                Axis = axis;
                Across = across;
            }
        }

        private static float RoadHalfWidth(RoadPolyline road) => Mathf.Max(3f, 0.5f * road.widthMeters);

        private static bool FindFrontageSite(LandformField ground, IReadOnlyList<RoadPolyline> roads, Vector2 target,
            float seaLevel, bool[] blocked, Vector2 half, float slopeLimit, float searchMeters, out FrontageSite site,
            bool[] fronted = null, IReadOnlyList<CityGroundLot> placed = null, IReadOnlyList<CityGroundLot> others = null,
            float seaClearance = 0f, bool planeFit = false, IReadOnlyList<RoadPolyline> crossRoads = null)
        {
            site = default;
            if (ground == null || roads == null)
                return false;
            var search = new FrontageSearch(ground, target, seaLevel, blocked, half, slopeLimit, searchMeters)
            {
                Fronted = fronted, Placed = placed, Others = others, SeaClearance = seaClearance, Roads = crossRoads ?? roads,
                PlaneFit = planeFit
            };
            for (var r = 0; r < roads.Count; r++)
                search.ScanRoad(roads[r]);
            site = search.Site;
            return search.Found;
        }

        /// <summary>A lane along a service row's front, for a place with no street of its own to front.</summary>
        public static RoadPolyline BuildServiceRowStreet(IReadOnlyList<CityGroundLot> row)
        {
            var first = row == null || row.Count == 0 ? null : row[0]?.Street;
            var last = first == null ? null : row[row.Count - 1]?.Street;
            if (first == null || last == null || first.Length != 2 || last.Length != 2)
                return null;
            var a = new Vector2(first[0][0], first[0][1]);
            var b = new Vector2(last[1][0], last[1][1]);
            var along = (b - a).normalized;
            // Street runs outline[0] -> outline[1] along +axis; the road side is -across, i.e. (axis.y, -axis.x).
            var offset = new Vector2(along.y, -along.x) * (0.5f * RowStreetWidthMeters + 1f);
            return new RoadPolyline
            {
                roadClass = RoadClass.Local,
                widthMeters = RowStreetWidthMeters, isServiceLane = true,
                pointsXZ = new List<Vector2> { a + offset, b + offset }
            };
        }

        /// <summary>True when every lot of a service row has a road along its front.</summary>
        public static bool RowFrontsRoad(IReadOnlyList<CityGroundLot> row, IReadOnlyList<RoadPolyline> roads)
        {
            for (var i = 0; row != null && i < row.Count; i++)
                if (row[i]?.Street is { Length: 2 } s &&
                    !NearAnyRoad(new Vector2(s[0][0] + s[1][0], s[0][1] + s[1][1]) * 0.5f, roads))
                    return false;
            return true;
        }

        private static bool NearAnyRoad(Vector2 p, IReadOnlyList<RoadPolyline> roads)
        {
            for (var r = 0; roads != null && r < roads.Count; r++)
            {
                var points = roads[r]?.pointsXZ;
                var reach = roads[r] == null ? 0f : RoadHalfWidth(roads[r]) + FrontageGapMeters + 3f;
                for (var i = 1; points != null && i < points.Count; i++)
                    if (PointSegmentDistanceSq(p, points[i - 1], points[i]) <= reach * reach)
                        return true;
            }

            return false;
        }

        private static bool FindServiceRowFrontage(LandformField ground, IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<CityGroundLot> placed, Vector2 target, float seaLevel, float width, out FrontageSite site)
        {
            var blocked = FrontageBlockedMask(ground, roads, placed);
            var half = new Vector2(0.5f * width + 8f, 12f);
            // Row pads are stamped level, so a hill town's row still fronts its nearest road rather than standing off it.
            // Every lot of the row fronts a road, not only the middle one (R186s s2 SmallTown_2, s3 SmallTown_7).
            var fronted = blocked == null ? null : new bool[blocked.Length];
            if (fronted != null)
                MarkRoadFrontage(ground, roads, fronted, FrontageGapMeters + 3f);
            return FindFrontageSite(ground, roads, target, seaLevel, blocked, half, ServiceSiteMaxSlopePercent,
                       ServiceSiteReachMeters, out site, fronted) ||
                   FindFrontageSite(ground, roads, target, seaLevel, blocked, half, float.MaxValue,
                       ServiceSiteReachMeters, out site, fronted);
        }

        private static bool FrontageFits(LandformField ground, FrontageSite site, float seaLevel, bool[] blocked,
            Vector2 half, float slopeLimit)
        {
            var firstZ = -half.y + ground.CellSize;
            // At least one sample per cell: 5 across a 250 m row stepped over 20 m lots (R34 s2 SmallTown_5).
            var columns = Mathf.Max(FrontageSamples, Mathf.CeilToInt(2f * half.x / ground.CellSize) + 1);
            var rows = Mathf.Max(FrontageSamples, Mathf.CeilToInt((half.y - firstZ) / ground.CellSize) + 1);
            for (var j = 0; j < rows; j++)
            {
                var z = Mathf.Lerp(firstZ, half.y, j / (rows - 1f));
                for (var i = 0; i < columns; i++)
                {
                    var x = Mathf.Lerp(-half.x, half.x, i / (columns - 1f));
                    var point = site.Centre + site.Axis * x + site.Across * z;
                    if (CellSlopePercent(ground, point, seaLevel, blocked) >= slopeLimit)
                        return false;
                }
            }

            return true;
        }

        // The cell mask misses a road passing between cell centres (R62 s2 SmallTown_2 cemetery on Highway 200012).
        private static bool CrossesRoad(FrontageSite site, Vector2 half, IReadOnlyList<RoadPolyline> roads)
        {
            for (var r = 0; roads != null && r < roads.Count; r++)
            {
                var points = roads[r]?.pointsXZ;
                for (var i = 1; points != null && i < points.Count; i++)
                    if (SegmentInSite(site, half, RoadHalfWidth(roads[r]), points[i - 1], points[i]))
                        return true;
            }

            return false;
        }

        private static bool SegmentInSite(FrontageSite site, Vector2 half, float halfRoad, Vector2 a, Vector2 b)
        {
            var reach = half.magnitude + halfRoad;
            if (PointSegmentDistanceSq(site.Centre, a, b) > reach * reach)
                return false;
            var n = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 4f));
            for (var k = 0; k <= n; k++)
            {
                var d = Vector2.Lerp(a, b, k / (float)n) - site.Centre;
                if (Mathf.Abs(Vector2.Dot(d, site.Axis)) < half.x + halfRoad &&
                    Mathf.Abs(Vector2.Dot(d, site.Across)) < half.y + halfRoad)
                    return true;
            }

            return false;
        }

        private static float[] OutlineBounds(float[][] outline)
        {
            var minX = float.MaxValue;
            var minZ = float.MaxValue;
            var maxX = float.MinValue;
            var maxZ = float.MinValue;
            for (var i = 0; i < outline.Length; i++)
            {
                minX = Mathf.Min(minX, outline[i][0]);
                minZ = Mathf.Min(minZ, outline[i][1]);
                maxX = Mathf.Max(maxX, outline[i][0]);
                maxZ = Mathf.Max(maxZ, outline[i][1]);
            }

            return new[] { minX, minZ, maxX, maxZ };
        }

        private sealed class FrontageSearch
        {
            private readonly LandformField ground;
            private readonly Vector2 target;
            private readonly float seaLevel;
            private readonly bool[] blocked;
            private readonly Vector2 half;
            private readonly float slopeLimit;
            private readonly float searchMeters;
            public float Best = float.MaxValue;
            public FrontageSite Site;
            public bool Found;
            public bool[] Fronted;
            public IReadOnlyList<CityGroundLot> Placed, Others;
            public float SeaClearance;
            public IReadOnlyList<RoadPolyline> Roads;
            public bool PlaneFit;

            private bool FrontCovered(FrontageSite site)
            {
                var n = Mathf.CeilToInt((half.x - 8f) / 10f) + 2; // a sample per 20 m lot, both row ends included
                for (var i = 0; Fronted != null && i < n; i++)
                {
                    var p = site.Centre + site.Axis * Mathf.Lerp(-half.x + 8f, half.x - 8f, i / (n - 1f)) -
                            site.Across * (half.y - 1f);
                    var x = GridX(ground, p.x);
                    var z = GridZ(ground, p.y);
                    if (x < 0 || z < 0 || x >= ground.Width || z >= ground.Height || !Fronted[z * ground.Width + x])
                        return false;
                }

                return true;
            }

            public FrontageSearch(LandformField ground, Vector2 target, float seaLevel, bool[] blocked, Vector2 half,
                float slopeLimit, float searchMeters)
            {
                this.ground = ground;
                this.target = target;
                this.seaLevel = seaLevel;
                this.blocked = blocked;
                this.half = half;
                this.slopeLimit = slopeLimit;
                this.searchMeters = searchMeters;
            }

            public void ScanRoad(RoadPolyline road)
            {
                var points = road?.pointsXZ;
                if (points == null || points.Count < 2)
                    return;
                var halfRoad = RoadHalfWidth(road);
                for (var i = 1; i < points.Count; i++)
                    ScanSegment(points[i - 1], points[i], halfRoad);
            }

            public void ScanSegment(Vector2 a, Vector2 b, float halfRoad)
            {
                var length = Vector2.Distance(a, b);
                if (length < 1f)
                    return;
                var reach = searchMeters + halfRoad + FrontageGapMeters + 2f * half.y;
                if (PointSegmentDistanceSq(target, a, b) > reach * reach)
                    return;
                var axis = (b - a) / length;
                for (var t = 0f; t <= length; t += FrontageStepMeters)
                {
                    var point = a + axis * t;
                    TryCandidate(point, axis, halfRoad);
                    TryCandidate(point, -axis, halfRoad);
                }
            }

            public void TryCandidate(Vector2 roadPoint, Vector2 axis, float halfRoad)
            {
                var across = new Vector2(-axis.y, axis.x);
                var centre = roadPoint + across * (halfRoad + FrontageGapMeters + half.y);
                var distance = Vector2.Distance(centre, target);
                if (distance > searchMeters || distance >= Best)
                    return;
                var site = new FrontageSite(centre, axis, across);
                var fits = PlaneFit
                    ? PlaneFits(ground, site, seaLevel, blocked, half, slopeLimit)
                    : FrontageFits(ground, site, seaLevel, blocked, half, slopeLimit);
                if (!fits || !FrontCovered(site))
                    return;
                // The cell mask misses a few-metre corner between cell centres (R50 s2 Village_3 cemetery on a City_1 house).
                var bounds = OutlineBounds(Corners(centre, axis, across, half.x, half.y));
                if (OverlapsPlaced(bounds, Placed) || OverlapsPlaced(bounds, Others) ||
                    NearSea(ground, bounds, seaLevel, SeaClearance) || CrossesRoad(site, half, Roads))
                    return;
                Best = distance;
                Site = site;
                Found = true;
            }
        }
    }
}
