using System.Collections;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    public sealed class PlanRailwayStage : WorldBuildStageBase
    {
        public PlanRailwayStage() : base(WorldBuildStageId.PlanRailway) { }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            context.Cancellation.ThrowIfRequested();
            var artifacts = context.Artifacts;
            var railway = WorldRailPlanner.PlanWithStreets(
                artifacts.Sites, artifacts.Landforms, artifacts.Hydrology, artifacts.Roads?.Roads,
                context.Profile?.RoadNetworkSettings, cityRoads: null); // planned before the lots: no city streets yet, and a rerun must not pick up stale ones
            artifacts.SetRailway(railway);
            context.Progress?.Report(Descriptor.Id, 1f,
                $"Railway: {railway.Links.Count} link(s), {railway.Stations.Count} station(s)");
            yield break;
        }
    }
}
