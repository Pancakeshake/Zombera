using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.State;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Plans highways and local arms from selected city sites via WorldCostField A*.</summary>
    public sealed class PlanRoadsAndHighwaysStage : WorldBuildStageBase
    {
        public PlanRoadsAndHighwaysStage() : base(WorldBuildStageId.PlanRoadsAndHighways)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context?.Artifacts?.Sites == null)
                throw new WorldBuildStageException(Descriptor.Id, "WorldSitePlan is required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.05f, "Planning roads");

            context.WorldBuilder?.BindArtifactFields(
                context.Artifacts.Landforms,
                context.Artifacts.Biomes,
                context.Artifacts.Hydrology);

            var bridgeRoads = new List<RoadPolyline>();
            var riverfrontSites = context.CityBuilder?.CollectRiverfrontBridgeRoads(
                context.Artifacts.Hydrology?.FootprintPlan, bridgeRoads);
            var priorRoads = context.Artifacts.Roads;
            RemovePreviousCityBridges(priorRoads);
            var planner = new WorldRoadPlanner();
            var network = planner.Plan(
                context.Session,
                context.Artifacts.Sites,
                context.Profile,
                context.WorldBuilder?.TerrainQuery,
                priorRoads,
                riverfrontSites);

            context.Artifacts.SetRoads(network);
            PublishRoads(context, network);

            var roadSystem = Object.FindFirstObjectByType<Zombera.World.Roads.ProceduralRoadSystem>();
            roadSystem?.SetGlobalNetwork(CopyWithoutCityBridges(network, bridgeRoads));
            foreach (var road in bridgeRoads)
                network.AddRoad(road);

            context.Progress?.Report(
                Descriptor.Id,
                1f,
                $"Planned {(network?.Roads != null ? network.Roads.Count : 0)} roads");
            yield break;
        }

        private static void RemovePreviousCityBridges(RoadNetworkRuntime network)
        {
            if (network == null)
                return;
            for (var i = network.Roads.Count - 1; i >= 0; i--)
            {
                var road = network.Roads[i];
                if (road.isOrganicRiverBridge)
                    network.RemoveRoad(road);
            }
        }

        private static RoadNetworkRuntime CopyWithoutCityBridges(
            RoadNetworkRuntime network, List<RoadPolyline> bridges)
        {
            if (bridges.Count == 0)
                return network;
            var result = new RoadNetworkRuntime(network.Seed);
            foreach (var road in network.Roads)
                result.AddRoad(road);
            foreach (var town in network.TownNodes)
                result.AddTown(town);
            return result;
        }

        private void PublishRoads(WorldBuildContext context, Zombera.World.Roads.RoadNetworkRuntime network)
        {
            if (!WorldStateStageCaptureUtility.TryGetActiveStage(context, Descriptor.Id, out var stage))
                return;

            stage.ReplaceRoads(
                RoadSourceKind.WorldPlanned,
                RoadStateGenerationProjection.CreateWorldPlannedRoads(context.Session, network));
        }
    }
}
