// The live CombatSpeciality reads call UnitStats.GetEffectiveLevel. The lab's UnitStats is a partial
// stub, so the one member it needs lives here instead of growing MeleeDomainStubs (already over 500).
using Zombera.Characters;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        public int GetEffectiveLevel(UnitStatKey key) => GetStatValue(key);
    }
}
