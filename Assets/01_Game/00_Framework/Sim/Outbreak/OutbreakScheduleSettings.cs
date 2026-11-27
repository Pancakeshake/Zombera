// OutbreakScheduleSettings.cs
// Serialized knob for the grace roll. The field initializers are the defaults, so no scene or asset needs an
// edit; an existing scene that predates the field deserializes the numbers as 0 and ResolveRange restores the
// defaults rather than opening the outbreak on day 1.

using System;

namespace Zombera.Systems
{
    /// <summary>Inclusive grace-day range rolled for a fresh world session.</summary>
    [Serializable]
    public sealed class OutbreakScheduleSettings
    {
        /// <summary>Fewest calm days after day 1.</summary>
        public int MinGraceDays = OutbreakSchedule.DefaultMinGraceDays;

        /// <summary>Most calm days after day 1.</summary>
        public int MaxGraceDays = OutbreakSchedule.DefaultMaxGraceDays;

        /// <summary>
        ///     Range to roll. Both values 0 mean "the serialized data predates this field", so the defaults are
        ///     restored; otherwise the values are passed through and <see cref="OutbreakSchedule.RollGraceDays" />
        ///     swaps and clamps them.
        /// </summary>
        public void ResolveRange(out int min, out int max)
        {
            min = MinGraceDays;
            max = MaxGraceDays;

            if (min != 0 || max != 0) return;

            min = OutbreakSchedule.DefaultMinGraceDays;
            max = OutbreakSchedule.DefaultMaxGraceDays;
        }
    }
}
