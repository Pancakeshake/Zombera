using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Reports what each interior arch piece actually resolves to: whether its nested prefab source is
///     present, whether the instance has a child mesh, and whether a renderer survives.
/// </summary>
/// <remarks>
///     Written for the report "it is all doors and walls with no arch styles". A piece can be NAMED Arch_* in
///     the plan and the ledger and still render as nothing if its source prefab is missing or its instance is
///     empty — which the plan-level ledger cannot show.
/// </remarks>
public static class ProbeArchGeometry
{
    public static void Run()
    {
        var prefabPath = File.ReadAllText("artifacts/_last-prefab.txt").Trim().Replace('\\', '/');
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (root == null)
        {
            Debug.LogError("[ArchGeo] cannot load " + prefabPath);
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("prefab=" + prefabPath);

        var internalT = root.transform.Find("Walls/Internal");
        if (internalT == null)
        {
            sb.AppendLine("no Walls/Internal");
        }
        else
        {
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine("Walls/Internal children=" + internalT.childCount);

            for (var i = 0; i < internalT.childCount; i++)
            {
                var t = internalT.GetChild(i);
                var meshes = t.GetComponentsInChildren<MeshFilter>(true);
                var renderers = t.GetComponentsInChildren<MeshRenderer>(true);
                var live = 0;
                var bounds = new Bounds();
                var hasBounds = false;
                foreach (var r in renderers)
                {
                    if (r == null) continue;
                    live++;
                    if (!hasBounds) { bounds = r.bounds; hasBounds = true; }
                    else bounds.Encapsulate(r.bounds);
                }

                var p = t.position;
                sb.Append(string.Format(inv,
                    "  {0,-26} pos=({1,7:0.##},{2,7:0.##}) children={3,-3} meshFilters={4,-3} renderers={5,-3} liveRenderers={6,-3}",
                    t.name, p.x, p.z, t.childCount, meshes.Length, renderers.Length, live));

                if (hasBounds)
                    sb.Append(string.Format(inv, " size=({0:0.##},{1:0.##},{2:0.##})",
                        bounds.size.x, bounds.size.y, bounds.size.z));
                else
                    sb.Append(" NO-BOUNDS");

                // What each nested instance is actually an instance OF.
                var src = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                var srcPath = src == null ? null : AssetDatabase.GetAssetPath(src);
                sb.Append(" src=").Append(string.IsNullOrEmpty(srcPath) ? "(none)" : Path.GetFileName(srcPath));

                var srcRoot = PrefabUtility.GetNearestPrefabInstanceRoot(t.gameObject);
                if (srcRoot != null)
                {
                    var nearest = PrefabUtility.GetCorrespondingObjectFromSource(srcRoot);
                    var nearestPath = nearest == null ? null : AssetDatabase.GetAssetPath(nearest);
                    if (!string.IsNullOrEmpty(nearestPath))
                        sb.Append(" root=").Append(Path.GetFileName(nearestPath));
                }

                sb.AppendLine();
            }
        }

        File.WriteAllText("artifacts/archgeo.txt", sb.ToString());
        Debug.Log("[ArchGeo] wrote artifacts/archgeo.txt");
    }
}
