// Pure drag-paint stroke over one member's 24-slot schedule. Commit only on pointer-up.
using System;

namespace Zombera.Jobs.Presentation
{
    /// <summary>
    ///     A schedule drag: Begin on the pressed hour, Extend as the pointer crosses hours, then Commit on
    ///     pointer-up. The caller applies the committed array; a pause or Esc mid-drag calls Cancel and the
    ///     original schedule is untouched (PLAN 13.5).
    /// </summary>
    public sealed class SchedulePaintStroke
    {
        private readonly ScheduleSlot[] _before = new ScheduleSlot[DaySchedule.HourCount];
        private readonly ScheduleSlot[] _working = new ScheduleSlot[DaySchedule.HourCount];

        public bool IsActive { get; private set; }

        public int Row { get; private set; }

        public int AnchorHour { get; private set; }

        public ScheduleSlot Slot { get; private set; }

        /// <summary>The last committed array, or null after Cancel / before Commit.</summary>
        public ScheduleSlot[] Committed { get; private set; }

        /// <summary>Snapshot of the schedule the stroke started from (never mutated).</summary>
        public ScheduleSlot[] Original => _before;

        /// <summary>The live draft while dragging. Treat as read-only; it is only valid while active.</summary>
        public ScheduleSlot[] Draft => _working;

        /// <summary>Starts a stroke from an Any-time baseline. Prefer the overload that takes the live schedule.</summary>
        public bool Begin(int row, int hour, ScheduleSlot slot) => Begin(row, hour, slot, DaySchedule.AnyTime());

        public bool Begin(int row, int hour, ScheduleSlot slot, ScheduleSlot[] schedule)
        {
            Cancel();
            if (schedule == null || schedule.Length < DaySchedule.HourCount)
            {
                return false;
            }

            if (hour < 0 || hour >= DaySchedule.HourCount)
            {
                return false;
            }

            Array.Copy(schedule, _before, DaySchedule.HourCount);
            Array.Copy(schedule, _working, DaySchedule.HourCount);
            Row = row;
            AnchorHour = hour;
            Slot = slot;
            IsActive = true;
            PaintTo(hour);
            return true;
        }

        /// <summary>Repaints the anchor..hour range; dragging backwards replaces the previous range.</summary>
        public void Extend(int hour)
        {
            if (!IsActive || hour < 0 || hour >= DaySchedule.HourCount)
            {
                return;
            }

            PaintTo(hour);
        }

        /// <summary>Pointer-up: returns a NEW array; null when no stroke is active.</summary>
        public ScheduleSlot[] Commit()
        {
            if (!IsActive)
            {
                return null;
            }

            IsActive = false;
            Committed = new ScheduleSlot[DaySchedule.HourCount];
            Array.Copy(_working, Committed, DaySchedule.HourCount);
            return Committed;
        }

        public void Cancel()
        {
            IsActive = false;
            Committed = null;
        }

        private void PaintTo(int hour)
        {
            Array.Copy(_before, _working, DaySchedule.HourCount);
            var from = Math.Min(AnchorHour, hour);
            var to = Math.Max(AnchorHour, hour);
            for (var i = from; i <= to; i++)
            {
                _working[i] = Slot;
            }
        }
    }
}
