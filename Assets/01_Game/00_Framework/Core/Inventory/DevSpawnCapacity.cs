namespace Zombera.Inventory
{
    /// <summary>Carry limit for the dev spawn loadout: fits it all and stays clear of the heavy-carry ratio.</summary>
    public static class DevSpawnCapacity
    {
        public const float MaxCarryRatio = 0.5f;

        public static float RequiredKg(float usedKg, float neededKg, float minimumKg)
        {
            var totalKg = (usedKg > 0f ? usedKg : 0f) + (neededKg > 0f ? neededKg : 0f);
            var requiredKg = totalKg / MaxCarryRatio;
            return requiredKg > minimumKg ? requiredKg : minimumKg;
        }
    }
}
