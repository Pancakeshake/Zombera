// ProbePassShape.cs
// Whether each fit pass REPAIRS or just SHRINKS the garment: total surface area, bounds and mean edge length per pass.
//
// WHY. The target is that the shell placement does essentially all of the work. Today the passes after it still move the
// mesh - relax 18 mm mean, arm 7 mm - and a "relax" that moves every vertex by 18 mm is not repairing folds, it is
// Laplacian smoothing, which shrinks a surface. Area is the number that tells those two apart.
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ProbePassShape
{
    private const string Source =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_TShirt_HiRes/Model/Meshy_AI_White_T_Shirt_1018070503_texture.fbx";

    public static string Run()
    {
        var mesh = LoadMesh(Source);
        if (mesh == null) return "no mesh";

        if (!UmaBodyReference.TryLoad("HumanMale", out var body, out var bodyReason)) return "no body: " + bodyReason;
        if (!UmaRaceBonePose.TryLoad("HumanMale", out var pose, out var poseReason)) return "no skeleton: " + poseReason;
        if (!UmaFitRegionCatalog.TryResolve("Chest", pose, body, out var region, out var regionReason))
            return "no region: " + regionReason;

        var clearance = float.IsNaN(UmaFitToBodyStage.ClearanceOverrideMetres)
            ? UmaFitToBodyStage.DefaultClearance("Chest")
            : UmaFitToBodyStage.ClearanceOverrideMetres;

        UmaGarmentFit.CapturePasses = true;
        List<UmaGarmentFit.PassSnapshot> passes;

        try
        {
            if (!UmaGarmentFit.TryFit(mesh.vertices, mesh.triangles, body, UmaBodySurfaceQuery.Build(body), clearance,
                    region, pose, false, out var fit, out var reason))
                return "fit failed: " + reason;

            passes = new List<UmaGarmentFit.PassSnapshot>(UmaGarmentFit.Snapshots);
        }
        finally
        {
            UmaGarmentFit.CapturePasses = false;
        }

        var text = new StringBuilder();
        text.AppendLine("pass                          area cm2    d%    width mm   height mm   meanEdge mm");

        string previousLabel = null;
        float previousArea = 0f;

        for (var i = 0; i < passes.Count; i++)
        {
            var pass = passes[i];
            var triangles = pass.Triangles ?? mesh.triangles;
            if (pass.Vertices == null || pass.Vertices.Length == 0) continue;

            var area = SurfaceArea(pass.Vertices, triangles);
            var bounds = Bounds(pass.Vertices);
            var meanEdge = MeanEdge(pass.Vertices, triangles);

            var delta = previousArea > 0f ? (area - previousArea) / previousArea * 100f : 0f;

            text.AppendLine(pass.Label.PadRight(26) + (area * 10000f).ToString("F1").PadLeft(9) +
                            (previousArea > 0f ? delta.ToString("F1").PadLeft(7) : "      -") +
                            (bounds.size.x * 1000f).ToString("F0").PadLeft(10) +
                            (bounds.size.z * 1000f).ToString("F0").PadLeft(11) +
                            (meanEdge * 1000f).ToString("F1").PadLeft(13));

            previousLabel = pass.Label;
            previousArea = area;
        }

        _ = previousLabel;
        return text.ToString();
    }

    private static float SurfaceArea(Vector3[] vertices, int[] triangles)
    {
        var total = 0f;
        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            var a = vertices[triangles[t]];
            var b = vertices[triangles[t + 1]];
            var c = vertices[triangles[t + 2]];
            total += Vector3.Cross(b - a, c - a).magnitude * 0.5f;
        }

        return total;
    }

    private static float MeanEdge(Vector3[] vertices, int[] triangles)
    {
        var total = 0f;
        var count = 0;

        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            var a = vertices[triangles[t]];
            var b = vertices[triangles[t + 1]];
            var c = vertices[triangles[t + 2]];
            total += Vector3.Distance(a, b) + Vector3.Distance(b, c) + Vector3.Distance(c, a);
            count += 3;
        }

        return count > 0 ? total / count : 0f;
    }

    private static Bounds Bounds(Vector3[] vertices)
    {
        var bounds = new Bounds(vertices[0], Vector3.zero);
        for (var i = 1; i < vertices.Length; i++) bounds.Encapsulate(vertices[i]);
        return bounds;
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
}
