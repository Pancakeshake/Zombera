// One decisive measurement per bathroom kind: where the TALL end of the geometry sits on the depth axis, relative
// to the pivot, and what each candidate front flag does to it.
//
// The two candidate seatings are not both valid. `WallSideDepth` is the extreme the seating rule puts at the wall,
// and the pivot then goes wherever that requires:
//
//     flag 0  ->  the MinDepth end at the wall, prop spans [gap, gap + depth]
//     flag 1  ->  the MaxDepth end at the wall, prop spans [gap + MaxDepth + MinDepth, gap + 2*MaxDepth]
//
// So the flag decides WHICH END TOUCHES THE WALL. Printing both spans against the real extents says which flag
// leaves the prop in the room at all, and the tall-end profile says which end is the back. Neither is inferred.
//
// Read-only. Writes artifacts/bathroom-front-profile.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BathroomFrontProfile
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bathroom-front-profile.txt";

    private const int Bins = 10;

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            Write(sb.AppendLine("!! no bathroom palette"));
            return sb.ToString();
        }

        sb.AppendLine("== BATHROOM FRONT PROFILE ==");
        sb.AppendLine("Per prefab: the depth extents, the tallest geometry in each depth bin, and the wall span each");
        sb.AppendLine("candidate flag produces at the palette's 0.020 m wall-back gap.");
        sb.AppendLine();

        foreach (var entry in palette.entries)
        {
            if (entry?.prefabName == null)
                continue;

            var path = AssetDatabase.GUIDToAssetPath(entry.guid);
            var prefab = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
                continue;

            var points = Vertices(prefab);

            sb.AppendLine($"--- {entry.prefabName}   (entry says minDepth={entry.minDepth:F3} " +
                          $"maxDepth={entry.maxDepth:F3}, flag={(entry.frontIsNegativeZ ? 1 : 0)})");

            if (points.Count == 0)
            {
                sb.AppendLine("    no geometry");
                continue;
            }

            var minZ = float.MaxValue;
            var maxZ = float.MinValue;
            foreach (var p in points)
            {
                minZ = Mathf.Min(minZ, p.z);
                maxZ = Mathf.Max(maxZ, p.z);
            }

            var gap = 0.02f;
            // Where the wall sits in prefab-local Z for each candidate flag: the wall-side extreme goes to `gap`.
            var wallAtFlag0 = minZ - gap;
            var wallAtFlag1 = maxZ + gap;

            sb.AppendLine($"    geometry z = [{minZ:F3} .. {maxZ:F3}]   wall plane at z={wallAtFlag0:F3} (flag 0) " +
                          $"or z={wallAtFlag1:F3} (flag 1)");

            // The tall-end profile, as bins across the depth axis.
            var tops = new float[Bins];
            for (var i = 0; i < Bins; i++)
                tops[i] = float.MinValue;

            var span = Mathf.Max(0.0001f, maxZ - minZ);
            foreach (var p in points)
            {
                var bin = Mathf.Clamp((int)((p.z - minZ) / span * Bins), 0, Bins - 1);
                tops[bin] = Mathf.Max(tops[bin], p.y);
            }

            var line = new StringBuilder("    maxY per bin, -Z -> +Z: ");
            for (var i = 0; i < Bins; i++)
                line.Append(tops[i] <= float.MinValue ? "  -- " : $"{tops[i]:F2} ");

            sb.AppendLine(line.ToString());

            // Which end is tall, stated once: the mean of the low bins against the mean of the high bins.
            var lowHalf = Mathf.Max(tops[0], tops[1], tops[2]);
            var highHalf = Mathf.Max(tops[Bins - 1], tops[Bins - 2], tops[Bins - 3]);
            sb.AppendLine($"    tall end: {(highHalf > lowHalf + 0.05f ? "+Z" : lowHalf > highHalf + 0.05f ? "-Z" : "NEITHER (within 50 mm)")}" +
                          $"   (low bins {lowHalf:F2}, high bins {highHalf:F2})");
            sb.AppendLine();
        }

        Write(sb);
        return sb.ToString();
    }

    private static List<Vector3> Vertices(GameObject prefab)
    {
        var points = new List<Vector3>(4096);

        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = filter.sharedMesh;
            if (mesh == null)
                continue;

            var matrix = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            foreach (var vertex in mesh.vertices)
                points.Add(matrix.MultiplyPoint3x4(vertex));
        }

        return points;
    }

    private static void Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
    }
}
