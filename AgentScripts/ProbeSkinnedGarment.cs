// ProbeSkinnedGarment.cs
// Asks the one question left: does SKINNING move the garment away from the vertices the fitter produced?
//
// Everything measured so far reads mesh.vertices - the bind-pose data - and that data is exact. But a
// SkinnedMeshRenderer does not draw mesh.vertices: it draws them deformed by the bones and bind poses. If the bones are
// not in the pose the bind poses describe, the drawn garment is somewhere else entirely, and every bind-space
// measurement in this pipeline would keep saying "correct" while the screen said "inside the body".
//
// BakeMesh() applies exactly that deformation, so comparing baked against bind isolates it.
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

public static class ProbeSkinnedGarment
{
    private const string JobName = "probe-skinned-garment";
    private const string ReportRelative = "artifacts/uma-fit/skinned-garment.txt";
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

        var tempRoot = new GameObject("~ProbeSkinnedGarment");
        var sb = new StringBuilder();

        try
        {
            var avatar = UmaDressedAvatar.Build(tempRoot.transform, "Skinned", Race, recipe, generator);
            var component = avatar != null ? avatar.GetComponent<DynamicCharacterAvatar>() : null;
            if (component?.umaData == null) return EditorJobResult.Failure("the dressed avatar did not build.");

            var renderers = component.umaData.GetRenderers();
            var renderer = renderers != null && renderers.Length > 0 ? renderers[0] : null;
            if (renderer?.sharedMesh == null) return EditorJobResult.Failure("no merged mesh.");

            var mesh = renderer.sharedMesh;
            var bind = mesh.vertices;

            var baked = new Mesh();
            Vector3[] skinned;

            try
            {
                renderer.BakeMesh(baked);
                skinned = baked.vertices;
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }

            if (skinned.Length != bind.Length)
                return EditorJobResult.Failure("baked vertex count " + skinned.Length + " != bind " + bind.Length);

            // Garment = the last submesh, the same convention every other probe here uses.
            var isGarment = new bool[bind.Length];
            foreach (var index in mesh.GetTriangles(mesh.subMeshCount - 1))
                if (index < isGarment.Length)
                    isGarment[index] = true;

            var worst = 0f;
            var sum = 0f;
            var counted = 0;
            var bindBounds = new Bounds();
            var skinnedBounds = new Bounds();
            var first = true;

            for (var i = 0; i < bind.Length; i++)
            {
                if (!isGarment[i]) continue;

                var moved = Vector3.Distance(bind[i], skinned[i]);
                sum += moved;
                if (moved > worst) worst = moved;
                counted++;

                if (first)
                {
                    bindBounds = new Bounds(bind[i], Vector3.zero);
                    skinnedBounds = new Bounds(skinned[i], Vector3.zero);
                    first = false;
                }
                else
                {
                    bindBounds.Encapsulate(bind[i]);
                    skinnedBounds.Encapsulate(skinned[i]);
                }
            }

            sb.AppendLine("garment verts=" + counted + " of " + bind.Length);
            sb.AppendLine();
            sb.AppendLine("=== BIND vs SKINNED (garment only) ===");
            sb.AppendLine("  mean displacement = " + (counted > 0 ? (sum / counted).ToString("F4") : "?") + " m");
            sb.AppendLine("  worst displacement = " + worst.ToString("F4") + " m");
            sb.AppendLine("  bind    bounds centre=" + Fmt(bindBounds.center) + " size=" + Fmt(bindBounds.size));
            sb.AppendLine("  skinned bounds centre=" + Fmt(skinnedBounds.center) + " size=" + Fmt(skinnedBounds.size));
            sb.AppendLine("  centre shift = " + (skinnedBounds.center - bindBounds.center).magnitude.ToString("F4") +
                          " m");
            sb.AppendLine();

            // RELATIVE MEASUREMENT. Comparing baked vertices with bind vertices directly mixes two coordinate
            // frames: BakeMesh returns vertices in the renderer s frame, and a UMA avatar s root carries the Z-up to
            // Y-up rotation, so a uniform rotation over the whole avatar looks exactly like a garment defect. What
            // actually matters is where the garment sits RELATIVE TO THE BODY, which is invariant to that.
            var bodyBind = Vector3.zero;
            var bodySkinned = Vector3.zero;
            var bodyCount = 0;

            for (var i = 0; i < bind.Length; i++)
            {
                if (isGarment[i]) continue;
                bodyBind += bind[i];
                bodySkinned += skinned[i];
                bodyCount++;
            }

            if (bodyCount == 0) return EditorJobResult.Failure("no body vertices found.");

            bodyBind /= bodyCount;
            bodySkinned /= bodyCount;

            var garmentBind = Vector3.zero;
            var garmentSkinned = Vector3.zero;
            for (var i = 0; i < bind.Length; i++)
            {
                if (!isGarment[i]) continue;
                garmentBind += bind[i];
                garmentSkinned += skinned[i];
            }

            garmentBind /= Mathf.Max(1, counted);
            garmentSkinned /= Mathf.Max(1, counted);

            var relativeBind = garmentBind - bodyBind;
            var relativeSkinned = garmentSkinned - bodySkinned;
            var relativeShift = Vector3.Distance(relativeBind, relativeSkinned);

            sb.AppendLine("  body centroid bind=" + Fmt(bodyBind) + " skinned=" + Fmt(bodySkinned));
            sb.AppendLine("  garment-relative-to-body bind=" + Fmt(relativeBind));
            sb.AppendLine("  garment-relative-to-body skinned=" + Fmt(relativeSkinned));
            sb.AppendLine("  RELATIVE SHIFT = " + relativeShift.ToString("F4") + " m  (this is what a wearer sees)");
            sb.AppendLine();

            if (relativeShift < 0.02f)
                sb.AppendLine("  VERDICT: the garment keeps its position RELATIVE TO THE BODY through skinning. The " +
                              "2 m figure below is the avatar s own root rotation, not a garment defect.");
            else
                sb.AppendLine("  VERDICT: the garment MOVES RELATIVE TO THE BODY by " + relativeShift.ToString("F3") +
                              " m - that is a real fitting defect.");

            if (worst < 0.002f)
                sb.AppendLine("  VERDICT: skinning does NOT move the garment. It renders where it was fitted, so the " +
                              "report of it sitting inside the body is about a different render path or a posed " +
                              "avatar, not about this slot.");
            else
                sb.AppendLine("  VERDICT: SKINNING MOVES THE GARMENT by up to " + worst.ToString("F3") +
                              " m. The bones are not in the pose the bind poses describe, which is why the screen " +
                              "and the measurements disagree.");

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
