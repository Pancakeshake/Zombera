// ProbeSkinDeformation.cs
// MEASURES what skinning actually does to each garment, instead of inferring it from a render.
//
// THE QUESTION IT ANSWERS. A render can only show "the shirt looks wrong". It cannot say whether the shirt was
// placed wrongly BEFORE any pose was applied, or whether it was placed correctly and then stretched by the
// weights. Those are different bugs with different fixes, and the renders so far cannot tell them apart.
//
// HOW. `SkinnedMeshRenderer.sharedMesh.vertices` holds BIND-pose positions - the garment sitting where its bind
// poses put it, with no deformation at all. `SkinnedMeshRenderer.BakeMesh()` writes the CURRENTLY posed positions
// into another mesh. Comparing the two separates the two questions exactly:
//
//   * bind bounds vs the body's bind bounds  -> was the garment ever in the right place? (a placement bug)
//   * posed vs bind, per vertex, and the edge-length RATIO per triangle -> was it stretched by the weights?
//     (a skinning bug). Ratio is scale-free, so it survives the avatar's own transform.
//
// The body is measured the same way in the same frame, as the CONTROL: whatever pose this avatar is in, the body
// must survive it. A shirt edge stretched 10x while every body edge sits near 1.0 is our binding, not the pose.
//
// For the worst-stretched vertices it also names the dominant bone, which is the difference between "the weights
// are wrong everywhere" and "this one bone drags a handful of vertices". `MandibleAdjust` on a torso garment is a
// different bug from a uniformly bad blend.
//
// Runs as an EditorJobQueue job: it builds a UMA avatar, which is real work (AGENTS.md section 9).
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

public static class ProbeSkinDeformation
{
    private const string JobName = "probe-skin-deformation";
    private const string ReportRelative = "artifacts/uma-fit/skin-deformation.txt";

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

            go = new GameObject("~SkinProbe") { hideFlags = HideFlags.DontSave };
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

            var animator = go.GetComponent<Animator>();
            if (animator != null)
                animator.enabled = false;

            sb.AppendLine("recipe=" + RecipePath);
            sb.AppendLine("race=" + Race);
            sb.AppendLine("animatorPresent=" + (animator != null));
            sb.AppendLine();

            var renderers = avatar.umaData.GetRenderers();
            var totalVerts = 0;
            var bodyWorstRatio = 0f;
            var garmentWorstRatio = 0f;

            for (var r = 0; r < renderers.Length; r++)
            {
                var renderer = renderers[r];
                if (renderer == null || renderer.sharedMesh == null)
                    continue;

                totalVerts += Measure(sb, renderer, ref bodyWorstRatio, ref garmentWorstRatio);
            }

            sb.AppendLine();
            sb.AppendLine("SUMMARY");
            sb.AppendLine("  renderers=" + (renderers != null ? renderers.Length : 0) + " vertices=" + totalVerts);
            sb.AppendLine("  worst edge-length ratio across BODY submeshes    = " + bodyWorstRatio.ToString("F3"));
            sb.AppendLine("  worst edge-length ratio across non-body submeshes = " +
                          garmentWorstRatio.ToString("F3"));
            sb.AppendLine();
            sb.AppendLine("READ IT THIS WAY: a ratio near 1.000 means skinning preserved that triangle's size.");
            sb.AppendLine("A large ratio on a garment while the body stays near 1 means the garment's weights (or its");
            sb.AppendLine("bind poses) are wrong for this skeleton - not that the avatar is posed oddly.");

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

    /// <summary>Measures one renderer; returns its vertex count and updates the two worst-ratio trackers.</summary>
    private static int Measure(
        StringBuilder sb, SkinnedMeshRenderer renderer, ref float bodyWorstRatio, ref float garmentWorstRatio)
    {
        var mesh = renderer.sharedMesh;
        var bindVerts = mesh.vertices;
        if (bindVerts == null || bindVerts.Length == 0)
            return 0;

        var baked = new Mesh();
        var posedVerts = Array.Empty<Vector3>();
        try
        {
            renderer.BakeMesh(baked);

            // BakeMesh returns positions in the RENDERER's local space, and sharedMesh.vertices are in the same
            // space, so the two are directly comparable with no transform applied. This is the whole reason the
            // comparison is trustworthy.
            posedVerts = baked.vertices;
        }
        finally
        {
            Object.DestroyImmediate(baked);
        }

        if (posedVerts.Length != bindVerts.Length)
        {
            sb.AppendLine("renderer '" + renderer.name + "': bake vertex count " + posedVerts.Length +
                          " != bind " + bindVerts.Length + " - skipped");
            return 0;
        }

        sb.AppendLine("renderer '" + renderer.name + "' verts=" + bindVerts.Length +
                      " bones=" + (renderer.bones != null ? renderer.bones.Length : 0));

        var posedBounds = Bounds(posedVerts);
        var bindBounds = Bounds(bindVerts);

        var bonesPerVertex = mesh.GetBonesPerVertex();
        var allWeights = mesh.GetAllBoneWeights();
        var boneNames = BoneNames(renderer);

        for (var s = 0; s < mesh.subMeshCount; s++)
        {
            var triangles = mesh.GetTriangles(s);
            if (triangles == null || triangles.Length < 3)
                continue;

            var materialName = "?";
            var materials = renderer.sharedMaterials;
            if (materials != null && s < materials.Length && materials[s] != null)
                materialName = materials[s].name;

            var isBody = materialName.IndexOf("Body", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         materialName.IndexOf("Skin", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         materialName.IndexOf("Male", StringComparison.OrdinalIgnoreCase) >= 0;

            // EDGE-LENGTH RATIO is the distortion signal. Computed per triangle over its three edges, using the
            // longest edge so one badly stretched corner cannot hide behind two intact ones.
            var worstRatio = 1f;
            var worstVertex = -1;
            var over2 = 0;
            var over5 = 0;

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var a = triangles[t];
                var b = triangles[t + 1];
                var c = triangles[t + 2];

                var ratio = LongestEdgeRatio(a, b, c, bindVerts, posedVerts);
                if (ratio > worstRatio)
                {
                    worstRatio = ratio;
                    worstVertex = a;
                }

                if (ratio > 2f) over2++;
                if (ratio > 5f) over5++;
            }

            var moved = 0f;
            var min = int.MaxValue;
            var max = -1;
            for (var t = 0; t < triangles.Length; t++)
            {
                var v = triangles[t];
                var d = (posedVerts[v] - bindVerts[v]).magnitude;
                if (d > moved) moved = d;
                if (v < min) min = v;
                if (v > max) max = v;
            }

            if (isBody)
            {
                if (worstRatio > bodyWorstRatio) bodyWorstRatio = worstRatio;
            }
            else if (worstRatio > garmentWorstRatio)
            {
                garmentWorstRatio = worstRatio;
            }

            sb.AppendLine("  submesh " + s + " '" + materialName + "' tris=" + (triangles.Length / 3) +
                          (isBody ? "  [BODY]" : ""));
            sb.AppendLine("    undeformed (bind) bounds centre=" + Format(bindBounds.center) +
                          " size=" + Format(bindBounds.size));
            sb.AppendLine("    posed          bounds centre=" + Format(posedBounds.center) +
                          " size=" + Format(posedBounds.size));
            sb.AppendLine("    max vertex displacement=" + moved.ToString("F3") + " m");
            sb.AppendLine("    worst edge-length ratio=" + worstRatio.ToString("F3") +
                          "   triangles over 2x=" + over2 + "  over 5x=" + over5);

            if (worstRatio > 1.5f && worstVertex >= 0)
                sb.AppendLine("    worst vertex " + worstVertex + " dominant bone: " +
                              DominantBone(worstVertex, bonesPerVertex, allWeights, boneNames));

            if (over2 > 0)
                sb.AppendLine("    worst 5 vertices by stretch: " + WorstFive(
                    triangles, bindVerts, posedVerts, bonesPerVertex, allWeights, boneNames));
        }

        return bindVerts.Length;
    }

    private static float LongestEdgeRatio(
        int a, int b, int c, Vector3[] bind, Vector3[] posed)
    {
        var bindLongest = Mathf.Max(
            Vector3.Distance(bind[a], bind[b]),
            Mathf.Max(Vector3.Distance(bind[b], bind[c]), Vector3.Distance(bind[c], bind[a])));

        // A degenerate triangle in the BIND mesh has no meaningful ratio; skip it rather than divide by ~0.
        if (bindLongest < 1e-6f)
            return 1f;

        var posedLongest = Mathf.Max(
            Vector3.Distance(posed[a], posed[b]),
            Mathf.Max(Vector3.Distance(posed[b], posed[c]), Vector3.Distance(posed[c], posed[a])));

        return posedLongest / bindLongest;
    }

    private static string WorstFive(
        int[] triangles, Vector3[] bind, Vector3[] posed,
        NativeArray<byte> bonesPerVertex, NativeArray<BoneWeight1> allWeights, string[] boneNames)
    {
        var seen = new HashSet<int>();
        var scored = new List<(float ratio, int vertex)>();

        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            var a = triangles[t];
            var b = triangles[t + 1];
            var c = triangles[t + 2];
            var ratio = LongestEdgeRatio(a, b, c, bind, posed);
            if (ratio <= 2f)
                continue;

            for (var i = 0; i < 3; i++)
            {
                var v = triangles[t + i];
                if (seen.Add(v))
                    scored.Add((ratio, v));
            }
        }

        scored.Sort((x, y) => y.ratio.CompareTo(x.ratio));

        var sb = new StringBuilder();
        var count = Mathf.Min(5, scored.Count);
        for (var i = 0; i < count; i++)
        {
            if (i > 0) sb.Append("; ");
            sb.Append('v').Append(scored[i].vertex)
                .Append('=').Append(scored[i].ratio.ToString("F1")).Append('x')
                .Append('(').Append(DominantBone(scored[i].vertex, bonesPerVertex, allWeights, boneNames))
                .Append(')');
        }

        return sb.ToString();
    }

    /// <summary>Walks the per-vertex weight runs to find this vertex's heaviest bone.</summary>
    private static string DominantBone(
        int vertex, NativeArray<byte> bonesPerVertex, NativeArray<BoneWeight1> allWeights, string[] boneNames)
    {
        if (!bonesPerVertex.IsCreated || !allWeights.IsCreated || vertex >= bonesPerVertex.Length)
            return "(no weights)";

        var offset = 0;
        for (var v = 0; v < vertex; v++)
            offset += bonesPerVertex[v];

        var count = bonesPerVertex[vertex];
        var best = -1;
        var bestWeight = 0f;

        for (var i = 0; i < count; i++)
        {
            var index = offset + i;
            if (index >= allWeights.Length)
                break;

            var weight = allWeights[index].weight;
            if (weight <= bestWeight)
                continue;

            bestWeight = weight;
            best = allWeights[index].boneIndex;
        }

        if (best < 0 || best >= boneNames.Length)
            return "(bone " + best + " out of range)";

        return boneNames[best] + " w=" + bestWeight.ToString("F2");
    }

    private static string[] BoneNames(SkinnedMeshRenderer renderer)
    {
        var bones = renderer.bones;
        var names = new string[bones != null ? bones.Length : 0];
        for (var i = 0; i < names.Length; i++)
            names[i] = bones[i] != null ? bones[i].name : "(null)";

        return names;
    }

    private static Bounds Bounds(Vector3[] vertices)
    {
        var bounds = new Bounds(vertices[0], Vector3.zero);
        for (var i = 1; i < vertices.Length; i++)
            bounds.Encapsulate(vertices[i]);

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
