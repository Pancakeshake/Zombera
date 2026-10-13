// Settles the front of the drawer units (CabinetA03/A04), which the marker-priority heuristic reported as +Z
// while their siblings report -Z.
//
// The suspicion is that `Drawer01` is the whole drawer BOX - front panel plus the box that slides back into the
// carcass - so its bounds centre lands near the middle of the cabinet and says nothing about which end the
// visible face is on. A part that touches ONE extreme of the cabinet and not the other is the informative one.
//
// Read-only. Writes artifacts/drawer-facing.txt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeDrawerFacing
{
    private const string Kitchen = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/drawer-facing.txt";

    /// <summary>Loaded by stem, trying the renamed form first so this still runs after the rename lands.</summary>
    private static GameObject Load(string stem)
    {
        foreach (var candidate in new[] { "CabinetBase_" + stem, "Cabinet" + stem })
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Kitchen + candidate + " Variant.prefab");
            if (prefab != null) return prefab;
        }

        return null;
    }

    public static string Run()
    {
        var sb = new StringBuilder(4096);

        foreach (var stem in new[] { "A01", "A02", "A03", "A04" })
        {
            var prefab = Load(stem);
            sb.Append("=== ").Append(stem).AppendLine(prefab == null ? "  !! not found" : "  " + prefab.name);
            if (prefab == null) continue;

            if (TryBounds(prefab.transform, out var cMin, out var cMax))
                sb.AppendLine($"  CABINET Z=[{cMin.z:F4}, {cMax.z:F4}]  Y=[{cMin.y:F4}, {cMax.y:F4}]");

            foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                if (!TryBounds(renderer, prefab.transform, out var min, out var max)) continue;

                var centre = (min.z + max.z) * 0.5f;
                var span = max.z - min.z;

                // Which extreme of the cabinet does this part touch?
                var touchesfront = Mathf.Abs(min.z - cMin.z) < 0.005f;
                var touchesback = Mathf.Abs(max.z - cMax.z) < 0.005f;

                sb.AppendLine($"    {renderer.name,-26} Z=[{min.z,7:F4},{max.z,7:F4}] " +
                              $"centre={centre,7:F4} span={span:F4}  " +
                              $"touchesFront={(touchesfront ? "YES" : "no ")} " +
                              $"touchesBack={(touchesback ? "YES" : "no ")}");
            }

            sb.AppendLine();
        }

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    private static bool TryBounds(Transform root, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return false;

        var toRoot = root.worldToLocalMatrix;
        foreach (var renderer in renderers)
        {
            var local = renderer.localBounds;
            var matrix = toRoot * renderer.transform.localToWorldMatrix;

            for (var corner = 0; corner < 8; corner++)
            {
                var p = new Vector3(
                    (corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y,
                    (corner & 4) == 0 ? local.min.z : local.max.z);

                var q = matrix.MultiplyPoint3x4(p);
                min = Vector3.Min(min, q);
                max = Vector3.Max(max, q);
            }
        }

        return true;
    }

    private static bool TryBounds(Renderer renderer, Transform root, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var local = renderer.localBounds;
        var matrix = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;

        for (var corner = 0; corner < 8; corner++)
        {
            var p = new Vector3(
                (corner & 1) == 0 ? local.min.x : local.max.x,
                (corner & 2) == 0 ? local.min.y : local.max.y,
                (corner & 4) == 0 ? local.min.z : local.max.z);

            var q = matrix.MultiplyPoint3x4(p);
            min = Vector3.Min(min, q);
            max = Vector3.Max(max, q);
        }

        return true;
    }
}
