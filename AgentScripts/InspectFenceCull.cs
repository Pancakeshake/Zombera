using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

// Checks whether the PLACED fence pieces actually carry the project's single-level cull LODGroup.
//
// CitySmallPropCullTool documents that chain as worth ~40% of visible renderers (removing it took the
// visible count 1,900 -> 3,173), and CitySmallPropCullTool.cs measures Scene View cost at ~1.9 us per
// visible renderer. So if the placed fences have no LODGroup, every one of them is drawn at every
// distance and that is the Scene View regression.
//
// Run: unity command run_script --file AgentScripts/InspectFenceCull.cs --entry InspectFenceCull.Run
public static class InspectFenceCull
{
    public static string Run()
    {
        var sb = new StringBuilder();

        var areas = GameObject.Find("CityNamedAreas");
        if (areas == null) return "no CityNamedAreas in the loaded scenes\n";

        var pieces = 0;
        var withLod = 0;
        var groups = 0;
        var sources = new Dictionary<string, int>();

        for (var a = 0; a < areas.transform.childCount; a++)
        {
            var area = areas.transform.GetChild(a);
            var fences = area.Find("Fences");
            if (fences == null) continue;

            groups++;

            for (var c = 0; c < fences.childCount; c++)
            {
                var piece = fences.GetChild(c);
                if (piece.name == "FenceProxy") continue;   // our baked proxy, not a piece

                pieces++;
                if (piece.GetComponent<LODGroup>() != null) withLod++;

                var source = PrefabUtility.GetCorrespondingObjectFromSource(piece.gameObject);
                var key = source != null ? source.name : "(not a prefab instance)";
                sources.TryGetValue(key, out var count);
                sources[key] = count + 1;
            }
        }

        sb.Append("containers       : ").Append(groups).Append('\n');
        sb.Append("pieces           : ").Append(pieces).Append('\n');
        sb.Append("with LODGroup    : ").Append(withLod)
          .Append("  (").Append(pieces - withLod).Append(" uncullable)").Append('\n');

        sb.Append("prefab sources:\n");
        foreach (var pair in sources)
            sb.Append("  ").Append(pair.Value.ToString().PadLeft(7)).Append("  ").Append(pair.Key).Append('\n');

        return sb.ToString();
    }
}
