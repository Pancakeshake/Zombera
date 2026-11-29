// Government escalation ladder (docs/wanted-government-response.md §4, §7, §8): police, then the Army
// quick reaction force, then a Special Ops manhunt. Pure and allocation-free; every tier includes the ones below.
namespace Zombera.Wanted.Host
{
    public enum GovernmentTier
    {
        None = 0,
        Police = 1,
        ArmyQrf = 2,
        SpecOps = 3
    }

    public struct EscalationInput
    {
        public int Stars;
        public float SecondsAtQrfStars;
        public bool OfficerKilledInCase;
        public long Bounty;
        public float ArmySiteMeters;
        public bool SeniorGovernmentKilled;
    }

    public static class GovernmentEscalationRule
    {
        public const int QrfStars = 4;
        public const float QrfHoldSeconds = 90f;
        public const long QrfBounty = 50000;
        public const long SpecOpsBounty = 200000;
        public const long MostWantedBounty = 1000000;
        public const float QrfRangeMeters = 4000f;
        public const float MostWantedQrfRangeMeters = 8000f;

        private static readonly long[] EscapeBountyByStar = { 0, 500, 1500, 4000, 8000, 15000 };

        public static GovernmentTier TierFor(in EscalationInput input)
        {
            if (input.Bounty >= SpecOpsBounty || input.SeniorGovernmentKilled)
            {
                return GovernmentTier.SpecOps;
            }

            if (StarsCallQrf(input) || BountyCallsQrf(input))
            {
                return GovernmentTier.ArmyQrf;
            }

            return input.Stars > 0 || input.Bounty > 0 ? GovernmentTier.Police : GovernmentTier.None;
        }

        /// <summary>Bounty added when a case ends in Cooldown without arrest, fine or bribe (§4 table).</summary>
        public static long EscapeBounty(int peakStars)
        {
            int index = peakStars < 0 ? 0 : peakStars >= EscapeBountyByStar.Length ? EscapeBountyByStar.Length - 1 : peakStars;
            return EscapeBountyByStar[index];
        }

        public static long AddBounty(long bounty, long amount)
        {
            long sum = bounty + amount;
            return sum > MostWantedBounty ? MostWantedBounty : sum;
        }

        private static bool StarsCallQrf(in EscalationInput input)
        {
            if (input.Stars <= 0)
            {
                return false;
            }

            return input.OfficerKilledInCase || (input.Stars >= QrfStars && input.SecondsAtQrfStars >= QrfHoldSeconds);
        }

        private static bool BountyCallsQrf(in EscalationInput input)
        {
            float range = input.Bounty >= MostWantedBounty ? MostWantedQrfRangeMeters : QrfRangeMeters;
            return input.Bounty >= QrfBounty && input.ArmySiteMeters <= range;
        }
    }
}
