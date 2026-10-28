using System;
using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     The single main-thread adoption step for the crowd, shared by the Unity binding and the offline
    ///     2D simulator so both time the identical call. The sidewalk graph (including its sampled spawn
    ///     index and corner links) is already pure data built by the worker, so this is a field swap; the
    ///     prefab catalog is deliberately NOT touched here — a <c>Resources.Load</c> is the binding's job and
    ///     must stay deferred until the budget is above zero.
    /// </summary>
    public static class CrowdAdoption
    {
        /// <summary>Creates the pure crowd simulation over an already-built sidewalk graph.</summary>
        public static CrowdSimulation CreateSimulation(
            SidewalkGraph graph,
            CrowdSimulationSettings settings,
            int randomSeed,
            Func<Vector2, float> sampleGroundHeight)
        {
            if (graph == null || graph.PathCount == 0) return null;
            if (settings == null || settings.PrefabCount <= 0) return null;

            return new CrowdSimulation(graph, settings, randomSeed, sampleGroundHeight);
        }

        /// <summary>
        ///     True when the crowd may do per-tick work at all: at a zero budget (full outbreak) there is
        ///     nothing to spawn, so no prefab is loaded and no body is instantiated until the budget rises.
        /// </summary>
        public static bool ShouldRunFirstTick(int targetCount)
        {
            return targetCount > 0;
        }
    }
}
