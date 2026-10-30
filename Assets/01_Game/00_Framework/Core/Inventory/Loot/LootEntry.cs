namespace Zombera.Inventory
{
    public readonly struct LootEntry
    {
        public LootEntry(
            string defId,
            string tag,
            int weight,
            int minQty,
            int maxQty,
            float chance,
            ItemQuality minQuality,
            ItemQuality maxQuality)
        {
            DefId = defId ?? string.Empty;
            Tag = tag ?? string.Empty;
            Weight = weight < 1 ? 1 : weight;
            MinQty = minQty < 1 ? 1 : minQty;
            MaxQty = maxQty < MinQty ? MinQty : maxQty;
            Chance = chance < 0f ? 0f : (chance > 1f ? 1f : chance);
            MinQuality = minQuality;
            MaxQuality = maxQuality < minQuality ? minQuality : maxQuality;
        }

        public string DefId { get; }
        public string Tag { get; }
        public int Weight { get; }
        public int MinQty { get; }
        public int MaxQty { get; }
        public float Chance { get; }
        public ItemQuality MinQuality { get; }
        public ItemQuality MaxQuality { get; }
    }
}
