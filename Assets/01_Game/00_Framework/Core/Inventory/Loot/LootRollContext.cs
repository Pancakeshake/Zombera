namespace Zombera.Inventory
{
    public readonly struct LootRollContext
    {
        public LootRollContext(
            string containerId,
            ContainerKind kind,
            string roomType,
            string role,
            string archetypeKey,
            OutbreakStage stage,
            int wealthTier,
            uint worldSeed)
        {
            ContainerId = containerId ?? string.Empty;
            Kind = kind;
            RoomType = roomType ?? string.Empty;
            Role = role ?? string.Empty;
            ArchetypeKey = archetypeKey ?? string.Empty;
            Stage = stage;
            WealthTier = wealthTier < 0 ? 0 : (wealthTier > 3 ? 3 : wealthTier);
            WorldSeed = worldSeed;
        }

        public string ContainerId { get; }
        public ContainerKind Kind { get; }
        public string RoomType { get; }
        public string Role { get; }
        public string ArchetypeKey { get; }
        public OutbreakStage Stage { get; }
        public int WealthTier { get; }
        public uint WorldSeed { get; }
    }
}
