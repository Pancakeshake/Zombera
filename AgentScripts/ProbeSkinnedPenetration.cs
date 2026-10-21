// ProbeSkinnedPenetration.cs
// How much of the shirt is INSIDE the body in the pose the avatar is actually rendered in.
//
// Every clearance number so far was measured on the bind-pose body, before skinning. This measures the skinned mesh:
// for each garment vertex, the nearest BODY vertex of the same baked mesh, and the sign of (garment - body) against
// that body vertex's normal. Negative means the shirt is behind the skin - the fragmentation that is visible on screen.
using System;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class ProbeSkinnedPenetration
{
    private const string JobName = "probe-skinned-penetration";
    private const string ReportRelative = "artifacts/uma-fit/skinned-penetration.txt";
    private const string Race = "HumanMale";

    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/UMA_Meshy_Test_TShirt/" +
        "Meshy_Test_TShirt_Recipe.asset";

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error)) return "refused: " + error;
        return "queued: " + JobName;
    }

    private static EditorJobResult Run()
    {
        if (EditorApplication.isPlaying) return EditorJobResult.Failure("refused: in play mode.");

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null) return EditorJobResult.Failure("no UMAGeneratorBuiltin in the open scene.");

        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return EditorJobResult.Failure("no recipe at " + RecipePath);

        var tempRoot = new GameObject("~ProbeSkinnedPenetration");
        var sb = new StringBuilder();

        try
        {
            var avatar = UmaDressedAvatar.Build(tempRoot.transform, "Pen", Race, recipe, generator);
            var component = avatar != null ? avatar.GetComponent<DynamicCharacterAvatar>() : null;
            if (component?.umaData == null) return EditorJobResult.Failure("the dressed avatar did not build.");

            var renderers = component.umaData.GetRenderers();
            var renderer = renderers != null && renderers.Length > 0 ? renderers[0] : null;
            if (renderer?.sharedMesh == null) return EditorJobResult.Failure("no merged mesh.");

            var baked = new Mesh();
            Vector3[] positions;
            Vector3[] normals;

            try
            {
                renderer.BakeMesh(baked);
                positions = baked.vertices;
                normals = baked.normals;
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }

            var mesh = renderer.sharedMesh;
            var isGarment = new bool[positions.Length];
            foreach (var index in mesh.GetTriangles(mesh.subMeshCount - 1))
                if (index < isGarment.Length)
                    isGarment[index] = true;

            var body = new System.Collections.Generic.List<int>(positions.Length);
            var garment = new System.Collections.Generic.List<int>(4096);

            for (var i = 0; i < positions.Length; i++)
                (isGarment[i] ? garment : body).Add(i);

            sb.AppendLine("skinned mesh: " + positions.Length + " verts, " + body.Count + " body, " +
                          garment.Count + " garment");

            var inside = 0;
            var worstInside = 0f;
            var sumSigned = 0f;
            var near = 0;

            for (var g = 0; g < garment.Count; g++)
            {
                var point = positions[garment[g]];
                var best = float.MaxValue;
                var bestVertex = -1;

                for (var b = 0; b < body.Count; b++)
                {
                    var sq = (positions[body[b]] - point).sqrMagnitude;
                    if (sq >= best) continue;
                    best = sq;
                    bestVertex = body[b];
                }

                if (bestVertex < 0) continue;

                near++;
                var offset = point - positions[bestVertex];
                var distance = Mathf.Sqrt(best);
                var signed = Vector3.Dot(offset, normals[bestVertex]);
                sumSigned += signed;

                if (signed >= 0f) continue;

                inside++;
                if (-signed > worstInside) worstInside = -signed;
            }

            var insideFraction = near > 0 ? inside / (float)near : 0f;

            sb.AppendLine();
            sb.AppendLine("=== SKINNED PENETRATION ===");
            sb.AppendLine("  garment verts INSIDE the body = " + inside + " of " + near + "  (" +
                          (100f * insideFraction).ToString("F1") + "%)");
            sb.AppendLine("  deepest penetration           = " + worstInside.ToString("F4") + " m");
            sb.AppendLine("  mean signed offset            = " +
                          (near > 0 ? (sumSigned / near).ToString("F4") : "?") + " m");
            sb.AppendLine();

            if (insideFraction < 0.02f)
                sb.AppendLine("  VERDICT: the skinned shirt is essentially outside the body.");
            else
                sb.AppendLine("  VERDICT: " + (100f * insideFraction).ToString("F1") + "% of the shirt is inside the " +
                              "body in the rendered pose. That is the fragmentation on screen, and it needs inflating " +
                              "by roughly " + (worstInside * 100f).ToString("F0") + " cm.");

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

    private static void Write(StringBuilder sb)
    {
        var path = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
