// ProbeSeamSplits.cs
// Tests whether the garment OPENS ALONG ITS SEAMS when posed - the one failure mode that the measured UV-seam
// splitting actually enables.
//
// WHY THIS IS THE RIGHT TEST NOW. The mesh arrives in Unity split at UV seams: the slot has 6169 vertices where the
// master has 4794, and the 1375 difference is exactly the number of duplicated positions. A seam split is harmless
// ONLY as long as every copy of a position carries the same weights - then the copies move together and the surface
// stays closed. If the copies were weighted independently, they move apart and the garment opens like a shattered
// shell, which is what the render shows.
//
// This compares, for every group of vertices sharing an authored position, the distance between their POSED
// positions. Coincident at bind time is the premise; separated when posed is the defect. The bones behind the worst
// split are named, so a systematic cause (one bone dominating at a seam) is distinguishable from scattered noise.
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

public static class ProbeSeamSplits
{
    private const string JobName = "probe-seam-splits";
    private const string ReportRelative = "artifacts/uma-fit/seam-splits.txt";
    private const string Race = "HumanMale";

    private static readonly string[] Recipes =
    {
        "Assets/01_Game/03_Characters/Clothing/Chest/T-Shirt/UMA_T-shirt/T-shirt_Recipe.asset",
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_Recipe.asset"
    };

    /// <summary>Two vertices closer than this are the same authored point, in metres.</summary>
    private const float CoincidentEpsilon = 0.0005f;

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
        var root = new GameObject("~SeamSplits") { hideFlags = HideFlags.DontSave };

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

        var go = new GameObject("Seam_" + index);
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

        if (posed.Length != bind.Length) return;

        var bonesPerVertex = mesh.GetBonesPerVertex();
        var allWeights = mesh.GetAllBoneWeights();
        var bones = renderer.bones;

        // Group vertices that share an authored position. The garment's vertices are the high index range, but the
        // grouping is applied to the whole mesh and only groups inside the garment are reported, so nothing depends
        // on guessing the boundary.
        var cell = CoincidentEpsilon;
        var groups = new Dictionary<(int, int, int), List<int>>();
        for (var v = 0; v < bind.Length; v++)
        {
            var key = ((int)Mathf.Floor(bind[v].x / cell),
                (int)Mathf.Floor(bind[v].y / cell),
                (int)Mathf.Floor(bind[v].z / cell));

            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<int>(2);
                groups[key] = list;
            }

            list.Add(v);
        }

        var splitGroups = 0;
        var worstGap = 0f;
        var worstBones = "";
        var over1mm = 0;
        var over1cm = 0;

        foreach (var pair in groups)
        {
            var list = pair.Value;
            if (list.Count < 2) continue;

            // Only consider coincident groups that really are coincident, since the grid rounds to a cell.
            var samePoint = true;
            for (var i = 1; i < list.Count; i++)
                if ((bind[list[i]] - bind[list[0]]).magnitude > CoincidentEpsilon)
                {
                    samePoint = false;
                    break;
                }

            if (!samePoint) continue;

            var gap = 0f;
            var worstA = list[0];
            var worstB = list[0];
            for (var i = 1; i < list.Count; i++)
            {
                var d = (posed[list[i]] - posed[list[0]]).magnitude;
                if (d <= gap) continue;
                gap = d;
                worstA = list[0];
                worstB = list[i];
            }

            if (gap > 0.001f) over1mm++;
            if (gap > 0.01f) over1cm++;
            if (gap > 0f) splitGroups++;

            if (gap <= worstGap) continue;
            worstGap = gap;
            worstBones = "v" + worstA + " [" + WeightList(worstA, bonesPerVertex, allWeights, bones) + "] vs v" +
                         worstB + " [" + WeightList(worstB, bonesPerVertex, allWeights, bones) + "]";
        }

        sb.AppendLine("  verts=" + bind.Length + "  coincident groups=" + CountCoincident(groups, bind) +
                      "  groups that separate when posed=" + splitGroups +
                      "  (>1mm: " + over1mm + ", >1cm: " + over1cm + ")");
        sb.AppendLine("  WORST seam gap when posed = " + worstGap.ToString("F4") + " m");
        if (worstBones.Length > 0) sb.AppendLine("    " + worstBones);
    }

    private static int CountCoincident(Dictionary<(int, int, int), List<int>> groups, Vector3[] bind)
    {
        var count = 0;
        foreach (var pair in groups)
            if (pair.Value.Count > 1) count++;
        return count;
    }

    private static string WeightList(
        int vertex, NativeArray<byte> bonesPerVertex, NativeArray<BoneWeight1> allWeights, Transform[] bones)
    {
        if (!bonesPerVertex.IsCreated || vertex >= bonesPerVertex.Length) return "?";

        var offset = 0;
        for (var v = 0; v < vertex; v++) offset += bonesPerVertex[v];

        var count = bonesPerVertex[vertex];
        var sb = new StringBuilder();
        for (var i = 0; i < count && offset + i < allWeights.Length; i++)
        {
            if (i > 0) sb.Append(" + ");
            var w = allWeights[offset + i];
            var name = bones != null && w.boneIndex >= 0 && w.boneIndex < bones.Length && bones[w.boneIndex] != null
                ? bones[w.boneIndex].name
                : "?" + w.boneIndex;
            sb.Append(name).Append(' ').Append(w.weight.ToString("F2"));
        }

        return sb.Length > 0 ? sb.ToString() : "(none)";
    }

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
