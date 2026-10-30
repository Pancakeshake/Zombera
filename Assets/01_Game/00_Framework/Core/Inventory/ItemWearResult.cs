namespace Zombera.Inventory
{
    public readonly struct ItemWearResult
    {
        internal ItemWearResult(bool applied, bool broke, float condition)
        {
            Applied = applied;
            Broke = broke;
            Condition = condition;
        }

        public bool Applied { get; }
        public bool Broke { get; }
        public float Condition { get; }
    }
}
