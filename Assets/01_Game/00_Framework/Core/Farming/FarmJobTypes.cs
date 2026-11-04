// Job type ids for farm and water work; the string ids are the contract with the poster and the board.
namespace Zombera.Farming
{
    public static class FarmJobTypes
    {
        public const string Plant = "plant";
        public const string Water = "water";
        public const string Harvest = "harvest";
        public const string Butcher = "butcher";
        public const string FetchWater = "fetch_water";

        public static bool IsKnown(string typeId)
        {
            return typeId == Plant ||
                   typeId == Water ||
                   typeId == Harvest ||
                   typeId == Butcher ||
                   typeId == FetchWater;
        }
    }
}
