// CompareHoodieSlots.cs
// Compare the produced MaleHoodie_RT slot's MESH DATA against UMA's stock MaleHoodie slot, field by field.
//
// WHY THIS COMPARISON. AlignBindPosesStage discards both the garment's bind poses and its `umaBones` rest
// transforms and substitutes the race's, so a garment renders exactly at its AUTHORED vertex positions. That
// makes the vertices the only thing that can still be wrong - and the produced hoodie renders with its sleeves
// out while the body's arms hang down. Two slots for the same actual hoodie should have near-identical vertices;
// measuring that either convicts the export or clears it.
//
// Read-only: loads assets, writes nothing.
//
// Run:
//   unity command run_script --file AgentScripts/CompareHoodieSlots.cs --entry CompareHoodieSlots.Run --project-path A:\Zombera

using System.Globalization;
using System.Linq;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class CompareHoodieSlots
{
    private const string MineSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_RT/UMA_MaleHoodie_RT/MaleHoodie_RT_slot.asset";

    private const string StockFolder = "Assets/UMA/Content/Contrib/MaleHoodie";

    private static readonly string[] ArmBones =
    {
        "LeftShoulder", "LeftArm", "LeftArmAdjust", "LeftForeArm", "LeftForeArmAdjust", "LeftHand",
        "RightShoulder", "RightArm", "RightArmAdjust", "RightForeArm", "RightForeArmAdjust", "RightHand"
    };

    public static string Run()
    {
        var report = new StringBuilder();

        var mine = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(MineSlot);
        report.AppendLine("mine  : " + (mine != null ? Describe(mine) : "MISSING " + MineSlot));

        var stocks = AssetDatabase.FindAssets("t:SlotDataAsset", new[] { StockFolder })
            .Select(AssetDatabase.GUIDToAssetPath)
            .OrderBy(p => p)
            .ToArray();

        SlotDataAsset stock = null;
        foreach (var path in stocks)
        {
            var candidate = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
            report.AppendLine("stock : " + path + " -> " + (candidate != null ? Describe(candidate) : "unreadable"));
            if (stock == null && candidate != null)
            {
                stock = candidate;
            }
        }

        if (mine == null || stock == null || mine.meshData == null || stock.meshData == null)
        {
            return report.AppendLine("cannot compare (missing slot or meshData)").ToString();
        }

        var a = mine.meshData;
        var b = stock.meshData;
        report.AppendLine();
        report.AppendLine("--- geometry ---");
        report.AppendLine("vertices: mine=" + a.vertices.Length + " stock=" + b.vertices.Length);

        ReportRegion(report, "mine ", a.vertices);
        ReportRegion(report, "stock", b.vertices);

        if (a.vertices.Length == b.vertices.Length)
        {
            var distances = new float[a.vertices.Length];
            for (var i = 0; i < a.vertices.Length; i++)
            {
                distances[i] = Vector3.Distance(a.vertices[i], b.vertices[i]);
            }

            System.Array.Sort(distances);
            report.AppendLine("vertex-to-vertex (same order): median=" +
                              distances[distances.Length / 2].ToString("F5") +
                              " p90=" + distances[(int)(distances.Length * 0.9)].ToString("F5") +
                              " max=" + distances[distances.Length - 1].ToString("F5"));
        }
        else
        {
            report.AppendLine("vertex counts differ, so per-index comparison is meaningless - compare regions.");
        }

        report.AppendLine();
        report.AppendLine("--- arm bones in the slot's umaBones (local rest transforms) ---");
        foreach (var name in ArmBones)
        {
            report.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,-20} mine={1,-34} stock={2}",
                name, BoneText(a, name), BoneText(b, name)));
        }

        report.AppendLine();
        report.AppendLine("mine  boneNameHashes=" + (a.boneNameHashes != null ? a.boneNameHashes.Length : -1)
                          + " bindPoses=" + (a.bindPoses != null ? a.bindPoses.Length : -1)
                          + " umaBones=" + (a.umaBones != null ? a.umaBones.Length : -1));
        report.AppendLine("stock boneNameHashes=" + (b.boneNameHashes != null ? b.boneNameHashes.Length : -1)
                          + " bindPoses=" + (b.bindPoses != null ? b.bindPoses.Length : -1)
                          + " umaBones=" + (b.umaBones != null ? b.umaBones.Length : -1));

        report.AppendLine();
        report.AppendLine("--- WEIGHTS: UMA applies ManagedBoneWeights + ManagedBonesPerVertex ---");
        ReportWeights(report, "mine ", a);
        ReportWeights(report, "stock", b);

        report.AppendLine();
        report.AppendLine("--- meshData.bones: if non-null UMA binds the renderer to THESE, not the skeleton ---");
        ReportTransformArray(report, "mine ", a.bones, "Assets/01_Game");
        ReportTransformArray(report, "stock", b.bones, "Assets/01_Game");

        report.AppendLine();
        report.AppendLine("--- shape: nearest-neighbour from each of MY vertices to the stock vertex set ---");
        var sizes = NearestNeighbour(a.vertices, b.vertices);
        report.AppendLine("nearest-neighbour distance: median=" + sizes[0].ToString("F5")
                          + " p90=" + sizes[1].ToString("F5")
                          + " p99=" + sizes[2].ToString("F5")
                          + " max=" + sizes[3].ToString("F5"));
        report.AppendLine("  (a few mm means the two slots hold the SAME SHAPE; a large value means the"
                          + " exported mesh is posed or placed differently)");

        report.AppendLine();
        report.AppendLine("--- ORIENTATION SWEEP: apply each axis-sign transform to MY vertices, then measure ---");
        report.AppendLine("  (determinant +1 = rotation, -1 = mirror; the smallest median is the orientation"
                          + " UMA expects)");
        var best = float.MaxValue;
        var bestLabel = "none";
        foreach (var sx in new[] { 1f, -1f })
        {
            foreach (var sy in new[] { 1f, -1f })
            {
                foreach (var sz in new[] { 1f, -1f })
                {
                    var probe = new Vector3[a.vertices.Length];
                    for (var i = 0; i < probe.Length; i++)
                    {
                        var v = a.vertices[i];
                        probe[i] = new Vector3(v.x * sx, v.y * sy, v.z * sz);
                    }

                    var result = NearestNeighbour(probe, b.vertices);
                    var determinant = sx * sy * sz;
                    var label = "(" + sx.ToString("+0;-0") + "," + sy.ToString("+0;-0") + ","
                                + sz.ToString("+0;-0") + ") det=" + determinant.ToString("+0;-0");
                    var marker = result[0] < best ? "  <-- best so far" : string.Empty;
                    if (result[0] < best)
                    {
                        best = result[0];
                        bestLabel = label;
                    }

                    report.AppendLine("  " + label.PadRight(20) + " median=" + result[0].ToString("F5")
                                      + " p90=" + result[1].ToString("F5")
                                      + " max=" + result[3].ToString("F5") + marker);
                }
            }
        }

        report.AppendLine("  BEST: " + bestLabel + " median " + best.ToString("F5"));

        // Residual offset after the winning orientation: if the round trip left a systematic translation, this
        // says how big it is and on which axis, which is the difference between "sampling noise" and "the
        // garment is a centimetre inside the body and the skin pokes through".
        var bestSigns = new Vector3[3];
        report.AppendLine("  residual offset for the best orientation (stock nearest - mine):");
        foreach (var pair in new[]
                 {
                     new { Sx = 1f, Sy = -1f, Sz = 1f }, new { Sx = -1f, Sy = -1f, Sz = 1f },
                     new { Sx = 1f, Sy = 1f, Sz = 1f }
                 })
        {
            var sum = Vector3.zero;
            var count = 0;
            for (var i = 0; i < a.vertices.Length; i++)
            {
                var v = new Vector3(a.vertices[i].x * pair.Sx, a.vertices[i].y * pair.Sy,
                    a.vertices[i].z * pair.Sz);
                var nearest = Vector3.zero;
                var nearestSq = float.MaxValue;
                for (var j = 0; j < b.vertices.Length; j++)
                {
                    var d = (b.vertices[j] - v).sqrMagnitude;
                    if (d < nearestSq)
                    {
                        nearestSq = d;
                        nearest = b.vertices[j];
                    }
                }

                sum += nearest - v;
                count++;
            }

            var mean = sum / Mathf.Max(1, count);
            report.AppendLine("    (" + pair.Sx.ToString("+0;-0") + "," + pair.Sy.ToString("+0;-0") + ","
                              + pair.Sz.ToString("+0;-0") + ") mean offset = ("
                              + mean.x.ToString("F4") + ", " + mean.y.ToString("F4") + ", "
                              + mean.z.ToString("F4") + ")");
            if (Mathf.Approximately(pair.Sx, -1f) && Mathf.Approximately(pair.Sy, -1f))
            {
                bestSigns = new[] { new Vector3(-1f, -1f, 1f) };
            }
        }

        report.AppendLine();
        report.AppendLine("--- boneNameHashes order: weights index into THIS order ---");
        var hashMismatches = 0;
        var firstMismatch = -1;
        var hashLength = Mathf.Min(a.boneNameHashes.Length, b.boneNameHashes.Length);
        for (var i = 0; i < hashLength; i++)
        {
            if (a.boneNameHashes[i] == b.boneNameHashes[i])
            {
                continue;
            }

            if (firstMismatch < 0)
            {
                firstMismatch = i;
            }

            hashMismatches++;
        }

        report.AppendLine("lengths mine=" + a.boneNameHashes.Length + " stock=" + b.boneNameHashes.Length
                          + " mismatched positions=" + hashMismatches
                          + (firstMismatch >= 0 ? " first at index " + firstMismatch : " (IDENTICAL ORDER)"));

        report.AppendLine();
        report.AppendLine("--- weight mass per BONE NAME (hash resolved), fraction of all influence weight ---");
        var knownBones = new[]
        {
            "Spine1Adjust", "LowerBackAdjust", "SpineAdjust", "RightShoulderAdjust", "LeftShoulderAdjust",
            "LeftArmAdjust", "LowerBackBelly", "RightArmAdjust", "RightGluteus", "LeftGluteus",
            "LeftForeArmAdjust", "RightForeArmAdjust", "RightTrapezius", "LeftTrapezius", "NeckAdjust",
            "RightUpLegAdjust", "LeftUpLegAdjust", "RightForeArmTwistAdjust", "LeftForeArmTwistAdjust",
            "HeadAdjust", "LeftOuterBreast", "RightOuterBreast", "RightHand", "LeftInnerBreast", "LeftHand",
            "RightInnerBreast", "MandibleAdjust", "RightHandFinger05_01", "LeftHandFinger05_01",
            "LeftLowMaxilarAdjust", "RightLowMaxilarAdjust"
        };

        var mineByName = MassByName(a, knownBones);
        var stockByName = MassByName(b, knownBones);
        foreach (var name in knownBones)
        {
            mineByName.TryGetValue(name, out var mineShare);
            stockByName.TryGetValue(name, out var stockShare);
            var flag = Mathf.Abs(mineShare - stockShare) > 0.04f ? "   <-- DIFFERS" : string.Empty;
            report.AppendLine("  " + name.PadRight(26) + " mine=" + mineShare.ToString("F3")
                              + " stock=" + stockShare.ToString("F3") + flag);
        }

        var mineUnmapped = 1f - mineByName.Values.Sum();
        var stockUnmapped = 1f - stockByName.Values.Sum();
        report.AppendLine("  <unmapped hash>            mine=" + mineUnmapped.ToString("F3")
                          + " stock=" + stockUnmapped.ToString("F3"));

        report.AppendLine();
        report.AppendLine("--- bindPoses per BONE NAME: the matrix UMA actually skins with ---");
        report.AppendLine("  (our AlignBindPosesStage REPLACES these with UmaRaceSkeleton's values, so a large"
                          + " delta here means the stage is overwriting good data)");
        foreach (var name in knownBones)
        {
            var minePose = BindPoseFor(a, name);
            var stockPose = BindPoseFor(b, name);
            if (minePose == null || stockPose == null)
            {
                report.AppendLine("  " + name.PadRight(26) + " mine=" + (minePose == null ? "<none>" : "ok")
                                  + " stock=" + (stockPose == null ? "<none>" : "ok"));
                continue;
            }

            var delta = 0f;
            for (var r = 0; r < 4; r++)
            {
                for (var c = 0; c < 4; c++)
                {
                    delta = Mathf.Max(delta, Mathf.Abs(minePose.Value[r, c] - stockPose.Value[r, c]));
                }
            }

            var flag = delta > 1e-3f ? "   <-- DIFFERS" : string.Empty;
            report.AppendLine("  " + name.PadRight(26) + " maxElementDelta=" + delta.ToString("F6")
                              + " minePos=" + ((Vector3)minePose.Value.GetColumn(3)).ToString("F4")
                              + " stockPos=" + ((Vector3)stockPose.Value.GetColumn(3)).ToString("F4")
                              + flag);
        }

        return report.ToString();
    }

    private static Matrix4x4? BindPoseFor(UMAMeshData data, string name)
    {
        var hash = UMAUtils.StringToHash(name);
        for (var i = 0; i < data.boneNameHashes.Length; i++)
        {
            if (data.boneNameHashes[i] == hash && i < data.bindPoses.Length)
            {
                return data.bindPoses[i];
            }
        }

        return null;
    }

    /// <summary>
    ///     Resolve each slot's hash order to bone NAMES and total the influence weight per name. Comparing by
    ///     index is meaningless when the two slots order the same bones differently.
    /// </summary>
    private static System.Collections.Generic.Dictionary<string, float> MassByName(
        UMAMeshData data, string[] candidates)
    {
        var mass = WeightMassPerBone(data);
        var total = Mathf.Max(1e-6f, mass.Sum());
        var byHash = new System.Collections.Generic.Dictionary<int, string>();
        foreach (var name in candidates)
        {
            byHash[UMAUtils.StringToHash(name)] = name;
        }

        var result = new System.Collections.Generic.Dictionary<string, float>();
        for (var i = 0; i < data.boneNameHashes.Length && i < mass.Length; i++)
        {
            if (!byHash.TryGetValue(data.boneNameHashes[i], out var name))
            {
                continue;
            }

            result.TryGetValue(name, out var existing);
            result[name] = existing + mass[i] / total;
        }

        return result;
    }

    private static string HashLabel(UMAMeshData data, int index)
    {
        return index < data.boneNameHashes.Length ? data.boneNameHashes[index].ToString() : "<none>";
    }

    private static float[] WeightMassPerBone(UMAMeshData data)
    {
        var count = data.boneNameHashes.Length;
        var mass = new float[count];
        if (data.ManagedBoneWeights == null || data.ManagedBonesPerVertex == null)
        {
            return mass;
        }

        var cursor = 0;
        for (var v = 0; v < data.ManagedBonesPerVertex.Length; v++)
        {
            var influences = data.ManagedBonesPerVertex[v];
            for (var k = 0; k < influences; k++)
            {
                var weight = data.ManagedBoneWeights[cursor + k];
                if (weight.boneIndex >= 0 && weight.boneIndex < count)
                {
                    mass[weight.boneIndex] += weight.weight;
                }
            }

            cursor += influences;
        }

        return mass;
    }

    private static float[] NearestNeighbour(Vector3[] mine, Vector3[] stock)
    {
        var distances = new float[mine.Length];
        for (var i = 0; i < mine.Length; i++)
        {
            var best = float.MaxValue;
            var point = mine[i];
            for (var j = 0; j < stock.Length; j++)
            {
                var dx = point.x - stock[j].x;
                var dy = point.y - stock[j].y;
                var dz = point.z - stock[j].z;
                var squared = dx * dx + dy * dy + dz * dz;
                if (squared < best)
                {
                    best = squared;
                }
            }

            distances[i] = Mathf.Sqrt(best);
        }

        System.Array.Sort(distances);
        return new[]
        {
            distances[distances.Length / 2],
            distances[(int)(distances.Length * 0.9)],
            distances[(int)(distances.Length * 0.99)],
            distances[distances.Length - 1]
        };
    }

    private static void ReportTransformArray(StringBuilder report, string label, Transform[] bones, string probe)
    {
        if (bones == null)
        {
            report.AppendLine(label + ": bones=null (UMA resolves them from the live skeleton - correct)");
            return;
        }

        var first = bones.Length > 0 && bones[0] != null
            ? AssetDatabase.GetAssetPath(bones[0]) + " :: " + bones[0].name
            : "<null entry>";
        report.AppendLine(label + ": bones=" + bones.Length + " NON-NULL, first=" + first);
    }

    /// <summary>
    ///     Three different weight stores exist on UMAMeshData and only one pair is honoured at build time, so
    ///     every one of them has to be counted rather than inferred from "the pipeline said it was weighted".
    /// </summary>
    private static void ReportWeights(StringBuilder report, string label, UMAMeshData data)
    {
        var legacy = data.boneWeights;
        var managed = data.ManagedBoneWeights;
        var perVertex = data.ManagedBonesPerVertex;

        var legacyNonZero = 0;
        if (legacy != null)
        {
            foreach (var weight in legacy)
            {
                if (weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3 > 1e-6f)
                {
                    legacyNonZero++;
                }
            }
        }

        var managedVertices = 0;
        if (perVertex != null)
        {
            foreach (var count in perVertex)
            {
                if (count > 0)
                {
                    managedVertices++;
                }
            }
        }

        var managedMaxIndex = -1;
        if (managed != null)
        {
            foreach (var weight in managed)
            {
                managedMaxIndex = Mathf.Max(managedMaxIndex, weight.boneIndex);
            }
        }

        report.AppendLine(label + ": boneWeights=" + (legacy != null ? legacy.Length : -1)
                          + " (nonzero " + legacyNonZero + ")"
                          + " | ManagedBoneWeights=" + (managed != null ? managed.Length : -1)
                          + " | ManagedBonesPerVertex=" + (perVertex != null ? perVertex.Length : -1)
                          + " (vertices>0 " + managedVertices + ")"
                          + " | max boneIndex=" + managedMaxIndex
                          + " | vertices=" + data.vertices.Length
                          + " | boneNameHashes=" + (data.boneNameHashes != null ? data.boneNameHashes.Length : -1));
    }

    private static string Describe(SlotDataAsset slot)
    {
        var data = slot.meshData;
        if (data == null)
        {
            return "meshData=null";
        }

        return "slotName=" + slot.slotName
               + " verts=" + data.vertices.Length
               + " umaBones=" + (data.umaBones != null ? data.umaBones.Length : -1)
               + " bindPoses=" + (data.bindPoses != null ? data.bindPoses.Length : -1)
               + " boneWeights=" + (data.boneWeights != null ? data.boneWeights.Length : -1);
    }

    /// <summary>
    ///     The sleeve question in one number: how many vertices sit far out along X, and how far.
    /// </summary>
    private static void ReportRegion(StringBuilder report, string label, Vector3[] vertices)
    {
        if (vertices == null || vertices.Length == 0)
        {
            report.AppendLine(label + ": no vertices");
            return;
        }

        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        var wide = 0;
        var armHeight = 0;
        foreach (var v in vertices)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
            if (Mathf.Abs(v.x) > 0.35f)
            {
                wide++;
            }

            if (v.y > 1.35f && Mathf.Abs(v.x) > 0.45f)
            {
                armHeight++;
            }
        }

        report.AppendLine(string.Format(CultureInfo.InvariantCulture,
            "{0}: min=({1:F4},{2:F4},{3:F4}) max=({4:F4},{5:F4},{6:F4}) size=({7:F4},{8:F4},{9:F4})"
            + " |x|>0.35 -> {10} |x|>0.45 && y>1.35 -> {11}",
            label, min.x, min.y, min.z, max.x, max.y, max.z,
            max.x - min.x, max.y - min.y, max.z - min.z, wide, armHeight));
    }

    private static string BoneText(UMAMeshData data, string name)
    {
        if (data.umaBones == null)
        {
            return "<no umaBones>";
        }

        foreach (var bone in data.umaBones)
        {
            if (bone != null && bone.name == name)
            {
                var p = bone.position;
                return string.Format(CultureInfo.InvariantCulture, "({0:F4},{1:F4},{2:F4})", p.x, p.y, p.z);
            }
        }

        return "<absent>";
    }
}
