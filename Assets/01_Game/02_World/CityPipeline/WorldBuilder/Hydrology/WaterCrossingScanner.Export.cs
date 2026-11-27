using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Feature-JSON export of resolved crossings for the offline map and its gate.</summary>
    public static partial class WaterCrossingScanner
    {
        private const string BridgeFeatureName = "w10_bridges";

        /// <summary>
        ///     The highest water surface the deck solver cleared, sampled along the span. The waterline sample alone
        ///     can land on the wet raster's fringe, which is a cliff cell above the water, and would report a
        ///     clearance the deck was never required to hold.
        /// </summary>
        private static float ResolveSpanWaterSurface(
            Vector2 entry,
            Vector2 exit,
            float width,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery)
        {
            var fallback = ResolveCrossingWaterSurface(entry, exit, terrainQuery, hydrologyQuery);
            if (width < 0.5f)
                return fallback;

            var direction = (exit - entry) / width;
            var steps = Mathf.Max(1, Mathf.CeilToInt(width));
            var best = float.NaN;
            for (var i = 0; i <= steps; i++)
            {
                var surface = SurfaceAt(entry + direction * (width * i / steps), terrainQuery, hydrologyQuery);
                if (float.IsNaN(surface))
                    surface = fallback;
                if (!float.IsNaN(surface) && (float.IsNaN(best) || surface > best))
                    best = surface;
            }

            return best;
        }

        /// <summary>
        ///     Worst (deck underside - water surface) along the solved span. The deck is sloped, so a single
        ///     height against the span's highest water would report a clearance the span does not have.
        /// </summary>
        private static float ResolveMinimumDeckClearance(
            Vector2 entry,
            Vector2 exit,
            float width,
            float entryDeckY,
            float exitDeckY,
            float undersideOffsetMeters,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery)
        {
            if (width < 0.5f)
                return entryDeckY + undersideOffsetMeters;

            var fallback = ResolveCrossingWaterSurface(entry, exit, terrainQuery, hydrologyQuery);
            var direction = (exit - entry) / width;
            var steps = Mathf.Max(1, Mathf.CeilToInt(width));
            var worst = float.PositiveInfinity;
            for (var i = 0; i <= steps; i++)
            {
                var surface = SurfaceAt(entry + direction * (width * i / steps), terrainQuery, hydrologyQuery);
                if (float.IsNaN(surface))
                    surface = fallback;
                if (float.IsNaN(surface))
                    continue;
                var top = Mathf.Lerp(entryDeckY, exitDeckY, i / (float)steps);
                worst = Mathf.Min(worst, top + undersideOffsetMeters - surface);
            }

            return float.IsPositiveInfinity(worst) ? 0f : worst;
        }

        /// <summary>
        ///     Writes every crossing with its water class, policy, span and deck/surface levels. The overlay draws
        ///     exactly this list, so "every river crossing has a bridge" is checked against the drawn spans.
        /// </summary>
        private static void Export(List<WaterCrossing> crossings)
        {
            if (!WorldFeatureExport.Enabled)
                return;

            var bridges = 0;
            for (var i = 0; i < crossings.Count; i++)
            {
                if (crossings[i].Policy == WaterCrossingPolicy.Bridge)
                    bridges++;
            }

            var json = new StringBuilder(128 + crossings.Count * 192);
            json.Append("{\"bridgeCount\":").Append(bridges.ToString(CultureInfo.InvariantCulture));
            json.Append(",\"crossings\":[");
            for (var i = 0; i < crossings.Count; i++)
            {
                if (i > 0) json.Append(',');
                AppendCrossing(json, crossings[i]);
            }

            json.Append("]}");
            WorldFeatureExport.Write(BridgeFeatureName, json.ToString());
        }

        private static void AppendCrossing(StringBuilder json, in WaterCrossing crossing)
        {
            json.Append("{\"roadId\":").Append(crossing.RoadId.ToString(CultureInfo.InvariantCulture));
            json.Append(",\"roadClass\":\"").Append(crossing.RoadClass).Append('"');
            json.Append(",\"policy\":\"").Append(crossing.Policy).Append('"');
            json.Append(",\"waterClass\":\"").Append(crossing.WaterClass).Append('"');
            json.Append(",\"spanMeters\":").Append(Number(crossing.WidthMeters));
            json.Append(",\"maximumDepthMeters\":").Append(Number(crossing.MaximumDepthMeters));
            json.Append(",\"entryXZ\":[").Append(Number(crossing.EntryXZ.x)).Append(',')
                .Append(Number(crossing.EntryXZ.y)).Append(']');
            json.Append(",\"exitXZ\":[").Append(Number(crossing.ExitXZ.x)).Append(',')
                .Append(Number(crossing.ExitXZ.y)).Append(']');
            json.Append(",\"waterSurfaceY\":").Append(Number(crossing.WaterSurfaceWorldY));
            json.Append(",\"deckWorldY\":").Append(Number(crossing.DeckWorldY));
            json.Append(",\"minimumClearanceMeters\":").Append(Number(crossing.MinimumDeckClearanceMeters));
            json.Append(",\"freeboardMeters\":").Append(Number(crossing.FreeboardMeters));
            json.Append('}');
        }

        private static string Number(float value) =>
            value.ToString("R", CultureInfo.InvariantCulture);
    }
}
