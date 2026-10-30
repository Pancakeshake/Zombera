// One definition of "this ranged hit pays XP" shared by DamageSystem and the hitscan kill path.
using UnityEngine;
using Zombera.Characters;
using Zombera.Factions;

namespace Zombera.Combat
{
    internal static class FirearmXpEligibility
    {
        internal static bool IsEligible(Unit attacker, GameObject targetObject, bool wasAliveBeforeHit, float damage)
        {
            if (!wasAliveBeforeHit || damage <= 0f || targetObject == null || attacker == null)
            {
                return false;
            }

            var target = targetObject.GetComponentInParent<Unit>();
            if (target == null || target == attacker)
            {
                return false;
            }

            if (target.TryGetComponent(out UnitKnockout knockout) && knockout.IsOut)
            {
                return false;
            }

            // Zombies are always a valid target, even if a faction-standing data asset says
            // otherwise; the encounter rules never make the horde neutral.
            if (target.Faction == UnitFaction.Zombie && attacker.Faction != UnitFaction.Zombie)
            {
                return true;
            }

            return FactionManager.AreUnitsHostile(attacker, target);
        }
    }
}
