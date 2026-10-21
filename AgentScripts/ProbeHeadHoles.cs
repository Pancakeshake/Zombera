// ProbeHeadHoles.cs
// Does the head mesh have a HOLE at the mouth? Open edges answer it without any rendering.
//
// THE CHAIN OF EVIDENCE THIS COMPLETES:
//   * the lips cannot be posed - the built skeleton does not contain `LipsSuperior`/`LipsInferior` at all
//     (111 male / 102 female bones; UMA prunes bones no slot weights), so no bone, DNA value or pose can part
//     them;
//   * no pose moves the jaw in a visible way, and zeroing the female bone-pose weight left the jaw at 310.651;
//   * the inner mouth is fully INSIDE the head;
//   * therefore, if teeth are visible, they are visible THROUGH A HOLE, and a hole is an edge used by exactly
//     one triangle.
//
// So this counts boundary edges on the head slot and reports each connected loop with its size and its centre.
// A loop near the mouth means the head is authored with an open mouth and the inner mouth shows through it -
// which is a CONTENT fact, and the only fixes are to close the loop or hide what is behind it. A mesh with
// only the neck loop is watertight at the mouth, and then the render difference is not the head at all.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeHeadHoles.cs --entry ProbeHeadHoles.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeHeadHoles
{
    private static readonly string[,] Heads =
    {
        { "female", "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_Head_Mid_Slot.asset" },
        { "male", "Assets/UMA/Content/Core/HumanMale/Slots/Body/MidPoly/UMA_Human_Male_Head_Mid_Slot.asset" },
        { "female-inner", "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_InnerMouth_Slot.asset" },
        { "male-inner", "Assets/UMA/Content/Core/HumanMale/Slots/Body/UMA_Human_Male_InnerMouth_Slot.asset" }
    };

    public static string Run()
    {
        var log = new StringBuilder("=== head mesh boundary loops ===\n");
        for (var i = 0; i < Heads.GetLength(0); i++)
            Analyse(log, Heads[i, 0], Heads[i, 1]);
        return log.ToString();
    }

    private static void Analyse(StringBuilder log, string label, string path)
    {
        var slot = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
        if (slot == null || slot.meshData == null || slot.meshData.vertices == null)
        {
            log.AppendLine("  " + label + ": asset missing");
            return;
        }

        var data = slot.meshData;
        var triangles = new List<int>();
        if (data.submeshes != null)
        {
            for (var s = 0; s < data.submeshes.Length; s++)
            {
                var tris = data.submeshes[s].getBaseTriangles();
                if (tris == null) continue;
                for (var t = 0; t < tris.Length; t++) triangles.Add(tris[t]);
            }
        }

        if (triangles.Count < 3)
        {
            log.AppendLine("  " + label + ": no triangles");
            return;
        }

        // Count how many triangles use each undirected edge. A boundary edge is used by exactly one.
        var counts = new Dictionary<long, int>();
        for (var t = 0; t + 2 < triangles.Count; t += 3)
        {
            Add(counts, triangles[t], triangles[t + 1]);
            Add(counts, triangles[t + 1], triangles[t + 2]);
            Add(counts, triangles[t + 2], triangles[t]);
        }

        var boundary = new List<int[]>();
        foreach (var pair in counts)
        {
            if (pair.Value != 1)
                continue;
            var a = (int)(pair.Key >> 32);
            var b = (int)(pair.Key & 0xffffffff);
            boundary.Add(new[] { a, b });
        }

        log.AppendLine("  " + label.PadRight(14) + " verts=" + data.vertices.Length
                       + " edges=" + counts.Count
                       + " boundaryEdges=" + boundary.Count);

        if (boundary.Count == 0)
            return;

        // Group boundary edges into loops so one big neck hole and one small mouth hole read differently.
        var adjacency = new Dictionary<int, List<int>>();
        for (var i = 0; i < boundary.Count; i++)
        {
            var a = boundary[i][0];
            var b = boundary[i][1];
            if (!adjacency.ContainsKey(a)) adjacency[a] = new List<int>();
            if (!adjacency.ContainsKey(b)) adjacency[b] = new List<int>();
            adjacency[a].Add(b);
            adjacency[b].Add(a);
        }

        var visited = new HashSet<int>();
        var loops = new List<List<int>>();
        foreach (var start in adjacency.Keys)
        {
            if (visited.Contains(start))
                continue;

            var loop = new List<int>();
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!visited.Add(current))
                    continue;
                loop.Add(current);
                var neighbours = adjacency[current];
                for (var n = 0; n < neighbours.Count; n++)
                    if (!visited.Contains(neighbours[n]))
                        stack.Push(neighbours[n]);
            }

            loops.Add(loop);
        }

        loops.Sort((left, right) => right.Count.CompareTo(left.Count));
        for (var i = 0; i < loops.Count && i < 6; i++)
        {
            var loop = loops[i];
            var centre = Vector3.zero;
            for (var v = 0; v < loop.Count; v++) centre += data.vertices[loop[v]];
            centre /= loop.Count;

            // Slot space is Z-up, so Y is the front/back axis: a mouth loop sits high in Z and far along +Y.
            var low = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var high = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (var v = 0; v < loop.Count; v++)
            {
                var point = data.vertices[loop[v]];
                low = Vector3.Min(low, point);
                high = Vector3.Max(high, point);
            }

            log.AppendLine("      opening[" + i + "] = "
                           + ((high.x - low.x) * 1000f).ToString("F2") + " wide x "
                           + ((high.z - low.z) * 1000f).ToString("F2") + " tall mm");
            log.AppendLine("      loop[" + i + "] verts=" + loop.Count.ToString().PadLeft(4)
                           + " centre=(" + (centre.x * 1000f).ToString("F1") + ", "
                           + (centre.y * 1000f).ToString("F1") + ", "
                           + (centre.z * 1000f).ToString("F1") + ") mm");
        }
    }

    private static void Add(Dictionary<long, int> counts, int a, int b)
    {
        var low = a < b ? a : b;
        var high = a < b ? b : a;
        var key = ((long)low << 32) | (uint)high;
        counts.TryGetValue(key, out var existing);
        counts[key] = existing + 1;
    }
}

