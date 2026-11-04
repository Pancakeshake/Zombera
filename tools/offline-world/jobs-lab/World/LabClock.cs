// LabClock.cs — the lab's IJobClock: advances at the game's 1200 s/day, or jumps without firing hours.
using System;
using Zombera.Jobs;

namespace Zombera.JobsLab.World
{
    internal sealed class LabClock : IJobClock
    {
        public const float SecondsPerGameDay = 1200f;
        public const float HoursPerRealSecond = 24f / SecondsPerGameDay;

        private double _absoluteHours;

        public LabClock(float startHour, int startDay)
        {
            _absoluteHours = ((startDay < 1 ? 1 : startDay) - 1) * 24.0 + startHour;
        }

        public event Action<float> GameHoursAdvanced;

        public event Action ClockJumped;

        public float Hour => (float)(_absoluteHours % 24.0);

        public int DayNumber => 1 + (int)Math.Floor(_absoluteHours / 24.0);

        // Monotonic across days, so the posture decay timer survives midnight.
        public float AbsoluteHour => (float)_absoluteHours;

        public void Advance(float hours)
        {
            if (hours <= 0f)
            {
                return;
            }

            _absoluteHours += hours;
            GameHoursAdvanced?.Invoke(hours);
        }

        public void Jump(float hours)
        {
            if (hours <= 0f)
            {
                return;
            }

            _absoluteHours += hours;
            ClockJumped?.Invoke();
        }
    }
}
