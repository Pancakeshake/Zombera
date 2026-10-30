// Takedown rules: gate order, the skill/perception contest, one RNG draw and the consequences.
using System;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Perception
{
    public static class TakedownRules
    {
        /// <summary>Pure query: allowed/refused, why, and the success chance when allowed.</summary>
        public static TakedownOpportunity Evaluate(in TakedownContext c, PerceptionTuning t)
        {
            TakedownBlockReason block = BlockReason(in c, t);
            var opportunity = new TakedownOpportunity { BlockReason = block, Allowed = block == TakedownBlockReason.None };
            if (!opportunity.Allowed) return opportunity;
            opportunity.Success01 = SuccessChance(in c, t);
            return opportunity;
        }

        /// <summary>Exactly one RNG draw when allowed; none at all when refused.</summary>
        public static TakedownOutcome Resolve(in TakedownContext c, IRandomSource rng, PerceptionTuning t)
        {
            TakedownOpportunity opportunity = Evaluate(in c, t);
            if (!opportunity.Allowed)
            {
                return new TakedownOutcome { Allowed = false, Mode = c.Mode };
            }

            bool success = rng.NextFloat01() < opportunity.Success01;
            return new TakedownOutcome
            {
                Allowed = true,
                Success = success,
                Mode = c.Mode,
                NoiseRadius = success ? SuccessNoiseRadius(c.Weapon, t) : t.TakedownFailNoise,
                ShoutRadius = success ? 0f : FailShoutRadius(c.TargetType, t),
                ActWindowSeconds = ActWindowSeconds(in c, t),
                Xp = success ? t.TakedownXpSuccess : t.TakedownXpFail,
                TargetAlerted = !success,
                StandingDelta = StandingDelta(in c, t)
            };
        }

        /// <summary>True when the attacker sits inside the target's rear ±RearHalfAngle cone.</summary>
        public static bool IsBehind(in TakedownContext c, PerceptionTuning t)
        {
            PVec2 forward = PVec2.FromYawDegrees(c.TargetFacingYaw);
            float angle = PVec2.SignedAngleDegrees(forward, c.AttackerPos - c.TargetPos);
            return MathF.Abs(angle) >= 180f - t.TakedownRearHalfAngle;
        }

        private static TakedownBlockReason BlockReason(in TakedownContext c, PerceptionTuning t)
        {
            if (c.AttackerPosture == PerceptionPosture.Upright) return TakedownBlockReason.NotInStealthPosture;
            if (c.TargetDowned) return TakedownBlockReason.TargetDowned;
            if (PVec2.Distance(c.AttackerPos, c.TargetPos) > c.WeaponReach) return TakedownBlockReason.OutOfReach;
            if (!IsBehind(in c, t)) return TakedownBlockReason.NotBehind;
            if (c.TargetAwareness >= AwarenessState.Searching) return TakedownBlockReason.TargetAware;
            if (c.Mode == TakedownMode.Knockout && IsZombie(c.TargetType)) return TakedownBlockReason.NoKnockoutOnZombie;
            if (!WeaponMatchesMode(c.Mode, c.Weapon)) return TakedownBlockReason.NoWeaponForMode;
            return TakedownBlockReason.None;
        }

        /// <summary>
        ///     Improvised matches NEITHER mode: Melee gives it no takedown technique, so both modes refuse it
        ///     with <see cref="TakedownBlockReason.NoWeaponForMode" /> before any chance is computed.
        /// </summary>
        private static bool WeaponMatchesMode(TakedownMode mode, TakedownWeaponClass weapon)
        {
            if (mode == TakedownMode.Assassinate) return weapon == TakedownWeaponClass.Blade;
            return weapon == TakedownWeaponClass.Blunt || weapon == TakedownWeaponClass.Unarmed;
        }

        /// <summary>Takedown success bonus from takedown skill, in [0, TakedownSkillWeight].</summary>
        public static float SkillBonus(int takedownLevel, PerceptionTuning t)
        {
            return t.TakedownSkillWeight * SkillProgressionCurve.Eased(takedownLevel);
        }

        private static float SuccessChance(in TakedownContext c, PerceptionTuning t)
        {
            float perceptionSkill = IsZombie(c.TargetType) ? 0f : SkillProgressionCurve.Eased(c.TargetPerceptionLevel);
            float chance = t.TakedownBase
                + SkillBonus(c.TakedownLevel, t)
                - t.TakedownPerceptionWeight * perceptionSkill
                + t.TakedownDarknessWeight * (1f - PerceptionMath.Clamp01(c.Light01))
                - AwarenessPenalty(c.TargetAwareness, t)
                - TypePenalty(c.TargetType, t)
                + WeaponBonus(c.Weapon, t);
            return PerceptionMath.Clamp01(chance);
        }

        private static float AwarenessPenalty(AwarenessState state, PerceptionTuning t) =>
            state == AwarenessState.Suspicious ? t.TakedownSuspiciousPenalty : 0f;

        private static float TypePenalty(TakedownTargetType type, PerceptionTuning t)
        {
            switch (type)
            {
                case TakedownTargetType.ArmedGuard: return t.TakedownArmedGuardPenalty;
                case TakedownTargetType.HeavyZombie: return t.TakedownHeavyZombiePenalty;
                default: return 0f;
            }
        }

        private static float WeaponBonus(TakedownWeaponClass weapon, PerceptionTuning t)
        {
            switch (weapon)
            {
                case TakedownWeaponClass.Blade: return t.TakedownBladeBonus;
                case TakedownWeaponClass.Blunt: return t.TakedownBluntBonus;
                // Improvised has no technique (see WeaponMatchesMode) and carries the same 0 bonus as Unarmed.
                case TakedownWeaponClass.Improvised: return 0f;
                default: return 0f;
            }
        }

        private static float SuccessNoiseRadius(TakedownWeaponClass weapon, PerceptionTuning t)
        {
            switch (weapon)
            {
                case TakedownWeaponClass.Blade: return t.TakedownSuccessNoiseBlade;
                case TakedownWeaponClass.Blunt: return t.TakedownSuccessNoiseBlunt;
                // Improvised never reaches here (refused in both modes); its noise matches Unarmed.
                case TakedownWeaponClass.Improvised: return t.TakedownSuccessNoiseUnarmed;
                default: return t.TakedownSuccessNoiseUnarmed;
            }
        }

        private static float ActWindowSeconds(in TakedownContext c, PerceptionTuning t) =>
            c.Mode == TakedownMode.Knockout && c.Weapon == TakedownWeaponClass.Unarmed
                ? t.TakedownChokeActWindowSeconds
                : 0f;

        private static float FailShoutRadius(TakedownTargetType type, PerceptionTuning t) =>
            IsZombie(type) ? t.TakedownFailShoutZombie : t.TakedownFailShoutHuman;

        private static bool IsZombie(TakedownTargetType type) =>
            type == TakedownTargetType.Zombie || type == TakedownTargetType.HeavyZombie;

        private static int StandingDelta(in TakedownContext c, PerceptionTuning t)
        {
            if (c.TargetHostile) return 0;
            if (c.TargetType != TakedownTargetType.Civilian && c.TargetType != TakedownTargetType.ArmedGuard) return 0;
            return c.Mode == TakedownMode.Assassinate ? t.TakedownStandingAssassinate : t.TakedownStandingKnockout;
        }
    }
}
