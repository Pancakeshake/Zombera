// ProbeFemaleJawPose.cs
// Why does a BARE HumanFemale stand there with its mouth open?
//
// The mouth is opened by exactly one thing in UMA: a rotation on the jaw bone (`Mandible`). Nothing in the
// DNA does it - `HumanFemaleDynamicDnaAsset` exposes only `jawsSize`, `jawsPosition`, `lipsSize` and
// `mouthSize`, which are SHAPE sliders, not a jaw hinge - and the female DNA starting pose contains no jaw
// entry at all. What race DOES carry is a `UmaTPose`, and `UmaTPose` is a per-bone local transform for the
// WHOLE rig, face included.
//
// So the question is a readable one: what does `RaceData.TPose` say the Mandible's local rotation is?
// Identity means a closed mouth; a non-identity rotation about the hinge axis means the race itself ships
// with the jaw open.
//
// `UmaTPose` is `[PreferBinarySerialization]`: the bone list lives in `serializedChunk` and only appears
// after `DeSerialize()`. The fields are `[NonSerialized]`, so this is a read that cannot dirty the asset.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeFemaleJawPose.cs --entry ProbeFemaleJawPose.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ProbeFemaleJawPose
{
    /// <summary>Every bone that can part the lips or move the jaw, best-first.</summary>
    private static readonly string[] JawBones =
    {
        "Mandible", "Jaw", "MandibleAdjust", "Tongue01", "Tongue02",
        "LipsSuperior", "LipsInferior", "UpperLips", "LeftLips", "RightLips"
    };

    private const string FemaleRacePath =
        "Assets/UMA/Content/Core/HumanFemale/RaceData/Human Female.asset";

    private const string MaleRacePath =
        "Assets/UMA/Content/Core/HumanMale/RaceData/Human Male.asset";

    public static string Run()
    {
        var log = new StringBuilder("=== race T-poses and the jaw ===\n");

        ReportRace(log, "HumanFemale", FemaleRacePath);
        ReportRace(log, "HumanMale", MaleRacePath);

        log.AppendLine();
        log.AppendLine("--- female T-pose variants ---");
        CompareTPose(log, "Assets/UMA/Content/Core/HumanFemale/TPoses/Female_Unified_TPose.asset");
        CompareTPose(log, "Assets/UMA/Content/Core/HumanFemale/TPoses/Female_Unified_TPose_NoJaw.asset");

        log.AppendLine();
        log.AppendLine("--- male T-pose variants ---");
        foreach (var guid in AssetDatabase.FindAssets("t:UmaTPose", new[]
                 {
                     "Assets/UMA/Content/Core/HumanMale"
                 }))
        {
            CompareTPose(log, AssetDatabase.GUIDToAssetPath(guid));
        }

        return log.ToString();
    }

    private static void ReportRace(StringBuilder log, string race, string path)
    {
        var raceData = AssetDatabase.LoadAssetAtPath<RaceData>(path);
        if (raceData == null)
        {
            log.AppendLine(race + ": RaceData NOT FOUND at " + path);
            return;
        }

        log.AppendLine();
        log.AppendLine(race + ":  tpose=" + (raceData.TPose != null ? raceData.TPose.name : "(null)")
                       + "  dnaConverters=" + (raceData.dnaConverterList != null
                           ? raceData.dnaConverterList.Length
                           : 0));

        if (raceData.TPose == null)
            return;

        var bones = Bones(raceData.TPose);
        log.AppendLine("  bones=" + bones.Count);

        for (var i = 0; i < JawBones.Length; i++)
        {
            if (!bones.TryGetValue(JawBones[i], out var bone))
                continue;

            log.AppendLine("  " + JawBones[i].PadRight(16) + " localRot=" + Quat(bone.rotation)
                           + " euler=" + bone.rotation.eulerAngles.ToString("F2")
                           + "  " + Identity(bone.rotation));
        }
    }

    private static void CompareTPose(StringBuilder log, string path)
    {
        var tpose = AssetDatabase.LoadAssetAtPath<UmaTPose>(path);
        if (tpose == null)
        {
            log.AppendLine("  " + path + " -> NOT a UmaTPose / missing");
            return;
        }

        var bones = Bones(tpose);
        log.AppendLine("  " + tpose.name + "  bones=" + bones.Count);

        for (var i = 0; i < JawBones.Length; i++)
        {
            if (!bones.TryGetValue(JawBones[i], out var bone))
                continue;
            log.AppendLine("      " + JawBones[i].PadRight(16) + " euler=" + bone.rotation.eulerAngles.ToString("F2")
                           + "  " + Identity(bone.rotation));
        }
    }

    private static Dictionary<string, SkeletonBone> Bones(UmaTPose tpose)
    {
        var result = new Dictionary<string, SkeletonBone>();
        // [NonSerialized] fields mean this is deserialised the first time and cached afterwards.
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

    /// <summary>
    ///     How far a rotation is from identity, as an ANGLE. `Quaternion.Angle(q, identity)` is the number
    ///     that says "the jaw is hinged open by N degrees"; comparing the raw quaternion components does not.
    /// </summary>
    private static string Identity(Quaternion rotation)
    {
        var angle = Quaternion.Angle(rotation, Quaternion.identity);
        return angle < 0.01f ? "IDENTITY (closed)" : ("DEVIATES by " + angle.ToString("F2") + " deg");
    }

    private static string Quat(Quaternion q)
    {
        return "(" + q.x.ToString("F4") + ", " + q.y.ToString("F4") + ", " + q.z.ToString("F4") + ", "
               + q.w.ToString("F4") + ")";
    }
}
