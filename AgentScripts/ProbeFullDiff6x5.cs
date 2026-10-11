using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Full-hierarchy diff of the 6x5 wrong/correct pair: EVERY transform, not just IntWall_*.
/// </summary>
/// <remarks>
///     Earlier diffs compared only pieces named "IntWall_", so a fix applied to a perimeter wall, a
///     prop, a floor/ceiling piece, a room visual or a disabled object was invisible to them. This
///     compares every path in both prefabs plus activeSelf and the renderer material, and reports the
///     union of differences.
/// </remarks>
public static class ProbeFullDiff6x5
{
    private const string Wrong =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab";

    private const string Correct =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5 1.prefab";

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();
        var a = Map(Wrong);
        var b = Map(Correct);
        if (a == null || b == null)
        {
            Sb.AppendLine("MISSING wrong=" + (a != null) + " correct=" + (b != null));
            Flush();
            return;
        }

        Sb.AppendLine("objects: wrong=" + a.Count + "  correct=" + b.Count);

        var paths = new List<string>();
        foreach (var k in a.Keys) paths.Add(k);
        foreach (var k in b.Keys)
        {
            if (!a.ContainsKey(k)) paths.Add(k);
        }

        paths.Sort();

        var onlyWrong = 0;
        var onlyCorrect = 0;
        var diffs = 0;
        foreach (var p in paths)
        {
            var hasA = a.TryGetValue(p, out var ea);
            var hasB = b.TryGetValue(p, out var eb);
            if (hasA && !hasB)
            {
                onlyWrong++;
                Sb.AppendLine("ONLY-WRONG   " + p);
                continue;
            }

            if (!hasA && hasB)
            {
                onlyCorrect++;
                Sb.AppendLine("ONLY-CORRECT " + p);
                continue;
            }

            var reasons = new List<string>();
            var dp = ea.LocalPos - eb.LocalPos;
            if (dp.magnitude > 0.0005f)
                reasons.Add("pos d=(" + F(dp.x) + "," + F(dp.y) + "," + F(dp.z) + ")");
            if (Mathf.Abs(Mathf.DeltaAngle(ea.Yaw, eb.Yaw)) > 0.05f)
                reasons.Add("yaw " + F(ea.Yaw) + "->" + F(eb.Yaw));
            var ds = ea.LocalScale - eb.LocalScale;
            if (ds.magnitude > 0.0005f)
                reasons.Add("scale d=(" + F(ds.x) + "," + F(ds.y) + "," + F(ds.z) + ")");
            if (ea.Active != eb.Active) reasons.Add("active " + ea.Active + "->" + eb.Active);
            if (ea.Material != eb.Material) reasons.Add("material " + ea.Material + "->" + eb.Material);
            if (ea.Mesh != eb.Mesh) reasons.Add("mesh " + ea.Mesh + "->" + eb.Mesh);

            if (reasons.Count == 0) continue;

            diffs++;
            Sb.AppendLine("DIFF " + p);
            Sb.AppendLine("     " + string.Join(" | ", reasons));
            Sb.AppendLine("     wrong   pos=(" + F(ea.LocalPos.x) + "," + F(ea.LocalPos.y) + "," +
                          F(ea.LocalPos.z) + ")");
            Sb.AppendLine("     correct pos=(" + F(eb.LocalPos.x) + "," + F(eb.LocalPos.y) + "," +
                          F(eb.LocalPos.z) + ")");
        }

        Sb.AppendLine();
        Sb.AppendLine("SUMMARY onlyWrong=" + onlyWrong + " onlyCorrect=" + onlyCorrect + " changed=" + diffs);
        Flush();
    }

    private static void Flush()
    {
        File.WriteAllText("artifacts/probe-fulldiff6x5.txt", Sb.ToString());
        Debug.Log("ProbeFullDiff6x5 wrote artifacts/probe-fulldiff6x5.txt");
    }

    private static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static Dictionary<string, Entry> Map(string assetPath)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        if (go == null) return null;

        var map = new Dictionary<string, Entry>();
        var root = go.transform;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var r = t.GetComponent<MeshRenderer>();
            var mf = t.GetComponent<MeshFilter>();
            map[Path(t, root)] = new Entry
            {
                LocalPos = t.localPosition,
                Yaw = t.localEulerAngles.y,
                LocalScale = t.localScale,
                Active = t.gameObject.activeSelf,
                Material = r != null && r.sharedMaterial != null ? r.sharedMaterial.name : "-",
                Mesh = mf != null && mf.sharedMesh != null ? mf.sharedMesh.name : "-"
            };
        }

        return map;
    }

    /// <summary>
    ///     Path RELATIVE to the prefab root. Including the root's own name compared
    ///     "Residential_1_Bedroom_6x5/..." against "Residential_1_Bedroom_6x5 1/...", so nothing ever
    ///     matched and every object was reported as unique to one side.
    /// </summary>
    private static string Path(Transform t, Transform root)
    {
        if (t == root) return "(root)";

        var name = t.name;
        var p = t.parent;
        while (p != null && p != root)
        {
            name = p.name + "/" + name;
            p = p.parent;
        }

        return name;
    }

    private struct Entry
    {
        public Vector3 LocalPos;
        public float Yaw;
        public Vector3 LocalScale;
        public bool Active;
        public string Material;
        public string Mesh;
    }
}
