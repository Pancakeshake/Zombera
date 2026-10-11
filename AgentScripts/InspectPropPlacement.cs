using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Measures the pre-made room arrangements in Prop_Placement: how big each one is, what it contains, and
    /// where its parts sit relative to its origin. Those numbers decide whether a fixed layout can be dropped
    /// into a generated room at all, and what anchor convention the placement code has to assume.
    /// </summary>
    public static class InspectPropPlacement
    {
        private const string Root = "Assets/02_Shared/Prefabs/Prop_Placement";

        public static void Run()
        {
            var sb = new StringBuilder();

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Root }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                sb.AppendLine("=== " + path.Replace(Root + "/", string.Empty) + " ===");

                var renderers = prefab.GetComponentsInChildren<Renderer>(true);
                sb.AppendLine("  renderers=" + renderers.Length
                              + "  transforms=" + prefab.GetComponentsInChildren<Transform>(true).Length);

                if (renderers.Length > 0)
                {
                    var b = renderers[0].bounds;
                    for (var i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                    sb.AppendLine("  WORLD bounds  center=" + b.center.ToString("F2")
                                  + "  size=" + b.size.ToString("F2"));
                }

                // Everything measured relative to the prefab root, because that is what placement moves.
                var origin = prefab.transform.position;
                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                var found = false;

                foreach (var r in renderers)
                {
                    var wb = r.bounds;
                    min = Vector3.Min(min, wb.min - origin);
                    max = Vector3.Max(max, wb.max - origin);
                    found = true;
                }

                if (found)
                {
                    sb.AppendLine("  LOCAL-XZ extents relative to root: x "
                                  + min.x.ToString("F2") + ".." + max.x.ToString("F2")
                                  + "   z " + min.z.ToString("F2") + ".." + max.z.ToString("F2")
                                  + "   y " + min.y.ToString("F2") + ".." + max.y.ToString("F2"));
                    sb.AppendLine("  XZ footprint for placement: "
                                  + (max.x - min.x).ToString("F2") + " x " + (max.z - min.z).ToString("F2"));
                    sb.AppendLine("  root inset from footprint min: dx=" + min.x.ToString("F2")
                                  + " dz=" + min.z.ToString("F2")
                                  + "   (0,0 means the root is at the footprint corner)");
                }

                sb.AppendLine("  direct children (" + prefab.transform.childCount + "):");
                var shown = 0;
                foreach (Transform child in prefab.transform)
                {
                    if (shown++ >= 14) { sb.AppendLine("    ... +" + (prefab.transform.childCount - shown + 1) + " more"); break; }
                    var childRenderers = child.GetComponentsInChildren<Renderer>(true).Length;
                    sb.AppendLine("    '" + child.name + "'  localPos=" + child.localPosition.ToString("F2")
                                  + "  localRot=" + child.localEulerAngles.ToString("F0")
                                  + "  renderers=" + childRenderers);
                }

                sb.AppendLine();
            }

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "prop-placement.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[InspectPropPlacement] wrote " + outPath);
        }
    }
}
