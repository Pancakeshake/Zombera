// ProbeWeldKey.cs
// Answers ONE question before choosing a weld key: which attribute actually differs between the duplicated corners of the
// imported garment? The weld merged 22,399 -> 22,296 (0.5%), so the key is rejecting almost every pair, and guessing
// which of position/uv/normal is responsible would waste a full pipeline run per attempt.
//
// It counts DISTINCT tuples at several tolerances, so the answer is a number rather than an opinion.
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public static class ProbeWeldKey
{
    private const string MeshPath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/" +
        "Meshy_AI_White_T_Shirt_1017133504_texture 1.fbx";

    public static string Run()
    {
        var mesh = LoadFirstMesh(MeshPath);
        if (mesh == null) return "no mesh at " + MeshPath;

        var vertices = mesh.vertices;
        var uvs = mesh.uv;
        var normals = mesh.normals;
        var tangents = mesh.tangents;

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("mesh '" + mesh.name + "': " + vertices.Length + " vert(s), " + mesh.triangles.Length / 3 +
                      " tri(s)");
        sb.AppendLine("uv0=" + (uvs == null ? "null" : uvs.Length.ToString()) +
                      " normals=" + (normals == null ? "null" : normals.Length.ToString()) +
                      " tangents=" + (tangents == null ? "null" : tangents.Length.ToString()));

        sb.AppendLine("distinct positions (0.2 mm)   : " + Count(vertices, i => PosKey(vertices[i], 0.0002f)));
        sb.AppendLine("distinct pos+uv (1e-5)        : " +
                      Count(vertices, i => (PosKey(vertices[i], 0.0002f), UvKey(uvs, i, 1e-5f))));
        sb.AppendLine("distinct pos+normal (0.001)   : " +
                      Count(vertices, i => (PosKey(vertices[i], 0.0002f), NormalKey(normals, i, 0.001f))));
        sb.AppendLine("distinct pos+uv+normal        : " +
                      Count(vertices, i => (PosKey(vertices[i], 0.0002f), UvKey(uvs, i, 1e-5f), NormalKey(normals, i, 0.001f))));
        sb.AppendLine("distinct pos+normal (0.05)    : " +
                      Count(vertices, i => (PosKey(vertices[i], 0.0002f), NormalKey(normals, i, 0.05f))));

        // How many corners share a position at all - the upper bound on what any weld can achieve.
        var byPosition = new Dictionary<(int, int, int), int>();
        for (var v = 0; v < vertices.Length; v++)
        {
            var key = PosKey(vertices[v], 0.0002f);
            byPosition.TryGetValue(key, out var n);
            byPosition[key] = n + 1;
        }

        var shared = 0;
        var widest = 0;
        foreach (var pair in byPosition)
        {
            if (pair.Value > 1) shared++;
            if (pair.Value > widest) widest = pair.Value;
        }

        sb.AppendLine("positions shared by >1 corner : " + shared + " of " + byPosition.Count +
                      " (widest " + widest + " corners)");

        var directory = System.IO.Path.Combine(
            System.IO.Directory.GetParent(Application.dataPath)?.FullName ?? ".", "artifacts/uma-fit");
        System.IO.Directory.CreateDirectory(directory);
        System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "weld-key.txt"), sb.ToString());
        return sb.ToString();
    }

    private static Mesh LoadFirstMesh(string path)
    {
        var assets = AssetDatabase.LoadAllAssetsAtPath(path);
        for (var i = 0; i < assets.Length; i++)
            if (assets[i] is Mesh mesh && mesh.vertexCount > 0)
                return mesh;

        return null;
    }

    private static int Count<T>(Vector3[] vertices, System.Func<int, T> keyOf)
    {
        var set = new HashSet<T>();
        for (var i = 0; i < vertices.Length; i++) set.Add(keyOf(i));
        return set.Count;
    }

    private static (int, int, int) PosKey(Vector3 v, float tolerance) =>
        (Mathf.RoundToInt(v.x / tolerance), Mathf.RoundToInt(v.y / tolerance), Mathf.RoundToInt(v.z / tolerance));

    private static (int, int) UvKey(Vector2[] uvs, int index, float tolerance)
    {
        if (uvs == null || index >= uvs.Length) return (0, 0);

        var uv = uvs[index];
        return (Mathf.RoundToInt(uv.x / tolerance), Mathf.RoundToInt(uv.y / tolerance));
    }

    private static (int, int, int) NormalKey(Vector3[] normals, int index, float tolerance)
    {
        if (normals == null || index >= normals.Length) return (0, 0, 0);
        return PosKey(normals[index], tolerance);
    }
}

