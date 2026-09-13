using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Diagnostic shoreline profile for an inland water feature.
    /// <para>
    /// Answers the one question a render cannot: does the terrain around a waterline sit ABOVE the
    /// feature's surface (a real shore), or BELOW it (so the flat water plane stands proud of the ground
    /// and reads as a vertical wall)? For each control point the probe walks out along the bank normal and
    /// samples terrain in bands expressed as multiples of the point's shoreline radius, reporting the
    /// signed gap per band.
    /// </para>
    /// <para>
    /// This is a measurement, not a gate: nothing here writes to the field, the plan or the report.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>Band edges as multiples of the shoreline radius: inside the waterline first.</summary>
        private static readonly float[] ShoreBands =
        {
            0.25f, 0.5f, 0.75f, 1.0f, 1.1f, 1.25f, 1.5f, 2.0f, 3.0f, 4.0f
        };

        /// <summary>
        /// Reports terrain height against the water surface in bands around <paramref name="featureId"/>'s
        /// waterline. A positive band gap means terrain sits BELOW the water surface there, which is where a
        /// flat water plane will show as a wall or a hard cut-off.
        /// </summary>
        public static string DescribeShoreProfile(
            LandformField field,
            InlandWaterFootprintPlan footprint,
            ulong featureId,
            float shoulderMeters)
        {
            if (field == null || footprint == null)
                return "shore profile: no footprint";

            var features = footprint.Features;
            if (features == null)
                return "shore profile: no features";

            Feature feature = null;
            for (var f = 0; f < features.Count; f++)
            {
                if (features[f] != null && features[f].StableId == featureId)
                {
                    feature = features[f];
                    break;
                }
            }

            if (feature == null)
                return $"shore profile: feature {featureId} not found";

            var counts = new int[ShoreBands.Length];
            var below = new int[ShoreBands.Length];
            var sum = new float[ShoreBands.Length];
            var worst = new float[ShoreBands.Length];
            var worstXZ = new Vector2[ShoreBands.Length];

            for (var p = 0; p < feature.Points.Count; p++)
            {
                var point = feature.Points[p];
                var shoreline = ResolveShorelineHalfWidth(point, null);
                if (shoreline <= 0.01f)
                    continue;

                var normal = ResolveBankDirection(feature.Points, p);
                for (var b = 0; b < ShoreBands.Length; b++)
                {
                    var distance = shoreline * ShoreBands[b];
                    for (var side = -1; side <= 1; side += 2)
                    {
                        var position = point.CenterXZ + normal * (distance * side);
                        if (footprint.IsCarveExcluded(position, field))
                            continue;

                        var terrain = LandformFieldSampling.SampleBilinear(field, position.x, position.y);
                        var gap = point.SurfaceWorldY - terrain;
                        counts[b]++;
                        sum[b] += gap;
                        if (gap > 0.01f)
                            below[b]++;
                        if (gap > worst[b])
                        {
                            worst[b] = gap;
                            worstXZ[b] = position;
                        }
                    }
                }
            }

            var text = new StringBuilder();
            text.Append("shore profile ").Append(feature.Kind).Append(' ').Append(feature.StableId)
                .Append(" pts=").Append(feature.Points.Count)
                .Append(" shoulder=").Append(shoulderMeters.ToString("F0"))
                .Append("\n  band  samples  below  meanGap  worstGap  worstAt");
            for (var b = 0; b < ShoreBands.Length; b++)
            {
                if (counts[b] == 0)
                    continue;
                text.Append("\n  x").Append(ShoreBands[b].ToString("0.00")).Append("  ")
                    .Append(counts[b]).Append("  ")
                    .Append(below[b]).Append(" (").Append((100f * below[b] / counts[b]).ToString("F0")).Append("%)  ")
                    .Append((sum[b] / counts[b]).ToString("F2")).Append("  ")
                    .Append(worst[b].ToString("F2")).Append("  ")
                    .Append('(').Append(worstXZ[b].x.ToString("F0")).Append(',')
                    .Append(worstXZ[b].y.ToString("F0")).Append(')');
            }

            return text.ToString();
        }
    }
}
