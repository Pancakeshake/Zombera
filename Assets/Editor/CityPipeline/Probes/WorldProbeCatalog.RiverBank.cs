#if UNITY_EDITOR
// WorldProbeCatalog.RiverBank.cs
// Cross-sections of the terrain either side of the river spline, at the reach's HIGHEST and LOWEST surface controls,
// 200 stations each. Answers the question the carve cannot answer about itself: how uneven is the ground the channel
// has to blend into, and by how much?
//
// WHY THOSE TWO STATIONS. A blend rule that looks calm at an average station can be hopeless at the extremes, and the
// extremes are where the owner saw the problem. Measuring the highest and the lowest surface control puts the two worst
// cases side by side instead of averaging them into a number that describes neither.
//
// WHY 200 PER STATION. At a 1 m step over a 200 m band that is fine enough to see a single 15 m cell's contribution --
// which matters, because the planning raster IS 15 m and a 20-point profile cannot tell a smooth bank from a staircase.

using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string RiverBankProbe = "river-bank";

        /// <summary>Stations per cross-section. The owner asked for 200.</summary>
        private const int RiverBankStations = 200;

        /// <summary>Half-width of the sampled band either side of the spline, in metres.</summary>
        private const float RiverBankHalfBandMeters = 100f;

        /// <summary>Half-width of the edge table, in metres - just past the lip so the join is visible.</summary>
        private const float RiverBankEdgeWindowMeters = 45f;

        private static EditorJobResult RunRiverBank(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var service = UnityEngine.Object.FindFirstObjectByType<WorldBuilderService>(
                UnityEngine.FindObjectsInactive.Include);
            var plan = service != null && service.Artifacts != null ? service.Artifacts.Hydrology : null;
            var field = service != null && service.Artifacts != null ? service.Artifacts.Landforms : null;
            var footprint = plan?.FootprintPlan;
            if (footprint == null)
                return EditorJobResult.Failure(
                    "no footprint plan: build the world to CarveWaterFeatures first", builder.ToString());

            var rivers = 0;
            for (var f = 0; f < footprint.Features.Count; f++)
            {
                var feature = footprint.Features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 4)
                    continue;

                rivers++;
                AppendRiverBank(builder, sampler, feature, field);
            }

            if (rivers == 0)
                builder.AppendLine("no river features in the footprint plan");

            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        private static void AppendRiverBank(StringBuilder builder, TerrainGridSampler sampler,
            InlandWaterFootprintPlan.Feature feature, LandformField field)
        {
            var points = feature.Points;

            // The extremes of the WATER SURFACE, not of the ground: the blend has to work at the highest and lowest
            // level the reach actually carries.
            var high = 0;
            var low = 0;
            for (var i = 1; i < points.Count; i++)
            {
                if (points[i].SurfaceWorldY > points[high].SurfaceWorldY) high = i;
                if (points[i].SurfaceWorldY < points[low].SurfaceWorldY) low = i;
            }

            builder.Append("river stableId=").Append(feature.StableId)
                .Append(" controls=").Append(points.Count)
                .AppendLine();

            AppendSection(builder, sampler, points, high, "HIGHEST surface", field);
            AppendSection(builder, sampler, points, low, "LOWEST surface", field);
            // THE EXTREMES ARE NOT WHERE THE TERRACING IS. The owner's vertical fins are on the ordinary mid-reach
            // banks, which neither extreme covers - so the two worst-case stations were measuring a defect that was
            // never there while the one that was stayed unmeasured.
            AppendSection(builder, sampler, points, points.Count / 2, "MID reach", field);
            AppendSection(builder, sampler, points, points.Count / 4, "QUARTER reach", field);
            AppendSection(builder, sampler, points, points.Count * 3 / 4, "THREE-QUARTER reach", field);
            AppendReachStatistics(builder, sampler, points);
        }

        /// <summary>
        ///     The same cross-section at every 10th control, reduced to the numbers a blend rule is chosen from.
        /// </summary>
        /// <remarks>
        ///     TWO STATIONS CANNOT CHOOSE A RULE. The highest and lowest surface controls are the two worst cases in the
        ///     reach, so a rule fitted to them is fitted to outliers. This walks the whole length and reports the
        ///     DISTRIBUTION, so "the worst step is 5 m" becomes "the median section is smooth and 8 per cent are not" -
        ///     which are different problems with different fixes.
        ///     <para>
        ///     IT ALSO SEPARATES THE CARVE FROM THE LAND. Samples are split by offset: inside the carve's reach
        ///     (`RiverCorridorMarginMeters`) the ground has been written by this pipeline, outside it is the terrain the
        ///     landforms produced and nothing in the water passes touched. A step that appears only OUTSIDE is the
        ///     landscape's own and no carve rule can fix it; one that appears only INSIDE is ours.
        ///     </para>
        /// </remarks>
        private static void AppendReachStatistics(
            StringBuilder builder, TerrainGridSampler sampler,
            System.Collections.Generic.List<InlandWaterFootprintPlan.Point> points)
        {
            const int Stride = 10;
            var sections = 0;
            var insideSteps = new System.Collections.Generic.List<float>();
            var outsideSteps = new System.Collections.Generic.List<float>();
            var spreads = new System.Collections.Generic.List<float>();
            var innerSpreads = new System.Collections.Generic.List<float>();

            for (var index = 0; index + 1 < points.Count; index += Stride)
            {
                var a = points[index];
                var b = points[index + 1];
                var tangent = (b.CenterXZ - a.CenterXZ).normalized;
                if (tangent.sqrMagnitude < 0.0001f)
                    continue;
                var normal = new Vector2(-tangent.y, tangent.x);
                var surface = a.SurfaceWorldY;

                float previous = float.NaN;
                float previousOffset = 0f;
                var min = float.MaxValue;
                var max = float.MinValue;
                var innerMin = float.MaxValue;
                var innerMax = float.MinValue;
                var any = false;

                for (var s = 0; s < RiverBankStations; s++)
                {
                    var t = s / (float)(RiverBankStations - 1);
                    var offset = Mathf.Lerp(-RiverBankHalfBandMeters, RiverBankHalfBandMeters, t);
                    var p = a.CenterXZ + normal * offset;
                    if (!sampler.TrySampleHeight(p.x, p.y, out var ground))
                        continue;

                    var delta = ground - surface;
                    any = true;
                    if (delta < min) min = delta;
                    if (delta > max) max = delta;
                    if (Mathf.Abs(offset) <= InlandWaterFootprintPlan.RiverCorridorMarginMeters)
                    {
                        if (delta < innerMin) innerMin = delta;
                        if (delta > innerMax) innerMax = delta;
                    }

                    if (!float.IsNaN(previous))
                    {
                        var step = Mathf.Abs(delta - previous);
                        // Attribute the step to the side it sits on: both samples inside the corridor means the carve
                        // made this ground, otherwise it is the landscape's.
                        if (Mathf.Abs(offset) <= InlandWaterFootprintPlan.RiverCorridorMarginMeters &&
                            Mathf.Abs(previousOffset) <= InlandWaterFootprintPlan.RiverCorridorMarginMeters)
                            insideSteps.Add(step);
                        else
                            outsideSteps.Add(step);
                    }

                    previous = delta;
                    previousOffset = offset;
                }

                if (!any)
                    continue;

                sections++;
                spreads.Add(max - min);
                innerSpreads.Add(innerMax - innerMin);
            }

            if (sections == 0)
            {
                builder.AppendLine("  reach statistics: no sections sampled");
                return;
            }

            builder.Append("  REACH STATISTICS over ").Append(sections)
                .Append(" section(s), every ").Append(Stride).AppendLine("th control:");
            AppendDistribution(builder, "full spread (200m band)", spreads);
            AppendDistribution(builder, "inner spread (carve reach)", innerSpreads);
            AppendDistribution(builder, "step INSIDE the carve", insideSteps);
            AppendDistribution(builder, "step OUTSIDE the carve (natural land)", outsideSteps);
        }

        /// <summary>Median, 90th percentile and max, so a handful of bad sections cannot hide in a mean.</summary>
        private static void AppendDistribution(
            StringBuilder builder, string label, System.Collections.Generic.List<float> values)
        {
            if (values.Count == 0)
            {
                builder.Append("    ").Append(label.PadRight(34)).AppendLine(" no samples");
                return;
            }

            values.Sort();
            var median = values[values.Count / 2];
            var p90 = values[Mathf.Min(values.Count - 1, Mathf.RoundToInt(values.Count * 0.9f))];
            var max = values[values.Count - 1];

            builder.Append("    ").Append(label.PadRight(34))
                .Append(" n=").Append(values.Count.ToString().PadLeft(6))
                .Append("  median=").Append(median.ToString("F2").PadLeft(7))
                .Append("  p90=").Append(p90.ToString("F2").PadLeft(7))
                .Append("  max=").Append(max.ToString("F2").PadLeft(7))
                .AppendLine();
        }

        private static void AppendSection(StringBuilder builder, TerrainGridSampler sampler,
            System.Collections.Generic.List<InlandWaterFootprintPlan.Point> points, int index, string label,
            LandformField field)
        {
            // A tangent needs two distinct controls; clamp at the ends.
            var a = points[Mathf.Clamp(index, 0, points.Count - 2)];
            var b = points[Mathf.Clamp(index + 1, 1, points.Count - 1)];
            var tangent = (b.CenterXZ - a.CenterXZ).normalized;
            if (tangent.sqrMagnitude < 0.0001f)
                tangent = Vector2.right;
            var normal = new Vector2(-tangent.y, tangent.x);

            var surface = points[index].SurfaceWorldY;
            var halfWidth = points[index].TargetWetHalfWidthMeters;

            builder.Append("  ").Append(label).Append(" at control ").Append(index)
                .Append(" (").Append(a.CenterXZ.x.ToString("F0")).Append(',').Append(a.CenterXZ.y.ToString("F0"))
                .Append(")  surfaceY=").Append(surface.ToString("F2"))
                .Append("  halfWidth=").Append(halfWidth.ToString("F1"))
                .AppendLine();

            var min = float.MaxValue;
            var max = float.MinValue;
            var sum = 0f;
            var count = 0;
            var worstStep = 0f;
            float previous = float.NaN;
            var samples = new float[RiverBankStations];
            var offsets = new float[RiverBankStations];
            var valid = new bool[RiverBankStations];
            var fieldDelta = new float[RiverBankStations];

            for (var s = 0; s < RiverBankStations; s++)
            {
                var t = s / (float)(RiverBankStations - 1);
                var offset = Mathf.Lerp(-RiverBankHalfBandMeters, RiverBankHalfBandMeters, t);
                var p = points[index].CenterXZ + normal * offset;

                offsets[s] = offset;
                if (field != null)
                    fieldDelta[s] = LandformFieldSampling.SampleBilinear(field, p.x, p.y) - surface;

                if (!sampler.TrySampleHeight(p.x, p.y, out var ground))
                    continue;

                var delta = ground - surface;
                samples[s] = delta;
                valid[s] = true;
                count++;
                sum += delta;
                if (delta < min) min = delta;
                if (delta > max) max = delta;

                if (!float.IsNaN(previous))
                    worstStep = Mathf.Max(worstStep, Mathf.Abs(delta - previous));
                previous = delta;
            }

            if (count == 0)
            {
                builder.AppendLine("    no samples");
                return;
            }

            builder.Append("    delta(ground - water): min=").Append(min.ToString("+0.00;-0.00"))
                .Append("m  max=").Append(max.ToString("+0.00;-0.00"))
                .Append("m  mean=").Append((sum / count).ToString("+0.00;-0.00"))
                .Append("m  spread=").Append((max - min).ToString("F2")).Append('m')
                .AppendLine();
            builder.Append("    worst step between adjacent stations (").Append(RiverBankHalfBandMeters * 2f / (RiverBankStations - 1))
                .Append("m apart) = ").Append(worstStep.ToString("F2")).AppendLine("m");

            // THE CARVE'S OWN FIELD BESIDE THE BAKED TERRAIN, because "the bank is a wall" and "the bank is a wall in
            // the FIELD" have different owners and the finished terrain cannot tell them apart. A step in BOTH is the
            // carve's; a step only in the baked column is the heightmap overlay putting ground back.
            builder.Append("    across the channel edge - baked vs the carve's field (negative is below the water):")
                .AppendLine();
            builder.AppendLine("      offset     baked     field    owner");
            for (var s = 0; s < RiverBankStations; s++)
            {
                if (!valid[s] || Mathf.Abs(offsets[s]) > RiverBankEdgeWindowMeters)
                    continue;

                var carved = fieldDelta[s];
                var owner = float.IsNaN(carved)
                    ? "n/a"
                    : Mathf.Abs(carved - samples[s]) <= 0.05f ? "both" : "bake only";
                builder.Append("    ").Append(offsets[s].ToString("F0").PadLeft(8)).Append("  ")
                    .Append(samples[s].ToString("+0.00;-0.00").PadLeft(9)).Append("  ")
                    .Append(float.IsNaN(carved) ? "      n/a" : carved.ToString("+0.00;-0.00").PadLeft(9)).Append("   ")
                    .AppendLine(owner);
            }

            // The profile itself, printed as a column every 10th station so it fits without losing the shape.
            builder.AppendLine("    offset(m)  delta(m)   |  offset(m)  delta(m)   |  offset(m)  delta(m)");
            for (var s = 0; s < RiverBankStations; s += 10)
            {
                builder.Append("    ");
                for (var c = 0; c < 3; c++)
                {
                    var k = s + c * 7;
                    if (k >= RiverBankStations) break;
                    if (!valid[k])
                    {
                        builder.Append("       n/a          ");
                        continue;
                    }

                    builder.Append(offsets[k].ToString("F0").PadLeft(9)).Append("  ")
                        .Append(samples[k].ToString("+0.0;-0.0").PadLeft(8)).Append("   |");
                }

                builder.AppendLine();
            }
        }
    }
}
#endif
