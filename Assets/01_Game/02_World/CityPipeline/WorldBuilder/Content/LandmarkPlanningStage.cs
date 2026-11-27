using System.Collections;
using System.Collections.Generic;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     W12: plan the landmarks from the settled terrain, hydrology, pads and roads, publish them for the
    ///     runtime and export the site records for the offline map.
    /// </summary>
    public sealed class LandmarkPlanningStage : WorldBuildStageBase
    {
        public LandmarkPlanningStage() : base(WorldBuildStageId.PlanLandmarks)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            var artifacts = context?.Artifacts;
            var field = artifacts?.Landforms;
            var sites = artifacts?.Sites;
            var hydrology = artifacts?.Hydrology;
            if (field == null || sites == null || hydrology == null)
                throw new WorldBuildStageException(
                    Descriptor.Id, "Landforms, hydrology and city sites are required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.2f, "Planning landmarks");

            var roads = new List<RoadPolyline>();
            if (artifacts.Roads?.Roads != null) roads.AddRange(artifacts.Roads.Roads);
            if (artifacts.CityGeneratedRoads != null) roads.AddRange(artifacts.CityGeneratedRoads);

            var plan = WorldLandmarkPlanner.Plan(new WorldLandmarkPlannerArgs
            {
                Seed = context.Session.Seed,
                Field = field,
                CitySites = sites.CitySites,
                Hydrology = hydrology,
                CityPads = artifacts.CityPads,
                Roads = roads,
                SeaLevelWorldY = context.Profile?.Hydrology != null
                    ? context.Profile.Hydrology.SeaLevelWorldY
                    : 0f
            });
            LandmarkRuntimeRegistry.Set(plan);
            WorldFeatureExport.Write("w12_landmarks", plan.ToJson());
            context.Progress?.Report(
                Descriptor.Id, 1f, $"Landmarks={plan.Landmarks.Count}; ports={plan.Ports.Count}");
            yield break;
        }
    }
}
