using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Detects road/water intersections and assigns Ford/Causeway/Bridge policy.
    ///     Covers Ocean, Lake AND River: the inland river system is rasterized into the same
    ///     <see cref="HydrologyPlan"/> as the ocean, so a river reach is a crossable water body for exactly the
    ///     same reasons the sea is. Rejecting <see cref="WorldWaterClass.River"/> here silently produced NO
    ///     crossing over any river, which is why no bridge was ever placed over one.
    /// </summary>
    public static partial class WaterCrossingScanner
    {
        private const float SampleStepMeters = 8f;

        /// <summary>
        ///     Depth at which water counts as a crossing.
        /// </summary>
        /// <remarks>
        ///     RAISING THIS WAS TRIED AND REVERTED. The spans measured 43.6-51.8 m against a 39 m rendered channel,
        ///     which looked like the scan was spanning the wet raster's fringe rather than the channel, so the gate
        ///     went to 0.35 m. Measured on seed 1 the width moved 43.6 -> 43.2 m - a sixth of one raster cell - so
        ///     the fringe was never the cause and the change bought nothing. Left at 0.05 rather than kept as an
        ///     unexplained tightening.
        /// </remarks>
        private const float WetDepthMeters = 0.05f;

        private struct CrossingScanState
        {
            public bool HasPrevious;
            public bool InWater;
            public Vector2 Previous;
            public float PreviousDepth;
            public Vector2 Entry;
            public float MaximumDepth;
            public float BankSlope;
            public WorldWaterClass Class;
        }

        public static List<WaterCrossing> Scan(
            RoadNetworkRuntime roads,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery,
            HydrologyProfile profile,
            float bankExtensionMeters = 0f,
            float deckUndersideOffsetMeters = 0f,
            IReadOnlyList<CityFlattenPad> cityPads = null)
        {
            var results = new List<WaterCrossing>(16);
            if (roads?.Roads == null || terrainQuery == null || profile == null)
                return results;

            for (var r = 0; r < roads.Roads.Count; r++)
            {
                var road = roads.Roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                ScanRoad(
                    road,
                    roads,
                    cityPads,
                    terrainQuery,
                    hydrologyQuery,
                    profile,
                    bankExtensionMeters,
                    deckUndersideOffsetMeters,
                    results);
            }

            Export(results);
            return results;
        }

        private static void ScanRoad(
            RoadPolyline road,
            RoadNetworkRuntime roads,
            IReadOnlyList<CityFlattenPad> cityPads,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery,
            HydrologyProfile profile,
            float bankExtensionMeters,
            float deckUndersideOffsetMeters,
            List<WaterCrossing> results)
        {
            var state = new CrossingScanState();

            for (var i = 0; i < road.pointsXZ.Count - 1; i++)
            {
                var a = road.pointsXZ[i];
                var b = road.pointsXZ[i + 1];
                var dist = Vector2.Distance(a, b);
                var steps = Mathf.Max(1, Mathf.CeilToInt(dist / SampleStepMeters));

                for (var s = 0; s <= steps; s++)
                {
                    var t = s / (float)steps;
                    var p = Vector2.Lerp(a, b, t);
                    AdvanceSample(
                        p,
                        road,
                        roads,
                        cityPads,
                        terrainQuery,
                        hydrologyQuery,
                        profile,
                        bankExtensionMeters,
                        deckUndersideOffsetMeters,
                        results,
                        ref state);
                }
            }

            if (!state.InWater)
                return;

            AddCrossing(
                results,
                state.Entry,
                state.Previous,
                state.MaximumDepth,
                state.BankSlope,
                state.Class,
                road,
                roads,
                cityPads,
                profile,
                terrainQuery,
                hydrologyQuery,
                bankExtensionMeters,
                deckUndersideOffsetMeters);
        }

        private static void AdvanceSample(
            Vector2 point,
            RoadPolyline road,
            RoadNetworkRuntime roads,
            IReadOnlyList<CityFlattenPad> cityPads,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery,
            HydrologyProfile profile,
            float bankExtensionMeters,
            float deckUndersideOffsetMeters,
            List<WaterCrossing> results,
            ref CrossingScanState state)
        {
            var wet = TrySampleCrossableWet(point, terrainQuery, hydrologyQuery, profile.SeaLevelWorldY,
                out var depth, out var waterClass);
            if (!state.HasPrevious)
            {
                state.HasPrevious = true;
                state.Previous = point;
                state.PreviousDepth = depth;
                if (wet)
                    BeginCrossing(point, depth, waterClass, terrainQuery, ref state);
                return;
            }

            if (wet && !state.InWater)
            {
                var entry = ResolveWaterline(
                    state.Previous,
                    point,
                    state.PreviousDepth,
                    depth);
                BeginCrossing(entry, depth, waterClass, terrainQuery, ref state);
            }
            else if (wet)
            {
                // A river mouth runs into unclassed or ocean water and out again. One long bridge
                // record across both bodies leaves the river runs uncovered by the gate (the record's
                // chord cuts the corner), so cut the record where the water body changes.
                if (waterClass != state.Class)
                {
                    AddCrossing(
                        results,
                        state.Entry,
                        point,
                        state.MaximumDepth,
                        state.BankSlope,
                        state.Class,
                        road,
                        roads,
                        cityPads,
                        profile,
                        terrainQuery,
                        hydrologyQuery,
                        bankExtensionMeters,
                        deckUndersideOffsetMeters);
                    BeginCrossing(point, depth, waterClass, terrainQuery, ref state);
                }
                else
                {
                    state.MaximumDepth = Mathf.Max(state.MaximumDepth, depth);
                }
            }
            else if (state.InWater)
            {
                var exit = ResolveWaterline(
                    state.Previous,
                    point,
                    state.PreviousDepth,
                    depth);
                AddCrossing(
                    results,
                    state.Entry,
                    exit,
                    state.MaximumDepth,
                    state.BankSlope,
                    state.Class,
                    road,
                    roads,
                    cityPads,
                    profile,
                    terrainQuery,
                    hydrologyQuery,
                    bankExtensionMeters,
                    deckUndersideOffsetMeters);
                state.InWater = false;
                state.MaximumDepth = 0f;
            }

            state.Previous = point;
            state.PreviousDepth = depth;
        }

        private static void BeginCrossing(
            Vector2 entry,
            float depth,
            WorldWaterClass waterClass,
            IWorldTerrainQuery terrainQuery,
            ref CrossingScanState state)
        {
            state.InWater = true;
            state.Entry = entry;
            state.MaximumDepth = depth;
            state.Class = waterClass;
            terrainQuery.TrySampleSlope(entry, out state.BankSlope);
        }

        private static Vector2 ResolveWaterline(
            Vector2 a,
            Vector2 b,
            float depthA,
            float depthB)
        {
            var delta = depthB - depthA;
            if (Mathf.Abs(delta) < 0.0001f)
                return (a + b) * 0.5f;

            var t = (WetDepthMeters - depthA) / delta;
            if (t <= 0.001f || t >= 0.999f)
                return (a + b) * 0.5f;
            return Vector2.Lerp(a, b, t);
        }

        /// <summary>
        ///     Prefers hydrology depth; crossable when the cell belongs to a real water body. Ocean, Lake and
        ///     River are ALL crossable - the river is the case this gate used to reject.
        /// </summary>
        private static bool TrySampleCrossableWet(
            Vector2 worldXZ,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery,
            float seaLevelWorldY,
            out float depth,
            out WorldWaterClass waterClass)
        {
            depth = SampleDepth(worldXZ, terrainQuery, hydrologyQuery);
            waterClass = WorldWaterClass.None;
            if (depth <= WetDepthMeters)
            {
                // The rendered coast treats terrain below sea as water; a drained basin classified as
                // "None" still needs a deck, or the road draws across open water with no crossing.
                if (terrainQuery != null && terrainQuery.TrySampleHeight(worldXZ, out var ground) &&
                    ground < seaLevelWorldY)
                {
                    depth = seaLevelWorldY - ground;
                    waterClass = WorldWaterClass.Ocean;
                    return true;
                }

                return false;
            }

            if (!TryResolveWaterClass(worldXZ, terrainQuery, hydrologyQuery, out waterClass))
            {
                // The renderer draws every depth>0 cell as water; a lake fringe or outlet the carve did not
                // claim keeps its depth but loses its class, so an unclassed wet cell still needs a crossing.
                // Keep the class unset so a river run beside it is recorded as its own bridge, not merged
                // into one chord that misses both waterlines.
                waterClass = WorldWaterClass.None;
                return true;
            }

            return waterClass == WorldWaterClass.None || IsCrossable(waterClass);
        }

        private static bool IsCrossable(WorldWaterClass waterClass) =>
            waterClass == WorldWaterClass.Ocean ||
            waterClass == WorldWaterClass.Lake ||
            waterClass == WorldWaterClass.River;

        private static float SampleDepth(
            Vector2 worldXZ,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery)
        {
            if (hydrologyQuery != null)
            {
                var depth = hydrologyQuery.SampleWaterDepth(worldXZ);
                if (depth > 0f) return depth;
            }

            if (terrainQuery != null && terrainQuery.TrySampleWater(worldXZ, out var water))
                return water.DepthMeters;
            return 0f;
        }

        private static bool TryResolveWaterClass(
            Vector2 worldXZ,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery,
            out WorldWaterClass waterClass)
        {
            waterClass = WorldWaterClass.None;

            if (hydrologyQuery != null &&
                hydrologyQuery.TrySampleWater(worldXZ, out var hydroWater))
            {
                waterClass = hydroWater.Class;
                return true;
            }

            if (terrainQuery != null && terrainQuery.TrySampleWater(worldXZ, out var terrainWater))
            {
                waterClass = terrainWater.Class;
                return true;
            }

            return false;
        }

        private static void AddCrossing(
            List<WaterCrossing> results,
            Vector2 entry,
            Vector2 exit,
            float maxDepth,
            float bankSlope,
            WorldWaterClass waterClass,
            RoadPolyline road,
            RoadNetworkRuntime roads,
            IReadOnlyList<CityFlattenPad> cityPads,
            HydrologyProfile profile,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery,
            float bankExtensionMeters,
            float deckUndersideOffsetMeters)
        {
            var width = Vector2.Distance(entry, exit);
            if (width < 1f && maxDepth < WetDepthMeters) return;

            var policy = WaterCrossingPolicyResolver.Resolve(
                profile, road.roadClass, waterClass, maxDepth, width, bankSlope);

            if (policy == WaterCrossingPolicy.Avoid)
                return;

            var hasher = new StableHash64();
            hasher.Append(road.id);
            hasher.Append(entry.x);
            hasher.Append(entry.y);
            hasher.Append(exit.x);
            hasher.Append(exit.y);

            var deck = ResolveDeckSpan(
                entry,
                exit,
                width,
                waterClass,
                road,
                roads,
                cityPads,
                terrainQuery,
                hydrologyQuery,
                profile,
                bankExtensionMeters,
                deckUndersideOffsetMeters,
                out var entryRampMeters,
                out var exitRampMeters);
            var surface = ResolveSpanWaterSurface(entry, exit, width, terrainQuery, hydrologyQuery);
            var minimumClearance = ResolveMinimumDeckClearance(
                entry,
                exit,
                width,
                deck.EntryWorldY,
                deck.ExitWorldY,
                deckUndersideOffsetMeters,
                terrainQuery,
                hydrologyQuery);
            var freeboard = waterClass == WorldWaterClass.River || waterClass == WorldWaterClass.Lake
                ? profile.InlandWaterBankFreeboardMeters
                : 0f;
            results.Add(new WaterCrossing(
                hasher.Finalize(),
                road.id,
                entry,
                exit,
                width,
                maxDepth,
                deck.EntryWorldY,
                deck.ExitWorldY,
                road.roadClass,
                policy,
                entryRampMeters,
                exitRampMeters,
                null,
                null,
                waterClass,
                float.IsNaN(surface) ? 0f : surface,
                freeboard,
                minimumClearance));
            // A long drained-basin crossing is one straight chord, but the road under it can bow more than
            // 30 m off that chord. Record short causeway cover spans that follow the road so the map draws
            // the whole crossing as structure. Causeway policy keeps W10's Bridge coverage unchanged.
            if (waterClass == WorldWaterClass.Ocean && width > 200f)
                AddCoverChords(results, road, entry, exit, maxDepth, deck);
        }

        private static void AddCoverChords(
            List<WaterCrossing> results,
            RoadPolyline road,
            Vector2 entry,
            Vector2 exit,
            float maxDepth,
            BridgeDeckSpan deck)
        {
            var first = NearestRoadIndex(road, entry);
            var last = NearestRoadIndex(road, exit);
            if (first < 0 || last < 0)
                return;
            if (first > last)
                (first, last) = (last, first);
            for (var i = first; i < last; i++)
            {
                var a = road.pointsXZ[i];
                var b = road.pointsXZ[i + 1];
                var span = Vector2.Distance(a, b);
                if (span < 1f)
                    continue;
                var hasher = new StableHash64();
                hasher.Append(road.id);
                hasher.Append(a.x);
                hasher.Append(a.y);
                hasher.Append(b.x);
                hasher.Append(b.y);
                results.Add(new WaterCrossing(
                    hasher.Finalize(),
                    road.id,
                    a,
                    b,
                    span,
                    maxDepth,
                    deck.EntryWorldY,
                    deck.ExitWorldY,
                    road.roadClass,
                    WaterCrossingPolicy.Causeway,
                    0f,
                    0f,
                    null,
                    null,
                    WorldWaterClass.Ocean,
                    0f,
                    0f,
                    0f));
            }
        }

        private static int NearestRoadIndex(RoadPolyline road, Vector2 point)
        {
            var best = -1;
            var bestDistance = float.PositiveInfinity;
            for (var i = 0; i < road.pointsXZ.Count; i++)
            {
                var distance = (road.pointsXZ[i] - point).sqrMagnitude;
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = i;
            }
            return best;
        }
    }
}
