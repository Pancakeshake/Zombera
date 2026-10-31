using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Highway-connectivity re-rolling (brief 38b split). Extracted from WorldSitePlanner.cs so the A patch's
    /// ring-anchor wiring — the anchor source argument and the two extended calls it feeds — lives here and the
    /// main file stays within the 500-line budget.
    /// </summary>
    public sealed partial class WorldSitePlanner
    {
        /// <summary>Re-rolls city positions when MST highway edges fail pathfinding.</summary>
        public void ImproveHighwayConnectivity(in ImproveHighwayConnectivityArgs args)
        {
            if (!TryCreateHighwayImproveContext(args, out var ctx))
                return;

            var rerollCounts = new int[args.Cities.Count];
            var edgeCache = new Dictionary<long, bool>(64);
            var guard = 0;
            while (guard++ < 64)
            {
                var failed = CollectFailedHighwayEdges(
                    args.Cities,
                    ctx.RoadSettings,
                    ctx.CostField,
                    args.TerrainQuery,
                    _landforms,
                    edgeCache,
                    args.Session.Seed,
                    new InterCityHighwayAnchorSource(args.CityLayout, args.RegionSeed));
                if (failed.Count == 0)
                    return;

                if (!TryImproveAnyFailedEdge(args, ctx, failed, rerollCounts, edgeCache))
                    return;
            }
        }

        private static List<(int, int)> CollectFailedHighwayEdges(
            IReadOnlyList<WorldCitySite> cities,
            RoadNetworkSettings settings,
            TerrainRoadCostField costField,
            IWorldTerrainQuery terrainQuery,
            LandformProfile landforms,
            Dictionary<long, bool> edgeCache,
            int seed,
            InterCityHighwayAnchorSource anchors)
        {
            var failed = new List<(int, int)>();
            var links = InterCityHighwayPlanner.BuildLinks(cities, settings, seed);
            for (var i = 0; i < links.Count; i++)
            {
                var indexA = links[i].IndexA;
                var indexB = links[i].IndexB;
                var key = EdgeCacheKey(indexA, indexB);
                if (edgeCache != null && edgeCache.TryGetValue(key, out var cachedOk))
                {
                    if (!cachedOk)
                        failed.Add((indexA, indexB));
                    continue;
                }

                var ok = InterCityHighwayPlanner.TryValidateEdgeAvoidingForeignRings(
                    cities, indexA, indexB, settings, costField, terrainQuery, landforms, anchors);
                if (edgeCache != null)
                    edgeCache[key] = ok;
                if (ok)
                    continue;
                failed.Add((indexA, indexB));
            }

            return failed;
        }
    }
}
