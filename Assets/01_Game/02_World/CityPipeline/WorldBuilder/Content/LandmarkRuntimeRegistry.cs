namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Last landmark plan, for runtime consumers that build props after the planning stages.</summary>
    public static class LandmarkRuntimeRegistry
    {
        public static WorldLandmarkPlan Current { get; private set; }

        public static void Set(WorldLandmarkPlan plan) => Current = plan;

        public static void Clear() => Current = null;
    }
}
