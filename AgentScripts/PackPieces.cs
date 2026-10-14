// Per-mesh bounds for every piece inside the two SectionalSofa FBX files, so a MIRROR PAIR can be identified by
// measurement rather than by guessing from a name.
//
// The fabric set is the white range and the leather set is the brown one. Three leather meshes are already in use
// (45 end, 47 end, 49 corner) and three are not (46, 48, 50) — if the brown range is missing a left corner, it
// is one of those, and a left corner is recognisable as the same size as the corner with its X mirrored.
//
// Read-only. Writes artifacts/pack-pieces.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class PackPieces
{
    private const string Root = "Assets/03_ThirdParty/Furniture Mega Pack/FBX";

    private static readonly string[] Files =
    {
        "Sofa/SectionalSofaFabric.fbx",
        "Sofa/SectionalSofaLeather.fbx",
    };

    public static string Run()
    {
        var report = new StringBuilder(8192);
        report.AppendLine("PACK PIECES — every mesh inside the two SectionalSofa FBX files, in the file's own frame.");
        report.AppendLine("  a LEFT and a RIGHT of the same piece have the SAME size and MIRRORED X extents.");
        report.AppendLine();

        for (var i = 0; i < Files.Length; i++)
            Inspect($"{Root}/{Files[i]}", report);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/pack-pieces.txt", report.ToString());
        return "wrote artifacts/pack-pieces.txt";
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

        var toRoot = model.transform.worldToLocalMatrix;
        var rows = new List<Row>(16);

        for (var i = 0; i < model.transform.childCount; i++)
        {
            var child = model.transform.GetChild(i);
            var filter = child.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                continue;

            var matrix = toRoot * filter.transform.localToWorldMatrix;
            var vertices = filter.sharedMesh.vertices;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (var v = 0; v < vertices.Length; v++)
            {
                var p = matrix.MultiplyPoint3x4(vertices[v]);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }

            rows.Add(new Row(child.name, min, max, filter.sharedMesh.vertexCount));
        }

        rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            report.AppendLine($"  {r.Name,-8} X[{r.Min.x,7:F3},{r.Max.x,7:F3}]  " +
                              $"Z[{r.Min.z,7:F3},{r.Max.z,7:F3}]  " +
                              $"size {r.Max.x - r.Min.x:F3} x {r.Max.z - r.Min.z:F3}  " +
                              $"h {r.Max.y:F3}  {r.Verts} verts");
        }

        Mirrors(rows, report);
        report.AppendLine();
    }

    /// <summary>Pairs whose Z extents match and whose X extents are each other's negative — a true mirror.</summary>
    private static void Mirrors(List<Row> rows, StringBuilder report)
    {
        for (var i = 0; i < rows.Count; i++)
        for (var j = i + 1; j < rows.Count; j++)
        {
            var a = rows[i];
            var b = rows[j];

            if (Mathf.Abs(a.Min.z - b.Min.z) > 0.02f || Mathf.Abs(a.Max.z - b.Max.z) > 0.02f)
                continue;

            var mirrored = Mathf.Abs(a.Min.x + b.Max.x) < 0.02f && Mathf.Abs(a.Max.x + b.Min.x) < 0.02f;
            if (!mirrored)
                continue;

            report.AppendLine($"      MIRROR PAIR: {a.Name} <-> {b.Name}  " +
                              $"(width {a.Max.x - a.Min.x:F3}, {a.Verts}/{b.Verts} verts)");
        }
    }

    private readonly struct Row
    {
        public readonly string Name;
        public readonly Vector3 Min;
        public readonly Vector3 Max;
        public readonly int Verts;

        public Row(string name, Vector3 min, Vector3 max, int verts)
        {
            Name = name;
            Min = min;
            Max = max;
            Verts = verts;
        }
    }
}
