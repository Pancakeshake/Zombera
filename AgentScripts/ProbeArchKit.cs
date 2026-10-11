using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Measures the arch kit against the wall kit, so span maths is based on real geometry.
/// </summary>
/// <remarks>
///     Reports, per prefab: the root's authored transform, the combined renderer bounds (min/size) in
///     prefab-local space, and then each renderer's own mesh size and local position. The per-child
///     numbers are what matter for butting pieces together — an overall size of 3.0 could be either
///     -1.5..+1.5 (centre pivot) or 0..3 (edge pivot), and those need opposite offsets.
/// </remarks>
public static class ProbeArchKit
{
    private const string Dir = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts/";
    private static readonly StringBuilder Sb = new StringBuilder();

    private static readonly string[] Names =
    {
        "Arch_Kit_Standard_3m", "Arch_Kit_Left", "Arch_Kit_Middle", "Arch_Kit_Right", "Arch_Kit_Top_3m",
        "Wall", "Doorway", "Half_Wall"
    };

    public static void Run()
    {
        Sb.Clear();

        foreach (var n in Names)
            Measure(Dir + n + ".prefab");

        File.WriteAllText("artifacts/probe-archkit.txt", Sb.ToString());
        Debug.Log("ProbeArchKit wrote artifacts/probe-archkit.txt");
    }

    private static void Measure(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null)
        {
            Sb.AppendLine("== " + path + "  -- NOT FOUND ==");
            Sb.AppendLine();
            return;
        }

        var t = go.transform;
        Sb.AppendLine("== " + go.name + " ==");
        Sb.AppendLine("   root localPos=" + V(t.localPosition) + " localEuler=" + V(t.localEulerAngles) +
                      " localScale=" + V(t.localScale));

        var rends = go.GetComponentsInChildren<Renderer>(true);
        if (rends.Length == 0)
        {
            Sb.AppendLine("   (no renderers)");
            Sb.AppendLine();
            return;
        }

        var b = rends[0].bounds;
        for (var i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
        Sb.AppendLine("   COMBINED min=" + V(b.min) + " max=" + V(b.max) + " size=" + V(b.size));

        foreach (var r in rends)
        {
            var mf = r.GetComponent<MeshFilter>();
            var meshSize = mf != null && mf.sharedMesh != null
                ? V(mf.sharedMesh.bounds.size)
                : "(no mesh)";
            Sb.AppendLine("     - " + NodePath(go.transform, r.transform) +
                          "  localPos=" + V(r.transform.localPosition) +
                          " localScale=" + V(r.transform.localScale) +
                          " meshSize=" + meshSize +
                          " worldSize=" + V(r.bounds.size));
        }

        Sb.AppendLine();
    }

    private static string NodePath(Transform root, Transform t)
    {
        var parts = new List<string>();
        var cur = t;
        while (cur != null && cur != root)
        {
            parts.Insert(0, cur.name);
            cur = cur.parent;
        }
        return parts.Count == 0 ? "(root)" : string.Join("/", parts);
    }

    private static string V(Vector3 v) =>
        "(" + v.x.ToString("0.####") + ", " + v.y.ToString("0.####") + ", " + v.z.ToString("0.####") + ")";
}
