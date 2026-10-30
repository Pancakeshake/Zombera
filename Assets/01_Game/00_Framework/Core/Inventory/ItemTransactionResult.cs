namespace Zombera.Inventory
{
    public enum ItemTransactionResult : byte
    {
        Ok = 0,
        InsufficientSource = 1,
        TargetFull = 2,
        Reserved = 3,
        InvalidLine = 4
    }
}
