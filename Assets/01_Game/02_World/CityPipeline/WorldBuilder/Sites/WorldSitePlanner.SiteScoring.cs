// R185 world plan: towns/villages pick the flattest, best-spaced of up to 8 gate-passing candidates.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed partial class WorldSitePlanner
    {
        private const int ScoredCandidateCount = 8;

        private static bool UsesSiteScoring(in PlaceSitesArgs args) =>
            args.SiteType < CitySiteType.City &&
            args.Target - args.Sites.Count == 1 &&
            args.TerrainQuery != null;

        private void PlaceBestScoredSite(in PlaceSitesArgs args, int maxAttempts)
        {
            var attempts = 0;
            var found = 0;
            var bestScore = float.MaxValue;
            var bestCenter = default(Vector2);
            var bestSample = default(WorldTerrainSample);
            var bestCoastal = false;
            var bestSeaward = default(Vector2);
            while (attempts < maxAttempts && found < ScoredCandidateCount)
            {
                attempts++;
                var x = Mathf.Lerp(
                    args.Bounds.xMin + args.Clearance,
                    args.Bounds.xMax - args.Clearance,
                    args.LocalRng.NextFloat01());
                var z = Mathf.Lerp(
                    args.Bounds.yMin + args.Clearance,
                    args.Bounds.yMax - args.Clearance,
                    args.LocalRng.NextFloat01());
                var center = new Vector2(x, z);

                if (!PassesSiteGates(args, center, recordRejection: true, out var sample))
                    continue;
                var score = ScoreSite(args, center);
                if (found == 0 || score < bestScore)
                {
                    bestScore = score;
                    bestCenter = center;
                    bestSample = sample;
                    // Gates stash coastal state in thread statics, so keep the winner's.
                    bestCoastal = ConsumeLastAcceptCoastal(out bestSeaward);
                }
                found++;
            }

            if (found > 0)
            {
                s_lastAcceptCoastal = bestCoastal;
                s_lastAcceptSeaward = bestSeaward;
                AddAcceptedSite(args, bestCenter, bestSample);
            }
        }

        private static float ScoreSite(in PlaceSitesArgs args, Vector2 center)
        {
            var relief = FootprintRelief(args.TerrainQuery, center, args.FootprintRadius);
            var spacing = Mathf.Min(NearestSiteMeters(args, center), 2500f);
            var waterBonus = args.TerrainQuery.TrySampleWater(center, out var water) &&
                             water.DistanceMeters < 600f
                ? 5f
                : 0f;
            // R195: town layouts drop cells over 22° (CityStreetFirstLayout surface), so a steep footprint leaves an empty town.
            var steep = FootprintSteepShare(args.TerrainQuery, center, args.FootprintRadius);
            return relief + SteepShareWeight * steep - 0.004f * spacing - waterBonus;
        }

        private const float SteepShareWeight = 100f;
        private const float BuildableSlopeDegrees = 22f;

        private static float FootprintSteepShare(IWorldTerrainQuery terrain, Vector2 center, float radius)
        {
            var steep = 0;
            var samples = 0;
            for (var z = 0; z < 5; z++)
            {
                for (var x = 0; x < 5; x++)
                {
                    var offset = new Vector2(
                        Mathf.Lerp(-radius, radius, x * 0.25f),
                        Mathf.Lerp(-radius, radius, z * 0.25f));
                    if (!terrain.TrySampleSlope(center + offset, out var degrees))
                        continue;
                    samples++;
                    if (degrees > BuildableSlopeDegrees)
                        steep++;
                }
            }
            return samples == 0 ? 0f : (float)steep / samples;
        }

        private static float FootprintRelief(IWorldTerrainQuery terrain, Vector2 center, float radius)
        {
            var min = float.MaxValue;
            var max = float.MinValue;
            var samples = 0;
            for (var z = 0; z < 5; z++)
            {
                for (var x = 0; x < 5; x++)
                {
                    var offset = new Vector2(
                        Mathf.Lerp(-radius, radius, x * 0.25f),
                        Mathf.Lerp(-radius, radius, z * 0.25f));
                    if (!terrain.TrySampleHeight(center + offset, out var height))
                        continue;
                    min = Mathf.Min(min, height);
                    max = Mathf.Max(max, height);
                    samples++;
                }
            }
            return samples < 2 ? 1000f : max - min;
        }

        private static float NearestSiteMeters(in PlaceSitesArgs args, Vector2 center)
        {
            var nearest = NearestSiteDistance(args.Sites, center, float.MaxValue);
            if (args.Existing != null)
                nearest = NearestSiteDistance(args.Existing, center, nearest);
            return nearest == float.MaxValue ? 2500f : nearest;
        }

        private static float NearestSiteDistance(IReadOnlyList<WorldCitySite> sites, Vector2 center, float nearest)
        {
            if (sites == null)
                return nearest;
            for (var i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site == null)
                    continue;
                nearest = Mathf.Min(nearest, Vector2.Distance(center, site.CenterXZ));
            }
            return nearest;
        }
    }
}
