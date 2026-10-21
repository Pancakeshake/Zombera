// ProbeShirtShellSpace.cs
// THE FALSIFIABLE SPACE TEST, done where the truth lives (docs/uma-content-pipeline.md sections 15-17).
//
// Bounds and bindpose deltas cannot see a garment in the wrong space: a torso is roughly elliptical, so a
// garment rotated front-for-back still reports compatible extents, and worstBindPoseDelta is invariant under a
// rotation applied to both the armature and the mesh. The check that works is anatomical - for every garment
// vertex, the distance to the nearest vertex of the RACE's own MaleTorso, tried for each candidate transform.
// A garment in the right space sits 5-40 mm off the body.
//
// This compares the PRODUCED SLOT (whose bindposes AlignBindPoses has already rewritten to the race's) against
// MaleTorso's own vertices, so it measures what UMA will actually render rather than what Blender exported.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeShirtShellSpace
{
    private const string GarmentSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_slot.asset";

    private const string ReportRelative = "artifacts/uma-export/shirt-shell-space-unity.txt";

    public static string Run()
    {
        var report = new StringBuilder();
        var lines = new List<string>();
        void Say(string text)
        {
            lines.Add(text);
            report.AppendLine(text);
            Debug.Log("[shell-space] " + text);
            // written after every line: a domain reload can drop the client's connection mid-job
            Write(lines);
        }

        var garment = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(GarmentSlot);
        if (garment == null || garment.meshData == null)
            return WriteError(lines, "no SlotDataAsset at " + GarmentSlot);

        var torsoGuids = AssetDatabase.FindAssets("t:SlotDataAsset");
        SlotDataAsset torso = null;
        // MaleTorso is reachable by SLOT NAME, not by asset path: its asset lives in a package folder whose
        // name does not contain "Torso", so a path/name search for the string finds nothing.
        foreach (var guid in torsoGuids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var candidate = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
            if (candidate == null || candidate.meshData?.vertices == null || candidate.meshData.vertices.Length == 0)
                continue;
            if (candidate.slotName == "MaleTorso")
            {
                torso = candidate;
                Say("reference torso: " + path + " slotName=" + candidate.slotName);
                break;
            }
        }

        if (torso == null)
        {
            // Fallback: a garment known to work on this body, which is therefore in the race's space by
            // construction. It is a weaker reference than the torso but still separates a rotation from the
            // truth, because rotating ours away from it moves every vertex by tens of centimetres.
            foreach (var guid in torsoGuids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var candidate = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
                if (candidate == null || candidate.meshData?.vertices == null || candidate.meshData.vertices.Length == 0)
                    continue;
                if (candidate.slotName == "Shirt_White")
                {
                    torso = candidate;
                    Say("reference FALLBACK garment: " + path + " slotName=" + candidate.slotName);
                    break;
                }
            }
        }

        if (torso == null)
            return WriteError(lines, "no MaleTorso or Shirt_White SlotDataAsset with vertices found");

        var garmentVerts = garment.meshData.vertices;
        var torsoVerts = torso.meshData.vertices;
        Say("garment verts=" + garmentVerts.Length + "  torso verts=" + torsoVerts.Length);
        Say("garment bounds " + Bounds(garmentVerts));
        Say("torso   bounds " + Bounds(torsoVerts));

        var candidates = new (string Name, Func<Vector3, Vector3> Map)[]
        {
            ("identity", v => v),
            ("rotZ 180", v => new Vector3(-v.x, -v.y, v.z)),
            ("mirrorY", v => new Vector3(v.x, -v.y, v.z)),
            ("rotX 180", v => new Vector3(v.x, -v.y, -v.z)),
            ("rotY 180", v => new Vector3(-v.x, v.y, -v.z))
        };

        var best = (Name: "", Median: double.MaxValue);
        foreach (var candidate in candidates)
        {
            var distances = new float[garmentVerts.Length];
            for (var i = 0; i < garmentVerts.Length; i++)
            {
                var p = candidate.Map(garmentVerts[i]);
                var bestDist = float.MaxValue;
                for (var j = 0; j < torsoVerts.Length; j++)
                {
                    var d = (p - torsoVerts[j]).sqrMagnitude;
                    if (d < bestDist) bestDist = d;
                }

                distances[i] = Mathf.Sqrt(bestDist);
            }

            Array.Sort(distances);
            var median = distances[distances.Length / 2];
            var p90 = distances[(int)(distances.Length * 0.9f)];
            Say(string.Format(CultureInfo.InvariantCulture,
                "{0,-10} median={1:F4} p90={2:F4} max={3:F4} m", candidate.Name, median, p90,
                distances[distances.Length - 1]));

            if (median < best.Median) best = (candidate.Name, median);
        }

        Say("BEST: " + best.Name + " at " + best.Median.ToString("F4", CultureInfo.InvariantCulture) + " m");
        Say("DONE_SPACE_UNITY");
        return report.ToString();
    }

    private static string Bounds(Vector3[] vertices)
    {
        var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        foreach (var v in vertices)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }

        return string.Format(CultureInfo.InvariantCulture,
            "x {0:F3}..{1:F3}  y {2:F3}..{3:F3}  z {4:F3}..{5:F3}",
            min.x, max.x, min.y, max.y, min.z, max.z);
    }

    private static void Write(List<string> lines)
    {
        try
        {
            var root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
            var path = Path.Combine(root, ReportRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root);
            File.WriteAllLines(path, lines);
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[shell-space] report write failed: " + exception.Message);
        }
    }

    private static string WriteError(List<string> lines, string message)
    {
        lines.Add("ERROR " + message);
        Write(lines);
        return message;
    }
}
