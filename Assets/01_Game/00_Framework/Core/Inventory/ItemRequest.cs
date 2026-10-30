namespace Zombera.Inventory
{
    public readonly struct ItemRequest
    {
        public ItemRequest(string defId, int quantity)
        {
            DefId = defId ?? string.Empty;
            Tag = string.Empty;
            Quantity = quantity;
            IsTag = false;
        }

        private ItemRequest(string defId, string tag, int quantity, bool isTag)
        {
            DefId = defId ?? string.Empty;
            Tag = tag ?? string.Empty;
            Quantity = quantity;
            IsTag = isTag;
        }

        public string DefId { get; }
        public string Tag { get; }
        public int Quantity { get; }
        public bool IsTag { get; }

        internal bool IsValid
        {
            get
            {
                if (Quantity <= 0)
                {
                    return false;
                }

                return IsTag ? Tag.Length > 0 : DefId.Length > 0;
            }
        }

        public static ItemRequest ByTag(string tag, int quantity)
        {
            return new ItemRequest(string.Empty, tag, quantity, true);
        }
    }
}
