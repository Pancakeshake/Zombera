using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Queues the full city content pipeline, including the two steps that produce
    /// driveways and their sidewalk crossings.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS NEEDED FOR THE APRON WORK. The bench's plain city build runs
    ///     GenerateCityRoadNetworkRoutine only - roads and sidewalks. That leaves the
    ///     scene with NO driveways and NO crossings: measured, the builder reports
    ///     crossings=0, so the sidewalk has nothing to dish at and there is nowhere an
    ///     apron could go. An apron is defined as the transition at a driveway, so the
    ///     driveways have to exist before one can be built or judged.
    ///
    ///     The order below is CityJunctionBench.BuildCitySteps' own, not a new one:
    ///     "lot terrain" both paints the driveways AND records the crossings
    ///     (CityPrefabResidentialLotBuilder.AddDriveway emits one per driveway from
    ///     the very rect it hands to MakeSubZone), and "sidewalk crossings" then
    ///     consumes them. Running the crossing step before the lot terrain step is
    ///     what the class comment warns reads identically to "the ramp was built and
    ///     is too shallow to see".
    ///
    ///     wipeFirst is left at its default true. The content steps ADD rather than
    ///     replace, so a second run would stack a second city on the first; and the
    ///     layout seed is pinned (CityJunctionBench.BenchLayoutSeed), so the road
    ///     layout is reproducible and the re-export stays comparable.
    /// </remarks>
    public static class QueueCityWithDriveways
    {
        public static void Run()
        {
            Debug.Log("[QueueCityWithDriveways] " +
                      Zombera.Editor.CityJunctionBench.QueueCityWithContent());
        }
    }
}
