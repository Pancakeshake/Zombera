// ProbeBoneIndexMapping.cs
// TESTS THE ONE MECHANICAL BUG THAT WOULD EXPLAIN EVERY CONTRADICTION AT ONCE.
//
// The contradiction: in Blender the shirt is correct, every offline check of the slot passes, and yet worn on the
// body it tears 13.8x - with chest vertices weighted 56% to RightArmAdjust while the body skin 2 cm away is
// weighted to Spine1Adjust. Weights that look plausible in every aggregate check but point at the WRONG BONES
// would produce exactly that, and would also leave Blender untouched, because Blender resolves weights by vertex
// GROUP NAME, never by index.
//
// THE MECHANISM. A Unity mesh stores skin weights as INDICES into SkinnedMeshRenderer.bones. UMA's SlotDataAsset
// stores them as indices into `boneNameHashes`, which is a DIFFERENT list in a DIFFERENT order (it is built from
// umaBones and is hash-sorted). If the index list is ever sorted or rebuilt without remapping the weights, every
// weight silently attaches to a different bone. Nothing overflows, nothing is unweighted, every count check
// passes, and the garment deforms wrongly - which is what we see.
//
// The test is direct: resolve the same vertex's dominant weight through BOTH lists, to a bone NAME, and compare
// names. Bone names are the ground truth; indices are exactly what might have been permuted.
//
// Runs as an EditorJobQueue job (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class ProbeBoneIndexMapping
{
    private const string JobName = "probe-bone-index-mapping";
    private const string ReportRelative = "artifacts/uma-fit/bone-index-mapping.txt";

    private const string SlotPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_slot.asset";
    private const string ModelPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/Model/Shirt_White.fbx";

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

        try
        {
            var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(SlotPath);
            if (slot == null || slot.meshData == null)
                return Fail(projectRoot, sb, "no SlotDataAsset at " + SlotPath);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var renderer = prefab != null ? prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            var fbxMesh = renderer != null ? renderer.sharedMesh : null;
            if (fbxMesh == null)
                return Fail(projectRoot, sb, "no skinned mesh at " + ModelPath);

            var data = slot.meshData;
            if (data.vertexCount != fbxMesh.vertexCount)
                sb.AppendLine("WARNING vertex counts differ: slot=" + data.vertexCount +
                              " fbx=" + fbxMesh.vertexCount + " - comparison is by index anyway");
            sb.AppendLine("slot=" + SlotPath);
            sb.AppendLine("fbx =" + ModelPath);
            sb.AppendLine();

            // --- the two name tables, printed so any permutation is visible by eye -----------------------
            var slotNames = SlotBoneNames(data, sb);
            var fbxNames = FbxBoneNames(renderer, sb);
            PrintTable(sb, "SLOT bone list (boneNameHashes order)", slotNames);
            PrintTable(sb, "FBX renderer.bones order", fbxNames);
            sb.AppendLine();

            // --- per-vertex comparison ------------------------------------------------------------------
            var fbxWeights = fbxMesh.GetAllBoneWeights();
            var fbxPerVertex = fbxMesh.GetBonesPerVertex();
            var slotWeights = data.ManagedBoneWeights;
            var slotPerVertex = data.ManagedBonesPerVertex;

            if (!fbxPerVertex.IsCreated || !fbxWeights.IsCreated)
                return Fail(projectRoot, sb, "FBX mesh carries no bone weights");
            if (slotWeights == null || slotPerVertex == null)
                return Fail(projectRoot, sb, "slot carries no managed bone weights");

            var verts = Mathf.Min(fbxPerVertex.Length, slotPerVertex.Length);
            var agree = 0;
            var disagree = 0;
            var pairs = new Dictionary<string, int>(StringComparer.Ordinal);
            var firstBad = new List<int>();

            for (var v = 0; v < verts; v++)
            {
                var fbxBone = DominantFbx(v, fbxPerVertex, fbxWeights);
                var slotBone = DominantSlot(v, slotPerVertex, slotWeights);

                var fbxName = fbxBone >= 0 && fbxBone < fbxNames.Length ? fbxNames[fbxBone] : "(none)";
                var slotName = slotBone >= 0 && slotBone < slotNames.Length ? slotNames[slotBone] : "(none)";

                if (string.Equals(fbxName, slotName, StringComparison.Ordinal))
                {
                    agree++;
                    continue;
                }

                disagree++;
                var key = "fbx " + fbxName + "  ->  slot " + slotName;
                pairs.TryGetValue(key, out var count);
                pairs[key] = count + 1;
                if (firstBad.Count < 12)
                    firstBad.Add(v);
            }

            sb.AppendLine("DOMINANT-BONE COMPARISON, per vertex");
            sb.AppendLine("  vertices compared = " + verts);
            sb.AppendLine("  agree    = " + agree);
            sb.AppendLine("  disagree = " + disagree + "  (" +
                          (verts > 0 ? (100f * disagree / verts).ToString("F1") : "0") + "%)");
            sb.AppendLine();

            if (disagree == 0)
            {
                sb.AppendLine("VERDICT: the indices resolve to the SAME bone names. The weight-index mapping is");
                sb.AppendLine("intact, so the garment's weights genuinely say what UMA applies. The tear is a real");
                sb.AppendLine("weighting problem in the source, not a permuted-index bug.");
            }
            else
            {
                sb.AppendLine("VERDICT: the indices resolve to DIFFERENT bone names. This is the permuted-index bug:");
                sb.AppendLine("the garment's weights are being applied to bones they were never authored against, which");
                sb.AppendLine("is invisible in Blender (which uses vertex-group NAMES) and invisible to every count check.");
                sb.AppendLine();
                sb.AppendLine("  first mismatching vertices: " + string.Join(", ", firstBad));
                sb.AppendLine("  top mappings:");
                var sorted = new List<KeyValuePair<string, int>>(pairs);
                sorted.Sort((x, y) => y.Value.CompareTo(x.Value));
                for (var i = 0; i < Mathf.Min(20, sorted.Count); i++)
                    sb.AppendLine("    " + sorted[i].Value + "x  " + sorted[i].Key);
            }

            Write(projectRoot, sb);
            return EditorJobResult.Success(disagree == 0
                ? "indices resolve to the same bone names (mapping intact)"
                : "MISMATCH: " + disagree + " of " + verts + " vertices resolve to different bone names");
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(projectRoot, sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
    }

    private static string[] SlotBoneNames(UMAMeshData data, StringBuilder sb)
    {
        // boneNameHashes is what the weights index into; umaBones supplies the readable names.
        var nameByHash = new Dictionary<int, string>();
        if (data.umaBones != null)
            for (var i = 0; i < data.umaBones.Length; i++)
            {
                var bone = data.umaBones[i];
                if (bone != null && !string.IsNullOrEmpty(bone.name))
                    nameByHash[bone.hash] = bone.name;
            }

        var hashes = data.boneNameHashes;
        var names = new string[hashes != null ? hashes.Length : 0];
        for (var i = 0; i < names.Length; i++)
            names[i] = nameByHash.TryGetValue(hashes[i], out var name) ? name : ("hash " + hashes[i]);

        return names;
    }

    private static string[] FbxBoneNames(SkinnedMeshRenderer renderer, StringBuilder sb)
    {
        var bones = renderer.bones;
        var names = new string[bones != null ? bones.Length : 0];
        for (var i = 0; i < names.Length; i++)
            names[i] = bones[i] != null ? bones[i].name : "(null)";
        return names;
    }

    private static void PrintTable(StringBuilder sb, string title, string[] names)
    {
        sb.AppendLine(title + "  (count=" + names.Length + ")");
        for (var i = 0; i < names.Length; i++)
            sb.AppendLine("  [" + i.ToString().PadLeft(3) + "] " + names[i]);
        sb.AppendLine();
    }

    private static int DominantFbx(
        int vertex, NativeArray<byte> perVertex, NativeArray<BoneWeight1> weights)
    {
        if (vertex >= perVertex.Length) return -1;
        var offset = 0;
        for (var v = 0; v < vertex; v++) offset += perVertex[v];
        var count = perVertex[vertex];
        var best = -1;
        var bestWeight = 0f;
        for (var i = 0; i < count && offset + i < weights.Length; i++)
        {
            var w = weights[offset + i];
            if (w.weight <= bestWeight) continue;
            bestWeight = w.weight;
            best = w.boneIndex;
        }

        return best;
    }

    private static int DominantSlot(int vertex, byte[] perVertex, BoneWeight1[] weights)
    {
        if (vertex >= perVertex.Length) return -1;
        var offset = 0;
        for (var v = 0; v < vertex; v++) offset += perVertex[v];
        var count = perVertex[vertex];
        var best = -1;
        var bestWeight = 0f;
        for (var i = 0; i < count && offset + i < weights.Length; i++)
        {
            var w = weights[offset + i];
            if (w.weight <= bestWeight) continue;
            bestWeight = w.weight;
            best = w.boneIndex;
        }

        return best;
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
