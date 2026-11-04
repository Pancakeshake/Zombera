// Mechanics-skill repair bundle: time and restored fraction on the shared front-loaded skill curve.
using Zombera.Characters;

namespace Zombera.Driving
{
    /// <summary>Whether a car can be repaired right now, and if so whether a repair kit is required.</summary>
    public enum CarRepairDecision
    {
        NotNeeded = 0,
        NeedsKit = 1,
        Allowed = 2
    }

    /// <summary>Immutable repair seconds, health restored and XP produced by a Mechanics level.</summary>
    public readonly struct CarRepairOutcome
    {
        public readonly float Seconds;
        public readonly float Restored;
        public readonly float Xp;

        public CarRepairOutcome(float seconds, float restored, float xp)
        {
            Seconds = seconds;
            Restored = restored;
            Xp = xp;
        }
    }

    /// <summary>Pure repair resolution shared by the host and the stats UI; no allocation to read.</summary>
    public static class CarRepairRules
    {
        /// <summary>
        ///     Repair effects for a Mechanics level on the shared eased curve. <paramref name="restored" /> is the
        ///     absolute health added: the level's fraction of max health, never past full health.
        /// </summary>
        public static CarRepairOutcome Resolve(int mechanicsLevel, float health, float maxHealth, DrivingTuning t)
        {
            var eased = SkillProgressionCurve.Eased(mechanicsLevel);
            var seconds = Lerp(t.RepairSecondsAtMin, t.RepairSecondsAtMax, eased);
            var fraction = Lerp(t.RepairFractionAtMin, t.RepairFractionAtMax, eased);
            return new CarRepairOutcome(seconds, RestoredAmount(health, maxHealth, fraction), t.RepairXp);
        }

        /// <summary>Full health never needs a kit; a damaged car is allowed only when one is carried.</summary>
        public static CarRepairDecision Decide(float health, float maxHealth, bool hasKit)
        {
            if (maxHealth <= 0f || health >= maxHealth) return CarRepairDecision.NotNeeded;

            return hasKit ? CarRepairDecision.Allowed : CarRepairDecision.NeedsKit;
        }

        private static float RestoredAmount(float health, float maxHealth, float fraction)
        {
            if (maxHealth <= 0f || fraction <= 0f) return 0f;

            var current = health > 0f ? health : 0f;
            var missing = maxHealth - current;
            if (missing <= 0f) return 0f;

            var amount = fraction * maxHealth;
            return amount < missing ? amount : missing;
        }

        private static float Lerp(float from, float to, float t)
        {
            return from + ((to - from) * t);
        }
    }
}
