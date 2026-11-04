// One collected pen product row returned by LivestockHerd.TakeProducts.
namespace Zombera.Farming
{
    public readonly struct LivestockProduct
    {
        public LivestockProduct(string itemId, int qty)
        {
            ItemId = itemId ?? string.Empty;
            Qty = qty;
        }

        public string ItemId { get; }

        public int Qty { get; }
    }
}
