// WorkerBrain lifecycle and gates. Direct Control releases the claim immediately and a release marks the
// worker dirty; a manual order is released by WorkManager, which also covers Follow.
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Core.Simulation;
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkerBrain
    {
        private void Awake()
        {
            if (squadMember == null) squadMember = GetComponent<SquadMember>();
            if (navAgent == null) navAgent = GetComponent<NavMeshAgent>();
        }

        private void OnEnable()
        {
            if (squadMember != null) squadMember.RefreshReferences();

            WorkManager.Instance?.RegisterWorkerBrain(this);
            DirectControlRegistry.Changed += OnDirectControlChanged;
            _hasClaim = false;
            _monitorTimer = 0f;
            _resumeAfterCombatHold = false;
            ResetAlertFallbackState();
        }

        private void OnDisable()
        {
            DirectControlRegistry.Changed -= OnDirectControlChanged;
            if (_hasClaim)
            {
                WorkManager.Instance?.ReleaseWorker(squadMember, InterruptReason.Died);
            }

            WorkManager.Instance?.UnregisterWorkerBrain(this);
            ClearClaim();
        }

        internal void Bind(long workerId)
        {
            _workerId = workerId;
            _hasClaim = false;
            _monitorTimer = 0f;
            _resumeAfterCombatHold = false;
            ResetAlertFallbackState();
        }

        /// <summary>Called by WorkManager for this worker's board ClaimChanged (a claim, a retarget, or a release).</summary>
        internal void HandleClaimChanged(JobId jobId)
        {
            if (jobId.IsNone)
            {
                ClearClaim();
                return;
            }

            var manager = WorkManager.Instance;
            if (manager == null || !manager.TryGetWorkerClaim(_workerId, out var claim))
            {
                ClearClaim();
                return;
            }

            _hasClaim = true;
            _monitorTimer = 0f;
            if (IsCombatHeld)
            {
                _resumeAfterCombatHold = true;
                return;
            }

            // Keep claims: Alert pauses the job, it does not release the claim, and the brain must not walk
            // to a paused claim. The Alert path takes over movement on the next Update.
            if (manager.IsWorkerClaimPaused(_workerId))
            {
                return;
            }

            MoveToClaim(in claim);
        }

        private void Update()
        {
            if (!PassesActivationGate())
            {
                return;
            }

            if (IsCombatHeld)
            {
                _resumeAfterCombatHold = true;
                return;
            }

            // Ruling 2: fall back (or hold a paused claim) before the claim monitor can walk to the claim.
            if (HandleAlert())
            {
                return;
            }

            if (_resumeAfterCombatHold)
            {
                _monitorTimer = 0f;
            }

            _monitorTimer -= Time.deltaTime;
            if (_monitorTimer > 0f)
            {
                return;
            }

            _monitorTimer = ResolveMonitorInterval();
            MonitorClaim();
        }

        private bool PassesActivationGate()
        {
            if (!IsWorldSessionActive() || squadMember == null || !squadMember.IsAvailableForOrders())
            {
                ReleaseIfDead();
                return false;
            }

            if (squadMember.Unit != null && DirectControlRegistry.IsDirectlyControlled(squadMember.Unit))
            {
                ReleaseClaim(InterruptReason.DirectControl);
                return false;
            }

            return WorkManager.Instance != null;
        }

        private void ReleaseIfDead()
        {
            if (!_hasClaim)
            {
                return;
            }

            WorkManager.Instance?.ReleaseWorker(squadMember, InterruptReason.Died);
            ClearClaim();
        }

        private float ResolveMonitorInterval()
        {
            var scaled = monitorIntervalSeconds * SimulationLod.CadenceScale(transform.position);
            return Mathf.Min(scaled, pollIntervalSeconds);
        }

        private void MonitorClaim()
        {
            var manager = WorkManager.Instance;
            if (manager == null)
            {
                return;
            }

            var boardHasClaim = manager.TryGetWorkerClaim(_workerId, out var claim);
            var brainHadClaim = _hasClaim;
            var resumingFromHold = _resumeAfterCombatHold;
            _resumeAfterCombatHold = false;

            var insideClaim = false;
            var navigationActive = false;
            if (boardHasClaim)
            {
                _hasClaim = true;
                insideClaim = IsInsideClaim(in claim);
                navigationActive = IsNavigationActive();
            }

            var action = WorkerBrainRules.Monitor(
                boardHasClaim, brainHadClaim, insideClaim, navigationActive, resumingFromHold);
            switch (action)
            {
                case WorkerBrainAction.ClearClaim:
                    ClearClaim();
                    return;
                case WorkerBrainAction.Stop:
                    StopNavigation();
                    ApplyGuardFacing(in claim, insideClaim, navigationActive);
                    return;
                case WorkerBrainAction.MoveToClaim:
                    MoveToClaim(in claim);
                    return;
            }
        }

        // A guard holding its post turns to the post's facing (or the investigate point). Combat hold has
        // already returned above, and the worker is only turned when it is inside the claim and not moving.
        private void ApplyGuardFacing(in JobClaim claim, bool insideClaim, bool navigationActive)
        {
            if (!insideClaim || navigationActive || IsCombatHeld)
            {
                return;
            }

            var manager = WorkManager.Instance;
            if (manager == null || !manager.TryGetWorkerGuardFacing(_workerId, out var yawDegrees))
            {
                return;
            }

            var controller = squadMember != null && squadMember.Unit != null
                ? squadMember.Unit.Controller
                : null;
            if (controller == null)
            {
                return;
            }

            var radians = yawDegrees * Mathf.Deg2Rad;
            var direction = new Vector3(Mathf.Sin(radians), 0f, Mathf.Cos(radians));
            controller.FacePositionInstant(controller.transform.position + direction);
        }

        private void OnDirectControlChanged(Unit unit)
        {
            var own = squadMember != null ? squadMember.Unit : null;
            if (own != null && ReferenceEquals(unit, own))
            {
                _wasDirectlyControlled = true;
                ReleaseClaim(InterruptReason.DirectControl);
                return;
            }

            if (!_wasDirectlyControlled)
            {
                return;
            }

            _wasDirectlyControlled = false;
            WorkManager.Instance?.MarkWorkerDirty(_workerId);
        }

        private void ReleaseClaim(InterruptReason reason)
        {
            if (!_hasClaim)
            {
                return;
            }

            WorkManager.Instance?.ReleaseWorker(squadMember, reason);
            ClearClaim();
        }

        private static bool IsWorldSessionActive() => WorkManager.IsWorldSessionActive();
    }
}
