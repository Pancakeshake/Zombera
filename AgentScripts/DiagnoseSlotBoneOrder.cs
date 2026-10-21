// DiagnoseSlotBoneOrder.cs
// Determine WHICH bone order the produced slot's weight indices are in, by measuring instead of reading.
//
// WHY. CreateSlotData reduces the garment's bone list (52 bones -> 31 used) through four helpers that each
// look self-consistent on inspection: CompileUsedBonesDictionary builds old->new, BuildNewReduceBonesMesh
// remaps the mesh's BoneWeight1 indices, BuildNewReducedBonesList rebuilds `smr.bones`, and
// ComputeBoneNameHashes walks the passed array in order. Yet the produced slot's weights came out CROSSED
// left-to-right - on the merged avatar mesh LeftArmAdjust covered authored x -0.448..+0.436 where UMA's own
// stock MaleHoodie separates cleanly at +0.200..+0.447 - and re-indexing them by bone NAME fixed it.
//
// That can only happen if the weights and `boneNameHashes` end up in DIFFERENT orders. This script tests that
// directly: it reads the same weight array twice, once interpreting index k through the SLOT's hash order and
// once through the SOURCE model's bone order, and reports the authored-x span each bone covers. Whichever
// interpretation separates left from right is the order the weights are really in.
//
// Read-only.
//
// Run:
//   unity command run_script --file AgentScripts/DiagnoseSlotBoneOrder.cs --entry DiagnoseSlotBoneOrder.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class DiagnoseSlotBoneOrder
{
    private const string InboxFbx = "Assets/00_Inbox/Models/MaleHoodie_RT/MaleHoodie_RT.fbx";

    private const string SlotPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_RT/UMA_MaleHoodie_RT/MaleHoodie_RT_slot.asset";

    private static readonly string[] Probe =
    {
        "LeftArmAdjust", "RightArmAdjust", "LeftForeArmTwistAdjust", "RightForeArmTwistAdjust"
    };

    public static string Run()
    {
        var report = new StringBuilder();

        var model = AssetDatabase.LoadAssetAtPath<GameObject>(InboxFbx);
        var skin = model != null ? model.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
        if (skin == null)
        {
            return report.AppendLine("no SkinnedMeshRenderer in " + InboxFbx).ToString();
        }

        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(SlotPath);
        if (slot == null || slot.meshData == null)
        {
            return report.AppendLine("no slot at " + SlotPath).ToString();
        }

        var data = slot.meshData;
        var sourceBones = skin.bones;
        report.AppendLine("source bones=" + sourceBones.Length
                          + "  slot boneNameHashes=" + data.boneNameHashes.Length
                          + "  slot vertices=" + data.vertices.Length
                          + "  slot influences=" + (data.ManagedBoneWeights != null
                              ? data.ManagedBoneWeights.Length
                              : -1));

        var hashToName = new Dictionary<int, string>();
        foreach (var bone in sourceBones)
        {
            if (bone != null)
            {
                hashToName[UMAUtils.StringToHash(bone.name)] = bone.name;
            }
        }

        // walk the slot's own weights once, recording per-index authored-x spans
        var spanByIndex = new Dictionary<int, Vector2>();
        var cursor = 0;
        for (var v = 0; v < data.ManagedBonesPerVertex.Length; v++)
        {
            var influences = data.ManagedBonesPerVertex[v];
            var x = data.vertices[v].x;
            for (var k = 0; k < influences; k++)
            {
                var weight = data.ManagedBoneWeights[cursor + k];
                if (weight.weight <= 0.5f)
                {
                    continue;
                }

                if (!spanByIndex.TryGetValue(weight.boneIndex, out var span))
                {
                    span = new Vector2(float.MaxValue, float.MinValue);
                }

                span = new Vector2(Mathf.Min(span.x, x), Mathf.Max(span.y, x));
                spanByIndex[weight.boneIndex] = span;
            }

            cursor += influences;
        }

        report.AppendLine();
        report.AppendLine("=== interpretation A: weight index k -> slot boneNameHashes[k] ===");
        foreach (var name in Probe)
        {
            var index = IndexOfHash(data.boneNameHashes, UMAUtils.StringToHash(name));
            report.AppendLine("  " + name.PadRight(26) + (index >= 0 ? Describe(spanByIndex, index) : "not in slot"));
        }

        report.AppendLine();
        report.AppendLine("=== interpretation B: weight index k -> source renderer bone k ===");
        for (var k = 0; k < sourceBones.Length && k < 64; k++)
        {
            if (sourceBones[k] == null || !Probe.Contains(sourceBones[k].name))
            {
                continue;
            }

            report.AppendLine("  " + sourceBones[k].name.PadRight(26) + Describe(spanByIndex, k));
        }

        report.AppendLine();
        report.AppendLine("=== index map: slot position -> name from its hash, and source bone at that index ===");
        for (var k = 0; k < data.boneNameHashes.Length; k++)
        {
            hashToName.TryGetValue(data.boneNameHashes[k], out var name);
            var sourceName = k < sourceBones.Length && sourceBones[k] != null ? sourceBones[k].name : "<none>";
            var flag = name != sourceName ? "   <-- DIFFERS" : string.Empty;
            report.AppendLine("  [" + k.ToString("D2") + "] slotHashName=" + (name ?? "?").PadRight(26)
                              + " sourceBone=" + sourceName.PadRight(26) + flag);
        }

        return report.ToString();
    }

    private static string Describe(Dictionary<int, Vector2> spans, int index)
    {
        if (!spans.TryGetValue(index, out var span))
        {
            return "n=0";
        }

        var crossed = span.x < -0.15f && span.y > 0.15f;
        return string.Format(CultureInfo.InvariantCulture, "n/a  x {0:F3} .. {1:F3}  {2}",
            span.x, span.y, crossed ? "CROSSED BOTH SIDES" : "ONE SIDE");
    }

    private static int IndexOfHash(int[] hashes, int hash)
    {
        for (var i = 0; i < hashes.Length; i++)
        {
            if (hashes[i] == hash)
            {
                return i;
            }
        }

        return -1;
    }
}
