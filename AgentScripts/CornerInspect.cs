// Side-by-side dump of the three corner prefabs, so the baked brown LEFT corner can be compared against the
// source RIGHT corner it was mirrored from, and against the white LEFT corner that is known to line up.
//
// The question this answers: the white left corner joins flush and the brown baked left corner lands one whole
// piece-depth away. Is that the MESH sitting at an offset inside the prefab, or the SOCKETS being at the wrong
// place, or a child transform carrying a rotation?
//
// Prints, per prefab: every child transform's local TRS, every MeshFilter's mesh name + vertex count + bounds,
// and every socket's local pose (position, euler, forward, right). Nothing is modified.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class CornerInspect
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

    private static readonly string[] Targets =
    {
        "Left_Corner_070x069x080_Orange",     // BAKED - the one that does not line up
        "Right_Corner_070x069x080_Orange_b",  // the source it was mirrored from
        "Left_Corner_082x082x071_White_d",    // the white left corner that lines up flush
        "Right_Corner_082x082x071_White",     // white right, for symmetry
    };

    public static string Run()
    {
        var report = new StringBuilder(4096);

        foreach (var name in Targets)
        {
            var path = PathOf(name);
            if (path == null)
            {
                report.AppendLine($"== {name}: NOT FOUND ==");
                continue;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Inspect(prefab, path, report);
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/corner-inspect.txt", report.ToString());
        return "wrote artifacts/corner-inspect.txt\n" + report;
    }

    private static void Inspect(GameObject prefab, string path, StringBuilder report)
    {
        report.AppendLine($"== {prefab.name}  [{path}]");
        report.AppendLine($"   guid {AssetDatabase.AssetPathToGUID(path)}");

        Walk(prefab.transform, 0, report);

        report.AppendLine("   -- sockets (direct children)");
        foreach (var child in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (child == prefab.transform || !child.name.StartsWith("SnapSocket"))
                continue;

            var isDirect = child.parent == prefab.transform;
            report.AppendLine($"      {child.name}{(isDirect ? "" : "  (NESTED!)")} " +
                              $"local {Vec(child.localPosition)} euler {child.localEulerAngles.ToString("F2")} " +
                              $"fwd {Vec(child.forward)} right {Vec(child.right)}");
        }

        report.AppendLine();
    }

    private static void Walk(Transform t, int depth, StringBuilder report)
    {
        var pad = new string(' ', 3 + depth * 2);
        var mesh = t.GetComponent<MeshFilter>();
        var meshText = "";

        if (mesh != null && mesh.sharedMesh != null)
        {
            var b = mesh.sharedMesh.bounds;
            meshText = $"  mesh '{mesh.sharedMesh.name}' v{mesh.sharedMesh.vertexCount} " +
                       $"centre {Vec(b.center)} size {Vec(b.size)}";
        }

        report.AppendLine($"{pad}{t.name}  localPos {Vec(t.localPosition)} localRot " +
                          $"{t.localEulerAngles.ToString("F2")} localScale {Vec(t.localScale)}{meshText}");

        foreach (Transform child in t)
            Walk(child, depth + 1, report);
    }

    private static string Vec(Vector3 v) => $"({v.x:F4}, {v.y:F4}, {v.z:F4})";

    private static string PathOf(string name)
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == name)
                return path;
        }

        return null;
    }
}
