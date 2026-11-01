// Stealth's awareness push, mirrored in the Unity-free core so the board never sees a Unit or a sensor.
namespace Zombera.Jobs
{
    public enum AwarenessKind
    {
        Unaware = 0,
        Suspicious = 1,
        Alerted = 2
    }
}
