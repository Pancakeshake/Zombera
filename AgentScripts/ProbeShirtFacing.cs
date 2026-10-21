// ProbeShirtFacing.cs
// Is the shirt on BACKWARDS? A 180 degree yaw about the vertical axis is nearly invisible in silhouette, but a T-shirt
// is not front/back symmetric: the front neckline sits lower than the back, and the hem often dips at the back. This
// measures which side of the body faces forward, then compares the garment's collar height on each side.
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;

public static class ProbeShirtFacing
{
    private const string JobName = "probe-shirt-facing";
    private const string ReportRelative = "artifacts/uma-fit/shirt-facing.txt";
    private const string Race = "HumanMale";

    private const string FittedPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/" +
        "Meshy_Test_TShirt_FittedAligned.asset";

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error)) return "refused: " + error;
        return "queued: " + JobName;
    }

    private static EditorJobResult Run()
    {
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(FittedPath);
        if (mesh == null) return EditorJobResult.Failure("no fitted mesh at " + FittedPath);

        if (!UmaBodyReference.TryLoad(Race, out var body, out var bodyReason))
            return EditorJobResult.Failure("body: " + bodyReason);

        var sb = new StringBuilder();
        var garment = mesh.vertices;

        // WHICH WAY DOES THE BODY FACE? Toes project further forward than heels, so the foot vertices' y-extremes are
        // asymmetric, and the greater extent is the front.
        var footMinY = float.MaxValue;
        var footMaxY = float.MinValue;
        var feet = 0;

        for (var i = 0; i < body.Vertices.Length; i++)
        {
            var v = body.Vertices[i];
            if (v.z > 0.12f) continue;
            footMinY = Mathf.Min(footMinY, v.y);
            footMaxY = Mathf.Max(footMaxY, v.y);
            feet++;
        }

        if (feet < 20) return EditorJobResult.Failure("too few foot vertices to orient the body.");

        // frontSign = +1 when the body faces +y, -1 when it faces -y.
        var frontSign = Mathf.Abs(footMaxY) >= Mathf.Abs(footMinY) ? 1f : -1f;

        sb.AppendLine("feet verts=" + feet + " y range [" + footMinY.ToString("F3") + ", " +
                      footMaxY.ToString("F3") + "]");
        sb.AppendLine("body faces " + (frontSign > 0 ? "+y" : "-y"));
        sb.AppendLine();

        // COLLAR: the top of the garment, near the midline. Lowest z on each side is where the neckline dips.
        var frontCollar = float.MaxValue;
        var backCollar = float.MaxValue;
        var collarSamples = 0;

        for (var i = 0; i < garment.Length; i++)
        {
            var v = garment[i];
            if (Mathf.Abs(v.x) > 0.10f) continue;

            // Only the upper garment: anything below 1.40 m is body of the shirt, not collar.
            if (v.z < 1.40f) continue;

            collarSamples++;
            if (v.y * frontSign > 0f) frontCollar = Mathf.Min(frontCollar, v.z);
            else backCollar = Mathf.Min(backCollar, v.z);
        }

        sb.AppendLine("collar samples near the midline = " + collarSamples);
        sb.AppendLine("  front side lowest point z = " + frontCollar.ToString("F3") + " m");
        sb.AppendLine("  back  side lowest point z = " + backCollar.ToString("F3") + " m");

        if (collarSamples > 20 && frontCollar < float.MaxValue && backCollar < float.MaxValue)
        {
            var dip = backCollar - frontCollar;
            sb.AppendLine("  back minus front = " + dip.ToString("F3") + " m  (a T-shirt's FRONT neckline " +
                          "should be the lower one)");
            sb.AppendLine();

            if (dip > 0.01f)
                sb.AppendLine("  VERDICT: the neckline is LOWER at the back than the front - the shirt IS rotated " +
                              "180 degrees and needs flipping about the vertical axis.");
            else if (dip < -0.01f)
                sb.AppendLine("  VERDICT: the front neckline is lower, which is correct for a T-shirt - the shirt is " +
                              "not backwards.");
            else
                sb.AppendLine("  VERDICT: the neckline is symmetric within 1 cm, so this test cannot tell. The mesh " +
                              "has no usable front/back neckline asymmetry.");
        }
        else
        {
            sb.AppendLine();
            sb.AppendLine("  VERDICT: not enough collar vertices to judge.");
        }

        var path = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
        return EditorJobResult.Success(sb.ToString());
    }
}
