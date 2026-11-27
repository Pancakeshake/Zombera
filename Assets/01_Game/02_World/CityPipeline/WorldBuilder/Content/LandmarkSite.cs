using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Landmark classes planned for the regional map and the runtime site registry.</summary>
    public enum LandmarkKind
    {
        Lighthouse = 0,
        RadioMast = 1,
        WaterTower = 2,
        Dam = 3,
        Quarry = 4,
        WindFarm = 5
    }

    /// <summary>One port city: its settlement and the shore point a lighthouse serves.</summary>
    public sealed class LandmarkPort
    {
        public string Name;
        public string SiteType;
        public Vector2 CenterXZ;
        public Vector2 Point;
    }

    /// <summary>One planned landmark with its access spur when the site is off-road.</summary>
    public sealed class LandmarkSite
    {
        public string Id;
        public LandmarkKind Kind;
        public Vector2 CenterXZ;
        public float HeightWorldY;
        public string PortName;
        public Vector2 PortPoint;
        public float PortDistanceMeters;
        public ulong LakeStableId;
        public float RoadDistanceMeters;
        public bool OnRoad;
        public bool OffRoad;
        public Vector2[] SpurPoints;
        public float SpurLengthMeters;
        public float RidgeRelief;
    }

    /// <summary>The complete landmark plan for one world build.</summary>
    public sealed class WorldLandmarkPlan
    {
        public int Seed;
        public IReadOnlyList<LandmarkPort> Ports = Array.Empty<LandmarkPort>();
        public IReadOnlyList<LandmarkSite> Landmarks = Array.Empty<LandmarkSite>();

        public string ToJson() => LandmarkPlanJson.Write(this);
    }

    /// <summary>
    ///     Manual JSON writer: the feature export is one flat document and the offline map reader only needs
    ///     these fields. Kept dependency-free so Unity and the offline harness emit byte-identical text.
    /// </summary>
    public static class LandmarkPlanJson
    {
        public static string Write(WorldLandmarkPlan plan)
        {
            var json = new StringBuilder(4096);
            json.Append("{\"seed\":").Append(plan.Seed);
            json.Append(",\"ports\":[");
            for (var i = 0; i < plan.Ports.Count; i++)
            {
                if (i > 0) json.Append(',');
                var port = plan.Ports[i];
                json.Append("{\"name\":");
                AppendString(json, port.Name);
                json.Append(",\"type\":");
                AppendString(json, port.SiteType);
                json.Append(",\"center\":");
                AppendVector(json, port.CenterXZ);
                json.Append(",\"point\":");
                AppendVector(json, port.Point);
                json.Append('}');
            }

            json.Append("],\"landmarks\":[");
            for (var i = 0; i < plan.Landmarks.Count; i++)
            {
                if (i > 0) json.Append(',');
                AppendLandmark(json, plan.Landmarks[i]);
            }

            json.Append("]}");
            return json.ToString();
        }

        private static void AppendLandmark(StringBuilder json, LandmarkSite site)
        {
            json.Append("{\"id\":");
            AppendString(json, site.Id);
            json.Append(",\"kind\":");
            AppendString(json, site.Kind.ToString());
            json.Append(",\"center\":");
            AppendVector(json, site.CenterXZ);
            json.Append(",\"heightWorldY\":");
            AppendFloat(json, site.HeightWorldY);
            json.Append(",\"port\":");
            if (string.IsNullOrEmpty(site.PortName)) json.Append("null");
            else AppendString(json, site.PortName);
            json.Append(",\"portPoint\":");
            AppendVector(json, site.PortPoint);
            json.Append(",\"portDistanceMeters\":");
            AppendFloat(json, site.PortDistanceMeters);
            json.Append(",\"lakeStableId\":").Append(site.LakeStableId);
            json.Append(",\"roadDistanceMeters\":");
            AppendFloat(json, site.RoadDistanceMeters);
            json.Append(",\"onRoad\":").Append(site.OnRoad ? "true" : "false");
            json.Append(",\"offRoad\":").Append(site.OffRoad ? "true" : "false");
            json.Append(",\"ridgeRelief\":");
            AppendFloat(json, site.RidgeRelief);
            json.Append(",\"spur\":");
            if (site.SpurPoints == null || site.SpurPoints.Length < 2)
            {
                json.Append("null");
            }
            else
            {
                json.Append("{\"points\":[");
                for (var i = 0; i < site.SpurPoints.Length; i++)
                {
                    if (i > 0) json.Append(',');
                    AppendVector(json, site.SpurPoints[i]);
                }

                json.Append("],\"lengthMeters\":");
                AppendFloat(json, site.SpurLengthMeters);
                json.Append('}');
            }

            json.Append('}');
        }

        private static void AppendVector(StringBuilder json, Vector2 value)
        {
            json.Append('[');
            AppendFloat(json, value.x);
            json.Append(',');
            AppendFloat(json, value.y);
            json.Append(']');
        }

        private static void AppendFloat(StringBuilder json, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) value = 0f;
            json.Append(value.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void AppendString(StringBuilder json, string value)
        {
            json.Append('"');
            if (value != null)
            {
                for (var i = 0; i < value.Length; i++)
                {
                    var c = value[i];
                    if (c == '"' || c == '\\') json.Append('\\').Append(c);
                    else if (c < ' ') json.Append(' ');
                    else json.Append(c);
                }
            }

            json.Append('"');
        }
    }
}
