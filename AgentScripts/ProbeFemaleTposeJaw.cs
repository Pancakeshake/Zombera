// ProbeFemaleTposeJaw.cs
// Which female T-pose does the race ACTUALLY use, and what does ITS jaw say?
//
// WHY THIS IS A SEPARATE PROBE. The previous run compared `Female_Unified_TPose` and
// `Female_Unified_TPose_NoJaw` and found them identical to the male, which read as "the T-pose is not the
// cause". That was the wrong asset: `Human Female.asset` resolves `TPose` to
// **`Female_Unified_TPose_Mecanim_Tight`**, a variant that was never in the comparison set. Comparing the
// variants you happen to have loaded is not comparing the one that is used.
//
// So this prints, for each race, the T-pose the RaceData POINTS AT, together with its jaw bones - and then
// every female variant side by side so the difference and the intended replacement are both visible.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeFemaleTposeJaw.cs --entry ProbeFemaleTposeJaw.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeFemaleTposeJaw
{
    private static readonly string[] JawBones =
    {
        "Mandible", "MandibleAdjust", "LipsSuperior", "LipsInferior", "Tongue01"
    };

    public static string Run()
    {
        var log = new StringBuilder("=== the T-pose each race actually uses ===\n");

        Used(log, "HumanFemale", "Assets/UMA/Content/Core/HumanFemale/RaceData/Human Female.asset");
        Used(log, "HumanMale", "Assets/UMA/Content/Core/HumanMale/RaceData/Human Male.asset");

        log.AppendLine();
        log.AppendLine("--- every HumanFemale UmaTPose, jaw bones ---");
        Every(log, "Assets/UMA/Content/Core/HumanFemale");

        log.AppendLine();
        log.AppendLine("--- every HumanMale UmaTPose, jaw bones ---");
        Every(log, "Assets/UMA/Content/Core/HumanMale");

        return log.ToString();
    }

    private static void Used(StringBuilder log, string label, string racePath)
    {
        var race = AssetDatabase.LoadAssetAtPath<RaceData>(racePath);
        if (race == null)
        {
            log.AppendLine(label + ": RaceData missing");
            return;
        }

        log.AppendLine();
        log.AppendLine(label + "  ->  TPose = " + (race.TPose != null ? race.TPose.name : "(null)"));
        if (race.TPose == null)
            return;

        // Copy, so the other variant comparisons below get their own deserialised instance.
        var bones = Bones(race.TPose);
        for (var i = 0; i < JawBones.Length; i++)
        {
            if (!bones.TryGetValue(JawBones[i], out var bone))
                continue;
            log.AppendLine("   " + JawBones[i].PadRight(14) + " eulerY=" + bone.rotation.eulerAngles.y.ToString("F2")
                           + "  angleFromIdentity=" + Quaternion.Angle(bone.rotation, Quaternion.identity).ToString("F2"));
        }
    }

    private static void Every(StringBuilder log, string folder)
    {
        var guids = AssetDatabase.FindAssets("t:UmaTPose", new[] { folder });
        for (var g = 0; g < guids.Length; g++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[g]);
            var tpose = AssetDatabase.LoadAssetAtPath<UmaTPose>(path);
            if (tpose == null)
                continue;

            var bones = Bones(tpose);
            bones.TryGetValue("Mandible", out var jaw);
            log.AppendLine("  " + tpose.name.PadRight(34) + " bones=" + bones.Count
                           + "  Mandible.eulerY=" + jaw.rotation.eulerAngles.y.ToString("F2"));
        }
    }

    private static Dictionary<string, SkeletonBone> Bones(UmaTPose tpose)
    {
        var result = new Dictionary<string, SkeletonBone>();
        tpose.DeSerialize();
        if (tpose.boneInfo == null)
            return result;

        for (var i = 0; i < tpose.boneInfo.Length; i++)
        {
            var bone = tpose.boneInfo[i];
            if (!string.IsNullOrEmpty(bone.name) && !result.ContainsKey(bone.name))
                result[bone.name] = bone;
        }

        return result;
    }
}
