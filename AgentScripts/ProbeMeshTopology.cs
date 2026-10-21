// ProbeMeshTopology.cs
// Tests whether the exploding garment is FRAGMENTED, which no measurement so far would have caught.
//
// WHY THIS IS NOW THE LEAD. Moving the slot's `umaBones` back to the exporter's values produced a byte-identical
// render, so the skeleton copy does not drive the worn result. Bind poses are already identical between the working
// T-Shirt and the exploding Shirt_White, weights are structurally similar, and both use four influences. What is
// left is the MESH.
//
// A garment made of many disconnected pieces looks perfect at rest - the pieces sit exactly where they belong - and
// then tears apart the moment a pose assigns neighbouring pieces to different bones. That signature matches
// everything observed: correct bind bounds, sane per-vertex weights, correct bind poses, and shards in the render.
// Shirt_White also carries 2.2x the vertices of the working T-Shirt (6169 vs 2753), which fragmentation would
// explain, since splitting a mesh duplicates vertices along every new seam.
//
// MEASURED, per slot: connected components (union-find over shared edges), how many are tiny loose fragments,
// duplicate vertices at the same position, and degenerate triangles.
//
// Runs as an EditorJobQueue job (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;

public static class ProbeMeshTopology
{
    private const string JobName = "probe-mesh-topology";
    private const string ReportRelative = "artifacts/uma-fit/mesh-topology.txt";

    private const string GoodSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/T-Shirt/UMA_T-shirt/T-shirt_slot.asset";
    private const string BadSlot =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_slot.asset";

    /// <summary>Two vertices closer than this are treated as the same authored point, in metres.</summary>
    private const float DuplicateEpsilon = 0.0001f;

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
            return "refused: " + error;

        return "queued: " + JobName + " (report: " + ReportRelative + ")";
    }

    private static EditorJobResult Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";

        try
        {
            var good = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(GoodSlot);
            var bad = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(BadSlot);
            if (good == null || good.meshData == null) return Fail(projectRoot, sb, "no slot at " + GoodSlot);
            if (bad == null || bad.meshData == null) return Fail(projectRoot, sb, "no slot at " + BadSlot);

            Report(sb, "T-Shirt (WORKS)", good.meshData);
            sb.AppendLine();
            Report(sb, "Shirt_White (EXPLODES)", bad.meshData);
            sb.AppendLine();

            // Confirms the earlier A/B actually landed, so "umaBones had no effect" is not a claim about a no-op.
            sb.AppendLine("=== umaBones state, current on disk ===");
            DescribeHips(sb, "T-Shirt", good.meshData);
            DescribeHips(sb, "Shirt_White", bad.meshData);

            Write(projectRoot, sb);
            return EditorJobResult.Success(sb.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(projectRoot, sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
    }

    private static void DescribeHips(StringBuilder sb, string title, UMAMeshData data)
    {
        if (data.umaBones == null)
        {
            sb.AppendLine("  " + title + ": no umaBones");
            return;
        }

        for (var i = 0; i < data.umaBones.Length; i++)
        {
            var bone = data.umaBones[i];
            if (bone == null || bone.name != "Hips") continue;
            sb.AppendLine("  " + title + ": Hips local position=" + Format(bone.position));
            return;
        }

        sb.AppendLine("  " + title + ": no Hips bone");
    }

    private static void Report(StringBuilder sb, string title, UMAMeshData data)
    {
        sb.AppendLine("=== " + title + " ===");

        var vertices = data.vertices;
        if (vertices == null || vertices.Length == 0)
        {
            sb.AppendLine("  no vertices");
            return;
        }

        var triangles = AllTriangles(data);
        if (triangles == null || triangles.Length < 3)
        {
            sb.AppendLine("  no triangles");
            return;
        }

        sb.AppendLine("  verts=" + vertices.Length + "  tris=" + (triangles.Length / 3));

        // --- duplicate authored points ------------------------------------------------------------------
        // A grid with a cell size of the epsilon makes this near-linear instead of O(n^2).
        var cell = DuplicateEpsilon;
        var buckets = new Dictionary<(int, int, int), int>();
        var duplicates = 0;
        for (var i = 0; i < vertices.Length; i++)
        {
            var key = ((int)Mathf.Floor(vertices[i].x / cell),
                (int)Mathf.Floor(vertices[i].y / cell),
                (int)Mathf.Floor(vertices[i].z / cell));

            if (buckets.TryGetValue(key, out var seen))
            {
                buckets[key] = seen + 1;
                duplicates++;
            }
            else
            {
                buckets[key] = 0;
            }
        }

        sb.AppendLine("  vertices sharing a grid cell with an earlier vertex: " + duplicates +
                      "  (" + (100f * duplicates / vertices.Length).ToString("F1") + "%)");

        // --- degenerate triangles -----------------------------------------------------------------------
        var degenerate = 0;
        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            var area = Vector3.Cross(
                vertices[triangles[t + 1]] - vertices[triangles[t]],
                vertices[triangles[t + 2]] - vertices[triangles[t]]).magnitude * 0.5f;
            if (area < 1e-9f) degenerate++;
        }

        sb.AppendLine("  degenerate (zero-area) triangles: " + degenerate);

        // --- connected components, union-find over shared edges ------------------------------------------
        var parent = new int[vertices.Length];
        for (var i = 0; i < parent.Length; i++) parent[i] = i;

        var used = new bool[vertices.Length];
        for (var t = 0; t + 2 < triangles.Length; t += 3)
        {
            used[triangles[t]] = true;
            used[triangles[t + 1]] = true;
            used[triangles[t + 2]] = true;
            Union(parent, triangles[t], triangles[t + 1]);
            Union(parent, triangles[t + 1], triangles[t + 2]);
            Union(parent, triangles[t + 2], triangles[t]);
        }

        var sizes = new Dictionary<int, int>();
        for (var i = 0; i < vertices.Length; i++)
        {
            if (!used[i]) continue;
            var root = Find(parent, i);
            sizes.TryGetValue(root, out var count);
            sizes[root] = count + 1;
        }

        var tiny = 0;
        var biggest = 0;
        var coveredByBiggest = 0;
        foreach (var pair in sizes)
        {
            if (pair.Value < 20) tiny++;
            if (pair.Value > biggest) biggest = pair.Value;
        }

        coveredByBiggest = biggest;

        sb.AppendLine("  connected components=" + sizes.Count +
                      "  largest=" + biggest + " verts  components under 20 verts=" + tiny);
        if (vertices.Length > 0)
            sb.AppendLine("  largest component covers " +
                          (100f * coveredByBiggest / vertices.Length).ToString("F1") + "% of vertices");

        // A shell is expected: one big component. Many similarly-sized pieces means the export fragmented it.
        if (sizes.Count > 1)
        {
            var list = new List<int>(sizes.Values);
            list.Sort();
            list.Reverse();
            var parts = new List<string>();
            for (var i = 0; i < Mathf.Min(10, list.Count); i++) parts.Add(list[i].ToString());
            sb.AppendLine("  largest component sizes: " + string.Join(", ", parts));
        }
    }

    /// <summary>
    ///     Concatenates every submesh's indices. UMAMeshData keeps triangles per submesh (SubMeshTriangles), each
    ///     with its own getBaseTriangles(), so there is no single array on the mesh data itself.
    /// </summary>
    private static int[] AllTriangles(UMAMeshData data)
    {
        if (data.submeshes == null || data.submeshes.Length == 0) return null;

        var total = 0;
        var parts = new int[data.submeshes.Length][];
        for (var i = 0; i < data.submeshes.Length; i++)
        {
            parts[i] = data.submeshes[i].getBaseTriangles();
            if (parts[i] != null) total += parts[i].Length;
        }

        var all = new int[total];
        var offset = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i] == null) continue;
            Array.Copy(parts[i], 0, all, offset, parts[i].Length);
            offset += parts[i].Length;
        }

        return all;
    }

    private static int Find(int[] parent, int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }

        return i;
    }

    private static void Union(int[] parent, int a, int b)
    {
        var ra = Find(parent, a);
        var rb = Find(parent, b);
        if (ra != rb) parent[rb] = ra;
    }

    private static string Format(Vector3 value) =>
        "(" + value.x.ToString("F4") + ", " + value.y.ToString("F4") + ", " + value.z.ToString("F4") + ")";

    private static EditorJobResult Fail(string projectRoot, StringBuilder sb, string error)
    {
        sb.AppendLine("FAILED: " + error);
        Write(projectRoot, sb);
        return EditorJobResult.Failure(error, sb.ToString());
    }

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, ReportRelative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
