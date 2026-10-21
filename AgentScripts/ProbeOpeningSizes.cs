// ProbeOpeningSizes.cs
// Tracks each of the garment's openings across every fit pass and reports its circumference, so "the arm ring is
// collapsing" names the pass that collapses it instead of being argued from one render.
//
// The loops are found on the SOURCE mesh (open boundary edges over welded positions) and are then followed by their own
// vertex indices through the snapshots, so the same ring is measured at every step.
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ProbeOpeningSizes
{
    private const string Source =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_TShirt_HiRes/Model/Meshy_AI_White_T_Shirt_1018070503_texture.fbx";

    public static string Run()
    {
        var mesh = LoadMesh(Source);
        if (mesh == null) return "no mesh";

        if (!UmaBodyReference.TryLoad("HumanMale", out var body, out var bodyReason)) return "no body: " + bodyReason;
        if (!UmaRaceBonePose.TryLoad("HumanMale", out var pose, out var poseReason)) return "no skeleton: " + poseReason;
        if (!UmaFitRegionCatalog.TryResolve("Chest", pose, body, out var region, out var regionReason))
            return "no region: " + regionReason;

        var clearance = float.IsNaN(UmaFitToBodyStage.ClearanceOverrideMetres)
            ? UmaFitToBodyStage.DefaultClearance("Chest")
            : UmaFitToBodyStage.ClearanceOverrideMetres;

        var loops = FindLoops(mesh.vertices, mesh.triangles);
        var text = new StringBuilder();
        text.AppendLine("openings on the source: " + loops.Count + "   clearance " +
                        (clearance * 1000f).ToString("F1") + " mm");

        UmaGarmentFit.CapturePasses = true;
        List<UmaGarmentFit.PassSnapshot> passes;

        try
        {
            if (!UmaGarmentFit.TryFit(mesh.vertices, mesh.triangles, body, UmaBodySurfaceQuery.Build(body), clearance,
                    region, pose, false, out _, out var reason))
                return "fit failed: " + reason;

            passes = new List<UmaGarmentFit.PassSnapshot>(UmaGarmentFit.Snapshots);
        }
        finally
        {
            UmaGarmentFit.CapturePasses = false;
        }

        // Only the four real openings matter: hem, collar and the two sleeves, picked out by source perimeter.
        loops.Sort((a, b) => Perimeter(b, mesh.vertices).CompareTo(Perimeter(a, mesh.vertices)));
        var tracked = new List<List<int>>();
        for (var i = 0; i < loops.Count && tracked.Count < 4; i++) tracked.Add(loops[i]);

        // PERIMETER ALONE IS NOT ENOUGH, and that is what made this probe misleading: a ring keeps its circumference while
        // folding flat or collapsing onto the back. Area and planarity are what detect that.
        text.AppendLine();
        text.AppendLine("perimeter mm / enclosed area cm2 / planarity mm (max distance off the ring's best-fit plane)");
        text.AppendLine();

        for (var p = 0; p < passes.Count; p++)
        {
            text.AppendLine("--- " + passes[p].Label + " ---");
            for (var i = 0; i < tracked.Count; i++)
            {
                Shape(tracked[i], passes[p].Vertices, out var perimeter, out var area, out var planar, out var aspect);
                text.AppendLine("  ring " + (i + 1) + "  perim " + (perimeter * 1000f).ToString("F0").PadLeft(6) +
                                " mm   area " + (area * 10000f).ToString("F1").PadLeft(7) + " cm2   planar " +
                                (planar * 1000f).ToString("F1").PadLeft(6) + " mm   aspect " +
                                aspect.ToString("F2").PadLeft(6));
            }
        }

        return text.ToString();
    }

    /// <summary>
    ///     Enclosed area, planarity and in-plane aspect of a ring. AREA is what a collapse destroys first: folding a ring
    ///     flat keeps its perimeter and loses nearly all of its area, which is why perimeter reported "unchanged" while the
    ///     render showed the backside caving in.
    /// </summary>
    private static void Shape(List<int> loop, Vector3[] vertices, out float perimeter, out float area, out float planarity,
        out float aspect)
    {
        perimeter = Perimeter(loop, vertices);

        var centre = Vector3.zero;
        for (var i = 0; i < loop.Count; i++) centre += vertices[loop[i]];
        centre /= Mathf.Max(1, loop.Count);

        // Newell's method: the summed cross products give twice the projected area, and their direction is the ring's plane
        // normal - both without needing the loop to be exactly planar.
        var newell = Vector3.zero;
        for (var i = 0; i < loop.Count; i++)
        {
            var a = vertices[loop[i]] - centre;
            var b = vertices[loop[(i + 1) % loop.Count]] - centre;
            newell += Vector3.Cross(a, b);
        }

        area = newell.magnitude * 0.5f;

        var normal = newell.sqrMagnitude > 1e-12f ? newell.normalized : Vector3.up;
        planarity = 0f;
        var minU = float.MaxValue;
        var maxU = float.MinValue;
        var minV = float.MaxValue;
        var maxV = float.MinValue;

        var uAxis = Vector3.Cross(normal, Vector3.up);
        if (uAxis.sqrMagnitude < 1e-6f) uAxis = Vector3.Cross(normal, Vector3.right);
        uAxis.Normalize();
        var vAxis = Vector3.Cross(normal, uAxis);

        for (var i = 0; i < loop.Count; i++)
        {
            var offset = vertices[loop[i]] - centre;
            var height = Mathf.Abs(Vector3.Dot(offset, normal));
            if (height > planarity) planarity = height;

            var u = Vector3.Dot(offset, uAxis);
            var v = Vector3.Dot(offset, vAxis);
            if (u < minU) minU = u;
            if (u > maxU) maxU = u;
            if (v < minV) minV = v;
            if (v > maxV) maxV = v;
        }

        var width = Mathf.Max(1e-6f, maxU - minU);
        var height2 = Mathf.Max(1e-6f, maxV - minV);
        aspect = Mathf.Max(width, height2) / Mathf.Min(width, height2);
    }

    private static float Perimeter(List<int> loop, Vector3[] vertices)
    {
        var total = 0f;
        for (var i = 0; i < loop.Count; i++)
        {
            var a = loop[i];
            var b = loop[(i + 1) % loop.Count];
            if (a < 0 || b < 0 || a >= vertices.Length || b >= vertices.Length) continue;
            total += Vector3.Distance(vertices[a], vertices[b]);
        }

        return total;
    }

    /// <summary>Openings as loops of VERTEX INDICES (one representative per position), so they can be followed per pass.</summary>
    private static List<List<int>> FindLoops(Vector3[] vertices, int[] triangles)
    {
        var loops = new List<List<int>>();
        var groups = BuildGroups(vertices, 0.0002f, out var groupCount);

        var edges = new Dictionary<long, int>(triangles.Length);
        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            CountEdge(edges, groups, triangles[t], triangles[t + 1]);
            CountEdge(edges, groups, triangles[t + 1], triangles[t + 2]);
            CountEdge(edges, groups, triangles[t + 2], triangles[t]);
        }

        var neighbours = new Dictionary<int, List<int>>();
        foreach (var pair in edges)
        {
            if (pair.Value != 1) continue;
            var a = (int)(pair.Key >> 32);
            var b = (int)(pair.Key & 0xFFFFFFFF);
            Link(neighbours, a, b);
            Link(neighbours, b, a);
        }

        var representative = new int[groupCount];
        for (var i = 0; i < representative.Length; i++) representative[i] = -1;
        for (var v = 0; v < vertices.Length; v++)
            if (groups[v] >= 0 && representative[groups[v]] < 0)
                representative[groups[v]] = v;

        var visited = new HashSet<int>();
        foreach (var start in neighbours.Keys)
        {
            if (visited.Contains(start)) continue;

            var loop = new List<int>();
            var current = start;
            while (current >= 0 && visited.Add(current))
            {
                if (current < groupCount && representative[current] >= 0) loop.Add(representative[current]);

                var next = -1;
                var list = neighbours[current];
                for (var i = 0; i < list.Count; i++)
                    if (!visited.Contains(list[i]))
                    {
                        next = list[i];
                        break;
                    }

                current = next;
            }

            if (loop.Count >= 8) loops.Add(loop);
        }

        return loops;
    }

    private static void CountEdge(Dictionary<long, int> edges, int[] groups, int from, int to)
    {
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
}
