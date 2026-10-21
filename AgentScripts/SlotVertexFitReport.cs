// SlotVertexFitReport.cs
// Are our garment's VERTICES in the place UMA's race bindposes assume?
//
// WHY THIS IS THE LAST WEDGE. Everything structural is already excluded: the item builds, the pipeline
// runs clean, the rig was rebuilt to match UMA's rest matrices to 4e-5, and the bone offset was measured
// at ~7 cm with a residual as large as the delta - so there is no translation to apply. What has NOT been
// checked is the vertices themselves, and the number the pipeline keeps printing is:
//
//     worstBindPoseDelta before = 3.113152   after = 0.000000
//
// UmaAlignBindPosesStage does not FIX that 3.11 - it overwrites the slot's bindposes with the race's and
// never moves a vertex. That is only valid if the vertices already sit where those bindposes expect.
//
// So this measures the vertices against the RACE BODY SURFACE with the same signed closest-point test that
// produced the +19 mm clearance figure in Blender. Two outcomes, needing opposite fixes:
//   * vertices mis-scaled / mis-placed  -> the mesh, fix in the export
//   * vertices correct but still broken -> the binding, stop letting AlignBindPoses replace bindposes
//
// Run:
//   unity command run_script --file AgentScripts/SlotVertexFitReport.cs --entry SlotVertexFitReport.Run --project-path A:\Zombera

using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class SlotVertexFitReport
{
    private const string RaceName = "HumanMale";

    private const string ShellSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_slot.asset";

    /// <summary>The known-working garment, for the same measurement as a reference row.</summary>
    private const string WhiteSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_slot.asset";

    public static string Run()
    {
        var report = new StringBuilder();

        if (!UmaBodyReference.TryLoad(RaceName, out var body, out var reason))
            return "refused: UmaBodyReference.TryLoad(" + RaceName + "): " + reason;

        var query = UmaBodySurfaceQuery.Build(body);
        report.AppendLine("race body=" + RaceName + " verts=" + body.VertexCount +
                          " tris=" + body.TriangleCount);
        report.AppendLine("  body bounds  min=" + body.Bounds.min.ToString("F3") +
                          "  max=" + body.Bounds.max.ToString("F3") +
                          "  size=" + body.Bounds.size.ToString("F3"));

        Measure(report, query, body, "Shirt_Shell", ShellSlot);
        report.AppendLine();
        Measure(report, query, body, "Shirt_White", WhiteSlot);
        return report.ToString();
    }

    private static void Measure(StringBuilder report, UmaBodySurfaceQuery query, UmaBodyReference body,
        string label, string slotPath)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(slotPath);
        if (slot == null)
        {
            report.AppendLine(label + ": MISSING " + slotPath);
            return;
        }

        var data = slot.meshData;
        var vertices = data.vertices;
        if (vertices == null || vertices.Length == 0)
        {
            report.AppendLine(label + ": no vertices in meshData");
            return;
        }

        // Scale/placement, before any fitting maths: bounds alone separate "100x wrong" from "close".
        var bounds = new Bounds(vertices[0], Vector3.zero);
        for (var i = 1; i < vertices.Length; i++)
            bounds.Encapsulate(vertices[i]);

        report.AppendLine("=== " + label + " ===");
        report.AppendLine("  verts=" + vertices.Length +
                          "  bounds min=" + bounds.min.ToString("F3") +
                          "  max=" + bounds.max.ToString("F3") +
                          "  size=" + bounds.size.ToString("F3"));
        report.AppendLine("  size ratio garment/body = (" +
                          (bounds.size.x / body.Bounds.size.x).ToString("F3") + ", " +
                          (bounds.size.y / body.Bounds.size.y).ToString("F3") + ", " +
                          (bounds.size.z / body.Bounds.size.z).ToString("F3") + ")");

        var inside = 0;
        var sampled = 0;
        var sum = 0f;
        var min = float.MaxValue;
        var max = float.MinValue;
        var signedValues = new System.Collections.Generic.List<float>(vertices.Length);
        var misses = 0;

        for (var i = 0; i < vertices.Length; i++)
        {
            if (!query.TryClosest(vertices[i], out var hit))
            {
                misses++;
                continue;
            }

            var signed = hit.SignedDistance;
            signedValues.Add(signed);
            sum += signed;
            sampled++;
            if (signed < 0f)
                inside++;
            if (signed < min)
                min = signed;
            if (signed > max)
                max = signed;
        }

        if (sampled == 0)
        {
            report.AppendLine("  no vertices could be tested against the body");
            return;
        }

        signedValues.Sort();
        var pick = signedValues[signedValues.Count / 2];
        var p05 = signedValues[(int)(signedValues.Count * 0.05f)];
        var p95 = signedValues[(int)(signedValues.Count * 0.95f)];

        report.AppendLine("  signed distance to body surface, metres (negative = inside):");
        report.AppendLine("    min=" + min.ToString("F4") + "  p05=" + p05.ToString("F4") +
                          "  median=" + pick.ToString("F4") + "  p95=" + p95.ToString("F4") +
                          "  max=" + max.ToString("F4") +
                          "  mean=" + (sum / sampled).ToString("F4"));
        report.AppendLine("    inside=" + inside + "/" + sampled +
                          " (" + (100f * inside / sampled).ToString("F1") + "%)  queriesMissed=" + misses);
    }
}
