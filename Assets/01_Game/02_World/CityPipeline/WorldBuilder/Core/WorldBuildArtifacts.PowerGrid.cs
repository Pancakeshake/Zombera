namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Power grid plan storage.
    public sealed partial class WorldBuildArtifacts
    {
        public WorldPowerGridPlan PowerGrid { get; private set; } = WorldPowerGridPlan.Empty;

        public void SetPowerGrid(WorldPowerGridPlan plan) => PowerGrid = plan ?? WorldPowerGridPlan.Empty;
    }
}
