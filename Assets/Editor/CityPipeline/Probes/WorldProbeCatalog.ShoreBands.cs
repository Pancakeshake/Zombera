#if UNITY_EDITOR
// WorldProbeCatalog.ShoreBands.cs
// Measures shelf and beach width at hundreds of points along the real coastline.
//
// WHY: whether the shore bands "follow the contour" is not judgeable from a height-shaded map - the
// colour ramp saturates at the trench floor, so a deeper sea just looks uniformly dark. The decidable
// question is numerical: a band still keyed to the nearest map edge has a nearly CONSTANT width at every
// sample, whereas a band following the landmass varies with local slope - wide on gentle shores, absent
// on cliffs. So this reports the width distribution and its spread.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string ShoreBandsProbe = "shore-bands";

        private const float BandShelfDepthMeters = 8f;
        private const float BandBeachTopMeters = 7f;

        private static EditorJobResult RunShoreBands(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason,
                    builder.ToString());

            var bounds = sampler.Bounds;
            var shelf = new List<float>(512);
            var beach = new List<float>(512);
            var shoreCount = 0;
            var noBeach = 0;
            var rows = 0;

            for (var z = bounds.min.z + 400f; z <= bounds.max.z - 400f; z += 20f)
            {
                if (sampler.Exhausted)
                    break;

                rows++;
                var row = MeasureRow(sampler, bounds, z);
                if (!row.FoundShore)
                    continue;

                shoreCount++;
                if (row.ShelfWidth > 0f)
                    shelf.Add(row.ShelfWidth);
                if (row.BeachWidth < 0f)
                    noBeach++;
                else
                    beach.Add(row.BeachWidth);
            }

            builder.AppendLine("rows scanned=" + rows + " with shore=" + shoreCount);
            builder.AppendLine("beach absent (cliff/steep) on " + noBeach + " of " + shoreCount +
                               " shore rows");
            AppendStats(builder, "shelfWidth", shelf);
            AppendStats(builder, "beachWidth", beach);
            builder.AppendLine();
            builder.AppendLine("A near-constant width means the band is still keyed to the map edge; a wide");
            builder.AppendLine("spread measured against local slope means it follows the landmass contour.");
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        private readonly struct RowMeasurement
        {
            public readonly bool FoundShore;
            public readonly float ShelfWidth;
            public readonly float BeachWidth;

            public RowMeasurement(bool foundShore, float shelfWidth, float beachWidth)
            {
                FoundShore = foundShore;
                ShelfWidth = shelfWidth;
                BeachWidth = beachWidth;
            }
        }

        /// <summary>
        ///     Scans one row inland from the west edge, recording where the sea stops being deep, where it
        ///     crosses sea level, and where the land gets above the beach top.
        /// </summary>
        private static RowMeasurement MeasureRow(TerrainGridSampler sampler, Bounds bounds, float z)
        {
            var lastDeepX = float.NaN;
            var shoreX = float.NaN;
            var dryX = float.NaN;
            var limit = bounds.min.x + 1600f;

            for (var x = bounds.min.x; x <= limit; x += 2f)
            {
                if (sampler.Exhausted)
                    break;

                if (!sampler.TrySampleHeight(x, z, out var height))
                    continue;

                if (height <= -BandShelfDepthMeters)
                {
                    lastDeepX = x;
                    continue;
                }

                if (float.IsNaN(shoreX))
                {
                    if (height > 0f)
                        shoreX = x;
                    continue;
                }

                if (height > BandBeachTopMeters)
                {
                    dryX = x;
                    break;
                }
            }

            if (float.IsNaN(shoreX))
                return new RowMeasurement(false, 0f, -1f);

            var shelfWidth = float.IsNaN(lastDeepX) ? 0f : Mathf.Max(0f, shoreX - lastDeepX);
            // -1 marks "no beach found within the scan window" -> a steep or cliffed shore.
            var beachWidth = float.IsNaN(dryX) ? -1f : Mathf.Max(0f, dryX - shoreX);
            return new RowMeasurement(true, shelfWidth, beachWidth);
        }

        private static void AppendStats(StringBuilder builder, string label, List<float> values)
        {
            if (values.Count == 0)
            {
                builder.AppendLine(label + ": no samples");
                return;
            }

            values.Sort();
            var mean = 0f;
            for (var i = 0; i < values.Count; i++)
                mean += values[i];
            mean /= values.Count;

            var variance = 0f;
            for (var i = 0; i < values.Count; i++)
            {
                var d = values[i] - mean;
                variance += d * d;
            }

            variance /= values.Count;
            var deviation = Mathf.Sqrt(variance);
            builder.AppendLine(
                label + ": n=" + values.Count +
                " min=" + values[0].ToString("F0", CultureInfo.InvariantCulture) +
                " median=" + values[values.Count / 2].ToString("F0", CultureInfo.InvariantCulture) +
                " mean=" + mean.ToString("F0", CultureInfo.InvariantCulture) +
                " max=" + values[values.Count - 1].ToString("F0", CultureInfo.InvariantCulture) +
                " stdev=" + deviation.ToString("F0", CultureInfo.InvariantCulture) +
                " cv=" + (mean > 0.01f ? (deviation / mean).ToString("F2", CultureInfo.InvariantCulture) : "n/a"));
        }
    }
}
#endif
