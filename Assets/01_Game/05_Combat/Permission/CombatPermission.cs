// Unity-facing bridge from live Unit state to the pure attack-permission policy: the six existing gates keep
// calling CanAttack, which now also permits an explicitly ordered crime attack on a neutral civilian and asks
// CombatTargetGate first, so a registered target veto applies even to a hostile unit.
using Zombera.Characters;
using Zombera.Factions;
using Zombera.Systems;
using Zombera.Wanted;
using Zombera.Wanted.Host;

namespace Zombera.Combat
{
    public static class CombatPermission
    {
        public static bool CanAttack(Unit attacker, Unit target)
        {
            // A target veto outranks the hostile fast path: a hostile unit can still be refused.
            if (!CombatTargetGate.Allows(target)) return false;

            // Fast path: the overwhelming majority of gate calls are hostile. Skip the input build (and
            // notably the squad roster scan) when the answer is already an unconditional yes.
            if (attacker != null && target != null && attacker != target && target.IsAlive)
            {
                if (FactionManager.AreUnitsHostile(attacker, target)) return true;

                // Only a non-hostile call needs the marker, and the result is reused below: one
                // TryGetComponent per gate call, not one per PoliceEngage/BuildInput copy.
                bool attackerIsPolice = PoliceOfficerTag.IsOfficer(attacker);
                if (PoliceEngagesWanted(target, attackerIsPolice)) return true;
                return AttackPermissionPolicy.IsAllowed(Evaluate(attacker, target, attackerIsPolice));
            }

            return AttackPermissionPolicy.IsAllowed(Evaluate(attacker, target, false));
        }

        /// <summary>
        ///     True only when an explicitly ordered force attack would be a crime: the policy is asked with
        ///     <see cref="AttackPermissionInput.HasIntent" /> forced true and must return
        ///     <see cref="AttackVerdict.AllowedCrime" />. Does not read or grant an intent.
        /// </summary>
        public static bool IsForceAttackCandidate(Unit attacker, Unit target)
        {
            if (!CombatTargetGate.Allows(target)) return false;

            var input = BuildInput(attacker, target, hasIntent: true,
                attackerIsPolice: PoliceOfficerTag.IsOfficer(attacker));
            return AttackPermissionPolicy.Evaluate(in input) == AttackVerdict.AllowedCrime;
        }

        public static AttackVerdict Evaluate(Unit attacker, Unit target)
        {
            return Evaluate(attacker, target, PoliceOfficerTag.IsOfficer(attacker));
        }

        private static AttackVerdict Evaluate(Unit attacker, Unit target, bool attackerIsPolice)
        {
            var input = BuildInput(attacker, target, ForceAttackIntents.Has(attacker, target), attackerIsPolice);
            return AttackPermissionPolicy.Evaluate(in input);
        }

        private static AttackPermissionInput BuildInput(Unit attacker, Unit target, bool hasIntent,
            bool attackerIsPolice)
        {
            return new AttackPermissionInput
            {
                SameUnit = attacker == target,
                TargetAlive = target != null && target.IsAlive,
                Hostile = attacker != null && target != null
                    && (FactionManager.AreUnitsHostile(attacker, target)
                        || PoliceEngagesWanted(target, attackerIsPolice)),
                AttackerPlayerControlled = IsPlayerControlled(attacker),
                TargetIsPlayerOrSquad = IsPlayerOrSquad(target),
                TargetIsZombie = IsZombie(target),
                HasIntent = hasIntent
            };
        }

        /// <summary>
        ///     w3b: a police officer may attack the wanted perpetrator at or above the shoot-on-sight
        ///     threshold. The threshold comes from <see cref="WantedStars" /> (the registered host's own
        ///     <see cref="WantedTuning" />) and falls back to the default only when no host is registered, so
        ///     a tuned service cannot be shadowed by a second CreateDefault() here. An idle squad target
        ///     (0 stars) stays non-hostile and zombies already resolve through the faction relation, so this
        ///     cannot broaden hostility beyond the responding officer's wanted target.
        /// </summary>
        private static bool PoliceEngagesWanted(Unit target, bool attackerIsPolice)
        {
            if (!attackerIsPolice || target == null) return false;
            return PoliceHostilityRule.MayEngageWanted(true, WantedStars.StarsFor(target),
                WantedStars.ShootOnSightStars);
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
