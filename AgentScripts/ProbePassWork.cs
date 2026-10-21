// ProbePassWork.cs
// How much each fit pass MOVES the mesh, so "if clearance were better the rest would be unnecessary" can be checked
// against numbers instead of argued.
//
// For each consecutive pair of captured passes it reports how many vertices moved more than 1 mm, the mean displacement
// and the maximum. A pass that moves almost nothing is a pass that placement already satisfied - and the total movement
// after the clearance step is the budget a better clearance would have to remove.
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ProbePassWork
{
    private const string Source =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_TShirt_HiRes/Model/Meshy_AI_White_T_Shirt_1018070503_texture.fbx";

    public static string Run()
    {
        var mesh = LoadMesh(Source);
        if (mesh == null) return "no mesh at " + Source;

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
                    region, pose, false, out _, out var reason))
                return "fit failed: " + reason;

            passes = new List<UmaGarmentFit.PassSnapshot>(UmaGarmentFit.Snapshots);
        }
        finally
        {
            UmaGarmentFit.CapturePasses = false;
        }

        var text = new StringBuilder();
        text.AppendLine("clearance " + (clearance * 1000f).ToString("F1") + " mm, " + passes.Count + " pass(es)");
        text.AppendLine("pass                                   moved>1mm   mean mm   max mm");

        for (var i = 1; i < passes.Count; i++)
            Describe(text, passes[i - 1], passes[i]);

        // The point of the exercise: everything AFTER the clearance step, as one number.
        var firstClearance = passes.FindIndex(p => p.Label.StartsWith("clearance", System.StringComparison.Ordinal));
        if (firstClearance >= 0)
        {
            var last = passes[passes.Count - 1];
            Describe(text, passes[firstClearance], last);
            text.AppendLine("  ^ total movement AFTER the first clearance pass");
        }

        return text.ToString();
    }

    private static void Describe(StringBuilder text, UmaGarmentFit.PassSnapshot from, UmaGarmentFit.PassSnapshot to)
    {
        if (from.Vertices.Length != to.Vertices.Length) return;

        var moved = 0;
        var total = 0f;
        var max = 0f;

        for (var i = 0; i < from.Vertices.Length; i++)
        {
            var distance = Vector3.Distance(from.Vertices[i], to.Vertices[i]);
            total += distance;
            if (distance > max) max = distance;
            if (distance > 0.001f) moved++;
        }

        text.AppendLine((to.Label + "  (from " + from.Label + ")").PadRight(38) +
                        moved.ToString().PadLeft(8) + "   " +
                        (total / Mathf.Max(1, from.Vertices.Length) * 1000f).ToString("F1").PadLeft(7) + "   " +
                        (max * 1000f).ToString("F1").PadLeft(7));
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
