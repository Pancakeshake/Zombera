// Claim selection and preemption, work-point claims, and the shared reservation release helpers for JobBoard.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        public bool TryClaimNext(IJobWorker worker, in JobPolicyContext context, out JobClaim claim)
        {
            claim = default;
            if (worker == null)
            {
                return false;
            }

            RememberWorker(worker);
            _lastContext = context;
            var profile = ProfileOf(worker);
            if (!CanClaimNow(worker, profile, in context))
            {
                return false;
            }

            var busy = TryGetActiveCurrent(worker, out var currentRecord, out var currentClaimIndex);
            if (busy && currentRecord.Claims[currentClaimIndex].ForceAssigned)
            {
                return false;
            }

            if (busy && EffectivePriorityOf(currentRecord, profile, in context) <= 1)
            {
                return false;
            }

            var currentJobId = busy ? currentRecord.Id.Value : 0L;
            var chosenSlot = PickCandidate(worker, profile, in context, busy, currentJobId);
            if (chosenSlot < 0)
            {
                return false;
            }

            var chosen = _slots[chosenSlot];
            if (busy && chosen.Id.Value != currentJobId)
            {
                Release(worker.WorkerId, InterruptReason.Preempted);
            }

            if (!TryOccupy(chosen, worker, worker.WorkerId, false, out claim))
            {
                return false;
            }

            _dirtyWorkers.Remove(worker.WorkerId);
            return true;
        }

        private bool CanClaimNow(IJobWorker worker, MemberJobProfile profile, in JobPolicyContext context)
        {
            if (!worker.EligibleNow || !FatigueModel.MayClaim(profile))
            {
                return false;
            }

            var hour = JobPolicy.HourIndex(context.Hour);
            return DaySchedule.CanClaim(DaySchedule.SlotAt(profile.Schedule, hour));
        }

        private bool TryGetActiveCurrent(IJobWorker worker, out JobRecord record, out int claimIndex)
        {
            record = null;
            claimIndex = -1;
            if (!TryGetCurrentJob(worker.WorkerId, out var current))
            {
                return false;
            }

            var index = current.IndexOfClaim(worker.WorkerId);
            if (index < 0)
            {
                return false;
            }

            record = current;
            claimIndex = index;
            return true;
        }

        public bool TryGetClaim(long workerId, out JobClaim claim)
        {
            claim = default;
            if (!TryGetCurrentJob(workerId, out var record))
            {
                return false;
            }

            var claimIndex = record.IndexOfClaim(workerId);
            if (claimIndex < 0)
            {
                return false;
            }

            var slot = record.Claims[claimIndex];
            claim = new JobClaim(record.Id, slot.WorkPoint, slot.Radius);
            return true;
        }

        // Keep claims: true when this worker's claim sits on a column that Alert has paused.
        public bool IsClaimPaused(long workerId) =>
            TryGetClaim(workerId, out var claim) &&
            TryGetRecord(claim.Id, out var record) &&
            ThreatPostureModel.IsPausedFor(Posture, record.Spec.ColumnId);

        public bool Unblock(JobId id)
        {
            if (!TryGetRecord(id, out var record) || record.State != JobState.Blocked)
            {
                return false;
            }

            record.HoursWithoutProgress = 0f;
            SetState(record, JobState.Posted);
            MarkAllDirty();
            return true;
        }

        private bool TryOccupy(
            JobRecord record,
            IJobWorker worker,
            long workerId,
            bool forceAssigned,
            out JobClaim claim)
        {
            claim = default;
            var claimIndex = record.FirstFreeClaim();
            if (claimIndex < 0)
            {
                return false;
            }

            var point = record.Spec.Position;
            var radius = record.Spec.Radius;
            if (worker != null && TryGetHandler(record.Spec.TypeId, out var handler))
            {
                var view = record.View();
                if (handler.TryGetWorkPoint(worker, in view, out var workPoint, out var workRadius))
                {
                    point = workPoint;
                    radius = workRadius;
                }
            }

            record.Claims[claimIndex] = new ClaimSlot
            {
                Occupied = true,
                WorkerId = workerId,
                WorkPoint = point,
                Radius = radius,
                ForceAssigned = forceAssigned
            };

            _workerToJob[workerId] = record.Id.Value;
            if (record.State == JobState.Posted)
            {
                SetState(record, JobState.Reserved);
            }

            ClaimChanged?.Invoke(workerId, record.Id);
            claim = new JobClaim(record.Id, point, radius);
            return true;
        }

        private void ReleaseClaimAt(
            JobRecord record,
            int claimIndex,
            InterruptReason reason,
            bool updateState,
            bool notifyHandler)
        {
            var claim = record.Claims[claimIndex];
            if (!claim.Occupied)
            {
                return;
            }

            if (notifyHandler &&
                _workerRefs.TryGetValue(claim.WorkerId, out var worker) &&
                TryGetHandler(record.Spec.TypeId, out var handler))
            {
                var view = record.View();
                handler.OnInterrupted(worker, in view, reason);
            }

            record.Claims[claimIndex] = default;
            _workerToJob.Remove(claim.WorkerId);
            ClaimChanged?.Invoke(claim.WorkerId, JobId.None);
            MarkDirty(claim.WorkerId);

            // A freed slot makes the job claimable again: wake members whose priority-1 cell could preempt.
            MarkAllDirty();

            if (updateState && !record.HasClaims && record.State != JobState.Blocked)
            {
                SetState(record, JobState.Posted);
            }
        }

        private void ReleaseAllClaims(
            JobRecord record,
            InterruptReason reason,
            bool updateState,
            bool notifyHandler)
        {
            for (var i = 0; i < record.Claims.Length; i++)
            {
                if (record.Claims[i].Occupied)
                {
                    ReleaseClaimAt(record, i, reason, updateState, notifyHandler);
                }
            }

            if (updateState && !record.HasClaims && record.State != JobState.Blocked)
            {
                SetState(record, JobState.Posted);
            }
        }

        private bool TryGetCurrentJob(long workerId, out JobRecord record)
        {
            record = null;
            return _workerToJob.TryGetValue(workerId, out var jobId) &&
                   TryGetRecord(new JobId(jobId), out record);
        }

        private int EffectivePriorityOf(JobRecord record, MemberJobProfile profile, in JobPolicyContext context)
        {
            var column = ColumnIndexOf(record.Spec);
            if (column < 0)
            {
                return 0;
            }

            var stored = profile.Effective(column);
            if (stored == 0)
            {
                // A switched-off column must never pin its worker, so it ranks below every priority.
                return int.MaxValue;
            }

            return PriorityOf(record, profile, in context, column);
        }

        // The exact bias rule the comparator uses: a clamp to 2..4 that can never manufacture a priority 1.
        public static int ApplyPriorityBias(int effective, int priorityBias)
        {
            if (effective <= 0)
            {
                return 0;
            }

            if (effective == 1)
            {
                return 1;
            }

            var value = effective + priorityBias;
            if (value < 2)
            {
                return 2;
            }

            return value > 4 ? 4 : value;
        }

        private void RememberWorker(IJobWorker worker)
        {
            _workerRefs[worker.WorkerId] = worker;
            _lastPositions[worker.WorkerId] = worker.Position;
        }
    }
}
