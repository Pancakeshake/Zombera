// One livestock species row: daily feed and water needs plus the product it yields and how often.
namespace Zombera.Farming
{
    public sealed class LivestockSpecies
    {
        public LivestockSpecies(
            string id,
            float feedKgPerDay,
            float waterLPerDay,
            string productItemId,
            float productsPerDay)
        {
            Id = id ?? string.Empty;
            FeedKgPerDay = feedKgPerDay;
            WaterLPerDay = waterLPerDay;
            ProductItemId = productItemId ?? string.Empty;
            ProductsPerDay = productsPerDay;
        }

        public string Id { get; }

        public float FeedKgPerDay { get; }

        public float WaterLPerDay { get; }

        public string ProductItemId { get; }

        public float ProductsPerDay { get; }
    }
}
