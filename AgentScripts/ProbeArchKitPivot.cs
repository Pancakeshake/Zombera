// Read-only: measures where each arch kit prefab's GEOMETRY actually sits relative to its own
// origin, along local X. The generator assumes Arch_Kit_Left/Right/Middle/Standard span x[0..3]
// (left-edge pivot) and Wall/Doorway span x[-1.5..1.5] (centre pivot). This checks that claim
// against the real prefabs instead of trusting the comment.
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeArchKitPivot
{
    private static readonly string[] Names =
    {
        "Arch_Kit_Standard_3m", "Arch_Kit_Left", "Arch_Kit_Right", "Arch_Kit_Middle",
        "Wall", "Doorway"
    };

    public static string Run()
    {
        const string folder = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";
        var sb = new StringBuilder();

        foreach (var n in Names)
        {
            var path = folder + "/" + n + ".prefab";
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null)
            {
                sb.Append(n).Append(" : NOT FOUND at ").Append(path).Append('\n');
                continue;
            }

            sb.Append("=== ").Append(n).Append("  rootLocalScale=")
              .Append(go.transform.localScale.ToString("F3")).Append('\n');

            var renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                sb.Append("   (no renderers)\n");
                continue;
            }

            var lo = float.MaxValue;
            var hi = float.MinValue;
            var loZ = float.MaxValue;
            var hiZ = float.MinValue;
            foreach (var r in renderers)
            {
                var b = r.bounds;
                lo = Mathf.Min(lo, b.min.x);
                hi = Mathf.Max(hi, b.max.x);
                loZ = Mathf.Min(loZ, b.min.z);
                hiZ = Mathf.Max(hiZ, b.max.z);
            }

            sb.Append("   worldBounds  x[").Append(lo.ToString("F3")).Append(" .. ").Append(hi.ToString("F3"))
              .Append("]  z[").Append(loZ.ToString("F3")).Append(" .. ").Append(hiZ.ToString("F3"))
              .Append("]  renderers=").Append(renderers.Length)
              .Append("   => local-x span ").Append((hi - lo).ToString("F3")).Append('\n');

            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (t == go.transform) continue;
                sb.Append("     child ").Append(t.name)
                  .Append(" localPos=").Append(t.localPosition.ToString("F3"))
                  .Append(" localScale=").Append(t.localScale.ToString("F3")).Append('\n');
            }
        }

        return sb.ToString();
    }
}
