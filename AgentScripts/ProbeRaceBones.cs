// ProbeRaceBones.cs
// Prints the rest-pose bone origins of a UMA race, sorted by height, so a garment can be placed against anatomical
// landmarks instead of the fitter sliding it to wherever the body happens to be narrowest.
using System;
using System.Collections.Generic;
using System.Text;
using Zombera.Editor;
using UnityEngine;

public static class ProbeRaceBones
{
    public static string Run()
    {
        var race = "HumanMale";
        if (!UmaRaceBonePose.TryLoad(race, out var pose, out var reason)) return "FAIL " + reason;

        var rows = new List<(float z, string name, Vector3 origin)>();
        foreach (var hash in pose.Hashes)
        {
            if (!pose.TryGetName(hash, out var name)) continue;
            if (!pose.TryGetOrigin(hash, out var origin)) continue;
            rows.Add((origin.z, name, origin));
        }

        rows.Sort((a, b) => b.z.CompareTo(a.z));

        var sb = new StringBuilder();
        sb.AppendLine("race=" + race + " bones=" + rows.Count);

        string[] wanted =
        {
            "Hips", "Spine", "Chest", "UpperChest", "Neck", "Head",
            "LeftShoulder", "RightShoulder", "LeftArm", "RightArm",
            "LeftForeArm", "RightForeArm", "LeftHand", "RightHand",
            "LeftUpLeg", "RightUpLeg", "LeftLeg", "RightLeg", "LeftFoot", "RightFoot"
        };

        sb.AppendLine();
        sb.AppendLine("--- landmarks (z = height in metres) ---");
        foreach (var bone in wanted)
        {
            var found = false;
            foreach (var row in rows)
            {
                if (!string.Equals(row.name, bone, StringComparison.OrdinalIgnoreCase)) continue;
                sb.AppendLine(row.name.PadRight(16) + " z=" + row.z.ToString("F4") +
                              "  x=" + row.origin.x.ToString("F4") + "  y=" + row.origin.y.ToString("F4"));
                found = true;
                break;
            }

            if (!found) sb.AppendLine(bone.PadRight(16) + "(not present)");
        }

        sb.AppendLine();
        sb.AppendLine("--- torso bones by height ---");
        foreach (var row in rows)
            if (row.z > 0.7f && row.z < 1.9f &&
                (row.name.IndexOf("spine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 row.name.IndexOf("chest", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 row.name.IndexOf("neck", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 row.name.IndexOf("shoulder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 row.name.IndexOf("hips", StringComparison.OrdinalIgnoreCase) >= 0))
                sb.AppendLine("  " + row.name.PadRight(20) + " z=" + row.z.ToString("F4"));

        return sb.ToString();
    }
}
