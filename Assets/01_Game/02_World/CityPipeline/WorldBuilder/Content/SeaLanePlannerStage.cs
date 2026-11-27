using System.Collections;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Plans the regional sea-lane graph after the wilderness POIs created the jetties and docks.</summary>
    public sealed class PlanSeaLanesStage : WorldBuildStageBase
    {
        public PlanSeaLanesStage() : base(WorldBuildStageId.PlanSeaLanes)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.1f, "Planning sea lanes");

            var artifacts = context.Artifacts;
            var sites = artifacts?.RegionalSites;
            var hydrology = artifacts?.Hydrology;
            if (sites == null || sites.Count == 0 || hydrology == null)
            {
                SeaLaneRegistry.Clear();
                context.Progress?.Report(Descriptor.Id, 1f, "Skipped (no regional sites or hydrology)");
                yield break;
            }

            var plan = SeaLanePlanner.Plan(context.Session.Seed, hydrology, sites);
            SeaLaneRegistry.Set(plan);
            SeaLanePlanner.WriteFeature(plan);
            Debug.Log("[PlanSeaLanesStage] ports=" + plan.Ports.Count + " routes=" + plan.Routes.Count +
                      " excluded=" + plan.ExcludedPorts.Count, context.WorldBuilder);
            context.Progress?.Report(Descriptor.Id, 1f,
                $"Sea lanes: {plan.Ports.Count} ports, {plan.Routes.Count} routes");
        }
    }
}
