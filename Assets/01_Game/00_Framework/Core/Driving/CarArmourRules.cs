// Smithing armour bundle: crash-damage reduction, fit time on the shared skill curve and the fit decision.
using Zombera.Characters;

namespace Zombera.Driving
{
    /// <summary>Whether a car can take another plate right now, and if so whether one is carried.</summary>
    public enum CarArmourDecision
    {
        AtMaximum = 0,
        NeedsPlate = 1,
        Allowed = 2
    }

    /// <summary>Immutable fit seconds and XP produced by a Smithing level.</summary>
    public readonly struct CarArmourFitOutcome
    {
        public readonly float Seconds;
        public readonly float Xp;

        public CarArmourFitOutcome(float seconds, float xp)
        {
            Seconds = seconds;
            Xp = xp;
        }
    }

    /// <summary>Pure armour resolution shared by the host and the stats UI; no allocation to read.</summary>
    public static class CarArmourRules
    {
        /// <summary>
        ///     Damage left after plates: each level removes its fraction, a level above the maximum counts as the
        ///     maximum, and the result never goes below zero.
        /// </summary>
        public static float Reduce(float damage, int armourLevel, DrivingTuning t)
        {
            if (damage <= 0f) return 0f;
            if (t == null) return damage;

            var level = armourLevel;
            if (level < 0) level = 0;
            if (level > t.ArmourMaxLevel) level = t.ArmourMaxLevel;

            var reduction = level * t.ArmourReductionPerLevel;
            if (reduction >= 1f) return 0f;

            var reduced = damage * (1f - reduction);
            return reduced > 0f ? reduced : 0f;
        }

        /// <summary>Fit effects for a Smithing level on the shared eased curve.</summary>
        public static CarArmourFitOutcome ResolveFit(int smithingLevel, DrivingTuning t)
        {
            var eased = SkillProgressionCurve.Eased(smithingLevel);
            var seconds = Lerp(t.ArmourFitSecondsAtMin, t.ArmourFitSecondsAtMax, eased);
            return new CarArmourFitOutcome(seconds, t.ArmourFitXp);
        }

        /// <summary>A full car is refused; a car below the maximum needs one plate carried to be allowed.</summary>
        public static CarArmourDecision DecideFit(int armourLevel, bool hasPlate, DrivingTuning t)
        {
            if (t == null) return CarArmourDecision.AtMaximum;
            if (armourLevel >= t.ArmourMaxLevel) return CarArmourDecision.AtMaximum;

            return hasPlate ? CarArmourDecision.Allowed : CarArmourDecision.NeedsPlate;
        }

        private static float Lerp(float from, float to, float t)
        {
            return from + ((to - from) * t);
        }
    }
}
