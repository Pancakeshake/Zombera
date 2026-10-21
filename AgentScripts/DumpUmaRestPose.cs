// DumpUmaRestPose.cs - UMA's own rest pose, recovered from the race's bindposes, for the bones a garment uses.
//
// A bindpose maps MESH space to BONE space, so its inverse maps bone space to mesh space and its translation is
// the bone's REST POSITION IN MESH SPACE - the pose UMA's slots were authored against. That is the pose a
// garment's rig must have for a plain Blender export to bind cleanly, and it is directly comparable with the
// Blender rig's bone heads (metres, +Z up, origin at the feet).
//
// Written per bone NAME so the comparison never depends on array order - the earlier probe's failure.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class DumpUmaRestPose
{
    private const string ReportRelative = "artifacts/uma-export/uma-rest-pose.txt";

    // the bones this garment actually carries weight on
    private static readonly string[] Bones =
    {
        "Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head", "Mandible",
        "LeftArm", "RightArm", "LeftForeArm", "RightForeArm", "LeftHand", "RightHand",
        "LeftShoulder", "RightShoulder",
        "LeftArmAdjust", "RightArmAdjust", "LeftForeArmAdjust", "RightForeArmAdjust",
        "LeftShoulderAdjust", "RightShoulderAdjust", "LeftTrapezius", "RightTrapezius",
        "SpineAdjust", "Spine1Adjust", "LowerBackAdjust", "LowerBackBelly", "NeckAdjust",
        "LeftUpLegAdjust", "RightUpLegAdjust", "LeftGluteus", "RightGluteus",
        "LeftOuterBreast", "RightOuterBreast", "LeftInnerBreast", "RightInnerBreast"
    };

    public static string Run()
    {
        var lines = new StringBuilder();
        var root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
        var path = Path.Combine(root, ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root);

        if (!UmaRaceSkeleton.TryLoad("HumanMale", out var skeleton, out var reason))
        {
            File.WriteAllText(path, "UmaRaceSkeleton.TryLoad failed: " + reason);
            return "race skeleton load failed: " + reason;
        }

        // bone name -> hash, so the bindpose dictionary (keyed by hash) can be looked up by name
        lines.AppendLine("# bone | rest position in UMA mesh space (x y z, metres, +Z up, feet origin)");
        foreach (var name in Bones)
        {
            var hash = UMAUtils.StringToHash(name);
            if (!skeleton.BindPosesByBoneHash.TryGetValue(hash, out var bind))
            {
                lines.AppendLine(name + " | MISSING");
                continue;
            }

            var inverse = bind.inverse;
            var p = inverse.GetColumn(3);
            lines.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} | {1:F6} {2:F6} {3:F6}",
                name, p.x, p.y, p.z));
        }

        File.WriteAllText(path, lines.ToString());
        return lines.ToString();
    }
}
