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
        /// <summary>
        ///     Range multiplier on the shelter high-pass.
        /// </summary>
        /// <remarks>
        ///     MEASURED WHY THIS IS NOT 1. The scale below is <c>2 / (radius * cellSize)</c>, and the
        ///     comment above records the reasoning: the high-pass magnitude is about half the blur radius on a
        ///     rounded headland. That makes the field saturate at <c>radius*cellSize/2</c> - 32 m at 16 m
        ///     cells - i.e. **at a typical headland**. So a headland and a small cove both pin to +-1 and the
        ///     field is effectively BINARY almost everywhere.
        ///     <para>
        ///     The consequence was measured with the <c>shore-paint</c> probe: 67.7% of the whole shore band
        ///     classified EXPOSED against 22.4% sheltered. The design - "sand collects in coves, rock holds
        ///     the exposed points" - therefore applied its rock rule to two thirds of the coastline, which is
        ///     what the patchy rock on a beach actually is. The probe's own acceptance criterion ("EXPOSED
        ///     should be cliff-dominated") also failed, because the biome stack paints grass and sand on
        ///     exposed shore while the coastal blend adds rock on top of it.
        ///     </para>
        ///     <para>
        ///     MEASURED NEGATIVE - keep at 1. Doubling the saturation range (0.5) was tried and did NOT
        ///     rebalance the classification: the shore band went 22.4%/67.7% sheltered/exposed to
        ///     20.4%/64.2%, and the ambiguous band grew 9.8% -> 15.4%. The 3:1 ratio is therefore in the SIGN
        ///     distribution of the high-pass, not in its saturation. The render also got worse - hard
        ///     adjacent-pixel pairs 5.477% -> 5.983% (+9.2%), and worse than the 5.714% it started at -
        ///     because grading `exposed` down also reshapes the wet/dry sand bias it modulates, and the
        ///     per-texel contest becomes less decisive rather than more. That is the same lesson as the
        ///     same-family cap and the blend-contrast softening: reducing decisiveness makes this coast
        ///     busier, not smoother.
        ///     </para>
        /// </remarks>
        private const float ShelterRangeMultiplier = 1f;

        public static float[] BuildShelter(
            float[] distance, int width, int height, float cellSizeMeters, int radiusCells)
        {
            var cellCount = Mathf.Max(0, width * height);
            var shelter = new float[cellCount];
            if (distance == null || distance.Length < cellCount || width <= 1 || height <= 1)
                return shelter;

            var radius = Mathf.Clamp(radiusCells, 1, 12);
            var blurred = BoxBlur(distance, width, height, radius);
            var scale = 2f / (radius * Mathf.Max(0.5f, cellSizeMeters)) * ShelterRangeMultiplier;
            for (var i = 0; i < cellCount; i++)
            {
                var d = distance[i];
                if (float.IsPositiveInfinity(d) || float.IsNaN(d))
                    continue;

                shelter[i] = Mathf.Clamp((d - blurred[i]) * scale, -1f, 1f);
            }

            return shelter;
        }

        // ---------------------------------------------------------------------------------------------
        // MEASURED NEGATIVE - a shelter re-centring pass was built twice and reverted twice. Recorded so
        // it is not attempted a third time.
        //
        //   MEAN-centring (subtract the grid mean): the shore-band split was BYTE-IDENTICAL afterwards
        //   (sheltered n=278 of 1239). The field is therefore already mean-centred, so the 3:1 split is a
        //   COUNT asymmetry from the magnitude distribution - many shallow recesses, few strong
        //   protrusions - and a small shift cannot move a value across zero when the typical magnitude is
        //   far larger.
        //
        //   MEDIAN-centring (subtract the grid median, which forces a 50/50 split by construction): the
        //   shore-band counts were ALSO unchanged (278 / 839). That is not a contradiction - it is the
        //   point. The median balances all 562,500 cells, and the map is overwhelmingly inland, so the
        //   global median says nothing about the ~1,239 CELLS THE DESIGN ACTUALLY CONSUMES. Centring the
        //   whole field cannot rebalance a coastal subset.
        //
        // So: the 68% exposed share is a property of how this coastline's high-pass is distributed, and the
        // only levers that move it are the ones that change the RESPONSE to it (downstream) or the
        // coastline's shape. Do not re-attempt field-level re-centring.
        // ---------------------------------------------------------------------------------------------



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
