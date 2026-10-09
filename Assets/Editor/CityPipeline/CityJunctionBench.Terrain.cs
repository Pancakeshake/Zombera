#if UNITY_EDITOR
// CityJunctionBench.Terrain.cs
// Ground for the bench city.
//
// WHY THE BENCH NEEDS ONE AT ALL. The bench scene is parked away from the world's terrains on purpose, so
// it builds with NO terrain in it. Everything that samples ground height then silently does the wrong
// thing: CityLotTerrainPainter reports "No active terrains - terrain painting skipped" once per lot and
// paints nothing, and props are seated at y=0 because that is the only height available. Measured before
// this existed: 23 skipped paints in one run, all 16 content steps reporting ok.
//
// The shape deliberately follows WorldTerrainGridAllocator: a root named WorldTerrainGrid and tiles named
// Terrain_<x>_<z>, because that is what WorldTileInfoUtility.TryGetWorldTerrainGridTerrains looks for. The
// resolutions follow TerrainGridProfile's defaults (513 / 512 / 1024 / 512), except the vertical size,
// which is 60 m rather than the profile's 1000 m: a flat bench does not need a kilometre of range, and a
// smaller range puts the same 16-bit height on far finer ground steps.

using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Ground for the junction bench.</summary>
    public static partial class CityJunctionBench
    {
        private const string TerrainMenuPath = "Tools/World/City Junction Bench \u2014 Create Ground Terrain";

        /// <summary>Root the project's terrain lookups expect.</summary>
        private const string TerrainGridRootName = "WorldTerrainGrid";

        /// <summary>Metres per terrain side. One tile covers the whole bench with room to spare.</summary>
        private const float BenchTerrainSizeMeters = 1000f;

        /// <summary>Vertical range of the bench ground. Flat, so this only sets the height quantum.</summary>
        private const float BenchTerrainVerticalMeters = 60f;

        private const int BenchHeightmapResolution = 513;
        private const int BenchAlphamapResolution = 512;
        private const int BenchBaseMapResolution = 1024;
        private const int BenchDetailResolution = 512;

        /// <summary>Queues creation of the bench ground, then reports what the scene now contains.</summary>
        public static string QueueTerrain() => EditorJobQueue.TryBegin("bench terrain", RunTerrainJob, out var error)
            ? "QUEUED 'bench terrain' -> " + EditorJobQueue.StatusPath
            : "REFUSED: " + error;

        [MenuItem(TerrainMenuPath, priority = 72)]
        private static void MenuTerrain() => UnityEngine.Debug.Log("[CityJunctionBench] " + QueueTerrain());

        private static EditorJobResult RunTerrainJob()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
                return EditorJobResult.Failure("bench scene not loaded");

            var report = new StringBuilder();
            var before = Terrain.activeTerrains.Length;

            var created = CreateBenchTerrain(scene, report);
            if (created == null)
                return EditorJobResult.Failure("could not create the bench terrain", report.ToString());

            EditorSceneManager.SaveScene(scene);
            report.AppendLine("activeTerrains=" + before + " -> " + Terrain.activeTerrains.Length);
            report.AppendLine("totalMs=(synchronous)");
            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>
        ///     Creates the flat ground tile, replacing any existing one under the same root so the step is
        ///     idempotent — a second run must not leave the scene with two overlapping terrains.
        /// </summary>
        private static Terrain CreateBenchTerrain(
            UnityEngine.SceneManagement.Scene scene,
            StringBuilder report)
        {
            var existingRoot = FindRoot(scene, TerrainGridRootName);
            if (existingRoot != null)
            {
                report.AppendLine("removed existing " + TerrainGridRootName);
                Object.DestroyImmediate(existingRoot.gameObject);
            }

            var data = new TerrainData
            {
                heightmapResolution = BenchHeightmapResolution,
                alphamapResolution = BenchAlphamapResolution,
                baseMapResolution = BenchBaseMapResolution,
                size = new Vector3(BenchTerrainSizeMeters, BenchTerrainVerticalMeters, BenchTerrainSizeMeters)
            };

            try
            {
                data.SetDetailResolution(BenchDetailResolution, 16);
            }
            catch (System.Exception exception)
            {
                report.AppendLine("detail resolution rejected: " + exception.Message);
            }

            // A flat tile is the whole point: the bench exists to inspect city geometry, and undulating
            // ground would fold that inspection into a terrain question. SetHeights with a zeroed array is
            // explicit rather than relying on a new TerrainData already being flat.
            var heights = new float[BenchHeightmapResolution, BenchHeightmapResolution];
            data.SetHeights(0, 0, heights);

            var go = Terrain.CreateTerrainGameObject(data);
            go.name = "Terrain_0_0";
            var root = new GameObject(TerrainGridRootName);
            root.transform.SetParent(null, false);
            go.transform.SetParent(root.transform, false);

            // Centred on the origin, which is where the bench city's layout centre is: the ring spans
            // X -216..216 and Z -248..216, so one 1000 m tile covers it with ~250 m to spare on every side.
            go.transform.position = new Vector3(
                -BenchTerrainSizeMeters * 0.5f, 0f, -BenchTerrainSizeMeters * 0.5f);

            var terrain = go.GetComponent<Terrain>();
            report.AppendLine("created " + go.name + " under " + TerrainGridRootName);
            report.AppendLine("  size=" + F(BenchTerrainSizeMeters) + " x " + F(BenchTerrainSizeMeters) +
                              " m  vertical=" + F(BenchTerrainVerticalMeters) + " m");
            report.AppendLine("  position=(" + F(go.transform.position.x) + ", " + F(go.transform.position.y) +
                              ", " + F(go.transform.position.z) + ")");
            report.AppendLine("  covers X[" + F(go.transform.position.x) + ".." +
                              F(go.transform.position.x + BenchTerrainSizeMeters) + "]  Z[" +
                              F(go.transform.position.z) + ".." +
                              F(go.transform.position.z + BenchTerrainSizeMeters) + "]");
            report.AppendLine("  heightmap=" + BenchHeightmapResolution + " alphamap=" + BenchAlphamapResolution +
                              " baseMap=" + BenchBaseMapResolution + " detail=" + BenchDetailResolution +
                              "  => " + F(BenchTerrainSizeMeters / (BenchHeightmapResolution - 1)) +
                              " m per height step, " + F(BenchTerrainSizeMeters / BenchAlphamapResolution) +
                              " m per splat cell");
            report.AppendLine("  terrainLayers=" + (terrain != null && terrain.terrainData != null
                ? terrain.terrainData.terrainLayers.Length
                : 0) + "  (0 means lot painting has no layer to write into)");
            return terrain;
        }

        private static Transform FindRoot(UnityEngine.SceneManagement.Scene scene, string name)
        {
            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == name)
                    return roots[i].transform;
            }

            return null;
        }

        private static string F(float value) => value.ToString("F2", CultureInfo.InvariantCulture);
    }
}
#endif
