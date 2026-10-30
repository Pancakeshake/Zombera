// Pure heat/star conversions; heat is the only ledger, stars are always derived from it.
namespace Zombera.Wanted
{
    public static class StarThresholds
    {
        public static int StarsFor(int heat, WantedTuning tuning)
        {
            if (tuning == null || tuning.StarThresholds == null) return 0;
            int clamped = ClampHeat(heat, tuning);
            for (int stars = tuning.StarThresholds.Length - 1; stars >= 1; stars--)
            {
                if (clamped >= tuning.StarThresholds[stars]) return stars;
            }
            return 0;
        }

        public static int ThresholdFor(int stars, WantedTuning tuning)
        {
            if (tuning == null || tuning.StarThresholds == null || tuning.StarThresholds.Length == 0) return 0;
            int index = stars < 0 ? 0 : stars;
            if (index >= tuning.StarThresholds.Length) index = tuning.StarThresholds.Length - 1;
            return tuning.StarThresholds[index];
        }

        public static int ClampHeat(int heat, WantedTuning tuning)
        {
            if (tuning == null) return heat < 0 ? 0 : heat;
            if (heat < 0) return 0;
            return heat > tuning.HeatCap ? tuning.HeatCap : heat;
        }
    }
}
