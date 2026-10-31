// S(type, c) = 1 + k*c, and the base unit value V = economyValue * S.
using Zombera.Inventory;

namespace Zombera.Economy
{
    public static class ScarcityModel
    {
        public static double Coefficient(ItemCategory category)
        {
            var tuning = EconomyTuning.Default;
            switch (category)
            {
                case ItemCategory.Food:
                    return tuning.FoodScarcity;
                case ItemCategory.Vitamin:
                    return tuning.VitaminScarcity;
                case ItemCategory.Medical:
                    return tuning.MedicalScarcity;
                case ItemCategory.Ammo:
                    return tuning.AmmoScarcity;
                case ItemCategory.Weapon:
                    return tuning.WeaponScarcity;
                case ItemCategory.Material:
                    return tuning.MaterialScarcity;
                default:
                    return tuning.GenericScarcity;
            }
        }

        public static double S(ItemCategory category, double collapse01)
        {
            return 1.0 + Coefficient(category) * collapse01;
        }

        public static double UnitValue(double economyValue, ItemCategory category, double collapse01)
        {
            return economyValue * S(category, collapse01);
        }
    }
}
