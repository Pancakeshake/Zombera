using System.Collections;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Resolves Ford/Causeway/Bridge policies for ocean road crossings.</summary>
    public sealed class ResolveWaterCrossingsStage : WorldBuildStageBase
    {
        public ResolveWaterCrossingsStage() : base(WorldBuildStageId.ResolveWaterCrossings)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context?.Artifacts?.Roads == null)
                throw new WorldBuildStageException(Descriptor.Id, "RoadNetworkRuntime is required.");
            if (context.Profile?.Hydrology == null)
                throw new WorldBuildStageException(Descriptor.Id, "HydrologyProfile is required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.05f, "Resolving ocean water crossings");

            context.WorldBuilder?.BindArtifactFields(
                context.Artifacts.Landforms,
                context.Artifacts.Biomes,
                context.Artifacts.Hydrology);

            var terrainQuery = context.WorldBuilder?.TerrainQuery;
            var hydrologyQuery = context.WorldBuilder?.HydrologyQuery;
            var roadSettings = context.Profile.RoadNetworkSettings;
            var bankExtension = roadSettings != null ? roadSettings.bridgeBankExtensionMeters : 0f;
            var deckUnderside = BridgeDeckGeometry.MeasureUndersideOffsetMeters(
                roadSettings != null ? roadSettings.bridgeMidPrefab : null);
            if (roadSettings != null && roadSettings.bridgeMidPrefab != null && deckUnderside >= -0.001f)
            {
                Debug.LogWarning(
                    "[ResolveWaterCrossings] deck prefab reports no measurable underside; the water " +
                    "clearance floor uses the deck TOP, which is optimistic by the slab thickness.");
            }

            var crossings = WaterCrossingScanner.Scan(
                context.Artifacts.Roads,
                terrainQuery,
                hydrologyQuery,
                context.Profile.Hydrology,
                bankExtension,
                deckUnderside,
                // City pads already exist at this stage (ApplyCityPads runs before roads); passing them lets the
                // ramp cap on the first pad footprint instead of climbing through it. Tunnel portals do NOT
                // exist yet - ResolveMountainTunnels runs after this stage - so they stay a live/report check.
                context.Artifacts.CityPads);

            context.Artifacts.SetCrossings(crossings);
            if (context.Artifacts.Hydrology != null)
                context.Artifacts.Hydrology.SetCrossings(crossings);

            var oceanRenderer = context.WorldBuilder?.OceanWaterRenderer;
            if (oceanRenderer != null && context.Profile.Hydrology != null)
            {
                oceanRenderer.ResyncOceanToBounds(
                    context.Session.WorldBoundsXZ,
                    context.Profile.Hydrology.SeaLevelWorldY);
            }

            Debug.Log($"[ResolveWaterCrossings] Crossings={crossings.Count}");
            context.Progress?.Report(Descriptor.Id, 1f, $"Crossings={crossings.Count}");
            yield break;
        }
    }
}
