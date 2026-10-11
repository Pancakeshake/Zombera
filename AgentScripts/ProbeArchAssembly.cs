using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reads an arch assembly back as PILLARS, by placing each kit piece where the generated prefab put it
///     and collecting the low geometry it contributes.
/// </summary>
/// <remarks>
///     A piece position alone does not say whether a span is one opening or a run of columns; the pillars do.
///     Each kit piece is a pillar plus a lintel, so the pillars fall out of the local vertex extents once
///     every piece is transformed by its own placed position, yaw and pivot offset. This reads the assembly
///     rather than guessing at it: two pillars means one opening, four means a colonnade.
/// </remarks>
public static class ProbeArchAssembly
{
    private const float Cell = 3f;
    private const string Kit = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";

    private static readonly string Generated =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab";

    private static readonly string Corrected =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5_3 1.prefab";

    private static readonly StringBuilder Sb = new StringBuilder();

    public static void Run()
    {
        Sb.Clear();

        Report("GENERATED", Generated);
        Report("CORRECTED (yours)", Corrected);

        File.WriteAllText("artifacts/probe-archassembly.txt", Sb.ToString());
        Debug.Log("ProbeArchAssembly wrote artifacts/probe-archassembly.txt");
    }

    private static void Report(string label, string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Sb.AppendLine("=== " + label + "   " + Path.GetFileName(path) + "  loaded=" + (go != null));
        if (go == null)
        {
            Sb.AppendLine();
            return;
        }

        // Group arch pieces by the span they belong to, using the name's _a_b_ordinal_ prefix.
        var spans = new Dictionary<string, List<Transform>>();
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            if (!n.StartsWith("Arch_", System.StringComparison.Ordinal)) continue;
            if (n.IndexOf("Kit_", System.StringComparison.Ordinal) >= 0) continue;
            if (n.StartsWith("ArchHeader_", System.StringComparison.Ordinal)) continue;

            var parts = n.Split('_');
            if (parts.Length < 5) continue;
            var key = parts[1] + "_" + parts[2] + "_" + parts[3];

            if (!spans.TryGetValue(key, out var list)) spans[key] = list = new List<Transform>();
            list.Add(t);
        }

        if (spans.Count == 0)
        {
            Sb.AppendLine("  no arch pieces");
            Sb.AppendLine();
            return;
        }

        foreach (var kv in spans)
        {
            kv.Value.Sort((a, b) => a.localPosition.x.CompareTo(b.localPosition.x));

            var pillars = new List<float>();
            var lintels = new List<(float from, float to)>();
            var minX = float.MaxValue;
            var maxX = float.MinValue;

            foreach (var t in kv.Value)
            {
                var kit = KitPrefabOf(t);
                var (lo, hi) = LocalExtentOf(kit);
                if (lo > hi) continue;

                // Placed position is the piece's origin; its geometry runs lo..hi from there, flipped by yaw.
                var yaw = Mathf.Abs(Mathf.DeltaAngle(0f, t.localEulerAngles.y));
                var flipped = yaw >= 135f && yaw <= 225f;

                var start = t.localPosition.x + (flipped ? -hi : lo);
                var end = t.localPosition.x + (flipped ? -lo : hi);

                minX = Mathf.Min(minX, start);
                maxX = Mathf.Max(maxX, end);

                // Pillars: geometry that reaches down to the floor. Lintels: geometry only up high.
                var reach = ReachOf(kit);
                if (reach.low <= 0.01f)
                    foreach (var px in PillarXs(kit, t.localPosition.x, flipped, lo, hi))
                        pillars.Add(px);
                else
                    lintels.Add((start, end));
            }

            pillars.Sort();
            var merged = Merge(pillars, 0.45f);

            Sb.AppendLine("  span " + kv.Key + "  pieces=" + kv.Value.Count
                          + "  covers x[" + F(minX) + ".." + F(maxX) + "]");
            foreach (var t in kv.Value)
                Sb.AppendLine("      " + t.name.PadRight(22)
                              + " pos=" + F(t.localPosition.x).PadLeft(6)
                              + " yaw=" + t.localEulerAngles.y.ToString("0").PadLeft(4));

            Sb.AppendLine("      PILLARS at x = "
                          + (merged.Count == 0 ? "(none)" : string.Join(", ", merged.ConvertAll(F).ToArray()))
                          + "   count=" + merged.Count);
            Sb.AppendLine("      " + (merged.Count == 2
                ? "=> ONE opening"
                : merged.Count <= 1
                    ? "=> no clear opening"
                    : "=> " + merged.Count + " pillars: reads as " + (merged.Count / 2) + " openings"));
        }

        Sb.AppendLine();
    }

    /// <summary>
    ///     The kit prefab a placed arch object is an instance of.
    /// </summary>
    /// <remarks>
    ///     The placed objects are named <c>Arch_&lt;a&gt;_&lt;b&gt;_&lt;ordinal&gt;_&lt;index&gt;</c>, which is NOT a
    ///     prefab name — looking that up directly returns null and every extent came back inverted, printing
    ///     infinity for the span and "no pillars" for every assembly. The kit piece is instead read from the
    ///     instance's own prefab link.
    /// </remarks>
    private static GameObject KitPrefabOf(Transform placed)
    {
        var source = PrefabUtility.GetCorrespondingObjectFromSource(placed.gameObject);
        return source != null ? source : Find(placed.name);
    }

    /// <summary>X extents of a kit piece's mesh in its own local space.</summary>
    private static (float lo, float hi) LocalExtentOf(GameObject prefab)
    {
        if (prefab == null) return (1f, 0f);

        var lo = float.MaxValue;
        var hi = float.MinValue;

        foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var toPrefab = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices)
            {
                var p = toPrefab.MultiplyPoint3x4(v);
                lo = Mathf.Min(lo, p.x);
                hi = Mathf.Max(hi, p.x);
            }
        }

        return lo > hi ? (1f, 0f) : (lo, hi);
    }

    private static (float lo, float hi) LocalExtent(string pieceName) => LocalExtentOf(Find(pieceName));

    /// <summary>The lowest and highest Y a kit piece reaches.</summary>
    private static (float low, float high) ReachOf(GameObject prefab)
    {
        if (prefab == null) return (1f, 0f);

        var lo = float.MaxValue;
        var hi = float.MinValue;

        foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var toPrefab = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices)
            {
                var p = toPrefab.MultiplyPoint3x4(v);
                lo = Mathf.Min(lo, p.y);
                hi = Mathf.Max(hi, p.y);
            }
        }

        return lo > hi ? (1f, 0f) : (lo, hi);
    }

    /// <summary>
    ///     The X positions where a piece has geometry reaching the floor, in placed space.
    /// </summary>
    /// <remarks>
    ///     Read from the piece's own vertex columns rather than assumed: a Left piece has floor geometry at
    ///     its x=2.75 and x=3 columns only, a Right piece at x=0 and x=0.25, and a Standard at both ends. A
    ///     flipped piece maps local x to <c>origin + (hi - x)</c>, because the origin stays at the piece's
    ///     left edge while its geometry mirrors about that edge.
    /// </remarks>
    private static List<float> PillarXs(GameObject prefab, float origin, bool flipped, float lo, float hi)
    {
        var result = new List<float>();
        if (prefab == null) return result;

        var width = hi - lo;

        var columns = new SortedSet<float>();
        foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var toPrefab = prefab.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices)
            {
                var p = toPrefab.MultiplyPoint3x4(v);
                if (p.y <= 0.01f) columns.Add(Mathf.Round(p.x * 100f) / 100f);
            }
        }

        foreach (var c in columns)
        {
            // A turned piece mirrors its columns about its own origin, so local x maps to width - x.
            var local = flipped ? width - (c - lo) : c - lo;
            result.Add(origin + local);
        }

        return result;
    }

    private static List<float> Merge(List<float> sorted, float tol)
    {
        var merged = new List<float>();
        foreach (var x in sorted)
        {
            if (merged.Count > 0 && Mathf.Abs(x - merged[merged.Count - 1]) <= tol) continue;
            merged.Add(x);
        }

        return merged;
    }

    private static GameObject Find(string pieceName)
    {
        foreach (var guid in AssetDatabase.FindAssets(pieceName + " t:Prefab", new[] { Kit }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(path) == pieceName)
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        return null;
    }

    private static string F(float v) => v.ToString("0.##");
}
