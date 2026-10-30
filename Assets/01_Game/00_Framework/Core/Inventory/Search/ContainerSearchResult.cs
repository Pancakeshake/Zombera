namespace Zombera.Inventory
{
    public readonly struct ContainerSearchResult
    {
        public ContainerSearchResult(bool completed, bool cancelled, int itemCount, string summary)
        {
            Completed = completed;
            Cancelled = cancelled;
            ItemCount = itemCount;
            Summary = summary ?? string.Empty;
        }

        public bool Completed { get; }
        public bool Cancelled { get; }
        public int ItemCount { get; }
        public string Summary { get; }
    }
}
