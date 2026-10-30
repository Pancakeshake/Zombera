namespace Zombera.Inventory
{
    public interface IStoreCapacity
    {
        bool CanAccept(ItemDef def, int quantity, int currentQuantity, out string reason);
        float UsedWeightKg { get; }
        float UsedVolumeL { get; }
    }
}
