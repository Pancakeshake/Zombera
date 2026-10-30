namespace Zombera.Inventory
{
    public enum ContainerRegistryChangeKind
    {
        Registered = 0,
        Unregistered = 1,
        Destroyed = 2
    }

    /// <summary>One registry mutation, raised after the registry state has already changed.</summary>
    public readonly struct ContainerRegistryChange
    {
        public ContainerRegistryChange(ContainerRegistryChangeKind kind, string containerId)
        {
            Kind = kind;
            ContainerId = containerId ?? string.Empty;
        }

        public ContainerRegistryChangeKind Kind { get; }
        public string ContainerId { get; }
    }
}
