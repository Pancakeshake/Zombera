// W(c): value units per dollar as the local city collapses. Floor 0.05, never zero.
namespace Zombera.Economy
{
    public static class CashWorth
    {
        public static double Smoothstep(double edge0, double edge1, double x)
        {
            var t = Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3.0 - 2.0 * t);
        }

        public static double W(double collapse01)
        {
            var tuning = EconomyTuning.Default;
            var smoothed = Smoothstep(tuning.CashSmoothstepLow, tuning.CashSmoothstepHigh, collapse01);
            var worth = 1.0 - tuning.CashDevaluation * smoothed;
            return worth < tuning.CashFloor ? tuning.CashFloor : worth;
        }

        public static bool AcceptsCash(double collapse01)
        {
            return W(collapse01) >= EconomyTuning.Default.CashAcceptThreshold;
        }

        private static double Clamp01(double value)
        {
            if (value < 0.0)
            {
                return 0.0;
            }

            return value > 1.0 ? 1.0 : value;
        }
    }
}
