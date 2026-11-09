// Immutable power tuning: how far a pole relays and how many pole hops a live chain may span.
namespace Zombera.Power
{
    public sealed class PowerTuning
    {
        public PowerTuning(double poleRangeMeters, int maxPoleHops)
        {
            PoleRangeMeters = poleRangeMeters;
            MaxPoleHops = maxPoleHops;
        }

        public static PowerTuning Default { get; } = new PowerTuning(12.0, 4);

        public double PoleRangeMeters { get; }

        public int MaxPoleHops { get; }
    }
}
