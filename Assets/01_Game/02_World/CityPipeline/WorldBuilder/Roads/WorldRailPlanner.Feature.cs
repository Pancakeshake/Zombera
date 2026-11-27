using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Offline map export: stations and links as plain JSON the render overlay and gate can read.
    public static partial class WorldRailPlanner
    {
        public static void PublishFeature(WorldRailPlan plan, WorldSitePlan sites) =>
            WriteFeaturePlan(plan, sites);

        private static void WriteFeaturePlan(WorldRailPlan plan, WorldSitePlan sites)
        {
            if (!WorldFeatureExport.Enabled)
                return;

            var majors = new HashSet<ulong>();
            foreach (var site in sites.CitySites)
                if (site != null && site.SiteType >= CitySiteType.City)
                    majors.Add(site.StableId);

            var json = new StringBuilder(1 << 16);
            var reached = 0;
            json.Append("{\"stations\":[");
            for (var i = 0; i < plan.Stations.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                var station = plan.Stations[i];
                var major = majors.Contains(station.SiteId);
                if (major)
                    reached++;
                json.Append("{\"id\":\"").Append(station.SiteId).Append("\",\"name\":\"")
                    .Append(Escape(station.Name)).Append("\",\"major\":")
                    .Append(major ? "true" : "false")
                    .Append(",\"track\":");
                AppendPoint(json, station.TrackXZ);
                json.Append(",\"center\":");
                AppendPoint(json, station.CenterXZ);
                json.Append('}');
            }

            json.Append("],\"links\":[");
            for (var i = 0; i < plan.Links.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                var link = plan.Links[i];
                json.Append("{\"from\":\"").Append(link.FromSiteId).Append("\",\"to\":\"")
                    .Append(link.ToSiteId).Append("\",\"points\":[");
                for (var p = 0; p < link.Centerline.Count; p++)
                {
                    if (p > 0)
                        json.Append(',');
                    AppendPoint(json, link.Centerline[p]);
                }
                json.Append("]}");
            }
            json.Append("],\"majorCities\":").Append(reached).Append(",\"majorTotal\":").Append(majors.Count)
                .Append(",\"omissions\":[");
            for (var i = 0; i < plan.Omissions.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                json.Append('"').Append(Escape(plan.Omissions[i])).Append('"');
            }
            json.Append("],\"tunnels\":[");
            AppendPlaceholders(json, plan, tunnels: true);
            json.Append("],\"viaducts\":[");
            AppendPlaceholders(json, plan, tunnels: false);
            json.Append("],\"stampedCutMaxMeters\":").Append(Number(_stampedCutMaxMeters))
                .Append(",\"stampedFillMaxMeters\":").Append(Number(_stampedFillMaxMeters))
                .Append(",\"tunnelCoverMaxMeters\":").Append(Number(_tunnelCoverMaxMeters))
                .Append(",\"viaductHeightMaxMeters\":").Append(Number(_viaductHeightMaxMeters))
                .Append(",\"dryBridgeCount\":").Append(_dryBridgeCount)
                .Append(",\"dryBridgeLengthMeters\":").Append(Number(_dryBridgeLengthMeters))
                .Append(",\"dryBridgeDropped\":").Append(_dryBridgeDropped)
                .Append('}');
            WorldFeatureExport.Write("w11_rail", json.ToString());
        }

        private static void AppendPlaceholders(StringBuilder json, WorldRailPlan plan, bool tunnels)
        {
            var first = true;
            for (var linkIndex = 0; linkIndex < plan.Links.Count; linkIndex++)
            {
                var spans = tunnels ? plan.Links[linkIndex].Tunnels : plan.Links[linkIndex].Viaducts;
                foreach (var span in spans)
                {
                    if (!first)
                        json.Append(',');
                    first = false;
                    json.Append("{\"link\":").Append(linkIndex).Append(",\"first\":").Append(span.FirstPoint)
                        .Append(",\"last\":").Append(span.LastPoint).Append(",\"length\":")
                        .Append(Number(span.LengthMeters)).Append('}');
                }
            }
        }

        private static void AppendPoint(StringBuilder json, Vector2 point)
        {
            json.Append('[').Append(Number(point.x)).Append(',').Append(Number(point.y)).Append(']');
        }

        private static void AppendPoint(StringBuilder json, Vector3 point)
        {
            json.Append('[').Append(Number(point.x)).Append(',').Append(Number(point.y)).Append(',')
                .Append(Number(point.z)).Append(']');
        }

        private static string Number(float value) =>
            value.ToString("0.##", CultureInfo.InvariantCulture);

        private static string Escape(string value) =>
            string.IsNullOrEmpty(value) ? string.Empty : value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}
