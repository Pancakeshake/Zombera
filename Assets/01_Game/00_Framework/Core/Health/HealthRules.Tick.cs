// Tick: blood loss, clotting, stun and wound recovery, cripple restore, wake gate.
namespace Zombera.Health
{
    public static partial class HealthRules
    {
        public static TickOutcome Tick(VitalsState s, float dtSeconds, float dtGameHours)
        {
            var outcome = new TickOutcome();
            if (s.IsDead) return outcome;

            float dt = dtSeconds > 0f ? dtSeconds : 0f;
            float hours = dtGameHours > 0f ? dtGameHours : 0f;

            s.BloodLost += s.BleedRate * dt;
            float halfLife = HealthMath.Lerp(HealthTuning.ClotHalfLifeL1,
                HealthTuning.ClotHalfLifeL100, s.Con01);
            s.BleedRate *= HealthMath.Exp2(-dt / halfLife);
            if (s.BleedRate < HealthTuning.BleedStopThreshold) s.BleedRate = 0f;

            if (s.Blood <= BleedOutLine(s))
            {
                s.IsDead = true;
                s.DeathCause = DeathCause.BleedOut;
                outcome.Died = true;
                outcome.DeathCause = DeathCause.BleedOut;
                return outcome;
            }

            RecoverStun(s, dt);
            if (s.IsOut && s.BleedRate <= 0f) RecoverOutVitals(s, dt);
            if (s.BleedRate <= 0f) RecoverWoundsAndBlood(s, hours);
            RestoreCrippledLimbs(s, ref outcome);

            if (!s.IsOut && (VitalDown(s) || s.Blood <= HealthTuning.KnockoutBlood))
            {
                KnockoutCause cause = KnockoutCause.Trauma;
                if (s.PartHp(BodyPart.Head) > 0f && s.PartHp(BodyPart.Torso) > 0f)
                    cause = KnockoutCause.BloodLoss;
                StartKnockout(s, cause);
                outcome.KnockedOut = true;
            }

            if (s.IsOut) TickOut(s, dt, ref outcome);
            else TickConscious(s, dt);
            return outcome;
        }

        private static void RecoverStun(VitalsState s, float dt)
        {
            float rate = HealthMath.Lerp(HealthTuning.StunRecoverL1,
                HealthTuning.StunRecoverL100, s.Con01);
            for (int i = 0; i < BodyPartTable.Count; i++)
            {
                s.Stun[i] -= rate * dt;
                if (s.Stun[i] < 0f) s.Stun[i] = 0f;
            }
        }

        private static void RecoverOutVitals(VitalsState s, float dt)
        {
            float rate = HealthMath.Lerp(HealthTuning.OutHealL1,
                HealthTuning.OutHealL100, s.Con01) * dt;
            ReduceWound(s, BodyPart.Head, rate);
            ReduceWound(s, BodyPart.Torso, rate);
        }

        private static void RecoverWoundsAndBlood(VitalsState s, float hours)
        {
            for (int i = 0; i < BodyPartTable.Count; i++)
            {
                if (s.IsOut && (i == (int)BodyPart.Head || i == (int)BodyPart.Torso)) continue;
                BodyPart part = (BodyPart)i;
                float rate = HealthMath.Lerp(HealthTuning.WoundHealL1,
                    HealthTuning.WoundHealL100, s.Con01) * s.PartMax(part) * hours;
                ReduceWound(s, part, rate);
            }
            s.BloodLost -= HealthTuning.BloodRegenPerHour * hours;
            if (s.BloodLost < 0f) s.BloodLost = 0f;
        }

        private static void ReduceWound(VitalsState s, BodyPart part, float amount)
        {
            int index = (int)part;
            s.Wound[index] -= amount;
            if (s.Wound[index] < 0f) s.Wound[index] = 0f;
        }

        private static void RestoreCrippledLimbs(VitalsState s, ref TickOutcome outcome)
        {
            for (int i = (int)BodyPart.LeftArm; i <= (int)BodyPart.RightLeg; i++)
            {
                int bit = 1 << i;
                if ((s.CrippledMask & bit) == 0) continue;
                BodyPart part = (BodyPart)i;
                if (s.PartHp(part) < HealthTuning.CrippledRestoreFraction * s.PartMax(part))
                    continue;
                s.CrippledMask &= ~bit;
                s.SplintedMask &= ~bit;
                outcome.RestoredMask |= bit;
            }
        }

        private static bool VitalDown(VitalsState s)
        {
            return s.PartHp(BodyPart.Head) <= 0f || s.PartHp(BodyPart.Torso) <= 0f;
        }

        private static void TickOut(VitalsState s, float dt, ref TickOutcome outcome)
        {
            s.OutElapsed += dt;
            if (s.WakeHeldExternally) return;
            if (!WakeRules.CanWake(s)) return;
            outcome.WantsSelfTreatment = CompleteWake(s);
            outcome.Woke = true;
        }

        /// <summary>Commits the wake; returns whether the unit wants self-treatment.</summary>
        public static bool CompleteWake(VitalsState s)
        {
            s.IsOut = false;
            s.GroggyLeft = HealthTuning.GroggySeconds;
            s.SecondsSinceWake = 0f;
            s.WakeHeldExternally = false;
            return s.BleedRate > 0f;
        }

        private static void TickConscious(VitalsState s, float dt)
        {
            s.GroggyLeft -= dt;
            if (s.GroggyLeft < 0f) s.GroggyLeft = 0f;
            s.SecondsSinceWake += dt;
            if (s.SecondsSinceWake > HealthTuning.SecondsSinceWakeCap)
                s.SecondsSinceWake = HealthTuning.SecondsSinceWakeCap;
        }
    }
}
