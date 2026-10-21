// ProbeLipGap.cs
// Are the female lips APART in the mesh? A number, not an opinion.
//
// Everything that could pose the mouth has been measured and excluded:
//   * DNA sliders         - identical on both races (jawsSize/lipsSize/mouthSize all 0.5020);
//   * the race T-pose     - all twelve variants store the identical `Mandible` rotation;
//   * skeleton modifiers  - the female and male controllers carry the SAME 17 jaw/lip modifiers;
//   * a garment           - the jaw reads the same with 0, 1, 4 and 5 items worn;
//   * and the jaw itself  - correcting it 310.65 -> 300.37 and regenerating the mesh produced a
//                           BYTE-IDENTICAL render, so this head is not skinned to `Mandible` at all.
//
// So the parting, if it exists, is authored into the geometry. This measures it: take the vertices
// weighted to `LipsSuperior` and to `LipsInferior`, and report the vertical gap between the two sets. Lips
// that meet sit within a millimetre or two; parted lips leave a clear gap before the teeth.
//
// The male head is measured with the same code as the CONTROL - a head that renders with its mouth shut must
// report a small gap, or the metric is not measuring what it claims.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeLipGap.cs --entry ProbeLipGap.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeLipGap
{
    /// <summary>Every head slot either race could resolve to, with the male one last as the control.</summary>
    private static readonly string[] Slots =
    {
        "Assets/UMA/Content/Core/HumanFemale/Slots/Female_High_Face_Slot.asset",
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_Face_Slot.asset",
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_Head_Head_Slot.asset",
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_Head_Mid_Slot.asset",
        "Assets/UMA/Content/Core/HumanMale/Slots/Body/UMA_Human_Male_Face_Slot.asset"
    };

    public static string Run()
    {
        var log = new StringBuilder("=== lip gap, per head slot ===\n");
        log.AppendLine("  (gap = smallest distance between the upper-lip and lower-lip vertex sets)");

        for (var i = 0; i < Slots.Length; i++)
            Measure(log, Slots[i]);

        return log.ToString();
    }

    private static void Measure(StringBuilder log, string path)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
        if (slot == null || slot.meshData == null || slot.meshData.vertices == null)
        {
            log.AppendLine("  " + System.IO.Path.GetFileNameWithoutExtension(path) + ": not found");
            return;
        }

        var data = slot.meshData;
        var upperHash = UMAUtils.StringToHash("LipsSuperior");
        var lowerHash = UMAUtils.StringToHash("LipsInferior");

        var upper = new List<Vector3>();
        var lower = new List<Vector3>();

        if (data.boneWeights == null || data.boneNameHashes == null)
        {
            log.AppendLine("  " + slot.slotName + ": no bone weights");
            return;
        }

        for (var v = 0; v < data.vertices.Length; v++)
        {
            var weight = data.boneWeights[v];
            if (weight.weight0 <= 0.1f)
                continue;

            var index = weight.boneIndex0;
            if (index < 0 || index >= data.boneNameHashes.Length)
                continue;

            var hash = data.boneNameHashes[index];
            if (hash == upperHash)
                upper.Add(data.vertices[v]);
            else if (hash == lowerHash)
                lower.Add(data.vertices[v]);
        }

        if (upper.Count == 0 || lower.Count == 0)
        {
            log.AppendLine("  " + slot.slotName.PadRight(22) + " upper=" + upper.Count + " lower=" + lower.Count
                           + "  -> this slot does not own both lip sets");
            return;
        }

        // Compare in the slot's own space, which is the space these vertices are stored in.
        var best = float.MaxValue;
        for (var a = 0; a < upper.Count; a++)
            for (var b = 0; b < lower.Count; b++)
            {
                var distance = Vector3.Distance(upper[a], lower[b]);
                if (distance < best)
                    best = distance;
            }

        log.AppendLine("  " + slot.slotName.PadRight(22)
                       + " upper=" + upper.Count.ToString().PadLeft(4)
                       + " lower=" + lower.Count.ToString().PadLeft(4)
                       + "  minGap=" + (best * 1000f).ToString("F2") + " mm"
                       + "  upperY=" + Mean(upper).y.ToString("F4")
                       + " lowerY=" + Mean(lower).y.ToString("F4")
                       + "  verticalGap=" + ((Mean(upper).y - Mean(lower).y) * 1000f).ToString("F2") + " mm");
    }

    private static Vector3 Mean(List<Vector3> points)
    {
        var total = Vector3.zero;
        for (var i = 0; i < points.Count; i++)
            total += points[i];
        return total / points.Count;
    }
}
