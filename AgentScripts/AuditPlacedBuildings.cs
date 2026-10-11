using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AgentScripts
{
    /// <summary>
    /// Dumps the names and components of the building-ish objects the city builder actually placed, read from
    /// the LIVE scene. A text search of the .unity file cannot do this: a placed building is a prefab instance,
    /// so its name lives in an m_Modifications entry, not in an m_Name field.
    /// </summary>
    public static class AuditPlacedBuildings
    {
        private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/CityJunctionTest.unity";

        public static void Run()
        {
            var sb = new StringBuilder();

            var scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                sb.AppendLine("scene not loaded");
                Write(sb);
                return;
            }

            var placedRoot = FindInScene(scene, "PlacedBuildings");
            sb.AppendLine("PlacedBuildings container : " + (placedRoot != null ? placedRoot.name : "(not found)"));

            var container = placedRoot != null ? placedRoot.transform : null;
            if (container == null)
            {
                Write(sb);
                return;
            }

            // Dump the container's ACTUAL contents first — the filter below is a guess about what the
            // placer writes, and a filter that matches nothing must be distinguishable from an empty folder.
            sb.AppendLine();
            sb.AppendLine("PlacedBuildings direct children : " + container.childCount);
            var shown = 0;
            foreach (Transform child in container)
            {
                if (shown++ >= 12) break;

                var src = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject);
                var srcPath = src != null ? AssetDatabase.GetAssetPath(src) : "(no source prefab)";
                var isRoot = PrefabUtility.IsAnyPrefabInstanceRoot(child.gameObject);

                var comps = new List<string>();
                foreach (var c in child.GetComponents<Component>())
                    if (c != null) comps.Add(c.GetType().Name);

                sb.AppendLine("    '" + child.name + "'  prefabInstanceRoot=" + isRoot
                              + "  src=" + srcPath);
                sb.AppendLine("        [" + string.Join(",", comps) + "]");
            }

            var samples = new List<string>();
            var proxyCount = 0;
            var assembledCount = 0;
            var withDoorController = 0;
            var withBreakableWindow = 0;

            foreach (var t in container.GetComponentsInChildren<Transform>(true))
            {
                var src = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                var srcPath = src != null ? AssetDatabase.GetAssetPath(src) : null;
                if (string.IsNullOrEmpty(srcPath)) continue;

                var isProxy = srcPath.IndexOf("Proxies/Buildings_Complete", System.StringComparison.Ordinal) >= 0;
                var isAssembled = srcPath.IndexOf("Buildings_Modular_Complete", System.StringComparison.Ordinal) >= 0;
                if (!isProxy && !isAssembled) continue;
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject)) continue;

                if (isProxy) proxyCount++;
                else assembledCount++;

                if (t.GetComponentInChildren<Zombera.BuildingSystem.DoorController>(true) != null) withDoorController++;
                if (t.GetComponentInChildren<Zombera.BuildingSystem.BreakableWindow>(true) != null) withBreakableWindow++;

                if (samples.Count < 10)
                {
                    var comps = new List<string>();
                    foreach (var c in t.GetComponents<Component>())
                        if (c != null) comps.Add(c.GetType().Name);

                    samples.Add("    " + t.name + "  <- " + srcPath
                                + "   [" + string.Join(",", comps) + "]");
                }
            }

            sb.AppendLine();
            sb.AppendLine("placed PROXY instances     : " + proxyCount);
            sb.AppendLine("placed ASSEMBLED instances : " + assembledCount);
            sb.AppendLine("  of those with DoorController  : " + withDoorController);
            sb.AppendLine("  of those with BreakableWindow : " + withBreakableWindow);

            sb.AppendLine();
            sb.AppendLine("samples:");
            foreach (var s in samples) sb.AppendLine(s);

            sb.AppendLine();
            if (proxyCount > 0 && assembledCount == 0)
                sb.AppendLine("VERDICT: the city placed PROXIES. Proxies are single-mesh stand-ins with no " +
                              "components, so no wiring can show up — and at runtime they would swap to the " +
                              "full building only when a character comes within the swap distance.");
            else if (assembledCount > 0 && withDoorController > 0)
                sb.AppendLine("VERDICT: assembled buildings are placed AND wired.");
            else
                sb.AppendLine("VERDICT: inconclusive — see the counts above.");

            Write(sb);
        }

        private static GameObject FindInScene(Scene scene, string name)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == name) return root;

                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t.gameObject;
            }

            return null;
        }

        private static void Write(StringBuilder sb)
        {
            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "placed-buildings.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[AuditPlacedBuildings] wrote " + outPath);
        }
    }
}
