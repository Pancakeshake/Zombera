#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>One-shot verify for wilderness Terrain tree placement.</summary>
    public static class WorldNatureTerrainTreeVerify
    {
        /// <summary>Canonical world seed. Matches WorldPipelineFullRun.RunSeed - always seed 1.</summary>
        private const int NatureVerifySeed = 1;

        [MenuItem("Tools/World/Verify Wilderness Nature Terrain Trees")]
        private static void Run()
        {
            if (EditorJobQueue.TryBegin("verify wilderness nature", () => RunJob(), out var error))
                return;

            Debug.LogError("[NatureVerify] " + error);
        }

        /// <summary>
        ///     Queues the nature-stage re-run. Queued rather than run inside the caller: the stage is real
        ///     world work (measured ~1 s for 144 tiles), and an MCP call must never do real work.
        /// </summary>
        public static string QueueVerify()
        {
            if (EditorJobQueue.TryBegin("verify wilderness nature", () => RunJob(), out var error))
                return "QUEUED 'verify wilderness nature' -> " + EditorJobQueue.StatusPath;

            return "REFUSED: " + error;
        }

        private static EditorJobResult RunJob()
        {
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(FindObjectsInactive.Include);
            if (builder == null)
                return EditorJobResult.Failure("CityPrefabRoadNetworkBuilder not found in the open scene(s).");

            var window = ScriptableObject.CreateInstance<CityPipelineRunnerWindow>();
            var report = new System.Text.StringBuilder();
            try
            {
                window.SetBuilder(builder);
                // Seed 1 is the canonical world seed (WorldPipelineFullRun.RunSeed, and the only seed verified
                // to complete a full Large build). NOTE this stage alone is NOT a valid placement test: it
                // starts a fresh session with no biome-field artifact from the earlier stages, and
                // BiomeMatches rejects every candidate when the dominant biome id is empty. Measured that way:
                // 58,320 attempts, 0 placed. Validate through a full pipeline pass instead.
                window.ApplyHydrologyLoopConfiguration(NatureVerifySeed);
                var ok = window.TryRunPipelineStageRangeSynchronously(
                    WorldBuildStageId.PlaceWildernessNature,
                    WorldBuildStageId.PlaceWildernessNature,
                    out var error,
                    600f);

                report.AppendLine("stage ok=" + ok + " error=" + (error ?? string.Empty));
                if (!ok)
                {
                    report.AppendLine("--- stage log ---");
                    report.AppendLine(window.GetLastPipelineStageLog());
                    AppendCounts(report, "afterFailedRun");
                    return EditorJobResult.Failure("PlaceWildernessNature failed: " + error, report.ToString());
                }
            }
            finally
            {
                Object.DestroyImmediate(window);
            }

            AppendCounts(report, "afterRun");
            return EditorJobResult.Success(report.ToString());
        }

        [MenuItem("Tools/World/Log Wilderness Nature Tree Counts")]
        private static void LogCountsOnly()
        {
            var report = new System.Text.StringBuilder();
            AppendCounts(report, "snapshot");
            Debug.Log("[NatureVerify] " + report);
        }

        private static void AppendCounts(System.Text.StringBuilder report, string tag)
        {
            var terrains = Terrain.activeTerrains;
            var totalTrees = 0;
            var terrainsWithTrees = 0;
            var zero = 0;
            for (var i = 0; i < terrains.Length; i++)
            {
                var data = terrains[i] != null ? terrains[i].terrainData : null;
                if (data == null)
                    continue;

                var count = data.treeInstanceCount;
                totalTrees += count;
                if (count > 0)
                    terrainsWithTrees++;
                else
                    zero++;
            }

            var placer = Object.FindFirstObjectByType<WorldNaturePlacer>(FindObjectsInactive.Include);
            var rootChildren = 0;
            if (placer != null)
            {
                var root = placer.transform.Find("NatureRoot");
                if (root != null)
                    rootChildren = root.childCount;
            }

            report.AppendLine("[" + tag + "] treeInstances=" + totalTrees +
                              " terrainsWithTrees=" + terrainsWithTrees +
                              " terrainsEmpty=" + zero +
                              " natureRootChildren=" + rootChildren);
        }
    }
}
#endif
