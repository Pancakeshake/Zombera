#if UNITY_EDITOR
// CityJunctionBench.CityCreation.cs
// The FULL single-city creation sequence, run against the bench city, in the order the WorldBuilder
// registry runs it — but without the WorldBuilder DAG behind it.
//
// WHY THIS IS WRITTEN OUT HERE RATHER THAN DRIVING THE REGISTRY. Every content stage in the registry is
// a thin wrapper over one public method on CityPrefabRoadNetworkBuilder (GenerateDistrictLotsStage calls
// b.GenerateDistrictLots(), GenerateStreetLampsStage calls b.GenerateStreetLamps(), and so on). Those
// stages also route their output through WorldBuildArtifacts and the WorldState projections, which is
// exactly the "world builder pipeline" this is deliberately NOT: the bench has no landforms, no city
// pads and no state manager, and does not want them. What the bench needs is the city CONTENT, on the
// city the bench already builds.
//
// WHAT IT PRODUCES: roads and sidewalks, named areas, district lots, lot terrain, placed buildings,
// fences, parks, city trees, driveways, and the whole StreetDressing block — road markings, traffic
// lights, street signs, street lamps, power lines, street furniture and parked cars.
//
// ORDER IS THE REGISTRY'S ORDER (WorldBuildStageRegistry.BuildDefaultDescriptors): roads before lots
// before buildings before fences before trees, and the dressing block after the meshes it decorates.
// Reordering it will place props against roads that do not exist yet.
//
// EVERY STEP IS ISOLATED. A step that throws does not lose the ones that already ran, and every step
// reports how many objects the scene gained, so "this produced nothing" is distinguishable from "this
// never ran" — a distinction that a single boolean at the end cannot make.

using System;
using System.Collections;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Full single-city content creation for the junction bench.</summary>
    public static partial class CityJunctionBench
    {
        private const string CreateMenuPath = "Tools/World/City Junction Bench \u2014 Generate City + All Content";

        /// <summary>Human-readable name of a content step, and the call it makes.</summary>
        private readonly struct CityStep
        {
            public CityStep(string label, Action<CityPrefabRoadNetworkBuilder> run)
            {
                Label = label;
                Run = run;
            }

            public string Label { get; }
            public Action<CityPrefabRoadNetworkBuilder> Run { get; }
        }

        /// <summary>
        ///     The registry's content order, expressed as calls on the builder.
        /// </summary>
        /// <remarks>
        ///     The roads step is the resumable routine rather than the blocking overload, because the
        ///     routine is the one that honours <see cref="CityPrefabRoadNetworkBuilder.PinnedLayoutSeed"/>.
        /// </remarks>
        private static CityStep[] BuildCitySteps() => new[]
        {
            new CityStep("roads + meshes", b => Pump(b.GenerateCityRoadNetworkRoutine(false))),
            new CityStep("named areas", b => b.GenerateNamedAreas()),
            new CityStep("district lots", b => b.GenerateDistrictLots()),
            new CityStep("place buildings", b => b.PlaceBuildingsInAreas()),
            new CityStep("lot terrain", b => b.GenerateDistrictLotTerrain()),
            new CityStep("sidewalk crossings", b => b.GenerateSidewalkDrivewayCrossings()),
            new CityStep("fences", b => b.GenerateDistrictFences()),
            new CityStep("parks", b => b.BuildParks()),
            new CityStep("city trees", b => b.PlaceTrees()),
            new CityStep("driveways", b => b.GenerateDrivewayMeshes()),
            new CityStep("road markings", b => b.GenerateRoadDecals()),
            new CityStep("traffic lights", b => b.GenerateTrafficLights()),
            new CityStep("street signs", b => b.GenerateStreetSigns()),
            new CityStep("street lamps", b => b.GenerateStreetLamps()),
            new CityStep("power lines", b => b.GeneratePowerLines()),
            new CityStep("street furniture", b => b.GenerateStreetFurniture()),
            new CityStep("parked cars", b => b.GenerateParkedCars())
        };

        /// <summary>Queues the full city creation, rebuilding from a clean slate.</summary>
        public static string QueueCityWithContent() => QueueCityWithContent(wipeFirst: true);

        /// <summary>
        ///     Queues the full city creation.
        /// </summary>
        /// <param name="wipeFirst">
        ///     Clear every generated object first. Default true so a run is idempotent: without it, a
        ///     second run stacks a second city on the first, because the content steps ADD to what is
        ///     there rather than replacing it.
        /// </param>
        public static string QueueCityWithContent(bool wipeFirst)
        {
            var label = "bench city + all content" + (wipeFirst ? " (wipe first)" : string.Empty);
            return EditorJobQueue.TryBegin(label, () => RunCityWithContent(wipeFirst), out var error)
                ? "QUEUED '" + label + "' -> " + EditorJobQueue.StatusPath
                : "REFUSED: " + error;
        }

        [MenuItem(CreateMenuPath, priority = 73)]
        private static void MenuCityWithContent() =>
            UnityEngine.Debug.Log("[CityJunctionBench] " + QueueCityWithContent());

        private static EditorJobResult RunCityWithContent(bool wipeFirst)
        {
            var started = System.Diagnostics.Stopwatch.StartNew();
            var builder = ResolveBuilder(out _, out var error);
            if (builder == null)
                return EditorJobResult.Failure(error);

            var report = new StringBuilder();
            report.AppendLine("bench=" + ScenePath);
            report.AppendLine("seed=" + BenchLayoutSeed + "  wipeFirst=" + wipeFirst);
            report.AppendLine();

            try
            {
                builder.Layout.layoutSeed = BenchLayoutSeed;
                builder.Layout.Normalize();
                CityPrefabRoadNetworkBuilder.PinnedLayoutSeed = BenchLayoutSeed;

                if (wipeFirst)
                    builder.ClearAllGeneratedCityContent();

                var before = CountSceneObjects();
                var steps = BuildCitySteps();
                var failures = 0;
                for (var i = 0; i < steps.Length; i++)
                    failures += RunStep(report, builder, steps[i], i + 1, steps.Length, before, started);

                report.AppendLine();
                report.AppendLine("steps=" + steps.Length + " failed=" + failures);
                report.AppendLine("sceneObjects=" + before + " -> " + CountSceneObjects());
                AppendContainerCensus(report, builder);

                EditorSceneManager.SaveScene(builder.gameObject.scene);
                FrameSceneView(builder);
                report.AppendLine("totalMs=" + started.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));

                return failures == 0
                    ? EditorJobResult.Success(report.ToString())
                    : EditorJobResult.Failure(failures + " of " + steps.Length + " steps failed",
                        report.ToString());
            }
            catch (Exception exception)
            {
                return DescribeFailure(exception, started.ElapsedMilliseconds);
            }
        }

        /// <summary>
        ///     Runs one step, reporting what it cost and how much it added. Returns 1 when it FAILED, so the
        ///     caller can count failures without a second collection.
        /// </summary>
        private static int RunStep(
            StringBuilder report,
            CityPrefabRoadNetworkBuilder builder,
            CityStep step,
            int index,
            int total,
            int baselineObjects,
            System.Diagnostics.Stopwatch started)
        {
            var stepWatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                step.Run(builder);
                stepWatch.Stop();
                var now = CountSceneObjects();
                report.AppendLine(Pad2(index) + "/" + total + " " + step.Label.PadRight(18) +
                                  " ok    " + stepWatch.ElapsedMilliseconds.ToString("D6") + "ms" +
                                  "   objects " + baselineObjects + " -> " + now +
                                  "  (+" + (now - baselineObjects) + ")" +
                                  "   at " + started.ElapsedMilliseconds + "ms");
                return 0;
            }
            catch (Exception exception)
            {
                stepWatch.Stop();
                report.AppendLine(Pad2(index) + "/" + total + " " + step.Label.PadRight(18) +
                                  " FAIL  " + stepWatch.ElapsedMilliseconds.ToString("D6") + "ms" +
                                  "   " + exception.GetType().Name + ": " + exception.Message);
                UnityEngine.Debug.LogException(exception);
                return 1;
            }
        }

        /// <summary>
        ///     What each generated root actually contains. This is the check that a step produced geometry
        ///     rather than merely returning: a step can succeed and place nothing when its prefab source is
        ///     missing.
        /// </summary>
        private static void AppendContainerCensus(StringBuilder report, CityPrefabRoadNetworkBuilder builder)
        {
            report.AppendLine();
            report.AppendLine("--- generated roots under the builder ---");
            var roots = builder.transform;
            for (var i = 0; i < roots.childCount; i++)
            {
                var child = roots.GetChild(i);
                var renderers = child.GetComponentsInChildren<Renderer>(true).Length;
                var filters = child.GetComponentsInChildren<MeshFilter>(true).Length;
                if (renderers == 0 && filters == 0 && child.childCount == 0)
                    continue;

                report.AppendLine("  " + child.name.PadRight(30) +
                                  " children=" + child.childCount.ToString().PadLeft(5) +
                                  " renderers=" + renderers.ToString().PadLeft(6) +
                                  " meshFilters=" + filters.ToString().PadLeft(6));
            }
        }

        private static int CountSceneObjects()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
                return 0;

            var count = 0;
            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
                count += roots[i].GetComponentsInChildren<Transform>(true).Length;
            return count;
        }

        private static void Pump(IEnumerator routine)
        {
            while (routine.MoveNext())
            {
                // Pumped to completion: the job runs on EditorApplication.update with no MCP request in
                // flight, so there is nothing to keep responsive.
            }
        }

        private static string Pad2(int value) => value.ToString("D2", CultureInfo.InvariantCulture);
    }
}
#endif
