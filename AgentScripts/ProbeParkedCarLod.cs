using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

// Reads the REAL LODGroup values off the parked cars the placer put in the scene, rather than the
// values on whichever prefab we guess they came from. The placer renames every instance
// (CityParkedCarPlacer.cs: "ParkedCar_D{areaIndex}_{lotIndex}"), so the name says nothing about the
// source - the LODGroup does.
//
// Run: unity command run_script --file AgentScripts/ProbeParkedCarLod.cs --entry ProbeParkedCarLod.Run
public static class ProbeParkedCarLod
{
    private static readonly float TanHalfFov = Mathf.Tan(60f * 0.5f * Mathf.Deg2Rad);

    public static string Run()
    {
        var groups = UnityEngine.Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None);
        var byShape = new Dictionary<string, int>(32);
        var bySource = new Dictionary<string, int>(32);

        var cars = 0;
        var sample = string.Empty;

        for (var i = 0; i < groups.Length; i++)
        {
            var group = groups[i];
            if (group == null) continue;
            if (!group.gameObject.name.StartsWith("ParkedCar")) continue;

            cars++;

            var lods = group.GetLODs();
            if (lods == null || lods.Length < 1) continue;

            var thr = lods[lods.Length - 1].screenRelativeTransitionHeight;
            var rendererCount = 0;
            for (var l = 0; l < lods.Length; l++) rendererCount += lods[l].renderers?.Length ?? 0;

            var shape = "size=" + group.size.ToString("F3") +
                        " thr=" + thr.ToString("F4") +
                        " levels=" + lods.Length +
                        " renderers=" + rendererCount +
                        " cull=" + Achieved(group.size, thr).ToString("F0") + "m";
            byShape.TryGetValue(shape, out var count);
            byShape[shape] = count + 1;

            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(group.gameObject);
            var source = root != null ? PrefabUtility.GetCorrespondingObjectFromSource(root)?.name : "(not prefab instance)";
            if (string.IsNullOrEmpty(source)) source = "(no source)";
            bySource.TryGetValue(source, out var srcCount);
            bySource[source] = srcCount + 1;

            if (sample.Length == 0) sample = group.gameObject.name;
        }

        var sb = new StringBuilder();
        sb.Append("parked car LODGroups: ").Append(cars)
          .Append("   lodBias=").Append(QualitySettings.lodBias.ToString("F1"))
          .Append("   sample='").Append(sample).Append("'\n");

        sb.Append("\ndistinct LOD shapes:\n");
        foreach (var pair in byShape)
            sb.Append(pair.Value.ToString().PadLeft(7)).Append("  ").Append(pair.Key).Append('\n');

        sb.Append("\nprefab sources:\n");
        foreach (var pair in bySource)
            sb.Append(pair.Value.ToString().PadLeft(7)).Append("  ").Append(pair.Key).Append('\n');

        return sb.ToString();
    }

    private static float Achieved(float size, float threshold) =>
        threshold > 0.000001f && size > 0.000001f
            ? size * QualitySettings.lodBias / (2f * TanHalfFov * threshold)
            : float.PositiveInfinity;
}
