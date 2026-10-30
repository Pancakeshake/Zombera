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
            MoveToClaim(in claim);
        }

        private void Update()
        {
            if (!PassesActivationGate())
            {
                return;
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

            if (!manager.TryGetWorkerClaim(_workerId, out var claim))
            {
                ClearClaim();
                return;
            }

            _hasClaim = true;
            if (IsInsideClaim(in claim))
            {
                StopNavigation();
                return;
            }

            if (IsNavigationActive())
            {
                return;
            }

            MoveToClaim(in claim);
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
