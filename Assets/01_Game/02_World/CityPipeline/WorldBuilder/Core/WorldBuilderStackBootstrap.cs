using System;
using System.Reflection;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.State;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.CityPipeline.WorldBuilder.Views;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Idempotent runtime wiring for the scene-visible World Builder stack.
    /// Used by the pipeline and editor provisioning.
    /// </summary>
    public static class WorldBuilderStackBootstrap
    {
        private const string EnviroEnvironmentBackendType = "Zombera.World.Enviro.EnviroWorldEnvironmentBackend";
        private const string LegacySplineRiverBackendType =
            "Zombera.World.CityPipeline.WorldBuilder.SplineRiverSurfaceBackend";

        private static bool _loggedEnsure;
        private static bool _loggedMissingWater;

        public static bool Ensure(
            WorldBuilderService service,
            CityPrefabRoadNetworkBuilder cityBuilder = null,
            WorldGenerationProfile profile = null)
        {
            if (service == null)
                return false;

            var go = service.gameObject;
            var changed = false;

            var catalog = EnsureComponent<WorldTileCatalog>(go, ref changed);
            var stateManager = EnsureComponent<WorldStateManager>(go, ref changed);
            var viewRegistry = EnsureComponent<WorldStateViewRegistry>(go, ref changed);
            var materializer = EnsureComponent<WorldBuildingMaterializer>(go, ref changed);
            var surfacePainter = EnsureComponent<WorldSurfacePainter>(go, ref changed);
            var syncBackend = EnsureComponent<MicroSplatAlphamapSyncBackend>(go, ref changed);
            var weatherDirector = EnsureComponent<WorldWeatherDirector>(go, ref changed);
            var naturePlacer = EnsureComponent<WorldNaturePlacer>(go, ref changed);
            var poiSink = EnsureComponent<WorldPoiSink>(go, ref changed);

            // The owned water stack, provisioned through its own registration hook rather than by looking a type up by
            // name. A missing hook means the water assembly is not loaded, which is reported once and leaves the water
            // stages to warn rather than failing the build.
            var water = WorldWaterStackProvisioner.Provision(go);
            var environmentBackend = EnsureIntegrationComponent(go, EnviroEnvironmentBackendType, ref changed);

            if (surfacePainter != null && syncBackend != null)
                changed |= surfacePainter.BindSyncBackend(syncBackend);

            changed |= RemoveLegacyComponent(go, LegacySplineRiverBackendType);

            if (!water.HasRenderer && !_loggedMissingWater)
            {
                Debug.LogWarning(
                    "[WorldBuilderStackBootstrap] No water stack registered; the ocean and inland water stages will " +
                    "report no renderer and generate nothing. Check that Zombera.World.Water is present and loaded.",
                    service);
                _loggedMissingWater = true;
            }

            changed |= service.BindPipelineReferences(new WorldBuilderPipelineBindArgs
            {
                Profile = profile,
                TileCatalog = catalog,
                StateManager = stateManager,
                SurfacePainter = surfacePainter,
                OceanWaterRenderer = water.OceanRenderer,
                WaterRenderer = water.WaterRenderer,
                WaterAuthoring = water.AuthoringSource,
                EnvironmentBackend = environmentBackend,
                WeatherSource = weatherDirector,
                NaturePlacer = naturePlacer,
                PoiSink = poiSink
            });

            // BUILDING VIEWS NEED A RESOLVER IN A PLAYER TOO, and until this existed they had none - the materializer
            // warned "Missing IBuildingArchetypeResolver; building views will not materialize" and a built player
            // rendered terrain, HUD and squadmates over an empty field. The editor branch below only ever supplied the
            // EDITOR resolver, and EditorAssembledBuildingArchetypeResolver is compiled out of a player by its own
            // #if UNITY_EDITOR, so nothing in a build implemented IBuildingArchetypeResolver at all.
            //
            // StreamedCityCatalogArchetypeResolver is the runtime-safe one: it reads a StreamedCityCatalog
            // ScriptableObject, whose entries carry real prefab references, so the prefabs ship in the build.
            var runtimeResolver = EnsureComponent<StreamedCityCatalogArchetypeResolver>(go, ref changed);

#if UNITY_EDITOR
            var editorResolver = EnsureComponent<EditorAssembledBuildingArchetypeResolver>(go, ref changed);
            editorResolver?.Configure(cityBuilder);
            materializer?.Configure(stateManager, catalog, viewRegistry,
                ResolveArchetypeResolver(editorResolver, runtimeResolver));
#else
            materializer?.Configure(stateManager, catalog, viewRegistry, runtimeResolver);
#endif

            if (changed && !_loggedEnsure)
            {
                Debug.Log("[WorldBuilderStackBootstrap] Ensured World Builder pipeline stack.", service);
                _loggedEnsure = true;
            }

            return changed;
        }

        /// <summary>
        ///     Prefers the editor resolver, which can read the world state's own assembled catalog, and falls back to the
        ///     runtime one, which reads a <c>StreamedCityCatalog</c> asset and works in a build.
        /// </summary>
        private static IBuildingArchetypeResolver ResolveArchetypeResolver(
            IBuildingArchetypeResolver editorResolver,
            IBuildingArchetypeResolver runtimeResolver)
        {
            return editorResolver ?? runtimeResolver;
        }

        public static bool IsComplete(WorldBuilderService service)
        {
            if (service == null)
                return false;

            var go = service.gameObject;
            if (go.GetComponent<WorldTileCatalog>() == null) return false;
            if (go.GetComponent<WorldStateManager>() == null) return false;
            if (go.GetComponent<WorldStateViewRegistry>() == null) return false;
            if (go.GetComponent<WorldBuildingMaterializer>() == null) return false;
            if (go.GetComponent<WorldSurfacePainter>() == null) return false;
            if (go.GetComponent<MicroSplatAlphamapSyncBackend>() == null) return false;
            if (go.GetComponent<WorldWeatherDirector>() == null) return false;
            if (!WorldWaterStackProvisioner.IsRegistered)
                return false;
            if (FindType(EnviroEnvironmentBackendType) != null &&
                go.GetComponent(FindType(EnviroEnvironmentBackendType)) == null)
                return false;

            return service.TileCatalog != null
                   && service.StateManager != null
                   && service.SurfacePainter != null
                   && service.OceanWaterRenderer != null
                   && service.WaterRenderer != null
                   && service.WeatherSource != null
                   && service.EnvironmentBackend != null
                   && service.NaturePlacer != null
                   && service.PoiSink != null;
        }

        private static T EnsureComponent<T>(GameObject go, ref bool changed) where T : Component
        {
            var existing = go.GetComponent<T>();
            if (existing != null)
                return existing;

            changed = true;
            return go.AddComponent<T>();
        }

        private static MonoBehaviour EnsureIntegrationComponent(
            GameObject go,
            string typeName,
            ref bool changed)
        {
            var type = FindType(typeName);
            if (type == null)
                return null;

            var existing = go.GetComponent(type) as MonoBehaviour;
            if (existing != null)
                return existing;

            changed = true;
            return go.AddComponent(type) as MonoBehaviour;
        }

        private static bool RemoveLegacyComponent(GameObject go, string typeName)
        {
            var type = FindType(typeName);
            if (type == null)
                return false;

            var existing = go.GetComponent(type);
            if (existing == null)
                return false;

            if (Application.isPlaying)
                UnityEngine.Object.Destroy(existing);
            else
                UnityEngine.Object.DestroyImmediate(existing);
            return true;
        }

        private static Type FindType(string typeName)
        {
            var direct = Type.GetType(typeName);
            if (direct != null)
                return direct;

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (var i = 0; i < assemblies.Length; i++)
            {
                try
                {
                    var type = assemblies[i].GetType(typeName);
                    if (type != null)
                        return type;
                }
                catch (ReflectionTypeLoadException)
                {
                    // Ignore unloadable assemblies.
                }
            }

            return null;
        }
    }
}
