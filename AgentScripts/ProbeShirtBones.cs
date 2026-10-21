// ProbeShirtBones.cs
// Prints the BONE NAMES the Shirt_White slot is actually weighted to, and classifies each as a UMA `*Adjust`
// bone or a structural one, against the body's own weighted vocabulary.
//
// WHY THIS IS THE SUSPECT. The garment mesh is measurably in the right space (bounds centre z=1.358, chest
// height; median clearance 3 cm), the export reports 4794/4794 weighted and normalised, and the pipeline reports
// 21 bones with unknownBone=0 and no duplicate bones. So the remaining difference between garment and body is
// WHICH bones they use: UMA's body skin is weighted to the `*Adjust` family, and those carry large rotations
// relative to their structural parents (measured LeftArmAdjust = 27.53 degrees). A garment weighted to
// `LeftArm` rather than `LeftArmAdjust` never receives that adjustment, and the error would concentrate at the
// shoulders - which is exactly where the spikes are.
//
// Writes artifacts/uma-fit/shirt-bones.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ProbeShirtBones
{
    private const string OutFile = "artifacts/uma-fit/shirt-bones.txt";
    private const string Race = "HumanMale";

    private static readonly string[] Slots =
    {
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_slot.asset",
        "Assets/01_Game/03_Characters/Clothing/Helmet/Camo_Hat/UMA_Camo_Hat/Camo_Hat_slot.asset",
        "Assets/01_Game/03_Characters/Clothing/Shoulders/Backpack/UMA_Backpack/Backpack_slot.asset"
    };

    public static string Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var summary = "unknown";

        try
        {
            if (!UmaRaceBonePose.TryLoad(Race, out var pose, out var poseReason))
            {
                sb.AppendLine("FAILED pose: " + poseReason);
                Write(projectRoot, sb);
                return "pose FAILED: " + poseReason;
            }

            if (!UmaBodyReference.TryLoad(Race, out var body, out var bodyReason))
            {
                sb.AppendLine("FAILED body: " + bodyReason);
                Write(projectRoot, sb);
                return "body FAILED: " + bodyReason;
            }

            sb.AppendLine("race=" + Race + " pose bones=" + pose.BoneCount +
                          " body weighted bones=" + body.WeightedBoneHashes.Count);

            for (var s = 0; s < Slots.Length; s++)
            {
                var path = Slots[s];
                var name = Path.GetFileNameWithoutExtension(path);
                sb.AppendLine();
                sb.AppendLine("=== " + name + " ===");

                var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
                if (slot == null || slot.meshData == null)
                {
                    sb.AppendLine("  could not load SlotDataAsset at " + path);
                    continue;
                }

                var data = slot.meshData;
                var hashes = data.boneNameHashes;
                if (hashes == null || hashes.Length == 0)
                {
                    sb.AppendLine("  slot has no boneNameHashes");
                    continue;
                }

                var adjust = 0;
                var structural = 0;
                var unknown = 0;
                var onBody = 0;

                sb.AppendLine("  verts=" + data.vertexCount + " bones=" + hashes.Length +
                              " rootBone=" + data.RootBoneName);

                for (var i = 0; i < hashes.Length; i++)
                {
                    pose.TryGetName(hashes[i], out var boneName);
                    var isAdjust = boneName != null && boneName.EndsWith("Adjust", StringComparison.Ordinal);
                    var isOnBody = body.WeightedBoneHashes.Contains(hashes[i]);

                    if (boneName == null) unknown++;
                    else if (isAdjust) adjust++;
                    else structural++;
                    if (isOnBody) onBody++;

                    sb.AppendLine("    " + (i + 1).ToString().PadLeft(3) + "  " + (boneName ?? "(unknown hash)").PadRight(28) +
                                  (isAdjust ? "ADJUST " : "STRUCT ") +
                                  (isOnBody ? "on-body" : "NOT-ON-BODY"));
                }

                sb.AppendLine("  SUMMARY " + name + ": adjust=" + adjust + " structural=" + structural +
                              " unknown=" + unknown + " alsoOnBody=" + onBody + " of " + hashes.Length);

                // THE INDEX RANGE CHECK. `boneNameHashes` holds one entry per KEPT bone (21 here), but the
                // weights carry indices into whatever bone array they were authored against. If
                // CreateSlotData narrowed the bone list without remapping the weight indices, every index
                // past the end resolves to the wrong bone - which tears a garment between unrelated parts of
                // the skeleton instead of moving it rigidly. This prints the range so that is a fact, not a
                // guess.
                var managed = data.ManagedBoneWeights;
                if (managed != null && managed.Length > 0)
                {
                    var min = int.MaxValue;
                    var max = int.MinValue;
                    var outOfRange = 0;
                    var counted = 0;

                    for (var w = 0; w < managed.Length; w++)
                    {
                        var index = managed[w].boneIndex;
                        if (managed[w].weight <= 0f)
                            continue;

                        counted++;
                        if (index < min) min = index;
                        if (index > max) max = index;
                        if (index < 0 || index >= hashes.Length) outOfRange++;
                    }

                    sb.AppendLine("  WEIGHT INDICES: count=" + counted + " min=" + min + " max=" + max +
                                  " boneNameHashes.Length=" + hashes.Length);
                    sb.AppendLine("    out of range: " + outOfRange +
                                  (outOfRange > 0
                                      ? "   <-- BROKEN: weight indices do not match the kept bone list"
                                      : "   OK - every weight index addresses a kept bone"));
                }
                else
                {
                    sb.AppendLine("  WEIGHT INDICES: ManagedBoneWeights is null or empty");
                }

                var legacy = data.boneWeights;
                if (legacy != null && legacy.Length > 0)
                {
                    var legacyMax = int.MinValue;
                    for (var w = 0; w < legacy.Length; w++)
                    {
                        var bw = legacy[w];
                        if (bw.weight0 > 0f && bw.boneIndex0 > legacyMax) legacyMax = bw.boneIndex0;
                        if (bw.weight1 > 0f && bw.boneIndex1 > legacyMax) legacyMax = bw.boneIndex1;
                        if (bw.weight2 > 0f && bw.boneIndex2 > legacyMax) legacyMax = bw.boneIndex2;
                        if (bw.weight3 > 0f && bw.boneIndex3 > legacyMax) legacyMax = bw.boneIndex3;
                    }

                    sb.AppendLine("  LEGACY boneWeights maxIndex=" + legacyMax +
                                  (legacyMax >= hashes.Length ? "   <-- also out of range" : "   in range"));
                }

                if (structural > 0)
                {
                    sb.AppendLine("  ^ " + structural + " STRUCTURAL bone(s): these do NOT carry the *Adjust rotation, " +
                                  "so this garment and the body skin disagree wherever an adjust bone has rotation.");
                }
            }

            summary = "wrote bone classification for " + Slots.Length + " slot(s)";
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            summary = "EXCEPTION: " + ex.GetType().Name + ": " + ex.Message;
        }

        Write(projectRoot, sb);
        return summary + " -> wrote " + OutFile;
    }

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, OutFile.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
