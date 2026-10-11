using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Measures the kit window and shop-glass pieces so the breakable-window wiring can be extended to the
    /// storefronts on evidence rather than by analogy: what actually blocks the aperture, and is there a
    /// separate pane mesh that can be swapped.
    /// </summary>
    public static class InspectShopGlass
    {
        private const string KitFolder = "Assets/02_Shared/Prefabs/Building/Building_Modular_Parts";

        private static readonly string[] Names =
        {
            "Window",
            "Window_Modular_Closed",
            "ShopGlass_Full",
            "ShopGlass_CapLeft",
            "ShopGlass_CapRight",
            "ShopGlass_CapBoth"
        };

        public static void Run()
        {
            var sb = new StringBuilder();

            foreach (var name in Names)
            {
                var path = KitFolder + "/" + name + ".prefab";
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null)
                {
                    sb.AppendLine("MISSING " + path).AppendLine();
                    continue;
                }

                sb.AppendLine("=== " + name + " ===");

                var renderers = go.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length > 0)
                {
                    var b = renderers[0].bounds;
                    for (var i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                    sb.AppendLine("  combinedRendererBounds = " + b.ToString("F3"));
                }

                foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    var m = mf.sharedMesh;
                    sb.Append("  mesh '").Append(Rel(mf.transform, go.transform)).Append("' -> ");
                    if (m == null) { sb.AppendLine("(null)"); continue; }

                    sb.Append(m.name)
                      .Append("  verts=").Append(m.vertexCount)
                      .Append("  bounds=").Append(m.bounds.ToString("F3"))
                      .Append("  readable=").Append(m.isReadable)
                      .AppendLine();
                }

                foreach (var c in go.GetComponentsInChildren<Collider>(true))
                {
                    sb.Append("  collider ").Append(c.GetType().Name)
                      .Append(" on '").Append(Rel(c.transform, go.transform)).Append('\'')
                      .Append("  enabled=").Append(c.enabled)
                      .Append("  trigger=").Append(c.isTrigger);

                    // A MeshCollider over a 3x3 slab is the aperture blocker; a SphereCollider is a socket.
                    if (c is SphereCollider) sb.Append("  (socket marker)");
                    if (c is MeshCollider mc && mc.sharedMesh != null)
                        sb.Append("  mesh=").Append(mc.sharedMesh.name).Append(" bounds=").Append(mc.sharedMesh.bounds.ToString("F2"));

                    sb.AppendLine();
                }

                foreach (var sh in go.GetComponentsInChildren<Zombera.BuildingSystem.StructureHealth>(true))
                    sb.AppendLine("  StructureHealth on '" + Rel(sh.transform, go.transform) + "'");

                foreach (var bp in go.GetComponentsInChildren<Zombera.BuildingSystem.BuildPiece>(true))
                    sb.AppendLine("  BuildPiece on '" + Rel(bp.transform, go.transform) + "'");

                if (go.GetComponent<Zombera.BuildingSystem.BreakableWindow>() != null)
                    sb.AppendLine("  BreakableWindow: PRESENT");

                sb.AppendLine();
            }

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "shop-glass.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[InspectShopGlass] wrote " + outPath);
        }

        private static string Rel(Transform t, Transform root)
        {
            if (t == root) return "(root)";
            var s = t.name;
            var p = t.parent;
            while (p != null && p != root) { s = p.name + "/" + s; p = p.parent; }
            return s;
        }
    }
}
