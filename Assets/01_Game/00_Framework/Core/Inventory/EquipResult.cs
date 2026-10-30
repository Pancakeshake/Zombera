namespace Zombera.Inventory
{
    public enum EquipResult : byte
    {
        Ok = 0,
        NoSuchSlot = 1,
        SlotBusy = 2,
        DeniedByRule = 3,
        BagRejected = 4,
        WrongSlotHint = 5,
        NotInBag = 6
    }
}
