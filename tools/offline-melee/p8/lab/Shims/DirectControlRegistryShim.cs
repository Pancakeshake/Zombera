// Minimal managed stand-in for the real registry: enough to exercise CombatEncounterManager's
// IsManualAttacker gate without linking Unity's Object lifetime.
using Zombera.Characters;

namespace Zombera.Characters.DirectControl
{
    public static class DirectControlRegistry
    {
        public static Unit Current { get; private set; }

        public static bool IsDirectlyControlled(Unit unit)
        {
            return unit != null && ReferenceEquals(Current, unit);
        }

        public static bool Acquire(Unit unit)
        {
            if (unit == null) return false;
            Current = unit;
            return true;
        }

        public static void Release(Unit unit)
        {
            if (unit == null || !ReferenceEquals(Current, unit)) return;
            Current = null;
        }

        public static void Reset()
        {
            Current = null;
        }
    }
}
