// Crash rules: what counts as a crash, the throw chance and the speed-scaled horse and rider damage.
using Zombera.Core;

namespace Zombera.Riding
{
    /// <summary>Pure crash classification, thrown-rider chance and damage; no allocation and no UnityEngine.</summary>
    public static class HorseCrash
    {
        /// <summary>
        ///     True only for a world obstacle, a terrain tree or a building at or above the crash minimum speed.
        ///     Water, slope and no-ground stop the horse but are never crashes.
        /// </summary>
        public static bool IsCrash(BlockReason reason, float speed, HorseTuning tuning)
        {
            if (tuning == null || speed < tuning.CrashMinimumSpeed) return false;

            return reason == BlockReason.Obstacle
                   || reason == BlockReason.Tree
                   || reason == BlockReason.Building;
        }

        /// <summary>
        ///     Horse damage for a crash at <paramref name="speed" />: the gallop value scaled by the speed ratio.
        ///     A null tuning or a non-positive gallop speed deals nothing.
        /// </summary>
        public static float HorseDamage(float speed, float gallopTopSpeed, HorseTuning tuning)
        {
            if (tuning == null) return 0f;

            return tuning.CrashHorseDamageAtGallop * SpeedRatio(speed, gallopTopSpeed);
        }

        /// <summary>
        ///     Rider damage when thrown at <paramref name="speed" />: the gallop value scaled by the speed ratio.
        ///     A null tuning or a non-positive gallop speed deals nothing.
        /// </summary>
        public static float RiderDamage(float speed, float gallopTopSpeed, HorseTuning tuning)
        {
            if (tuning == null) return 0f;

            return tuning.CrashRiderDamageWhenThrown * SpeedRatio(speed, gallopTopSpeed);
        }

        private static float SpeedRatio(float speed, float gallopTopSpeed)
        {
            if (speed <= 0f) return 0f;
            if (gallopTopSpeed <= 0f) return 1f;

            var ratio = speed / gallopTopSpeed;
            if (ratio > 1f) return 1f;
            return ratio;
        }
        /// <summary>
        ///     Zero below <see cref="HorseTuning.CrashMinimumSpeed" />, the skill's gallop chance at or above
        ///     the gallop top speed, and linear in speed between the two.
        /// </summary>
        public static float ThrownChance(
            float speed,
            float gallopTopSpeed,
            in RidingSkillEffects effects,
            HorseTuning tuning)
        {
            if (tuning == null || speed < tuning.CrashMinimumSpeed)
            {
                return 0f;
            }

            var minimum = tuning.CrashMinimumSpeed;
            if (gallopTopSpeed <= minimum || speed >= gallopTopSpeed)
            {
                return effects.ThrownChanceAtGallop;
            }

            var t = (speed - minimum) / (gallopTopSpeed - minimum);
            return effects.ThrownChanceAtGallop * t;
        }

        /// <summary>Rolls once against <see cref="ThrownChance" />; a null source never throws.</summary>
        public static bool RollThrown(
            float speed,
            float gallopTopSpeed,
            in RidingSkillEffects effects,
            HorseTuning tuning,
            IRandomSource random)
        {
            if (random == null)
            {
                return false;
            }

            return random.NextFloat01() < ThrownChance(speed, gallopTopSpeed, in effects, tuning);
        }
    }
}
