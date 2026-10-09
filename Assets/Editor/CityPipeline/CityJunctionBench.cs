#if UNITY_EDITOR
// CityJunctionBench.cs
// Queued entry point for the single-city road build in CityJunctionTest.unity, so junction geometry
// can be iterated in seconds instead of a world build.
//
// WHY A SEPARATE SCENE AND NOT THE WORLD. The pipeline stage BuildEasyRoadsMeshes is a thin wrapper
// over CityPrefabRoadNetworkBuilder.GenerateCityRoadNetworkRoutine - the single-city builder was
// WRAPPED, not replaced. But the stage additionally expects a primed WorldBuildArtifacts bag, and
// that bag is runtime-only (WorldBuildArtifacts is not [Serializable]), so it is empty in any fresh
// domain. Measured: invoking that stage against an empty bag deleted the whole generated road
// network and then failed in the world-state commit.
//
// GenerateCityRoadNetworkRoutine needs NO context and NO artifacts - layout, network, terrain
// flatten and mesh build all come from the builder's own configuration. So it is the honest
// iteration vehicle, and pointing it at a scene parked at (200000, 0, 200000) keeps it clear of
// the world's 144 terrains even when both scenes are loaded.
//
// The scene is opened ADDITIVELY, so World_Gen is never unloaded and its unsaved work is never at
// risk from this tool. A failed or repeated run in the bench costs nothing: the bench holds only
// generated road meshes.
//
// WHAT IT DOES NOT DO. It never saves World_Gen, never runs a pipeline stage, and never touches
// WorldBuildArtifacts.

using System;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Queued single-city road build for junction iteration.</summary>
    public static partial class CityJunctionBench
    {
        public const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/CityJunctionTest.unity";

        private const string JobName = "city junction bench build";
        private const float TimeoutSeconds = 600f;

        /// <summary>
        ///     Pinned layout seed for the bench.
        /// </summary>
        /// <remarks>
        ///     Without this the bench is not reproducible and cannot be used to compare anything.
        ///     <c>TryBuildFullCityNetworkContext</c> calls <c>workingLayout.RollNewSeed()</c> on EVERY
        ///     build, and that method seeds from <c>DateTime.UtcNow.Ticks</c>, so each run generated a
        ///     different city: different road positions, different vertex counts, and cameras framed on
        ///     the previous layout pointing at bare ground. A before/after measurement taken that way
        ///     compares two cities rather than a code change.
        /// </remarks>
        public const int BenchLayoutSeed = 20261007;

        /// <summary>Queues a normal single-city build (the real layout).</summary>
        public static string QueueCityBuild() => Queue(useTestLayout: false);

        /// <summary>Queues the built-in T-intersection test layout - the junction bench proper.</summary>
        public static string QueueTIntersection() => Queue(useTestLayout: true);

        private static string Queue(bool useTestLayout)
        {
            var label = useTestLayout ? JobName + " (T intersection)" : JobName + " (city)";
            return EditorJobQueue.TryBegin(label, () => Run(useTestLayout), out var error)
                ? "QUEUED '" + label + "' -> " + EditorJobQueue.StatusPath
                : "REFUSED: " + error;
        }

        [MenuItem("Tools/World/City Junction Bench \u2014 Generate City", priority = 74)]
        private static void MenuCity() => UnityEngine.Debug.Log("[CityJunctionBench] " + QueueCityBuild());

        [MenuItem("Tools/World/City Junction Bench \u2014 Generate T Intersection", priority = 75)]
        private static void MenuT() => UnityEngine.Debug.Log("[CityJunctionBench] " + QueueTIntersection());

        // ------------------------------------------------------------------ the job

        private static EditorJobResult Run(bool useTestLayout)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var builder = ResolveBuilder(out var sceneOpened, out var error);
            if (builder == null)
                return EditorJobResult.Failure(error);

            try
            {
                BuildCity(builder, useTestLayout);
                sw.Stop();
                return EditorJobResult.Success(Describe(builder, useTestLayout, sw.ElapsedMilliseconds, sceneOpened));
            }
            catch (Exception exception)
            {
                sw.Stop();
                return DescribeFailure(exception, sw.ElapsedMilliseconds);
            }
        }

        /// <summary>
        ///     Runs the bench build inline, in the caller's domain, and returns false with a reason instead of
        ///     throwing.
        /// </summary>
        /// <remarks>
        ///     Exists so a DIAGNOSTIC can build and then read what the build produced in one domain. The
        ///     layout's geometry lives in static fields that a domain reload wipes, so a probe run as its own
        ///     job after a build job can only describe the meshes, never the rectangles behind them.
        /// </remarks>
        public static bool BuildCityNow(out string error)
        {
            error = null;
            var builder = ResolveBuilder(out _, out var resolveError);
            if (builder == null)
            {
                error = resolveError;
                return false;
            }

            try
            {
                BuildCity(builder, useTestLayout: false);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
        }

        /// <summary>
        ///     The build itself: pin the seed, pump the routine to completion, save the bench scene.
        /// </summary>
        /// <remarks>
        ///     The seeded RNG, not just the layout seed, is pinned here: without it the bench is not
        ///     reproducible and cannot be used to compare anything.
        /// </remarks>
        private static void BuildCity(CityPrefabRoadNetworkBuilder builder, bool useTestLayout)
        {
            var layout = builder.Layout;
            if (layout != null)
            {
                layout.layoutSeed = BenchLayoutSeed;
                layout.Normalize();
            }

            CityPrefabRoadNetworkBuilder.PinnedLayoutSeed = BenchLayoutSeed;

            var routine = builder.GenerateCityRoadNetworkRoutine(useTestLayout);
            while (routine.MoveNext())
            {
                // Pumped to completion: the job runs on EditorApplication.update with no MCP request in
                // flight, so there is nothing to keep responsive.
            }

            EditorSceneManager.SaveScene(builder.gameObject.scene);
            FrameSceneView(builder);
        }

        /// <summary>
        ///     Turns a build failure into a job result that NAMES the fault.
        /// </summary>
        /// <remarks>
        ///     The message alone is not enough, and this has cost two sessions. An
        ///     ArgumentOutOfRangeException whose message is just "Index was out of range" names neither the
        ///     collection nor the frame, so a build failure was repeatedly misattributed to whatever had been
        ///     edited most recently. The stack trace goes to the console AND into the job details, because
        ///     the two are read by different tools.
        /// </remarks>
        private static EditorJobResult DescribeFailure(Exception exception, long elapsedMs)
        {
            Debug.LogException(exception);
            return EditorJobResult.Failure(
                exception.GetType().Name + ": " + exception.Message,
                "afterMs=" + elapsedMs.ToString(CultureInfo.InvariantCulture) +
                System.Environment.NewLine + exception.StackTrace);
        }

        /// <summary>
        ///     Finds the bench builder, opening the scene additively when it is not already loaded.
        ///     Additive rather than Single is the whole point: World_Gen must not be unloaded.
        /// </summary>
        private static CityPrefabRoadNetworkBuilder ResolveBuilder(out bool sceneOpened, out string error)
        {
            sceneOpened = false;
            error = null;

            var scene = SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                if (!System.IO.File.Exists(ScenePath))
                {
                    error = "bench scene not found at " + ScenePath;
                    return null;
                }

                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
                sceneOpened = true;
            }

            foreach (var root in scene.GetRootGameObjects())
            {
                var found = root.GetComponentInChildren<CityPrefabRoadNetworkBuilder>(true);
                if (found != null)
                    return found;
            }

            error = "no CityPrefabRoadNetworkBuilder in " + ScenePath;
            return null;
        }

        // ------------------------------------------------------------------ the report

        private static string Describe(
            CityPrefabRoadNetworkBuilder builder,
            bool useTestLayout,
            long elapsedMs,
            bool sceneOpened)
        {
            var sb = new StringBuilder();
            sb.AppendLine("bench=" + ScenePath + (sceneOpened ? " (opened additively for this run)" : ""));
            sb.AppendLine("layout=" + (useTestLayout ? "T intersection test" : "city") +
                          "  regionMode=" + builder.RegionModeActive);
            sb.AppendLine("buildMs=" + elapsedMs.ToString(CultureInfo.InvariantCulture));

            var network = builder.transform.Find(ProceduralRoadNetworkNames.NetworkRoot);
            if (network == null)
            {
                sb.AppendLine("network root '" + ProceduralRoadNetworkNames.NetworkRoot + "' NOT FOUND under the builder");
                return sb.ToString();
            }

            int strips = 0;
            long asphaltVerts = 0;
            long sidewalkVerts = 0;
            for (var i = 0; i < network.childCount; i++)
            {
                var folder = network.GetChild(i);
                var total = CountVerts(folder, out var objects);
                if (folder.name == ProceduralRoadNetworkNames.Asphalt)
                {
                    strips = objects;
                    asphaltVerts = total;
                }
                else if (folder.name == ProceduralRoadNetworkNames.Sidewalks)
                {
                    sidewalkVerts = total;
                }

                sb.AppendLine("  " + folder.name.PadRight(18) + " objects=" + objects + " verts=" + total);
            }

            sb.AppendLine("asphaltStrips=" + strips + " asphaltVerts=" + asphaltVerts +
                          " sidewalkVerts=" + sidewalkVerts);
            return sb.ToString();
        }

        private static long CountVerts(Transform folder, out int objects)
        {
            long total = 0;
            objects = 0;
            for (var i = 0; i < folder.childCount; i++)
            {
                var filter = folder.GetChild(i).GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null)
                    continue;
                total += filter.sharedMesh.vertexCount;
                objects++;
            }

            return total;
        }

        /// <summary>
        ///     Points the Scene view at what was just built.
        /// </summary>
        /// <remarks>
        ///     Not a nicety. The bench can sit anywhere, and a build that lands outside the current view
        ///     reads as "it generated nothing" - which is exactly how a working build was misread once
        ///     already. Frames the SIDEWALK bounds rather than the whole network, because the single-city
        ///     path recentres the city grid on the builder but leaves the authored inter-city highway on
        ///     its world path, so framing everything would zoom out to a 200 km road.
        /// </remarks>
        private static void FrameSceneView(CityPrefabRoadNetworkBuilder builder)
        {
            var view = SceneView.lastActiveSceneView;
            if (view == null)
                return;

            var network = builder.transform.Find(ProceduralRoadNetworkNames.NetworkRoot);
            var sidewalks = network != null ? network.Find(ProceduralRoadNetworkNames.Sidewalks) : null;
            if (sidewalks == null || sidewalks.childCount == 0)
                return;

            var filter = sidewalks.GetChild(0).GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                return;

            var bounds = filter.sharedMesh.bounds;
            var size = Mathf.Max(bounds.size.x, bounds.size.z) * 1.15f;
            view.Frame(new Bounds(bounds.center, new Vector3(size, size * 0.4f, size)), false);
        }
    }
}
#endif
