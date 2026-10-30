// Scope: direct-control attack/whiff resolution and the click-vs-drag test for the LMB attack.

#region

using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Factions;
using Zombera.World.Input;

#endregion

namespace Zombera.Systems
{
    public sealed partial class PlayerInputController
    {
        private void TickDirectAttack(Unit unit, bool pointerOverUi)
        {
            if (unit == null) return;

            // A firearm in hand owns LMB: fire, or hold the trigger silently — never a melee swing.
            if (TickDirectFirearm(unit, pointerOverUi)) return;

            if (!IsDirectAttackRequested(pointerOverUi)) return;

            var defense = _directDefense;
            if (defense != null && !defense.CanAttack) return;

            // A friendly unit under the cursor belongs to the existing selection click path (control
            // transfers); it must not become a swing, and it takes priority over a hostile behind it.
            if (IsFriendlyUnitUnderDirectCursor(unit)) return;

            if (TryGetHostileUnderCursorInReach(unit.transform.position, out var cursorHostile))
            {
                ExecuteDirectAttack(unit, cursorHostile);
                return;
            }

            var coneTarget = PickDirectConeTarget(unit);
            if (coneTarget != null)
            {
                ExecuteDirectAttack(unit, coneTarget);
                return;
            }

            ResolveEncounterManager()?.TryRequestWhiff(unit);
        }

        private void ExecuteDirectAttack(Unit unit, Unit target)
        {
            var combat = unit.Combat;
            var targetHealth = target != null ? target.Health : null;
            if (combat == null || targetHealth == null) return;

            BeginDirectCombatFacing(target);

            // ChooseTarget defers to TargetingSystem.ResolveHybridTarget, which returns a live MarkedTarget and
            // ignores the list handed to it. Mark our pick, or the swing can land on a different unit (or on a
            // stale one that is now out of range and resolves as a miss).
            combat.SetMarkedTarget(targetHealth);

            _directAttackTargets.Clear();
            _directAttackTargets.Add(targetHealth);
            if (combat.Attack(_directAttackTargets)) return;

            // Attack can refuse (cooldown, a swing still running, or the contact range check). The click was
            // accepted, so it must still visibly swing rather than doing nothing at all.
            ResolveEncounterManager()?.TryRequestWhiff(unit);
        }

        private bool IsDirectAttackRequested(bool pointerOverUi)
        {
            if (DirectControlSyntheticInput.Enabled && DirectControlSyntheticInput.ConsumeAttackRequested()) return true;

            if (pointerOverUi)
            {
                _directClickPressActive = false;
                return false;
            }

            return TryConsumeDirectClick();
        }

        /// <summary>Reuses the drag-select threshold: a release that stayed inside it is a click, not a drag.</summary>
        private bool TryConsumeDirectClick()
        {
            if (!TryReadPrimaryMouseState(out var pressed, out var released, out _)) return false;

            if (pressed) _directClickPressActive = TryReadPointerScreenPosition(out _directClickStartScreen);

            if (!released || !_directClickPressActive) return false;

            _directClickPressActive = false;
            if (_isDragSelecting) return false;
            if (!TryReadPointerScreenPosition(out var end)) return false;

            var threshold = Mathf.Max(4f, dragSelectionThresholdPixels);
            return (end - _directClickStartScreen).sqrMagnitude < threshold * threshold;
        }

        private bool IsFriendlyUnitUnderDirectCursor(Unit controllerUnit)
        {
            if (!TryGetAnyUnitHealthUnderCursor(out var health) || health == null) return false;

            var candidate = health.GetComponentInParent<Unit>();
            if (candidate == null) return false;

            var reference = playerUnit != null ? playerUnit : controllerUnit;
            return !FactionManager.AreUnitsHostile(reference, candidate);
        }

        /// <summary>Unfiltered cursor query: the shared resolver otherwise only reports hostiles.</summary>
        private bool TryGetAnyUnitHealthUnderCursor(out UnitHealth unitHealth)
        {
            unitHealth = null;
            if (worldCamera == null) return false;
            if (!TryReadPointerScreenPosition(out var pointerPosition)) return false;

            return RtsPointerQueryUtility.TryGetNearestUnitHealthUnderPointer(
                worldCamera,
                pointerPosition,
                targetableMask,
                targetingQueryTriggerInteraction,
                targetingRayDistance,
                _targetRaycastHits,
                out unitHealth,
                Mathf.Max(0f, zombieHoverAssistRadius),
                _targetSpherecastHits,
                null);
        }

        /// <summary>Configured cone reach capped by the live melee hit range (the distance a hit lands at contact).</summary>
        private float ResolveDirectAttackReach()
        {
            var manager = ResolveEncounterManager();
            var combatRange = manager != null ? manager.RequiredMeleeHitRange : 0f;
            return DirectControlTargeting.EffectiveReach(directAttackReach, combatRange);
        }

        private bool TryGetHostileUnderCursorInReach(Vector3 origin, out Unit target)
        {
            target = null;
            if (!TryGetUnitHealthUnderCursor(out var health) || health == null) return false;

            var candidate = health.GetComponentInParent<Unit>();
            if (!IsValidEncounterTarget(candidate)) return false;

            var delta = candidate.transform.position - origin;
            delta.y = 0f;
            var reach = ResolveDirectAttackReach();
            if (delta.sqrMagnitude > reach * reach) return false;

            target = candidate;
            return true;
        }

        private Unit PickDirectConeTarget(Unit unit)
        {
            var reach = ResolveDirectAttackReach();
            var count = CollectDirectAttackCandidates(unit, reach);
            if (count == 0) return null;

            var index = DirectControlTargeting.PickTarget(
                unit.transform.position,
                ResolveDirectAimForward(unit),
                _directTargetPositions,
                reach,
                directAttackConeDegrees);

            return index >= 0 && index < _directAttackCandidates.Count ? _directAttackCandidates[index] : null;
        }

        private int CollectDirectAttackCandidates(Unit unit, float reach)
        {
            _directAttackCandidates.Clear();
            _directTargetPositions.Clear();

            if (UnitManager.Instance == null) return 0;

            UnitManager.Instance.FindNearbyEnemies(unit, Mathf.Max(0.1f, reach), _directAttackCandidates);

            for (var i = _directAttackCandidates.Count - 1; i >= 0; i--)
            {
                if (IsValidEncounterTarget(_directAttackCandidates[i])) continue;

                _directAttackCandidates.RemoveAt(i);
            }

            for (var i = 0; i < _directAttackCandidates.Count; i++)
                _directTargetPositions.Add(_directAttackCandidates[i].transform.position);

            return _directTargetPositions.Count;
        }
    }
}
