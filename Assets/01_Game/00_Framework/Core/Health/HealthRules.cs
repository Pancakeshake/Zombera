// Health state classification helpers and the public health entry points.
namespace Zombera.Health
{
    public static partial class HealthRules
    {
        public static void ApplyTakedown(VitalsState s, float seconds)
        {
            s.IsOut = true;
            s.OutCause = KnockoutCause.Takedown;
            s.OutMinSeconds = seconds;
            s.OutElapsed = 0f;
            s.GroggyLeft = 0f;
        }

        public static float DeathFloor(VitalsState s, BodyPart vital)
        {
            float factor = 1f + HealthMath.Lerp(HealthTuning.DeathFloorL1,
                HealthTuning.DeathFloorL100, s.Con01);
            return s.PartMax(vital) * factor;
        }

        public static float BleedOutLine(VitalsState s)
        {
            return -HealthMath.Lerp(0f, HealthTuning.BleedOutReserve, s.Con01);
        }

        public static float SummaryHealth(VitalsState s)
        {
            if (s.IsDead) return 0f;
            float head = s.Part01(BodyPart.Head);
            float torso = s.Part01(BodyPart.Torso);
            return s.MaxHp * (head < torso ? head : torso);
        }

        public static float ZombieDamage(float damage, BodyPart part)
        {
            if (part == BodyPart.Head) return damage * HealthTuning.ZombieHeadMultiplier;
            return damage;
        }
    }

    public struct TickOutcome
    {
        public bool KnockedOut;
        public bool Woke;
        public bool WantsSelfTreatment;
        public bool Died;
        public DeathCause DeathCause;
        public int RestoredMask;
    }
}
