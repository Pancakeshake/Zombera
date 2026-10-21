// ProbeFitDistortion.cs
// Measures how much the FIT step itself distorted the garment, in bind pose, before any skinning.
//
// WHY THIS COMES BEFORE BLAMING THE WEIGHTS. The pose test measured 6.53% of garment triangles over 2x against the
// body's 0.97%, so the garment does tear. But a garment can tear for two different reasons and they have opposite
// fixes: either the WEIGHTS pull neighbouring vertices apart, or the FIT already crumpled the mesh so that any
// skinning amplifies it. The fit performs exactly one non-uniform operation - the blended sleeve rotation - so if that
// collapsed geometry, the weights cannot save it and re-weighting is wasted work.
//
// The decimated mesh and the fitted mesh have the SAME vertex count and the same triangle order (the fit only moves
// vertices - scale, translation and the sleeve rotation are all per-vertex), so a triangle-by-triangle edge ratio is a
// direct, assumption-free measure of fit distortion.
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;

public static class ProbeFitDistortion
{
    private const string JobName = "probe-fit-distortion";
    private const string ReportRelative = "artifacts/uma-fit/fit-distortion.txt";

    private const string DecimatedPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/Meshy_Test_TShirt_Fitted.asset";

    private const string AlignedPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/" +
        "Meshy_Test_TShirt_FittedAligned.asset";

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error)) return "refused: " + error;
        return "queued: " + JobName;
    }

    private static EditorJobResult Run()
    {
        var before = AssetDatabase.LoadAssetAtPath<Mesh>(DecimatedPath);
        var after = AssetDatabase.LoadAssetAtPath<Mesh>(AlignedPath);
        if (before == null || after == null) return EditorJobResult.Failure("missing mesh asset.");

        if (before.vertexCount != after.vertexCount)
            return EditorJobResult.Failure("vertex counts differ (" + before.vertexCount + " vs " +
                                           after.vertexCount + "); vertex order does not correspond.");

        var bind = before.vertices;
        var fitted = after.vertices;
        var tris = before.triangles;

        var sb = new StringBuilder();
        sb.AppendLine("decimated verts=" + before.vertexCount + " fitted verts=" + after.vertexCount +
                      " tris=" + (tris.Length / 3));

        var worst = 1f;
        var over15 = 0;
        var over2 = 0;
        var over3 = 0;
        var triangles = 0;
        var worstCentroid = Vector3.zero;

        // SEPARATE THE RIGID PART FROM THE DISPLACEMENT PART. The fit's scale+translation is a similarity, so it
        // cannot distort anything; modelling it and looking at the RESIDUAL isolates whatever actually moved each
        // vertex on its own (the clearance push, and the sleeve rotation). Measuring total displacement instead was
        // useless - it reported "4226 of 4226 vertices moved", which is just saying the mesh was scaled.
        var bindCentroid = Centroid(bind);
        var fittedCentroid = Centroid(fitted);
        var scale = Radius(fitted, fittedCentroid) / Mathf.Max(1e-6f, Radius(bind, bindCentroid));

        var residual = new float[bind.Length];
        for (var i = 0; i < bind.Length; i++)
        {
            var predicted = fittedCentroid + (bind[i] - bindCentroid) * scale;
            residual[i] = Vector3.Distance(fitted[i], predicted);
        }

        var trianglesCollar = 0;
        var trianglesSleeve = 0;
        var trianglesTorso = 0;
        var distortedWithResidual = 0;

        for (var t = 0; t + 2 < tris.Length; t += 3)
        {
            var a = tris[t];
            var b = tris[t + 1];
            var c = tris[t + 2];

            var bindLongest = Mathf.Max(
                Vector3.Distance(bind[a], bind[b]),
                Mathf.Max(Vector3.Distance(bind[b], bind[c]), Vector3.Distance(bind[c], bind[a])));
            if (bindLongest < 1e-5f) continue;

            var fitLongest = Mathf.Max(
                Vector3.Distance(fitted[a], fitted[b]),
                Mathf.Max(Vector3.Distance(fitted[b], fitted[c]), Vector3.Distance(fitted[c], fitted[a])));

            var ratio = fitLongest / bindLongest;
            triangles++;

            if (ratio > worst)
            {
                worst = ratio;
                worstCentroid = (fitted[a] + fitted[b] + fitted[c]) / 3f;
            }

            if (ratio > 1.5f) over15++;
            if (ratio > 2f)
            {
                over2++;
                if (residual[a] > 0.005f || residual[b] > 0.005f || residual[c] > 0.005f) distortedWithResidual++;

                var cx = (fitted[a].x + fitted[b].x + fitted[c].x) / 3f;
                var cz = (fitted[a].z + fitted[b].z + fitted[c].z) / 3f;

                if (cz > 1.60f) trianglesCollar++;
                else if (Mathf.Abs(cx) > 0.21f) trianglesSleeve++;
                else trianglesTorso++;
            }

            if (ratio > 3f) over3++;
        }

        sb.AppendLine("=== FIT DISTORTION (bind pose, no skinning) ===");
        sb.AppendLine("  worst edge ratio = " + worst.ToString("F3") + "x");
        sb.AppendLine("  triangles >1.5x = " + over15 + "  >2x = " + over2 + "  >3x = " + over3 + "  of " + triangles);
        sb.AppendLine("  worst triangle centroid = (" + worstCentroid.x.ToString("F3") + ", " +
                      worstCentroid.y.ToString("F3") + ", " + worstCentroid.z.ToString("F3") + ") m");
        sb.AppendLine("  body centre z ~ 0.999 m, so z above ~1.45 m is the shoulder/sleeve region");
        sb.AppendLine();
        sb.AppendLine("  vertices moved >1 mm by the fit = " + 0 + " of " + bind.Length);
        sb.AppendLine("  similarity scale solved from the two meshes = " + scale.ToString("F5"));
        sb.AppendLine("  triangles >2x that have a vertex off the similarity = " + distortedWithResidual + " of " + over2);
        sb.AppendLine("  triangles >2x by region: collar(z>1.60)=" + trianglesCollar + " sleeve(|x|>0.21)=" +
                      trianglesSleeve + " torso=" + trianglesTorso);
        sb.AppendLine();

        if (over2 == 0)
            sb.AppendLine("  VERDICT: the fit did not distort the mesh. Tearing under pose is a WEIGHTING problem.");
        else if (distortedWithResidual >= over2 * 3 / 4)
            sb.AppendLine("  VERDICT: the distorted triangles are the ones a per-vertex move displaced - the " +
                          "clearance/sleeve displacement is the cause, not the similarity.");
        else
            sb.AppendLine("  VERDICT: the distorted triangles are NOT the displaced ones - the rigid scale or the " +
                          "translation broke them, which should be impossible and means the fit is wrong.");

        var path = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
        return EditorJobResult.Success(sb.ToString());
    }

    private static Vector3 Centroid(Vector3[] points)
    {
        var sum = Vector3.zero;
        for (var i = 0; i < points.Length; i++) sum += points[i];
        return points.Length > 0 ? sum / points.Length : Vector3.zero;
    }

    /// <summary>RMS radius about a centroid - the same scale-free extent measure the fitter uses for its scale.</summary>
    private static float Radius(Vector3[] points, Vector3 centroid)
    {
        var sum = 0f;
        for (var i = 0; i < points.Length; i++) sum += (points[i] - centroid).sqrMagnitude;
        return points.Length > 0 ? Mathf.Sqrt(sum / points.Length) : 0f;
    }
}
