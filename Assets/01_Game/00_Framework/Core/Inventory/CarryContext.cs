namespace Zombera.Inventory
{
    public readonly struct CarryContext
    {
        public CarryContext(int strength, float backpackBonusKg, float usedKg)
        {
            Strength = strength;
            BackpackBonusKg = backpackBonusKg;
            UsedKg = usedKg;
        }

        public int Strength { get; }
        public float BackpackBonusKg { get; }
        public float UsedKg { get; }
    }
}
