using UnityEngine;

namespace AgentScripts
{
    /// <summary>
    /// Queues CityJunctionTest content builds through the scene's own documented entry points. There are two,
    /// and they produce very different scenes:
    ///   QueueCityBuild()        -> roads and meshes ONLY. No named areas, no lots, no buildings.
    ///   QueueCityWithContent()  -> the registry's full content order, including "place buildings".
    /// Kept as a file so nothing has to survive PowerShell's quote stripping.
    /// </summary>
    public static class QueueCityJunctionBuild
    {
        /// <summary>Roads only — what "Generate City" in the menu does.</summary>
        public static void Run()
        {
            Debug.Log("[QueueCityJunctionBuild] " + Zombera.Editor.CityJunctionBench.QueueCityBuild());
        }

        /// <summary>The full sequence: roads, named areas, lots, PLACED BUILDINGS, terrain, fences, dressing.</summary>
        public static void RunWithContent()
        {
            Debug.Log("[QueueCityJunctionBuild] " + Zombera.Editor.CityJunctionBench.QueueCityWithContent());
        }

        /// <summary>The T-intersection test layout, kept here so the choice is visible in one place.</summary>
        public static void RunTestLayout()
        {
            Debug.Log("[QueueCityJunctionBuild] " + Zombera.Editor.CityJunctionBench.QueueTIntersection());
        }
    }
}
