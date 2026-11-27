using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Deck height resolution for <see cref="WaterCrossingScanner" />: where the two deck ends come from,
    ///     how the clearance raise and grade cap move them, and the water samplers that feed both.
    ///     Split out so the scanner stays under the 500-line limit.
    ///     </summary>
    public static partial class WaterCrossingScanner
    {
        /// <summary>
        ///     Deck ends: the road level each bank naturally arrives at, straightened into one span, then capped for
        ///     grade and raised as a whole until the deck's underside clears the water. The ramp lengths the road
        ///     needs to reach those ends are resolved here too, so the approach and the terrain stamp read one rule.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     WHY THE ROAD LEVEL AND NOT THE HIGHER BANK ANY MORE. A deck is a continuation of the road, and the
        ///     user's decision is that it must MEET the roads. The old rule took the higher of two bank samples plus
        ///     clearance, which is how live crossing 200003 got a level deck 16.9 m above the road on one side and a
        ///     sample taken on a cliff could set the height for the whole span. A level deck is now only correct
        ///     when the two arrivals are level; otherwise the span is sloped between them.
        ///     </para>
        ///     <para>
        ///     THE SAMPLE IS TAKEN AT THE APPROACH POINT, not at the waterline. The waterline is the edge of the
        ///     wet raster - often a cliff cell well above the road - so sampling there was the actual cause of the
        ///     flyover. The road meets the bridge <paramref name="bankExtensionMeters" /> outside the waterline, and
        ///     that is the surface the road has to continue from.
        ///     </para>
        ///     <para>
        ///     THE CLEARANCE FLOOR IS NOT OPTIONAL, AND THE ROAD PAYS FOR IT. When the clearance raise puts a deck
        ///     end above the road that arrives there, the road climbs to it: a ramp of
        ///     <c>rise / BridgeDeckSpanSolver.DefaultMaxGrade</c> metres, measured back along this road's own
        ///     polyline. The fixed 12 m blend could not meet an 18 m raise (150% grade), which is the live wall.
        ///     It is clamped to the run available before the polyline's next turn/end and reported as infeasible
        ///     when it does not fit - the deck is never lowered below the clearance floor to make it fit.
        ///     </para>
        ///     <para>
        ///     WHAT THE OLD CLEARANCES STILL DO. <c>BridgeDeckClearanceMeters</c> and
        ///     <c>InlandBridgeDeckClearanceMeters</c> no longer raise the deck; the bridge rule reads neither. They
        ///     stay serialized so existing profile assets keep their authored values, and nothing else in the tree
        ///     reads them (the report names that explicitly). The deck's water margin is
        ///     <c>BridgeDeckMinWaterClearanceMeters</c>, measured against the deck UNDERSIDE.
        ///     </para>
        /// </remarks>
        private static BridgeDeckSpan ResolveDeckSpan(
            Vector2 entry,
            Vector2 exit,
            float width,
            WorldWaterClass waterClass,
            RoadPolyline road,
            RoadNetworkRuntime roads,
            IReadOnlyList<CityFlattenPad> cityPads,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery,
            HydrologyProfile profile,
            float bankExtensionMeters,
            float deckUndersideOffsetMeters,
            out float entryRampMeters,
            out float exitRampMeters)
        {
            entryRampMeters = 0f;
            exitRampMeters = 0f;
            if (terrainQuery == null || width < 0.5f)
                return default;

            var direction = (exit - entry) / width;
            var extension = Mathf.Max(0f, bankExtensionMeters);
            var entryApproach = entry - direction * extension;
            var exitApproach = exit + direction * extension;

            terrainQuery.TrySampleHeight(entryApproach, out var entryRoadY);
            terrainQuery.TrySampleHeight(exitApproach, out var exitRoadY);

            var fallbackSurface = ResolveCrossingWaterSurface(
                entry,
                exit,
                terrainQuery,
                hydrologyQuery);
            var minClearance = profile == null
                ? BridgeDeckSpanSolver.DefaultMinWaterClearanceMeters
                : profile.BridgeDeckMinWaterClearanceMeters;
            // An inland deck clears the same freeboard the banks do, so the span never sits below the carved rim.
            if (profile != null &&
                (waterClass == WorldWaterClass.River || waterClass == WorldWaterClass.Lake))
            {
                minClearance = Mathf.Max(minClearance, profile.InlandWaterBankFreeboardMeters);
            }
            var maxGrade = profile == null
                ? BridgeDeckSpanSolver.DefaultMaxGrade
                : profile.BridgeDeckMaxGrade;

            var span = BridgeDeckSpanSolver.Solve(
                entryRoadY,
                exitRoadY,
                width,
                maxGrade,
                minClearance,
                deckUndersideOffsetMeters,
                distance => ResolveWaterAt(
                    entry,
                    direction,
                    distance,
                    fallbackSurface,
                    terrainQuery,
                    hydrologyQuery));

            if (span.GradeClamped)
            {
                Debug.LogWarning(
                    $"[WaterCrossingScanner] deck grade clamped on road {road.id}: raised the low end by " +
                    $"{span.GradeRaiseMeters:F2} m to {span.Grade:P1}. The joint now steps by that amount.");
            }

            if (span.ClearanceRaised)
            {
                Debug.LogWarning(
                    $"[WaterCrossingScanner] deck raised {span.ClearanceRaiseMeters:F2} m so its underside clears " +
                    $"the {waterClass} surface by {minClearance:F2} m. Both joints step up by that amount.");
            }

            BridgeApproachPlanner.Resolve(
                roads,
                cityPads,
                road,
                entry,
                exit,
                direction,
                span,
                entryApproach,
                exitApproach,
                point => terrainQuery.TrySampleHeight(point, out var worldY) ? worldY : float.NaN,
                maxGrade,
                out entryRampMeters,
                out exitRampMeters);

            return span;
        }

        private static float ResolveWaterAt(
            Vector2 entry,
            Vector2 direction,
            float distance,
            float fallbackSurface,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery)
        {
            var point = entry + direction * distance;
            var surface = SurfaceAt(point, terrainQuery, hydrologyQuery);
            return float.IsNaN(surface) ? fallbackSurface : surface;
        }

        /// <summary>
        ///     Highest water surface on the span's own waterline, or NaN when neither end reports any.
        /// </summary>
        /// <remarks>
        ///     Sampled AT THE WATERLINE ENDPOINTS rather than at the crossing's midpoint: the midpoint of a wide
        ///     crossing can fall on a dry island or a shallow bar, and a surface read there would understate the
        ///     water the deck actually has to clear.
        /// </remarks>
        private static float ResolveCrossingWaterSurface(
            Vector2 entry,
            Vector2 exit,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery)
        {
            var best = float.NaN;
            best = MaxSurface(best, SurfaceAt(entry, terrainQuery, hydrologyQuery));
            best = MaxSurface(best, SurfaceAt(exit, terrainQuery, hydrologyQuery));
            return best;
        }

        private static float MaxSurface(float a, float b)
        {
            if (float.IsNaN(b))
                return a;
            return float.IsNaN(a) ? b : Mathf.Max(a, b);
        }

        private static float SurfaceAt(
            Vector2 worldXZ,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery)
        {
            if (hydrologyQuery != null && hydrologyQuery.TrySampleWater(worldXZ, out var hydro))
                return hydro.SurfaceWorldY;
            if (terrainQuery != null && terrainQuery.TrySampleWater(worldXZ, out var terrain))
                return terrain.SurfaceWorldY;
            return float.NaN;
        }

    }
}
