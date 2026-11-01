// Shared job-system enums: states, work results, noise, priority, interrupts, schedules, posture, leash and owner kinds.
using System;

namespace Zombera.Jobs
{
    public enum JobState
    {
        Posted = 0,
        Reserved = 1,
        InProgress = 2,
        Blocked = 3,
        Done = 4,
        Cancelled = 5
    }

    public enum WorkResult
    {
        Continue = 0,
        Retarget = 1,
        Done = 2,
        Blocked = 3
    }

    public enum NoiseClass
    {
        Silent = 0,
        Quiet = 1,
        Normal = 2,
        Loud = 3
    }

    public enum JobPriority
    {
        Off = 0,
        P1 = 1,
        P2 = 2,
        P3 = 3,
        P4 = 4
    }

    public enum InterruptReason
    {
        Ordered = 0,
        DirectControl = 1,
        Suspended = 2,
        Encounter = 3,
        PosturePause = 4,
        NightDefer = 5,
        QuietHours = 6,
        Leash = 7,
        Blocked = 8,
        Died = 9,
        Cancelled = 10,
        Preempted = 11,
        ShiftEnd = 12
    }

    public enum ScheduleSlot
    {
        Any = 0,
        Work = 1,
        Free = 2,
        Sleep = 3
    }

    // Custom is 0 so a save written before this field existed reads as Custom, never as a named preset.
    public enum SchedulePreset
    {
        Custom = 0,
        DayShift = 1,
        NightWatch = 2,
        AnyTime = 3
    }

    public enum ThreatPosture
    {
        Calm = 0,
        Wary = 1,
        Alert = 2
    }

    public enum RangeLeash
    {
        Base = 0,
        Nearby = 1,
        Anywhere = 2
    }

    public enum OwnerKind : byte
    {
        None = 0,
        Structure = 1,
        BrushOp = 2,
        Bill = 3,
        Board = 4,
        Container = 5,
        Hashed = 6
    }

    public enum PriorityMode
    {
        Numbers = 0,
        Simple = 1
    }

    public enum JobPreset
    {
        Builder = 0,
        Scavenger = 1,
        Guard = 2,
        Medic = 3,
        AllRounder = 4,
        Suggested = 5,
        Custom = 6
    }
}
