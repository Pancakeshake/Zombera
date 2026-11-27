using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Code-default tuning for the regional forest canopy field. No asset edits.</summary>
    [Serializable]
    public sealed class ForestDensitySettings
    {
        public float ForestCover = 1.95f;
        public float HillsCover = 0.42f;
        public float PlainsCover = 0.055f;
        public float ScrublandCover = 0.18f;
        public float WetlandCover = 0.30f;
        public float MountainsCover = 0.04f;
        public float ShoreCover = 0f;

        /// <summary>Slope at which the cover factor starts falling from 1.</summary>
        public float SlopeFullDegrees = 22f;
        /// <summary>Slope at which the cover factor reaches <see cref="MinimumSlopeFactor"/>.</summary>
        public float SlopeZeroDegrees = 67f;
        public float MinimumSlopeFactor = 0.25f;

        /// <summary>Open land too steep to farm (Plains, Hills, Scrubland) grows woodland: cover ramps to this between the two slopes.</summary>
        public float SteepWoodlandCover = 1.1f;
        public float SteepWoodlandStartDegrees = 14f;
        public float SteepWoodlandFullDegrees = 24f;

        /// <summary>Riparian strip on land beside rivers and lakes: full cover within the first distance, gone by the second.</summary>
        public float RiparianCover = 0.9f;
        public float RiparianFullMeters = 22f;
        public float RiparianEdgeMeters = 35f;

        /// <summary>Coast: bare beach and foredune up to the first distance from the sea, then a sparse scrub belt at the factor, full woodland by the second.</summary>
        public float CoastBareMeters = 45f;
        public float CoastScrubFactor = 0.35f;
        public float CoastWoodlandMeters = 180f;

        /// <summary>Treeline: Mountains grow montane forest at this cover below the full height; every biome thins to bare by the bare height.</summary>
        public float MontaneCover = 0.7f;
        public float TreelineFullMeters = 250f;
        public float TreelineBareMeters = 420f;

        public float MoistureFullDistanceMeters = 650f;
        public float MoistureFloor = 0.55f;
        public float RoadClearanceMeters = 8f;
        public float RoadRampMeters = 150f;
        public float PadClearanceMeters = 4f;
        public float WaterDepthMeters = 0.05f;

        /// <summary>Tree scatter lattice: canopy radius and the road clearance a trunk needs.</summary>
        public float TreeCanopyRadiusMeters = 4f;
        public float TreeRoadClearanceMeters = 4f;
        public float MinScatterDensity = 0.02f;

        public float SteepCoverFor(string stableId, float slopeDegrees)
        {
            if (stableId != WorldBiomeIds.Plains && stableId != WorldBiomeIds.Hills && stableId != WorldBiomeIds.Scrubland)
                return 0f;
            return SteepWoodlandCover * UnityEngine.Mathf.InverseLerp(SteepWoodlandStartDegrees, SteepWoodlandFullDegrees, slopeDegrees);
        }

        public float RiparianCoverFor(string stableId, float inlandWaterMeters)
        {
            if (stableId == WorldBiomeIds.Shore)
                return 0f;
            return RiparianCover * (1f - UnityEngine.Mathf.InverseLerp(RiparianFullMeters, RiparianEdgeMeters, inlandWaterMeters));
        }

        public float CoastFactor(float oceanMeters)
        {
            if (oceanMeters < CoastBareMeters)
                return 0f;
            return UnityEngine.Mathf.Lerp(CoastScrubFactor, 1f, UnityEngine.Mathf.InverseLerp(CoastBareMeters, CoastWoodlandMeters, oceanMeters));
        }

        public float MontaneCoverFor(string stableId) => stableId == WorldBiomeIds.Mountains ? MontaneCover : 0f;

        public float TreelineFactor(float heightMeters) =>
            1f - UnityEngine.Mathf.InverseLerp(TreelineFullMeters, TreelineBareMeters, heightMeters);

        public float BaseCoverFor(string stableId)
        {
            switch (stableId)
            {
                case WorldBiomeIds.Forest: return ForestCover;
                case WorldBiomeIds.Hills: return HillsCover;
                case WorldBiomeIds.Plains: return PlainsCover;
                case WorldBiomeIds.Scrubland: return ScrublandCover;
                case WorldBiomeIds.Wetland: return WetlandCover;
                case WorldBiomeIds.Mountains: return MountainsCover;
                case WorldBiomeIds.Shore: return ShoreCover;
                default: return 0f;
            }
        }
    }
}
