// ProbeWeightAgreement.cs
// WHY THIS EXISTS. ProbeSkinDeformation proved the shirt tears - its worst triangle stretches 13.8x while the body
// under it stays at 1.44x in the SAME frame, so the pose is not the problem and the garment is being deformed
// differently from the body it covers. That leaves one question the render cannot answer:
//
//   are the garment's WEIGHTS pointing at different bones than the body's, at the same place on the body?
//
// If they are, the answer is a weight-transfer job - the garment must borrow the body's skinning rather than
// carry its own. If they are not, the tear is in the bind pose or the mesh and weight transfer would not fix it.
// Those are opposite fixes, so guessing between them wastes a whole iteration.
//
// HOW. Both are in ONE combined mesh in ONE bind space, so no spatial search is needed beyond a nearest-body-
// vertex lookup. For every garment vertex:
//   * find its nearest BODY vertex in bind space (the body occupies the low index range),
//   * compare the two dominant bones,
//   * and record the pair on a mismatch, so a systematic "garment uses the arm where the body uses the chest"
//     shows up as one big number rather than a diffuse average.
// The worst-stretched vertices from the deformation probe are reported INDIVIDUALLY, because if the tear is a
// local weight disagreement then those exact vertices are where it must show.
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

public static class ProbeWeightAgreement
{
    private const string JobName = "probe-weight-agreement";
    private const string ReportRelative = "artifacts/uma-fit/weight-agreement.txt";

    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_Recipe.asset";

    private const string Race = "HumanMale";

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
        GameObject go = null;

        try
        {
            var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
                as UMAGeneratorBuiltin;
            if (generator == null)
                return Fail(projectRoot, sb, "no UMAGeneratorBuiltin in the open scene");

            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
            if (recipe == null)
                return Fail(projectRoot, sb, "no UMAWardrobeRecipe at " + RecipePath);

            go = new GameObject("~WeightProbe") { hideFlags = HideFlags.DontSave };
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
                return Fail(projectRoot, sb, "avatar built no umaData");

            generator.GenerateSingleUMA(avatar.umaData, true);

            var renderers = avatar.umaData.GetRenderers();
            var renderer = renderers != null && renderers.Length > 0 ? renderers[0] : null;
            if (renderer == null || renderer.sharedMesh == null)
                return Fail(projectRoot, sb, "no renderer with a mesh");

            var mesh = renderer.sharedMesh;
            var verts = mesh.vertices;
            var bonesPerVertex = mesh.GetBonesPerVertex();
            var allWeights = mesh.GetAllBoneWeights();
            var boneNames = BoneNames(renderer);

            if (!bonesPerVertex.IsCreated || !allWeights.IsCreated)
                return Fail(projectRoot, sb, "mesh carries no bone weights");

            // Split the vertex buffer into body and garment. UMA appends the base race's slots first and the
            // wardrobe slot after them, and only the garment slot was added to the recipe, so the boundary is
            // measurable rather than assumed: the bare race is 6336 vertices.
            var garmentStart = FindGarmentStart(mesh, sb);
            var bodyCount = garmentStart;
            var garmentCount = verts.Length - garmentStart;

            sb.AppendLine("mesh=" + mesh.name + " verts=" + verts.Length +
                          "  bodyVertices=" + bodyCount + "  garmentVertices=" + garmentCount);
            sb.AppendLine("bone count=" + boneNames.Length);
            sb.AppendLine();

            var garmentDominant = new int[garmentCount];
            for (var i = 0; i < garmentCount; i++)
                garmentDominant[i] = DominantBoneIndex(garmentStart + i, bonesPerVertex, allWeights);

            var agree = 0;
            var disagree = 0;
            var pairs = new Dictionary<string, int>(StringComparer.Ordinal);

            for (var i = 0; i < garmentCount; i++)
            {
                var g = garmentStart + i;
                var nearestBody = Nearest(verts, g, 0, bodyCount);
                if (nearestBody < 0)
                    continue;

                var bodyDominant = DominantBoneIndex(nearestBody, bonesPerVertex, allWeights);
                if (bodyDominant == garmentDominant[i])
                {
                    agree++;
                    continue;
                }

                disagree++;
                var key = Name(boneNames, garmentDominant[i]) + " <- body " + Name(boneNames, bodyDominant);
                pairs.TryGetValue(key, out var count);
                pairs[key] = count + 1;
            }

            var total = agree + disagree;
            sb.AppendLine("WEIGHT AGREEMENT (garment vertex vs its nearest body vertex, dominant bone)");
            sb.AppendLine("  agree=" + agree + "  disagree=" + disagree + "  of " + total + "  (" +
                          (total > 0 ? (100f * disagree / total).ToString("F1") : "0") + "% disagree)");
            sb.AppendLine();

            sb.AppendLine("  top disagreeing bone pairs:");
            var sorted = new List<KeyValuePair<string, int>>(pairs);
            sorted.Sort((x, y) => y.Value.CompareTo(x.Value));
            for (var i = 0; i < Mathf.Min(12, sorted.Count); i++)
                sb.AppendLine("    " + sorted[i].Value + "x  garment " + sorted[i].Key);
            sb.AppendLine();

            // THE SPECIFIC FAILING VERTICES from ProbeSkinDeformation, so the tear can be attributed exactly.
            sb.AppendLine("WORST-STRETCHED VERTICES (from skin-deformation probe)");
            var hot = new[] { 8715, 8716, 12034, 8720, 8380, 8379 };
            for (var i = 0; i < hot.Length; i++)
                DescribeVertex(sb, hot[i], verts, garmentStart, bodyCount, bonesPerVertex, allWeights, boneNames);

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
            if (go != null) Object.DestroyImmediate(go);
        }
    }

    private static void DescribeVertex(
        StringBuilder sb, int vertex, Vector3[] verts, int garmentStart, int bodyCount,
        NativeArray<byte> bonesPerVertex, NativeArray<BoneWeight1> allWeights, string[] boneNames)
    {
        if (vertex >= verts.Length)
        {
            sb.AppendLine("    v" + vertex + ": out of range");
            return;
        }

        var nearestBody = Nearest(verts, vertex, 0, bodyCount);
        sb.AppendLine("    v" + vertex + "  " + (vertex >= garmentStart ? "garment" : "BODY") +
                      "  weights=" + WeightList(vertex, bonesPerVertex, allWeights, boneNames));
        if (nearestBody >= 0)
        {
            sb.AppendLine("      nearest body vertex v" + nearestBody + " at " +
                          (verts[vertex] - verts[nearestBody]).magnitude.ToString("F3") + " m away, weights=" +
                          WeightList(nearestBody, bonesPerVertex, allWeights, boneNames));
        }
    }

    private static string WeightList(
        int vertex, NativeArray<byte> bonesPerVertex, NativeArray<BoneWeight1> allWeights, string[] boneNames)
    {
        if (!bonesPerVertex.IsCreated || vertex >= bonesPerVertex.Length)
            return "(none)";

        var offset = 0;
        for (var v = 0; v < vertex; v++)
            offset += bonesPerVertex[v];

        var count = bonesPerVertex[vertex];
        var sb = new StringBuilder();
        for (var i = 0; i < count && offset + i < allWeights.Length; i++)
        {
            if (i > 0) sb.Append(" + ");
            var w = allWeights[offset + i];
            sb.Append(Name(boneNames, w.boneIndex)).Append(' ').Append(w.weight.ToString("F2"));
        }

        return sb.Length > 0 ? sb.ToString() : "(none)";
    }

    /// <summary>
    /// Finds where the garment's vertices begin. UMA concatenates slot meshes, so the base race alone defines the
    /// body length; rather than hardcode it, this measures the largest index gap in bind space, which is the seam
    /// between the body shell and the garment shell.
    /// </summary>
    private static int FindGarmentStart(Mesh mesh, StringBuilder sb)
    {
        var subMeshCount = mesh.subMeshCount;
        if (subMeshCount < 2)
        {
            sb.AppendLine("WARNING: only one submesh, cannot separate body from garment");
            return mesh.vertexCount;
        }

        // The garment is the LAST submesh's material; its lowest triangle index is where its vertices start. UMA
        // keeps each slot's vertices contiguous, so this is exact rather than heuristic.
        var min = int.MaxValue;
        for (var s = subMeshCount - 1; s < subMeshCount; s++)
        {
            var triangles = mesh.GetTriangles(s);
            for (var t = 0; t < triangles.Length; t++)
                if (triangles[t] < min)
                    min = triangles[t];
        }

        return min == int.MaxValue ? mesh.vertexCount : min;
    }

    private static int Nearest(Vector3[] verts, int index, int from, int to)
    {
        var best = -1;
        var bestDistance = float.MaxValue;
        var target = verts[index];
        for (var i = from; i < to; i++)
        {
            var d = (verts[i] - target).sqrMagnitude;
            if (d >= bestDistance) continue;
            bestDistance = d;
            best = i;
        }

        return best;
    }

    private static int DominantBoneIndex(
        int vertex, NativeArray<byte> bonesPerVertex, NativeArray<BoneWeight1> allWeights)
    {
        if (!bonesPerVertex.IsCreated || vertex >= bonesPerVertex.Length)
            return -1;

        var offset = 0;
        for (var v = 0; v < vertex; v++)
            offset += bonesPerVertex[v];

        var count = bonesPerVertex[vertex];
        var best = -1;
        var bestWeight = 0f;
        for (var i = 0; i < count && offset + i < allWeights.Length; i++)
        {
            var w = allWeights[offset + i];
            if (w.weight <= bestWeight) continue;
            bestWeight = w.weight;
            best = w.boneIndex;
        }

        return best;
    }

    private static string Name(string[] boneNames, int index) =>
        index >= 0 && index < boneNames.Length ? boneNames[index] : "(bone " + index + ")";

    private static string[] BoneNames(SkinnedMeshRenderer renderer)
    {
        var bones = renderer.bones;
        var names = new string[bones != null ? bones.Length : 0];
        for (var i = 0; i < names.Length; i++)
            names[i] = bones[i] != null ? bones[i].name : "(null)";

        return names;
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
