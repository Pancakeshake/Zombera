#if UNITY_EDITOR
// ModularBuildingWiringJob.cs
// Retrofits the door/window gameplay wiring onto buildings that were generated BEFORE that wiring existed,
// WITHOUT regenerating them. Regenerating would also replace their layouts, footprints, room counts and
// window runs — those all come from a seeded RNG — so the only way to add wiring while keeping the
// buildings the city was authored around is to open each prefab and stamp the components in place.
//
// WHAT IT STAMPS, and why each half is needed:
//   Doors   — DoorController on the leaf, DoorHealth + DoorBlocker on the door root, and a DoorBlockerNode
//             with a carving NavMeshObstacle. Also REMOVES the third-party DoorScript.Door from the leaf, so
//             the buildings match what the generator now produces.
//   Windows — BreakableWindow + its aperture collider, on the domestic window pieces.
//   Shop    — BreakableWindow on storefront glass, AND the MeshCollider the kit omits (measured: every
//             ShopGlass segment on a generated commercial building reported zero solid colliders, so the
//             storefront was walk-through until this runs).
//
// THEN RE-BAKES PROXIES, which is not optional: the streamed city swaps a solid proxy for the full building
// on approach, so wiring the source prefabs without re-baking would leave every interaction invisible until
// the swap happens. Proxies are matched to their source by NAME, and this job never renames a prefab, so
// the existing catalogue references stay valid through the re-bake.
//
// RUNS AS AN EditorJobQueue JOB. 26 prefabs is bulk work and bulk work may not sit on the editor's main
// thread inside a tool call (AGENTS.md §9). Queue it, then read artifacts/modular-wiring.txt.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>Stamps door/window wiring onto already-generated buildings and re-bakes their proxies.</summary>
    public static class ModularBuildingWiringJob
    {
        private const string BuildingsFolder = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
        private const string ReportRelativePath = "artifacts/modular-wiring.txt";

        private const string BreakableWindowSettingsPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/BreakableWindowSettings.asset";

        // NO MENU ENTRY, deliberately. This is a ONE-SHOT RETROFIT: it exists to stamp door/window wiring
        // onto buildings that were generated BEFORE the generator started wiring them itself, and once that
        // has been done for the prefabs under BuildingsFolder it has nothing left to do. A permanent menu
        // item invites re-running it on every build, which silently rewrites door and window components
        // across 26 prefabs that no longer need it.
        //
        // Driven from tooling instead: Queue() below, via AgentScripts/QueueModularWiring.cs, and Run()
        // directly from tests.

        /// <summary>
        ///     Queues the retrofit. Returns a short operator-facing string; the real result lands in
        ///     <c>artifacts/modular-wiring.txt</c> and <c>artifacts/jobs/last-job.txt</c>.
        /// </summary>
        public static string Queue()
        {
            if (!EditorJobQueue.TryBegin("stamp building door/window wiring", Run, out var error))
                return "REFUSED: " + error;

            return "queued; read " + ReportRelativePath + " when artifacts/jobs/last-job.txt says running=false";
        }

        /// <summary>
        ///     The in-editor entry point for tests and tooling. Public so it can be driven without the queue,
        ///     but a tool call must NOT call this directly on 26 prefabs — see the queue method.
        /// </summary>
        internal static EditorJobResult Run()
        {
            var sb = new StringBuilder();
            var prefabPaths = BuildingProxyBaker.CollectSourcePrefabPaths(BuildingsFolder);

            sb.AppendLine("buildings found : " + prefabPaths.Count);
            if (prefabPaths.Count == 0)
            {
                WriteReport(sb);
                return EditorJobResult.Failure("no building prefabs under " + BuildingsFolder);
            }

            var totalDoors = 0;
            var totalWindows = 0;
            var totalGlass = 0;
            var touched = 0;
            var failures = new List<string>();

            for (var i = 0; i < prefabPaths.Count; i++)
            {
                var path = prefabPaths[i];
                if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) continue;

                try
                {
                    var result = StampOnePrefab(path, out var doors, out var windows, out var glass);
                    if (!result)
                    {
                        failures.Add(path);
                        continue;
                    }

                    if (doors + windows + glass == 0) continue;

                    touched++;
                    totalDoors += doors;
                    totalWindows += windows;
                    totalGlass += glass;
                    sb.AppendLine($"  {System.IO.Path.GetFileName(path),-52} doors={doors} windows={windows} glass={glass}");
                }
                catch (Exception ex)
                {
                    failures.Add(path + " — " + ex.Message);
                }
            }

            sb.AppendLine();
            sb.AppendLine("prefabs touched : " + touched + " / " + prefabPaths.Count);
            sb.AppendLine("doors wired     : " + totalDoors);
            sb.AppendLine("windows wired   : " + totalWindows);
            sb.AppendLine("storefronts     : " + totalGlass);

            if (failures.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("FAILURES (" + failures.Count + "):");
                foreach (var f in failures) sb.AppendLine("  " + f);
            }

            // Proxies last: they have to reflect what was just stamped, not what was there before.
            sb.AppendLine();
            sb.AppendLine("--- proxy re-bake ---");
            var proxies = ModularSingleLevelHouseGeneratorTool.RebuildAllBuildingProxies();
            sb.AppendLine("proxies built   : " + proxies);

            AssetDatabase.SaveAssets();
            WriteReport(sb);

            if (failures.Count > 0)
                return EditorJobResult.Failure(failures.Count + " prefab(s) failed; see " + ReportRelativePath,
                    sb.ToString());

            return EditorJobResult.Success(sb.ToString());
        }

        /// <summary>
        ///     Opens one prefab, stamps every unwired door and window, and saves it back. Idempotent: a prefab
        ///     that already carries the wiring reports zero and is not rewritten.
        /// </summary>
        private static bool StampOnePrefab(string path, out int doors, out int windows, out int glass)
        {
            doors = 0;
            windows = 0;
            glass = 0;

            var root = PrefabUtility.LoadPrefabContents(path);
            if (root == null) return false;

            try
            {
                var settings = LoadBreakableWindowSettings();

                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (IsDoorRoot(t)) doors += WireDoorRoot(t.gameObject, root.transform) ? 1 : 0;
                    else if (IsWindowRoot(t)) windows += WireWindowRoot(t.gameObject) ? 1 : 0;
                    else if (IsShopGlassRoot(t)) glass += WireGlassRoot(t.gameObject, settings) ? 1 : 0;
                }

                if (doors + windows + glass == 0) return true;

                PrefabUtility.SaveAsPrefabAsset(root, path);
                return true;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // ── Wiring the generator already owns ────────────────────────────────
        //
        // These call INTO ModularSingleLevelHouseGeneratorTool rather than reimplementing the stamps, because
        // two implementations of "what a wired door looks like" would drift apart and the city would then
        // contain both flavours.

        private static bool WireDoorRoot(GameObject doorRoot, Transform buildingRoot) =>
            ModularSingleLevelHouseGeneratorTool.WireFirstPartyDoorForRetrofit(doorRoot, buildingRoot);

        private static bool WireWindowRoot(GameObject windowGo) =>
            ModularSingleLevelHouseGeneratorTool.WireBreakableWindowForRetrofit(windowGo);

        private static bool WireGlassRoot(GameObject glassGo, BreakableWindowSettings settings)
        {
            _ = settings;
            return ModularSingleLevelHouseGeneratorTool.WireShopGlassForRetrofit(glassGo);
        }

        private static BreakableWindowSettings LoadBreakableWindowSettings() =>
            AssetDatabase.LoadAssetAtPath<BreakableWindowSettings>(BreakableWindowSettingsPath);

        // ── Naming, which has to match the generator's own conventions ───────
        // Generator names: Wall_L{level}_{index}_{Door|Window|ShopGlass_*} and IntWall_Door_{a}_{b}.
        // DoorFrame variants are excluded everywhere — a frame is an opening, not a leaf.

        private static bool IsDoorRoot(Transform t)
        {
            if (t.name.Contains("DoorFrame") || t.name.Contains("Doorway")) return false;

            if (t.name.StartsWith("IntWall_Door_", StringComparison.Ordinal)) return true;

            return t.name.StartsWith("Wall_L", StringComparison.Ordinal) &&
                   t.name.EndsWith("_Door", StringComparison.Ordinal);
        }

        private static bool IsWindowRoot(Transform t) =>
            t.name.StartsWith("Wall_L", StringComparison.Ordinal) &&
            t.name.EndsWith("_Window", StringComparison.Ordinal);

        private static bool IsShopGlassRoot(Transform t) =>
            t.name.StartsWith("Wall_L", StringComparison.Ordinal) &&
            t.name.IndexOf("_ShopGlass_", StringComparison.Ordinal) >= 0;

        private static void WriteReport(StringBuilder sb)
        {
            var projectRoot = System.IO.Directory.GetParent(Application.dataPath);
            var full = System.IO.Path.Combine(projectRoot != null ? projectRoot.FullName : Application.dataPath,
                ReportRelativePath);

            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full));
            System.IO.File.WriteAllText(full, sb.ToString());
            Debug.Log("[ModularBuildingWiringJob] wrote " + full);
        }
    }
}
#endif
