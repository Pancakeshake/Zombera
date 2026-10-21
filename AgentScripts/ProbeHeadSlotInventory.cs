// ProbeHeadSlotInventory.cs
// Which head/face slot assets exist, what slotName does each declare, and which one the female race's base
// recipe actually wears?
//
// WHY THE ASSET NAME IS NOT THE SLOT NAME. `Female_High_Face_Slot.asset` declares slotName
// `FR_High_FemaleFace`, so searching the folder for "the file called F_High poly head" finds nothing. The
// recipe composes slotName strings, so slotName is the only key that connects the two.
//
// This also resolves the hash question that blocked the lip measurement: `UMAMeshData.boneNameHashes` is
// compared against `UMAUtils.StringToHash` here, and against `Animator.StringToHash` and the plain
// `GetHashCode` of the name, so whichever function the slots were built with is identified by count rather
// than assumed. A stored hash table that matches NONE of them means the earlier "not a bone in this slot"
// answers were false negatives, which is exactly what they looked like.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeHeadSlotInventory.cs --entry ProbeHeadSlotInventory.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeHeadSlotInventory
{
    private static readonly string[] Roots =
    {
        "Assets/UMA/Content/Core/HumanFemale",
        "Assets/UMA/Content/Core/HumanMale"
    };

    /// <summary>Bone names that any head slot must reference, used to identify the hash function.</summary>
    private static readonly string[] ProbeBones = { "Head", "HeadAdjust", "Neck", "Mandible", "LipsSuperior", "LipsInferior" };

    public static string Run()
    {
        var log = new StringBuilder("=== head/face slot assets ===\n");

        for (var r = 0; r < Roots.Length; r++)
        {
            var guids = AssetDatabase.FindAssets("t:SlotDataAsset", new[] { Roots[r] });
            for (var g = 0; g < guids.Length; g++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[g]);
                var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
                if (slot == null || slot.meshData == null)
                    continue;

                var name = slot.slotName ?? string.Empty;
                if (name.IndexOf("head", System.StringComparison.OrdinalIgnoreCase) < 0
                    && name.IndexOf("face", System.StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                log.AppendLine("  " + name.PadRight(24)
                               + " verts=" + slot.meshData.vertices.Length.ToString().PadLeft(5)
                               + " bones=" + (slot.meshData.boneNameHashes != null
                                   ? slot.meshData.boneNameHashes.Length
                                   : 0).ToString().PadLeft(3)
                               + "  " + path.Substring(path.LastIndexOf('/') + 1));
            }
        }

        log.AppendLine();
        log.AppendLine("=== which hash function built the slot tables ===");
        HashCheck(log, "Assets/UMA/Content/Core/HumanFemale/Slots/Female_High_Face_Slot.asset");
        HashCheck(log, "Assets/UMA/Content/Core/HumanMale/Slots/Body/UMA_Human_Male_Face_Slot.asset");

        return log.ToString();
    }

    private static void HashCheck(StringBuilder log, string path)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
        if (slot == null || slot.meshData == null || slot.meshData.boneNameHashes == null)
        {
            log.AppendLine("  " + path + ": missing");
            return;
        }

        var stored = new HashSet<int>(slot.meshData.boneNameHashes);
        int umaHits = 0, animatorHits = 0, dotnetHits = 0, lowerHits = 0;

        for (var i = 0; i < ProbeBones.Length; i++)
        {
            var bone = ProbeBones[i];
            if (stored.Contains(UMAUtils.StringToHash(bone))) umaHits++;
            if (stored.Contains(Animator.StringToHash(bone))) animatorHits++;
            if (stored.Contains(bone.GetHashCode())) dotnetHits++;
            if (stored.Contains(UMAUtils.StringToHash(bone.ToLowerInvariant()))) lowerHits++;
        }

        log.AppendLine("  " + slot.slotName.PadRight(22)
                       + " of " + ProbeBones.Length + " probe bones: UMAUtils=" + umaHits
                       + " Animator=" + animatorHits + " GetHashCode=" + dotnetHits
                       + " UMAUtilsLower=" + lowerHits);
    }
}
