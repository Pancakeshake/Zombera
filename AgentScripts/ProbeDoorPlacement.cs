using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Dumps every descendant piece of a prefab with its local position, so the front door and the
/// bathroom can be located geometrically. Read-only; writes a report under artifacts/.
/// </summary>
public static class ProbeDoorPlacement
{
    public static void Run()
    {
        var listPath = "artifacts/_last-prefab.txt";
        if (!File.Exists(listPath))
        {
            Debug.LogError("[ProbeDoorPlacement] missing " + listPath);
            return;
        }

        var prefabPath = File.ReadAllText(listPath).Trim().Replace('\\', '/');
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (root == null)
        {
            Debug.LogError("[ProbeDoorPlacement] cannot load " + prefabPath);
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("prefab=" + prefabPath);
        sb.AppendLine();

        var all = new List<Transform>();
        Collect(root.transform, all);

        sb.AppendLine("--- pieces whose name mentions a door / opening ---");
        foreach (var t in all)
        {
            var n = t.name;
            if (n.IndexOf("door", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                n.IndexOf("arch", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                n.IndexOf("open", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            sb.AppendLine(Describe(t));
        }

        sb.AppendLine();
        sb.AppendLine("--- every leaf piece under Walls / Internal ---");
        foreach (var t in all)
        {
            if (t.childCount != 0) continue;
            var chain = Chain(t);
            if (chain.IndexOf("/Walls/") < 0 && chain.IndexOf("/Internal/") < 0 &&
                !chain.StartsWith("Walls/") && !chain.StartsWith("Internal/"))
                continue;
            sb.AppendLine(Describe(t));
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/dooredump.txt", sb.ToString());
        Debug.Log("[ProbeDoorPlacement] wrote artifacts/dooredump.txt, pieces=" + all.Count);
    }

    private static void Collect(Transform t, List<Transform> into)
    {
        into.Add(t);
        for (var i = 0; i < t.childCount; i++) Collect(t.GetChild(i), into);
    }

    private static string Chain(Transform t)
    {
        var s = t.name;
        var p = t.parent;
        while (p != null)
        {
            s = p.name + "/" + s;
            p = p.parent;
        }

        return s;
    }

    private static string Describe(Transform t)
    {
        var p = t.position;
        var c = CultureInfo.InvariantCulture;
        return string.Format(c, "{0,-40} world=({1:0.###},{2:0.###},{3:0.###}) scale=({4:0.###},{5:0.###},{6:0.###})",
            Chain(t), p.x, p.y, p.z, t.lossyScale.x, t.lossyScale.y, t.lossyScale.z);
    }
}
