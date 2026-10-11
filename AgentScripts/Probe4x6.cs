using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

// Reports a NAMED prefab's interior pieces against its own footprint centre, and diffs two named files.
//
// Written for a 4x6 where BOTH files are reported correct, so the useful output is what each contains and
// how they differ — plus, for each piece, whether its seam lies on the footprint centre line and whether
// it was pulled. That is the question left open by the 4x4 and 6x4 disagreeing about centre-line pieces.
public static class Probe4x6
{
    private static readonly string[] Paths =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/Residential_1_Bedroom_4x6 1.prefab"
    };

    public static string Run()
    {
        var sb = new StringBuilder();

        var loaded = new List<(string label, GameObject go)>();
        foreach (var p in Paths)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
            sb.Append(go != null ? "loaded  " : "MISSING ").Append(p).Append('\n');
            if (go != null) loaded.Add((System.IO.Path.GetFileName(p), go));
        }
        if (loaded.Count == 0) return sb.ToString();

        foreach (var (label, go) in loaded)
        {
            sb.Append("\n=== ").Append(label).Append(" ===\n");

            // Footprint centre from the perimeter.
            var minX = float.MaxValue; var maxX = float.MinValue;
            var minZ = float.MaxValue; var maxZ = float.MinValue;
            var walls = new List<(string name, bool alongZ, float line, float lo, float hi)>();

            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                var mf = t.GetComponentInChildren<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;

                var isShell = t.name.StartsWith("Wall_L", StringComparison.Ordinal);
                var isInt = t.name.StartsWith("IntWall", StringComparison.Ordinal);
                if (!isShell && !isInt) continue;

                var size = mf.sharedMesh.bounds.size;
                var world = t.rotation * size;
                var alongZ = Mathf.Abs(world.z) > Mathf.Abs(world.x);
                var halfLong = Mathf.Max(size.x, size.z) * 0.5f;
                var halfThick = Mathf.Min(size.x, size.z) * 0.5f;

                var line = alongZ ? t.localPosition.x : t.localPosition.z;
                var centre = alongZ ? t.localPosition.z : t.localPosition.x;

                if (isShell)
                {
                    minX = Mathf.Min(minX, alongZ ? line : centre - halfLong);
                    maxX = Mathf.Max(maxX, alongZ ? line : centre + halfLong);
                    minZ = Mathf.Min(minZ, alongZ ? centre - halfLong : line);
                    maxZ = Mathf.Max(maxZ, alongZ ? centre + halfLong : line);
                }
                else
                {
                    walls.Add((t.name, alongZ, line, centre - halfLong, centre + halfLong));
                }

                _ = halfThick;
            }

            var cX = (minX + maxX) * 0.5f;
            var cZ = (minZ + maxZ) * 0.5f;
            sb.Append("perimeter x ").Append(minX.ToString("F1")).Append("..").Append(maxX.ToString("F1"))
              .Append("  z ").Append(minZ.ToString("F1")).Append("..").Append(maxZ.ToString("F1")).Append('\n');
            sb.Append("centre (").Append(cX.ToString("F1")).Append(", ").Append(cZ.ToString("F1")).Append(")\n");

            sb.Append("\npiece                       axis    thickness@  seam   offset   onCentre?   run\n");
            foreach (var w in walls)
            {
                var centre = w.alongZ ? cX : cZ;
                var seam = Mathf.Round(w.line / 1.5f) * 1.5f;
                var offset = w.line - seam;
                var onCentre = Mathf.Abs(seam - centre) < 0.001f;

                sb.Append("  ").Append(w.name.PadRight(26))
                  .Append(w.alongZ ? "alongZ " : "alongX ")
                  .Append((w.alongZ ? "x=" : "z=")).Append(w.line.ToString("F3").PadLeft(8))
                  .Append(seam.ToString("F2").PadLeft(7))
                  .Append(offset.ToString("+0.000;-0.000;0.000").PadLeft(9))
                  .Append(onCentre ? "   ON CENTRE" : "            ")
                  .Append("   ").Append(w.lo.ToString("F2")).Append("..").Append(w.hi.ToString("F2"))
                  .Append('\n');
            }
        }

        // Diff the two files.
        if (loaded.Count == 2)
        {
            sb.Append("\n=== DIFF ===\n");
            var a = Flatten(loaded[0].go);
            var b = Flatten(loaded[1].go);
            var moved = 0;
            foreach (var kv in a)
            {
                if (!b.TryGetValue(kv.Key, out var after)) continue;
                var d = after.localPosition - kv.Value.localPosition;
                if (Mathf.Abs(d.x) < 1e-6f && Mathf.Abs(d.z) < 1e-6f) continue;
                moved++;
                sb.Append("  ").Append(kv.Key.Replace("Walls/Internal/", "I/").PadRight(46))
                  .Append("(").Append(kv.Value.localPosition.x.ToString("F3")).Append(", ")
                  .Append(kv.Value.localPosition.z.ToString("F3")).Append(") -> (")
                  .Append(after.localPosition.x.ToString("F3")).Append(", ")
                  .Append(after.localPosition.z.ToString("F3")).Append(")  delta (")
                  .Append(d.x.ToString("+0.000;-0.000;0.000")).Append(", ")
                  .Append(d.z.ToString("+0.000;-0.000;0.000")).Append(")\n");
            }
            if (moved == 0) sb.Append("  (no position differences)\n");
            sb.Append("moved=").Append(moved).Append('\n');
        }

        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-4x6.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[Probe4x6] wrote " + outPath);
        return sb.ToString();
    }

    private static Dictionary<string, Transform> Flatten(GameObject root)
    {
        var map = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            var path = PathOf(t, root.transform);
            if (path.Length > 0 && !map.ContainsKey(path)) map[path] = t;
        }
        return map;
    }

    private static string PathOf(Transform t, Transform root)
    {
        if (t == root) return string.Empty;
        var sb = new StringBuilder(t.name);
        var p = t.parent;
        while (p != null && p != root)
        {
            sb.Insert(0, '/').Insert(0, p.name);
            p = p.parent;
        }
        return sb.ToString();
    }
}
