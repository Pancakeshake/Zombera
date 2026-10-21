// ProbeMeshCracks.cs
// Measures the three things that can open a visible crack in a worn garment, on the PERSISTED slot data rather than on
// a render: (1) coincident vertex pairs whose skin weights differ, (2) how many open boundary loops the mesh has and how
// long each one is, and (3) how many boundary edges sit on duplicated vertices (a seam) rather than on a real opening.
//
// Why this exists: the worn render shows dark seams across the chest and a split at the shoulder, and a picture cannot
// say whether that is geometry (the shirt is not stitched there) or skinning (two coincident vertices drift apart under
// the pose). The two have completely different fixes, so it is measured before anything is changed.
//
// WHY REFLECTION. The slot asset is a SlotDataAsset whose mesh lives in a serialized UMA.UMAMeshData, and UMA ships as
// a compiled assembly here, so the field types are read rather than referenced. That also keeps the probe compiling if
// UMA renames a field - it reports "NULL" instead of failing to build.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeMeshCracks
{
    private const string SlotAsset =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/UMA_Meshy_Test_TShirt/" +
        "Meshy_Test_TShirt_slot.asset";

    /// <summary>Two vertices closer than this are the same point as far as the fit's weld is concerned (0.2 mm).</summary>
    private const float CoincidentMetres = 0.0002f;

    /// <summary>Below this a weight difference cannot move a vertex noticeably; above it, it can open the surface.</summary>
    private const float WeightTolerance = 0.001f;

    private struct Influence
    {
        public int bone0, bone1, bone2, bone3;
        public float weight0, weight1, weight2, weight3;
    }

    public static string Run()
    {
        var sb = new StringBuilder();

        var slot = AssetDatabase.LoadMainAssetAtPath(SlotAsset);
        sb.AppendLine("slot asset: " + SlotAsset);
        sb.AppendLine("  main object: " + (slot == null ? "NULL" : slot.GetType().FullName));

        if (slot == null)
            return Finish(sb);

        var meshData = Field(slot, "meshData");
        sb.AppendLine("  meshData: " + (meshData == null ? "NULL" : meshData.GetType().FullName));
        if (meshData == null)
            return Finish(sb);

        var vertices = Field(meshData, "vertices") as Vector3[];
        var triangles = ReadTriangles(meshData);
        var weights = ReadWeights(meshData);

        sb.AppendLine("  vertices: " + (vertices == null ? "NULL" : vertices.Length.ToString()));
        sb.AppendLine("  triangles: " + triangles.Length / 3);
        sb.AppendLine("  bone weights: " + weights.Length);

        if (vertices == null || vertices.Length == 0 || triangles.Length == 0)
            return Finish(sb);

        var groups = Group(vertices, out var groupCount);
        var members = new List<int>[groupCount];
        for (var g = 0; g < groupCount; g++) members[g] = new List<int>(1);
        for (var v = 0; v < vertices.Length; v++) members[groups[v]].Add(v);

        sb.AppendLine("positions: " + groupCount + " unique point(s); " + (vertices.Length - groupCount) +
                      " duplicate vert(s)");

        ReportWeightAgreement(weights, members, sb);
        ReportBoundaries(triangles, vertices, groups, members, sb);
        ReportExtremeEdges(triangles, vertices, sb);
        ReportShading(Field(meshData, "normals") as Vector3[], triangles, vertices, sb);

        return Finish(sb);
    }

    /// <summary>
    ///     Whether the shipped normals actually shade smoothly. A triangle whose three corner normals are IDENTICAL is
    ///     flat-shaded by definition, whatever the pipeline believes it wrote - which is what a facet with a hard edge
    ///     and a constant interior looks like on a render.
    /// </summary>
    private static void ReportShading(
        Vector3[] normals, int[] triangles, Vector3[] vertices, StringBuilder sb)
    {
        if (normals == null || normals.Length != vertices.Length)
        {
            sb.AppendLine("shading: no normals to inspect (" + (normals == null ? "null" : normals.Length + " of " +
                vertices.Length) + ")");
            return;
        }

        var flat = 0;
        var sharp = 0;
        var smooth = 0;
        var worstAngle = 0f;

        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            var a = normals[triangles[t]];
            var b = normals[triangles[t + 1]];
            var c = normals[triangles[t + 2]];

            var angle = Mathf.Max(
                Vector3.Angle(a, b),
                Mathf.Max(Vector3.Angle(b, c), Vector3.Angle(c, a)));

            if (angle > worstAngle) worstAngle = angle;

            if (angle < 0.5f) flat++;
            else if (angle > 12f) sharp++;
            else smooth++;
        }

        sb.AppendLine("shading: " + flat + " flat-shaded triangle(s), " + smooth + " gently varying, " + sharp +
                      " with >12 deg between corner normals (worst " + worstAngle.ToString("F1") + " deg)");
    }

    /// <summary>
    ///     The longest edges in the mesh. A thin spike on a render is a sliver triangle, which shows up here as an edge
    ///     far longer than its neighbours' - so this says whether the sleeves' artefacts are geometry or shading.
    /// </summary>
    private static void ReportExtremeEdges(int[] triangles, Vector3[] vertices, StringBuilder sb)
    {
        var edges = new Dictionary<long, float>(triangles.Length);
        var median = new List<float>(triangles.Length);

        for (var t = 0; t + 2 < triangles.Length; t += 3)
            for (var k = 0; k < 3; k++)
            {
                var a = triangles[t + k];
                var b = triangles[t + (k + 1) % 3];
                if (a == b) continue;

                var key = EdgeKey(a, b, vertices.Length);
                var length = Vector3.Distance(vertices[a], vertices[b]);
                if (edges.ContainsKey(key)) continue;

                edges[key] = length;
                median.Add(length);
            }

        if (median.Count == 0) return;

        median.Sort();
        var p50 = median[median.Count / 2];
        var p99 = median[Mathf.Min(median.Count - 1, (int)(median.Count * 0.99f))];

        var longEdges = 0;
        var longest = 0f;
        var worst = new List<KeyValuePair<long, float>>(edges);
        worst.Sort((a, b) => b.Value.CompareTo(a.Value));

        foreach (var pair in edges)
        {
            if (pair.Value > p50 * 4f) longEdges++;
            if (pair.Value > longest) longest = pair.Value;
        }

        sb.AppendLine("edges: median " + p50.ToString("F4") + " m, p99 " + p99.ToString("F4") + " m, longest " +
                      longest.ToString("F4") + " m; " + longEdges + " edge(s) over 4x the median");

        var count = Mathf.Min(8, worst.Count);
        for (var i = 0; i < count; i++)
        {
            var a = vertices[(int)(worst[i].Key / vertices.Length)];
            var b = vertices[(int)(worst[i].Key % vertices.Length)];
            sb.AppendLine("  longest " + i + ": " + worst[i].Value.ToString("F4") + " m  " + Format(a) + " -> " +
                          Format(b));
        }
    }

    // ------------------------------------------------------------------ weight agreement
    private static void ReportWeightAgreement(Influence[] weights, List<int>[] members, StringBuilder sb)
    {
        if (weights.Length == 0)
        {
            sb.AppendLine("weights across seams: NOT MEASURED (the slot carries no per-vertex boneWeight array)");
            return;
        }

        var worst = 0f;
        var mismatched = 0;
        var shared = 0;

        for (var g = 0; g < members.Length; g++)
        {
            var list = members[g];
            if (list.Count < 2) continue;

            var top = list.Count > 8 ? 8 : list.Count;
            var reference = weights[list[0]];
            var differs = false;

            for (var m = 1; m < top; m++)
            {
                var difference = Difference(reference, weights[list[m]]);
                if (difference > worst) worst = difference;
                if (difference > WeightTolerance) differs = true;
            }

            shared++;
            if (differs) mismatched++;
        }

        sb.AppendLine("weights across seams: " + mismatched + " of " + shared +
                      " shared point(s) have members with DIFFERENT weights; worst delta = " + worst.ToString("F4"));
    }

    // ------------------------------------------------------------------ open boundaries
    private static void ReportBoundaries(
        int[] triangles, Vector3[] vertices, int[] groups, List<int>[] members, StringBuilder sb)
    {
        var edges = new Dictionary<long, int>(triangles.Length);

        for (var t = 0; t + 2 < triangles.Length; t += 3)
            for (var k = 0; k < 3; k++)
            {
                var a = triangles[t + k];
                var b = triangles[t + (k + 1) % 3];
                if (a == b) continue;
                if (a < 0 || b < 0 || a >= vertices.Length || b >= vertices.Length) continue;

                var key = EdgeKey(a, b, vertices.Length);
                edges.TryGetValue(key, out var count);
                edges[key] = count + 1;
            }

        var boundary = new List<long>(256);
        var nonManifold = 0;
        foreach (var pair in edges)
        {
            if (pair.Value == 1) boundary.Add(pair.Key);
            else if (pair.Value > 2) nonManifold++;
        }

        var length = 0f;
        var onDuplicate = 0;
        for (var i = 0; i < boundary.Count; i++)
        {
            var a = (int)(boundary[i] / vertices.Length);
            var b = (int)(boundary[i] % vertices.Length);
            length += Vector3.Distance(vertices[a], vertices[b]);
            if (members[groups[a]].Count > 1 || members[groups[b]].Count > 1) onDuplicate++;
        }

        sb.AppendLine("edges: " + edges.Count + " total, " + boundary.Count + " open boundary, " + nonManifold +
                      " non-manifold (>2 faces)");
        sb.AppendLine("boundary: " + length.ToString("F4") + " m total, " + onDuplicate +
                      " edge(s) sit on duplicated vertices (a SEAM, not a hole)");

        ReportLoops(boundary, vertices, sb);
    }

    /// <summary>
    ///     Splits the open boundary into connected loops. A shirt should have four - collar, two cuffs, hem. Anything
    ///     beyond that is either a hole in the source mesh or a place where the surface was cut and never stitched.
    /// </summary>
    private static void ReportLoops(List<long> boundary, Vector3[] vertices, StringBuilder sb)
    {
        if (boundary.Count == 0)
        {
            sb.AppendLine("loops: none - the mesh reads as closed");
            return;
        }

        var parent = new Dictionary<int, int>(boundary.Count * 2);

        int Find(int x)
        {
            if (!parent.TryGetValue(x, out var p))
            {
                parent[x] = x;
                return x;
            }

            if (p == x) return x;

            var root = Find(p);
            parent[x] = root;
            return root;
        }

        void Union(int a, int b)
        {
            if (!parent.ContainsKey(a)) parent[a] = a;
            if (!parent.ContainsKey(b)) parent[b] = b;

            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb) parent[ra] = rb;
        }

        for (var i = 0; i < boundary.Count; i++)
            Union((int)(boundary[i] / vertices.Length), (int)(boundary[i] % vertices.Length));

        var loops = new Dictionary<int, List<long>>();
        for (var i = 0; i < boundary.Count; i++)
        {
            var root = Find((int)(boundary[i] / vertices.Length));
            if (!loops.TryGetValue(root, out var list))
            {
                list = new List<long>(8);
                loops[root] = list;
            }

            list.Add(boundary[i]);
        }

        sb.AppendLine("loops: " + loops.Count + " open boundary loop(s)");

        var ordered = new List<KeyValuePair<int, List<long>>>(loops);
        ordered.Sort((a, b) => b.Value.Count.CompareTo(a.Value.Count));

        for (var l = 0; l < ordered.Count && l < 14; l++)
        {
            var edgeList = ordered[l].Value;
            var total = 0f;
            var centre = Vector3.zero;

            for (var i = 0; i < edgeList.Count; i++)
            {
                var a = (int)(edgeList[i] / vertices.Length);
                var b = (int)(edgeList[i] % vertices.Length);
                total += Vector3.Distance(vertices[a], vertices[b]);
                centre += (vertices[a] + vertices[b]) * 0.5f;
            }

            centre /= Mathf.Max(1, edgeList.Count);
            sb.AppendLine("  loop " + l + ": " + edgeList.Count + " edge(s), " + total.ToString("F3") + " m, centre " +
                          Format(centre));
        }
    }

    // ------------------------------------------------------------------ reading the slot
    private static int[] ReadTriangles(object meshData)
    {
        if (Field(meshData, "submeshes") is not Array submeshes) return Array.Empty<int>();

        var result = new List<int>(4096);
        for (var i = 0; i < submeshes.Length; i++)
        {
            var item = submeshes.GetValue(i);
            if (Field(item, "triangles") is int[] meshTriangles) result.AddRange(meshTriangles);
        }

        return result.ToArray();
    }

    private static Influence[] ReadWeights(object meshData)
    {
        // The legacy array carries one UMABoneWeight per vertex with exactly four slots, which is the only layout
        // that can be compared vertex-to-vertex. ManagedBoneWeights is FLATTENED by ManagedBonesPerVertex and does
        // not align with the vertex list, so using it here would compare the wrong vertices to each other.
        if (Field(meshData, "boneWeights") is not Array legacy || legacy.Length == 0)
            return Array.Empty<Influence>();

        var result = new Influence[legacy.Length];
        for (var i = 0; i < legacy.Length; i++)
        {
            var item = legacy.GetValue(i);
            result[i] = new Influence
            {
                bone0 = Int(item, "boneIndex0"),
                bone1 = Int(item, "boneIndex1"),
                bone2 = Int(item, "boneIndex2"),
                bone3 = Int(item, "boneIndex3"),
                weight0 = Float(item, "weight0"),
                weight1 = Float(item, "weight1"),
                weight2 = Float(item, "weight2"),
                weight3 = Float(item, "weight3")
            };
        }

        return result;
    }

    private static float Difference(Influence a, Influence b)
    {
        var delta = new Dictionary<int, float>(8);
        Accumulate(delta, a, 1f);
        Accumulate(delta, b, -1f);

        var worst = 0f;
        foreach (var pair in delta)
            if (Mathf.Abs(pair.Value) > worst)
                worst = Mathf.Abs(pair.Value);
        return worst;
    }

    private static void Accumulate(Dictionary<int, float> delta, Influence influence, float sign)
    {
        Add(delta, influence.bone0, sign * influence.weight0);
        Add(delta, influence.bone1, sign * influence.weight1);
        Add(delta, influence.bone2, sign * influence.weight2);
        Add(delta, influence.bone3, sign * influence.weight3);
    }

    private static void Add(Dictionary<int, float> delta, int boneIndex, float weight)
    {
        if (Mathf.Abs(weight) <= 0f) return;
        delta.TryGetValue(boneIndex, out var existing);
        delta[boneIndex] = existing + weight;
    }

    // ------------------------------------------------------------------ grouping
    /// <summary>Groups coincident vertices, checking the 26 neighbouring cells so rounding cannot split a group.</summary>
    private static int[] Group(Vector3[] vertices, out int groupCount)
    {
        var cell = Mathf.Max(CoincidentMetres, 1e-5f);
        var cells = new Dictionary<long, List<int>>();
        var groups = new int[vertices.Length];
        var tolerance = CoincidentMetres * CoincidentMetres;
        groupCount = 0;

        for (var v = 0; v < vertices.Length; v++)
        {
            var point = vertices[v];
            var cx = Mathf.FloorToInt(point.x / cell);
            var cy = Mathf.FloorToInt(point.y / cell);
            var cz = Mathf.FloorToInt(point.z / cell);
            var group = -1;

            for (var dx = -1; dx <= 1 && group < 0; dx++)
            for (var dy = -1; dy <= 1 && group < 0; dy++)
            for (var dz = -1; dz <= 1 && group < 0; dz++)
            {
                if (!cells.TryGetValue(CellKey(cx + dx, cy + dy, cz + dz), out var list)) continue;

                for (var i = 0; i < list.Count; i++)
                    if ((vertices[list[i]] - point).sqrMagnitude <= tolerance)
                    {
                        group = groups[list[i]];
                        break;
                    }
            }

            if (group < 0) group = groupCount++;

            groups[v] = group;
            var own = CellKey(cx, cy, cz);
            if (!cells.TryGetValue(own, out var ownList))
            {
                ownList = new List<int>(2);
                cells[own] = ownList;
            }

            ownList.Add(v);
        }

        return groups;
    }

    // ------------------------------------------------------------------ reflection helpers
    private static object Field(object target, string name)
    {
        if (target == null) return null;

        var field = target.GetType().GetField(name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        return field == null ? null : field.GetValue(target);
    }

    private static int Int(object target, string name) => Field(target, name) is int value ? value : 0;

    private static float Float(object target, string name) => Field(target, name) is float value ? value : 0f;

    private static string Finish(StringBuilder sb)
    {
        var directory = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", "artifacts/uma-fit");
        Directory.CreateDirectory(directory);

        // Did the FITTER create the slivers, or did they arrive with the decimated mesh? The two meshes are compared
        // directly rather than reasoned about, because "the fit tears it" and "it was always torn" need opposite fixes.
        CompareSourceMeshes(sb);

        File.WriteAllText(Path.Combine(directory, "cracks.txt"), sb.ToString());
        return sb.ToString();
    }

    private static void CompareSourceMeshes(StringBuilder sb)
    {
        var paths = new[]
        {
            "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/Meshy_Test_TShirt_Fitted.asset",
            "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/Meshy_Test_TShirt_FittedAligned.asset"
        };

        sb.AppendLine();

        for (var i = 0; i < paths.Length; i++)
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(paths[i]);
            if (mesh == null)
            {
                sb.AppendLine("compare: no Mesh at " + paths[i]);
                continue;
            }

            EdgeStats(mesh.vertices, mesh.triangles, Path.GetFileName(paths[i]), sb);
        }
    }

    private static void EdgeStats(Vector3[] vertices, int[] triangles, string label, StringBuilder sb)
    {
        var lengths = new List<float>(triangles.Length);

        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            lengths.Add(Vector3.Distance(vertices[triangles[t]], vertices[triangles[t + 1]]));
            lengths.Add(Vector3.Distance(vertices[triangles[t + 1]], vertices[triangles[t + 2]]));
            lengths.Add(Vector3.Distance(vertices[triangles[t + 2]], vertices[triangles[t]]));
        }

        if (lengths.Count == 0) return;

        lengths.Sort();
        var over = 0;
        for (var i = 0; i < lengths.Count; i++)
            if (lengths[i] > 0.05f)
                over++;

        sb.AppendLine(label + ": " + vertices.Length + " vert(s), " + triangles.Length / 3 + " tri(s), median edge " +
                      lengths[lengths.Count / 2].ToString("F4") + " m, longest " +
                      lengths[lengths.Count - 1].ToString("F4") + " m, " + over + " edge(s) over 5 cm");
    }

    private static string Format(Vector3 value) =>
        "(" + value.x.ToString("F2") + ", " + value.y.ToString("F2") + ", " + value.z.ToString("F2") + ")";

    private static long EdgeKey(int a, int b, int vertexCount) =>
        a < b ? (long)a * vertexCount + b : (long)b * vertexCount + a;

    private static long CellKey(int x, int y, int z) =>
        ((long)(x & 0x1FFFFF) << 42) | ((long)(y & 0x1FFFFF) << 21) | (long)(z & 0x1FFFFF);
}
