using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    /// <summary>
    ///     R109: with no foundation style the ground round a stamped footprint is a bank from the pad
    ///     at the footprint edge to the untouched ground, at most the profile slope and reach. A cell
    ///     takes the bank of the nearest footprint. A building whose bank cannot reach its own ring
    ///     of ground is not placed; it keeps its lot.
    /// </summary>
    public static partial class CityGroundModel
    {
        // A cut deeper than the terrace review's 4 m step is a pit, not a bank.
        private const float ApronMaxCutMeters = 3.5f;

        public static int StampFootprintAprons(LandformField field,
            HydrologyPlan water, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> lots,
            float slope, float reachMeters)
        {
            if (field?.WorldHeights == null || lots == null || !(slope > 0f) || !(reachMeters > 0f))
                return 0;
            var count = lots.Count;
            var alive = new bool[count];
            for (var l = 0; l < count; l++)
            {
                var lot = lots[l];
                alive[l] = lot != null && lot.Building != null && lot.Building.Length >= 3 &&
                           lot.Pad > -1e8f;
            }

            var before = (float[])field.WorldHeights.Clone();
            var footprint = MarkFootprintCells(field, lots);
            var street = MarkStreetCells(field, roads, 2f);
            var drop = new bool[count];
            var dropped = 0;
            for (var round = 0; round < 2; round++)
            {
                System.Array.Copy(before, field.WorldHeights, before.Length);
                WriteBanks(field, before, water, street, footprint, lots, alive, slope, reachMeters);
                SatisfyRings(field, water, street, footprint, lots, alive, slope * field.CellSize + 0.25f);
                var failed = FindUnserved(field, water, street, footprint, lots, alive, slope, drop);
                if (failed == 0)
                {
                    dropped = CountDrops(drop);
                    break;
                }

                for (var l = 0; l < count; l++)
                    if (drop[l])
                        alive[l] = false;
                dropped = CountDrops(drop);
            }

            if (dropped > 0)
            {
                System.Array.Copy(before, field.WorldHeights, before.Length);
                WriteBanks(field, before, water, street, footprint, lots, alive, slope, reachMeters);
                SatisfyRings(field, water, street, footprint, lots, alive, slope * field.CellSize + 0.25f);
                for (var l = 0; l < count; l++)
                    if (drop[l])
                        Drop(lots[l]);
            }

            return dropped;
        }

        private static void WriteBanks(LandformField field, float[] before, HydrologyPlan water,
            bool[] street, bool[] footprint, IReadOnlyList<CityGroundLot> lots, bool[] alive,
            float slope, float reach)
        {
            var length = field.WorldHeights.Length;
            var best = new float[length];
            var ringDistance = new float[length];
            var pick = new float[length];
            var owner = new int[length];
            for (var i = 0; i < length; i++)
            {
                best[i] = float.MaxValue;
                ringDistance[i] = float.MaxValue;
                owner[i] = -1;
            }

            for (var l = 0; l < lots.Count; l++)
            {
                if (!alive[l])
                    continue;
                var points = FootprintPoints(lots[l].Building);
                var bounds = FootprintBounds(field, lots[l].Building, reach);
                for (var z = bounds.z0; z <= bounds.z1; z++)
                for (var x = bounds.x0; x <= bounds.x1; x++)
                {
                    var index = field.Index(x, z);
                    if (footprint[index])
                        continue;
                    var distance = PolygonDistance(field.CellCenterXZ(x, z), points);
                    var centre = field.CellCenterXZ(x, z);
                    var ring = Touches(centre, field.CellSize, points);
                    // A footprint's own ring cell belongs to its bank; among ring cells the nearest
                    // wins, and a ring cell beats a cell that is only inside the reach.
                    if (ring)
                    {
                        if (distance >= ringDistance[index])
                            continue;
                        ringDistance[index] = distance;
                    }
                    else if (ringDistance[index] < float.MaxValue || distance > reach || distance >= best[index])
                        continue;
                    else
                        best[index] = distance;
                    pick[index] = distance;
                    owner[index] = l;
                }
            }

            for (var i = 0; i < length; i++)
            {
                var l = owner[i];
                if (l < 0 || street[i] ||
                    water?.WaterClass != null && water.WaterClass.Length == length && IsWaterCell(water, i))
                    continue;
                var span = slope * Mathf.Min(pick[i], reach);
                var pad = lots[l].Pad;
                var target = Mathf.Clamp(before[i], pad - span, pad + span);
                if (target < before[i] - ApronMaxCutMeters)
                    target = before[i] - ApronMaxCutMeters;
                field.WorldHeights[i] = target;
            }
        }

        private static bool Touches(Vector2 centre, float cell, List<Vector2> polygon) =>
            Inside(centre + new Vector2(cell, 0f), polygon, 1e-4f) ||
            Inside(centre - new Vector2(cell, 0f), polygon, 1e-4f) ||
            Inside(centre + new Vector2(0f, cell), polygon, 1e-4f) ||
            Inside(centre - new Vector2(0f, cell), polygon, 1e-4f);

        private static int FindUnserved(LandformField field, HydrologyPlan water, bool[] street,
            bool[] footprint, IReadOnlyList<CityGroundLot> lots, bool[] alive, float slope, bool[] drop)
        {
            var limit = slope * field.CellSize + 0.25f;
            var failed = 0;
            for (var l = 0; l < lots.Count; l++)
            {
                if (!alive[l])
                    continue;
                var pad = lots[l].Pad;
                var bounds = FootprintBounds(field, lots[l].Building, 1f);
                var points = FootprintPoints(lots[l].Building);
                for (var z = bounds.z0; z <= bounds.z1 && !drop[l]; z++)
                for (var x = bounds.x0; x <= bounds.x1; x++)
                {
                    var index = field.Index(x, z);
                    if (!Inside(field.CellCenterXZ(x, z), points, 1e-4f))
                        continue;
                    if (RingOver(field, street, water, footprint, index, pad, limit))
                    {
                        drop[l] = true;
                        failed++;
                        break;
                    }
                }
            }

            return failed;
        }

        // Only a bankable ring cell can be served: a footprint, street and water cell never moves.
        private static bool RingOver(LandformField field, bool[] street, HydrologyPlan water,
            bool[] footprint, int index, float pad, float limit)
        {
            var width = field.Width;
            return Over(field, street, water, footprint, index - width, pad, limit) ||
                   Over(field, street, water, footprint, index + width, pad, limit) ||
                   index % width > 0 && Over(field, street, water, footprint, index - 1, pad, limit) ||
                   index % width < width - 1 && Over(field, street, water, footprint, index + 1, pad, limit);
        }

        private static bool Over(LandformField field, bool[] street, HydrologyPlan water, bool[] footprint,
            int index, float pad, float limit)
        {
            if (index < 0 || index >= field.WorldHeights.Length || footprint[index] || street[index] ||
                water?.WaterClass != null && water.WaterClass.Length == field.WorldHeights.Length &&
                IsWaterCell(water, index))
                return false;
            return Mathf.Abs(field.WorldHeights[index] - pad) > limit;
        }

        public static bool[] MarkFootprintCells(LandformField field, IReadOnlyList<CityGroundLot> lots)
        {
            var mask = new bool[field.WorldHeights.Length];
            for (var l = 0; l < lots.Count; l++)
            {
                var lot = lots[l];
                if (lot?.Building == null || lot.Building.Length < 3)
                    continue;
                var points = FootprintPoints(lot.Building);
                var bounds = FootprintBounds(field, lot.Building, 0f);
                for (var z = bounds.z0; z <= bounds.z1; z++)
                for (var x = bounds.x0; x <= bounds.x1; x++)
                    if (Inside(field.CellCenterXZ(x, z), points, 1e-4f))
                        mask[field.Index(x, z)] = true;
            }

            return mask;
        }

        // Two footprints can share a ring cell. Each takes the nearer bank; where that leaves a
        // step, pull the shared cell into both pads' limit, newest lot order wins the last pass.
        private static void SatisfyRings(LandformField field, HydrologyPlan water, bool[] street,
            bool[] footprint, IReadOnlyList<CityGroundLot> lots, bool[] alive, float limit)
        {
            for (var pass = 0; pass < 2; pass++)
            for (var l = 0; l < lots.Count; l++)
            {
                if (!alive[l])
                    continue;
                var pad = lots[l].Pad;
                var bounds = FootprintBounds(field, lots[l].Building, 1f);
                var points = FootprintPoints(lots[l].Building);
                var width = field.Width;
                for (var z = bounds.z0; z <= bounds.z1; z++)
                for (var x = bounds.x0; x <= bounds.x1; x++)
                {
                    var index = field.Index(x, z);
                    if (!Inside(field.CellCenterXZ(x, z), points, 1e-4f))
                        continue;
                    Relax(field, water, street, footprint, index - width, pad, limit);
                    Relax(field, water, street, footprint, index + width, pad, limit);
                    if (index % width > 0)
                        Relax(field, water, street, footprint, index - 1, pad, limit);
                    if (index % width < width - 1)
                        Relax(field, water, street, footprint, index + 1, pad, limit);
                }
            }
        }

        private static void Relax(LandformField field, HydrologyPlan water, bool[] street, bool[] footprint,
            int index, float pad, float limit)
        {
            if (index < 0 || index >= field.WorldHeights.Length || footprint[index] || street[index] ||
                water?.WaterClass != null && water.WaterClass.Length == field.WorldHeights.Length &&
                IsWaterCell(water, index))
                return;
            if (field.WorldHeights[index] < pad - limit)
                field.WorldHeights[index] = pad - limit;
        }

        private static (int x0, int z0, int x1, int z1) FootprintBounds(LandformField field,
            float[][] footprint, float grow)
        {
            var min = new Vector2(footprint[0][0], footprint[0][1]);
            var max = min;
            for (var i = 1; i < footprint.Length; i++)
            {
                var point = new Vector2(footprint[i][0], footprint[i][1]);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }

            var x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - grow - field.OriginXZ.x) / field.CellSize),
                0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - grow - field.OriginXZ.y) / field.CellSize),
                0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((max.x + grow - field.OriginXZ.x) / field.CellSize),
                x0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((max.y + grow - field.OriginXZ.y) / field.CellSize),
                z0, field.Height - 1);
            return (x0, z0, x1, z1);
        }

        private static float PolygonDistance(Vector2 point, List<Vector2> polygon)
        {
            var best = float.MaxValue;
            for (var i = 0; i < polygon.Count; i++)
                best = Mathf.Min(best, DistanceToSegment(point, polygon[i],
                    polygon[(i + 1) % polygon.Count]));
            return best;
        }

        private static int CountDrops(bool[] drop)
        {
            var count = 0;
            for (var i = 0; i < drop.Length; i++)
                if (drop[i])
                    count++;
            return count;
        }

        // R121: where a street bed is more than 3 m off the eroded ground, the yard beside the
        // street is a 1-in-2 bank from the bed back to that ground. Only water is skipped: the bank
        // cuts footprint cells too (it runs after the pads settle); the ring guard below covers only this pass's lots.
        public static void BankDeepStreets(LandformField field, LandformField ground, HydrologyPlan water,
            IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> lots, float slope,
            IReadOnlyList<RoadPolyline> floorRoads = null)
        {
            if (field?.WorldHeights == null || ground?.WorldHeights == null ||
                ground.WorldHeights.Length != field.WorldHeights.Length || roads == null || !(slope > 0f))
                return;
            // A footprint's edge ring keeps its step: a bank cell is cut only where that does not move
            // the ring further from the pad the step gate reads. SealRoadBeds still writes the bed
            // through the carriageway itself.
            var ringPad = lots == null ? new float[field.WorldHeights.Length] : RingPads(field, lots);
            var floor = StreetBedFloor(field, floorRoads ?? roads); // R27 (P15): a bank never cuts another street's bed
            for (var r = 0; r < roads.Count; r++)
                BankRoad(field, ground, water, ringPad, floor, roads[r], slope);
        }

        /// <summary>Pad of the building whose footprint edge ring a cell belongs to; NaN elsewhere.</summary>
        private static float[] RingPads(LandformField field, IReadOnlyList<CityGroundLot> lots)
        {
            var pad = new float[field.WorldHeights.Length];
            for (var i = 0; i < pad.Length; i++)
                pad[i] = float.NaN;
            var footprint = MarkFootprintCells(field, lots);
            for (var l = 0; l < lots.Count; l++)
            {
                var lot = lots[l];
                if (lot?.Building == null || lot.Building.Length < 3 || lot.Pad <= -1e8f)
                    continue;
                var points = FootprintPoints(lot.Building);
                var bounds = FootprintBounds(field, lot.Building, 0f);
                for (var z = bounds.z0; z <= bounds.z1; z++)
                for (var x = bounds.x0; x <= bounds.x1; x++)
                {
                    var index = field.Index(x, z);
                    if (!Inside(field.CellCenterXZ(x, z), points, 1e-4f))
                        continue;
                    MarkRing(field, pad, footprint, index, lot.Pad);
                }
            }

            return pad;
        }

        private static void MarkRing(LandformField field, float[] pad, bool[] footprint, int index, float level)
        {
            var width = field.Width;
            SetPad(field, pad, footprint, index - width, level);
            SetPad(field, pad, footprint, index + width, level);
            if (index % width > 0)
                SetPad(field, pad, footprint, index - 1, level);
            if (index % width < width - 1)
                SetPad(field, pad, footprint, index + 1, level);
        }

        private static void SetPad(LandformField field, float[] pad, bool[] footprint, int index, float level)
        {
            if (index < 0 || index >= pad.Length || footprint[index])
                return;
            if (!float.IsNaN(pad[index]) &&
                Mathf.Abs(pad[index] - field.WorldHeights[index]) <= Mathf.Abs(level - field.WorldHeights[index]))
                return;
            pad[index] = level;
        }

        private static void BankRoad(LandformField field, LandformField ground, HydrologyPlan water,
            float[] ringPad, float[] floor, RoadPolyline road, float slope)
        {
            var points = road?.pointsXZ;
            var profile = road?.profileY;
            if (points == null || profile == null || points.Count < 2 || profile.Count != points.Count ||
                road.isOrganicRiverBridge)
                return;
            var half = Mathf.Max(0.01f, (road.widthMeters > 0f ? road.widthMeters : 6f) * 0.5f);
            // The street cell is 15 m wide and the bilinear ground gate reads its four corners, so the
            // flat bed covers a whole cell either side; the 1:2 bank starts there, with no 40 m cap.
            var bench = half + field.CellSize * 0.71f;
            var reach = bench + 20f;
            var skip = new bool[points.Count];
            for (var s = 1; s < points.Count; s++)
                skip[s] = NeedsDeepCut(ground, water, ringPad, points[s - 1], points[s],
                    profile[s - 1], profile[s], bench);
            for (var s = 1; s < points.Count; s++)
            {
                if (skip[s])
                    continue;
                var a = points[s - 1];
                var b = points[s];
                var min = Vector2.Min(a, b) - Vector2.one * reach;
                var max = Vector2.Max(a, b) + Vector2.one * reach;
                var x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - field.OriginXZ.x) / field.CellSize),
                    0, field.Width - 1);
                var z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - field.OriginXZ.y) / field.CellSize),
                    0, field.Height - 1);
                var x1 = Mathf.Clamp(Mathf.CeilToInt((max.x - field.OriginXZ.x) / field.CellSize),
                    x0, field.Width - 1);
                var z1 = Mathf.Clamp(Mathf.CeilToInt((max.y - field.OriginXZ.y) / field.CellSize),
                    z0, field.Height - 1);
                var delta = b - a;
                var length = delta.sqrMagnitude;
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var index = field.Index(x, z);
                    if (IsWaterCell(water, index))
                        continue;
                    var centre = field.CellCenterXZ(x, z);
                    var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(centre - a, delta) / length);
                    var distance = Vector2.Distance(centre, a + delta * t);
                    if (distance > reach)
                        continue;
                    var bed = Mathf.Lerp(profile[s - 1], profile[s], t);
                    // Step 3 owns only a buried street: a bed less than 2 m under the final ground
                    // keeps its own rule, so shallow shoulders are not shaved flat.
                    if (field.WorldHeights[index] - bed <= 2f)
                        continue;
                    var target = AboveFloor(floor, index, bed + slope * Mathf.Max(0f, distance - bench));
                    if (target >= field.WorldHeights[index])
                        continue;
                    if (distance > half && !float.IsNaN(ringPad[index]) &&
                        Mathf.Abs(ringPad[index] - target) > Mathf.Abs(ringPad[index] - field.WorldHeights[index]))
                        continue;
                    field.WorldHeights[index] = target;
                }
            }
        }

        // A cutting deeper than 10 m is reported, not cut: leave this segment and its neighbours' banks.
        private static bool NeedsDeepCut(LandformField ground, HydrologyPlan water, float[] ringPad,
            Vector2 a, Vector2 b, float ya, float yb, float bench)
        {
            var min = Vector2.Min(a, b) - Vector2.one * bench;
            var max = Vector2.Max(a, b) + Vector2.one * bench;
            var x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - ground.OriginXZ.x) / ground.CellSize),
                0, ground.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - ground.OriginXZ.y) / ground.CellSize),
                0, ground.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((max.x - ground.OriginXZ.x) / ground.CellSize),
                x0, ground.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((max.y - ground.OriginXZ.y) / ground.CellSize),
                z0, ground.Height - 1);
            var delta = b - a;
            var length = delta.sqrMagnitude;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = ground.Index(x, z);
                if (IsWaterCell(water, index) || !float.IsNaN(ringPad[index]))
                    continue;
                var centre = ground.CellCenterXZ(x, z);
                var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(centre - a, delta) / length);
                if (Vector2.Distance(centre, a + delta * t) > bench)
                    continue;
                if (ground.WorldHeights[index] - Mathf.Lerp(ya, yb, t) > 10f)
                    return true;
            }

            return false;
        }
    }
}
