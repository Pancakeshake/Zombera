// JobBoard release and manual-order helpers: force-assign, release one worker, release a whole job.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        public void ForceAssign(JobId id, IReadOnlyList<long> workerIds)
        {
            if (workerIds == null || !TryGetRecord(id, out var record))
            {
                return;
            }

            ReopenIfBlocked(record);

            for (var i = 0; i < workerIds.Count; i++)
            {
                var workerId = workerIds[i];
                if (record.HasClaimBy(workerId))
                {
                    MarkForced(record, workerId);
                    continue;
                }

                if (record.FirstFreeClaim() < 0)
                {
                    break;
                }

                if (_workerToJob.ContainsKey(workerId))
                {
                    Release(workerId, InterruptReason.Preempted);
                }

                _workerRefs.TryGetValue(workerId, out var worker);
                TryOccupy(record, worker, workerId, true, out _);
            }
        }

        public bool Release(long workerId, InterruptReason reason)
        {
            if (!TryGetCurrentJob(workerId, out var record))
            {
                _workerToJob.Remove(workerId);
                return false;
            }

            var claimIndex = record.IndexOfClaim(workerId);
            if (claimIndex < 0)
            {
                _workerToJob.Remove(workerId);
                return false;
            }

            ReleaseClaimAt(record, claimIndex, reason, true, true);
            return true;
        }

        public bool ReleaseJob(JobId id, InterruptReason reason)
        {
            if (!TryGetRecord(id, out var record))
            {
                return false;
            }

            ReleaseAllClaims(record, reason, false, true);
            record.HoursWithoutProgress = 0f;
            SetState(record, JobState.Posted);
            MarkAllDirty();
            return true;
        }

        private void MarkForced(JobRecord record, long workerId)
        {
            var index = record.IndexOfClaim(workerId);
            if (index < 0)
            {
                return;
            }

            var claim = record.Claims[index];
            claim.ForceAssigned = true;
            record.Claims[index] = claim;
        }
    }
}
