// Immutable crop definition: one validated row of crops.json plus its growth time in game hours.
namespace Zombera.Farming
{
    public sealed class CropDef
    {
        public CropDef(
            string id,
            string displayName,
            string seedItemId,
            string cropItemId,
            int growthGameDays,
            int baseYield,
            int seedsBack)
        {
            Id = id ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            SeedItemId = seedItemId ?? string.Empty;
            CropItemId = cropItemId ?? string.Empty;
            GrowthGameDays = growthGameDays;
            BaseYield = baseYield;
            SeedsBack = seedsBack;
        }

        public string Id { get; }

        public string DisplayName { get; }

        public string SeedItemId { get; }

        public string CropItemId { get; }

        public int GrowthGameDays { get; }

        public int BaseYield { get; }

        public int SeedsBack { get; }

        public double GrowthHoursTotal
        {
            get { return GrowthGameDays * (double)FarmRules.HoursPerDay; }
        }
    }
}
