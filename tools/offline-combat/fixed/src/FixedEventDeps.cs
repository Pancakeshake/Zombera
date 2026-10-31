// Minimal dependencies for the copied Assets GameEvents.cs. These exist in the real project; the offline
// Fixed variant compiles the real event contract so the windup can carry SwingSeconds / HitAtSeconds.
namespace Zombera.Inventory
{
    public enum LootLocationType
    {
        None
    }

    public enum EncumbranceState
    {
        Light,
        Medium,
        Heavy,
        Overburdened
    }
}

namespace Zombera.Systems
{
    public enum SquadCommandType
    {
        None
    }

    public sealed class SquadMember
    {
    }
}
