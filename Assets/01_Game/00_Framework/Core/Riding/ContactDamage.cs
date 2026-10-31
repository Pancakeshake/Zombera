// Contact damage split: the horse absorbs its share and the rider carries the exposed remainder.
namespace Zombera.Riding
{
    /// <summary>Pure contact-damage split; no allocation and no UnityEngine.</summary>
    public static class ContactDamage
    {
        /// <summary>
        ///     Splits <paramref name="total" /> by <see cref="HorseTuning.ContactHorseShare" />; the rider is
        ///     exposed to the rest. Non-positive totals deal nothing.
        /// </summary>
        public static void Split(float total, HorseTuning tuning, out float horse, out float rider)
        {
            if (tuning == null || total <= 0f)
            {
                horse = 0f;
                rider = 0f;
                return;
            }

            var share = Clamp01(tuning.ContactHorseShare);
            horse = total * share;
            rider = total - horse;
        }

        /// <summary>A dead horse sends nothing to either body: both shares are zero.</summary>
        public static void Split(
            float total,
            HorseTuning tuning,
            in HorseHealth health,
            out float horse,
            out float rider)
        {
            if (health.IsDead)
            {
                horse = 0f;
                rider = 0f;
                return;
            }

            Split(total, tuning, out horse, out rider);
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }
    }
}
