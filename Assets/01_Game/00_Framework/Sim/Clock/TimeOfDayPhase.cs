// TimeOfDayPhase.cs
// Unity-free phase enum, split out of DayNightController so DayNightClockLogic and its offline tests can
// compile without UnityEngine.

namespace Zombera.Environment
{
    /// <summary>Phases of the in-game day for gameplay logic (zombie spawn rates, etc.).</summary>
    public enum TimeOfDayPhase
    {
        Night,
        Dawn,
        Day,
        Dusk
    }
}
