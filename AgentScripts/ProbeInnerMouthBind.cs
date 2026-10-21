// ProbeInnerMouthBind.cs
// What does each race's INNER MOUTH slot say the jaw's bind rotation is?
//
// THE REMAINING MECHANISM. The head slot is not skinned to `Mandible`, so its lips are static and closed. The
// inner mouth IS skinned to it, and on a female the live jaw sits 10.3 degrees further open than on a male
// (310.65 vs 300.37 - the value every race T-pose stores). Rotating a jaw of that radius by 10.3 degrees moves
// the teeth several millimetres, which is enough to push them out through a 2.16 mm lip seam. That is the
// white ring the renders show.
//
// Nothing in DNA, the T-pose, the skeleton modifiers or the bone-pose weight accounts for the 10.3 degrees -
// all four were measured identical between the races. A slot's `bindPoses` is a per-bone inverse bind matrix
// and UMA builds bone rest transforms from slot data, so if the female inner mouth stores a jaw bind rotation
// that disagrees with the T-pose, THAT is the source, and it is fixable in one asset.
//
// Unlike the earlier attempt, this looks at the slot that actually weights the jaw, so the bone-hash lookup
// has something to find.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeInnerMouthBind.cs --entry ProbeInnerMouthBind.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeInnerMouthBind
{
    private static readonly string[,] Slots =
    {
        { "female inner mouth", "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_InnerMouth_Slot.asset" },
        { "male inner mouth", "Assets/UMA/Content/Core/HumanMale/Slots/Body/UMA_Human_Male_InnerMouth_Slot.asset" },
        { "female head", "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_Head_Mid_Slot.asset" },
        { "male head", "Assets/UMA/Content/Core/HumanMale/Slots/Body/MidPoly/UMA_Human_Male_Head_Mid_Slot.asset" }
    };

    private static readonly string[] Bones = { "Mandible", "MandibleAdjust", "Tongue01", "LipsSuperior", "LipsInferior" };

    public static string Run()
    {
        var log = new StringBuilder("=== bind rotations per slot ===\n");

        for (var s = 0; s < Slots.GetLength(0); s++)
            Report(log, Slots[s, 0], Slots[s, 1]);

        return log.ToString();
    }

    private static void Report(StringBuilder log, string label, string path)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
        if (slot == null || slot.meshData == null)
        {
            log.AppendLine("  " + label + ": missing");
            return;
        }

        var data = slot.meshData;
        log.AppendLine();
        log.AppendLine("  " + label + "  slotName=" + slot.slotName
                       + "  bones=" + (data.boneNameHashes != null ? data.boneNameHashes.Length : 0));

        if (data.boneNameHashes == null || data.bindPoses == null)
        {
            log.AppendLine("    no bindpose data");
            return;
        }

        for (var b = 0; b < Bones.Length; b++)
        {
            var hash = UMAUtils.StringToHash(Bones[b]);
            var index = -1;
            for (var i = 0; i < data.boneNameHashes.Length; i++)
                if (data.boneNameHashes[i] == hash) { index = i; break; }

            if (index < 0 || index >= data.bindPoses.Length)
            {
                log.AppendLine("    " + Bones[b].PadRight(16) + " not bound by this slot");
                continue;
            }

            // A bindpose is the INVERSE of the bone's world matrix at bind time, so the bone's own rotation is
            // the inverse of the matrix's rotation.
            var rotation = data.bindPoses[index].inverse.rotation;
            log.AppendLine("    " + Bones[b].PadRight(16) + " bindIndex=" + index
                           + "  euler=" + rotation.eulerAngles.ToString("F2"));
        }

        // How many of the skeleton's bones does this slot reference at all? A slot that binds none of the jaw
        // bones cannot be the thing moving it.
        var matched = 0;
        for (var b = 0; b < Bones.Length; b++)
        {
            var hash = UMAUtils.StringToHash(Bones[b]);
            for (var i = 0; i < data.boneNameHashes.Length; i++)
                if (data.boneNameHashes[i] == hash) { matched++; break; }
        }

        log.AppendLine("    (" + matched + " of " + Bones.Length + " probe bones bound)");
    }
}
