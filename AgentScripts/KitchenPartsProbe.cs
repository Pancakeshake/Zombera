// Dumps KitchenLayout1 as a PARTS LIST: every direct child, the source prefab it came from, and its
// position/rotation in the root's local frame. The reference kitchen is being rebuilt in code, so what
// matters is which module goes where and which way it faces - not the run's absolute origin.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class KitchenPartsProbe
{
    private const string KitchenLayoutPath =
        "Assets/02_Shared/Prefabs/Prop_Placement/Kitchen/KitchenLayout1.prefab";

    public static void Run()
    {
        var sb = new StringBuilder();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(KitchenLayoutPath);
        if (prefab == null)
        {
            sb.AppendLine("MISSING " + KitchenLayoutPath);
            Write(sb);
            return;
        }

        // The root's own frame, so every number below is directly comparable to a builder that parents
        // parts to a centroid-anchored root.
        var toLocal = prefab.transform.worldToLocalMatrix;
        var root = prefab.transform;

        sb.AppendLine("=== KitchenLayout1 parts (root-local, root yaw = "
                      + root.localRotation.eulerAngles.y.ToString("F0") + ") ===");
        sb.AppendLine("children = " + root.childCount);

        var byPrefab = new Dictionary<string, int>();

        for (var i = 0; i < root.childCount; i++)
        {
            var child = root.GetChild(i);
            var source = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject);
            var sourcePath = source == null ? "(not a prefab instance)" : AssetDatabase.GetAssetPath(source);
            var sourceName = source == null ? child.name : source.name;

            if (!byPrefab.ContainsKey(sourceName)) byPrefab[sourceName] = 0;
            byPrefab[sourceName]++;

            // Local pose, expressed in the ROOT's frame rather than the child's own parent chain.
            var localPos = toLocal.MultiplyPoint3x4(child.position);
            var localRot = (Quaternion.Inverse(root.rotation) * child.rotation).eulerAngles;

            // Measured bounds in the same frame, which is what a from-scratch builder must place against.
            var renderers = child.GetComponentsInChildren<Renderer>(true);
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            foreach (var r in renderers)
            {
                var b = r.bounds;
                if (b.size == Vector3.zero) continue;
                for (var c = 0; c < 8; c++)
                {
                    var corner = new Vector3(
                        (c & 1) == 0 ? b.min.x : b.max.x,
                        (c & 2) == 0 ? b.min.y : b.max.y,
                        (c & 4) == 0 ? b.min.z : b.max.z);
                    var l = toLocal.MultiplyPoint3x4(corner);
                    min = Vector3.Min(min, l);
                    max = Vector3.Max(max, l);
                }
            }

            sb.Append("  [" + i.ToString("00") + "] '" + child.name + "'");
            sb.Append("  src='" + sourceName + "'");
            sb.Append("  pos=" + localPos.ToString("F3"));
            sb.Append("  rotY=" + localRot.y.ToString("F1"));
            if (min.x <= max.x)
            {
                sb.Append("  boundsX=" + min.x.ToString("F2") + ".." + max.x.ToString("F2"));
                sb.Append("  boundsZ=" + min.z.ToString("F2") + ".." + max.z.ToString("F2"));
                sb.Append("  boundsY=" + min.y.ToString("F2") + ".." + max.y.ToString("F2"));
            }
            sb.AppendLine();

            if (source != null && sourcePath != null && sourcePath.Length > 0)
                sb.AppendLine("        assetPath=" + sourcePath);
        }

        sb.AppendLine();
        sb.AppendLine("=== distinct source prefabs (the shopping list) ===");
        foreach (var kv in byPrefab)
            sb.AppendLine("  " + kv.Value.ToString("00") + " x " + kv.Key);

        // Whole-run geometry in the ROOT frame, which the builder has to reproduce.
        var allRenderers = prefab.GetComponentsInChildren<Renderer>(true);
        var rmin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var rmax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        foreach (var r in allRenderers)
        {
            var b = r.bounds;
            if (b.size == Vector3.zero) continue;
            for (var c = 0; c < 8; c++)
            {
                var corner = new Vector3(
                    (c & 1) == 0 ? b.min.x : b.max.x,
                    (c & 2) == 0 ? b.min.y : b.max.y,
                    (c & 4) == 0 ? b.min.z : b.max.z);
                var l = toLocal.MultiplyPoint3x4(corner);
                rmin = Vector3.Min(rmin, l);
                rmax = Vector3.Max(rmax, l);
            }
        }

        sb.AppendLine();
        sb.AppendLine("=== whole run, root-local ===");
        sb.AppendLine("  x " + rmin.x.ToString("F2") + ".." + rmax.x.ToString("F2")
                      + "  z " + rmin.z.ToString("F2") + ".." + rmax.z.ToString("F2")
                      + "  y " + rmin.y.ToString("F2") + ".." + rmax.y.ToString("F2"));

        // Which side the cabinet BACKS face: the wall side is where the bounds are flat and the fronts
        // carry the handles. Reported as the ratio of depth on each side of the run's centre line.
        sb.AppendLine("  run depth (Z) = " + (rmax.z - rmin.z).ToString("F2")
                      + "   run length (X) = " + (rmax.x - rmin.x).ToString("F2"));

        Write(sb);
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "probe-kitchen-parts.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[KitchenPartsProbe] wrote " + outPath);
    }
}
