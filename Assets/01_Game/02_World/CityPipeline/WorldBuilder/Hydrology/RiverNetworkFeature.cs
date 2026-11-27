using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Writes the planned river network for the regional map overlay and gate.
    /// </summary>
    /// <remarks>
    ///     JSON is built by hand rather than with <see cref="JsonUtility" />: the offline harness does not load
    ///     Unity's JSONSerializeModule, and this runs inside the solve. The shape is small and fixed, so a few
    ///     formatted lines are cheaper and safer than a serializer dependency.
    /// </remarks>
    internal static class RiverNetworkFeature
    {
        public static void Write(RiverNetworkPlan plan, HydrologyProfile profile)
        {
            if (plan?.Rivers == null || !WorldFeatureExport.Enabled)
                return;

            var json = new StringBuilder(4096);
            json.Append("{\"highlandHeightMeters\":").Append(F(plan.HighlandHeightMeters));
            json.Append(",\"rivers\":[");
            for (var i = 0; i < plan.Rivers.Length; i++)
            {
                if (i > 0)
                    json.Append(',');
                AppendRiver(json, plan.Rivers[i], profile);
            }

            json.Append("]}");
            WorldFeatureExport.Write("w2_rivers", json.ToString());
        }

        /// <summary>Writes the ROUTED network (authored or planned), with the per-control widths the carve sees.</summary>
        public static void WriteRivers(IReadOnlyList<RiverPolyline> rivers, float highlandHeightMeters)
        {
            if (rivers == null || !WorldFeatureExport.Enabled)
                return;

            var json = new StringBuilder(4096);
            json.Append("{\"highlandHeightMeters\":").Append(F(highlandHeightMeters));
            json.Append(",\"rivers\":[");
            for (var i = 0; i < rivers.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                var river = rivers[i];
                if (river?.PointsXZ == null)
                {
                    json.Append("{}");
                    continue;
                }

                json.Append("{\"stableId\":\"").Append(river.StableId).Append('"');
                json.Append(",\"parentStableId\":\"").Append(river.ParentRiverStableId).Append('"');
                json.Append(",\"kind\":\"").Append(river.Kind).Append('"');
                json.Append(",\"hasConfluence\":").Append(river.HasConfluence ? "true" : "false");
                json.Append(",\"confluenceXZ\":[").Append(F(river.ConfluenceXZ.x)).Append(',')
                    .Append(F(river.ConfluenceXZ.y)).Append(']');
                json.Append(",\"pointsXZ\":[");
                for (var p = 0; p < river.PointsXZ.Length; p++)
                {
                    if (p > 0)
                        json.Append(',');
                    json.Append(F(river.PointsXZ[p].x)).Append(',').Append(F(river.PointsXZ[p].y));
                }

                json.Append("],\"widths\":[");
                var widths = river.WidthMeters ?? System.Array.Empty<float>();
                for (var w = 0; w < widths.Length; w++)
                {
                    if (w > 0)
                        json.Append(',');
                    json.Append(F(widths[w]));
                }

                json.Append("]}");
            }

            json.Append("]}");
            WorldFeatureExport.Write("w2_rivers", json.ToString());
        }

        private static void AppendRiver(StringBuilder json, PlannedRiverChannel river, HydrologyProfile profile)
        {
            var points = river.Course ?? System.Array.Empty<Vector2>();
            var widths = RiverNetworkCourse.BuildWidths(profile, points.Length, river.Kind == RiverKind.MainStem);
            json.Append("{\"stableId\":\"").Append(river.StableId).Append('"');
            json.Append(",\"parentStableId\":\"").Append(river.ParentStableId).Append('"');
            json.Append(",\"kind\":\"").Append(river.Kind).Append('"');
            json.Append(",\"sourceHeightMeters\":").Append(F(river.SourceHeightMeters));
            json.Append(",\"hasConfluence\":").Append(river.HasConfluence ? "true" : "false");
            json.Append(",\"confluenceXZ\":[").Append(F(river.ConfluenceXZ.x)).Append(',')
                .Append(F(river.ConfluenceXZ.y)).Append(']');
            json.Append(",\"pointsXZ\":[");
            for (var i = 0; i < points.Length; i++)
            {
                if (i > 0)
                    json.Append(',');
                json.Append(F(points[i].x)).Append(',').Append(F(points[i].y));
            }

            json.Append("],\"widths\":[");
            for (var i = 0; i < widths.Length; i++)
            {
                if (i > 0)
                    json.Append(',');
                json.Append(F(widths[i]));
            }

            json.Append("]}");
        }

        private static string F(float value) =>
            value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
