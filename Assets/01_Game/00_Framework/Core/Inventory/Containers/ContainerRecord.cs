namespace Zombera.Inventory
{
    public readonly struct ContainerRecord
    {
        public ContainerRecord(
            string containerId,
            ContainerKind kind,
            ItemOwner owner,
            in WorldPoint position,
            int baseId,
            IItemStore store,
            string roomType,
            string roomRole,
            string archetypeKey,
            uint worldSeed)
        {
            ContainerId = containerId ?? string.Empty;
            Kind = kind;
            Owner = owner;
            Position = position;
            BaseId = baseId;
            Store = store;
            RoomType = roomType ?? string.Empty;
            RoomRole = roomRole ?? string.Empty;
            ArchetypeKey = archetypeKey ?? string.Empty;
            WorldSeed = worldSeed;
        }

        public string ContainerId { get; }
        public ContainerKind Kind { get; }
        public ItemOwner Owner { get; }
        public WorldPoint Position { get; }
        public int BaseId { get; }
        public IItemStore Store { get; }
        public string RoomType { get; }
        public string RoomRole { get; }
        public string ArchetypeKey { get; }
        public uint WorldSeed { get; }

        public ContainerGenerationRecord Generation
        {
            get
            {
                var container = Store as ItemContainer;
                return container == null ? null : container.Generation;
            }
        }

        public bool Touched
        {
            get
            {
                var container = Store as ItemContainer;
                return container != null ? container.Touched : Generation != null;
            }
        }
    }
}
