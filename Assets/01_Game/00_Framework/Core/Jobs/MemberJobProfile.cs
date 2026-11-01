// Per-member jobs grid, priority mode, leash, 24-hour schedule and fatigue (the saved profile row).
using System;

namespace Zombera.Jobs
{
    // What a member does when Alert pauses its job: walk to the squad's fall-back point, or hold the
    // paused post. FallBack is 0 so an old save (which has no value) reads FallBack.
    public enum AlertResponse
    {
        FallBack = 0,
        Fight = 1
    }

    public sealed class MemberJobProfile
    {
        public const int HourCount = 24;

        public byte[] Priorities = new byte[JobColumns.Count];
        public ushort PlayerSetMask;
        public PriorityMode Mode;
        public RangeLeash Leash;
        public ScheduleSlot[] Schedule = new ScheduleSlot[HourCount];
        public float Fatigue01;

        // Which preset produced this row; a player edit makes it Custom. Defaults to Suggested for old saves.
        public byte LastPreset = (byte)JobPreset.Suggested;

        // Ruling 2: fall back by default, fight only when the player says so. Saved with the profile.
        public AlertResponse AlertResponse = AlertResponse.FallBack;

        // Runtime-only hysteresis: set at 1.0 fatigue, cleared below 0.7. Never serialized.
        public bool FatigueStopped;

        public MemberJobProfile()
        {
            DaySchedule.ApplyAnyTime(Schedule);
        }

        public bool IsPlayerSet(int columnIndex) =>
            (uint)columnIndex < JobColumns.Count && (PlayerSetMask & (1 << columnIndex)) != 0;

        public int Effective(int columnIndex)
        {
            if ((uint)columnIndex >= JobColumns.Count)
            {
                return 0;
            }

            var stored = Priorities[columnIndex];
            if (Mode == PriorityMode.Simple)
            {
                return stored == 0 ? 0 : 3;
            }

            return stored;
        }

        public void SetByPlayer(int columnIndex, int value)
        {
            if ((uint)columnIndex >= JobColumns.Count)
            {
                return;
            }

            Priorities[columnIndex] = Clamp(value);
            PlayerSetMask |= (ushort)(1 << columnIndex);
            LastPreset = (byte)JobPreset.Custom;
        }

        public void SetGenerated(int columnIndex, int value)
        {
            if ((uint)columnIndex >= JobColumns.Count)
            {
                return;
            }

            // The generator may never create the player's "drop everything" flag.
            var clamped = Clamp(value);
            if (clamped == 1)
            {
                clamped = 2;
            }

            Priorities[columnIndex] = clamped;
            PlayerSetMask &= (ushort)~(1 << columnIndex);
        }

        private static byte Clamp(int value)
        {
            if (value < 0)
            {
                return 0;
            }

            return value > 4 ? (byte)4 : (byte)value;
        }
    }
}
