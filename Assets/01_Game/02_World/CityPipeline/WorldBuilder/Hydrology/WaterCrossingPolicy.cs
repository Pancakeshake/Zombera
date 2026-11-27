using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public enum WaterCrossingPolicy : byte
    {
        Avoid = 0,
        Ford = 1,
        Causeway = 2,
        Bridge = 3
    }

    public static class WaterCrossingPolicyResolver
    {
        /// <summary>
        ///     Inland water is always bridged. A ford or causeway over a river or lake is a dam: it blocks the
        ///     channel and gets washed out, so the crossing type is not a choice the depth and width can make.
        /// </summary>
        public static WaterCrossingPolicy Resolve(
            HydrologyProfile profile,
            RoadClass roadClass,
            WorldWaterClass waterClass,
            float depthMeters,
            float widthMeters,
            float bankSlopeDegrees)
        {
            if (waterClass == WorldWaterClass.River || waterClass == WorldWaterClass.Lake)
                return WaterCrossingPolicy.Bridge;
            return Resolve(profile, roadClass, depthMeters, widthMeters, bankSlopeDegrees);
        }

        public static WaterCrossingPolicy Resolve(
            HydrologyProfile profile,
            RoadClass roadClass,
            float depthMeters,
            float widthMeters,
            float bankSlopeDegrees)
        {
            if (profile == null) return WaterCrossingPolicy.Avoid;

            if (depthMeters <= profile.FordMaxDepthMeters &&
                widthMeters <= profile.FordMaxWidthMeters &&
                bankSlopeDegrees <= profile.FordMaxBankSlopeDegrees)
            {
                return WaterCrossingPolicy.Ford;
            }

            var arterialOrHighway = roadClass == RoadClass.Highway || roadClass == RoadClass.Arterial;
            if (arterialOrHighway &&
                depthMeters <= profile.CausewayMaxDepthMeters &&
                widthMeters <= profile.CausewayMaxWidthMeters)
            {
                return WaterCrossingPolicy.Causeway;
            }

            if (depthMeters > 0.01f || widthMeters > 0.01f)
                return WaterCrossingPolicy.Bridge;

            return WaterCrossingPolicy.Avoid;
        }
    }
}
