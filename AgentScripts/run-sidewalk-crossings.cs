using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaAgent
{
    /// <summary>
    ///     Runs the sidewalk driveway-crossing pass (step 5b) and reports what it did.
    ///
    ///     WHY IT MUST BE RUN RATHER THAN REASONED ABOUT. This pass REBUILDS every sidewalk band through a
    ///     FRESH accumulator and finalises it again. If it were not partitioned the same way as the roads
    ///     step, it would silently RE-MERGE the per-city meshes back into one world-spanning object - and
    ///     the mesh count would look correct right up until this pass ran. Both passes now go through
    ///     CitySidewalkSitePartitioner, and this is the measurement that says so.
    /// </summary>
    internal static class RunSidewalkCrossings
    {
        public static string Run()
        {
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            if (builder == null)
                return "FAIL: no CityPrefabRoadNetworkBuilder in the active scene.";

            builder.GenerateSidewalkDrivewayCrossings();
            return "GenerateSidewalkDrivewayCrossings() returned without throwing.";
        }
    }
}
