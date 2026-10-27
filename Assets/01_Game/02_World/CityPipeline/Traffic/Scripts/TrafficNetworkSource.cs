using System;
using System.Collections.Generic;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Resolves the road polylines a traffic graph is built from. The caller passes the
    ///     <see cref="CityPrefabRoadNetworkBuilder" /> instance; this class never searches the scene and
    ///     returns an empty list when the builder or its cache is absent.
    /// </summary>
    public static class TrafficNetworkSource
    {
        private static readonly RoadPolyline[] NoPolylines = Array.Empty<RoadPolyline>();

        public static IReadOnlyList<RoadPolyline> Resolve(CityPrefabRoadNetworkBuilder builder)
        {
            if (builder == null) return NoPolylines;
            var cached = builder.CachedPolylines;
            return cached != null && cached.Count > 0 ? cached : NoPolylines;
        }

        public static bool TryResolve(
            CityPrefabRoadNetworkBuilder builder,
            out IReadOnlyList<RoadPolyline> polylines)
        {
            polylines = Resolve(builder);
            return polylines.Count > 0;
        }

        public static TrafficLaneGraph Build(
            CityPrefabRoadNetworkBuilder builder,
            TrafficLaneGraphSettings settings = null)
        {
            return TrafficLaneGraphBuilder.Build(Resolve(builder), settings);
        }
    }
}
