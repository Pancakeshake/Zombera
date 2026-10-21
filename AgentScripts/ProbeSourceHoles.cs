// ProbeSourceHoles.cs
// Counts the open boundary loops on the SOURCE Meshy mesh and on the decimated mesh, with each loop's perimeter and
// centroid, so "the original has holes in it" is a measurement rather than an impression.
//
// A boundary edge is an edge used by exactly one triangle, computed over WELDED positions - on raw indices every edge of
// this soup looks open. Loops are assembled from those edges and reported by perimeter; a T-shirt should have four:
// hem, collar and two cuffs.
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeSourceHoles
{
    private const string Source =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/Meshy_AI_White_T_Shirt_1017133504_texture 1.fbx";

    private const string Decimated =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/Meshy_Test_TShirt_Fitted.asset";

    public static string Run()
    {
        var text = new StringBuilder();

        var source = AssetDatabase.LoadAssetAtPath<GameObject>(Source);
        if (source != null)
        {
            var filter = source.GetComponentInChildren<MeshFilter>(true);
            var mesh = filter != null ? filter.sharedMesh : null;
            if (mesh != null) Describe(text, "SOURCE " + mesh.name, mesh.vertices, mesh.triangles);
            else text.AppendLine("source mesh not found under " + Source);
        }
        else
        {
            text.AppendLine("no GameObject at " + Source);
        }

        var decimated = AssetDatabase.LoadAssetAtPath<Mesh>(Decimated);
        if (decimated != null) Describe(text, "DECIMATED/FITTED", decimated.vertices, decimated.triangles);

        return text.ToString();
    }

    private static void Describe(StringBuilder text, string label, Vector3[] vertices, int[] triangles)
    {
        // Local welding: UmaPositionGroups is internal to the editor assembly, and an AgentScript compiles into its own.
        var groups = BuildGroups(vertices, 0.0002f, out var groupCount);

        var edges = new Dictionary<long, int>(triangles.Length);
        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            Count(edges, groups, triangles[t], triangles[t + 1]);
            Count(edges, groups, triangles[t + 1], triangles[t + 2]);
            Count(edges, groups, triangles[t + 2], triangles[t]);
        }

        // Adjacency over rim edges only, then walk the loops.
        var neighbours = new Dictionary<int, List<int>>();
        var rimEdges = 0;
        foreach (var pair in edges)
        {
            if (pair.Value != 1) continue;
            rimEdges++;
            var a = (int)(pair.Key >> 32);
            var b = (int)(pair.Key & 0xFFFFFFFF);
            Link(neighbours, a, b);
            Link(neighbours, b, a);
        }

        var first = new Vector3[groupCount];
        var seen = new bool[groupCount];
        for (var v = 0; v < vertices.Length; v++)
        {
            var group = groups[v];
            if (group < 0 || group >= groupCount || seen[group]) continue;
            seen[group] = true;
            first[group] = vertices[v];
        }

        var visited = new HashSet<int>();
        var perimeters = new List<float>();
        var centroids = new List<Vector3>();

        foreach (var start in neighbours.Keys)
        {
            if (visited.Contains(start)) continue;

            var loop = new List<int>();
            var current = start;
            while (current >= 0 && visited.Add(current))
            {
                loop.Add(current);
                var next = -1;
                var list = neighbours[current];
                for (var i = 0; i < list.Count; i++)
                    if (!visited.Contains(list[i])) { next = list[i]; break; }
                current = next;
            }

            var perimeter = 0f;
            var centroid = Vector3.zero;
            for (var i = 0; i < loop.Count; i++)
            {
                var a = first[loop[i]];
                var b = first[loop[(i + 1) % loop.Count]];
                perimeter += Vector3.Distance(a, b);
                centroid += a;
            }

            if (loop.Count > 0) centroid /= loop.Count;
            perimeters.Add(perimeter);
            centroids.Add(centroid);
        }

        text.AppendLine(label + ": verts=" + vertices.Length + " tris=" + (triangles.Length / 3) +
                        " positions=" + groupCount + " boundary edges=" + rimEdges + " loops=" + perimeters.Count);

        for (var i = 0; i < perimeters.Count; i++)
            text.AppendLine("  loop " + (i + 1) + ": " + perimeters[i].ToString("F3") + " m  centre=(" +
                            centroids[i].x.ToString("F3") + ", " + centroids[i].y.ToString("F3") + ", " +
                            centroids[i].z.ToString("F3") + ")");
        text.AppendLine();
    }

    private static int[] BuildGroups(Vector3[] vertices, float tolerance, out int groupCount)
    {
        var groups = new int[vertices.Length];
        var cells = new Dictionary<long, List<int>>(vertices.Length);
        groupCount = 0;
        var squared = tolerance * tolerance;

        for (var v = 0; v < vertices.Length; v++)
        {
            var point = vertices[v];
            var cx = Mathf.FloorToInt(point.x / tolerance);
            var cy = Mathf.FloorToInt(point.y / tolerance);
            var cz = Mathf.FloorToInt(point.z / tolerance);
            var group = -1;

            for (var dx = -1; dx <= 1 && group < 0; dx++)
            for (var dy = -1; dy <= 1 && group < 0; dy++)
            for (var dz = -1; dz <= 1 && group < 0; dz++)
            {
                var key = CellKey(cx + dx, cy + dy, cz + dz);
                if (!cells.TryGetValue(key, out var occupants)) continue;
                for (var i = 0; i < occupants.Count; i++)
                    if ((vertices[occupants[i]] - point).sqrMagnitude <= squared)
                    {
                        group = groups[occupants[i]];
                        break;
                    }
            }

            if (group < 0) group = groupCount++;
            groups[v] = group;

            var own = CellKey(cx, cy, cz);
            if (!cells.TryGetValue(own, out var list))
            {
                list = new List<int>(2);
                cells[own] = list;
            }

            list.Add(v);
        }

        return groups;
    }

    private static long CellKey(int x, int y, int z) =>
        ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);

    private static void Count(Dictionary<long, int> edges, int[] groups, int from, int to)    {
        var a = groups[from];
        var b = groups[to];
        if (a == b || a < 0 || b < 0) return;

        var key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        edges.TryGetValue(key, out var count);
        edges[key] = count + 1;
    }

    private static void Link(Dictionary<int, List<int>> map, int from, int to)
    {
        if (!map.TryGetValue(from, out var list))
        {
            list = new List<int>(2);
            map[from] = list;
        }

        if (!list.Contains(to)) list.Add(to);
    }
}
