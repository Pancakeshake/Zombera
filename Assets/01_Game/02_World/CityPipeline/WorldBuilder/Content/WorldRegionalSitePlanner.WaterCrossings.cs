using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Connects serviced banks only when their clear, continuously wet crossing can fit.
    public static partial class WorldRegionalSitePlanner
    {
        private static bool SuitableFerryWater(in RegionalSiteContext context, Vector2 point) =>
            TryWaterAt(in context, point, out var water) && water.Class == WorldWaterClass.Ocean &&
            water.DepthMeters >= 1.3f;

        private static void TryAddPedestrianCrossing(in RegionalSiteContext context, List<RegionalSite> result,
            List<WaterfrontCandidate> candidates)
        {
            var count = Mathf.Min(96, candidates.Count);
            for (var i = 0; i < count; i++)
            {
                var first = candidates[i];
                for (var j = i + 1; j < count; j++)
                {
                    var second = candidates[j];
                    if (!ValidFootBridge(in context, first, second))
                        continue;
                    AddFootBridge(in context, result, first, second);
                    return;
                }
            }
        }

        private static bool ValidFootBridge(in RegionalSiteContext context, WaterfrontCandidate first,
            WaterfrontCandidate second)
        {
            var across = second.Bank - first.Bank;
            var length = across.magnitude;
            if (first.Road.id == second.Road.id || length < 19f || length > 100f)
                return false;
            var facing = across / length;
            if (Vector2.Dot(facing, first.Waterward) < 0.55f || Vector2.Dot(-facing, second.Waterward) < 0.55f)
                return false;
            var h0 = HeightAt(in context, first.Bank);
            var h1 = HeightAt(in context, second.Bank);
            if (Mathf.Abs(h1 - h0) / length > 0.08f)
                return false;
            return FootBridgeWaterAndClearance(in context, first, second, h0, h1);
        }

        private static bool FootBridgeWaterAndClearance(in RegionalSiteContext context, WaterfrontCandidate first,
            WaterfrontCandidate second, float h0, float h1)
        {
            var count = Mathf.CeilToInt(Vector2.Distance(first.Bank, second.Bank) / 3f);
            var wetSamples = 0;
            for (var i = 0; i <= count; i++)
            {
                var t = i / (float)count;
                var point = Vector2.Lerp(first.Bank, second.Bank, t);
                if (!TryWaterAt(in context, point, out var water) ||
                    !ClearsForeignShoreRoutes(in context, first.Road, point, 3f))
                    return false;
                if (water.Class == WorldWaterClass.None && water.DepthMeters <= 0f)
                    continue;
                if (water.Class != WorldWaterClass.River || Mathf.Lerp(h0, h1, t) < water.SurfaceWorldY + 1.6f)
                    return false;
                wetSamples++;
            }

            return wetSamples >= 3;
        }

        private static void AddFootBridge(in RegionalSiteContext context, List<RegionalSite> result,
            WaterfrontCandidate first, WaterfrontCandidate second)
        {
            var center = (first.Bank + second.Bank) * 0.5f;
            var outline = GroundOutline(center, (second.Bank - first.Bank).normalized, 3.5f,
                Vector2.Distance(first.Bank, second.Bank));
            result.Add(new RegionalSite(CreateSiteId(context.Seed, RegionalSiteKind.PedestrianCrossing, first.Road.id),
                RegionalSiteKind.PedestrianCrossing, center, outline,
                new[] { new RegionalSitePart("PedestrianCrossing", "Pedestrian bridge", outline) },
                new[]
                {
                    new RegionalAccess("FootPath", first.Road.id, new[] { first.Frontage, first.Bank }),
                    new RegionalAccess("FootPath", second.Road.id, new[] { second.Frontage, second.Bank }),
                    new RegionalAccess("FootBridge", first.Road.id, new[] { first.Bank, second.Bank })
                }));
        }
    }
}
