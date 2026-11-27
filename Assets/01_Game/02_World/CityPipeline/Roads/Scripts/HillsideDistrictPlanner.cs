using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Hillside districts (design answer 2026-11-18): where ground beside a town is steeper than
    ///     the street grade, contour benches carry a street and one lot row, a retaining wall holds
    ///     each bench's downhill edge, and stairs join the benches.
    /// </summary>
    public static partial class HillsideDistrictPlanner
    {
        // Hillside ids sit above every town id (those end below 1,000,000), so no id range of the town
        // network matches them. A town holds far fewer than 312 districts, so the ranges stay apart.
        public const int BlockIdBase = 1000000;
        private const int BenchStreetIdBase = 1020000;
        private const int AccessRoadIdBase = 1025000;
        private const int BackLaneIdBase = 1070000;
        private const int LaneConnectorIdBase = 1075000;

        private const float SearchReachMeters = 320f;
        private const float MinBenchLengthMeters = 54f;
        private const float MaxBenchLengthMeters = 150f;
        private const float StreetWidthMeters = 7f;
        private const float LotWidthMeters = 24f;
        private const float LotDepthMeters = 26f;
        private const float MinLotDepthMeters = 12f;
        private const float StairSpacingMeters = 45f;
        private const float StairRiserMeters = 0.18f;
        private const float AccessGrade = 0.06f;
        private const float TraceStepMeters = 10f;
        // A switchback pair each side is four hairpins; more reads as a ladder, not a street.
        private const int MaxAccessHairpins = 4;

        public sealed class Bench
        {
            public List<Vector2> Points = new List<Vector2>();
            public List<Vector2> Downhills = new List<Vector2>();
            public List<float> Heights = new List<float>();
            public float LengthMeters;
            public float DepthMeters;
            public float WallLow;
        }

        public sealed class Wall
        {
            public List<Vector2> Points = new List<Vector2>();
            public List<float> Heights = new List<float>();
        }

        public sealed class Stairs
        {
            public List<Vector2> Points = new List<Vector2>();
            public int Steps;
            public int Pair;
            public float AlongMeters;
        }

        public sealed class District
        {
            public int Id;
            public float AreaSquareMeters;
            public float MaximumWallHeightMeters;
            public List<Bench> Benches = new List<Bench>();
            public List<Wall> Walls = new List<Wall>();
            public List<Stairs> Stairs = new List<Stairs>();
            public List<Vector2> Access = new List<Vector2>();
            public List<float> AccessProfile = new List<float>();
            public int AccessHairpins;
            public float AccessLengthMeters;
        }

        public sealed class Plan
        {
            public List<District> Districts = new List<District>();
            public List<RoadPolyline> Roads = new List<RoadPolyline>();
            public List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> Planned =
                new List<(CityNamedArea, IReadOnlyList<CityGroundLot>)>();
            /// <summary>One line per rejected candidate, for the round report.</summary>
            public List<string> Drops = new List<string>();
        }

        public static Plan Build(int seed, HillsideDistrictSettings settings, InlandWaterFootprintPlan water,
            LandformField field, float seaLevel, IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads, Vector2 townCenter, RoadNetworkSettings roadSettings = null)
        {
            var plan = new Plan();
            if (settings == null || !settings.Enabled || field?.WorldHeights == null ||
                blocks == null || blocks.Count == 0)
                return plan;
            var gradeLimit = roadSettings?.StreetHardGradeFraction ?? CityGroundModel.GradeLimit;
            var extent = BlockBounds(blocks);
            if (extent.width <= 0f || extent.height <= 0f)
                return plan;
            var step = Mathf.Max(8f, field.CellSize * 2f);
            var points = CollectCells(field, water, seaLevel, blocks, roads, extent, step, townCenter,
                gradeLimit, out var buildable);
            var components = Components(points, buildable, step);
            components.Sort((a, b) => a.BuildableCount != b.BuildableCount
                ? b.BuildableCount.CompareTo(a.BuildableCount)
                : b.Points.Count.CompareTo(a.Points.Count));
            var built = 0;
            for (var c = 0; c < components.Count && built < 2; c++)
                if (TryBuildDistrict(settings, field, water, seaLevel, blocks, roads,
                        components[c], step, gradeLimit, plan))
                    built++;
            return plan;
        }

        private static List<Vector2> CollectCells(LandformField field, InlandWaterFootprintPlan water,
            float seaLevel, IReadOnlyList<CityNamedArea> blocks, IReadOnlyList<RoadPolyline> roads,
            Rect extent, float step, Vector2 townCenter, float gradeLimit, out List<bool> buildable)
        {
            var points = new List<Vector2>();
            buildable = new List<bool>();
            var buildableSlope = CityGroundModel.MaxFootSlopePercent * 0.01f;
            for (var z = extent.yMin - SearchReachMeters; z <= extent.yMax + SearchReachMeters; z += step)
            for (var x = extent.xMin - SearchReachMeters; x <= extent.xMax + SearchReachMeters; x += step)
            {
                var point = new Vector2(x, z);
                if (Vector2.Distance(point, townCenter) > 600f)
                    continue;
                if (Sample(field, point) <= seaLevel + 2f || Wet(water, point))
                    continue;
                var slope = Slope(field, point);
                if (slope <= gradeLimit ||
                    NearBlocks(point, blocks, 8f) || NearRoads(point, roads, 10f))
                    continue;
                points.Add(point);
                buildable.Add(slope <= buildableSlope);
            }

            return points;
        }

        private static List<Component> Components(List<Vector2> points, List<bool> buildable, float step)
        {
            var index = new Dictionary<long, int>(points.Count);
            for (var i = 0; i < points.Count; i++)
                index[Key(points[i], step)] = i;
            var visited = new bool[points.Count];
            var result = new List<Component>();
            for (var i = 0; i < points.Count; i++)
            {
                if (visited[i])
                    continue;
                var component = new Component();
                var queue = new Queue<int>();
                queue.Enqueue(i);
                visited[i] = true;
                while (queue.Count > 0)
                {
                    var at = queue.Dequeue();
                    component.Points.Add(points[at]);
                    if (buildable[at])
                        component.BuildableCount++;
                    for (var side = 0; side < 4; side++)
                    {
                        var next = points[at] + (side == 0 ? Vector2.right :
                            side == 1 ? Vector2.left : side == 2 ? Vector2.up : Vector2.down) * step;
                        if (!index.TryGetValue(Key(next, step), out var found) || visited[found])
                            continue;
                        visited[found] = true;
                        queue.Enqueue(found);
                    }
                }

                result.Add(component);
            }

            return result;
        }

        private static bool TryBuildDistrict(HillsideDistrictSettings settings, LandformField field,
            InlandWaterFootprintPlan water, float seaLevel, IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads, Component component, float step, float gradeLimit, Plan plan)
        {
            // Benches belong on the gentler third of a steep component, not on its cliffs.
            var slopes = new List<float>(component.Points.Count);
            for (var i = 0; i < component.Points.Count; i++)
                slopes.Add(Slope(field, component.Points[i]));
            slopes.Sort();
            var gentleSlope = Mathf.Max(gradeLimit * 1.01f,
                slopes[Mathf.Clamp(slopes.Count / 3, 0, slopes.Count - 1)]);
            var gentle = new List<Vector2>();
            for (var i = 0; i < component.Points.Count; i++)
                if (Slope(field, component.Points[i]) <= gentleSlope * 1.15f)
                    gentle.Add(component.Points[i]);
            if (gentle.Count < 24)
                return Reject(plan, "small");
            var centroid = Vector2.zero;
            for (var i = 0; i < gentle.Count; i++)
                centroid += gentle[i];
            centroid /= gentle.Count;
            if (NearWater(water, centroid, 160f))
                return Reject(plan, "water");
            var gradient = GradientAt(field, centroid, step);
            var benchSlope = gradient.magnitude;
            if (gradient.sqrMagnitude < 1e-6f || benchSlope <= gradeLimit)
                return Reject(plan, "flat");
            var downhill = -gradient.normalized;
            if (Sample(field, centroid + downhill * 10f) > Sample(field, centroid))
                downhill = -downhill;
            // A 4 m wall only holds the downhill edge; the rest of the bench is a cut into the hill,
            // so the spacing is the street plus a buildable lot row, never narrower.
            var depth = Mathf.Max(settings.MaximumWallHeightMeters / benchSlope,
                StreetWidthMeters + MinLotDepthMeters + 2f);
            var contour = new Vector2(-downhill.y, downhill.x);
            Project(gentle, contour, downhill, out var minC, out var maxC, out var minD, out var maxD);
            if (maxC - minC < MinBenchLengthMeters)
                return Reject(plan, "short");
            var benches = Mathf.Min(3, Mathf.FloorToInt((maxD - minD) / depth));
            if (benches < 2)
                return Reject(plan, "narrow");

            var district = new District
            {
                Id = plan.Districts.Count,
                AreaSquareMeters = component.Points.Count * step * step,
                MaximumWallHeightMeters = settings.MaximumWallHeightMeters
            };
            for (var benchIndex = 0; benchIndex < benches; benchIndex++)
            {
                var offset = minD + (benchIndex + 0.5f) * depth - Project(centroid, downhill);
                var start = centroid + downhill * offset;
                if (!AddBench(field, water, seaLevel, blocks, roads, district, start, depth, step))
                    return Reject(plan, "bench");
            }

            SetBenchLevels(district);
            AddWalls(field, district);
            AddStairs(district);
            for (var i = 0; i < district.Benches.Count; i++)
                AddLots(field, water, district, i, blocks, plan);
            var lowId = BlockIdBase + district.Id * 16;
            var highId = lowId + 16;
            if (!plan.Planned.Exists(entry => entry.Block.id >= lowId && entry.Block.id < highId))
                return Reject(plan, "no lots");
            // The access is judged against the lots and walls it must not cross, so it comes after
            // both. A district with no legal access is dropped rather than drawn as a ladder.
            if (!AddAccess(field, water, seaLevel, district, roads, plan, gradeLimit))
            {
                plan.Planned.RemoveAll(entry => entry.Block.id >= BlockIdBase + district.Id * 16 &&
                                                entry.Block.id < BlockIdBase + (district.Id + 1) * 16);
                return Reject(plan, "no access");
            }

            AddStreets(district, plan);
            // A switchback or bench that meets a street at an angle becomes a junction on both:
            // the district is not dropped for a crossing the split can node.
            var combined = new List<RoadPolyline>(roads);
            combined.AddRange(plan.Roads);
            CityLotFlow.SplitStreetCrossings(combined, roads.Count);
            plan.Districts.Add(district);
            return true;
        }

        private static bool Reject(Plan plan, string why)
        {
            plan.Drops.Add(why);
            return false;
        }

        private static bool AddBench(LandformField field, InlandWaterFootprintPlan water, float seaLevel,
            IReadOnlyList<CityNamedArea> blocks, IReadOnlyList<RoadPolyline> roads, District district,
            Vector2 start, float depth, float step)
        {
            if (!TraceContour(field, water, seaLevel, blocks, roads, start, MaxBenchLengthMeters, step,
                    out var points, out var downhills) || points.Count < 2)
                return false;
            var wallLow = float.MaxValue;
            for (var i = 0; i < points.Count; i++)
            {
                var wallPoint = points[i] + downhills[i] * (StreetWidthMeters * 0.5f + 0.5f);
                wallLow = Mathf.Min(wallLow, Sample(field, wallPoint));
            }

            if (float.IsInfinity(wallLow))
                return false;
            var bench = new Bench { LengthMeters = Length(points), DepthMeters = depth, WallLow = wallLow };
            bench.Points.AddRange(points);
            bench.Downhills.AddRange(downhills);
            for (var i = 0; i < points.Count; i++)
                bench.Heights.Add(wallLow);
            district.Benches.Add(bench);
            return true;
        }

        private static void SetBenchLevels(District district)
        {
            // One level per bench, a wall height apart: stairs between benches are real, and the
            // first bench's wall can never stand higher than the serialized maximum.
            // The slope at the centroid can point uphill across the district; the ladder still runs from the top bench down.
            district.Benches.Sort((a, b) => b.WallLow.CompareTo(a.WallLow));
            var level = district.Benches[0].WallLow + district.MaximumWallHeightMeters;
            for (var i = 0; i < district.Benches.Count; i++)
            {
                var benchLevel = Mathf.Min(level - i * district.MaximumWallHeightMeters,
                    district.Benches[i].WallLow + district.MaximumWallHeightMeters);
                for (var p = 0; p < district.Benches[i].Heights.Count; p++)
                    district.Benches[i].Heights[p] = benchLevel;
            }
        }

        private static bool TraceContour(LandformField field, InlandWaterFootprintPlan water, float seaLevel,
            IReadOnlyList<CityNamedArea> blocks, IReadOnlyList<RoadPolyline> roads, Vector2 start,
            float maxLength, float step, out List<Vector2> points, out List<Vector2> downhills)
        {
            points = new List<Vector2>();
            downhills = new List<Vector2>();
            var downhill = DownhillAt(field, start, step);
            if (downhill == Vector2.zero)
                return false;
            var heading = new Vector2(-downhill.y, downhill.x);
            var forward = TraceOne(field, water, seaLevel, blocks, roads, start, heading, maxLength * 0.5f, step);
            var backward = TraceOne(field, water, seaLevel, blocks, roads, start, -heading, maxLength * 0.5f, step);
            for (var i = backward.points.Count - 1; i >= 1; i--)
            {
                points.Add(backward.points[i]);
                downhills.Add(backward.downhills[i]);
            }

            for (var i = 0; i < forward.points.Count; i++)
            {
                points.Add(forward.points[i]);
                downhills.Add(forward.downhills[i]);
            }

            return points.Count >= 2;
        }

        private static (List<Vector2> points, List<Vector2> downhills) TraceOne(LandformField field,
            InlandWaterFootprintPlan water, float seaLevel, IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roads, Vector2 start, Vector2 heading, float maxLength, float step)
        {
            var points = new List<Vector2> { start };
            var downhills = new List<Vector2> { DownhillAt(field, start, step) };
            var length = 0f;
            var current = start;
            while (length < maxLength)
            {
                var downhill = DownhillAt(field, current, step);
                if (downhill == Vector2.zero)
                    break;
                var tangent = new Vector2(-downhill.y, downhill.x);
                if (Vector2.Dot(tangent, heading) < 0f)
                    tangent = -tangent;
                heading = tangent;
                var next = current + heading * TraceStepMeters;
                if (!InField(field, next) || Sample(field, next) <= seaLevel + 1f || Wet(water, next) ||
                    NearBlocks(next, blocks, 4f) || NearRoads(next, roads, 4f))
                    break;
                points.Add(next);
                downhills.Add(downhill);
                length += TraceStepMeters;
                current = next;
            }

            return (points, downhills);
        }

    }
}
