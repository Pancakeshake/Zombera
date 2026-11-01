// Dirty-flag round-robin scheduler: free workers claim, and a player-set priority-1 job may preempt a
// busy worker whose current effective priority is 2 or worse. Both paths share the maxDecisions budget.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        public int RunScheduler(
            IReadOnlyList<IJobWorker> roster,
            in JobPolicyContext context,
            int maxDecisions)
        {
            _schedulerTicks++;
            _lastContext = context;
            if (maxDecisions <= 0 || roster == null || roster.Count == 0)
            {
                return 0;
            }

            if (_allDirty)
            {
                MarkRosterDirty(roster);
            }

            var count = roster.Count;
            if (_schedulerCursor < 0 || _schedulerCursor >= count)
            {
                _schedulerCursor = 0;
            }

            var start = _schedulerCursor;
            var decisions = 0;
            for (var step = 0; step < count && decisions < maxDecisions; step++)
            {
                var index = (start + step) % count;
                var worker = roster[index];
                if (worker == null)
                {
                    continue;
                }

                if (!TryConsiderWorker(worker, index, count, in context))
                {
                    continue;
                }

                decisions++;

                // TryClaimNext keeps only priority-1 candidates for a busy worker, so nothing else steals.
                TryClaimNext(worker, in context, out _);
            }

            return decisions;
        }

        private void MarkRosterDirty(IReadOnlyList<IJobWorker> roster)
        {
            for (var i = 0; i < roster.Count; i++)
            {
                if (roster[i] != null)
                {
                    _dirtyWorkers.Add(roster[i].WorkerId);
                }
            }

            _allDirty = false;
        }

        private bool TryConsiderWorker(IJobWorker worker, int index, int count, in JobPolicyContext context)
        {
            RememberWorker(worker);
            var busy = TryGetCurrentJob(worker.WorkerId, out var current);
            if (!_dirtyWorkers.Contains(worker.WorkerId))
            {
                return false;
            }

            if (busy && !MayBePreempted(current, worker, in context))
            {
                _dirtyWorkers.Remove(worker.WorkerId);
                return false;
            }

            _dirtyWorkers.Remove(worker.WorkerId);
            _schedulerCursor = (index + 1) % count;
            return true;
        }

        private bool MayBePreempted(JobRecord current, IJobWorker worker, in JobPolicyContext context)
        {
            // Keep claims: a paused job is not preempted either. The worker holds its place until Alert ends.
            if (ThreatPostureModel.IsPausedFor(context.Posture, current.Spec.ColumnId))
            {
                return false;
            }

            var claimIndex = current.IndexOfClaim(worker.WorkerId);
            if (claimIndex < 0 || current.Claims[claimIndex].ForceAssigned)
            {
                return false;
            }

            return EffectivePriorityOf(current, ProfileOf(worker), in context) >= 2;
        }
    }
}
