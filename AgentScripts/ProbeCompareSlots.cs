// ProbeCompareSlots.cs
// Diffs the KNOWN-GOOD T-Shirt slot against the exploding Shirt_White slot, as assets.
//
// WHY. The worn comparison left exactly one usable discriminator: T-Shirt deforms 4.4x less (3.13 vs 13.85 worst
// ratio, 4 vs 493 triangles over 2x). Everything structural was identical - same bind space, same bounds, four
// influences, the same shoulder+arm+spine blend at the worst vertex. So the difference is in the slot DATA, and
// T-Shirt is a reference that says what correct data looks like for a chest garment.
//
// WHAT IS DIFFED, each item chosen because it can actually break skinning:
//   * bone list      - a garment may only follow bones that exist on the race; extra ones (a jaw bone, a glute)
//                      attach torso geometry to bones that move for unrelated reasons.
//   * umaBones       - the slot's own copy of the skeleton. Its local TRS and parent hashes are what UMA merges,
//                      so a disagreement here changes where the garment's bones sit relative to the body's.
//   * bindPoses      - the frame each slot's vertices are attached through.
//   * mesh topology  - vertex/triangle counts, and how many vertices carry more than four influences.
//
// Runs as an EditorJobQueue job (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;

public static class ProbeCompareSlots
{
    private const string JobName = "probe-compare-slots";
    private const string ReportRelative = "artifacts/uma-fit/compare-slots.txt";

    private const string GoodSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/T-Shirt/UMA_T-shirt/T-shirt_slot.asset";
    private const string BadSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_slot.asset";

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
            var good = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(GoodSlot);
            var bad = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(BadSlot);
            if (good == null || good.meshData == null) return Fail(projectRoot, sb, "no slot at " + GoodSlot);
            if (bad == null || bad.meshData == null) return Fail(projectRoot, sb, "no slot at " + BadSlot);

            Summarise(sb, "T-Shirt (WORKS)", good);
            sb.AppendLine();
            Summarise(sb, "Shirt_White (EXPLODES)", bad);
            sb.AppendLine();

            var goodBones = SlotBones(good.meshData);
            var badBones = SlotBones(bad.meshData);

            sb.AppendLine("=== BONE LISTS ===");
            sb.AppendLine("T-Shirt     (" + goodBones.Count + "): " + string.Join(", ", Sorted(goodBones)));
            sb.AppendLine("Shirt_White (" + badBones.Count + "): " + string.Join(", ", Sorted(badBones)));
            sb.AppendLine();

            var onlyBad = new List<string>();
            foreach (var name in badBones)
                if (!goodBones.Contains(name)) onlyBad.Add(name);

            var onlyGood = new List<string>();
            foreach (var name in goodBones)
                if (!badBones.Contains(name)) onlyGood.Add(name);

            sb.AppendLine("bones ONLY on Shirt_White (" + onlyBad.Count + "): " +
                          (onlyBad.Count > 0 ? string.Join(", ", Sorted(onlyBad)) : "(none)"));
            sb.AppendLine("bones ONLY on T-Shirt     (" + onlyGood.Count + "): " +
                          (onlyGood.Count > 0 ? string.Join(", ", Sorted(onlyGood)) : "(none)"));
            sb.AppendLine();

            DiffUmaaBones(sb, good.meshData, bad.meshData);
            sb.AppendLine();
            DiffBindPoses(sb, good.meshData, bad.meshData);

            Write(projectRoot, sb);
            return EditorJobResult.Success(sb.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(projectRoot, sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
    }

    private static void Summarise(StringBuilder sb, string title, SlotDataAsset slot)
    {
        var data = slot.meshData;
        sb.AppendLine("=== " + title + " ===");
        sb.AppendLine("  slotName=" + slot.slotName + "  asset=" + slot.name);
        sb.AppendLine("  verts=" + data.vertexCount + "  subMeshCount=" + data.subMeshCount);
        sb.AppendLine("  boneNameHashes=" + (data.boneNameHashes != null ? data.boneNameHashes.Length : -1) +
                      "  bindPoses=" + (data.bindPoses != null ? data.bindPoses.Length : -1) +
                      "  umaBones=" + (data.umaBones != null ? data.umaBones.Length : -1));

        var perVertex = data.ManagedBonesPerVertex;
        var weights = data.ManagedBoneWeights;
        if (perVertex != null)
        {
            var maxInfluences = 0;
            var histogram = new Dictionary<int, int>();
            for (var i = 0; i < perVertex.Length; i++)
            {
                var count = perVertex[i];
                if (count > maxInfluences) maxInfluences = count;
                histogram.TryGetValue(count, out var seen);
                histogram[count] = seen + 1;
            }

            sb.AppendLine("  max influences=" + maxInfluences + "  weightEntries=" +
                          (weights != null ? weights.Length : -1));

            var keys = new List<int>(histogram.Keys);
            keys.Sort();
            var parts = new List<string>();
            for (var i = 0; i < keys.Count; i++) parts.Add(keys[i] + "infl=" + histogram[keys[i]]);
            sb.AppendLine("  influence histogram: " + string.Join("  ", parts));
        }

        var bounds = MeshBounds(data);
        sb.AppendLine("  vertex bounds centre=" + Format(bounds.center) + " size=" + Format(bounds.size));
    }

    private static void DiffUmaaBones(StringBuilder sb, UMAMeshData good, UMAMeshData bad)
    {
        sb.AppendLine("=== umaBones: local position, Shirt_White vs T-Shirt (shared bone names) ===");
        var goodMap = BoneMap(good);
        var badMap = BoneMap(bad);

        var worst = 0f;
        var worstName = "";
        var compared = 0;
        var details = new List<string>();

        foreach (var pair in badMap)
        {
            if (!goodMap.TryGetValue(pair.Key, out var other)) continue;
            compared++;

            var delta = (pair.Value.position - other.position).magnitude;
            if (delta > worst)
            {
                worst = delta;
                worstName = pair.Key;
            }

            if (delta > 0.01f)
                details.Add(pair.Key + " " + delta.ToString("F3") + " m");
        }

        sb.AppendLine("  compared=" + compared + "  worst local-position delta=" + worst.ToString("F4") + " m" +
                      (worstName.Length > 0 ? " (" + worstName + ")" : ""));

        if (details.Count > 0)
        {
            details.Sort();
            sb.AppendLine("  bones differing by more than 1 cm (" + details.Count + "):");
            for (var i = 0; i < Mathf.Min(25, details.Count); i++) sb.AppendLine("    " + details[i]);
        }
    }

    private static void DiffBindPoses(StringBuilder sb, UMAMeshData good, UMAMeshData bad)
    {
        sb.AppendLine("=== bindPoses: max element delta, by shared bone name ===");
        var goodMap = BindMap(good);
        var badMap = BindMap(bad);

        var worst = 0f;
        var worstName = "";
        var compared = 0;

        foreach (var pair in badMap)
        {
            if (!goodMap.TryGetValue(pair.Key, out var other)) continue;
            compared++;

            var delta = MaxElementDelta(pair.Value, other);
            if (delta <= worst) continue;
            worst = delta;
            worstName = pair.Key;
        }

        sb.AppendLine("  compared=" + compared + "  worst element delta=" + worst.ToString("F6") +
                      (worstName.Length > 0 ? " (" + worstName + ")" : ""));
    }

    private static float MaxElementDelta(Matrix4x4 a, Matrix4x4 b)
    {
        var worst = 0f;
        for (var c = 0; c < 4; c++)
        for (var r = 0; r < 4; r++)
        {
            var delta = Mathf.Abs(a[r, c] - b[r, c]);
            if (delta > worst) worst = delta;
        }

        return worst;
    }

    private static Dictionary<string, UMATransform> BoneMap(UMAMeshData data)
    {
        var map = new Dictionary<string, UMATransform>(StringComparer.Ordinal);
        if (data.umaBones == null) return map;

        for (var i = 0; i < data.umaBones.Length; i++)
        {
            var bone = data.umaBones[i];
            if (bone != null && !string.IsNullOrEmpty(bone.name)) map[bone.name] = bone;
        }

        return map;
    }

    private static Dictionary<string, Matrix4x4> BindMap(UMAMeshData data)
    {
        var map = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
        if (data.boneNameHashes == null || data.bindPoses == null) return map;

        var nameByHash = new Dictionary<int, string>();
        if (data.umaBones != null)
            for (var i = 0; i < data.umaBones.Length; i++)
            {
                var bone = data.umaBones[i];
                if (bone != null && !string.IsNullOrEmpty(bone.name)) nameByHash[bone.hash] = bone.name;
            }

        for (var i = 0; i < data.boneNameHashes.Length && i < data.bindPoses.Length; i++)
            if (nameByHash.TryGetValue(data.boneNameHashes[i], out var name))
                map[name] = data.bindPoses[i];

        return map;
    }

    private static HashSet<string> SlotBones(UMAMeshData data)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (data.umaBones == null) return set;

        for (var i = 0; i < data.umaBones.Length; i++)
        {
            var bone = data.umaBones[i];
            if (bone != null && !string.IsNullOrEmpty(bone.name)) set.Add(bone.name);
        }

        return set;
    }

    private static List<string> Sorted(HashSet<string> set)
    {
        var list = new List<string>(set);
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    private static List<string> Sorted(List<string> list)
    {
        var copy = new List<string>(list);
        copy.Sort(StringComparer.Ordinal);
        return copy;
    }

    private static Bounds MeshBounds(UMAMeshData data)
    {
        if (data.vertices == null || data.vertices.Length == 0) return new Bounds();

        var bounds = new Bounds(data.vertices[0], Vector3.zero);
        for (var i = 1; i < data.vertices.Length; i++) bounds.Encapsulate(data.vertices[i]);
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
