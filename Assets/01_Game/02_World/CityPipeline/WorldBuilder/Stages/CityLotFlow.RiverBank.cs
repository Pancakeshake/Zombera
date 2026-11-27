using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // A real bank street: one smoothed, grade-legal line at the river setback, reaching a block on
    // its land side and joined to the grid at both ends. The riverfront row faces it.
    public static partial class CityLotFlow
    {
        private const float BankSetbackMeters = 24f;
        private const float BankMinRunMeters = 40f;
        private const float BankGradeLimit = 0.10f;
        private const float BankNearBlockMeters = 45f;
        private const int BankStreetIdBase = 900000;
        private const int BankJoinIdBase = 920000;

        public static int AddRiverBankStreets(List<CityNamedArea> blocks, List<RoadPolyline> roads,
            LandformField field, InlandWaterFootprintPlan water, float seaLevel)
        {
            if (blocks.Count == 0 || water?.Features == null || field?.WorldHeights == null)
                return 0;
            var bounds = Expand(UnionBounds(blocks), 180f);
            var length = 0f;
            var id = BankStreetIdBase;
            var joinId = BankJoinIdBase;
            for (var f = 0; f < water.Features.Count; f++)
            {
                var feature = water.Features[f];
                if (!feature.IsRiver || feature.Points.Count < 2 || !RiverNear(feature, bounds))
                    continue;
                var path = BestBankPath(feature, blocks, bounds, field, water, seaLevel);
                if (path != null)
                    length += AddBankRun(path, blocks, roads, field, water, seaLevel, ref id, ref joinId);
            }

            return Mathf.RoundToInt(length);
        }

        private static bool RiverNear(InlandWaterFootprintPlan.Feature feature, Rect bounds)
        {
            for (var i = 0; i < feature.Points.Count; i++)
            {
                var point = feature.Points[i].CenterXZ;
                if (bounds.Contains(point))
                    return true;
            }

            return false;
        }

        /// <summary>Prefer the bank whose setback line passes the most blocks; the other side is open ground.</summary>
        private static List<Vector2> BestBankPath(InlandWaterFootprintPlan.Feature feature,
            List<CityNamedArea> blocks, Rect bounds, LandformField field, InlandWaterFootprintPlan water,
            float seaLevel)
        {
            List<Vector2> best = null;
            var bestScore = 0f;
            for (var side = -1; side <= 1; side += 2)
            {
                var run = LongestBankRun(feature, side, blocks, bounds, field, water, seaLevel);
                if (run == null)
                    continue;
                var score = BankScore(run, blocks);
                if (score <= bestScore)
                    continue;
                bestScore = score;
                best = run;
            }

            return best;
        }

        private static float BankScore(List<Vector2> run, List<CityNamedArea> blocks)
        {
            var near = 0;
            for (var i = 0; i < run.Count; i++)
                if (BlockDistance(blocks, run[i]) <= BankNearBlockMeters)
                    near++;
            return near * 10f + PolylineLength(run);
        }

        private static List<Vector2> LongestBankRun(InlandWaterFootprintPlan.Feature feature, int side,
            List<CityNamedArea> blocks, Rect bounds, LandformField field, InlandWaterFootprintPlan water,
            float seaLevel)
        {
            List<Vector2> best = null;
            var bestLength = 0f;
            foreach (var run in OffsetBankRuns(feature, side, bounds, field, water, seaLevel))
            {
                var smoothed = SmoothBank(run);
                foreach (var legal in GradeLegalRuns(smoothed, field))
                {
                    var bordered = BlockBorderedRun(legal, blocks);
                    if (bordered == null)
                        continue;
                    var length = PolylineLength(bordered);
                    if (length < BankMinRunMeters || length <= bestLength)
                        continue;
                    bestLength = length;
                    best = bordered;
                }
            }

            return best;
        }

        private static List<List<Vector2>> OffsetBankRuns(InlandWaterFootprintPlan.Feature feature, int side,
            Rect bounds, LandformField field, InlandWaterFootprintPlan water, float seaLevel)
        {
            var runs = new List<List<Vector2>>();
            List<Vector2> run = null;
            var points = feature.Points;
            for (var i = 0; i < points.Count; i++)
            {
                var previous = points[Mathf.Max(0, i - 1)];
                var next = points[Mathf.Min(points.Count - 1, i + 1)];
                var axis = (next.CenterXZ - previous.CenterXZ).normalized;
                if (axis.sqrMagnitude < 0.01f)
                    axis = Vector2.up;
                var normal = new Vector2(-axis.y, axis.x) * side;
                var width = Mathf.Max(points[i].TargetWetHalfWidthMeters,
                    points[i].ResolveRenderedHalfWidth());
                var point = points[i].CenterXZ + normal * (width + BankSetbackMeters);
                if (!bounds.Contains(point) || NearMajorWater(field, water, point) ||
                    !BankPointDry(field, water, seaLevel, point))
                {
                    FinishRun(runs, run);
                    run = null;
                    continue;
                }

                run ??= new List<Vector2>();
                AppendDistinct(run, point);
            }

            FinishRun(runs, run);
            return runs;
        }

        private static bool BankPointDry(LandformField field, InlandWaterFootprintPlan water, float seaLevel,
            Vector2 point)
        {
            var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
            if (!InGrid(field, x, z))
                return false;
            var index = z * field.Width + x;
            if (field.WorldHeights[index] <= seaLevel + 0.5f)
                return false;
            var plan = water?.SourcePlan;
            return plan?.WaterClass == null || index >= plan.WaterClass.Length ||
                   plan.WaterClass[index] == WorldWaterClass.None;
        }

        /// <summary>A 3-point average removes the stair-steps of the raster river contour.</summary>
        private static List<Vector2> SmoothBank(List<Vector2> run)
        {
            if (run.Count < 3)
                return run;
            var smooth = new List<Vector2>(run.Count) { run[0] };
            for (var i = 1; i < run.Count - 1; i++)
                smooth.Add((run[i - 1] + run[i] * 2f + run[i + 1]) * 0.25f);
            smooth.Add(run[run.Count - 1]);
            return smooth;
        }

        private static List<List<Vector2>> GradeLegalRuns(List<Vector2> run, LandformField field)
        {
            var runs = new List<List<Vector2>>();
            List<Vector2> current = null;
            for (var i = 0; i < run.Count; i++)
            {
                if (i > 0)
                {
                    var previous = run[i - 1];
                    var distance = Vector2.Distance(previous, run[i]);
                    var grade = distance > 0.1f
                        ? Mathf.Abs(HeightAt(field, run[i]) - HeightAt(field, previous)) / distance
                        : 0f;
                    if (grade > BankGradeLimit)
                    {
                        FinishRun(runs, current);
                        current = null;
                    }
                }

                current ??= new List<Vector2>();
                current.Add(run[i]);
            }

            FinishRun(runs, current);
            return runs;
        }

        private static void FinishRun(List<List<Vector2>> runs, List<Vector2> run)
        {
            if (run != null && run.Count >= 2)
                runs.Add(run);
        }

        private static void AppendDistinct(List<Vector2> run, Vector2 point)
        {
            if (run.Count > 0 && Vector2.Distance(run[run.Count - 1], point) < 2f)
                return;
            run.Add(point);
        }

        /// <summary>
        ///     Keep the longest stretch that has a block beside it. The river contour can run on past the
        ///     last riverfront block; that open-ground tail is a spur, not a bank street.
        /// </summary>
        private static List<Vector2> BlockBorderedRun(List<Vector2> run, List<CityNamedArea> blocks)
        {
            var reach = BankNearBlockMeters + 20f;
            var bestStart = -1;
            var bestEnd = -1;
            var start = -1;
            for (var i = 0; i <= run.Count; i++)
            {
                var near = i < run.Count && BlockDistance(blocks, run[i]) <= reach;
                if (near)
                {
                    if (start < 0)
                        start = i;
                    continue;
                }

                if (start >= 0 && (bestStart < 0 || i - start > bestEnd - bestStart + 1))
                {
                    bestStart = start;
                    bestEnd = i - 1;
                }

                start = -1;
            }

            return bestStart < 0 ? null : run.GetRange(bestStart, bestEnd - bestStart + 1);
        }

        private static float AddBankRun(List<Vector2> path, List<CityNamedArea> blocks, List<RoadPolyline> roads,
            LandformField field, InlandWaterFootprintPlan water, float seaLevel, ref int id, ref int joinId)
        {
            var first = FirstJoinedPoint(path, 0, 1, roads, field, water, seaLevel);
            var last = FirstJoinedPoint(path, path.Count - 1, -1, roads, field, water, seaLevel);
            if (last - first < 1)
                return 0f;
            var run = path.GetRange(first, last - first + 1);
            if (PolylineLength(run) < BankMinRunMeters)
                return 0f;
            var start = ConnectEnd(roads, roads.Count, blocks, null, field, water, seaLevel, run[0]);
            var end = ConnectEnd(roads, roads.Count, blocks, null, field, water, seaLevel, run[run.Count - 1]);
            if (start == null || end == null)
                return 0f;
            AddBankJoin(roads, start, joinId++);
            AddBankJoin(roads, end, joinId++);
            var bank = new RoadPolyline
            {
                id = id++, roadClass = RoadClass.Local, widthMeters = 7f, preserveWorldPath = true
            };
            bank.pointsXZ.AddRange(run);
            bank.profileY = FieldProfile(field, run);
            roads.Add(bank);
            return PolylineLength(run);
        }

        private static int FirstJoinedPoint(List<Vector2> path, int from, int step, List<RoadPolyline> roads,
            LandformField field, InlandWaterFootprintPlan water, float seaLevel)
        {
            for (var i = from; i >= 0 && i < path.Count; i += step)
                if (NearRoad(roads, path[i], SideStreetReachMeters))
                    return i;
            return from;
        }

        private static bool NearRoad(List<RoadPolyline> roads, Vector2 point, float reach)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                for (var i = 1; i < points.Count; i++)
                    if (PointSegmentDistance(point, points[i - 1], points[i]) <= reach)
                        return true;
            }

            return false;
        }

        private static void AddBankJoin(List<RoadPolyline> roads, RoadPolyline join, int id)
        {
            if (join.pointsXZ.Count == 0)
                return;
            join.id = id;
            roads.Add(join);
        }

        private static List<float> FieldProfile(LandformField field, List<Vector2> points)
        {
            var profile = new List<float>(points.Count);
            for (var i = 0; i < points.Count; i++)
                profile.Add(HeightAt(field, points[i]));
            return profile;
        }

        private static float HeightAt(LandformField field, Vector2 point)
        {
            var x = Mathf.Clamp(Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize), 0,
                field.Width - 1);
            var z = Mathf.Clamp(Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize), 0,
                field.Height - 1);
            return field.WorldHeights[z * field.Width + x];
        }
    }
}
