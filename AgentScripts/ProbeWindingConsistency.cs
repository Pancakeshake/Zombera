// ProbeWindingConsistency.cs
// Measures winding consistency the reference-free way: on a correctly wound closed surface every interior edge is
// traversed in OPPOSITE directions by its two triangles, and every edge traversed the SAME way by both is a genuine
// winding flip.
//
// The earlier centroid heuristic was rejected: a T-shirt's sleeves point away from the ARM, not from the shirt's centre, so
// that test called ~10% of faces inward on both the source and the fitted mesh and proved nothing.
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeWindingConsistency
{
    private const string Source =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_TShirt_HiRes/Model/Meshy_AI_White_T_Shirt_1018070503_texture.fbx";

    private const string Fitted =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_TShirt_HiRes/Model/Meshy_TShirt_HiRes_FittedAligned.asset";

    public static string Run()
    {
        var text = new StringBuilder();
        Report(text, "SOURCE", LoadMesh(Source));
        Report(text, "FITTED", AssetDatabase.LoadAssetAtPath<Mesh>(Fitted));
        return text.ToString();
    }

    private static Mesh LoadMesh(string path)
    {
        var direct = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (direct != null) return direct;

        var assets = AssetDatabase.LoadAllAssetsAtPath(path);
        for (var i = 0; i < assets.Length; i++)
            if (assets[i] is Mesh mesh)
                return mesh;

        return null;
    }

    private static void Report(StringBuilder text, string label, Mesh mesh)
    {
        if (mesh == null)
        {
            text.AppendLine(label + ": (mesh not found)");
            return;
        }

        var vertices = mesh.vertices;
        var triangles = mesh.triangles;
        var groups = BuildGroups(vertices, 0.0002f, out var groupCount);

        // key -> accumulated direction. +1 when the edge goes low->high, -1 when high->low, 0 when both.
        var directions = new Dictionary<long, int>(triangles.Length);

        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            AddEdge(directions, groups, triangles[t], triangles[t + 1]);
            AddEdge(directions, groups, triangles[t + 1], triangles[t + 2]);
            AddEdge(directions, groups, triangles[t + 2], triangles[t]);
        }

        var interior = 0;
        var consistent = 0;
        var flipped = 0;

        foreach (var pair in directions)
        {
            // +-2 means two triangles used the edge, both the same way; 0 means opposite ways (consistent).
            if (pair.Value == 0)
            {
                interior++;
                consistent++;
            }
            else if (Mathf.Abs(pair.Value) == 2)
            {
                interior++;
                flipped++;
            }
        }

        text.AppendLine(label + ": tris=" + (triangles.Length / 3) + " positions=" + groupCount +
                        " shared edges=" + interior + ", consistent=" + consistent + ", SAME-DIRECTION(flipped)=" + flipped +
                        " (" + (100f * flipped / Mathf.Max(1, interior)).ToString("F1") + "%)");
    }

    private static void AddEdge(Dictionary<long, int> directions, int[] groups, int from, int to)
    {
        var a = groups[from];
        var b = groups[to];
        if (a == b || a < 0 || b < 0) return;

        var key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        var direction = a < b ? 1 : -1;

        directions.TryGetValue(key, out var accumulated);
        directions[key] = accumulated + direction;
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
                if (!cells.TryGetValue(CellKey(cx + dx, cy + dy, cz + dz), out var occupants)) continue;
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
}
