using System.Globalization;
using System.Text;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Feature JSON consumed by the offline map overlay and gate.</summary>
    public static partial class SeaLanePlanner
    {
        /// <summary>
        ///     Writes compact JSON directly instead of using <c>JsonUtility</c>, whose
        ///     <c>UnityEngine.JSONSerializeModule</c> is not present in the offline harness.
        /// </summary>
        public static void WriteFeature(SeaLanePlan plan)
        {
            if (plan == null)
                return;
            var json = new StringBuilder(plan.Routes.Count * 2048 + 256);
            json.Append("{\"minDepthMeters\":");
            AppendFloat(json, MinimumDepthMeters);
            json.Append(",\"nodes\":[");
            for (var i = 0; i < plan.Ports.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                AppendNode(json, plan.Ports[i]);
            }

            json.Append("],\"routes\":[");
            for (var i = 0; i < plan.Routes.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                AppendRoute(json, plan.Routes[i]);
            }

            json.Append("],\"excludedPorts\":[");
            for (var i = 0; i < plan.ExcludedPorts.Count; i++)
            {
                if (i > 0)
                    json.Append(',');
                AppendString(json, plan.ExcludedPorts[i]);
            }

            json.Append("]}");
            WorldFeatureExport.Write("w13_sea_lanes", json.ToString());
        }

        private static void AppendNode(StringBuilder json, SeaLanePort port)
        {
            json.Append("{\"id\":");
            AppendString(json, port.Id.ToString());
            json.Append(",\"kind\":");
            AppendString(json, port.Major ? "HarborJetty" : "FerryLanding");
            json.Append(",\"name\":");
            AppendString(json, port.Name);
            json.Append(",\"major\":").Append(port.Major ? "true" : "false");
            json.Append(",\"center\":");
            AppendPair(json, port.CenterXZ.x, port.CenterXZ.y);
            json.Append(",\"berth\":");
            AppendPair(json, port.BerthXZ.x, port.BerthXZ.y);
            json.Append(",\"anchor\":");
            AppendPair(json, port.AnchorXZ.x, port.AnchorXZ.y);
            json.Append(",\"approach\":");
            if (port.HasApproach)
                AppendQuad(json, port.BerthXZ.x, port.BerthXZ.y, port.AnchorXZ.x, port.AnchorXZ.y);
            else
                json.Append("[]");
            json.Append(",\"anchorOffsetMeters\":");
            AppendFloat(json, port.AnchorOffsetMeters);
            json.Append('}');
        }

        private static void AppendRoute(StringBuilder json, RegionalBoatRoute route)
        {
            json.Append("{\"from\":");
            AppendString(json, route.FromPortId.ToString());
            json.Append(",\"to\":");
            AppendString(json, route.ToPortId.ToString());
            json.Append(",\"fromName\":");
            AppendString(json, route.FromName);
            json.Append(",\"toName\":");
            AppendString(json, route.ToName);
            json.Append(",\"kind\":");
            AppendString(json, route.Kind);
            json.Append(",\"lane\":[");
            for (var i = 0; i < route.WaterPath.Length; i++)
            {
                if (i > 0)
                    json.Append(',');
                AppendFloat(json, route.WaterPath[i].x);
                json.Append(',');
                AppendFloat(json, route.WaterPath[i].y);
            }

            json.Append("],\"lengthMeters\":");
            AppendFloat(json, route.LengthMeters);
            json.Append(",\"durationMinutes\":").Append(route.DurationMinutes);
            json.Append(",\"intervalMinutes\":").Append(route.IntervalMinutes);
            json.Append(",\"firstDepartureMinute\":").Append(route.FirstDepartureMinute);
            json.Append(",\"departureCount\":").Append(route.DepartureCount);
            json.Append(",\"laneSamples\":").Append(route.LaneSamples);
            json.Append(",\"landSamples\":").Append(route.LandSamples);
            json.Append(",\"shallowSamples\":").Append(route.ShallowSamples);
            json.Append('}');
        }

        private static void AppendPair(StringBuilder json, float x, float z)
        {
            json.Append('[');
            AppendFloat(json, x);
            json.Append(',');
            AppendFloat(json, z);
            json.Append(']');
        }

        private static void AppendQuad(StringBuilder json, float ax, float az, float bx, float bz)
        {
            json.Append('[');
            AppendFloat(json, ax);
            json.Append(',');
            AppendFloat(json, az);
            json.Append(',');
            AppendFloat(json, bx);
            json.Append(',');
            AppendFloat(json, bz);
            json.Append(']');
        }

        private static void AppendFloat(StringBuilder json, float value) =>
            json.Append(value.ToString("0.###", CultureInfo.InvariantCulture));

        private static void AppendString(StringBuilder json, string value)
        {
            json.Append('"');
            if (value != null)
                for (var i = 0; i < value.Length; i++)
                {
                    var c = value[i];
                    if (c == '"')
                        json.Append("\\\"");
                    else if (c == '\\')
                        json.Append("\\\\");
                    else if (c == '\n')
                        json.Append("\\n");
                    else if (c == '\r')
                        json.Append("\\r");
                    else if (c == '\t')
                        json.Append("\\t");
                    else if (c < 0x20)
                        json.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        json.Append(c);
                }

            json.Append('"');
        }
    }
}
