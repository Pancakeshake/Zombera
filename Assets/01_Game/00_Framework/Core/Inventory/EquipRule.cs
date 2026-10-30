namespace Zombera.Inventory
{
    public readonly struct EquipRule
    {
        public EquipRule(string recipeA, string recipeB, string why)
        {
            RecipeA = recipeA ?? string.Empty;
            RecipeB = recipeB ?? string.Empty;
            Why = why ?? string.Empty;
        }

        public string RecipeA { get; }
        public string RecipeB { get; }
        public string Why { get; }
    }
}
