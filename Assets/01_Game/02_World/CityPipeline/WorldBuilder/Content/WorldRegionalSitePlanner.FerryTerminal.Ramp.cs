using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WorldRegionalSitePlanner
    {
        private const float RampMaxGrade = 0.22f;

        private static bool TryTerminalRamp(in RegionalSiteContext context, FerrySiteBounds bounds,
            RegionalSite site, RoadPolyline road, Vector2 from, Vector2 to, float deck, out float[] profile)
        {
            profile = null;
            var length = Vector2.Distance(from, to);
            if (length < 5f)
                return false;
            var origin = HeightAt(in context, from) + 0.08f;
            if (Mathf.Abs(deck - origin) > RampMaxGrade * length)
                return false;
            var heights = TerminalRampProfile(in context, from, to, deck, road.widthMeters * 0.5f);
            if (heights[0] > origin + 0.02f || heights[^1] > deck + 0.02f)
                return false;

            var perpendicular = SideOf((to - from).normalized);
            for (var i = 0; i < heights.Length; i++)
            {
                var point = Vector2.Lerp(from, to, i / (float)(heights.Length - 1));
                if (!TerminalGroundClear(in context, bounds, site, road, point, 2.7f) ||
                    heights[i] - HeightAt(in context, point - perpendicular * 2.25f) > 5f ||
                    heights[i] - HeightAt(in context, point + perpendicular * 2.25f) > 5f)
                    return false;
            }
            profile = heights;
            return true;
        }

        private static float[] TerminalRampProfile(in RegionalSiteContext context, Vector2 from, Vector2 to,
            float deck, float roadHalfWidth)
        {
            var length = Vector2.Distance(from, to);
            var count = Mathf.Max(1, Mathf.CeilToInt(length / 2f));
            var run = length / count;
            var across = SideOf((to - from).normalized) * 2.25f;
            var heights = new float[count + 1];
            heights[0] = HeightAt(in context, from) + 0.08f;
            heights[^1] = deck;
            for (var i = 1; i < count; i++)
            {
                var point = Vector2.Lerp(from, to, i / (float)count);
                var road = i * run <= roadHalfWidth;
                heights[i] = road ? Mathf.Lerp(heights[0], deck, i / (float)count) :
                    Mathf.Max(HeightAt(in context, point - across), HeightAt(in context, point + across)) + 0.08f;
            }

            for (var i = count - 1; i >= 0; i--)
                heights[i] = Mathf.Max(heights[i], heights[i + 1] - run * RampMaxGrade);
            for (var i = 1; i <= count; i++)
                heights[i] = Mathf.Max(heights[i], heights[i - 1] - run * RampMaxGrade);
            return heights;
        }

        private static bool CanJoinRaisedParking(in RegionalSiteContext context, Vector2 start, Vector2 bend, float deck) =>
            Mathf.Abs(HeightAt(in context, bend) + 0.08f - deck) <= Vector2.Distance(start, bend) * 0.40f;

        private static RegionalAccess BuildTerminalDrive(in RegionalSiteContext context, int roadId, FerryTerminalPlot plot)
        {
            var edge = plot.Center - plot.Waterward * 5.5f;
            if (!plot.Deck.HasValue)
                return new RegionalAccess("FerryDriveway", roadId, new[] { plot.RoadPoint, edge });

            var road = FindFerryAccessRoad(context.Roads, roadId);
            var heights = TerminalRampProfile(in context, plot.RoadPoint, edge, plot.Deck.Value, road.widthMeters * 0.5f);
            var points = new Vector2[heights.Length];
            for (var i = 0; i < points.Length; i++)
                points[i] = Vector2.Lerp(plot.RoadPoint, edge, i / (float)(points.Length - 1));
            return new RegionalAccess("FerryDriveway", roadId, points, heights);
        }

        private static IReadOnlyList<float> WalkElevation(in RegionalSiteContext context, FerryTerminalPlot plot)
        {
            if (!plot.Deck.HasValue)
                return null;
            return new[] { plot.Deck.Value, HeightAt(in context, plot.Walk[1]) + 0.08f };
        }
    }
}
