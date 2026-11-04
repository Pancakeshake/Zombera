// Which water to drink: clean bag or storage first, then a found tap, then dirty water.
namespace Zombera.Needs
{
    public enum WaterDrinkSource
    {
        None = 0,
        StoredClean = 1,
        Tap = 2,
        StoredDirty = 3
    }

    public static class WaterDrinkRules
    {
        public const float MaxTapLitres = 2f;
        public const float TapReachMeters = 3f;

        /// <summary>
        ///     Clean stored water always wins. A tap in reach outranks dirty stored water, and dirty
        ///     water is only considered when no tap is reachable.
        /// </summary>
        public static WaterDrinkSource Choose(bool hasCleanStored, bool hasStored, bool tapInReach)
        {
            if (hasCleanStored)
            {
                return WaterDrinkSource.StoredClean;
            }

            if (tapInReach)
            {
                return WaterDrinkSource.Tap;
            }

            return hasStored ? WaterDrinkSource.StoredDirty : WaterDrinkSource.None;
        }

        /// <summary>Litres needed to reach full hydration, capped at one tap sitting's two litres.</summary>
        public static float TapLitres(float hydration, float pointsPerLitre)
        {
            if (float.IsNaN(hydration) || float.IsNaN(pointsPerLitre) || pointsPerLitre <= 0f)
            {
                return 0f;
            }

            if (hydration >= BodyModel.HydrationMax)
            {
                return 0f;
            }

            var litres = (BodyModel.HydrationMax - hydration) / pointsPerLitre;
            return litres > MaxTapLitres ? MaxTapLitres : litres;
        }
    }
}
