// Scope: F0 fire core - tier, phase and out-reason enums shared by every fire rule.
namespace Zombera.Fire
{
    public enum FireTier
    {
        Small,
        Medium,
        Big,
        Floor,
    }

    public enum FirePhase
    {
        Out,
        Igniting,
        Burning,
        Dying,
    }

    public enum FireOutReason
    {
        None,
        FuelSpent,
        Rain,
        Extinguished,
        TimerEnded,
        Removed,
    }
}
