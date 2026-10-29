// Unity-facing bridge from live Unit state to the pure attack-permission policy: the six existing gates keep
// calling CanAttack, which now also permits an explicitly ordered crime attack on a neutral civilian.
using Zombera.Characters;
using Zombera.Factions;
using Zombera.Systems;
using Zombera.Wanted;

namespace Zombera.Combat
{
    public static class CombatPermission
    {
        public static bool CanAttack(Unit attacker, Unit target)
        {
            // Fast path: the overwhelming majority of gate calls are hostile. Skip the input build (and
            // notably the squad roster scan) when the answer is already an unconditional yes.
            if (attacker != null && target != null && attacker != target && target.IsAlive
                && FactionManager.AreUnitsHostile(attacker, target))
                return true;

            return AttackPermissionPolicy.IsAllowed(Evaluate(attacker, target));
        }

        /// <summary>
        ///     True only when an explicitly ordered force attack would be a crime: the policy is asked with
        ///     <see cref="AttackPermissionInput.HasIntent" /> forced true and must return
        ///     <see cref="AttackVerdict.AllowedCrime" />. Does not read or grant an intent.
        /// </summary>
        public static bool IsForceAttackCandidate(Unit attacker, Unit target)
        {
            var input = BuildInput(attacker, target, hasIntent: true);
            return AttackPermissionPolicy.Evaluate(in input) == AttackVerdict.AllowedCrime;
        }

        public static AttackVerdict Evaluate(Unit attacker, Unit target)
        {
            var input = BuildInput(attacker, target, ForceAttackIntents.Has(attacker, target));
            return AttackPermissionPolicy.Evaluate(in input);
        }

        private static AttackPermissionInput BuildInput(Unit attacker, Unit target, bool hasIntent)
        {
            return new AttackPermissionInput
            {
                SameUnit = attacker == target,
                TargetAlive = target != null && target.IsAlive,
                Hostile = attacker != null && target != null && FactionManager.AreUnitsHostile(attacker, target),
                AttackerPlayerControlled = IsPlayerControlled(attacker),
                TargetIsPlayerOrSquad = IsPlayerOrSquad(target),
                TargetIsZombie = IsZombie(target),
                HasIntent = hasIntent
            };
        }

        private static bool IsPlayerControlled(Unit unit)
        {
            if (unit == null) return false;
            UnitRole role = unit.Role;
            return role == UnitRole.Player || role == UnitRole.SquadMember;
        }

        private static bool IsPlayerOrSquad(Unit unit)
        {
            if (IsPlayerControlled(unit)) return true;
            return IsInSquadRoster(unit);
        }

        private static bool IsZombie(Unit unit)
        {
            if (unit == null) return false;
            UnitRole role = unit.Role;
            return role == UnitRole.Zombie || role == UnitRole.Enemy;
        }

        // Same SquadMember.Unit shape as SelectionManager.Queries.cs IsSelectedSquadUnit, but over the whole
        // roster: a squad member is friendly even when it is not currently selected.
        private static bool IsInSquadRoster(Unit unit)
        {
            if (unit == null || !SquadManager.HasInstance) return false;
            var members = SquadManager.Instance.SquadMembers;
            for (int i = 0; i < members.Count; i++)
            {
                SquadMember member = members[i];
                if (member != null && member.Unit == unit) return true;
            }
            return false;
        }
    }
}
