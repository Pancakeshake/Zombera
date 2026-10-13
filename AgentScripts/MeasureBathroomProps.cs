using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Measures the size of every bathroom prop prefab, instantiated so renderer bounds resolve.
    /// Answers whether these fixtures physically fit a 3x3 m generated room cell at their authored scale.
    /// Read-only: creates a temporary instance, measures, destroys it.
    /// </summary>
    public static class MeasureBathroomProps
    {
        private const string Root = "Assets/02_Shared/Prefabs/Props/Bathroom";

        public static void Run()
        {
            var sb = new StringBuilder();
            var paths = new List<string>();
            foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { Root }))
                paths.Add(AssetDatabase.GUIDToAssetPath(g));
            paths.Sort(System.StringComparer.OrdinalIgnoreCase);

            sb.AppendLine("PROJECT-BASED BOUNDS (renderers), instanced at origin, no rotation");
            sb.AppendLine("Cell=3.0 m   Usable interior after 0.4 m margin = 2.2 x 2.2 m");
            sb.AppendLine();

            var holder = new GameObject("__MeasureBathroomProps");
            holder.hideFlags = HideFlags.HideAndDontSave;

            try
            {
                foreach (var path in paths)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) continue;

                    var inst = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity, holder.transform);
                    var rs = inst.GetComponentsInChildren<Renderer>(true);

                    if (rs.Length == 0)
                    {
                        sb.AppendLine(System.IO.Path.GetFileNameWithoutExtension(path).PadRight(22)
                                      + " NO RENDERERS");
                        Object.DestroyImmediate(inst);
                        continue;
                    }

                    var b = rs[0].bounds;
                    for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

                    sb.AppendLine(System.IO.Path.GetFileNameWithoutExtension(path).PadRight(22)
                                  + " size=" + b.size.x.ToString("F2") + " x " + b.size.y.ToString("F2")
                                  + " x " + b.size.z.ToString("F2")
                                  + "  min=" + b.min.ToString("F2") + " max=" + b.max.ToString("F2")
                                  + "  renderers=" + rs.Length);

                    Object.DestroyImmediate(inst);
                }
            }
            finally
            {
                Object.DestroyImmediate(holder);
            }

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "bathroom-props.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[MeasureBathroomProps] wrote " + outPath + " (" + paths.Count + " prefabs)");
        }
    }
}
