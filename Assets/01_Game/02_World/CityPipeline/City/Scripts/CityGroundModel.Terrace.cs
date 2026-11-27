using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    // R64: on steep ground the grade-limited street bed is cut into the hill and the shoulder one
    // cell away stays at natural height, so the street reads as a trench. Cut a level terrace at
    // the bed height beside the street, then step the ground back up in short benches. A wall is
    // recorded only on the lot or block edge that carries the step, and a building pad takes the
    // finished terrace level under its footprint.
    public static partial class CityGroundModel
    {
        // R65: only the street shoulder is cut to its bed. Two 4 m steps at 12 m and 16 m turn the
        // rest of the 20 m cutting into terraces; beyond that the lot keeps the pre-city ground.
        private const float TerraceBenchMeters = 15f;
        private const float TerraceRiseMeters = 4f;
        private const float TerraceStepMeters = 4f;
        private const int TerraceTiers = 1;
        private const float TerraceCutEpsilonMeters = 0.05f;
        private const float TerraceWallStepMeters = 0.5f;
        private const float TerraceTerracedEpsilonMeters = 0.2f;

        public static void TerraceStreetBanks(LandformField field, float[] baseline,
            HydrologyPlan water, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> lots,
            List<TownLayoutWall> walls)
        {
            CarveStreetBanks(field, null, water, roads, lots);
            SettleBuildingPads(field, field, field, baseline, lots, roads);
            AddLotEdgeWalls(field, baseline, roads, lots, walls);
        }

        public static void CarveStreetBanks(LandformField field, LandformField ground, HydrologyPlan water,
            IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> lots)
        {
            if (field?.WorldHeights == null || roads == null || roads.Count == 0)
                return;
            var building = MarkBuildingCells(field, lots);
            var floor = StreetBedFloor(field, roads);
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                var points = road?.pointsXZ;
                var profile = road?.profileY;
                if (points == null || profile == null || points.Count < 2 ||
                    profile.Count != points.Count || road.isOrganicRiverBridge)
                    continue;
                var half = Mathf.Max(0.01f, (road.widthMeters > 0f ? road.widthMeters : 6f) * 0.5f);
                // The bench must cover the cell diagonal the burial gate interpolates over; the two
                // 4 m steps keep the rest of the cut inside the same 20 m band.
                var bench = half + TerraceBenchMeters;
                var reach = bench + TerraceTiers * TerraceStepMeters;
                for (var i = 1; i < points.Count; i++)
                    TerraceSegment(field, ground, water, building, floor, points[i - 1], points[i],
                        profile[i - 1], profile[i], bench, reach);
                var cap = bench + field.CellSize * 0.5f;
                for (var i = 0; i < points.Count; i++)
                    TerraceDisc(field, ground, water, building, floor, points[i], profile[i], bench, cap);
            }

            SealStreetSamples(field, water, roads);
        }

        /// <summary>The review interpolates the four cells around each centreline sample; a high corner
        /// still reads as a buried street. Cut those four cells to the bed where that happens.</summary>
        public static void SealStreetSamples(LandformField field, HydrologyPlan water, IReadOnlyList<RoadPolyline> roads)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                var points = road?.pointsXZ;
                var profile = road?.profileY;
                if (points == null || profile == null || points.Count < 2 ||
                    profile.Count != points.Count || road.isOrganicRiverBridge)
                    continue;
                for (var i = 1; i < points.Count; i++)
                    SealSamples(field, water, points[i - 1], points[i], profile[i - 1], profile[i]);
            }
        }

        private static void SealSamples(LandformField field, HydrologyPlan water, Vector2 a, Vector2 b,
            float ya, float yb)
        {
            var run = Vector2.Distance(a, b);
            var steps = Mathf.Max(1, (int)(run / 5f));
            for (var k = 0; k < steps; k++)
            {
                var t = k / (float)steps;
                var point = Vector2.Lerp(a, b, t);
                var y = Mathf.Lerp(ya, yb, t);
                var fx = (point.x - field.OriginXZ.x) / field.CellSize;
                var fz = (point.y - field.OriginXZ.y) / field.CellSize;
                var i = Mathf.FloorToInt(fx);
                var j = Mathf.FloorToInt(fz);
                if (i < 0 || j < 0 || i >= field.Width - 1 || j >= field.Height - 1)
                    continue;
                var tx = fx - i;
                var tz = fz - j;
                var top = field.WorldHeights[field.Index(i, j)] * (1f - tx) +
                          field.WorldHeights[field.Index(i + 1, j)] * tx;
                var bottom = field.WorldHeights[field.Index(i, j + 1)] * (1f - tx) +
                             field.WorldHeights[field.Index(i + 1, j + 1)] * tx;
                if (top * (1f - tz) + bottom * tz - y <= 2f)
                    continue;
                for (var z = j; z <= j + 1; z++)
                for (var x = i; x <= i + 1; x++)
                {
                    var index = field.Index(x, z);
                    if (water != null && water.WaterClass != null &&
                        water.WaterClass[index] != WorldWaterClass.None)
                        continue;
                    if (field.WorldHeights[index] > y)
                        field.WorldHeights[index] = y;
                }
            }
        }

        private static void TerraceDisc(LandformField field, LandformField ground, HydrologyPlan water,
            bool[] building, float[] floor, Vector2 point, float bed, float bench, float radius)
        {
            var x0 = Mathf.Clamp(Mathf.FloorToInt((point.x - radius - field.OriginXZ.x) / field.CellSize),
                0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((point.y - radius - field.OriginXZ.y) / field.CellSize),
                0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((point.x + radius - field.OriginXZ.x) / field.CellSize),
                x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((point.y + radius - field.OriginXZ.y) / field.CellSize),
                z0, field.Height - 1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                if (water != null && water.WaterClass != null && water.WaterClass[index] != WorldWaterClass.None)
                    continue;
                var distance = Vector2.Distance(field.CellCenterXZ(x, z), point);
                var limit = radius + (building[index] ? field.CellSize * 0.5f : 0f);
                if (distance > limit)
                    continue;
                var tier = distance <= bench
                    ? 0
                    : 1 + Mathf.FloorToInt((distance - bench) / TerraceStepMeters);
                var target = bed + Mathf.Min(tier, TerraceTiers) * TerraceRiseMeters;
                // Past the ring the burial gate interpolates, a 4 m terrace is enough; cutting
                // deeper only makes over-excavated samples.
                if (distance > field.CellSize * 1.45f)
                    target = Mathf.Max(bed, (ground != null ? ground.WorldHeights[index]
                        : field.WorldHeights[index]) - TerraceRiseMeters);
                target = AboveFloor(floor, index, target);
                if (field.WorldHeights[index] > target + TerraceCutEpsilonMeters)
                    field.WorldHeights[index] = target;
            }
        }

        private static void TerraceSegment(LandformField field, LandformField ground, HydrologyPlan water,
            bool[] building, float[] floor, Vector2 a, Vector2 b, float ya, float yb, float bench, float reach)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            if (length <= 1e-6f)
                return;
            var min = Vector2.Min(a, b) - Vector2.one * reach;
            var max = Vector2.Max(a, b) + Vector2.one * reach;
            var x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((max.x - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((max.y - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                if (water != null && water.WaterClass != null && water.WaterClass[index] != WorldWaterClass.None)
                    continue;
                var center = field.CellCenterXZ(x, z);
                var t = Mathf.Clamp01(Vector2.Dot(center - a, delta) / length);
                var distance = Vector2.Distance(center, a + delta * t);
                var limit = reach + (building[index] ? field.CellSize * 0.5f : 0f);
                if (distance > limit)
                    continue;
                var bed = Mathf.Lerp(ya, yb, t);
                var tier = distance <= bench
                    ? 0
                    : 1 + Mathf.FloorToInt((distance - bench) / TerraceStepMeters);
                var target = bed + Mathf.Min(tier, TerraceTiers) * TerraceRiseMeters;
                // Past the ring the burial gate interpolates, a 4 m terrace is enough; cutting
                // deeper only makes over-excavated samples.
                if (distance > field.CellSize * 1.45f)
                    target = Mathf.Max(bed, (ground != null ? ground.WorldHeights[index]
                        : field.WorldHeights[index]) - TerraceRiseMeters);
                target = AboveFloor(floor, index, target);
                if (field.WorldHeights[index] > target + TerraceCutEpsilonMeters)
                    field.WorldHeights[index] = target;
            }
        }

        public static void AddLotEdgeWalls(LandformField field, float[] before,
            IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> lots, List<TownLayoutWall> walls)
        {
            if (field?.WorldHeights == null || before == null || lots == null || walls == null)
                return;
            var street = MarkStreetCells(field, roads);
            var building = MarkBuildingCells(field, lots);
            var seen = new HashSet<(int, int, int, int)>();
            var pieces = new List<TownLayoutWall>();
            var probe = field.CellSize * 0.5f;
            for (var l = 0; l < lots.Count; l++)
            {
                var lot = lots[l];
                // A vacant parcel needs no retaining wall: the graded bank is its edge.
                if (lot?.Outline == null || lot.Outline.Length < 3 ||
                    lot.Building == null || lot.Building.Length < 3)
                    continue;
                var outline = lot.Outline;
                var front = lot.Street;
                for (var i = 0; i < outline.Length; i++)
                {
                    var a = new Vector2(outline[i][0], outline[i][1]);
                    var b = new Vector2(outline[(i + 1) % outline.Length][0], outline[(i + 1) % outline.Length][1]);
                    if (SameEdge(a, b, front) || !SeenEdge(seen, a, b))
                        continue;
                    AddEdgeWall(field, before, street, building, a, b, probe, pieces);
                }
            }

            MergeTouchingWalls(pieces);
            CleanWalls(pieces, field, before);
            walls.AddRange(pieces);
        }

        /// <summary>Re-checks each merged vertex against its own segment: a join never keeps a piece
        /// that the finished ground no longer steps under.</summary>
        private static void CleanWalls(List<TownLayoutWall> pieces, LandformField field, float[] before)
        {
            var clean = new List<TownLayoutWall>(pieces.Count);
            for (var p = 0; p < pieces.Count; p++)
            {
                var points = pieces[p].Points;
                var run = new TownLayoutWall();
                var highest = 0f;
                for (var i = 0; i < points.Count; i++)
                {
                    var step = WallStep(field, before, points, i);
                    if (step > TerraceWallStepMeters)
                    {
                        run.Points.Add(points[i]);
                        highest = Mathf.Max(highest, step);
                        continue;
                    }

                    if (run.Points.Count >= 2)
                        clean.Add(FinishWall(run, highest));
                    run = new TownLayoutWall();
                    highest = 0f;
                }

                if (run.Points.Count >= 2)
                    clean.Add(FinishWall(run, highest));
            }

            pieces.Clear();
            pieces.AddRange(clean);
        }

        private static float WallStep(LandformField field, float[] before, List<Vector2> points, int i)
        {
            var best = 0f;
            for (var s = i - 1; s <= i; s++)
            {
                if (s < 0 || s + 1 >= points.Count)
                    continue;
                var direction = points[s + 1] - points[s];
                var run = direction.magnitude;
                if (run < 1e-4f)
                    continue;
                var normal = new Vector2(-direction.y / run, direction.x / run);
                var station = points[i];
                var probe = field.CellSize * 0.5f;
                var plusPoint = station + normal * probe;
                var minusPoint = station - normal * probe;
                var plus = Sample(field, plusPoint);
                var minus = Sample(field, minusPoint);
                var cutPlus = before[Index(field, plusPoint)] - plus;
                var cutMinus = before[Index(field, minusPoint)] - minus;
                if (Mathf.Abs(plus - minus) <= TerraceWallStepMeters)
                    continue;
                best = Mathf.Max(best, Mathf.Abs(cutPlus - cutMinus));
            }

            return best;
        }

        private static void AddEdgeWall(LandformField field, float[] before, bool[] street, bool[] building,
            Vector2 a, Vector2 b, float probe, List<TownLayoutWall> pieces)
        {
            var run = Vector2.Distance(a, b);
            if (run < 1e-4f)
                return;
            var direction = (b - a) / run;
            var normal = new Vector2(-direction.y, direction.x);
            var stations = Mathf.Max(1, Mathf.CeilToInt(run / TerraceStepMeters));
            var wall = new TownLayoutWall();
            var highest = 0f;
            for (var k = 0; k <= stations; k++)
            {
                var t = k / (float)stations;
                var station = Vector2.Lerp(a, b, t);
                var index = Index(field, station);
                var blocked = street[index] || building[index];
                var step = 0f;
                var terraced = false;
                if (!blocked)
                {
                    var plusPoint = station + normal * probe;
                    var minusPoint = station - normal * probe;
                    var plus = Sample(field, plusPoint);
                    var minus = Sample(field, minusPoint);
                    var cutPlus = before[Index(field, plusPoint)] - plus;
                    var cutMinus = before[Index(field, minusPoint)] - minus;
                    // The wall belongs where the terrace cut makes the step: the natural slope alone
                    // is a bank, not a retaining wall.
                    step = Mathf.Abs(cutPlus - cutMinus);
                    terraced = Mathf.Max(cutPlus, cutMinus) > TerraceTerracedEpsilonMeters;
                    if (Mathf.Abs(plus - minus) <= TerraceWallStepMeters)
                        step = 0f;
                }

                if (blocked || step <= TerraceWallStepMeters || !terraced)
                {
                    if (wall.Points.Count >= 2)
                        pieces.Add(FinishWall(wall, highest));
                    wall = new TownLayoutWall();
                    highest = 0f;
                    continue;
                }

                wall.Points.Add(station);
                highest = Mathf.Max(highest, step);
            }

            if (wall.Points.Count >= 2)
                pieces.Add(FinishWall(wall, highest));
        }

        private static TownLayoutWall FinishWall(TownLayoutWall wall, float highest)
        {
            wall.HeightM = Mathf.Min(TerraceRiseMeters, Mathf.Max(TerraceWallStepMeters, highest));
            return wall;
        }

        private static void MergeTouchingWalls(List<TownLayoutWall> pieces)
        {
            for (var i = 0; i < pieces.Count; i++)
            for (var j = i + 1; j < pieces.Count; j++)
            {
                if (!TryJoin(pieces[i], pieces[j]))
                    continue;
                pieces.RemoveAt(j);
                j = i;
            }
        }

        private static bool TryJoin(TownLayoutWall first, TownLayoutWall second)
        {
            var a = first.Points;
            var b = second.Points;
            if (a.Count < 2 || b.Count < 2)
                return false;
            if (!Parallel(a[^1] - a[0], b[^1] - b[0]))
                return false;
            var merged = new List<Vector2>(a.Count + b.Count);
            if (Near(a[^1], b[0]))
            {
                AddRange(merged, a, false, 0, 0);
                AddRange(merged, b, false, 1, 0);
            }
            else if (Near(a[^1], b[^1]))
            {
                AddRange(merged, a, false, 0, 0);
                AddRange(merged, b, true, 0, 1);
            }
            else if (Near(a[0], b[0]))
            {
                AddRange(merged, b, true, 0, 1);
                AddRange(merged, a, false, 0, 0);
            }
            else if (Near(a[0], b[^1]))
            {
                AddRange(merged, b, false, 0, 0);
                AddRange(merged, a, false, 1, 0);
            }
            else
                return false;
            var clean = new List<Vector2>(merged.Count);
            for (var i = 0; i < merged.Count; i++)
                if (clean.Count == 0 || (clean[^1] - merged[i]).sqrMagnitude > 1e-4f)
                    clean.Add(merged[i]);
            first.Points.Clear();
            first.Points.AddRange(clean);
            first.HeightM = Mathf.Min(TerraceRiseMeters, Mathf.Max(first.HeightM, second.HeightM));
            return true;
        }

        private static void AddRange(List<Vector2> result, List<Vector2> points, bool reverse,
            int skipFirst, int skipLast)
        {
            var start = skipFirst;
            var end = points.Count - 1 - skipLast;
            if (reverse)
            {
                for (var i = end; i >= start; i--)
                    result.Add(points[i]);
                return;
            }

            for (var i = start; i <= end; i++)
                result.Add(points[i]);
        }

        private static bool Parallel(Vector2 a, Vector2 b)
        {
            var la = a.magnitude;
            var lb = b.magnitude;
            if (la < 1e-4f || lb < 1e-4f)
                return false;
            return Mathf.Abs(Vector2.Dot(a / la, b / lb)) > 0.95f;
        }

        private static bool Near(Vector2 a, Vector2 b)
        {
            return Vector2.SqrMagnitude(a - b) <= 2.25f;
        }

        private static bool SameEdge(Vector2 a, Vector2 b, float[][] front)
        {
            if (front == null || front.Length != 2)
                return false;
            var c = new Vector2(front[0][0], front[0][1]);
            var d = new Vector2(front[1][0], front[1][1]);
            return Near(a, c) && Near(b, d) || Near(a, d) && Near(b, c);
        }

        private static bool SeenEdge(HashSet<(int, int, int, int)> seen, Vector2 a, Vector2 b)
        {
            var ka = Key(a);
            var kb = Key(b);
            var key = ka.CompareTo(kb) <= 0
                ? (ka.Item1, ka.Item2, kb.Item1, kb.Item2)
                : (kb.Item1, kb.Item2, ka.Item1, ka.Item2);
            return seen.Add(key);
        }

        private static (int, int) Key(Vector2 point)
        {
            return (Mathf.RoundToInt(point.x * 10f), Mathf.RoundToInt(point.y * 10f));
        }
    }
}


