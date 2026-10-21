// ProbeCompareGarments.cs
// Measures T-Shirt and Shirt_White on the SAME body, in ONE job, and prints them side by side.
//
// THE CONTROL. T-Shirt is a previous export that renders correctly through the same pipeline. Everything
// measured on Shirt_White alone has been consistent-but-wrong: it passes every internal check and still explodes
// when worn. A garment can satisfy every test in isolation, so the only way to find the difference is to measure
// a garment that WORKS with the same instrument and diff the numbers.
//
// WHAT IS COMPARED, and why each line can discriminate:
//   * garment bind bounds  - where the slot puts the shell before any pose; a wrong frame shows here first.
//   * posed/bind edge ratio - the deformation measure that already separated body (1.44) from Shirt_White (13.85).
//   * influences per vertex - UMA/Unity resolve weights differently above four influences.
//   * bone count            - the T-Shirt shows what the vocabulary SHOULD look like for a chest garment.
//
// Both are built by identical code in one EditorApplication.update tick, so pose, skeleton and generator state
// are shared and cannot explain a difference.
//
// Runs as an EditorJobQueue job (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class ProbeCompareGarments
{
    private const string JobName = "probe-compare-garments";
    private const string ReportRelative = "artifacts/uma-fit/compare-garments.txt";
    private const string Race = "HumanMale";

    private static readonly string[] Recipes =
    {
        "Assets/01_Game/03_Characters/Clothing/Chest/T-Shirt/UMA_T-shirt/T-shirt_Recipe.asset",
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_Recipe.asset"
    };

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
            return "refused: " + error;

        return "queued: " + JobName + " (report: " + ReportRelative + ")";
    }

    private static EditorJobResult Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var root = new GameObject("~CompareGarments") { hideFlags = HideFlags.DontSave };

        try
        {
            var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
                as UMAGeneratorBuiltin;
            if (generator == null)
                return Fail(projectRoot, sb, "no UMAGeneratorBuiltin in the open scene");

            for (var i = 0; i < Recipes.Length; i++)
            {
                var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(Recipes[i]);
                if (recipe == null)
                {
                    sb.AppendLine("MISSING recipe: " + Recipes[i]);
                    continue;
                }

                Measure(sb, root.transform, recipe, generator, i);
                sb.AppendLine();
            }

            Write(projectRoot, sb);
            return EditorJobResult.Success(sb.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(projectRoot, sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void Measure(
        StringBuilder sb, Transform parent, UMAWardrobeRecipe recipe, UMAGeneratorBuiltin generator, int index)
    {
        sb.AppendLine("=== " + recipe.name + " ===");

        var go = new GameObject("Compare_" + index);
        go.transform.SetParent(parent, false);
        go.AddComponent<Animator>();
        var avatar = go.AddComponent<DynamicCharacterAvatar>();
        avatar.markNotReadable = false;
        avatar.keepAvatar = true;
        avatar.RecreateAnimatorOnRaceChange = false;
        UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
        UmaAnimationControllerUtility.EnsureAnimationController(avatar);

        avatar.ChangeRace(Race);
        avatar.SetSlot(recipe.wardrobeSlot, recipe.name);
        avatar.BuildCharacter();
        if (avatar.umaData == null)
        {
            sb.AppendLine("  FAILED: no umaData");
            return;
        }

        generator.GenerateSingleUMA(avatar.umaData, true);

        var animator = go.GetComponent<Animator>();
        if (animator != null) animator.enabled = false;

        var renderers = avatar.umaData.GetRenderers();
        if (renderers == null || renderers.Length == 0)
        {
            sb.AppendLine("  FAILED: no renderers");
            return;
        }

        for (var r = 0; r < renderers.Length; r++)
        {
            var renderer = renderers[r];
            if (renderer == null || renderer.sharedMesh == null) continue;
            MeasureRenderer(sb, renderer);
        }
    }

    private static void MeasureRenderer(StringBuilder sb, SkinnedMeshRenderer renderer)
    {
        var mesh = renderer.sharedMesh;
        var bind = mesh.vertices;
        var baked = new Mesh();
        Vector3[] posed;
        try
        {
            renderer.BakeMesh(baked);
            posed = baked.vertices;
        }
        finally
        {
            Object.DestroyImmediate(baked);
        }

        if (posed.Length != bind.Length)
        {
            sb.AppendLine("  bake mismatch - skipped");
            return;
        }

        var bonesPerVertex = mesh.GetBonesPerVertex();
        var allWeights = mesh.GetAllBoneWeights();

        // The garment is the LAST submesh's material and UMA keeps each slot's vertices contiguous, so the lowest
        // index the last submesh touches is where the garment's vertices begin. Measured, not assumed.
        var garmentStart = int.MaxValue;
        for (var s = mesh.subMeshCount - 1; s < mesh.subMeshCount; s++)
        {
            var tris = mesh.GetTriangles(s);
            for (var t = 0; t < tris.Length; t++)
                if (tris[t] < garmentStart) garmentStart = tris[t];
        }

        if (garmentStart == int.MaxValue || garmentStart == 0)
        {
            sb.AppendLine("  could not separate the garment's vertices (submeshes=" + mesh.subMeshCount + ")");
            return;
        }

        sb.AppendLine("  vertices total=" + bind.Length + "  garment=" + (bind.Length - garmentStart) +
                      "  submeshes=" + mesh.subMeshCount + "  bones=" +
                      (renderer.bones != null ? renderer.bones.Length : 0));

        var garmentBind = Bounds(bind, garmentStart);
        sb.AppendLine("  garment bind bounds  centre=" + Format(garmentBind.center) +
                      " size=" + Format(garmentBind.size));

        var worstGarment = 1f;
        var over2 = 0;
        var over5 = 0;
        var maxInfluences = 0;
        var worstVertex = -1;

        for (var s = 0; s < mesh.subMeshCount; s++)
        {
            var tris = mesh.GetTriangles(s);
            for (var t = 0; t + 2 < tris.Length; t += 3)
            {
                var a = tris[t];
                var b = tris[t + 1];
                var c = tris[t + 2];

                // Only triangles wholly inside the garment's range, so the body's numbers cannot leak in.
                if (a < garmentStart || b < garmentStart || c < garmentStart) continue;

                var ratio = Ratio(a, b, c, bind, posed);
                if (ratio > worstGarment)
                {
                    worstGarment = ratio;
                    worstVertex = a;
                }

                if (ratio > 2f) over2++;
                if (ratio > 5f) over5++;
            }
        }

        if (bonesPerVertex.IsCreated)
            for (var v = garmentStart; v < bonesPerVertex.Length; v++)
                if (bonesPerVertex[v] > maxInfluences) maxInfluences = bonesPerVertex[v];

        sb.AppendLine("  garment worst edge ratio=" + worstGarment.ToString("F3") +
                      "  tris>2x=" + over2 + "  tris>5x=" + over5);
        sb.AppendLine("  garment max influences per vertex=" + maxInfluences +
                      "  boneWeightEntries=" + (allWeights.IsCreated ? allWeights.Length : -1));

        if (worstVertex >= 0)
            sb.AppendLine("  worst vertex=" + worstVertex + "  weights=" +
                          WeightList(worstVertex, bonesPerVertex, allWeights, renderer));
    }

    private static float Ratio(int a, int b, int c, Vector3[] bind, Vector3[] posed)
    {
        var bindLongest = Mathf.Max(
            Vector3.Distance(bind[a], bind[b]),
            Mathf.Max(Vector3.Distance(bind[b], bind[c]), Vector3.Distance(bind[c], bind[a])));
        if (bindLongest < 1e-6f) return 1f;

        var posedLongest = Mathf.Max(
            Vector3.Distance(posed[a], posed[b]),
            Mathf.Max(Vector3.Distance(posed[b], posed[c]), Vector3.Distance(posed[c], posed[a])));
        return posedLongest / bindLongest;
    }

    private static string WeightList(
        int vertex, NativeArray<byte> bonesPerVertex, NativeArray<BoneWeight1> allWeights,
        SkinnedMeshRenderer renderer)
    {
        if (!bonesPerVertex.IsCreated || vertex >= bonesPerVertex.Length) return "(none)";

        var offset = 0;
        for (var v = 0; v < vertex; v++) offset += bonesPerVertex[v];

        var bones = renderer.bones;
        var count = bonesPerVertex[vertex];
        var sb = new StringBuilder();
        for (var i = 0; i < count && offset + i < allWeights.Length; i++)
        {
            if (i > 0) sb.Append(" + ");
            var w = allWeights[offset + i];
            var name = w.boneIndex >= 0 && bones != null && w.boneIndex < bones.Length && bones[w.boneIndex] != null
                ? bones[w.boneIndex].name
                : "?" + w.boneIndex;
            sb.Append(name).Append(' ').Append(w.weight.ToString("F2"));
        }

        return sb.Length > 0 ? sb.ToString() : "(none)";
    }

    private static Bounds Bounds(Vector3[] vertices, int from)
    {
        var bounds = new Bounds(vertices[from], Vector3.zero);
        for (var i = from + 1; i < vertices.Length; i++) bounds.Encapsulate(vertices[i]);
        return bounds;
    }

    private static string Format(Vector3 value) =>
        "(" + value.x.ToString("F3") + ", " + value.y.ToString("F3") + ", " + value.z.ToString("F3") + ")";

    private static EditorJobResult Fail(string projectRoot, StringBuilder sb, string error)
    {
        sb.AppendLine("FAILED: " + error);
        Write(projectRoot, sb);
        return EditorJobResult.Failure(error, sb.ToString());
    }

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, ReportRelative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
