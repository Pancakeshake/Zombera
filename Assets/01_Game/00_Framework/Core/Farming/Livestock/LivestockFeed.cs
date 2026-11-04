// One feed conversion row: an item id and how many kilograms one unit of it feeds.
namespace Zombera.Farming
{
    public sealed class LivestockFeed
    {
        public LivestockFeed(string itemId, float kg)
        {
            ItemId = itemId ?? string.Empty;
            Kg = kg;
        }

        public string ItemId { get; }

        public float Kg { get; }
    }
}
