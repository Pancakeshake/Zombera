namespace Zombera.Inventory
{
    public sealed class ContainerGenerationRecord
    {
        public ContainerGenerationRecord(
            string containerId,
            ulong seed,
            OutbreakStage stage,
            int wealthTier,
            string tableId,
            int tableVersion)
        {
            ContainerId = containerId ?? string.Empty;
            Seed = seed;
            Stage = stage;
            WealthTier = wealthTier;
            TableId = tableId ?? string.Empty;
            TableVersion = tableVersion;
            Generated = true;
        }

        public string ContainerId { get; }
        public ulong Seed { get; }
        public OutbreakStage Stage { get; }
        public int WealthTier { get; }
        public string TableId { get; }
        public int TableVersion { get; }
        public bool Generated { get; }
    }
}
