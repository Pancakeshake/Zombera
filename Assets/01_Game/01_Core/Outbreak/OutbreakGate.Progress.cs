#region

using UnityEngine;

#endregion

namespace Zombera.Systems
{
    // Continuous outbreak progress within the day. Split out of OutbreakGate.cs so the rule stays a pure
    // function of (day, day fraction, start day, ramp days) and is covered by offline tests.
    public static partial class OutbreakGate
    {
        /// <summary>
        ///     Outbreak progress in [0,1] for the current instant: 0 at the start day's 00:00, rising
        ///     continuously through the day, and 1 at <c>startDay + rampDays</c>. Fails open (1) without a clock.
        /// </summary>
        /// <remarks>
        ///     The time-of-day fraction is <see cref="Zombera.Environment.DayNightController.NormalizedTime" />
        ///     (<c>CurrentHour / 24f</c>, DayNightController.cs line 111). <see cref="SpawnRateMultiplier" />
        ///     deliberately keeps its day-step rule for existing callers; only the spawn BUDGET uses this
        ///     continuous value.
        /// </remarks>
        public static float OutbreakProgress
        {
            get
            {
                ResolveClockIfStale();

                if (!_hasClock || _clock == null) return 1f;

                return ResolveOutbreakProgress(_cachedDay, _clock.NormalizedTime, OutbreakStartDay, RampDays);
            }
        }

        /// <summary>
        ///     Pure progress rule. The fraction is clamped to [0,1] and NaN maps to 0; a NaN ramp falls back to
        ///     <see cref="DefaultRampDays" /> and values below 1 clamp to 1, matching the day-step rule.
        /// </summary>
        public static float ResolveOutbreakProgress(int day, float dayFraction01, int outbreakStartDay,
            float rampDays)
        {
            var startDay = Mathf.Max(1, outbreakStartDay);
            if (day < startDay) return 0f;

            var fraction = float.IsNaN(dayFraction01) ? 0f : Mathf.Clamp01(dayFraction01);
            var ramp = float.IsNaN(rampDays) ? DefaultRampDays : Mathf.Max(1f, rampDays);

            return Mathf.Clamp01((day - startDay + fraction) / ramp);
        }
    }
}
