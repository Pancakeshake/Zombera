namespace Zombera.Inventory
{
    public readonly struct TheftDecision
    {
        public TheftDecision(bool isTheft, long ownerKey, OwnerKind kind)
        {
            IsTheft = isTheft;
            OwnerKey = ownerKey;
            Kind = kind;
        }

        public bool IsTheft { get; }
        public long OwnerKey { get; }
        public OwnerKind Kind { get; }

        public static TheftDecision NotTheft
        {
            get { return new TheftDecision(false, 0L, OwnerKind.None); }
        }
    }
}
