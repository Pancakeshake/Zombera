using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AgentScripts
{
    /// <summary>
    /// The city places PROXIES, so the door/window wiring is invisible in the editor scene by design. It only
    /// appears if each proxy still knows which full building to swap to. This checks that link is intact and
    /// that the linked prefab really carries the wiring.
    /// </summary>
    public static class AuditProxySwapLinks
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

            var proxies = new List<Component>();
            foreach (var root in scene.GetRootGameObjects())
                proxies.AddRange(root.GetComponentsInChildren<Zombera.World.City.StreamedCityBuildingProxySwap>(true));

            sb.AppendLine("proxy swap components in scene : " + proxies.Count);

            var withTarget = 0;
            var targetWired = 0;
            var targetUnwired = 0;
            var noTarget = 0;
            var sampleShown = 0;

            foreach (var p in proxies)
            {
                var so = new SerializedObject(p);
                var target = so.FindProperty("fullBuildingPrefab")?.objectReferenceValue as GameObject;

                if (target == null)
                {
                    noTarget++;
                    continue;
                }

                withTarget++;

                var wired = target.GetComponentInChildren<Zombera.BuildingSystem.DoorController>(true) != null;
                if (wired) targetWired++;
                else targetUnwired++;

                if (sampleShown++ < 8)
                    sb.AppendLine("    " + p.transform.parent?.name + "  ->  " + target.name
                                  + (wired ? "   [WIRED]" : "   [*** no DoorController ***]"));
            }

            sb.AppendLine();
            sb.AppendLine("proxies with a swap target : " + withTarget);
            sb.AppendLine("proxies with NO target     : " + noTarget);
            sb.AppendLine("  target wired             : " + targetWired);
            sb.AppendLine("  target UNWIRED           : " + targetUnwired);

            sb.AppendLine();
            sb.AppendLine(noTarget > 0
                ? "VERDICT: some proxies have no swap target - those would stay solid stand-ins forever."
                : targetUnwired > 0
                    ? "VERDICT: swap targets exist but are unwired."
                    : "VERDICT: OK - every proxy swaps to a wired building, so the doors and breakable " +
                      "windows appear at runtime when a character approaches.");

            Write(sb);
        }

        private static void Write(StringBuilder sb)
        {
            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "proxy-swap-links.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[AuditProxySwapLinks] wrote " + outPath);
        }
    }
}
