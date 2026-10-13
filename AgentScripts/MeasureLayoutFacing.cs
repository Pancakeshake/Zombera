using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Measures true COMBINED bounds of a room-layout prefab (per-child rotation applied), which the
    /// earlier per-child-summed measurement inflated. Also reports per-fixture orientation so the
    /// placement code can rely on a documented facing convention.
    /// Read-only.
    /// </summary>
    public static class MeasureLayoutFacing
    {
        public static void Run()
        {
            var sb = new StringBuilder();

            var holder = new GameObject("__MeasureLayoutFacing");
            holder.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                // ── 1. True combined bounds of the authored bathroom layout ──
                var layoutPaths = new[]
                {
                    "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/Bathroom_Layout_1.prefab",
                    "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/Bathroom_Layout_2.prefab",
                    "Assets/02_Shared/Prefabs/Prop_Placement/Bathroom/Bathroom_Layout_3.prefab",
                };

                foreach (var path in layoutPaths)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) { sb.AppendLine("MISSING " + path); continue; }

                    var inst = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, holder.transform);
                    var rs = inst.GetComponentsInChildren<Renderer>(true);
                    sb.AppendLine("=== " + System.IO.Path.GetFileNameWithoutExtension(path) + " ===");
                    sb.AppendLine("  renderers=" + rs.Length);

                    if (rs.Length > 0)
                    {
                        var b = rs[0].bounds;
                        for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
                        sb.AppendLine("  TRUE combined size=" + F(b.size) + "  min=" + F(b.min) + " max=" + F(b.max));
                        sb.AppendLine("  fits 2.2x2.2 usable zone? "
                                      + (b.size.x <= 2.2f && b.size.z <= 2.2f ? "YES" : "NO"));
                    }

                    foreach (Transform c in inst.transform)
                    {
                        var crs = c.GetComponentsInChildren<Renderer>(true);
                        if (crs.Length == 0) { sb.AppendLine("    '" + c.name + "' renderers=0"); continue; }
                        var cb = crs[0].bounds;
                        for (var i = 1; i < crs.Length; i++) cb.Encapsulate(crs[i].bounds);
                        sb.AppendLine("    '" + c.name + "' localPos=" + F(c.localPosition)
                                      + " worldMin=" + F(cb.min) + " worldMax=" + F(cb.max));
                    }

                    Object.DestroyImmediate(inst);
                }

                // ── 2. Orientation: where does the fixture's mass sit relative to its pivot? ──
                sb.AppendLine();
                sb.AppendLine("=== FACING CONVENTION (root pivot at 0,0,0, no rotation) ===");
                sb.AppendLine("  back = -Z (against wall), front = +Z (into room), unless noted");

                var props = new[]
                {
                    "Toilet01", "Toilet06", "BathroomVanity01", "BathroomVanity05",
                    "WashBasin03", "WashBasin06", "ShowerSystem01", "ShowerSystem06",
                    "BathTub06", "TowelHanger01", "TowelHanger04", "TissueHanger01",
                };

                foreach (var name in props)
                {
                    var path = "Assets/02_Shared/Prefabs/Props/Bathroom/" + name + ".prefab";
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) { sb.AppendLine("  MISSING " + name); continue; }

                    var inst = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, holder.transform);
                    var rs = inst.GetComponentsInChildren<Renderer>(true);
                    if (rs.Length == 0) { Object.DestroyImmediate(inst); continue; }

                    var b = rs[0].bounds;
                    for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

                    sb.AppendLine("  " + name.PadRight(20)
                                  + " y=" + b.min.y.ToString("F2") + ".." + b.max.y.ToString("F2")
                                  + "  z=" + b.min.z.ToString("F2") + ".." + b.max.z.ToString("F2")
                                  + "  x=" + b.min.x.ToString("F2") + ".." + b.max.x.ToString("F2"));

                    Object.DestroyImmediate(inst);
                }
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "layout-facing.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[MeasureLayoutFacing] wrote " + outPath);
        }

        private static string F(Vector3 v) =>
            "(" + v.x.ToString("F2") + ", " + v.y.ToString("F2") + ", " + v.z.ToString("F2") + ")";
    }
}
