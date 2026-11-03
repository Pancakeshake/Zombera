// Shared deterministic helpers for the health tests.
using Zombera.Health;

namespace Zombera.Tests.Health
{
    internal static class TestHelp
    {
        public const float Tol = 1e-4f;

        public static VitalsState Vitals(float con01 = 0f, float maxHp = 100f)
        {
            return new VitalsState(maxHp, con01);
        }

        public static HitInput Hit(float damage, WoundKind kind, BodyPart part,
            CombatIntent intent = CombatIntent.Default, float skill01 = 0f,
            float bleedMultiplier = 1f, bool forceCrit = false)
        {
            return new HitInput
            {
                Damage = damage,
                Kind = kind,
                Part = part,
                Style = HitStyle.Thrust,
                AttackerSkill01 = skill01,
                Intent = intent,
                BleedMultiplier = bleedMultiplier,
                ForceCrit = forceCrit
            };
        }

        public static uint SeedWithFirstRollAbove(float threshold)
        {
            for (uint i = 1u; i < 1000000u; i++)
            {
                uint state = i;
                if (HealthRandom.Next01(ref state) > threshold) return i;
            }
            return 1u;
        }

        public static uint SeedWithFirstRollBelow(float threshold)
        {
            for (uint i = 1u; i < 1000000u; i++)
            {
                uint state = i;
                if (HealthRandom.Next01(ref state) < threshold) return i;
            }
            return 1u;
        }

        public static int GroupOf(BodyPart part)
        {
            if (part == BodyPart.Head) return 0;
            if (part == BodyPart.Torso) return 1;
            if (part == BodyPart.LeftArm || part == BodyPart.RightArm) return 2;
            return 3;
        }

        public static void ResetForReuse(VitalsState s)
        {
            for (int i = 0; i < BodyPartTable.Count; i++)
            {
                s.Wound[i] = 0f;
                s.Stun[i] = 0f;
            }
            s.BloodLost = 0f;
            s.BleedRate = 0f;
            s.CrippledMask = 0;
            s.SplintedMask = 0;
            s.IsOut = false;
            s.OutCause = KnockoutCause.Takedown;
            s.OutElapsed = 0f;
            s.OutMinSeconds = 0f;
            s.GroggyLeft = 0f;
            s.SecondsSinceWake = HealthTuning.InitialSecondsSinceWake;
            s.IsDead = false;
            s.DeathCause = DeathCause.None;
        }
    }
}
