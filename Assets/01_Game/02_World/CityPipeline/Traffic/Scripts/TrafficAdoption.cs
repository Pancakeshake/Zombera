using System.Collections.Generic;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Everything the traffic binding needs from the worker: the lane graph plus its spawn index. Both
    ///     are pure data (Vector/Mathf only), so the whole O(lanes x segments) index build now runs inside
    ///     the background build instead of the frame that adopts the graph.
    /// </summary>
    public sealed class TrafficGraphBuildResult
    {
        public TrafficGraphBuildResult(TrafficLaneGraph graph, TrafficSpawnIndex spawnIndex)
        {
            Graph = graph ?? TrafficLaneGraph.Empty;
            SpawnIndex = spawnIndex;
        }

        public TrafficLaneGraph Graph { get; }

        /// <summary>Spawn grid built by the worker, or null for an empty graph.</summary>
        public TrafficSpawnIndex SpawnIndex { get; }

        public bool IsEmpty => Graph.IsEmpty;

        /// <summary>
        ///     Worker body: builds the graph, then the spawn index over it. Never touches a GameObject,
        ///     Transform, scene, Resources or Time, so it is safe inside a <c>Task.Run</c>.
        /// </summary>
        public static TrafficGraphBuildResult Build(
            IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraphSettings settings)
        {
            var graph = TrafficLaneGraphBuilder.Build(roads, settings);
            return new TrafficGraphBuildResult(graph, graph.IsEmpty ? null : new TrafficSpawnIndex(graph));
        }
    }

    /// <summary>
    ///     The single main-thread adoption step for traffic, shared by the Unity binding and the offline 2D
    ///     simulator so both time the identical call. With the spawn index already built by the worker this
    ///     is a handful of field assignments, regardless of lane count.
    /// </summary>
    public static class TrafficAdoption
    {
        /// <summary>Creates the pure simulation over an already-built graph + spawn index.</summary>
        public static TrafficSimulation CreateSimulation(
            TrafficGraphBuildResult build,
            IReadOnlyList<RoadPolyline> polylines,
            TrafficSimulationSettings settings,
            int randomSeed,
            int initialCapacity = 16)
        {
            if (build == null || build.IsEmpty) return null;

            return new TrafficSimulation(
                build.Graph,
                polylines,
                settings,
                randomSeed,
                build.SpawnIndex,
                initialCapacity);
        }
    }
}
