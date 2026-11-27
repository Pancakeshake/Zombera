using System.Collections;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Ocean flood-fill, priority-flood, rivers, lakes → HydrologyPlan.</summary>
    public sealed class SolveHydrologyStage : WorldBuildStageBase
    {
        public SolveHydrologyStage() : base(WorldBuildStageId.SolveHydrology)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context?.Artifacts?.Landforms == null)
                throw new WorldBuildStageException(Descriptor.Id, "LandformField is required.");
            if (context.Profile?.Hydrology == null)
                throw new WorldBuildStageException(Descriptor.Id, "HydrologyProfile is required.");

            context.Cancellation.ThrowIfRequested();
            context.Progress?.Report(Descriptor.Id, 0.05f, "Solving hydrology");

            var plan = HydrologySolver.Solve(
                context.Artifacts.Landforms,
                context.Profile.Hydrology,
                context.Profile.Landforms,
                context.Session,
                context.Artifacts.CityPads,
                // Authored courses replace the placeholder. Null is legal and reported by the solver rather than
                // thrown: no scene authors water yet, so failing here would refuse to build every world.
                context.WorldBuilder?.WaterAuthoring,
                context.CityBuilder != null && context.CityBuilder.Layout?.UseOrganicStreetLayout == true);
            context.Artifacts.SetHydrology(plan);
            context.WorldBuilder?.BindArtifactFields(
                context.Artifacts.Landforms,
                context.Artifacts.Biomes,
                plan);

            context.Progress?.Report(
                Descriptor.Id,
                1f,
                $"Hydrology rivers={plan.Rivers?.Length ?? 0} lakes={plan.Lakes?.Length ?? 0}");
            // Stage-boundary sample for the coast diagnosis (no-op unless a capture run is armed).
            LandformRowCapture.Capture("afterSolveHydrology", context.Artifacts.Landforms);
            yield break;
        }
    }
}
