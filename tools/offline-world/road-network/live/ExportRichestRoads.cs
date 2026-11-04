// Read-only export: the road polylines serialized on the city builder that holds the most, for the road-split
// session's connectivity measure. Writes one new file under artifacts/grandplan-live; never overwrites and writes
// nothing if no builder holds roads.
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public static class ExportRichestRoads
{
    private const string OutputPath = @"A:\Zombera\artifacts\grandplan-live\city-polylines-2026-11.json";

    public static string Run()
    {
        var builders = Object.FindObjectsByType<Zombera.World.Roads.CityPrefabRoadNetworkBuilder>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        Zombera.World.Roads.CityPrefabRoadNetworkBuilder best = null;
        var bestCount = 0;
        var counts = new StringBuilder();
        for (var i = 0; i < builders.Length; i++)
        {
            var count = builders[i].CachedPolylines != null ? builders[i].CachedPolylines.Count : 0;
            counts.Append(builders[i].name).Append('=').Append(count).Append(' ');
            if (count <= bestCount)
                continue;
            best = builders[i];
            bestCount = count;
        }

        if (best == null)
            return "no polylines; builders: " + builders.Length + " " + counts;

        if (File.Exists(OutputPath))
            return "not written, already exists: " + OutputPath;

        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
        File.WriteAllText(OutputPath, Serialize(best));
        return "wrote " + bestCount + " polylines to " + OutputPath + "; builders: " + counts;
    }

    private static string Serialize(Zombera.World.Roads.CityPrefabRoadNetworkBuilder builder)
    {
        var inv = CultureInfo.InvariantCulture;
        var roads = builder.CachedPolylines;
        var sb = new StringBuilder();
        sb.Append("{\"polylines\":[");
        for (var i = 0; i < roads.Count; i++)
        {
            var road = roads[i];
            if (i > 0) sb.Append(',');
            sb.Append("{\"id\":").Append(road.id).Append(",\"roadClass\":\"").Append(road.roadClass)
              .Append("\",\"widthMeters\":").Append(road.widthMeters.ToString(inv)).Append(",\"pointsXZ\":[");
            for (var p = 0; p < road.pointsXZ.Count; p++)
            {
                if (p > 0) sb.Append(',');
                sb.Append('[').Append(road.pointsXZ[p].x.ToString("F3", inv)).Append(',')
                  .Append(road.pointsXZ[p].y.ToString("F3", inv)).Append(']');
            }

            sb.Append("]}");
        }

        sb.Append("]}");
        return sb.ToString();
    }
}
