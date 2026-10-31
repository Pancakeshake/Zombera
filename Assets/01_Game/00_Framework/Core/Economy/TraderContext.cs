// The live trade context for one NPC: who they are, how they feel, and how collapsed the city is.
namespace Zombera.Economy
{
    public readonly struct TraderContext
    {
        public readonly bool IsTrader;
        public readonly double BaseSpread;
        public readonly bool Greedy;
        public readonly double NpcNegotiation;
        public readonly double Trust;
        public readonly double Mood;
        public readonly double Collapse01;
        public readonly long OwnerKey;

        public TraderContext(
            bool isTrader,
            double baseSpread,
            bool greedy,
            double npcNegotiation,
            double trust,
            double mood,
            double collapse01,
            long ownerKey)
        {
            IsTrader = isTrader;
            BaseSpread = baseSpread;
            Greedy = greedy;
            NpcNegotiation = npcNegotiation;
            Trust = trust;
            Mood = mood;
            Collapse01 = collapse01;
            OwnerKey = ownerKey;
        }

        public static TraderContext Trader(double collapse01)
        {
            return new TraderContext(
                true,
                EconomyTuning.Default.TraderBaseSpread,
                false,
                1.0,
                0.0,
                0.0,
                collapse01,
                0);
        }

        public static TraderContext Civilian(double collapse01)
        {
            return new TraderContext(
                false,
                EconomyTuning.Default.CivilianBaseSpread,
                false,
                1.0,
                0.0,
                0.0,
                collapse01,
                0);
        }
    }
}
