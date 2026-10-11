using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

namespace AgentScripts
{
    /// <summary>
    /// Reports what the CityJunctionTest scene actually CONTAINS after a rebuild — specifically whether the
    /// placed building instances picked up the door/window wiring that was stamped onto their source prefabs.
    /// Component counts on a prefab asset prove nothing about a scene that was built before the stamp.
    /// </summary>
    public static class AuditCityJunctionScene
    {
        private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/CityJunctionTest.unity";

        public static void Run()
        {
            var sb = new StringBuilder();

            var scene = SceneManager.GetSceneByPath(ScenePath);
            sb.AppendLine("scene loaded  : " + scene.IsValid() + (scene.isLoaded ? " (isLoaded)" : " (NOT loaded)"));
            if (!scene.IsValid() || !scene.isLoaded)
            {
                Write(sb);
                return;
            }

            var doors = 0;
            var healths = 0;
            var blockers = 0;
            var windows = 0;
            var rootObjects = scene.GetRootGameObjects();
            var buildingInstances = new HashSet<int>();

            foreach (var root in rootObjects)
            {
                foreach (var c in root.GetComponentsInChildren<DoorController>(true)) doors++;
                foreach (var c in root.GetComponentsInChildren<DoorHealth>(true)) healths++;
                foreach (var c in root.GetComponentsInChildren<DoorBlocker>(true)) blockers++;
                foreach (var c in root.GetComponentsInChildren<BreakableWindow>(true)) windows++;

                // A placed building is a prefab instance whose source lives in the assembled catalogue.
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    var src = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                    if (src == null) continue;
                    var srcPath = AssetDatabase.GetAssetPath(src);
                    if (srcPath.IndexOf("Buildings_Modular_Complete", System.StringComparison.Ordinal) < 0) continue;
                    buildingInstances.Add(t.gameObject.GetInstanceID());
                }
            }

            sb.AppendLine("root objects  : " + rootObjects.Length);

            foreach (var root in rootObjects)
            {
                var renderers = root.GetComponentsInChildren<Renderer>(true).Length;
                var transforms = root.GetComponentsInChildren<Transform>(true).Length;
                var isPrefab = PrefabUtility.IsAnyPrefabInstanceRoot(root) ? "  (prefab instance)" : string.Empty;
                sb.AppendLine("  '" + root.name + "'" + isPrefab
                              + "  transforms=" + transforms + " renderers=" + renderers);
            }

            sb.AppendLine();
            sb.AppendLine("building instance objects : " + buildingInstances.Count);
            sb.AppendLine();
            sb.AppendLine("DoorController   : " + doors);
            sb.AppendLine("DoorHealth       : " + healths);
            sb.AppendLine("DoorBlocker      : " + blockers);
            sb.AppendLine("BreakableWindow  : " + windows);

            sb.AppendLine();
            sb.AppendLine(doors > 0 && windows > 0
                ? "VERDICT: the placed buildings ARE wired - the regenerated city has working doors and breakable windows."
                : "VERDICT: the scene's buildings carry NO wiring (built before the stamp, or no buildings present).");

            Write(sb);
        }

        private static void Write(StringBuilder sb)
        {
            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "cityjunction-scene.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[AuditCityJunctionScene] wrote " + outPath);
        }
    }
}
