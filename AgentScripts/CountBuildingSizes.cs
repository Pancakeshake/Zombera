using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>Tallies placed buildings by the size encoded in their prefab name (e.g. Residential_1_Bedroom_5x4_2).</summary>
public static class CountBuildingSizes
{
    private static readonly Regex SizeToken = new Regex(@"(\d+x\d+)", RegexOptions.Compiled);

    public static string Run()
    {
        var all = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        var tally = new Dictionary<string, int>();
        var families = new Dictionary<string, int>();
        var containers = new Dictionary<string, int>();
        var namesWithBuilding = new Dictionary<string, int>();
        int total = 0, unnamed = 0;

        foreach (var t in all)
        {
            if (t.name.IndexOf("PlacedBuilding", System.StringComparison.OrdinalIgnoreCase) >= 0)
                containers[t.name] = containers.TryGetValue(t.name, out var c) ? c + 1 : 1;

            if (t.name.IndexOf("Building", System.StringComparison.OrdinalIgnoreCase) >= 0 &&
                t.childCount > 0 && namesWithBuilding.Count < 12)
            {
                var key = t.name + " (" + t.childCount + " children)";
                namesWithBuilding[key] = 1;
            }

            if (t.name != "PlacedBuildings") { continue; }
            for (var i = 0; i < t.childCount; i++)
            {
                var child = t.GetChild(i);
                total++;

                var match = SizeToken.Match(child.name);
                if (!match.Success) { unnamed++; continue; }

                var size = match.Groups[1].Value;
                tally[size] = tally.TryGetValue(size, out var n) ? n + 1 : 1;
                var family = child.name.Split('_')[0];
                families[family] = families.TryGetValue(family, out var f) ? f + 1 : 1;
            }
        }

        var sb = new StringBuilder();
        sb.Append("transformsScanned=").Append(all.Length).Append('\n');
        sb.Append("containersMatchingPlacedBuilding: ");
        foreach (var kv in containers) { sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' '); }
        sb.Append('\n');
        sb.Append("sample Building-ish parents: ");
        foreach (var kv in namesWithBuilding) { sb.Append(kv.Key).Append(" | "); }
        sb.Append('\n');
        sb.Append("placedBuildings=").Append(total).Append(" withoutSizeToken=").Append(unnamed);
        sb.Append(" distinctSizes=").Append(tally.Count).Append('\n');

        sb.Append("families: ");
        foreach (var kv in families) { sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' '); }
        sb.Append('\n');

        var sizes = new List<string>(tally.Keys);
        sizes.Sort((a, b) => tally[b].CompareTo(tally[a]));
        sb.Append("by size (desc): ");
        foreach (var s in sizes) { sb.Append(s).Append('=').Append(tally[s]).Append(' '); }
        return sb.ToString();
    }
}
