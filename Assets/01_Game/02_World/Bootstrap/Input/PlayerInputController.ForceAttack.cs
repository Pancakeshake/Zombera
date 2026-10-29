// Force-attack input bridge (gates 4-7): Ctrl+RMB on a non-hostile cursor target. This partial is the
// ONLY site that grants or refreshes ForceAttackIntents; squad AI never calls it, so AI cannot acquire or
// renew a crime permission. A grant is a 10 s lease; the per-frame tick extends it only while the ordered
// engagement on the same target still stands, and clears it when that engagement ends.
using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Factions;

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {
        private static bool _forceAttackCommandHookInstalled;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForceAttackCommandHook()
        {
            _forceAttackCommandHookInstalled = false;
        }

        private static bool IsForceAttackModifierHeld()
        {
            return Keyboard.current != null
                   && (Keyboard.current.leftCtrlKey.isPressed || Keyboard.current.rightCtrlKey.isPressed);
        }


        /// <summary>
        ///     G7: a target the player explicitly chose. Hostile targets stay valid through the unchanged
        ///     encounter filter; a civilian is valid only while this player unit holds a force-attack intent
        ///     for it, so a plain click (no intent) is unchanged.
        /// </summary>
        private bool IsValidChosenEncounterTarget(Unit target)
        {
            return IsValidEncounterTarget(target)
                   || (target != null && target.IsAlive && CombatPermission.CanAttack(playerUnit, target));
        }


        private bool IsForceAttackCursorTarget(Unit candidate)
        {
            if (!IsForceAttackModifierHeld() || candidate == null) return false;

            var actingUnit = ResolveForceAttackActingUnit();
            return actingUnit != null && CombatPermission.IsForceAttackCandidate(actingUnit, candidate);
        }


        private void GrantForceAttackIntentsIfRequested(Unit target)
        {
            if (!IsForceAttackModifierHeld() || target == null) return;

            var actingUnit = ResolveForceAttackActingUnit();
            if (actingUnit == null || FactionManager.AreUnitsHostile(actingUnit, target)) return;

            EnsureForceAttackCommandHook();

            // The squad attack path orders the selectable selection; the player attacks alone when it
            // orders nobody (no selection, only the active player, or nothing selectable).
            var selectedMembers = squadManager != null ? squadManager.SelectedMembers : null;
            var grantedToSelection = false;

            if (selectedMembers != null)
            {
                for (var i = 0; i < selectedMembers.Count; i++)
                {
                    var member = selectedMembers[i];
                    if (member == null || member.Unit == null || !member.IsAvailableForOrders()) continue;

                    ForceAttackIntents.Grant(member.Unit, target);
                    grantedToSelection = true;
                }
            }

            if (!grantedToSelection) ForceAttackIntents.Grant(playerUnit, target);
        }


        /// <summary>
        ///     Called once per gameplay update. Refresh is the only renewal path and it refuses to create an
        ///     intent: a unit whose ordered engagement on its intent target no longer stands loses the lease.
        /// </summary>
        private void TickForceAttackIntents()
        {
            if (playerUnit == null) return;

            RefreshPlayerForceAttackIntent();
            RefreshSquadForceAttackIntents();
        }


        private void RefreshPlayerForceAttackIntent()
        {
            if (TryRefreshIntentFor(playerUnit, _pendingEncounterTarget)) return;
            if (TryRefreshIntentFor(playerUnit, _activeBowRangedTarget)) return;

            var manager = ResolveEncounterManager();
            if (manager != null
                && manager.TryGetEncounterOpponent(playerUnit, out var opponent)
                && TryRefreshIntentFor(playerUnit, opponent)) return;

            // No pending approach, encounter or bow engagement on this target: the order ended.
            ForceAttackIntents.Clear(playerUnit);
        }


        private void RefreshSquadForceAttackIntents()
        {
            var squad = squadManager;
            if (squad == null) return;

            var members = squad.SquadMembers;
            for (var i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member == null || member.Unit == null || member.Unit == playerUnit) continue;

                if (TryRefreshIntentFor(member.Unit, ResolveMarkedOrderTarget(member))) continue;
                ForceAttackIntents.Clear(member.Unit);
            }
        }


        private static Unit ResolveMarkedOrderTarget(SquadMember member)
        {
            var combat = member.UnitCombat;
            var marked = combat != null ? combat.MarkedTarget : null;
            return marked is UnitHealth health ? health.GetComponentInParent<Unit>() : null;
        }


        private static bool TryRefreshIntentFor(Unit attacker, Unit target)
        {
            if (attacker == null || target == null || !target.IsAlive) return false;
            return ForceAttackIntents.TryRefresh(attacker, target);
        }


        private Unit ResolveForceAttackActingUnit()
        {
            if (squadManager == null) return playerUnit;

            var selectedMembers = squadManager.SelectedMembers;
            if (selectedMembers == null) return playerUnit;

            for (var i = 0; i < selectedMembers.Count; i++)
            {
                var member = selectedMembers[i];
                if (member != null && member.Unit != null && member.IsAvailableForOrders()) return member.Unit;
            }

            return playerUnit;
        }


        // A new move/hold/follow/defend order ends the engagement. A new attack order replaces the intent
        // through Grant above, so Attack is deliberately not cleared here (its event fires after the grant).
        private static void EnsureForceAttackCommandHook()
        {
            if (_forceAttackCommandHookInstalled) return;

            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            bus.Subscribe<SquadCommandIssuedEvent>(OnSquadCommandIssued);
            _forceAttackCommandHookInstalled = true;
        }


        private static void OnSquadCommandIssued(SquadCommandIssuedEvent gameEvent)
        {
            if (gameEvent.CommandType == SquadCommandType.Attack) return;
            ForceAttackIntents.ClearAll();
        }
    }
}
