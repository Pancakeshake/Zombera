using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Widens dry beaches in low sheltered terrain without moving the ocean contour.</summary>
    public static class ShelteredBeachGrading
    {
        private const int ShelterRadiusCells = 4;
        private const float ProtectedInfrastructureMarginMeters = 100f;
        private const float InlandWaterMarginMeters = 75f;
        private const float BeachWidthScale = 1.75f;
        private const float MinimumShelter = 0.16f;
        private const float MaxBeachSlope = 0.14054083f; // tan(8 deg)
        private const float MinCliffSlope = 0.46630766f; // tan(25 deg)

        public static int Apply(LandformField landforms, HydrologyPlan hydrology, LandformProfile profile, float seaLevel,
            IReadOnlyList<CityFlattenPad> pads, IReadOnlyList<RoadPolyline> roads, List<Rect> changedBounds = null)
        {
            if (landforms == null || hydrology == null || profile == null || profile.OceanBeachWidthMeters < 1f ||
                landforms.Width != hydrology.Width || landforms.Height != hydrology.Height)
                return 0;

            if (landforms.ShelteredBeachWeights != null)
            {
                CollectPriorBeachBounds(landforms, changedBounds);
                return 0;
            }

            var width = profile.OceanBeachWidthMeters * BeachWidthScale;
            var beachHeight = profile.OceanBeachMaxElevationMeters;
            if (beachHeight <= 0f)
                return 0;

            var terrain = landforms.WorldHeights;
            var distance = BiomeOceanDistance.Build(hydrology, terrain.Length,
                width + landforms.CellSize * ShelterRadiusCells * 2f);
            var shelter = BiomeOceanDistance.BuildShelter(distance, landforms.Width, landforms.Height,
                landforms.CellSize, ShelterRadiusCells);
            var protectedCells = BuildProtectedCells(landforms, hydrology, pads, roads);
            var source = (float[])terrain.Clone();
            landforms.ShelteredBeachWeights = new float[terrain.Length];
            var data = new BeachRow(landforms, source, distance, shelter, protectedCells, width, beachHeight, seaLevel);
            var changed = 0;
            for (var z = 0; z < landforms.Height; z++)
                changed += GradeBeachRow(data, z, changedBounds);
            ExportCoast(data);
            return changed;
        }

        private static void CollectPriorBeachBounds(LandformField field, List<Rect> bounds)
        {
            if (bounds == null)
                return;
            var weights = field.ShelteredBeachWeights;
            for (var z = 0; z < field.Height; z++)
            {
                var start = -1;
                for (var x = 0; x < field.Width; x++)
                    TrackChangedRun(field, bounds, x, z, weights[field.Index(x, z)] > 0f, ref start);
                TrackChangedRun(field, bounds, field.Width, z, false, ref start);
            }
        }

        private readonly struct BeachRow
        {
            public readonly LandformField Field;
            public readonly float[] Source;
            public readonly float[] OceanDistance;
            public readonly float[] Shelter;
            public readonly bool[] Protected;
            public readonly float Width;
            public readonly float Height;
            public readonly float SeaLevel;

            public BeachRow(LandformField field, float[] source, float[] oceanDistance, float[] shelter,
                bool[] protectedCells, float width, float height, float seaLevel)
            {
                Field = field;
                Source = source;
                OceanDistance = oceanDistance;
                Shelter = shelter;
                Protected = protectedCells;
                Width = width;
                Height = height;
                SeaLevel = seaLevel;
            }
        }

        private static int GradeBeachRow(BeachRow data, int z, List<Rect> changedBounds)
        {
            var field = data.Field;
            var start = -1;
            var changed = 0;
            for (var x = 0; x < field.Width; x++)
            {
                var graded = TryGradeBeachCell(data, x, z);
                changed += graded ? 1 : 0;
                TrackChangedRun(field, changedBounds, x, z, graded, ref start);
            }
            TrackChangedRun(field, changedBounds, field.Width, z, false, ref start);
            return changed;
        }

        internal static void TrackChangedRun(LandformField field, List<Rect> bounds, int x, int z,
            bool changed, ref int start)
        {
            if (changed)
            {
                if (start < 0)
                    start = x;
                return;
            }
            if (start < 0)
                return;

            AddChangedRun(field, bounds, start, x, z);
            start = -1;
        }

        private static bool TryGradeBeachCell(BeachRow data, int x, int z)
        {
            var field = data.Field;
            var i = field.Index(x, z);
            var distance = data.OceanDistance[i];
            if (distance <= 0f || distance >= data.Width || data.Shelter[i] <= MinimumShelter || data.Protected[i])
                return false;

            var aboveSea = data.Source[i] - data.SeaLevel;
            if (aboveSea <= 0f || aboveSea > data.Height * 3f)
                return false;

            var slope = InlandSlope(data, x, z);
            if (slope > MaxBeachSlope)
                return false;

            var weight = ResolveBeachStrength(data, x, z, distance, aboveSea, slope);
            var newHeight = ResolveBeachHeight(data, distance, aboveSea, weight);
            if (aboveSea - newHeight < 0.02f)
                return false;

            field.WorldHeights[i] = data.SeaLevel + newHeight;
            field.ShelteredBeachWeights[i] = weight;
            return true;
        }

        private static float ResolveBeachStrength(BeachRow data, int x, int z, float distance, float elevation,
            float slope)
        {
            var field = data.Field;
            var shelter = Smooth01(Mathf.InverseLerp(MinimumShelter, 0.64f, data.Shelter[field.Index(x, z)]));
            var slopeWeight = 1f - Smooth01(Mathf.InverseLerp(MaxBeachSlope * 0.85f, MaxBeachSlope, slope));
            var elevationWeight = 1f - Smooth01(Mathf.InverseLerp(data.Height * 1.75f, data.Height * 3f, elevation));
            var runout = 1f - Smooth01(Mathf.InverseLerp(data.Width * 0.72f, data.Width, distance));
            return shelter * slopeWeight * elevationWeight * runout;
        }

        /// <summary>
        ///     Coast-facing slope from land neighbours only. A sea neighbour reads as zero height and
        ///     would otherwise make every beach cell look like a cliff; one-sided inland differences
        ///     keep the shoreline slope meaningful.
        /// </summary>
        private static float InlandSlope(BeachRow data, int x, int z) =>
            InlandSlope(data.Source, data, x, z);

        private static float InlandSlope(float[] heights, BeachRow data, int x, int z)
        {
            var dx = AxisSlope(heights, data, x, z, 1, 0);
            var dz = AxisSlope(heights, data, x, z, 0, 1);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float AxisSlope(float[] heights, BeachRow data, int x, int z, int dx, int dz)
        {
            var field = data.Field;
            var current = heights[field.Index(x, z)];
            var cell = field.CellSize;
            var forward = InBounds(field, x + dx, z + dz) &&
                          data.OceanDistance[field.Index(x + dx, z + dz)] > 0f;
            var backward = InBounds(field, x - dx, z - dz) &&
                           data.OceanDistance[field.Index(x - dx, z - dz)] > 0f;
            if (forward && backward)
            {
                return (heights[field.Index(x + dx, z + dz)] -
                        heights[field.Index(x - dx, z - dz)]) / (2f * cell);
            }

            if (forward)
                return (heights[field.Index(x + dx, z + dz)] - current) / cell;
            if (backward)
                return (current - heights[field.Index(x - dx, z - dz)]) / cell;
            return 0f;
        }

        private static bool InBounds(LandformField field, int x, int z) =>
            x >= 0 && z >= 0 && x < field.Width && z < field.Height;

        private static float ResolveBeachHeight(BeachRow data, float distance, float aboveSea, float weight)
        {
            // Cardinal contour distance walks grid steps, so center-to-waterline starts half a cell closer.
            var fromShore = Mathf.Max(0f, distance - data.Field.CellSize * 0.5f);
            var grade = data.Height * 1.23f / data.Width;
            var side = Mathf.Max(0.2f, fromShore * grade);
            return Mathf.Lerp(aboveSea, Mathf.Min(aboveSea, side), weight);
        }

        /// <summary>
        ///     Classifies the shore after grading: every graded cell is a beach and therefore was at
        ///     most 8 degrees; coast steeper than 25 degrees is a cliff and was left ungraded.
        /// </summary>
        private static void ExportCoast(BeachRow data)
        {
            var field = data.Field;
            var beach = new StringBuilder(4096);
            var cliff = new StringBuilder(2048);
            var beachCells = 0;
            var cliffCells = 0;
            var maxBeachSlope = 0f;
            var minCliffSlope = 0f;
            for (var z = 0; z < field.Height; z++)
            for (var x = 0; x < field.Width; x++)
            {
                var index = field.Index(x, z);
                var distance = data.OceanDistance[index];
                if (distance <= 0f || distance >= data.Width || data.Protected[index])
                    continue;

                var aboveSea = data.Source[index] - data.SeaLevel;
                if (aboveSea <= 0f || aboveSea > data.Height * 3f)
                    continue;

                var slope = InlandSlope(field.WorldHeights, data, x, z);
                var slopeDegrees = Mathf.Atan(slope) * Mathf.Rad2Deg;
                // Margin: tunnels and infrastructure reshape a few coast cells after this pass.
                if (slope > MinCliffSlope * 1.06f)
                {
                    AppendCell(cliff, cliffCells, x, z);
                    cliffCells++;
                    minCliffSlope = cliffCells == 1 ? slopeDegrees : Mathf.Min(minCliffSlope, slopeDegrees);
                    continue;
                }

                if (field.ShelteredBeachWeights[index] <= 0f || slope > MaxBeachSlope)
                    continue;

                AppendCell(beach, beachCells, x, z);
                beachCells++;
                maxBeachSlope = Mathf.Max(maxBeachSlope, slopeDegrees);
            }

            var before = CoastalTerrainUtility.LandAreaBeforeM2;
            var after = CoastalTerrainUtility.LandAreaAfterM2;
            var change = before > 0f ? (after - before) / before * 100f : 0f;
            var builder = new StringBuilder(beach.Length + cliff.Length + 256);
            builder.Append("{\"cellSize\":").Append(Number(field.CellSize));
            builder.Append(",\"origin\":[").Append(Number(field.OriginXZ.x)).Append(',')
                .Append(Number(field.OriginXZ.y)).Append(']');
            builder.Append(",\"beachCells\":").Append(beachCells);
            builder.Append(",\"maxBeachSlopeDeg\":").Append(Number(maxBeachSlope));
            builder.Append(",\"cliffCells\":").Append(cliffCells);
            builder.Append(",\"minCliffSlopeDeg\":").Append(Number(minCliffSlope));
            builder.Append(",\"removedIslets\":").Append(CoastalTerrainUtility.RemovedComponents);
            builder.Append(",\"landAreaChangePct\":").Append(Number(change));
            builder.Append(",\"beach\":[").Append(beach).Append(']');
            builder.Append(",\"cliff\":[").Append(cliff).Append(']');
            builder.Append('}');
            WorldFeatureExport.Write("w6_coast", builder.ToString());
        }

        private static void AppendCell(StringBuilder builder, int existing, int x, int z)
        {
            if (existing > 0)
                builder.Append(',');
            builder.Append(x).Append(',').Append(z);
        }

        private static string Number(float value) =>
            value.ToString("0.###", CultureInfo.InvariantCulture);

        private static void AddChangedRun(LandformField field, List<Rect> bounds, int start, int end, int z)
        {
            if (bounds == null)
                return;
            var origin = field.OriginXZ;
            var cell = field.CellSize;
            // A height sample also changes bilinear interpolation in the neighbouring cells.
            bounds.Add(Rect.MinMaxRect(origin.x + (start - 1) * cell, origin.y + (z - 1) * cell,
                origin.x + (end + 1) * cell, origin.y + (z + 2) * cell));
        }

        internal static bool[] BuildProtectedCells(LandformField field, HydrologyPlan hydrology,
            IReadOnlyList<CityFlattenPad> pads, IReadOnlyList<RoadPolyline> roads)
        {
            var result = new bool[field.WorldHeights.Length];
            var inland = new bool[result.Length];
            for (var i = 0; i < result.Length; i++)
                inland[i] = hydrology.WaterClass[i] is WorldWaterClass.River or WorldWaterClass.Lake ||
                            hydrology.IsMouthKeepOpen(i);
            var inlandDistance = BiomeOceanDistance.BuildFromMask(
                inland, field.Width, field.Height, field.CellSize, InlandWaterMarginMeters);
            for (var i = 0; i < result.Length; i++)
                result[i] = inlandDistance[i] <= InlandWaterMarginMeters || hydrology.WaterClass[i] != WorldWaterClass.None;

            if (pads != null)
                foreach (var pad in pads)
                    if (pad != null)
                        ProtectPad(field, result, pad.OuterBoundsXZ);
            if (roads != null)
                foreach (var road in roads)
                    if (road?.pointsXZ is { Count: >= 2 })
                        ProtectRoad(field, result, road);
            return result;
        }

        private static void ProtectPad(LandformField field, bool[] protectedCells, Rect pad)
        {
            var bounds = ToCellBounds(field, Expand(pad, ProtectedInfrastructureMarginMeters));
            for (var z = bounds.yMin; z < bounds.yMax; z++)
            for (var x = bounds.xMin; x < bounds.xMax; x++)
                protectedCells[field.Index(x, z)] = true;
        }

        private static void ProtectRoad(LandformField field, bool[] protectedCells, RoadPolyline road)
        {
            var radius = road.widthMeters * 0.5f + ProtectedInfrastructureMarginMeters;
            for (var i = 1; i < road.pointsXZ.Count; i++)
                ProtectRoadSegment(field, protectedCells, road.pointsXZ[i - 1], road.pointsXZ[i], radius);
        }

        internal static void ProtectRoadSegment(LandformField field, bool[] protectedCells, Vector2 a, Vector2 b, float radius)
        {
            var low = Vector2.Min(a, b);
            var high = Vector2.Max(a, b);
            var box = ToCellBounds(field, Expand(Rect.MinMaxRect(low.x, low.y, high.x, high.y), radius));
            for (var z = box.yMin; z < box.yMax; z++)
            for (var x = box.xMin; x < box.xMax; x++)
                if (DistanceToSegmentSquared(field.CellCenterXZ(x, z), a, b) <= radius * radius)
                    protectedCells[field.Index(x, z)] = true;
        }

        private static float DistanceToSegmentSquared(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var t = delta.sqrMagnitude <= 0.0001f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / delta.sqrMagnitude);
            return (point - a - delta * t).sqrMagnitude;
        }

        private static Rect Expand(Rect rect, float margin) =>
            Rect.MinMaxRect(rect.xMin - margin, rect.yMin - margin, rect.xMax + margin, rect.yMax + margin);

        private static RectInt ToCellBounds(LandformField field, Rect bounds)
        {
            var min = (bounds.min - field.OriginXZ) / field.CellSize;
            var max = (bounds.max - field.OriginXZ) / field.CellSize;
            var x = Mathf.Clamp(Mathf.FloorToInt(min.x), 0, field.Width);
            var z = Mathf.Clamp(Mathf.FloorToInt(min.y), 0, field.Height);
            return new RectInt(x, z, Mathf.Clamp(Mathf.CeilToInt(max.x), x, field.Width) - x,
                Mathf.Clamp(Mathf.CeilToInt(max.y), z, field.Height) - z);
        }

        private static float Smooth01(float t) => t * t * (3f - 2f * t);
    }
}
