using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.BuildingSystem;

namespace AgentScripts
{
    /// <summary>
    /// Counts what is ACTUALLY on the existing buildings after the retrofit, and lists the names that match
    /// the door/window patterns so an over-broad match shows up as names rather than as a suspicious number.
    /// </summary>
    public static class AuditRetrofit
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
            sb.AppendLine("prefabs: " + paths.Count);

            var totals = new Totals();

            foreach (var path in paths)
            {
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root == null) continue;

                var doorControllers = root.GetComponentsInChildren<DoorController>(true);
                var doorHealths = root.GetComponentsInChildren<DoorHealth>(true);
                var blockers = root.GetComponentsInChildren<DoorBlocker>(true);
                var obstacles = root.GetComponentsInChildren<NavMeshObstacle>(true);
                var windows = root.GetComponentsInChildren<BreakableWindow>(true);

                // Which transform names DOES match the door rule? This is the diagnostic that matters.
                var doorNames = new List<string>();
                var windowNames = new List<string>();
                var glassNames = new List<string>();

                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (IsDoor(t)) doorNames.Add(t.name);
                    else if (IsWindow(t)) windowNames.Add(t.name);
                    else if (IsGlass(t)) glassNames.Add(t.name);
                }

                totals.Controllers += doorControllers.Length;
                totals.Healths += doorHealths.Length;
                totals.Blockers += blockers.Length;
                totals.Windows += windows.Length;

                sb.AppendLine();
                sb.AppendLine(System.IO.Path.GetFileName(path));
                sb.AppendLine("    DoorController=" + doorControllers.Length
                              + " DoorHealth=" + doorHealths.Length
                              + " DoorBlocker=" + blockers.Length
                              + " BreakableWindow=" + windows.Length
                              + " NavMeshObstacle=" + obstacles.Length);
                sb.AppendLine("    names matching door rule  (" + doorNames.Count + "): "
                              + Sample(doorNames));
                sb.AppendLine("    names matching window rule (" + windowNames.Count + "): "
                              + Sample(windowNames));
                sb.AppendLine("    names matching glass rule  (" + glassNames.Count + "): "
                              + Sample(glassNames));

                if (doorHealths.Length != doorNames.Count)
                    sb.AppendLine("    *** MISMATCH: door wirings (" + doorHealths.Length
                                  + ") differ from matched door names (" + doorNames.Count + ") ***");

                // windows covers BOTH the domestic windows and the storefronts, so compare the total
                // against the two name sets together — comparing it to windows alone reports a false mismatch.
                var expectedWindows = windowNames.Count + glassNames.Count;
                if (windows.Length != expectedWindows)
                    sb.AppendLine("    *** MISMATCH: BreakableWindow (" + windows.Length
                                  + ") differs from matched window+glass names (" + expectedWindows + ") ***");

                // The aperture collider is what makes a break open the way in — check it is really bound.
                foreach (var w in windows)
                {
                    var so = new SerializedObject(w);
                    var col = so.FindProperty("apertureCollider")?.objectReferenceValue as Collider;
                    totals.ApertureBound += col != null ? 1 : 0;
                    totals.ApertureMissing += col == null ? 1 : 0;
                }
            }

            sb.AppendLine();
            sb.AppendLine("TOTALS controllers=" + totals.Controllers
                          + " healths=" + totals.Healths
                          + " blockers=" + totals.Blockers
                          + " windows=" + totals.Windows);
            sb.AppendLine("aperture collider bound   : " + totals.ApertureBound);
            sb.AppendLine("aperture collider MISSING : " + totals.ApertureMissing
                          + (totals.ApertureMissing > 0
                              ? "   <-- these would break but NOT open"
                              : "   (all breakable pieces can actually open)"));

            var outPath = System.IO.Path.Combine(
                System.IO.Directory.GetCurrentDirectory(), "artifacts", "retrofit-audit.txt");
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outPath));
            System.IO.File.WriteAllText(outPath, sb.ToString());
            Debug.Log("[AuditRetrofit] wrote " + outPath);
        }

        private struct Totals
        {
            public int Controllers, Healths, Blockers, Windows, ApertureBound, ApertureMissing;
        }

        private static string Sample(List<string> names)
        {
            if (names.Count == 0) return "(none)";

            var sb = new StringBuilder();
            var shown = Mathf.Min(6, names.Count);
            for (var i = 0; i < shown; i++) sb.Append(names[i]).Append(", ");
            if (names.Count > shown) sb.Append("... +").Append(names.Count - shown).Append(" more");
            return sb.ToString();
        }

        // Mirrors the retrofit tool's matchers exactly.
        private static bool IsDoor(Transform t)
        {
            if (t.name.Contains("DoorFrame") || t.name.Contains("Doorway")) return false;
            if (t.name.StartsWith("IntWall_Door_", StringComparison.Ordinal)) return true;
            return t.name.StartsWith("Wall_L", StringComparison.Ordinal) &&
                   t.name.EndsWith("_Door", StringComparison.Ordinal);
        }

        private static bool IsWindow(Transform t) =>
            t.name.StartsWith("Wall_L", StringComparison.Ordinal) &&
            t.name.EndsWith("_Window", StringComparison.Ordinal);

        private static bool IsGlass(Transform t) =>
            t.name.StartsWith("Wall_L", StringComparison.Ordinal) &&
            t.name.IndexOf("_ShopGlass_", StringComparison.Ordinal) >= 0;
    }
}
