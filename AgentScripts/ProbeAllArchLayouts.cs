using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reports, for every residential prefab on disk, how its multi-tile arch spans are assembled.
/// </summary>
/// <remarks>
///     Written after a whole change went in the wrong direction because a " 1" copy was assumed to be the
///     corrected file. Which file is which kept flipping, so this reads them ALL and prints the raw facts —
///     existence, span width, kit pieces and yaws — and leaves the interpretation to a single reading rather
///     than to a guess made before the data was in hand.
/// </remarks>
public static class ProbeAllArchLayouts
{
    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        var root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";
        var paths = new List<string>();
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { root }))
            paths.Add(AssetDatabase.GUIDToAssetPath(guid));

        paths.Sort();

        foreach (var path in paths)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Sb.AppendLine("=== " + path.Substring(root.Length + 1) + "   loaded=" + (go != null));
            if (go == null)
            {
                Sb.AppendLine();
                continue;
            }

            // Group arch pieces by span identity: name shape Arch_<a>_<b>_<ordinal>_<index>.
            var spans = new Dictionary<string, List<(int index, string kit, Vector3 p, float yaw)>>();

            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                var n = t.name;
                if (!n.StartsWith("Arch", System.StringComparison.Ordinal)) continue;
                if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;

                var parts = n.Split('_');
                if (parts.Length < 5) continue;

                var span = parts[1] + "_" + parts[2] + "_" + parts[3];
                if (!int.TryParse(parts[4], out var index)) continue;

                var source = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                var kit = source != null ? source.name.Replace("Arch_Kit_", "") : "?";

                if (!spans.TryGetValue(span, out var list))
                    spans[span] = list = new List<(int, string, Vector3, float)>();

                list.Add((index, kit, t.localPosition, t.localEulerAngles.y));
            }

            Sb.AppendLine("  spans=" + spans.Count);

            var keys = new List<string>(spans.Keys);
            keys.Sort();

            foreach (var key in keys)
            {
                var list = spans[key];
                list.Sort((a, b) => a.index.CompareTo(b.index));

                var sb = new StringBuilder("    span " + key.PadRight(10) + " tiles=" + list.Count + "  ");
                foreach (var (_, kit, p, yaw) in list)
                    sb.Append('[').Append(kit).Append(" @").Append(p.x.ToString("0.00")).Append(',')
                      .Append(p.z.ToString("0.00")).Append(" yaw").Append(yaw.ToString("0")).Append("] ");

                Sb.AppendLine(sb.ToString());
            }

            Sb.AppendLine();
        }

        File.WriteAllText("artifacts/probe-allarchlayouts.txt", Sb.ToString());
        Debug.Log("ProbeAllArchLayouts wrote artifacts/probe-allarchlayouts.txt");
    }
}
