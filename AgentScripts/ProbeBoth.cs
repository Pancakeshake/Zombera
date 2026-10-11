using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

// Full unfiltered diff of two prefabs, plus each file's interior piece positions.
//
// Written for a pair where BOTH files are reported wrong, so there is no reference to diff against — the
// useful output is what each file actually contains and how the two differ from one another.
public static class ProbeBoth
{
    private static readonly string[] Paths =
    {
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x4/Residential_1_Bedroom_4x4.prefab",
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x4/Residential_1_Bedroom_4x4 1.prefab"
    };

    public static string Run()
    {
        var sb = new StringBuilder();

        for (var i = 0; i < Paths.Length; i++)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(Paths[i]);
            sb.Append("\n=== ").Append(System.IO.Path.GetFileName(Paths[i]))
              .Append(go == null ? "  NOT FOUND" : string.Empty).Append(" ===\n");
            if (go == null) continue;

            sb.Append("room volumes:\n");
            foreach (var rv in go.GetComponentsInChildren<Zombera.Data.RoomVolume>(true))
                sb.Append("  ").Append(rv.name.PadRight(18))
                  .Append(" x ").Append(rv.boundsMin.x.ToString("F1")).Append("..")
                  .Append(rv.boundsMax.x.ToString("F1"))
                  .Append("  z ").Append(rv.boundsMin.z.ToString("F1")).Append("..")
                  .Append(rv.boundsMax.z.ToString("F1")).Append('\n');

            sb.Append("interior pieces:\n");
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith("IntWall", StringComparison.Ordinal)) continue;

                var mf = t.GetComponentInChildren<MeshFilter>();
                var size = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.size : Vector3.one;
                var world = t.rotation * size;
                var alongZ = Mathf.Abs(world.z) > Mathf.Abs(world.x);
                var halfLong = Mathf.Max(size.x, size.z) * 0.5f;
                var centre = alongZ ? t.localPosition.z : t.localPosition.x;

                sb.Append("  ").Append(t.name.PadRight(26))
                  .Append(alongZ ? "alongZ " : "alongX ")
                  .Append("pos (").Append(t.localPosition.x.ToString("F3")).Append(", ")
                  .Append(t.localPosition.z.ToString("F3")).Append(")")
                  .Append("  run ").Append((centre - halfLong).ToString("F3")).Append("..")
                  .Append((centre + halfLong).ToString("F3"))
                  .Append('\n');
            }
        }

        // Diff the two against each other.
        var a = AssetDatabase.LoadAssetAtPath<GameObject>(Paths[0]);
        var b = AssetDatabase.LoadAssetAtPath<GameObject>(Paths[1]);

        if (a != null && b != null)
        {
            sb.Append("\n=== DIFF between the two files ===\n");
            var fa = Flatten(a);
            var fb = Flatten(b);
            sb.Append("objects: ").Append(fa.Count).Append(" vs ").Append(fb.Count).Append('\n');

            var moved = 0;
            foreach (var kv in fa)
            {
                if (!fb.TryGetValue(kv.Key, out var after)) continue;
                var d = after.localPosition - kv.Value.localPosition;
                if (Mathf.Abs(d.x) < 1e-6f && Mathf.Abs(d.y) < 1e-6f && Mathf.Abs(d.z) < 1e-6f) continue;
                moved++;
                sb.Append("  ").Append(kv.Key.Replace("Walls/Internal/", "I/").PadRight(44))
                  .Append("(").Append(kv.Value.localPosition.x.ToString("F3")).Append(", ")
                  .Append(kv.Value.localPosition.z.ToString("F3")).Append(") -> (")
                  .Append(after.localPosition.x.ToString("F3")).Append(", ")
                  .Append(after.localPosition.z.ToString("F3")).Append(")  delta (")
                  .Append(d.x.ToString("+0.000;-0.000;0.000")).Append(", ")
                  .Append(d.z.ToString("+0.000;-0.000;0.000")).Append(")\n");
            }
            if (moved == 0) sb.Append("  (no position differences)\n");

            var rot = 0;
            foreach (var kv in fa)
            {
                if (!fb.TryGetValue(kv.Key, out var after)) continue;
                if (Quaternion.Angle(kv.Value.localRotation, after.localRotation) >= 0.01f) rot++;
            }

            var onlyA = 0;
            foreach (var kv in fa) if (!fb.ContainsKey(kv.Key)) onlyA++;
            var onlyB = 0;
            foreach (var kv in fb) if (!fa.ContainsKey(kv.Key)) onlyB++;

            sb.Append("moved=").Append(moved).Append(" rotated=").Append(rot)
              .Append(" onlyFirst=").Append(onlyA).Append(" onlySecond=").Append(onlyB).Append('\n');
        }

        var outPath = System.IO.Path.Combine(
            System.IO.Directory.GetCurrentDirectory(), "artifacts", "probe-both.txt");
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
        System.IO.File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[ProbeBoth] wrote " + outPath);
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
