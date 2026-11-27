using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Builds a seed road graph from selected city sites using WorldCostField pathfinding.</summary>
    public sealed partial class WorldRoadPlanner
    {
        private const int LocalIdBase = 10000;

        public RoadNetworkRuntime Plan(
            WorldMapSession session,
            WorldSitePlan sites,
            WorldGenerationProfile profile,
            IWorldTerrainQuery terrainQuery,
            RoadNetworkRuntime existingNetwork = null) =>
            Plan(session, sites, profile, terrainQuery, existingNetwork, null);

        internal RoadNetworkRuntime Plan(
            WorldMapSession session,
            WorldSitePlan sites,
            WorldGenerationProfile profile,
            IWorldTerrainQuery terrainQuery,
            RoadNetworkRuntime existingNetwork,
            ISet<int> riverfrontSites)
        {
            var settings = profile?.RoadNetworkSettings;
            var network = existingNetwork ?? new RoadNetworkRuntime(session.Seed);
            if (settings == null || sites?.CitySites == null || sites.CitySites.Count == 0)
                return network;

            RegisterTowns(network, sites);
            AddLocalCrossArms(network, sites, settings, riverfrontSites);
            CloseRiverGapLinks(network, terrainQuery);
            var campTrackTarget = ResolveCampTrackTarget(session.WorldBoundsXZ.width, session.WorldBoundsXZ.height);
            AddCampTracks(network, sites, settings, terrainQuery, campTrackTarget);

            if (settings.connectCitiesWithHighways &&
                sites.CitySites.Count >= 2 &&
                !HasHighwayRoads(network))
            {
                Debug.LogWarning(
                    "[WorldRoadPlanner] Inter-city highways missing; locals/cross-arms only. " +
                    "WB sole author is PlanInterCityHighways.");
            }

            return network;
        }

        private static bool HasHighwayRoads(RoadNetworkRuntime network)
        {
            if (network?.Roads == null)
                return false;

            for (var i = 0; i < network.Roads.Count; i++)
            {
                if (network.Roads[i]?.roadClass == RoadClass.Highway)
                    return true;
            }

            return false;
        }

        private static void RegisterTowns(RoadNetworkRuntime network, WorldSitePlan sites)
        {
            for (var i = 0; i < sites.CitySites.Count; i++)
            {
                var site = sites.CitySites[i];
                if (site == null) continue;
                var radius = Mathf.Max(40f, Mathf.Min(site.HalfWidthMeters, site.HalfDepthMeters));
                network.AddTown(new TownNode(i, site.CenterXZ, TownType.City, radius));
            }
        }

        private static void AddLocalCrossArms(
            RoadNetworkRuntime network,
            WorldSitePlan sites,
            RoadNetworkSettings settings,
            ISet<int> riverfrontSites)
        {
            var arm = Mathf.Max(40f, settings.cityGridRadius * 0.55f);
            for (var i = 0; i < sites.CitySites.Count; i++)
            {
                var site = sites.CitySites[i];
                if (site == null || riverfrontSites?.Contains(i) == true) continue;
                var c = site.CenterXZ;
                network.AddRoad(MakeRoad(
                    LocalIdBase + i * 2,
                    RoadClass.Arterial,
                    settings.ResolveWidthMeters(RoadClass.Arterial),
                    c + new Vector2(-arm, 0f),
                    c + new Vector2(arm, 0f)));
                network.AddRoad(MakeRoad(
                    LocalIdBase + i * 2 + 1,
                    RoadClass.Arterial,
                    settings.ResolveWidthMeters(RoadClass.Arterial),
                    c + new Vector2(0f, -arm),
                    c + new Vector2(0f, arm)));
            }
        }

        private static RoadPolyline MakeRoad(
            int id,
            RoadClass roadClass,
            float width,
            Vector2 a,
            Vector2 b)
        {
            return new RoadPolyline
            {
                id = id,
                roadClass = roadClass,
                widthMeters = width,
                pointsXZ = new List<Vector2> { a, b }
            };
        }

        private const float RiverGapSearchMeters = 250f;
        private const float RiverGapBankMeters = 60f;
        private const float RiverGapDetachedMeters = 8f;
        private const float RiverGapSampleMeters = 4f;
        private const float RiverGapWetDepthMeters = 0.05f;

        /// <summary>
        ///     Extends a town street that dead-ends at a river bank to the highway terminal on the far bank.
        ///     Only a wet run detached from the street end qualifies: water at the end is already bridged by
        ///     the street's own crossing, while a detached run further on is an unbridged gap.
        /// </summary>
        private static void CloseRiverGapLinks(RoadNetworkRuntime network, IWorldTerrainQuery terrainQuery)
        {
            if (network?.Roads == null || terrainQuery == null)
                return;

            var roadCount = network.Roads.Count;
            for (var i = 0; i < roadCount; i++)
            {
                var road = network.Roads[i];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2 || road.roadClass == RoadClass.Highway)
                    continue;
                if (TryCloseRiverGapAt(network, road, road.pointsXZ[0], terrainQuery)) continue;
                TryCloseRiverGapAt(network, road, road.pointsXZ[road.pointsXZ.Count - 1], terrainQuery);
            }
        }

        private static bool TryCloseRiverGapAt(
            RoadNetworkRuntime network,
            RoadPolyline road,
            Vector2 from,
            IWorldTerrainQuery terrainQuery)
        {
            var best = Vector2.zero;
            var bestDistance = RiverGapSearchMeters * RiverGapSearchMeters;
            var found = false;
            for (var i = 0; i < network.Roads.Count; i++)
            {
                var highway = network.Roads[i];
                if (highway?.pointsXZ == null || highway.pointsXZ.Count < 2 ||
                    highway.roadClass != RoadClass.Highway)
                    continue;
                if (TryEndpoint(from, highway.pointsXZ[0], terrainQuery, ref best, ref bestDistance))
                    found = true;
                if (TryEndpoint(from, highway.pointsXZ[highway.pointsXZ.Count - 1], terrainQuery, ref best,
                        ref bestDistance))
                    found = true;
            }

            if (!found)
                return false;

            road.pointsXZ.Add(best);
            return true;
        }

        private static bool TryEndpoint(
            Vector2 from,
            Vector2 endpoint,
            IWorldTerrainQuery terrainQuery,
            ref Vector2 best,
            ref float bestDistance)
        {
            var distance = (endpoint - from).sqrMagnitude;
            if (distance >= bestDistance || !TryFindDetachedRiverRun(from, endpoint, terrainQuery))
                return false;
            best = endpoint;
            bestDistance = distance;
            return true;
        }

        private static bool TryFindDetachedRiverRun(
            Vector2 from,
            Vector2 to,
            IWorldTerrainQuery terrainQuery)
        {
            var length = Vector2.Distance(from, to);
            var steps = Mathf.Max(1, Mathf.CeilToInt(length / RiverGapSampleMeters));
            var firstWet = -1f;
            var lastWet = -1f;
            for (var s = 1; s <= steps; s++)
            {
                var point = Vector2.Lerp(from, to, s / (float)steps);
                if (!terrainQuery.TrySampleWater(point, out var water) ||
                    water.DepthMeters <= RiverGapWetDepthMeters)
                    continue;
                // A mixed ocean/lake run is reported by the crossing scanner as one span of its entry class,
                // so an inland river inside it would stay unbridged; only a clean river gap is safe to close.
                if (water.Class == WorldWaterClass.Ocean || water.Class == WorldWaterClass.Lake)
                    return false;
                if (water.Class != WorldWaterClass.River)
                    continue;
                var distance = length * s / steps;
                if (firstWet < 0f) firstWet = distance;
                lastWet = distance;
            }

            if (firstWet < RiverGapDetachedMeters || firstWet > RiverGapBankMeters || lastWet < 0f)
                return false;
            return lastWet - firstWet >= 1f && length - lastWet > RiverGapSampleMeters;
        }
    }
}
