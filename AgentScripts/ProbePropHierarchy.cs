using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Prints the bone structure of a placed prop prefab: which objects carry meshes and which are only
///     groups, so "is the basin a child of the vanity?" is answered from the asset rather than inferred from
///     how the harness happened to walk it.
/// </summary>
/// <remarks>
///     THIS DECIDES WHETHER A BASIN SEAM IS A PLACEMENT OR A BUILD. If the basin is a child of the vanity
///     prefab, the 5 mm of overlap between them is authored and no placer rule can change it. If they are two
///     sibling objects, then the placer instantiates them from two catalog entries and the 5 mm is a
///     deliberate seat that the placer also has to get right.
/// </remarks>
public static class ProbePropHierarchy
{
    private static readonly string[] Targets =
    {
        "Assets/02_Shared/Prefabs/Props/Bathroom",
    };

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("PROP PREFAB HIERARCHY - 'M' = this object has a MeshRenderer, '.' = group node only.");

        var guids = AssetDatabase.FindAssets("t:Prefab", Targets);
        var paths = new System.Collections.Generic.List<string>(guids.Length);

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!string.IsNullOrEmpty(path) &&
                path.EndsWith(".prefab", System.StringComparison.Ordinal) &&
                (path.IndexOf("Vanity", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                 path.IndexOf("Basin", System.StringComparison.OrdinalIgnoreCase) >= 0))
            {
                paths.Add(path);
            }
        }

        paths.Sort(System.StringComparer.Ordinal);

        if (paths.Count == 0)
            return "no vanity or basin prefab found under " + Targets[0];

        foreach (var path in paths)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            sb.AppendLine();
            sb.AppendLine(System.IO.Path.GetFileNameWithoutExtension(path));
            Walk(sb, prefab.transform, 1);
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static void Walk(StringBuilder sb, Transform t, int depth)
    {
        var mesh = t.GetComponent<MeshRenderer>() != null ? "M" : ".";
        var local = t.localPosition;

        sb.AppendLine($"  {new string(' ', depth * 2)}{mesh} {t.name,-28} " +
                      $"local=({local.x,6:F3},{local.y,6:F3},{local.z,6:F3})  " +
                      $"yaw={t.localEulerAngles.y,5:F0}");

        foreach (Transform child in t)
            Walk(sb, child, depth + 1);
    }
}
