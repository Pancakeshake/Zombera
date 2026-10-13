// The bathroom layouts are the WORKING reference for the centroid-anchor convention, so this dumps them
// the same way KitchenLayout1 was dumped: every child, its source prefab, and its pose and measured
// bounds in the layout root's own local frame. Whatever a correct layout prefab looks like, it looks
// like these.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

public static class LayoutConventionProbe
{
    private const string Root = "Assets/02_Shared/Prefabs/Prop_Placement";

    public static void Run()
    {
        var sb = new StringBuilder();

        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Root });
        var paths = new List<string>(guids.Length);
        foreach (var g in guids) paths.Add(AssetDatabase.GUIDToAssetPath(g));
        paths.Sort(System.StringComparer.OrdinalIgnoreCase);

        foreach (var path in paths)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) continue;

            var set = prefab.GetComponent<RoomLayoutSet>();
            var renderers = prefab.GetComponentsInChildren<Renderer>(true);

            sb.AppendLine("=== " + path.Substring(Root.Length + 1) + " ===");
            sb.AppendLine("  RoomLayoutSet = " + (set == null ? "ABSENT" : "present")
                          + (set == null ? "" : "  cells=" + set.cellsX + "x" + set.cellsZ
                                              + "  authoredDoorWall=" + set.authoredDoorWall
                                              + "  doorClearance=" + set.doorClearanceRadius
                                              + "  margin=" + set.footprintMargin
                                              + "  variant='" + set.variantLabel + "'"));
            sb.AppendLine("  root yaw=" + prefab.transform.localRotation.eulerAngles.y.ToString("F0")
                          + "  children=" + prefab.transform.childCount
                          + "  renderers=" + renderers.Length);

            if (renderers.Length == 0)
            {
                sb.AppendLine("  (no renderers)");
                sb.AppendLine();
                continue;
            }

            // Local frame of the layout ROOT, which is the frame the placer's centroid anchor lives in.
            var toLocal = prefab.transform.worldToLocalMatrix;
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

            if (min.x <= max.x)
            {
                var centre = (min + max) * 0.5f;
                sb.AppendLine("  LOCAL bounds: x " + min.x.ToString("F3") + ".." + max.x.ToString("F3")
                              + "  z " + min.z.ToString("F3") + ".." + max.z.ToString("F3")
                              + "  y " + min.y.ToString("F3") + ".." + max.y.ToString("F3"));
                sb.AppendLine("  footprint = " + (max.x - min.x).ToString("F3") + " x "
                              + (max.z - min.z).ToString("F3") + " m");
                sb.AppendLine("  CENTRE vs root = " + centre.ToString("F3")
                              + "   <- centroid anchor wants ~(0, 0, 0)");
                sb.AppendLine("  floor offset  = " + min.y.ToString("F3")
                              + "   <- wants ~0");
            }

            sb.AppendLine("  children and their local poses:");
            for (var i = 0; i < prefab.transform.childCount; i++)
            {
                var child = prefab.transform.GetChild(i);
                var source = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject);
                var localPos = toLocal.MultiplyPoint3x4(child.position);
                var localRot = (Quaternion.Inverse(prefab.transform.rotation) * child.rotation).eulerAngles;

                var cmin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var cmax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                foreach (var r in child.GetComponentsInChildren<Renderer>(true))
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
                        cmin = Vector3.Min(cmin, l);
                        cmax = Vector3.Max(cmax, l);
                    }
                }

                sb.AppendLine("    '" + child.name + "'  src='" + (source == null ? "(native)" : source.name) + "'"
                              + "  pos=" + localPos.ToString("F3")
                              + "  rotY=" + localRot.y.ToString("F0")
                              + (cmin.x <= cmax.x
                                  ? "  x " + cmin.x.ToString("F2") + ".." + cmax.x.ToString("F2")
                                    + "  z " + cmin.z.ToString("F2") + ".." + cmax.z.ToString("F2")
                                    + "  y " + cmin.y.ToString("F2") + ".." + cmax.y.ToString("F2")
                                  : "  (no renderer)"));
            }

            sb.AppendLine();
        }

        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "layout-convention.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[LayoutConventionProbe] wrote " + outPath);
    }
}
