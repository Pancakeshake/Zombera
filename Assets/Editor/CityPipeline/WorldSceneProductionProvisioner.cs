#if UNITY_EDITOR
// WorldSceneProductionProvisioner.cs
//
// Brings the PRODUCTION scene (Assets/00_Scenes/00_Game/World.unity) up to the wiring the runtime World Builder
// pipeline requires, and saves that scene.
//
// WHY A QUEUED JOB AND NOT A MENU-ONLY ACTION: the same reason every other world-side operation is queued - the work
// runs on EditorApplication.update with no MCP request in flight, so a client retry cannot run it twice and it can
// never time out mid-way. See EditorJobQueue's own header.
//
// WHY IT OPENS ADDITIVELY AND NEVER TOUCHES THE OTHER SCENE: the authoring scene (World_Gen.unity) is ~1.7 GB and is
// routinely left DIRTY after a build. A Single-mode open would close it and DISCARD those edits without a prompt, and
// saving it is forbidden outright. So: additive open, explicit scene-scoped lookups, and SaveScene on World.unity only.

using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>Provisions the city road stack and World Builder stack into the production World scene.</summary>
    internal static class WorldSceneProductionProvisioner
    {
        public const string WorldScenePath = "Assets/00_Scenes/00_Game/World.unity";

        private const string MenuPath = "Tools/World/Provision Production World Scene (Queued)";

        /// <summary>Queues the provisioning. Returns false only when the job was refused.</summary>
        public static bool TryQueueProvisioning(out string error) =>
            EditorJobQueue.TryBegin("Provision production World scene", Run, out error);

        [MenuItem(MenuPath)]
        private static void MenuProvision()
        {
            if (!TryQueueProvisioning(out var error))
                Debug.LogError("[WorldSceneProductionProvisioner] " + error);
        }

        private static EditorJobResult Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return EditorJobResult.Failure("Refusing to provision scenes while in play mode.");

            var report = new StringBuilder();

            if (!TryResolveWorldScene(out var scene, out var sceneError, report))
                return EditorJobResult.Failure(sceneError, report.ToString());

            var wasDirty = scene.isDirty;
            var previousActive = SceneManager.GetActiveScene();
            EditorSceneManager.SetActiveScene(scene);

            try
            {
                var service = FindServiceInScene(scene);
                if (service == null)
                {
                    return EditorJobResult.Failure(
                        "No WorldBuilderService in " + WorldScenePath + ".",
                        report.ToString());
                }

                report.AppendLine("service=" + DescribeObject(service));
                var before = CountStackComponents(service.gameObject);

                var builder = EnsureCityBuilder(service);
                CityPrefabRoadStackProvisioner.EnsureForBuilder(builder);
                var wiredScriptableObjects = CityPrefabRoadNetworkBuilderEditor.AutoWireMissingScriptableObjects(builder);
                builder.RefreshReferences();
                report.AppendLine("cityBuilder=" + DescribeObject(builder));
                report.AppendLine("cityBuilderScriptableObjectsWired=" + wiredScriptableObjects);

                var stackChanged = WorldBuilderStackProvisioner.EnsureForService(service, builder);
                report.AppendLine("worldBuilderStackChanged=" + stackChanged);

                var after = CountStackComponents(service.gameObject);
                report.AppendLine("stackComponentsBefore=" + before);
                report.AppendLine("stackComponentsAfter=" + after);
                AppendBindingReport(service, report);

                if (service.Profile == null)
                    return EditorJobResult.Failure(
                        "WorldBuilderService has no profile; the pipeline cannot run.", report.ToString());

                if (builder.RegionAsset == null && service.Profile.CityRegion == null)
                    return EditorJobResult.Failure(
                        "Neither CityPrefabRoadNetworkBuilder.RegionAsset nor WorldGenerationProfile.CityRegion is " +
                        "assigned, so ApplyCitySitePlan has no template to bind.", report.ToString());

                var saved = EditorSceneManager.SaveScene(scene);
                report.AppendLine("wasDirtyBeforeProvisioning=" + wasDirty);
                report.AppendLine("sceneSaved=" + saved);
                if (!saved)
                    return EditorJobResult.Failure("Scene save returned false for " + WorldScenePath, report.ToString());
            }
            finally
            {
                if (previousActive.IsValid() && previousActive.isLoaded && previousActive != scene)
                    EditorSceneManager.SetActiveScene(previousActive);
            }

            return EditorJobResult.Success(report.ToString());
        }

        /// <summary>
        ///     Resolves World.unity among the loaded scenes, opening it ADDITIVELY when it is not already open.
        /// </summary>
        private static bool TryResolveWorldScene(out Scene scene, out string error, StringBuilder report)
        {
            scene = SceneManager.GetSceneByPath(WorldScenePath);
            if (scene.IsValid() && scene.isLoaded)
            {
                report.AppendLine("worldScene=alreadyOpen");
                error = null;
                return true;
            }

            report.AppendLine("worldScene=openedAdditively");
            try
            {
                scene = EditorSceneManager.OpenScene(WorldScenePath, OpenSceneMode.Additive);
            }
            catch (System.Exception exception)
            {
                error = "Could not open " + WorldScenePath + ": " + exception.Message;
                return false;
            }

            if (scene.IsValid() && scene.isLoaded)
            {
                error = null;
                return true;
            }

            error = "OpenScene returned an invalid scene for " + WorldScenePath;
            return false;
        }

        /// <summary>
        ///     Scene-scoped search for the service. Deliberately NOT FindFirstObjectByType: while the authoring scene is
        ///     also open, a global search can return ITS service, and provisioning the wrong scene's stack would look
        ///     like success.
        /// </summary>
        private static WorldBuilderService FindServiceInScene(Scene scene)
        {
            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
            {
                var service = roots[i].GetComponentInChildren<WorldBuilderService>(true);
                if (service != null)
                    return service;
            }

            return null;
        }

        private static CityPrefabRoadNetworkBuilder EnsureCityBuilder(WorldBuilderService service)
        {
            var host = service.gameObject;
            var builder = host.GetComponent<CityPrefabRoadNetworkBuilder>();
            if (builder != null)
                return builder;

            builder = Undo.AddComponent<CityPrefabRoadNetworkBuilder>(host);
            Debug.Log(
                "[WorldSceneProductionProvisioner] Added CityPrefabRoadNetworkBuilder to '" + host.name +
                "'. The runtime pipeline requires one: BuildEasyRoadsMeshes throws without it, RunRange stops at that " +
                "stage, and no tile ever reaches ContentReady.",
                builder);
            return builder;
        }

        private static int CountStackComponents(GameObject host) => host.GetComponents<Component>().Length;

        private static void AppendBindingReport(WorldBuilderService service, StringBuilder report)
        {
            report.AppendLine("profile=" + DescribeObject(service.Profile));
            report.AppendLine("tileCatalog=" + DescribeObject(service.TileCatalog));
            report.AppendLine("stateManager=" + DescribeObject(service.StateManager));
            report.AppendLine("surfacePainter=" + DescribeObject(service.SurfacePainter));
            report.AppendLine("oceanWaterRenderer=" + DescribeObject(service.OceanWaterRenderer));
            report.AppendLine("waterRenderer=" + DescribeObject(service.WaterRenderer));
            report.AppendLine("waterAuthoring=" + DescribeObject(service.WaterAuthoring));
            report.AppendLine("naturePlacer=" + DescribeObject(service.NaturePlacer));
            report.AppendLine("poiSink=" + DescribeObject(service.PoiSink));
            report.AppendLine("environmentBackend=" + DescribeObject(service.EnvironmentBackend));
            report.AppendLine("weatherSource=" + DescribeObject(service.WeatherSource));
            report.AppendLine("stackComplete=" + WorldBuilderStackBootstrap.IsComplete(service));
        }

        /// <summary>
        ///     Names a value that may be a <see cref="UnityEngine.Object"/>, a component reached through one of the
        ///     World Builder interfaces (water, nature, POI, weather, environment), or null.
        /// </summary>
        /// <remarks>
        ///     Takes <c>object</c> rather than <c>Object</c> because half the slots this reports on are INTERFACES, and
        ///     an interface reference does not convert to <c>UnityEngine.Object</c>. The <c>!= null</c> below is
        ///     Unity's overloaded comparison, so a destroyed object reports NULL instead of throwing on <c>.name</c>.
        /// </remarks>
        private static string DescribeObject(object value)
        {
            var unityObject = value as Object;
            if (unityObject != null)
                return unityObject.name;

            if (value == null)
                return "NULL";

            return value.GetType().Name + " (destroyed or non-Unity)";
        }
    }
}
#endif
