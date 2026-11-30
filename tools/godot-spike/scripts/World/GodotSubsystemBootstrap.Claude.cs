// GodotSubsystemBootstrap.Claude.cs — Track A (World/QA/Rendering) registration into the frozen bootstrap.

namespace Zombera.GodotSpike
{
    public static partial class GodotSubsystemBootstrap
    {
        static partial void RegisterWorldAndQa(GodotSubsystemRegistry registry)
        {
            registry.QaHarness = new GodotBenchmarkRunner();
        }
    }
}
