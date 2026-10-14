// Maps the LivingRoom kit back to the library sofas it was built from, and measures each library piece's bounds.
//
// WHY. Making a missing left corner means either mirroring an existing one or finding that the opposite hand is
// already sitting unused in the library — and those are very different amounts of work. The library holds four
// corner SourceNames (Sofa38/40/42/49) and the folder ended up with four corners, so which is which, and whether any
// pair of them is a mirror, decides it.
//
// Read-only. Writes artifacts/corner-SourceNames.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class CornerSources
{
    private const string Library = "Assets/02_Shared/Prefabs/Props Library/Sofas";
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

    /// <summary>The library pieces the rename map says became corners, plus the one the user named.</summary>
    private static readonly string[] SourceNames = { "Sofa38", "Sofa40", "Sofa42", "Sofa45", "Sofa49" };

    public static string Run()
    {
        var report = new StringBuilder(8192);
        report.AppendLine("CORNER SourceNames — the library sofas behind the kit's corners, and the kit's own bounds.");
        report.AppendLine();

        ReportSources(report);
        report.AppendLine();
        Kit(report);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/corner-SourceNames.txt", report.ToString());
        return "wrote artifacts/corner-SourceNames.txt";
    }

    private static void ReportSources(StringBuilder report)
    {
        report.AppendLine("=== LIBRARY");

        for (var i = 0; i < SourceNames.Length; i++)
        {
            var path = $"{Library}/{SourceNames[i]}.prefab";
            if (!File.Exists(path))
            {
                report.AppendLine($"  {SourceNames[i],-10} MISSING at {path}");
                continue;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            report.AppendLine($"  {SourceNames[i],-10} {Bounds(prefab),-34} {Children(prefab)}");
        }
    }

    private static void Kit(StringBuilder report)
    {
        report.AppendLine("=== KIT — every LivingRoom prefab named for a corner or an end");

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            if (!name.Contains("Corner") && !name.Contains("End"))
                continue;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var source = PrefabUtility.GetCorrespondingObjectFromSource(prefab);
            var sourcePath = source == null ? "—" : AssetDatabase.GetAssetPath(source);

            report.AppendLine($"  {name,-42} {Bounds(prefab),-34} from {Path.GetFileNameWithoutExtension(sourcePath)}");
            report.AppendLine($"      sockets: {Sockets(prefab)}");
        }
    }

    private static string Bounds(GameObject prefab)
    {
        if (prefab == null)
            return "—";

        var renderers = prefab.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return "no renderers";

        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        var toRoot = prefab.transform.worldToLocalMatrix;

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            var matrix = toRoot * filter.transform.localToWorldMatrix;
            var vertices = mesh.vertices;

            for (var v = 0; v < vertices.Length; v++)
            {
                var p = matrix.MultiplyPoint3x4(vertices[v]);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }

        if (min.x > max.x)
            return "no vertices";

        return $"X[{min.x:F3},{max.x:F3}] Y[{min.y:F3},{max.y:F3}] Z[{min.z:F3},{max.z:F3}]";
    }

    private static string Children(GameObject prefab)
    {
        if (prefab == null)
            return string.Empty;

        var names = new List<string>(4);
        for (var i = 0; i < prefab.transform.childCount; i++)
            names.Add(prefab.transform.GetChild(i).name);

        return $"{prefab.transform.childCount} child(ren): {string.Join(", ", names)}";
    }

    private static string Sockets(GameObject prefab)
    {
        if (prefab == null)
            return "—";

        var names = new List<string>(6);
        for (var i = 0; i < prefab.transform.childCount; i++)
        {
            var child = prefab.transform.GetChild(i);
            if (child.name.StartsWith("SnapSocket_", System.StringComparison.Ordinal))
                names.Add(child.name.Replace("SnapSocket_", string.Empty) +
                          $"({child.localPosition.x:F2},{child.localPosition.z:F2})");
        }

        return names.Count == 0 ? "none" : string.Join(" ", names);
    }
}
