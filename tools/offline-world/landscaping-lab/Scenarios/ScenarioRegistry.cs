// The full --all order, matching the L1 brief.
using System.Collections.Generic;

namespace Zombera.LandscapingLab.Scenarios
{
    internal static class ScenarioRegistry
    {
        public static List<LabScenario> All()
        {
            return new List<LabScenario>
            {
                new PadFlattenScenario(),
                new TrenchScenario("trench", false, false),
                new BermScenario(),
                new SmoothScenario(),
                new SeamScenario(),
                new ProtectRoadScenario(),
                new DepthClampScenario(),
                new PlanPitScenario(),
                new DeltaRoundtripScenario(),
                new JobTableScenario(),
                new TrenchScenario("control", true, true),
                new DecalGeometryScenario(),
            };
        }
    }
}
