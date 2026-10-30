// 24-slot day schedules: Work 7-18 / Sleep 22-5, Night watch, Any, and slot queries.
using System;

namespace Zombera.Jobs
{
    public static class DaySchedule
    {
        public const int HourCount = 24;

        public static ScheduleSlot[] DayShift()
        {
            var schedule = new ScheduleSlot[HourCount];
            ApplyDayShift(schedule);
            return schedule;
        }

        public static ScheduleSlot[] NightWatch()
        {
            var schedule = new ScheduleSlot[HourCount];
            ApplyNightWatch(schedule);
            return schedule;
        }

        public static ScheduleSlot[] AnyTime()
        {
            var schedule = new ScheduleSlot[HourCount];
            ApplyAnyTime(schedule);
            return schedule;
        }

        public static void ApplyDayShift(ScheduleSlot[] schedule)
        {
            if (schedule == null)
            {
                return;
            }

            Fill(schedule, ScheduleSlot.Free);
            SetRange(schedule, 7, 19, ScheduleSlot.Work);
            SetRange(schedule, 22, 6, ScheduleSlot.Sleep);
        }

        public static void ApplyNightWatch(ScheduleSlot[] schedule)
        {
            if (schedule == null)
            {
                return;
            }

            Fill(schedule, ScheduleSlot.Free);
            SetRange(schedule, 19, 7, ScheduleSlot.Work);
            SetRange(schedule, 7, 15, ScheduleSlot.Sleep);
        }

        public static void ApplyAnyTime(ScheduleSlot[] schedule)
        {
            if (schedule == null)
            {
                return;
            }

            Fill(schedule, ScheduleSlot.Any);
        }

        public static ScheduleSlot SlotAt(ScheduleSlot[] schedule, int hour)
        {
            if (schedule == null || hour < 0 || hour >= HourCount || schedule.Length < HourCount)
            {
                return ScheduleSlot.Free;
            }

            return schedule[hour];
        }

        public static bool CanClaim(ScheduleSlot slot) => slot == ScheduleSlot.Work || slot == ScheduleSlot.Any;

        private static void SetRange(ScheduleSlot[] schedule, int startHour, int endHourExclusive, ScheduleSlot slot)
        {
            var hour = startHour;
            while (hour != endHourExclusive)
            {
                schedule[hour] = slot;
                hour = (hour + 1) % HourCount;
            }
        }

        private static void Fill(ScheduleSlot[] schedule, ScheduleSlot slot)
        {
            for (var i = 0; i < HourCount; i++)
            {
                schedule[i] = slot;
            }
        }
    }
}
