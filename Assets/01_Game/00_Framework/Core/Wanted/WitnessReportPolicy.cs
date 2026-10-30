// Deterministic phone-vs-flee choice from a witness seed; no Random and no time source.
namespace Zombera.Wanted
{
    public enum ReportPath
    {
        Police = 0,
        Phone = 1,
        Flee = 2
    }

    public static class WitnessReportPolicy
    {
        public static ReportPath Choose(bool observerIsPolice, int observerSeed, float collapse01, WantedTuning tuning)
        {
            if (observerIsPolice) return ReportPath.Police;
            float share = tuning != null && collapse01 >= tuning.CollapsePhoneThreshold
                ? tuning.CollapsedPhoneShare
                : (tuning == null ? 0.6f : tuning.PhoneShare);
            return Hash01(observerSeed) < share ? ReportPath.Phone : ReportPath.Flee;
        }

        public static float Hash01(int seed)
        {
            uint x = (uint)seed + 0x9E3779B9u;
            x ^= x >> 16;
            x *= 0x7FEB352Du;
            x ^= x >> 15;
            x *= 0x846CA68Bu;
            x ^= x >> 16;
            return (x >> 8) * (1f / 16777216f);
        }
    }
}
