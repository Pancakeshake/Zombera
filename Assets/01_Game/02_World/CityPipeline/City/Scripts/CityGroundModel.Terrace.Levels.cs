using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        /// <summary>R72: each building footprint takes one level. The level is the footprint's median
        /// pre-city ground, raised to keep the cut within one 4 m step. Only cells whose centre is
        /// under that footprint change: a street cell or its shoulder keeps the height it was carved
        /// to, so a pad never buries a road. R72b: a pad whose footprint lies inside the interpolation
        /// square of a road sample the gate would read as buried is capped at that sample's bed, and
        /// the whole footprint moves with it, so the pad stays flat and cannot lift the road's ground.
        /// </summary>
        // R186p: a house may sit up to 5 m above or below its street (steps, driveway); 3 m emptied ~20% of frontage lots.
        private const float StreetBedBandMeters = 5f;
        public static void SettleBuildingPads(LandformField field, LandformField ground, LandformField natural,
            float[] city, IReadOnlyList<CityGroundLot> lots, IReadOnlyList<RoadPolyline> roads,
            bool inclusiveEdge = false, bool pruneDeep = false, bool medianLevel = false)
        {
            if (field?.WorldHeights == null || ground?.WorldHeights == null || natural?.WorldHeights == null ||
                lots == null)
                return;
            var count = lots.Count;
            var padCells = new List<int>[count];
            var target = new float[count];
            var lowest = new float[count];
            var droppedBySpan = new bool[count];
            var owner = new int[field.WorldHeights.Length];
            Dictionary<long, List<FrontBedSegment>> roadIndex = null;
            if (roads != null)
            {
                roadIndex = BuildFrontBedIndex(field, roads);
                for (var i = 0; i < owner.Length; i++)
                    owner[i] = -1;
            }
            for (var l = 0; l < count; l++)
            {
                var lot = lots[l];
                var footprint = lot?.Building;
                if (footprint == null || footprint.Length < 3 || !(lot.Pad > -1e8f))
                    continue;
                var x0 = Mathf.Clamp(Mathf.FloorToInt((MinX(footprint) - field.OriginXZ.x) / field.CellSize),
                    0, field.Width - 1);
                var z0 = Mathf.Clamp(Mathf.FloorToInt((MinZ(footprint) - field.OriginXZ.y) / field.CellSize),
                    0, field.Height - 1);
                var x1 = Mathf.Clamp(Mathf.CeilToInt((MaxX(footprint) - field.OriginXZ.x) / field.CellSize),
                    x0, field.Width - 1);
                var z1 = Mathf.Clamp(Mathf.CeilToInt((MaxZ(footprint) - field.OriginXZ.y) / field.CellSize),
                    z0, field.Height - 1);
                var points = FootprintPoints(footprint);
                var inside = new List<int>();
                var values = new List<float>();
                var high = float.MinValue;
                var edgeHigh = float.MinValue;
                var edgeNatural = float.MinValue;
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var point = field.CellCenterXZ(x, z);
                    if (!Inside(point, points, inclusiveEdge ? 1e-4f : 0f))
                    {
                        // R5c (P15): the pad-lift review counts a centre on the edge as under the house.
                        if (Inside(point, points, 0.05f))
                            edgeNatural = Mathf.Max(edgeNatural, natural.WorldHeights[field.Index(x, z)]);
                        continue;
                    }
                    var index = field.Index(x, z);
                    inside.Add(index);
                    values.Add(ground.WorldHeights[index]);
                    // R186t: an edge cell may stand a step higher; the pad-lift cap reads strictly inside cells, as the review does.
                    if (!inclusiveEdge || Inside(point, points))
                        high = Mathf.Max(high, natural.WorldHeights[index]);
                    else
                        edgeHigh = Mathf.Max(edgeHigh, natural.WorldHeights[index]);
                }
                if (high == float.MinValue)
                    high = edgeHigh;
                if (inside.Count == 0)
                {
                    // R170: a footprint between cell centres has no cell to level, so it keeps the
                    // building only where the ground already meets the span and street-level limits.
                    // A kit lot stands on its template pad and keeps its own rules.
                    if (medianLevel && lot.TemplatePadZ < 0f &&
                        !StandsOnGround(field, ground, roads, roadIndex, lot, points,
                        edgeNatural == float.MinValue ? float.MaxValue : edgeNatural + 1.4f))
                        Drop(lot);
                    continue;
                }
                values.Sort();
                // R177: with an even count the stamp path takes the lower middle value. The upper one
                // lifts a two-cell footprint to its higher cell, a fill the low side cannot carry.
                var median = values[(medianLevel ? values.Count - 1 : values.Count) / 2];
                var highestCut = values[values.Count - 1];
                lowest[l] = values[0];
                padCells[l] = inside;
                // R113: the stamp path levels a footprint on the ground under it, not on the block
                // surface. A footprint the ground cannot take keeps its lot and loses the building.
                if (medianLevel)
                {
                    // Keep the pad-lift rule: a pad never stands above the natural ground.
                    target[l] = Mathf.Min(median, high + 1.4f);
                    if (highestCut - values[0] > 6f)
                        droppedBySpan[l] = true;
                    // R121: the level is the ground under the footprint, held within StreetBedBandMeters of the bed
                    // at the middle of the front edge. Where the ground and the bed cannot meet in
                    // that band, the lot keeps no building: with no foundations a deep cutting or
                    // embankment cannot carry it.
                    if (lot.Street != null && lot.Street.Length == 2)
                    {
                        var front = new Vector2((lot.Street[0][0] + lot.Street[1][0]) * 0.5f,
                            (lot.Street[0][1] + lot.Street[1][1]) * 0.5f);
                        if (FrontBed(field, roads, roadIndex, front, out var bed))
                        {
                            target[l] = Mathf.Min(Mathf.Clamp(target[l], bed - StreetBedBandMeters + 0.1f, bed + StreetBedBandMeters - 0.1f),
                                high + 1.4f);
                            if (Mathf.Abs(target[l] - bed) > StreetBedBandMeters)
                                droppedBySpan[l] = true;
                        }
                    }

                    continue;
                }

                target[l] = Mathf.Min(Mathf.Max(median, highestCut - TerraceRiseMeters), high + 1.4f);
            }

            for (var l = 0; l < count; l++)
            {
                if (padCells[l] == null)
                    continue;
                if (droppedBySpan[l])
                {
                    Drop(lots[l]);
                    continue;
                }
                // A pad the natural-ground cap pushes more than one terrace step under the ground
                // before the town is not settled: the building goes, and so does its deep cut.
                if (pruneDeep && target[l] < lowest[l] - 4f)
                {
                    Drop(lots[l]);
                    continue;
                }
                var value = target[l];
                lots[l].Pad = value;
                for (var i = 0; i < padCells[l].Count; i++)
                {
                    var index = padCells[l][i];
                    field.WorldHeights[index] = value;
                    if (roads != null)
                        owner[index] = l;
                    // The graded city layer carries the same pad, so the footprint-flatness review
                    // reads the level the building was settled on.
                    if (city != null)
                        city[index] = value;
                }
            }

            if (roads != null)
                CapPadsAtRoadBeds(field, roads, owner, target, padCells, city, lots);
        }

        private static bool StandsOnGround(LandformField field, LandformField ground,
            IReadOnlyList<RoadPolyline> roads, Dictionary<long, List<FrontBedSegment>> roadIndex,
            CityGroundLot lot, List<Vector2> footprint, float naturalCap)
        {
            if (!TryMeasure(ground, null, null, footprint, out var low, out var high, out _, true)
                || high - low > 6f)
                return false;
            lot.Pad = (low + high) * 0.5f;
            if (lot.Street == null || lot.Street.Length != 2)
                return true;
            var front = new Vector2((lot.Street[0][0] + lot.Street[1][0]) * 0.5f,
                (lot.Street[0][1] + lot.Street[1][1]) * 0.5f);
            if (!FrontBed(field, roads, roadIndex, front, out var bed))
                return true;
            // R4 (P15): like a levelled lot (R121), the pad moves toward the bed's band, but only within its own
            // ground (never below the low corner, at most 1.4 m above the high one); the mid-point alone lost lots.
            lot.Pad = Mathf.Clamp(Mathf.Clamp(lot.Pad, bed - StreetBedBandMeters + 0.1f, bed + StreetBedBandMeters - 0.1f),
                low, high + 1.4f);
            lot.Pad = Mathf.Min(lot.Pad, naturalCap);
            return Mathf.Abs(lot.Pad - bed) <= StreetBedBandMeters;
        }

        /// <summary>R25 (P15): the street banks cut the 15 m cells round a settled footprint, so its corners read the cut
        /// and the house floats. Each pad drops to the highest outline corner of the finished ground, and the cells under
        /// the footprint follow it (never up), with the city layer, as the settle does. A pad that would fall more than
        /// 5 m, or leave its front street's band, stays where it is.</summary>
        public static void LowerPadsToGround(LandformField field, float[] city, IReadOnlyList<CityGroundLot> lots, IReadOnlyList<RoadPolyline> roads)
        {
            if (field?.WorldHeights == null || lots == null)
                return;
            var roadIndex = roads == null ? null : BuildFrontBedIndex(field, roads);
            foreach (var lot in lots)
            {
                if (lot?.Building == null || lot.Building.Length < 3 || !(lot.Pad > -1e8f))
                    continue;
                var top = float.MinValue;
                foreach (var corner in lot.Building)
                    top = Mathf.Max(top, LandformFieldSampling.SampleBilinear(field, corner[0], corner[1]));
                if (lot.Pad - top <= 0.5f || lot.Pad - top > StreetBedBandMeters || !NearFrontBed(field, roads, roadIndex, lot, top))
                    continue;
                lot.Pad = top;
                var points = FootprintPoints(lot.Building);
                var (x0, z0, x1, z1) = FootprintBounds(field, lot.Building, 0f);
                for (var z = z0; z <= z1; z++)
                    for (var x = x0; x <= x1; x++)
                    {
                        if (!Inside(field.CellCenterXZ(x, z), points))
                            continue;
                        var index = field.Index(x, z);
                        field.WorldHeights[index] = Mathf.Min(field.WorldHeights[index], top);
                        if (city != null)
                            city[index] = top;
                    }
            }
        }

        private static bool NearFrontBed(LandformField field, IReadOnlyList<RoadPolyline> roads,
            Dictionary<long, List<FrontBedSegment>> roadIndex, CityGroundLot lot, float pad)
        {
            if (lot.Street == null || lot.Street.Length != 2)
                return true;
            var front = new Vector2((lot.Street[0][0] + lot.Street[1][0]) * 0.5f, (lot.Street[0][1] + lot.Street[1][1]) * 0.5f);
            return !FrontBed(field, roads, roadIndex, front, out var bed) || Mathf.Abs(pad - bed) <= StreetBedBandMeters;
        }

        private readonly struct FrontBedSegment
        {
            public readonly int Road;
            public readonly int Start;

            public FrontBedSegment(int road, int start)
            {
                Road = road;
                Start = start;
            }
        }

        private const float FrontBedCellSize = 32f;

        private static long FrontBedCellKey(int x, int z)
        {
            return ((long)x << 32) | (uint)z;
        }

        // The index build and the lookup share this filter and reach, so they cannot drift.
        private static bool TryReadRoad(LandformField field, RoadPolyline road, out float half)
        {
            half = 0f;
            var points = road?.pointsXZ;
            var profile = road?.profileY;
            if (points == null || profile == null || points.Count < 2 ||
                profile.Count != points.Count || road.isOrganicRiverBridge)
                return false;
            half = Mathf.Max(0.01f, (road.widthMeters > 0f ? road.widthMeters : 6f) * 0.5f) +
                2f * field.CellSize;
            return true;
        }

        private static Dictionary<long, List<FrontBedSegment>> BuildFrontBedIndex(
            LandformField field, IReadOnlyList<RoadPolyline> roads)
        {
            var index = new Dictionary<long, List<FrontBedSegment>>();
            for (var r = 0; r < roads.Count; r++)
            {
                if (!TryReadRoad(field, roads[r], out var half))
                    continue;
                var points = roads[r].pointsXZ;
                for (var s = 1; s < points.Count; s++)
                {
                    var a = points[s - 1];
                    var b = points[s];
                    // Grow by the reach so a front in a neighbouring cell still sees the segment.
                    var minX = Mathf.Min(a.x, b.x) - half - 1f;
                    var maxX = Mathf.Max(a.x, b.x) + half + 1f;
                    var minZ = Mathf.Min(a.y, b.y) - half - 1f;
                    var maxZ = Mathf.Max(a.y, b.y) + half + 1f;
                    var x0 = Mathf.FloorToInt(minX / FrontBedCellSize);
                    var x1 = Mathf.FloorToInt(maxX / FrontBedCellSize);
                    var z0 = Mathf.FloorToInt(minZ / FrontBedCellSize);
                    var z1 = Mathf.FloorToInt(maxZ / FrontBedCellSize);
                    for (var x = x0; x <= x1; x++)
                    for (var z = z0; z <= z1; z++)
                    {
                        var key = FrontBedCellKey(x, z);
                        if (!index.TryGetValue(key, out var bucket))
                            index[key] = bucket = new List<FrontBedSegment>();
                        bucket.Add(new FrontBedSegment(r, s));
                    }
                }
            }

            return index;
        }

        private static bool FrontBed(LandformField field, IReadOnlyList<RoadPolyline> roads,
            Dictionary<long, List<FrontBedSegment>> roadIndex, Vector2 middle, out float bed)
        {
            bed = 0f;
            var best = float.MaxValue;
            if (roads == null || roadIndex == null)
                return false;
            var key = FrontBedCellKey(Mathf.FloorToInt(middle.x / FrontBedCellSize),
                Mathf.FloorToInt(middle.y / FrontBedCellSize));
            if (!roadIndex.TryGetValue(key, out var bucket))
                return false;
            for (var i = 0; i < bucket.Count; i++)
            {
                var segment = bucket[i];
                var road = roads[segment.Road];
                if (!TryReadRoad(field, road, out var half))
                    continue;
                var points = road.pointsXZ;
                var profile = road.profileY;
                var s = segment.Start;
                var a = points[s - 1];
                var b = points[s];
                var delta = b - a;
                var length = delta.sqrMagnitude;
                var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(middle - a, delta) / length);
                var distance = Vector2.Distance(middle, a + delta * t);
                if (distance > half || distance >= best)
                    continue;
                best = distance;
                bed = Mathf.Lerp(profile[s - 1], profile[s], t);
            }

            return best < float.MaxValue;
        }

        /// <summary>Reads the road samples exactly as the buried-street gate does, and lowers a pad to
        /// the sample's bed when its settled ground reads more than 2 m under it. The whole pad moves,
        /// so no footprint cell is left above the bed at a sample it lifts.</summary>
        private static void CapPadsAtRoadBeds(LandformField field, IReadOnlyList<RoadPolyline> roads,
            int[] owner, float[] target, List<int>[] padCells, float[] city, IReadOnlyList<CityGroundLot> lots)
        {
            var heights = field.WorldHeights;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                var points = road?.pointsXZ;
                var profile = road?.profileY;
                if (points == null || profile == null || points.Count < 2 ||
                    profile.Count != points.Count || road.isOrganicRiverBridge)
                    continue;
                for (var s = 1; s < points.Count; s++)
                {
                    var a = points[s - 1];
                    var b = points[s];
                    var steps = Mathf.Max(1, (int)(Vector2.Distance(a, b) / 5f));
                    for (var k = 0; k < steps; k++)
                    {
                        var t = k / (float)steps;
                        var point = Vector2.Lerp(a, b, t);
                        var y = Mathf.Lerp(profile[s - 1], profile[s], t);
                        var fx = (point.x - field.OriginXZ.x) / field.CellSize;
                        var fz = (point.y - field.OriginXZ.y) / field.CellSize;
                        var i = Mathf.FloorToInt(fx);
                        var j = Mathf.FloorToInt(fz);
                        if (i < 0 || j < 0 || i >= field.Width - 1 || j >= field.Height - 1)
                            continue;
                        var tx = fx - i;
                        var tz = fz - j;
                        var top = heights[field.Index(i, j)] * (1f - tx) + heights[field.Index(i + 1, j)] * tx;
                        var bottom = heights[field.Index(i, j + 1)] * (1f - tx) +
                                     heights[field.Index(i + 1, j + 1)] * tx;
                        if (top * (1f - tz) + bottom * tz - y <= 2f)
                            continue;
                        for (var z = j; z <= j + 1; z++)
                        for (var x = i; x <= i + 1; x++)
                        {
                            var l = owner[field.Index(x, z)];
                            if (l >= 0 && y < target[l])
                                target[l] = y;
                        }
                    }
                }
            }

            for (var l = 0; l < padCells.Length; l++)
            {
                if (padCells[l] == null || !(target[l] < lots[l].Pad - 1e-4f))
                    continue;
                lots[l].Pad = target[l];
                for (var i = 0; i < padCells[l].Count; i++)
                {
                    var index = padCells[l][i];
                    heights[index] = target[l];
                    if (city != null)
                        city[index] = target[l];
                }
            }
        }
    }
}
