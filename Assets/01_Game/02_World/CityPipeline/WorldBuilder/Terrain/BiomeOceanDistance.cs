using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Multi-source BFS distance from each cell to the nearest OCEAN cell, for contour-keyed shore
    /// classification.
    /// <para>
    /// WHY: the Shore band used to be measured from the nearest MAP EDGE
    /// (<c>BiomeClassifier.Coast</c> fed it the warped edge distance). Once the landmass owns the
    /// coastline, that band no longer sits on the water - it sits on a straight line parallel to the map
    /// border, so the painted shore disagrees with the terrain's shore. Distance from the actual ocean,
    /// measured by flood fill, follows whatever shape the landmass has.
    /// </para>
    /// <para>
    /// Ocean cells themselves are 0; land cells get their walking distance inland; everything beyond the
    /// cap is Infinity so callers can skip it cheaply.
    /// </para>
    /// </summary>
    public static class BiomeOceanDistance
    {
        private static readonly Vector2Int[] Cardinal =
        {
            new(1, 0), new(-1, 0), new(0, 1), new(0, -1)
        };

        /// <summary>
        ///     Builds the distance field, or an all-Infinity field when the hydrology grid does not match
        ///     <paramref name="cellCount"/> (in which case callers fall back to no shore band at all rather
        ///     than classifying on a wrong grid).
        /// </summary>
        public static float[] Build(
            HydrologyPlan hydrology, int cellCount, float maxMeters)
        {
            var distance = new float[cellCount];
            for (var i = 0; i < cellCount; i++)
                distance[i] = float.PositiveInfinity;

            if (hydrology == null || hydrology.WaterClass == null)
                return distance;
            if (hydrology.Width * hydrology.Height != cellCount)
                return distance;

            var width = hydrology.Width;
            var height = hydrology.Height;
            var mask = new bool[cellCount];
            for (var i = 0; i < cellCount; i++)
                mask[i] = hydrology.WaterClass[i] == WorldWaterClass.Ocean;

            return BuildFromMask(
                mask, width, height, Mathf.Max(0.5f, hydrology.CellSizeMeters), maxMeters);
        }

        /// <summary>
        ///     Distance field from a caller-supplied ocean mask. Exposed so a diagnostic can measure the same
        ///     quantity from its own sampling instead of reimplementing the algorithm and drifting from it.
        /// </summary>
        public static float[] BuildFromMask(
            bool[] oceanMask, int width, int height, float cellSizeMeters, float maxMeters)
        {
            var cellCount = width * height;
            var distance = new float[cellCount];
            for (var i = 0; i < cellCount; i++)
                distance[i] = float.PositiveInfinity;

            if (oceanMask == null || oceanMask.Length < cellCount || width <= 1 || height <= 1)
                return distance;

            var cellSize = Mathf.Max(0.5f, cellSizeMeters);
            var cap = Mathf.Max(cellSize, maxMeters);

            var queue = new Queue<int>(width * 2);
            for (var i = 0; i < cellCount; i++)
            {
                if (!oceanMask[i])
                    continue;
                distance[i] = 0f;
                queue.Enqueue(i);
            }

            while (queue.Count > 0)
            {
                var index = queue.Dequeue();
                var current = distance[index];
                if (current >= cap)
                    continue;

                var x = index % width;
                var z = index / width;
                var next = current + cellSize;
                for (var n = 0; n < Cardinal.Length; n++)
                {
                    var nx = x + Cardinal[n].x;
                    var nz = z + Cardinal[n].y;
                    if (nx < 0 || nz < 0 || nx >= width || nz >= height)
                        continue;

                    var neighbour = nz * width + nx;
                    if (distance[neighbour] <= next)
                        continue;

                    distance[neighbour] = next;
                    queue.Enqueue(neighbour);
                }
            }

            return distance;
        }

        /// <summary>
        ///     Writes the signed shelter field into <paramref name="field"/>: a high-pass of the ocean
        ///     distance, which is a cheap stand-in for shoreline curvature.
        ///     <para>
        ///     For a distance field, the difference from its local mean is the shape signal:
        ///     on a headland the land is closer to water than its surroundings (negative), and inside a cove
        ///     it is further (positive). A pure distance value cannot express this - it only says how far
        ///     inland a cell is, which is true of a straight coast and a wavy one alike.
        ///     </para>
        ///     <para>
        ///     Scaled by the blur radius so the result is roughly [-1, 1] without needing a per-map constant
        ///     (measured: the high-pass magnitude is about half the blur radius on a rounded headland).
        ///     </para>
        /// </summary>
        public static void FillShelter(
            float[] distance, BiomeField field, int radiusCells, float cellSizeMeters)
        {
            if (field == null || distance == null)
                return;

            var shelter = BuildShelter(distance, field.Width, field.Height, cellSizeMeters, radiusCells);
            var cellCount = Mathf.Min(shelter.Length, field.ShoreShelter.Length);
            for (var i = 0; i < cellCount; i++)
                field.ShoreShelter[i] = shelter[i];
        }

        /// <summary>
        ///     The shelter field on its own, for callers that are not writing a <see cref="BiomeField"/>
        ///     (diagnostics). Same algorithm as <see cref="FillShelter"/>.
        /// </summary>
        public static float[] BuildShelter(
            float[] distance, int width, int height, float cellSizeMeters, int radiusCells)
        {
            var cellCount = Mathf.Max(0, width * height);
            var shelter = new float[cellCount];
            if (distance == null || distance.Length < cellCount || width <= 1 || height <= 1)
                return shelter;

            var radius = Mathf.Clamp(radiusCells, 1, 12);
            var blurred = BoxBlur(distance, width, height, radius);
            var scale = 2f / (radius * Mathf.Max(0.5f, cellSizeMeters));
            for (var i = 0; i < cellCount; i++)
            {
                var d = distance[i];
                if (float.IsPositiveInfinity(d) || float.IsNaN(d))
                    continue;

                shelter[i] = Mathf.Clamp((d - blurred[i]) * scale, -1f, 1f);
            }

            return shelter;
        }

        /// <summary>Separable box blur, so the shelter pass stays O(cells) rather than O(cells x radius²).</summary>
        private static float[] BoxBlur(float[] source, int width, int height, int radius)
        {
            var horizontal = new float[width * height];
            for (var z = 0; z < height; z++)
            {
                var row = z * width;
                for (var x = 0; x < width; x++)
                {
                    var sum = 0f;
                    var count = 0;
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        var sx = x + dx;
                        if (sx < 0 || sx >= width)
                            continue;
                        var value = source[row + sx];
                        if (float.IsPositiveInfinity(value) || float.IsNaN(value))
                            continue;
                        sum += value;
                        count++;
                    }

                    horizontal[row + x] = count > 0 ? sum / count : source[row + x];
                }
            }

            var blurred = new float[width * height];
            for (var x = 0; x < width; x++)
            {
                for (var z = 0; z < height; z++)
                {
                    var sum = 0f;
                    var count = 0;
                    for (var dz = -radius; dz <= radius; dz++)
                    {
                        var sz = z + dz;
                        if (sz < 0 || sz >= height)
                            continue;
                        var value = horizontal[sz * width + x];
                        if (float.IsPositiveInfinity(value) || float.IsNaN(value))
                            continue;
                        sum += value;
                        count++;
                    }

                    blurred[z * width + x] = count > 0 ? sum / count : horizontal[z * width + x];
                }
            }

            return blurred;
        }
    }
}
