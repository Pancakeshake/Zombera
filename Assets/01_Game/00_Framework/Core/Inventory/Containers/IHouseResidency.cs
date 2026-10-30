namespace Zombera.Inventory
{
    public interface IHouseResidency
    {
        int CopyResidentsByStableKey(string stableKey, int[] buffer);
        bool TryGetPersonAlive(int personId, out bool aliveHuman);
        bool TryGetHouseWealth(string stableKey, out int tier0to3);
    }
}
