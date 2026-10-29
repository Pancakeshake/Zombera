// ZombieController perception seam: target acquisition now trusts PerceptionService's awareness state.
// The distance-only path is kept verbatim for scenes/tests where the service is absent.
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Characters;
using Zombera.Perception;

namespace Zombera.AI
{
    public partial class ZombieController
    {
        [Header("Perception")] [SerializeField] [Min(0.25f)]
        private float perceptionInvestigateReissueSeconds = 2f;

        private float _nextPerceptionInvestigateAt;

        /// <summary>The target this controller last told the state machine to chase (used by the encounter guard).</summary>
        private Unit _perceptionChaseTarget;

        /// <summary>Clears this body's awareness rows so a pooled zombie starts Unaware.</summary>
        private void ResetPerceptionObserver()
        {
            _perceptionChaseTarget = null;

            var perception = PerceptionService.Instance;
            if (perception == null) return;

            perception.RemoveObserver(perception.ObserverIdOf(this));
        }

        /// <summary>
        ///     Encounter-through-wall guard. With the perception host present, an encounter needs Alerted on this
        ///     target or an existing chase of the same target (1.45 m is under a 0.2 m wall's thickness of margin).
        ///     Without the host the old distance-only behaviour is preserved exactly.
        /// </summary>
        private bool ShouldRequestEncounter(Unit nearestEnemy)
        {
            var perception = PerceptionService.Instance;
            if (perception == null) return true;
            if (unit == null || nearestEnemy == null) return false;

            var state = perception.StateOf(unit, nearestEnemy);
            var chasingSame = ReferenceEquals(_perceptionChaseTarget, nearestEnemy);
            return PerceptionEncounterGuard.Allows(state, chasingSame);
        }

        /// <summary>Sets the chase target on the state machine and remembers it for the encounter guard.</summary>
        private void SetChaseTargetTracked(Unit target)
        {
            _perceptionChaseTarget = target;
            stateMachine?.SetChaseTarget(target);
        }

        private void TryAcquireChaseTarget(Unit nearestEnemy)
        {
            if (stateMachine == null) return;

            var current = stateMachine.CurrentState;

            // AttackDoor / AttackWindow are in this list because a break is a COMMITMENT: the zombie is
            // mid-swing on something it decided to get through. Re-acquiring a target here would cancel the
            // break and send it back to Chase — where this very method runs again next tick — so the zombie
            // would oscillate against a sealed wall and never actually break in.
            if (current is ZombieState.Chase or ZombieState.Attack
                or ZombieState.AttackDoor or ZombieState.AttackWindow)
                return;

            var perception = PerceptionService.Instance;
            if (perception == null || unit == null)
            {
                TryAcquireByDistance(nearestEnemy);
                return;
            }

            TryAcquireByPerception(perception, nearestEnemy);
        }

        /// <summary>EXACT pre-perception behaviour, kept for scenes/tests where the service is absent.</summary>
        private void TryAcquireByDistance(Unit nearestEnemy)
        {
            if (nearestEnemy == null) return;

            var detectionRangeSqr = detectionRange * detectionRange;
            if ((nearestEnemy.transform.position - transform.position).sqrMagnitude > detectionRangeSqr) return;

            SetChaseTargetTracked(nearestEnemy);
            stateMachine.SetState(ZombieState.Chase);
        }

        private void TryAcquireByPerception(PerceptionService perception, Unit nearestEnemy)
        {
            var alerted = FindAlertedTarget(perception, nearestEnemy);
            if (alerted != null)
            {
                SetChaseTargetTracked(alerted);
                stateMachine.SetState(ZombieState.Chase);
                _nextPerceptionInvestigateAt = 0f;
                return;
            }

            // Suspicious/Searching is memory, not a chase: walk to the last-known point, re-issued rarely.
            // Scaled clock, so a paused session cannot burn the re-issue window; without the host, Time.time.
            var now = perception != null ? perception.GameTime : Time.time;
            if (now < _nextPerceptionInvestigateAt) return;
            if (!TryInvestigateFromPerception(perception)) return;

            _nextPerceptionInvestigateAt = now + Mathf.Max(0.25f, perceptionInvestigateReissueSeconds);
        }

        private Unit FindAlertedTarget(PerceptionService perception, Unit nearestEnemy)
        {
            if (IsAlertedOn(perception, nearestEnemy)) return nearestEnemy;

            for (var i = 0; i < _nearbyEnemyBuffer.Count; i++)
            {
                var candidate = _nearbyEnemyBuffer[i];
                if (candidate == null || candidate == nearestEnemy || !candidate.IsAlive) continue;
                if (IsAlertedOn(perception, candidate)) return candidate;
            }

            return null;
        }

        private bool IsAlertedOn(PerceptionService perception, Unit target)
        {
            return target != null && target.IsAlive && perception.StateOf(unit, target) == AwarenessState.Alerted;
        }

        private bool TryInvestigateFromPerception(PerceptionService perception)
        {
            if (perception.TryGetInvestigationPoint(this, out var point))
            {
                Investigate(point);
                return true;
            }

            if (perception.TryConsumeAnonymousNoise(this, out var noisePoint))
            {
                Investigate(noisePoint);
                return true;
            }

            return false;
        }

        private void Investigate(Vector3 point)
        {
            stateMachine.SetInvestigateTarget(point);
            stateMachine.SetState(ZombieState.Investigate);
        }
    }
}
