// Structure definition ids the Base Building adapter maps onto the farm world.
namespace Zombera.Farming
{
    public static class FarmStructureDefs
    {
        public const string FarmPlot = "farm_plot";
        public const string RainBarrel = "rain_barrel";
        public const string RainTank = "rain_tank";
        public const string Generator = "generator";

        public static bool IsKnown(string defId)
        {
            return defId == FarmPlot ||
                   defId == RainBarrel ||
                   defId == RainTank ||
                   defId == Generator;
        }
    }
}
