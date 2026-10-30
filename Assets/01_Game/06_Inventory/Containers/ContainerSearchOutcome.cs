namespace Zombera.Inventory
{
    /// <summary>
    ///     What <see cref="InventoryWorld" /> hands to its completion listeners: the container that was
    ///     searched plus the core search result. A value type so raising it allocates nothing.
    /// </summary>
    public readonly struct ContainerSearchOutcome
    {
        public ContainerSearchOutcome(string containerId, ContainerSearchResult result)
        {
            ContainerId = containerId ?? string.Empty;
            Result = result;
        }

        public string ContainerId { get; }
        public ContainerSearchResult Result { get; }
    }
}
