// Work quantities for farm jobs: game minutes at skill 0, matching the plan's section 5 table.
namespace Zombera.Farming
{
    public static class FarmJobTuning
    {
        public const float PlantMinutes = 10f;
        public const float WaterMinutes = 5f;
        public const float HarvestMinutes = 15f;
        public const float ButcherMinutes = 30f;
        public const float FetchWaterMinutes = 20f;

        public static float WorkMinutesFor(string typeId)
        {
            switch (typeId)
            {
                case FarmJobTypes.Plant:
                    return PlantMinutes;
                case FarmJobTypes.Water:
                    return WaterMinutes;
                case FarmJobTypes.Harvest:
                    return HarvestMinutes;
                case FarmJobTypes.Butcher:
                    return ButcherMinutes;
                case FarmJobTypes.FetchWater:
                    return FetchWaterMinutes;
                default:
                    return 0f;
            }
        }
    }
}
