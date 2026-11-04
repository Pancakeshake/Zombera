using UnityEngine;
using Zombera.Characters;

namespace Zombera.Combat
{
    public sealed partial class CombatEncounterManager
    {
        // ──────────────────────────────────────────────
        //  Attack math + facing + initiative
        // ──────────────────────────────────────────────

        // ResolveAttack moved to CombatEncounterManager.Melee.cs in P2: one P0 hit/graze/miss draw on
        // the injected IRandomSource, then the existing Agility dodge. The legacy 30% Shooting / 30%
        // Strength formula is gone (PLAN §3 bug table).

        private void AlignAttackerToDefender(Unit attacker, Unit defender, bool instant)
        {
            if (attacker == null || defender == null) return;

            var toDefender = defender.transform.position - attacker.transform.position;
            toDefender.y = 0f;
            if (toDefender.sqrMagnitude <= 0.0001f) return;

            var targetRotation = Quaternion.LookRotation(toDefender.normalized, Vector3.up);
            if (instant)
            {
                attacker.transform.rotation = targetRotation;
                return;
            }

            var turnSpeed = CombatTuningConfig.FacingTurnSpeedOr(Mathf.Max(0f, facingTurnSpeedDegreesPerSecond));
            if (turnSpeed <= 0f)
            {
                attacker.transform.rotation = targetRotation;
                return;
            }

            attacker.transform.rotation = Quaternion.RotateTowards(attacker.transform.rotation, targetRotation,
                turnSpeed * Time.deltaTime);
        }

        private bool IsAttackerFacingDefender(Unit attacker, Unit defender)
        {
            if (attacker == null || defender == null) return false;

            var toDefender = defender.transform.position - attacker.transform.position;
            toDefender.y = 0f;

            if (toDefender.sqrMagnitude <= 0.0001f) return true;

            var forward = attacker.transform.forward;
            forward.y = 0f;

            if (forward.sqrMagnitude <= 0.0001f)
                forward = Vector3.forward;
            else
                forward.Normalize();

            var requiredDot = Mathf.Cos(Mathf.Clamp(requiredFacingAngleDegrees, 0f, 180f) * Mathf.Deg2Rad);
            return Vector3.Dot(forward, toDefender.normalized) >= requiredDot;
        }

        private bool IsAttackerWithinMeleeHitRange(Unit attacker, Unit defender)
        {
            if (attacker == null || defender == null) return false;

            var toDefender = defender.transform.position - attacker.transform.position;
            toDefender.y = 0f;
            // P2 / PLAN §6: the equipped melee weapon's reach wins; legacy 1.5 m is the fallback.
            var hitRange = Mathf.Max(0.1f, ResolveMeleeReach(attacker));
            return toDefender.sqrMagnitude <= hitRange * hitRange;
        }

        /// <summary>
        ///     True when nothing solid stands between attacker and defender.
        /// </summary>
        /// <remarks>
        ///     THE ENCOUNTER PATH IS A SECOND, INDEPENDENT DAMAGE ROUTE and it had no occlusion check at all.
        ///     UnitCombat.Attack covers the direct path, but the encounter manager resolves its own melee damage in
        ///     ResolvePendingAttack, and range plus facing are both perfectly satisfied by two units either side of
        ///     a wall - they are close, and they are looking at each other. So an attack through a wall kept landing
        ///     even after UnitCombat was fixed, because this is where the damage was actually applied.
        ///
        ///     The defender's own collider is not an obstruction: the cast would otherwise always hit the body at
        ///     the far end. Triggers are ignored so a proximity volume is not treated as cover.
        /// </remarks>
        private bool IsAttackerLineOfSightClear(Unit attacker, Unit defender)
        {
            if (attacker == null || defender == null) return false;

            var defenderTransform = defender.transform;
            if (defenderTransform == null) return true;

            var eyeOffset = Vector3.up * Mathf.Max(0f, sightCheckEyeHeight);
            var origin = attacker.transform.position + eyeOffset;
            var destination = defenderTransform.position + eyeOffset;

            if (!Physics.Linecast(origin, destination, out var hit, ~0, QueryTriggerInteraction.Ignore))
                return true;

            if (hit.collider == null) return true;

            var hitTransform = hit.collider.transform;
            return hitTransform == defenderTransform || hitTransform.IsChildOf(defenderTransform);
        }

        private static CombatResult CreateBlockedHitResult()
        {
            return new CombatResult(
                false,
                false,
                0f,
                0f,
                1f,
                1f);
        }

        private static Unit ResolveOpeningAttacker(Unit initiator, Unit target)
        {
            // A suspended (KO'd or tied) unit must not open the encounter holding the turn. The tick
            // hand-over would take it away in the same tick, but starting on the free unit keeps the
            // initiative honest and avoids a needless windup state for the suspended side.
            var initiatorSuspended = IsActingSuspended(initiator);
            var targetSuspended = IsActingSuspended(target);
            if (initiatorSuspended && !targetSuspended) return target;
            if (targetSuspended && !initiatorSuspended) return initiator;

            var initiatorInitiative = ResolveInitiative(initiator);
            var targetInitiative = ResolveInitiative(target);

            if (initiatorInitiative > targetInitiative) return initiator;

            if (targetInitiative > initiatorInitiative) return target;

            return Random.value >= 0.5f ? initiator : target;
        }

        private static int ResolveInitiative(Unit unit)
        {
            if (unit == null || unit.Stats == null) return 50;

            var stats = unit.Stats;
            return Mathf.RoundToInt(stats.Melee * 0.4f + stats.Shooting * 0.35f + stats.Strength * 0.25f);
        }
    }
}
