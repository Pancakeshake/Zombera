using System;
using System.Collections;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Shared helpers for stages that wrap CityPrefabRoadNetworkBuilder methods.</summary>
    internal static class CityBuilderStageUtility
    {
        public static CityPrefabRoadNetworkBuilder RequireBuilder(WorldBuildContext context, WorldBuildStageId stageId)
        {
            if (context?.CityBuilder != null)
                return context.CityBuilder;

            throw new WorldBuildStageException(
                stageId,
                "CityPrefabRoadNetworkBuilder is required for this stage.");
        }

        public static IEnumerator RunSync(
            WorldBuildContext context,
            WorldBuildStageId stageId,
            Action<CityPrefabRoadNetworkBuilder> action,
            bool reserveBusStops = false)
        {
            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(stageId, 0.1f, "Starting");
            var builder = RequireBuilder(context, stageId);

            // THE run-level undo policy for generated content, applied once here because every content
            // stage that wraps a builder method goes through this method. Mirrors
            // BuildEasyRoadsMeshesStage's use of RecordTerrainUndo: a pipeline run records no editor undo,
            // because the run's Reset stage owns restoring the world and one Ctrl+Z could never restore a
            // coherent one anyway. Without this, a pass that places thousands of objects fills Unity's undo
            // stack and the editor logs
            // "Action caused undo stack overflow. Some undo information may have been lost."
            // (measured: PlaceTrees alone asks for 14,395 records on this world). Inspector runs keep undo.
            var previousRecordUndo = builder.RecordGeneratedContentUndo;
            var previousReservations = builder.BusReservations;
            builder.RecordGeneratedContentUndo = context.Options != null && context.Options.RecordTerrainUndo;
            if (reserveBusStops)
                builder.BusReservations = RegionalBusReservations.Create(context.Artifacts.RegionalSites);
            try
            {
                action(builder);
            }
            finally
            {
                builder.RecordGeneratedContentUndo = previousRecordUndo;
                builder.BusReservations = previousReservations;
            }

            context.Progress?.Report(stageId, 1f, "Complete");
            yield break;
        }
    }
}
