// ProbeSlotWeights.cs
// Report how a garment slot's vertices are distributed across bones.
//
// WHY. A backpack is a RIGID object. If its vertices are spread across several spine or shoulder bones,
// then any difference between the pose it was authored in and the pose it is worn in will bend it - a pack
// cannot stretch the way a shirt can. This measures how many bones actually deform it, and how much of the
// mesh has more than one influence, which is the number that predicts warping.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeSlotWeights.cs --entry ProbeSlotWeights.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeSlotWeights
{
    private static readonly string[] Slots =
    {
        "Assets/01_Game/03_Characters/Clothing/Cape/Backpack/UMA_Backpack/Backpack_slot.asset",
        "Assets/01_Game/03_Characters/Clothing/Shoulders/Straps/UMA_Straps/Straps_slot.asset",
    };

    public static string Run()
    {
        var report = new StringBuilder();
        for (var s = 0; s < Slots.Length; s++)
        {
            var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(Slots[s]);
            if (slot == null || slot.meshData == null)
            {
                report.AppendLine("MISSING slot " + Slots[s]);
                continue;
            }

            var data = slot.meshData;
            var weights = data.ManagedBoneWeights;
            var perVertex = data.ManagedBonesPerVertex;
            if (weights == null || perVertex == null)
            {
                report.AppendLine(slot.slotName + ": no managed weights");
                continue;
            }

            var mass = new Dictionary<int, float>();
            var influenced = new Dictionary<int, int>();
            var multi = 0;
            var total = 0;
            var offset = 0;

            for (var v = 0; v < perVertex.Length; v++)
            {
                var count = perVertex[v];
                var realInfluences = 0;
                for (var k = 0; k < count; k++)
                {
                    var weight = weights[offset + k];
                    if (weight.weight <= 0f)
                        continue;
                    realInfluences++;
                    if (!mass.TryGetValue(weight.boneIndex, out var m))
                        m = 0f;
                    mass[weight.boneIndex] = m + weight.weight;
                    influenced.TryGetValue(weight.boneIndex, out var c);
                    influenced[weight.boneIndex] = c + 1;
                }

                if (realInfluences > 1)
                    multi++;
                total++;
                offset += count;
            }

            var ranked = new List<KeyValuePair<int, float>>(mass);
            ranked.Sort((a, b) => b.Value.CompareTo(a.Value));

            report.AppendLine(slot.slotName + ": verts=" + total
                              + " bones=" + ranked.Count
                              + " multiInfluence=" + (100f * multi / Mathf.Max(1, total)).ToString("F1") + "%");
            for (var i = 0; i < ranked.Count && i < 6; i++)
            {
                var hash = data.boneNameHashes != null && ranked[i].Key < data.boneNameHashes.Length
                    ? data.boneNameHashes[ranked[i].Key]
                    : 0;
                report.AppendLine("   bone[" + ranked[i].Key + "] mass="
                                  + (100f * ranked[i].Value / Mathf.Max(1, total)).ToString("F1")
                                  + "%  verts=" + influenced[ranked[i].Key]
                                  + "  hash=" + hash);
            }
        }

        return report.ToString();
    }
}
