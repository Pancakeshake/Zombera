// Pure clock-jump filter for the host's GameEnvironment bridge: diff hour/day across midnight and
// credit sleep only for a jump our own sleep/skip requested (never a save load or command-line jump).
namespace Zombera.Jobs
{
    public static class ClockJumpFilter
    {
        private const float HoursPerDay = DaySchedule.HourCount;

        // Absolute-hour difference; a backwards jump (load, SetHour backwards) returns 0.
        public static float ComputeJumpHours(float prevHour, int prevDay, float hour, int day)
        {
            var previous = (prevDay * HoursPerDay) + prevHour;
            var now = (day * HoursPerDay) + hour;
            var delta = now - previous;

            if (delta <= 0f || float.IsNaN(delta) || float.IsInfinity(delta))
            {
                return 0f;
            }

            return delta;
        }

        public static bool ShouldCredit(bool ownJumpPending) => ownJumpPending;
    }
}
