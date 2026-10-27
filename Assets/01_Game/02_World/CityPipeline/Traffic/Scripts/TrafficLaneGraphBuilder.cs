using System.Collections.Generic;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Builds a <see cref="TrafficLaneGraph" /> from city road polylines. Pure data: no scene search, no
    ///     MonoBehaviour, no Unity API beyond Vector/Mathf. Empty or unusable input yields an empty graph.
    /// </summary>
    public static partial class TrafficLaneGraphBuilder
    {
        /// <summary>
        ///     Filters vehicle roads by road class + derived lane count (never by <c>supportsVehicles</c>,
        ///     which is false on every runtime polyline), welds endpoints into nodes, offsets two lanes per
        ///     road and derives turn successors.
        /// </summary>
        public static TrafficLaneGraph Build(
            IReadOnlyList<RoadPolyline> polylines,
            TrafficLaneGraphSettings settings)
        {
            var resolved = settings ?? new TrafficLaneGraphSettings();
            if (polylines == null || polylines.Count == 0) return TrafficLaneGraph.Empty;

            var roads = CollectVehicleRoads(polylines, resolved);
            if (roads.Count == 0) return TrafficLaneGraph.Empty;

            // Duplicates are removed in canonical (input-order-independent) order before welding, so a
            // repeated road can never turn a junction into the degree-3+ U-turn case.
            var droppedDuplicates = RemoveDuplicateRoads(roads, resolved);

            // T/X junction pre-pass: a crossing or a T that no endpoint marks is not a weld candidate, so
            // split the polylines first and let the ordinary welder/turn derivation treat the new nodes.
            // Splitting can expose an exact duplicate (a side road that lies along the through road), so
            // the duplicate pass runs again over the pieces.
            if (resolved.SplitAtJunctions)
            {
                roads = SplitRoadsAtJunctions(roads, resolved);
                droppedDuplicates += RemoveDuplicateRoads(roads, resolved);
            }

            var welder = new EndpointWelder(resolved.WeldRadiusMeters, resolved.SurfaceHeightMeters);
            welder.Weld(roads);

            var lanes = BuildLanes(roads, welder, resolved);
            if (lanes.Count == 0) return TrafficLaneGraph.Empty;

            var nodes = welder.NodesArray;
            BuildSuccessors(nodes, lanes, polylines, resolved);

            return new TrafficLaneGraph(
                lanes.ToArray(),
                nodes,
                resolved.SpatialHashCellSizeMeters,
                resolved.SpatialHashQueryRings,
                droppedDuplicates,
                welder.OversizedClusterCount,
                welder.MaxClusterDiameterMeters);
        }
    }
}
