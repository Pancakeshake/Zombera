using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Exports the inland-water gate numbers and the surface they were measured from, for the
    ///     offline map overlay and the per-seed gate. A no-op inside Unity.
    /// </summary>
    public static class InlandWaterGateExport
    {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        /// <summary>
        ///     Writes the gate verdict, every issue, and each river's control and ribbon-sample heights.
        ///     The ribbon is re-sampled so the exported edge-mismatch count belongs to the field that is
        ///     being exported, not to the pass that produced the report.
        /// </summary>
        public static void Write(
            LandformField field,
            WaterRibbonValidationSettings crest,
            InlandWaterFootprintPlan footprint,
            InlandWaterFootprintReport report,
            bool carveGate)
        {
            if (!WorldFeatureExport.Enabled || footprint == null || report == null || field == null)
                return;

            var samples = CountRibbonSamples(footprint, crest);
            var json = new StringBuilder(1 << 16);
            json.Append("{\"carveGate\":").Append(carveGate ? "true" : "false");
            json.Append(",\"issues\":").Append(report.Issues.Count);
            json.Append(",\"ribbonSamples\":").Append(samples);
            json.Append(",\"hiddenPoolCells\":").Append(CountHiddenPoolCells(field, footprint, crest));
            json.Append(",\"rasterLimitedBed\":").Append(CountRasterLimitedBed(footprint, report));
            json.Append(",\"byFailure\":{");
            AppendCount(json, report, InlandWaterFootprintFailure.UphillOvershoot, "uphill");
            json.Append(',');
            AppendCount(json, report, InlandWaterFootprintFailure.EdgeMismatch, "edgeMismatch");
            json.Append(',');
            AppendCount(json, report, InlandWaterFootprintFailure.BankFreeboard, "bankFreeboard");
            json.Append(',');
            AppendCount(json, report, InlandWaterFootprintFailure.BedClearance, "bedClearance");
            json.Append('}');
            json.Append(",\"features\":[");
            AppendFeatures(json, footprint, crest);
            json.Append(']');
            json.Append(",\"issueList\":[");
            AppendIssues(json, report);
            json.Append("]}");

            WorldFeatureExport.Write("w1_water", json.ToString());
        }

        private static void AppendCount(
            StringBuilder json, InlandWaterFootprintReport report,
            InlandWaterFootprintFailure failure, string name) =>
            json.Append('"').Append(name).Append("\":")
                .Append(report.CountOf(failure).ToString(Invariant));

        private static void AppendIssues(StringBuilder json, InlandWaterFootprintReport report)
        {
            for (var i = 0; i < report.Issues.Count; i++)
            {
                var issue = report.Issues[i];
                if (i > 0)
                    json.Append(',');
                json.Append("{\"id\":").Append(issue.StableId.ToString(Invariant))
                    .Append(",\"point\":").Append(issue.PointIndex)
                    .Append(",\"failure\":\"").Append(issue.Failure.ToString()).Append('"')
                    .Append(",\"measured\":").Append(F(issue.MeasuredMeters))
                    .Append(",\"limit\":").Append(F(issue.LimitMeters))
                    .Append(",\"x\":").Append(F(issue.WorldXZ.x))
                    .Append(",\"z\":").Append(F(issue.WorldXZ.y))
                    .Append(",\"note\":\"").Append(Escape(issue.Note)).Append('"')
                    .Append('}');
            }
        }

        /// <summary>
        ///     Every control point, plus the ribbon the renderer draws through it. The ribbon heights are what
        ///     the uphill gate measures, so a failure can be read against the curve rather than the chart.
        /// </summary>
        private static void AppendFeatures(
            StringBuilder json, InlandWaterFootprintPlan footprint, WaterRibbonValidationSettings crest)
        {
            var sampler = new WaterRibbonSampler();
            var features = footprint.Features;
            var written = 0;
            for (var f = 0; f < features.Count; f++)
            {
                var feature = features[f];
                if (feature?.Points == null)
                    continue;
                if (written++ > 0)
                    json.Append(',');

                json.Append("{\"id\":").Append(feature.StableId.ToString(Invariant));
                json.Append(",\"kind\":\"").Append(feature.IsRiver ? "River" : "Lake").Append('"');
                json.Append(",\"points\":[");
                for (var p = 0; p < feature.Points.Count; p++)
                {
                    var point = feature.Points[p];
                    if (p > 0)
                        json.Append(',');
                    json.Append("{\"x\":").Append(F(point.CenterXZ.x))
                        .Append(",\"z\":").Append(F(point.CenterXZ.y))
                        .Append(",\"y\":").Append(F(point.SurfaceWorldY))
                        .Append(",\"half\":").Append(F(point.TargetWetHalfWidthMeters))
                        .Append(",\"skipped\":").Append(point.CarveSkipped ? "true" : "false")
                        .Append(",\"role\":").Append((int)point.Role).Append('}');
                }

                json.Append("],\"ribbon\":[");
                if (feature.Points.Count >= 2 &&
                    InlandWaterFootprintPlan.TrySampleRenderedRibbon(feature, crest, sampler))
                {
                    for (var s = 0; s < sampler.Count; s++)
                    {
                        var center = sampler.Center(s);
                        if (s > 0)
                            json.Append(',');
                        json.Append('[').Append(F(center.x)).Append(',')
                            .Append(F(center.y)).Append(',').Append(F(center.z)).Append(']');
                    }
                }

                json.Append("]}");
            }
        }

        /// <summary>
        ///     Bed-clearance issues sitting at a control whose bed the 15 m raster floor widened, i.e. the
        ///     accepted sub-cell samples the stage caps. They are excluded from the runner's published water
        ///     count, so the gate has to report them here to reconstruct that count.
        /// </summary>
        private static int CountRasterLimitedBed(InlandWaterFootprintPlan footprint, InlandWaterFootprintReport report)
        {
            if (footprint == null || report == null)
                return 0;

            var count = 0;
            for (var i = 0; i < report.Issues.Count; i++)
            {
                var issue = report.Issues[i];
                if (issue.Failure != InlandWaterFootprintFailure.BedClearance)
                    continue;
                var point = FindPoint(footprint, issue.StableId, issue.PointIndex);
                if (point != null && point.DugBedHalfWidthMeters > point.BedHalfWidthMeters + 0.01f)
                    count++;
            }

            return count;
        }

        private static InlandWaterFootprintPlan.Point FindPoint(
            InlandWaterFootprintPlan footprint, ulong stableId, int pointIndex)
        {
            var features = footprint.Features;
            for (var f = 0; f < features.Count; f++)
            {
                var feature = features[f];
                if (feature == null || feature.StableId != stableId)
                    continue;
                if (pointIndex < 0 || pointIndex >= feature.Points.Count)
                    return null;
                return feature.Points[pointIndex];
            }

            return null;
        }

        private static int CountRibbonSamples(
            InlandWaterFootprintPlan footprint, WaterRibbonValidationSettings crest)
        {
            var sampler = new WaterRibbonSampler();
            var total = 0;
            var features = footprint.Features;
            for (var f = 0; f < features.Count; f++)
            {
                var feature = features[f];
                if (feature?.Points == null || feature.Points.Count < 2)
                    continue;
                if (InlandWaterFootprintPlan.TrySampleRenderedRibbon(feature, crest, sampler))
                    total += sampler.Count;
            }

            return total;
        }

        /// <summary>
        ///     Coarse cells whose drawn river surface sits below the ground it crosses, i.e. water that would be
        ///     hidden. Where a course climbs a ridge the surface is held at the lower pool level, so the water runs
        ///     under the hill instead of up it; this is the area W2's reroute has to remove.
        /// </summary>
        private static int CountHiddenPoolCells(
            LandformField field, InlandWaterFootprintPlan footprint, WaterRibbonValidationSettings crest)
        {
            if (field == null)
                return 0;

            var sampler = new WaterRibbonSampler();
            var cells = new HashSet<int>();
            var features = footprint.Features;
            for (var f = 0; f < features.Count; f++)
            {
                var feature = features[f];
                if (feature?.Points == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;
                if (!InlandWaterFootprintPlan.TrySampleRenderedRibbon(feature, crest, sampler))
                    continue;

                for (var s = 0; s < sampler.Count; s++)
                {
                    var center = sampler.Center(s);
                    var ground = LandformFieldSampling.SampleBilinear(field, center.x, center.z);
                    if (center.y >= ground - 0.25f)
                        continue;

                    var x = Mathf.FloorToInt((center.x - field.OriginXZ.x) / field.CellSize);
                    var z = Mathf.FloorToInt((center.z - field.OriginXZ.y) / field.CellSize);
                    if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                        continue;
                    cells.Add(field.Index(x, z));
                }
            }

            return cells.Count;
        }

        private static string F(float value) => value.ToString("F3", Invariant);

        private static string Escape(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;
            return text.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
