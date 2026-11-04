// What a successful harvest returns: the crop item, its quantity, and the seeds recovered.
namespace Zombera.Farming
{
    public readonly struct HarvestResult
    {
        public HarvestResult(string cropItemId, int quantity, string seedItemId, int seeds)
        {
            CropItemId = cropItemId ?? string.Empty;
            Quantity = quantity;
            SeedItemId = seedItemId ?? string.Empty;
            Seeds = seeds;
        }

        public string CropItemId { get; }

        public int Quantity { get; }

        public string SeedItemId { get; }

        public int Seeds { get; }
    }
}
