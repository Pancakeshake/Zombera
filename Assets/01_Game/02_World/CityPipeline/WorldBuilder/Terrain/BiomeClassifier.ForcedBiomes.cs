using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Post-classification biome boosts for hydrology, elevation, and climate edge cases.
    ///
    /// These gates used to hand habitat to seventeen competing biomes, which is what made the map
    /// read as a climate showcase: every arid biome needed its own narrow window to survive, and
    /// the windows crowded each other out. With eight primary biomes the gates are wider and fewer,
    /// and each one hands habitat to a biome that genuinely owns that terrain.
    /// </summary>
    public static partial class BiomeClassifier
    {
        private static void ApplyForcedBiomes(in ForcedBiomeBoostArgs args)
        {
            ApplyWetBiomeBoosts(in args);
            ApplyTerrainBiomeBoosts(in args);
            ApplyTemperateBiomeBoosts(in args);
            ApplyAridBiomeBoosts(in args);
            ApplyColdHighBiomeBoosts(in args);
        }

        private static void ApplyWetBiomeBoosts(in ForcedBiomeBoostArgs args)
        {
            var s = args.Scalars;
            var temp = args.Field.Temperature[args.Cell];
            var moist = args.Field.Moisture[args.Cell];

            // Wetland owns both the near-water marsh band and the saturated flat interior that used
            // to be a separate Swamp biome. One gate, two ways in.
            if (moist > 0.84f && s.WaterDist < s.ShoreBand * 1.1f && temp <= 0.52f)
                BoostBiome(in args, 3f, WorldBiomeIds.Wetland);

            if (moist > 0.78f && temp > 0.45f && s.ElevNorm < 0.25f && s.Slope < 22f)
                BoostBiome(in args, 4f, WorldBiomeIds.Wetland);
        }

        private static void ApplyTerrainBiomeBoosts(in ForcedBiomeBoostArgs args)
        {
            var s = args.Scalars;
            if (s.ElevNorm >= 0.25f && s.ElevNorm <= 0.55f && s.Slope >= 8f && s.Slope <= 25f)
                BoostBiome(in args, 4f, WorldBiomeIds.Hills);

            if (s.ElevNorm > 0.55f || s.Slope > 25f)
                BoostBiome(in args, 5f, WorldBiomeIds.Mountains);
        }

        private static void ApplyTemperateBiomeBoosts(in ForcedBiomeBoostArgs args)
        {
            var s = args.Scalars;
            var temp = args.Field.Temperature[args.Cell];
            var moist = args.Field.Moisture[args.Cell];

            // Plains: the flat, workable ground a city and its farmland want.
            if (s.ElevNorm < 0.48f && s.Slope < 16f &&
                moist > 0.34f && moist < 0.52f &&
                temp > 0.34f && temp < 0.68f)
                BoostBiome(in args, 3f, WorldBiomeIds.Plains);

            // Forest: two ways in (near-water growth, and broad humid interior), replacing the old
            // Forest/Taiga split. Taiga's cold-dry forest is now the dry end of Forest's own range.
            if (s.WaterDist > s.ShoreBand * 1.5f &&
                s.ElevNorm < 0.52f &&
                s.Slope < 22f &&
                moist > 0.42f &&
                temp >= 0.36f &&
                temp <= 0.68f)
                BoostBiome(in args, 3f, WorldBiomeIds.Forest);

            if (moist > 0.48f &&
                temp >= 0.38f &&
                temp <= 0.68f &&
                s.Slope < 24f &&
                s.ElevNorm < 0.52f)
                BoostBiome(in args, 2.5f, WorldBiomeIds.Forest);

            if (temp < 0.35f &&
                moist >= 0.35f &&
                moist <= 0.65f &&
                s.ElevNorm < 0.55f &&
                s.Slope < 24f)
                BoostBiome(in args, 4.5f, WorldBiomeIds.Forest);
        }

        /// <summary>
        /// One widened dry gate that hands habitat to Scrubland.
        ///
        /// Desert, Dunes, Badlands and Savanna each used to get their own gate here, tuned to a
        /// habitat band only a few hundredths of the input range wide; the narrowest was 0.04 on
        /// ElevNorm, roughly 29 m of elevation, which is why those biomes kept needing rescue
        /// boosts. Scrubland inherits the union of those bands instead of slicing it four ways, and
        /// no longer exits early on a gate three of the four used to share.
        /// </summary>
        private static void ApplyAridBiomeBoosts(in ForcedBiomeBoostArgs args)
        {
            var s = args.Scalars;
            var temp = args.Field.Temperature[args.Cell];
            var moist = args.Field.Moisture[args.Cell];

            // Dry ground, reasonably warm, not right on the shoreline.
            if (temp <= 0.55f || moist >= 0.36f || s.WaterDist <= s.ShoreBand * 2f)
                return;

            // Flat to broken dry ground across the whole low-to-mid elevation range.
            if (s.ElevNorm < 0.62f && moist < 0.30f)
                BoostBiome(in args, 3.5f, WorldBiomeIds.Scrubland);
        }

        /// <summary>
        /// Summit bands. Mountains absorb both retired alpine biomes: the snow cap is authored on
        /// the Mountains record (SummitSnowSemantic + full cap strength), so the booster only has to
        /// make sure high, cold ground is claimed by Mountains at all.
        /// </summary>
        private static void ApplyColdHighBiomeBoosts(in ForcedBiomeBoostArgs args)
        {
            var s = args.Scalars;
            var temp = args.Field.Temperature[args.Cell];

            if (s.Elev <= s.SeaLevel + 480f || s.ElevNorm <= 0.64f)
                return;

            if (s.ElevNorm > 0.74f || (s.Elev > s.SeaLevel + 620f && s.ElevNorm > 0.78f))
                BoostBiome(in args, 7f, WorldBiomeIds.Mountains);

            if (s.Slope < 24f && s.ElevNorm > 0.66f)
                BoostBiome(in args, 6f, WorldBiomeIds.Mountains);

            if (s.Slope > 28f && s.ElevNorm > 0.72f)
                BoostBiome(in args, 5f, WorldBiomeIds.Mountains);

            if (temp < 0.2f && s.Elev > s.SeaLevel + 500f && s.Slope > 20f)
                BoostBiome(in args, 4f, WorldBiomeIds.Mountains);
        }

        private static void BoostBiome(in ForcedBiomeBoostArgs args, float amount, string stableId)
        {
            if (!args.BiomeIndexById.TryGetValue(stableId, out var b))
                return;

            args.Field.Weights[args.Field.WeightIndex(args.Cell, b)] +=
                amount * Mathf.Max(0.5f, args.Scalars.BoostScale);
        }
    }
}
