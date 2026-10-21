// ProbeWinding.cs
// Measures how many triangles of a mesh face INWARD, on the source garment and on the fitted result.
//
// WHY. A single-sided material makes a flipped triangle invisible, so an inconsistent winding and a hole look identical in
// a render - and the timeline's "base (unplaced)" panel shows ragged see-through patches along the shoulders while the
// later panels are solid. The fit runs UmaGarmentWinding, which would explain that difference, but only if the authored
// mesh really is inconsistent. This counts it instead of assuming.
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeWinding
{
    private const string Source =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_TShirt_HiRes/Model/Meshy_AI_White_T_Shirt_1018070503_texture.fbx";

    private const string Fitted =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_TShirt_HiRes/Model/Meshy_TShirt_HiRes_FittedAligned.asset";

    public static string Run()
    {
        var text = new StringBuilder();
        Report(text, "SOURCE", LoadMesh(Source));
        Report(text, "FITTED", AssetDatabase.LoadAssetAtPath<Mesh>(Fitted));
        return text.ToString();
    }

    private static Mesh LoadMesh(string path)
    {
        var direct = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (direct != null) return direct;

        var assets = AssetDatabase.LoadAllAssetsAtPath(path);
        for (var i = 0; i < assets.Length; i++)
            if (assets[i] is Mesh mesh)
                return mesh;

        return null;
    }

    /// <summary>
    ///     Counts triangles whose geometric normal points away from the mesh's own centroid. For a garment wrapped round a
    ///     torso that is a fair outward reference: a shirt's faces all point away from the body inside it.
    /// </summary>
    private static void Report(StringBuilder text, string label, Mesh mesh)
    {
        if (mesh == null)
        {
            text.AppendLine(label + ": (mesh not found)");
            return;
        }

        var vertices = mesh.vertices;
        var triangles = mesh.triangles;
        var centre = mesh.bounds.center;

        var inward = 0;
        var degenerate = 0;
        var total = triangles.Length / 3;

        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            var a = vertices[triangles[t]];
            var b = vertices[triangles[t + 1]];
            var c = vertices[triangles[t + 2]];

            var normal = Vector3.Cross(b - a, c - a);
            if (normal.sqrMagnitude < 1e-14f)
            {
                degenerate++;
                continue;
            }

            var centroid = (a + b + c) / 3f;
            if (Vector3.Dot(normal.normalized, (centroid - centre).normalized) < 0f) inward++;
        }

        text.AppendLine(label + ": tris=" + total + ", inward-facing=" + inward + " (" +
                        (100f * inward / Mathf.Max(1, total)).ToString("F1") + "%), degenerate=" + degenerate);
    }
}
