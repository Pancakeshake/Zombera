using System.Collections;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Wraps <see cref="Zombera.World.Roads.CityPrefabRoadNetworkBuilder.PlaceBuildingsInAreas"/>.</summary>
    public sealed class PlaceBuildingsStage : WorldBuildStageBase
    {
        public PlaceBuildingsStage() : base(WorldBuildStageId.PlaceBuildings)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.1f, "Starting");
            var builder = CityBuilderStageUtility.RequireBuilder(context, Descriptor.Id);
            var hasStateSink = WorldStateStageCaptureUtility.TryGetActiveStage(
                context, Descriptor.Id, out var stage);
            var previousRecordUndo = builder.RecordGeneratedContentUndo;
            var previousReservations = builder.BusReservations;

            try
            {
                // Mirrors BuildEasyRoadsMeshesStage: a pipeline run records no editor undo for generated
                // content. Placing ~4,500 furnished buildings cannot be made undoable inside Unity's undo
                // budget - a container's record is serialized with its children - and the run's Reset stage
                // owns restoration, so recording it only produces
                // "Action caused undo stack overflow. Some undo information may have been lost."
                builder.RecordGeneratedContentUndo = context.Options != null && context.Options.RecordTerrainUndo;
                builder.BusReservations = RegionalBusReservations.Create(context.Artifacts.RegionalSites);
                if (hasStateSink)
                    builder.BindGeneratedBuildingStateSink(stage);
                builder.LotTerrainQuery = context.WorldBuilder?.TerrainQuery;
                builder.PartialLotGrading = point => PartialCityGrading.Contains(context.Artifacts.CityPads, point);
                builder.LotDeepWaterDepthMeters =
                    WorldWaterPlacementGate.ResolveDeepWaterDepth(context.Profile);
                builder.LotMinDistanceToWaterMeters =
                    WorldWaterPlacementGate.DefaultMinDistanceToWaterMeters;
                builder.LotMaxReclaimDepthMeters =
                    CityPadReclaimPolicy.MaxReclaimDepthMeters(context.Profile?.Landforms);
                builder.LotRequireWaterGate = context.WorldBuilder != null;
                builder.PlaceBuildingsInAreas();
            }
            finally
            {
                builder.RecordGeneratedContentUndo = previousRecordUndo;
                builder.BusReservations = previousReservations;
                builder.LotTerrainQuery = null;
                builder.PartialLotGrading = null;
                builder.LotRequireWaterGate = false;
                builder.LotMaxReclaimDepthMeters = 0f;
                if (hasStateSink)
                    builder.ClearGeneratedBuildingStateSink(stage);
            }

            context.Progress?.Report(Descriptor.Id, 1f, "Complete");
            yield break;
        }
    }
}
