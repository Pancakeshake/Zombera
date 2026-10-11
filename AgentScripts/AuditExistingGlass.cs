using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// The before/after on the storefront bug: walk every existing commercial building and report, for each
    /// shop-glass segment, whether it is now solid and whether its break is bound to that collider.
    /// </summary>
    public static class AuditExistingGlass
    {
        private const string Folder = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";

        public static void Run()
        {
            var sb = new StringBuilder();
            var paths = new List<string>();
            foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (p.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) paths.Add(p);
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);

            var totalGlass = 0;
            var solidGlass = 0;
            var boundGlass = 0;

            foreach (var path in paths)
            {
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root == null) continue;

                var lines = new List<string>();

                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!t.name.StartsWith("Wall_L", StringComparison.Ordinal)) continue;
                    if (t.name.IndexOf("_ShopGlass_", StringComparison.Ordinal) < 0) continue;

                    totalGlass++;

                    var solid = 0;
                    foreach (var c in t.GetComponentsInChildren<Collider>(true))
                        if (c != null && c.enabled && !c.isTrigger) solid++;
                    if (solid > 0) solidGlass++;

                    var window = t.GetComponent<Zombera.BuildingSystem.BreakableWindow>();
                    var bound = false;
                    if (window != null)
                    {
                        var so = new SerializedObject(window);
                        bound = so.FindProperty("apertureCollider")?.objectReferenceValue != null;
                    }
                    if (bound) boundGlass++;

                    lines.Add("      " + t.name.PadRight(36) + " solidColliders=" + solid
                              + (bound ? "  breakBound=yes" : "  breakBound=NO"));
                }

                if (lines.Count == 0) continue;

                sb.AppendLine(System.IO.Path.GetFileName(path));
                foreach (var l in lines) sb.AppendLine(l);
            }

            sb.AppendLine();
            sb.AppendLine("shop-glass segments          : " + totalGlass);
            sb.AppendLine("now SOLID (has a collider)   : " + solidGlass);
            sb.AppendLine("break bound to that collider : " + boundGlass);
            sb.AppendLine();
            sb.AppendLine(totalGlass > 0 && solidGlass == totalGlass && boundGlass == totalGlass
                ? "VERDICT: OK - every storefront is now solid AND breakable-openable."
                : "VERDICT: INCOMPLETE - see per-segment lines above.");

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "existing-glass.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[AuditExistingGlass] wrote " + outPath);
        }
    }
}
