// Looks inside the Furniture Mega Pack for a mesh that could be a modular LEFT CORNER.
//
// The kit's own corners came from Sofa38/40/42/49, which are NOT in this pack's Sofa folder (it stops at Sofa37),
// so they came from somewhere else. What this pack does carry is SectionalSofaFabric / SectionalSofaLeather —
// a whole sectional in one file — and any mesh split into parts is worth knowing about.
//
// Read-only. Writes artifacts/pack-meshes.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class PackMeshes
{
    private const string Root = "Assets/03_ThirdParty/Furniture Mega Pack/FBX";

    private static readonly string[] OfInterest =
    {
        "Sofa/SectionalSofaFabric.fbx",
        "Sofa/SectionalSofaLeather.fbx",
    };

    public static string Run()
    {
        var report = new StringBuilder(8192);

        Folders(report);
        report.AppendLine();

        for (var i = 0; i < OfInterest.Length; i++)
            Inspect($"{Root}/{OfInterest[i]}", report);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/pack-meshes.txt", report.ToString());
        return "wrote artifacts/pack-meshes.txt";
    }

    private static void Folders(StringBuilder report)
    {
        report.AppendLine("=== FBX FOLDERS (the pack's own catalogue)");

        var dirs = Directory.GetDirectories(Root);
        System.Array.Sort(dirs);

        for (var i = 0; i < dirs.Length; i++)
        {
            var name = Path.GetFileName(dirs[i]);
            var count = Directory.GetFiles(dirs[i], "*.fbx").Length;
            report.AppendLine($"  {name,-32} {count} fbx");
        }
    }

    private static void Inspect(string path, StringBuilder report)
    {
        report.AppendLine($"=== {Path.GetFileName(path)}");

        var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (model == null)
        {
            report.AppendLine("  did not load");
            return;
        }

        report.AppendLine($"  {model.transform.childCount} child(ren): {Names(model.transform)}");

        var filters = model.GetComponentsInChildren<MeshFilter>(true);
        report.AppendLine($"  {filters.Length} mesh filter(s)");

        var total = 0;
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        for (var i = 0; i < filters.Length; i++)
        {
            var mesh = filters[i].sharedMesh;
            if (mesh == null)
                continue;

            total += mesh.vertexCount;

            var m = model.transform.worldToLocalMatrix * filters[i].transform.localToWorldMatrix;
            var vertices = mesh.vertices;
            for (var v = 0; v < vertices.Length; v++)
            {
                var p = m.MultiplyPoint3x4(vertices[v]);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }

            report.AppendLine($"    {mesh.name,-34} {mesh.vertexCount,6} verts  " +
                              $"{mesh.subMeshCount} submesh(es)  tris {mesh.triangles.Length / 3}");
        }

        if (min.x <= max.x)
            report.AppendLine($"  bounds X[{min.x:F3},{max.x:F3}] Y[{min.y:F3},{max.y:F3}] Z[{min.z:F3},{max.z:F3}]");

        report.AppendLine($"  {total} vertices total");
    }

    private static string Names(Transform parent)
    {
        var names = new List<string>(8);
        for (var i = 0; i < parent.childCount; i++)
            names.Add(parent.GetChild(i).name);

        return string.Join(", ", names);
    }
}
