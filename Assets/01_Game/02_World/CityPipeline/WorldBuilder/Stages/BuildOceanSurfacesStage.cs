using System.Collections;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Builds Crest ocean surfaces immediately after hydrology carving.</summary>
    public sealed class BuildOceanSurfacesStage : WorldBuildStageBase
    {
        public BuildOceanSurfacesStage() : base(WorldBuildStageId.BuildOceanSurfaces)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.1f, "Building ocean surfaces");

            var hydrology = context.Artifacts?.Hydrology;
            if (hydrology == null)
                throw new WorldBuildStageException(Descriptor.Id, "HydrologyPlan is required.");

            var renderer = context.WorldBuilder?.OceanWaterRenderer;
            if (renderer == null)
            {
                Debug.LogWarning(
                    "[BuildOceanSurfacesStage] IOceanWaterRenderer not bound; skipping ocean.",
                    context.WorldBuilder);
                context.Progress?.Report(Descriptor.Id, 1f, "Skipped (no ocean renderer)");
                yield break;
            }

            BindOceanProfile(renderer, context.Profile);

            // Prefer live allocated terrain footprint so Crest WaterBody matches terrain exactly.
            var terrainBounds = WorldTerrainBoundsResolver.Resolve(
                context.WorldBuilder?.TileCatalog,
                context.Session);
            var request = PlanRequest(
                hydrology,
                context.Scope,
                context.Session,
                context.Profile?.Landforms,
                terrainBounds);

            var build = renderer.BuildOceanSurfaces(request);
            while (build.MoveNext())
            {
                context.Cancellation.ThrowIfRequested();
                yield return build.Current;
            }

            // Environment may have bound consumers before Crest existed; push again now.
            ApplyWeatherToConsumers(context);

            context.Progress?.Report(Descriptor.Id, 1f, "Ocean surfaces ready");
        }

        // The decision without the renderer, so the offline chain writes the same sheet.
        public static OceanSurfaceBuildRequest PlanRequest(
            HydrologyPlan hydrology,
            WorldBuildScope scope,
            WorldMapSession session,
            LandformProfile landforms,
            Rect terrainBounds)
        {
            var layout = WorldMapBoundaryLayout.Resolve(session, landforms);
            var stripDepth = landforms != null ? landforms.EdgeBarrierDepthMeters : 1100f;
            var surfaceBounds = terrainBounds;
            if (surfaceBounds.width <= 0f || surfaceBounds.height <= 0f)
                surfaceBounds = session.WorldBoundsXZ;
            return new OceanSurfaceBuildRequest(
                hydrology,
                scope,
                layout,
                stripDepth,
                surfaceBounds,
                session.OceanRingTiles,
                session.CoreWorldBoundsXZ);
        }

        private static void ApplyWeatherToConsumers(WorldBuildContext context)
        {
            var source = context.WorldBuilder?.WeatherSource;
            if (source == null)
                return;

            var snapshot = source.Current;
            var consumers = Object.FindObjectsByType<MonoBehaviour>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (var i = 0; i < consumers.Length; i++)
            {
                if (consumers[i] is not IWorldWeatherConsumer consumer)
                    continue;
                consumer.ApplyWeather(snapshot);
            }
        }

        private static void BindOceanProfile(IOceanWaterRenderer renderer, WorldGenerationProfile profile)
        {
            if (profile == null || renderer is not IWorldWaterProfileBinder binder)
                return;

            binder.BindProfile(profile.Water, profile.Hydrology);
        }
    }
}
