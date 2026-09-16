using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Authored per-biome elevation response and coastal sand resolution for
    /// <see cref="WorldSurfacePainter"/>. Turns the palette's authored
    /// <see cref="WorldBiomeRecord.CliffSemantic"/> / <see cref="WorldBiomeRecord.HighRockSemantic"/> /
    /// <see cref="WorldBiomeRecord.PeakSemantic"/> / <see cref="WorldBiomeRecord.ShoreSandSemantic"/>
    /// values into alphamap layer indices once per cell, so the hot texel loops stay allocation-free.
    /// </summary>
    public sealed partial class WorldSurfacePainter
    {
        /// <summary>
        /// Resolved elevation-response layers for one biome. Sized as a struct so it can ride the
        /// existing paint argument bundles without allocating.
        /// </summary>
        private readonly struct BiomeElevationLayers
        {
            /// <summary>Surface painted on steep faces in this biome.</summary>
            public readonly int Cliff;

            /// <summary>Surface painted on high, less steep ground (blank authored value reuses Cliff).</summary>
            public readonly int HighRock;

            /// <summary>Summit cap surface; negative when the biome never caps.</summary>
            public readonly int Peak;

            /// <summary>Summit cap strength; 0 disables every snow write in this biome.</summary>
            public readonly float PeakStrength;

            /// <summary>Generic mid-elevation accent; negative when this biome authors none.</summary>
            public readonly int PinkBand;

            /// <summary>Metres added to the shared rock-band start/full elevations for this biome.</summary>
            public readonly float RockBandOffset;

            /// <summary>
            /// True when the biome authors any grass-family surface in its ground stack. A biome that
            /// authors none never receives shared grass, at any elevation or slope.
            /// </summary>
            public readonly bool GroundHasGrass;

            /// <summary>
            /// True when the biome authors any dirt-family surface (Dirt, BlackDirt) in its ground
            /// stack. Gate for the shared elevation dirt band.
            /// </summary>
            public readonly bool GroundHasDirt;

            public BiomeElevationLayers(
                int cliff,
                int highRock,
                int peak,
                float peakStrength,
                int pinkBand,
                float rockBandOffset,
                bool groundHasGrass,
                bool groundHasDirt)
            {
                Cliff = cliff;
                HighRock = highRock;
                Peak = peak;
                PeakStrength = peakStrength;
                PinkBand = pinkBand;
                RockBandOffset = rockBandOffset;
                GroundHasGrass = groundHasGrass;
                GroundHasDirt = groundHasDirt;
            }

            /// <summary>True when this biome may show summit snow / snow-rock anywhere.</summary>
            public bool AllowsSnow => PeakStrength > 0f;

            /// <summary>Elevation the shared rock band starts at for this biome.</summary>
            public float RockBandStart(float rockMin, float rockFull) => rockMin + RockBandOffset;

            /// <summary>Elevation the shared rock band reaches full strength at for this biome.</summary>
            public float RockBandFull(float rockMin, float rockFull) => rockFull + RockBandOffset;
        }

        /// <summary>
        /// Resolves a biome's authored elevation response. Missing records or unknown semantics fall
        /// back to the shared rock ladder so painting never regresses to nothing.
        /// </summary>
        private BiomeElevationLayers ResolveBiomeElevationLayers(
            List<WorldBiomeRecord> records,
            string stableId)
        {
            if (records != null && !string.IsNullOrEmpty(stableId))
            {
                var record = FindBiomeRecord(records, stableId);
                if (record != null)
                    return BuildElevationLayers(record);
            }

            return new BiomeElevationLayers(
                _layerCliffDark,
                _layerSnowRock,
                _layerSnow,
                1f,
                _layerCliffPink,
                0f,
                true,
                true);
        }

        private BiomeElevationLayers BuildElevationLayers(WorldBiomeRecord record)
        {
            var cliff = ResolveAuthoredLayer(record.CliffSemantic, _layerCliffDark);
            var highRock = ResolveAuthoredLayer(record.ResolvedHighRockSemantic, _layerSnowRock);
            var peak = string.IsNullOrEmpty(record.PeakSemantic)
                ? -1
                : ResolveAuthoredLayer(record.PeakSemantic, _layerSnow);
            var pinkBand = string.IsNullOrEmpty(record.MidRockSemantic)
                ? -1
                : ResolveAuthoredLayer(record.MidRockSemantic, _layerCliffPink);
            ResolveGroundFamilies(record, out var hasGrass, out var hasDirt);
            return new BiomeElevationLayers(
                cliff,
                highRock,
                peak,
                Mathf.Clamp01(record.PeakCapStrength),
                pinkBand,
                Mathf.Max(0f, record.CliffBandOffsetMeters),
                hasGrass,
                hasDirt);
        }

        /// <summary>
        /// Reads the biome's authored ground stack once, so the shared elevation ladder can ask
        /// "does this biome's own ground contain grass / dirt?" without walking the list per texel.
        /// </summary>
        private static void ResolveGroundFamilies(
            WorldBiomeRecord record,
            out bool hasGrass,
            out bool hasDirt)
        {
            hasGrass = false;
            hasDirt = false;
            var weights = record?.SurfaceWeights;
            if (weights == null)
                return;
            for (var i = 0; i < weights.Count; i++)
            {
                var entry = weights[i];
                if (entry == null || entry.Weight <= 0f)
                    continue;
                hasGrass |= IsGrassFamilySemantic(entry.SurfaceSemantic);
                hasDirt |= IsDirtFamilySemantic(entry.SurfaceSemantic);
            }
        }

        /// <summary>Surfaces the shared grass writers are allowed to deposit.</summary>
        private static bool IsGrassFamilySemantic(string semantic)
        {
            switch (semantic)
            {
                case "GrassGreen":
                case "GrassYellow":
                case "Grass":
                case "SparseGrass":
                case "MeadowGrass":
                case "DryForestFloor":
                case "JungleFloor":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Surfaces the shared elevation dirt band is allowed to deposit.</summary>
        private static bool IsDirtFamilySemantic(string semantic) =>
            semantic == "Dirt" || semantic == "BlackDirt";

        private const string WorldBlackSandSemantic = "BlackSand";
        private const string WorldSandSemantic = "Sand";
        private const string WorldWetSandSemantic = "WetSand";

        private int ResolveAuthoredLayer(string semantic, int fallback) =>
            string.IsNullOrEmpty(semantic) ? fallback : ResolveLayerIndexOrFallback(semantic, fallback);

        private int ResolveLayerIndexOrFallback(string semantic, int fallback)
        {
            var resolved = ResolveLayerIndex(semantic);
            return resolved >= 0 ? resolved : fallback;
        }

        private static bool IsSameSurface(string authoredSemantic, string semantic) =>
            string.Equals(authoredSemantic, semantic, StringComparison.Ordinal);

        /// <summary>Resolved beach sand layers for the biome backing a coastal cell.</summary>
        private readonly struct CoastalSandLayers
        {
            public readonly int DrySand;
            public readonly int WetSand;
            public readonly int BlackSand;

            public CoastalSandLayers(int drySand, int wetSand, int blackSand)
            {
                DrySand = drySand;
                WetSand = wetSand;
                BlackSand = blackSand;
            }
        }

        /// <summary>
        /// Coastal sand is a continuation of the region behind the beach: Shore/Ocean cells borrow the
        /// inland host biome's record, every other cell uses its own dominant record. Scrubland therefore
        /// lays black sand while desert coasts stay desert sand.
        /// </summary>
        private CoastalSandLayers ResolveCoastalSandLayers(
            BiomeField biomes,
            int cell,
            List<WorldBiomeRecord> records,
            string dominantId)
        {
            var stableId = ResolveShoreBackingStableId(biomes, cell, dominantId);
            WorldBiomeRecord record = null;
            if (records != null && !string.IsNullOrEmpty(stableId))
                record = FindBiomeRecord(records, stableId);

            var dry = record != null
                ? ResolveAuthoredLayer(record.ShoreSandSemantic, _layerSand)
                : _layerSand;
            var wet = record != null
                ? ResolveAuthoredLayer(record.ShoreWetSandSemantic, _layerWetSand)
                : _layerWetSand;
            // A biome that authors a distinctive beach sand (DesertSand, BlackSand) carries it across
            // its whole beach instead of dropping back to the shared waterline sand, so every coast
            // reads as its own sand rather than one WetSand band around the map. Biomes still on the
            // shared Sand default keep the shared wet waterline.
            if (record != null &&
                IsSameSurface(record.ShoreWetSandSemantic, WorldWetSandSemantic) &&
                !IsSameSurface(record.ShoreSandSemantic, WorldSandSemantic) &&
                !IsSameSurface(record.ShoreSandSemantic, WorldWetSandSemantic))
            {
                wet = dry;
            }
            // Black sand is a coast surface in its own right: when the biome authors it we publish it
            // from the record, otherwise the shared BlackSand layer keeps its existing noise bias.
            var black = record != null && IsSameSurface(record.ShoreSandSemantic, WorldBlackSandSemantic)
                ? dry
                : _layerBlackSand;
            return new CoastalSandLayers(dry, wet, black);
        }

        private static string ResolveShoreBackingStableId(
            BiomeField biomes,
            int cell,
            string dominantId)
        {
            if (biomes == null)
                return dominantId;
            var borrowHost = string.IsNullOrEmpty(dominantId) ||
                             IsSameSurface(dominantId, WorldBiomeIds.Shore) ||
                             IsSameSurface(dominantId, WorldBiomeIds.Ocean);
            if (borrowHost && biomes.TryGetShoreHostStableId(cell, out var hostId))
                return hostId;
            return dominantId;
        }
    }
}
