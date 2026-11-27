using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    public static partial class HillsideDistrictPlanner
    {
        private static void AddWalls(LandformField field, District district)
        {
            for (var b = 0; b < district.Benches.Count; b++)
            {
                var bench = district.Benches[b];
                var level = bench.Heights[0];
                var wall = new Wall();
                for (var i = 0; i < bench.Points.Count; i++)
                {
                    var point = bench.Points[i] + bench.Downhills[i] * (StreetWidthMeters * 0.5f + 0.5f);
                    wall.Points.Add(point);
                    wall.Heights.Add(Mathf.Max(0f, level - Sample(field, point)));
                }

                district.Walls.Add(wall);
            }
        }

        private static void AddStairs(District district)
        {
            for (var b = 0; b + 1 < district.Benches.Count; b++)
            {
                var upper = district.Benches[b];
                var lower = district.Benches[b + 1];
                var steps = Mathf.Max(1, Mathf.CeilToInt(
                    Mathf.Abs(upper.Heights[0] - lower.Heights[0]) / StairRiserMeters));
                // R186j: a bench shorter than the spacing still gets a stair at each end.
                var spacing = Mathf.Max(1f, Mathf.Min(StairSpacingMeters, upper.LengthMeters));
                for (var along = 0f; along <= upper.LengthMeters; along += spacing)
                {
                    var upPoint = PointAtDistance(upper.Points, along);
                    var downPoint = PointAtDistance(lower.Points,
                        along / Mathf.Max(1f, upper.LengthMeters) * lower.LengthMeters);
                    district.Stairs.Add(new Stairs
                    {
                        Points = new List<Vector2> { downPoint, upPoint },
                        Steps = steps,
                        Pair = b,
                        AlongMeters = along
                    });
                }
            }
        }

        private static void AddStreets(District district, Plan plan)
        {
            for (var b = 0; b < district.Benches.Count; b++)
            {
                var bench = district.Benches[b];
                var road = new RoadPolyline
                {
                    id = BenchStreetIdBase + district.Id * 16 + b,
                    roadClass = RoadClass.Local,
                    widthMeters = StreetWidthMeters,
                    profileY = new List<float>()
                };
                for (var i = 0; i < bench.Points.Count; i++)
                {
                    if (i > 0 && Vector2.Distance(bench.Points[i], road.pointsXZ[^1]) < 0.5f)
                        continue;
                    road.pointsXZ.Add(bench.Points[i]);
                    road.profileY.Add(bench.Heights[i]);
                }

                if (road.pointsXZ.Count >= 2)
                    plan.Roads.Add(road);
                AddBenchBackLane(district, bench, b, plan);
            }
        }

        private static void AddBenchBackLane(District district, Bench bench, int benchIndex, Plan plan)
        {
            var lane = new RoadPolyline
            {
                id = BackLaneIdBase + district.Id * 16 + benchIndex,
                roadClass = RoadClass.Local,
                widthMeters = 6f,
                profileY = new List<float>()
            };
            var backs = new List<Vector2>();
            for (var i = 0; i < bench.Points.Count; i++)
            {
                var point = bench.Points[i] - bench.Downhills[i] *
                    (StreetWidthMeters + LotDepthMeters);
                backs.Add(point);
                lane.pointsXZ.Add(point);
                lane.profileY.Add(bench.Heights[i]);
            }

            if (lane.pointsXZ.Count >= 2)
                plan.Roads.Add(lane);
            for (var end = 0; end < 2; end++)
            {
                var at = end == 0 ? 0 : bench.Points.Count - 1;
                var connector = new RoadPolyline
                {
                    id = LaneConnectorIdBase + district.Id * 16 + benchIndex * 2 + end,
                    roadClass = RoadClass.Local,
                    widthMeters = 6f,
                    profileY = new List<float> { bench.Heights[at], bench.Heights[at] }
                };
                connector.pointsXZ.Add(bench.Points[at]);
                connector.pointsXZ.Add(backs[at]);
                plan.Roads.Add(connector);
            }
        }

        /// <summary>
        ///     Joins the district to the first street the route meets, on the shortest dry route that
        ///     holds the access grade, with at most four switchback pairs, and never across its own
        ///     lots or retaining walls. A switchback that cannot stay clear falls back to a straight
        ///     stem within the street grade limit. Returns false when neither exists.
        /// </summary>
        private static bool AddAccess(LandformField field, InlandWaterFootprintPlan water, float seaLevel,
            District district, IReadOnlyList<RoadPolyline> roads, Plan plan, float gradeLimit)
        {
            if (roads == null || roads.Count == 0)
                return false;
            var best = (Route: (List<Vector2>)null, Length: float.MaxValue, Hairpins: 0);
            foreach (var bench in district.Benches)
            {
                for (var end = 0; end < 2; end++)
                {
                    var anchor = end == 0 ? bench.Points[0] : bench.Points[^1];
                    var nearest = NearestRoadPoint(anchor, water, field, seaLevel, roads);
                    if (!nearest.HasValue)
                        continue;
                    if (!TryBuildAccessRoute(field, water, seaLevel, district, plan, roads, nearest.Value, anchor,
                            gradeLimit, out var route, out var hairpins))
                        continue;
                    // The route was built from the street to the bench; the access runs bench first
                    // and stops at the first street it meets, so the two share a junction there.
                    route.Reverse();
                    if (route.Count < 2)
                        continue;
                    var length = Length(route);
                    if (length >= best.Length)
                        continue;
                    best = (route, length, hairpins);
                }
            }

            if (best.Route == null)
                return false;
            district.Access = best.Route;
            district.AccessHairpins = best.Hairpins;
            district.AccessLengthMeters = best.Length;
            var total = Mathf.Max(1f, best.Length);
            var startHeight = Sample(field, best.Route[0]);
            var endHeight = Sample(field, best.Route[^1]);
            var heights = new List<float> { startHeight };
            var travelled = 0f;
            for (var i = 1; i < best.Route.Count; i++)
            {
                travelled += Vector2.Distance(best.Route[i - 1], best.Route[i]);
                heights.Add(Mathf.Lerp(startHeight, endHeight, travelled / total));
            }

            district.AccessProfile = heights;
            var road = new RoadPolyline
            {
                id = AccessRoadIdBase + district.Id,
                roadClass = RoadClass.Local,
                widthMeters = StreetWidthMeters,
                profileY = new List<float>(heights)
            };
            road.pointsXZ.AddRange(best.Route);
            plan.Roads.Add(road);
            return true;
        }

        private static Vector2? NearestRoadPoint(Vector2 anchor, InlandWaterFootprintPlan water,
            LandformField field, float seaLevel, IReadOnlyList<RoadPolyline> roads)
        {
            var best = float.MaxValue;
            var point = Vector2.zero;
            var found = false;
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                if (points == null)
                    continue;
                for (var i = 0; i < points.Count; i++)
                {
                    var distance = Vector2.Distance(points[i], anchor);
                    if (distance >= best || !DryLine(points[i], anchor, water, field, seaLevel))
                        continue;
                    best = distance;
                    point = points[i];
                    found = true;
                }
            }

            return found ? point : null;
        }

        private static bool TryBuildAccessRoute(LandformField field, InlandWaterFootprintPlan water,
            float seaLevel, District district, Plan plan, IReadOnlyList<RoadPolyline> roads, Vector2 start,
            Vector2 end, float gradeLimit, out List<Vector2> route, out int hairpins)
        {
            route = null;
            hairpins = 0;
            var run = Vector2.Distance(start, end);
            if (run < 1f)
                return false;
            var direct = Mathf.Abs(Sample(field, end) - Sample(field, start)) / run;
            var stemLimit = Mathf.Min(gradeLimit, 0.10f);
            var need = direct / AccessGrade * run;
            var segments = Mathf.Clamp(Mathf.CeilToInt(need / run), 1, MaxAccessHairpins + 1);
            var proposed = new List<Vector2> { start };
            if (segments == 1 || need > run * segments)
            {
                if (direct > stemLimit)
                    return false;
                proposed.Add(end);
                hairpins = 0;
            }
            else
            {
                var step = run / segments;
                var leg = need / segments;
                var amplitude = Mathf.Sqrt(Mathf.Max(0f, leg * leg - step * step));
                var direction = (end - start) / run;
                var normal = new Vector2(-direction.y, direction.x);
                for (var k = 1; k < segments; k++)
                    proposed.Add(Vector2.Lerp(start, end, k / (float)segments) +
                                 normal * (k % 2 == 0 ? -amplitude : amplitude));
                proposed.Add(end);
                hairpins = segments - 1;
                if (amplitude > run || amplitude < 0.5f || RouteCrosses(proposed))
                    hairpins = -1;
            }

            if (hairpins >= 0 && RouteClear(field, water, seaLevel, district, plan, proposed, end))
            {
                route = proposed;
                return true;
            }

            // A switchback that cannot stay clear gets a straight stem, but only while the stem
            // itself is within the town's street grade limit.
            if (direct > stemLimit)
                return false;
            var stem = new List<Vector2> { start, end };
            if (!RouteClear(field, water, seaLevel, district, plan, stem, end))
                return false;
            route = stem;
            hairpins = 0;
            return true;
        }

        /// <summary>No access segment may cross a lot or a retaining wall of its own district.</summary>
        private static bool SegmentHitsDistrict(District district, Plan plan, Vector2 a, Vector2 b, Vector2 anchor)
        {
            var low = BlockIdBase + district.Id * 16;
            var high = low + 16;
            for (var e = 0; e < plan.Planned.Count; e++)
            {
                var block = plan.Planned[e].Block;
                if (block.id < low || block.id >= high)
                    continue;
                foreach (var lot in plan.Planned[e].Lots)
                    if (lot.Outline != null && SegmentCrossesPolygon(a, b, lot.Outline))
                        return true;
            }

            for (var w = 0; w < district.Walls.Count; w++)
            {
                var points = district.Walls[w].Points;
                for (var i = 1; i < points.Count; i++)
                {
                    if (Vector2.Distance(points[i], anchor) < 12f ||
                        Vector2.Distance(points[i - 1], anchor) < 12f)
                        continue;
                    if (SegmentsCross(a, b, points[i - 1], points[i]))
                        return true;
                }
            }

            for (var benchIndex = 0; benchIndex < district.Benches.Count; benchIndex++)
            {
                var points = district.Benches[benchIndex].Points;
                for (var i = 1; i < points.Count; i++)
                {
                    if (Vector2.Distance(points[i], anchor) < 12f ||
                        Vector2.Distance(points[i - 1], anchor) < 12f)
                        continue;
                    if (SegmentsCross(a, b, points[i - 1], points[i]))
                        return true;
                }
            }

            return false;
        }

        private static bool RouteCrosses(List<Vector2> route)
        {
            for (var i = 1; i < route.Count; i++)
            for (var j = i + 2; j < route.Count; j++)
                if (SegmentsCross(route[i - 1], route[i], route[j - 1], route[j]))
                    return true;
            return false;
        }

        private static bool SegmentCrossesPolygon(Vector2 a, Vector2 b, float[][] polygon)
        {
            if (polygon == null || polygon.Length < 3)
                return false;
            if (InsideJagged(a, polygon) || InsideJagged(b, polygon))
                return true;
            for (var i = 0; i < polygon.Length; i++)
            {
                var c = new Vector2(polygon[i][0], polygon[i][1]);
                var next = polygon[(i + 1) % polygon.Length];
                var d = new Vector2(next[0], next[1]);
                if (SegmentsCross(a, b, c, d))
                    return true;
            }

            return false;
        }

        private static bool InsideJagged(Vector2 point, float[][] polygon)
        {
            var inside = false;
            var j = polygon.Length - 1;
            for (var i = 0; i < polygon.Length; i++)
            {
                var xi = polygon[i][0];
                var zi = polygon[i][1];
                var xj = polygon[j][0];
                var zj = polygon[j][1];
                if ((zi > point.y) != (zj > point.y) &&
                    point.x < (xj - xi) * (point.y - zi) / (zj - zi) + xi)
                    inside = !inside;
                j = i;
            }

            return inside;
        }

        private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var ab = b - a;
            var cd = d - c;
            var den = ab.x * cd.y - ab.y * cd.x;
            if (Mathf.Abs(den) < 1e-6f)
                return false;
            var ca = c - a;
            var t = (ca.x * cd.y - ca.y * cd.x) / den;
            var u = (ca.x * ab.y - ca.y * ab.x) / den;
            return t > 1e-4f && t < 1f - 1e-4f && u > 1e-4f && u < 1f - 1e-4f;
        }

        private static void AddLots(LandformField field, InlandWaterFootprintPlan water, District district,
            int benchIndex, IReadOnlyList<CityNamedArea> blocks, Plan plan)
        {
            var bench = district.Benches[benchIndex];
            var lotDepth = Mathf.Min(LotDepthMeters, bench.DepthMeters - StreetWidthMeters - 2f);
            if (lotDepth < 12f)
                return;
            var count = Mathf.Max(1, Mathf.FloorToInt(bench.LengthMeters / LotWidthMeters));
            var width = bench.LengthMeters / count;
            var block = new CityNamedArea
            {
                id = BlockIdBase + district.Id * 16 + benchIndex,
                displayName = "Hillside",
                clusterName = string.Empty,
                districtType = CityDistrictType.Residential,
                cityCenterXZ = blocks[0].cityCenterXZ,
                roundedCorners = CityBlockCornerMask.None,
                gridX = blocks[0].gridX + benchIndex,
                gridZ = blocks[0].gridZ,
                streetFirst = false
            };
            var lots = new List<CityGroundLot>();
            var outline = new List<Vector2>();
            for (var i = 0; i < count; i++)
            {
                var from = i * width;
                var to = from + width;
                var start = PointAtDistance(bench.Points, from);
                var end = PointAtDistance(bench.Points, to);
                var startDown = DownhillNear(bench, from);
                var endDown = DownhillNear(bench, to);
                var streetStart = start - startDown * (StreetWidthMeters * 0.5f);
                var streetEnd = end - endDown * (StreetWidthMeters * 0.5f);
                var backStart = streetStart - startDown * lotDepth;
                var backEnd = streetEnd - endDown * lotDepth;
                var corners = new[] { streetStart, streetEnd, backEnd, backStart };
                if (CityLotProfilePlanner.IsFloodplain(Jagged(corners), water?.SourcePlan, field, field))
                    continue;
                if (LotBlocked(corners, blocks, plan))
                    continue;
                if (LotsOverlap(lots, corners))
                    continue;
                lots.Add(new CityGroundLot
                {
                    Bounds = BoundsOf(corners),
                    Outline = Jagged(corners),
                    Face = Cardinal(startDown),
                    Street = new[] { new[] { streetStart.x, streetStart.y }, new[] { streetEnd.x, streetEnd.y } },
                    DistrictType = CityDistrictType.Residential,
                    StreetFirst = true
                });
                if (i == 0)
                {
                    outline.Add(backStart);
                    outline.Add(streetStart);
                }

                if (i == count - 1)
                {
                    outline.Add(streetEnd);
                    outline.Add(backEnd);
                }
            }

            if (outline.Count < 3)
                return;
            block.outlineXZ = outline.ToArray();
            block.boundsXZ = Rect.MinMaxRect(outline[0].x, outline[0].y, outline[0].x, outline[0].y);
            for (var i = 1; i < outline.Count; i++)
                block.boundsXZ = Rect.MinMaxRect(
                    Mathf.Min(block.boundsXZ.xMin, outline[i].x),
                    Mathf.Min(block.boundsXZ.yMin, outline[i].y),
                    Mathf.Max(block.boundsXZ.xMax, outline[i].x),
                    Mathf.Max(block.boundsXZ.yMax, outline[i].y));
            block.centerXZ = block.boundsXZ.center;
            block.areaSquareMeters = block.boundsXZ.width * block.boundsXZ.height;
            block.OpenFrontage = new[] { outline[1], outline[2], outline[2], outline[3] };
            block.LotSizeScale = 1f;
            plan.Planned.Add((block, lots));
        }

        private static Vector2 DownhillNear(Bench bench, float distance)
        {
            var at = Mathf.Clamp(Mathf.RoundToInt(distance / Mathf.Max(0.1f, bench.LengthMeters) *
                                                  (bench.Points.Count - 1)), 0, bench.Points.Count - 1);
            return bench.Downhills[at];
        }

        private static Vector2 PointAtDistance(List<Vector2> points, float distance)
        {
            if (points.Count == 0)
                return Vector2.zero;
            var remaining = distance;
            for (var i = 1; i < points.Count; i++)
            {
                var run = Vector2.Distance(points[i - 1], points[i]);
                if (remaining <= run)
                    return Vector2.Lerp(points[i - 1], points[i], remaining / Mathf.Max(0.01f, run));
                remaining -= run;
            }

            return points[^1];
        }

        private static float Length(List<Vector2> points)
        {
            var length = 0f;
            for (var i = 1; i < points.Count; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }

        private static Vector2 GradientAt(LandformField field, Vector2 point, float step) =>
            new Vector2(
                (Sample(field, point + Vector2.right * step) -
                 Sample(field, point - Vector2.right * step)) / (2f * step),
                (Sample(field, point + Vector2.up * step) -
                 Sample(field, point - Vector2.up * step)) / (2f * step));

        private static Vector2 DownhillAt(LandformField field, Vector2 point, float step)
        {
            var gradient = GradientAt(field, point, step);
            if (gradient.sqrMagnitude < 1e-8f)
                return Vector2.zero;
            var downhill = -gradient.normalized;
            if (Sample(field, point + downhill * 8f) > Sample(field, point))
                downhill = -downhill;
            return downhill;
        }

    }
}
