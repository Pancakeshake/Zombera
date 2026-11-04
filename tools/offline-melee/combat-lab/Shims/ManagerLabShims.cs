// Test-only bridge for the two private members CombatEncounterManager.DirectControl.cs provides in
// the real tree (that file belongs to the direct-control chat and is not part of P2).
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Combat
{
    public sealed partial class CombatEncounterManager
    {
        private static bool IsManualAttacker(Unit unit) => false;

        private static void PublishBlockedHit(Unit attacker, Unit defender, float damage)
        {
        }
    }
}
