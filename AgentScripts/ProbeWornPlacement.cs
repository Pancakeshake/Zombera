// ProbeWornPlacement.cs
// Answers one question with numbers: when UMA assembles an avatar WEARING the fitted shirt, do the garment's vertices
// end up where the fitter put them?
//
// WHY THIS EXISTS. The icon render showed the shirt low on the body with the torso out of frame, while the flat
// fit-overlay showed it correctly on the chest. Those cannot both be true, and the difference between them has two
// candidate causes with completely different fixes:
//   * the SLOT carried the vertices through unchanged (then only the icon camera framing is wrong), or
//   * the slot's bind space disagrees with the space the fitter worked in, so UMA shifts the garment when it binds it.
// Comparing the assembled garment's vertices against the fitted asset's vertices separates those, and no amount of
// looking at the icon can.
//
// The garment is the LAST submesh in the merged mesh: that is the ordering UMA produces when a worn slot is appended
// to the body, and it is the same assumption ProbeWeightTransfer relies on.
//
// Runs as an EditorJobQueue job: it instantiates and generates a UMA avatar in the open scene (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class ProbeWornPlacement
{
    private const string JobName = "probe-worn-placement";
    private const string ReportRelative = "artifacts/uma-fit/worn-placement.txt";
    private const string Race = "HumanMale";

    private const string FittedPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/" +
        "Meshy_Test_TShirt_FittedAligned.asset";

    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/UMA_Meshy_Test_TShirt/" +
        "Meshy_Test_TShirt_Recipe.asset";

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error)) return "refused: " + error;
        return "queued: " + JobName + " (report: " + ReportRelative + ")";
    }

    private static EditorJobResult Run()
    {
        if (EditorApplication.isPlaying) return EditorJobResult.Failure("refused: in play mode.");

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null) return EditorJobResult.Failure("no UMAGeneratorBuiltin in the open scene.");

        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return EditorJobResult.Failure("no recipe at " + RecipePath);

        var fitted = AssetDatabase.LoadAssetAtPath<Mesh>(FittedPath);
        if (fitted == null) return EditorJobResult.Failure("no fitted mesh at " + FittedPath);

        var tempRoot = new GameObject("~ProbeWornPlacement");
        var sb = new StringBuilder();

        try
        {
            var avatar = UmaDressedAvatar.Build(tempRoot.transform, "Worn", Race, recipe, generator);
            if (avatar == null || avatar.GetComponent<DynamicCharacterAvatar>()?.umaData == null)
                return EditorJobResult.Failure("the dressed avatar did not build.");

            var renderers = avatar.GetComponent<DynamicCharacterAvatar>().umaData.GetRenderers();
            var renderer = renderers != null && renderers.Length > 0 ? renderers[0] : null;
            if (renderer == null || renderer.sharedMesh == null)
                return EditorJobResult.Failure("the dressed avatar produced no mesh.");

            var mesh = renderer.sharedMesh;
            var vertices = mesh.vertices;

            sb.AppendLine("merged mesh: verts=" + vertices.Length + " submeshes=" + mesh.subMeshCount);

            if (mesh.subMeshCount < 2)
            {
                sb.AppendLine("NO GARMENT SUBMESH - the recipe did not contribute geometry.");
                Write(sb);
                return EditorJobResult.Failure("the merged mesh has only one submesh, so no garment was applied.");
            }

            var bodyIndices = new HashSet<int>();
            for (var s = 0; s < mesh.subMeshCount - 1; s++)
                foreach (var index in mesh.GetTriangles(s)) bodyIndices.Add(index);

            var garmentIndices = new HashSet<int>();
            var shared = 0;
            foreach (var index in mesh.GetTriangles(mesh.subMeshCount - 1))
                if (bodyIndices.Contains(index)) shared++;
                else garmentIndices.Add(index);

            var garment = new List<Vector3>(garmentIndices.Count);
            foreach (var index in garmentIndices) garment.Add(vertices[index]);

            sb.AppendLine("garment (last submesh): " + garment.Count + " unique vert(s), " + shared +
                          " index use(s) shared with the body submeshes");

            var fittedVertices = fitted.vertices;
            sb.AppendLine("fitted asset: verts=" + fittedVertices.Length);

            var bodyBounds = BoundsOfIndices(vertices, bodyIndices);
            var garmentBounds = BoundsOf(garment);

            sb.AppendLine("body bounds    centre=" + Fmt(bodyBounds.center) + " size=" + Fmt(bodyBounds.size));
            sb.AppendLine("garment bounds centre=" + Fmt(garmentBounds.center) + " size=" + Fmt(garmentBounds.size));
            sb.AppendLine("fitted bounds  centre=" + Fmt(fitted.bounds.center) + " size=" + Fmt(fitted.bounds.size));

            // Compare positions, not counts: a slot whose bind space is wrong still has the right NUMBER of vertices,
            // they are just somewhere else. The nearest-neighbour comparison is order-independent so a re-ordered
            // vertex list cannot masquerade as a placement error.
            var worst = 0f;
            var sum = 0f;
            var far = 0;

            for (var i = 0; i < garment.Count; i++)
            {
                var best = float.MaxValue;
                for (var f = 0; f < fittedVertices.Length; f++)
                {
                    var sq = (garment[i] - fittedVertices[f]).sqrMagnitude;
                    if (sq < best) best = sq;
                }

                var distance = Mathf.Sqrt(best);
                sum += distance;
                if (distance > worst) worst = distance;
                if (distance > 0.01f) far++;
            }

            sb.AppendLine();
            sb.AppendLine("=== PLACEMENT ===");
            sb.AppendLine("  mean distance to the fitted mesh = " +
                          (garment.Count > 0 ? (sum / garment.Count).ToString("F5") : "?") + " m");
            sb.AppendLine("  worst distance                   = " + worst.ToString("F5") + " m");
            sb.AppendLine("  garment verts more than 1 cm off = " + far + " of " + garment.Count);

            var centreDelta = (garmentBounds.center - fitted.bounds.center).magnitude;
            sb.AppendLine("  bounds centre moved by           = " + centreDelta.ToString("F5") + " m");
            sb.AppendLine("  body height                      = " + bodyBounds.size.z.ToString("F3") +
                          " m, garment centre z = " + garmentBounds.center.z.ToString("F3") + " m");

            if (centreDelta < 0.02f && worst < 0.02f)
                sb.AppendLine("  VERDICT: the slot binds the garment where the fitter put it - the icon is a framing bug.");
            else
                sb.AppendLine("  VERDICT: the garment MOVED when UMA bound it - the slot's space does not match the fit.");

            Write(sb);
            return EditorJobResult.Success(sb.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
        finally
        {
            Object.DestroyImmediate(tempRoot);
        }
    }

    private static Bounds BoundsOfIndices(Vector3[] vertices, HashSet<int> indices)
    {
        var bounds = new Bounds();
        var first = true;

        foreach (var index in indices)
        {
            if (first) { bounds = new Bounds(vertices[index], Vector3.zero); first = false; }
            else bounds.Encapsulate(vertices[index]);
        }

        return bounds;
    }

    private static Bounds BoundsOf(List<Vector3> points)
    {
        if (points.Count == 0) return new Bounds();

        var bounds = new Bounds(points[0], Vector3.zero);
        for (var i = 1; i < points.Count; i++) bounds.Encapsulate(points[i]);
        return bounds;
    }

    private static string Fmt(Vector3 v) =>
        "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";

    private static void Write(StringBuilder sb)
    {
        var path = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
