// SimClock.cs — the sandbox's only clock. One 0.25 s movement/AI tick, and every 40th tick (10 s) the
// world tick that runs each city's OutbreakStep, matching WorldManager.worldSimulationInterval = 10 s and
// OutbreakStep.TickSeconds = 10 s. Seven in-game days are 7 x 1200 s = 33,600 sim ticks.

using System;
using Zombera.Environment;

namespace Zombera.Sandbox.Sim
{
    internal sealed class SimClock
    {
        public const float TickSeconds = 0.25f;
        public const int WorldTickEvery = 40;
        public const int TicksPerGameDay = 4800; // 1200 s game day / 0.25 s
        public const int WorldTicksPerDay = TicksPerGameDay / WorldTickEvery;
        public const float SecondsPerGameDay = 1200f;

        public int Tick { get; private set; }

        /// <summary>
        ///     Day 1 covers sim seconds [0, 1200); the first tick is 0.25 s, so the last tick of day 1 is
        ///     tick 4800 and its day fraction is exactly 1.0 (the day boundary), which keeps the fraction it
        ///     reports consistent with <see cref="Seconds" />.
        /// </summary>
        public int Day => 1 + (int)Math.Floor((Tick - 1) * TickSeconds / SecondsPerGameDay);
        public float DayFraction => (Tick * TickSeconds % SecondsPerGameDay) / SecondsPerGameDay;
        public float Hour => DayFraction * 24f;
        public float Seconds => Tick * TickSeconds;

        public bool IsWorldTick => Tick % WorldTickEvery == 0;

        /// <summary>Current phase from the linked product clock logic (used for the hourly frame edge).</summary>
        public TimeOfDayPhase Phase => DayNightClockLogic.GetPhase(Hour);

        public void Advance()
        {
            Tick++;
        }

        /// <summary>Uses the linked product clock logic for the hour/phase boundary the frames key on.</summary>
        public DayNightTickResult TickHour(int lastWholeHour, TimeOfDayPhase phase)
        {
            return DayNightClockLogic.Tick(Hour, phase, lastWholeHour);
        }
    }
}
