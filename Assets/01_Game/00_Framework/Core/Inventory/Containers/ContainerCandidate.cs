namespace Zombera.Inventory
{
    public readonly struct ContainerCandidate
    {
        public ContainerCandidate(
            IItemStore store,
            string containerId,
            ContainerKind kind,
            ItemOwner owner,
            float distanceM)
        {
            Store = store;
            ContainerId = containerId ?? string.Empty;
            Kind = kind;
            Owner = owner;
            DistanceM = distanceM;
        }

        public IItemStore Store { get; }
        public string ContainerId { get; }
        public ContainerKind Kind { get; }
        public ItemOwner Owner { get; }
        public float DistanceM { get; }
    }
}
