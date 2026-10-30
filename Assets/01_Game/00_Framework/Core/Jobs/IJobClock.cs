// Clock seam: the host forwards GameHoursAdvanced/ClockJumped; the board deliberately never subscribes itself.
using System;

namespace Zombera.Jobs
{
    public interface IJobClock
    {
        event Action<float> GameHoursAdvanced;

        event Action ClockJumped;

        float Hour { get; }

        int DayNumber { get; }
    }
}
