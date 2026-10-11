// Read-only verification: for every Arch_<a>_<b>_<ord>_<tile> header in a generated prefab,
// measures the WORLD bounds of its renderers (mesh-derived, per the arch-vs-wall rule that
// renderer bounds cannot tell an arch from a wall by SIZE but CAN tell you where geometry sits)
// and compares that against the cell-edge the header claims to occupy.
//
// Grid convention, from the planner: TryAddEastBoundary puts an alongZ piece at
// (ix*3 + 1.5, 0, iz*3) and TryAddNorthBoundary puts an alongX piece at (ix*3, 0, iz*3 + 1.5).
// A correct arch tile fills exactly the 3 m of seam its header names, so its bounds should
// straddle the header position by CellSize/2 on the run axis.
using System.Text;
using UnityEditor;
using UnityEngine;

public static class VerifyArchPlacement
{
    /// <summary>Verifies the most recently written generated building prefab.</summary>
    public static string RunNewest()
    {
        const string dir = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
        var best = string.Empty;
        var bestTime = System.DateTime.MinValue;

        foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { dir }))
        {
            var p = AssetDatabase.GUIDToAssetPath(g);
            if (p.IndexOf("_Proxy", System.StringComparison.Ordinal) >= 0) continue;
            var t = System.IO.File.GetLastWriteTime(p);
            if (t <= bestTime) continue;
            bestTime = t;
            best = p;
        }

        return "newest=" + best + "  at=" + bestTime.ToString("HH:mm:ss") + "\n" + Run(best);
    }

    public static string Run(string prefabPath)
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (root == null) return "FAILED to load " + prefabPath;

        var sb = new StringBuilder();
        sb.Append("prefab=").Append(prefabPath).Append('\n');

        var headers = 0;
        var ok = 0;
        var bad = 0;

        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Arch_")) continue;
            if (t.name.StartsWith("ArchHeader_")) continue;   // only the tile headers

            headers++;

            // The run axis is whichever of x/z the header's own yaw maps +X onto.
            var run = t.rotation * Vector3.right;
            var axis = Mathf.Abs(run.x) > Mathf.Abs(run.z) ? "X" : "Z";

            var lo = float.MaxValue;
            var hi = float.MinValue;
            var hasRenderer = false;
            foreach (var r in t.GetComponentsInChildren<Renderer>(true))
            {
                hasRenderer = true;
                var b = r.bounds;
                if (axis == "X")
                {
                    lo = Mathf.Min(lo, b.min.x);
                    hi = Mathf.Max(hi, b.max.x);
                }
                else
                {
                    lo = Mathf.Min(lo, b.min.z);
                    hi = Mathf.Max(hi, b.max.z);
                }
            }

            if (!hasRenderer)
            {
                sb.Append("  ").Append(t.name).Append("  (no renderers)\n");
                continue;
            }

            // The header must sit at the CENTRE of the 3 m it fills.
            var centre = axis == "X" ? t.position.x : t.position.z;
            var geoCentre = (lo + hi) * 0.5f;
            var span = hi - lo;
            var offBy = geoCentre - centre;

            var verdict = Mathf.Abs(offBy) <= 0.08f && Mathf.Abs(span - 3f) <= 0.08f ? "OK" : "MISPLACED";
            if (verdict == "OK") ok++; else bad++;

            sb.Append("  ").Append(t.name)
              .Append("  header=").Append(t.position.ToString("F3"))
              .Append("  axis=").Append(axis)
              .Append("  geo[").Append(lo.ToString("F3")).Append(" .. ").Append(hi.ToString("F3")).Append(']')
              .Append("  span=").Append(span.ToString("F3"))
              .Append("  centreOffBy=").Append(offBy.ToString("F3"))
              .Append("  ").Append(verdict).Append('\n');
        }

        sb.Append("archHeaders=").Append(headers).Append("  onSeam=").Append(ok).Append("  misplaced=").Append(bad).Append('\n');

        // And the leftover check: any IntWall piece on the same seam as an arch is a duplicate opening.
        sb.Append("\ninterior pieces:\n");
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("IntWall")) continue;
            sb.Append("  ").Append(t.name).Append("  pos=").Append(t.position.ToString("F3")).Append('\n');
        }

        return sb.ToString();
    }
}
