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
    public static class WaterCrossingScanner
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
            HydrologyProfile profile)
        {
            var results = new List<WaterCrossing>(16);
            if (roads?.Roads == null || terrainQuery == null || profile == null)
                return results;

            for (var r = 0; r < roads.Roads.Count; r++)
            {
                var road = roads.Roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                ScanRoad(road, terrainQuery, hydrologyQuery, profile, results);
            }

            return results;
        }

        private static void ScanRoad(
            RoadPolyline road,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery,
            HydrologyProfile profile,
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
                        terrainQuery,
                        hydrologyQuery,
                        profile,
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
                profile,
                terrainQuery, hydrologyQuery);
        }

        private static void AdvanceSample(
            Vector2 point,
            RoadPolyline road,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery,
            HydrologyProfile profile,
            List<WaterCrossing> results,
            ref CrossingScanState state)
        {
            var wet = TrySampleCrossableWet(point, terrainQuery, hydrologyQuery, out var depth, out var waterClass);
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
                state.MaximumDepth = Mathf.Max(state.MaximumDepth, depth);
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
                    profile,
                    terrainQuery, hydrologyQuery);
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
            out float depth,
            out WorldWaterClass waterClass)
        {
            depth = SampleDepth(worldXZ, terrainQuery, hydrologyQuery);
            waterClass = WorldWaterClass.None;
            if (depth <= WetDepthMeters)
                return false;

            if (!TryResolveWaterClass(worldXZ, terrainQuery, hydrologyQuery, out waterClass))
            {
                // Depth without class: not a confirmed water body.
                return false;
            }

            return IsCrossable(waterClass);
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
            HydrologyProfile profile,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery)
        {
            var width = Vector2.Distance(entry, exit);
            if (width < 1f && maxDepth < WetDepthMeters) return;

            var policy = WaterCrossingPolicyResolver.Resolve(
                profile,
                road.roadClass,
                maxDepth,
                width,
                bankSlope);

            if (policy == WaterCrossingPolicy.Avoid)
                return;

            var hasher = new StableHash64();
            hasher.Append(road.id);
            hasher.Append(entry.x);
            hasher.Append(entry.y);
            hasher.Append(exit.x);
            hasher.Append(exit.y);

            var deckY = ResolveDeckWorldY(entry, exit, waterClass, terrainQuery, hydrologyQuery, profile);
            results.Add(new WaterCrossing(
                hasher.Finalize(),
                road.id,
                entry,
                exit,
                width,
                maxDepth,
                deckY,
                road.roadClass,
                policy));
        }

        /// <summary>
        ///     Deck height: the higher bank plus the profile's clearance, which is the carriageway's own level because
        ///     the infrastructure stamp has already levelled the road corridor into that bank.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ONLY THE CLEARANCE DIFFERS BY WATER CLASS. An inland reach spans a channel whose banks sit either side
        ///     of a narrow gap, so it needs just enough to clear them; open sea is spanned over water that can swell,
        ///     so it keeps the larger authored value.
        ///     </para>
        ///     <para>
        ///     WHY THE HIGHER BANK AND NOT AN INTERPOLATION. A bridge deck here is a LEVEL span seated on two
        ///     abutments, so its height is set by the higher seat - a deck interpolated between the banks would bury
        ///     one abutment in the ground. But that also means ONE bad bank sample sets the height for the whole
        ///     crossing, which is how a single bank point on a cliff produced a deck 15 m above the road it was meant
        ///     to continue. The fix for that is the crossing's EXTENT (a sample taken on a cliff is outside the
        ///     channel), not a cleverer average here: averaging would trade a visible flyover for a buried abutment.
        ///     </para>
        /// </remarks>
        private static float ResolveDeckWorldY(
            Vector2 entry,
            Vector2 exit,
            WorldWaterClass waterClass,
            IWorldTerrainQuery terrainQuery,
            IWorldHydrologyQuery hydrologyQuery,
            HydrologyProfile profile)
        {
            if (terrainQuery == null)
                return 0f;

            terrainQuery.TrySampleHeight(entry, out var entryY);
            terrainQuery.TrySampleHeight(exit, out var exitY);
            var inland = waterClass == WorldWaterClass.River || waterClass == WorldWaterClass.Lake;
            var clearance = profile == null
                ? 0f
                : inland
                    ? profile.InlandBridgeDeckClearanceMeters
                    : profile.BridgeDeckClearanceMeters;

            var deck = Mathf.Max(entryY, exitY) + clearance;

            // FREEBOARD FLOOR. The bank is the carriageway's level, but a bank is not the water: the reaches
            // measured 5.5-6.8 m deep, and a deck placed only `clearance` above the bank can sit level with or
            // BELOW the surface it spans - a bridge standing in the river rather than over it. Taking the water
            // surface as a second floor guarantees the deck clears the water by at least the clearance, while the
            // bank term still keeps it above both abutments. Deck heights are a max of the two, never a mean, so
            // neither constraint can pull the other down.
            var waterSurface = ResolveCrossingWaterSurface(entry, exit, terrainQuery, hydrologyQuery);
            if (!float.IsNaN(waterSurface))
                deck = Mathf.Max(deck, waterSurface + clearance);

            return deck;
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
