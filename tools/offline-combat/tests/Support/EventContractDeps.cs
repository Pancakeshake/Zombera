// Minimal dependencies for the real Assets GameEvents.cs, shared by the Current and F7 variants. These types
// exist in the real project; they are stubbed here because the offline harness links the event contract only.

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
