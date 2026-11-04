// Deterministic world water shut-off day and the off/sputtering predicates; pure and seed-stable.
namespace Zombera.Needs
{
    public static class ShutoffRules
    {
        public const int MinDay = 10;
        public const int MaxDay = 30;

        public static int DayFor(int worldSeed)
        {
            var span = (uint)(MaxDay - MinDay + 1);
            return MinDay + (int)(Mix((uint)worldSeed) % span);
        }

        public static bool IsOff(int day, int shutoffDay)
        {
            return day >= shutoffDay;
        }

        public static bool IsSputtering(int day, int shutoffDay)
        {
            return day == shutoffDay - 1;
        }

        // Integer mix (not string.GetHashCode): the day must not move between processes or runtimes.
        private static uint Mix(uint value)
        {
            var x = value;
            x ^= x >> 16;
            x *= 0x7FEB352DU;
            x ^= x >> 15;
            x *= 0x846CA68BU;
            x ^= x >> 16;
            return x;
        }
    }
}
