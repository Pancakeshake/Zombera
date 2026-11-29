// Candidate collector and comparator: priority band, straight-line top-K, travel cost, skill, oldest id.
using System;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        private int CollectCandidates(
            IJobWorker worker,
            MemberJobProfile profile,
            in JobPolicyContext context,
            bool busy,
            long currentJobId)
        {
            var count = 0;
            var bestPriority = int.MaxValue;
            for (var slot = 0; slot < _slots.Count; slot++)
            {
                var record = _slots[slot];
                if (!IsCandidate(record, worker, profile, in context, busy, currentJobId))
                {
                    continue;
                }

                var priority = PriorityOf(record, profile, in context, ColumnIndexOf(record.Spec));
                if (priority < bestPriority)
                {
                    bestPriority = priority;
                    count = 0;
                }
                else if (priority > bestPriority)
                {
                    continue;
                }

                count = InsertCandidate(count, slot, record.Id.Value, record.Spec.Position.DistanceSq(worker.Position));
            }

            return count;
        }

        private bool IsCandidate(
            JobRecord record,
            IJobWorker worker,
            MemberJobProfile profile,
            in JobPolicyContext context,
            bool busy,
            long currentJobId)
        {
            if (!IsLiveCandidate(record, currentJobId))
            {
                return false;
            }

            // A job this worker cannot reach sits out its cooldown here, so it holds neither a prefilter slot
            // nor the best priority band against work the worker can reach.
            if (IsMarkedUnreachable(worker.WorkerId, record.Id.Value))
            {
                return false;
            }

            var column = ColumnIndexOf(record.Spec);
            if (!CanUseColumn(worker, profile, column, record.Spec.ColumnId))
            {
                return false;
            }

            if (!PassesMinLevel(worker, in record.Spec))
            {
                return false;
            }

            if (!PassesFilters(record, profile, in context, worker.WorkerId))
            {
                return false;
            }

            if (busy && PriorityOf(record, profile, in context, column) != 1)
            {
                return false;
            }

            if (!HandlerCanStart(record, worker))
            {
                return false;
            }

            ReopenIfBlocked(record);
            return true;
        }

        // A pass whose candidates were all unreachable marks them, so the next pass reaches the work behind
        // them. Bounded so one claim estimates travel to at most MaxPickPasses * PrefilterCount jobs.
        private const int MaxPickPasses = 4;

        private int PickCandidate(
            IJobWorker worker,
            MemberJobProfile profile,
            in JobPolicyContext context,
            bool busy,
            long currentJobId)
        {
            for (var pass = 0; pass < MaxPickPasses; pass++)
            {
                var count = CollectCandidates(worker, profile, in context, busy, currentJobId);
                if (count == 0)
                {
                    return -1;
                }

                var chosenSlot = ChooseCandidate(worker, count);
                if (chosenSlot >= 0)
                {
                    return chosenSlot;
                }
            }

            return -1;
        }

        private bool IsMarkedUnreachable(long workerId, long jobId)
        {
            return _unreachableUntil.TryGetValue(new WorkerJobKey(workerId, jobId), out var until)
                && until > _schedulerTicks;
        }

        private static bool IsLiveCandidate(JobRecord record, long currentJobId)
        {
            if (record == null || record.AwaitingOwner || record.Id.Value == currentJobId)
            {
                return false;
            }

            return record.FirstFreeClaim() >= 0 && !string.IsNullOrEmpty(record.Spec.ColumnId);
        }

        private static bool CanUseColumn(
            IJobWorker worker,
            MemberJobProfile profile,
            int column,
            string columnId) =>
            column >= 0 && profile.Effective(column) != 0 && worker.CanUseColumn(columnId);

        // A positive MinLevel hides the job from members below it. ForceAssign is a manual order and
        // does not pass through here.
        private static bool PassesMinLevel(IJobWorker worker, in JobSpec spec)
        {
            if (spec.MinLevel <= 0)
            {
                return true;
            }

            var skillKey = SkillKeyOf(in spec);
            return !string.IsNullOrEmpty(skillKey) && worker.LevelOf(skillKey) >= spec.MinLevel;
        }

        private bool PassesFilters(
            JobRecord record,
            MemberJobProfile profile,
            in JobPolicyContext context,
            long workerId) =>
            !ThreatPostureModel.IsPausedFor(context.Posture, record.Spec.ColumnId) &&
            JobPolicy.PassesLeash(in context, profile.Leash, record.Spec.Position) &&
            JobPolicy.PassesQuietHours(in context, record.Spec.Noise) &&
            PassesNightRule(in context, record, workerId);

        private int PriorityOf(
            JobRecord record,
            MemberJobProfile profile,
            in JobPolicyContext context,
            int column)
        {
            var stored = profile.Effective(column);
            var effective = ThreatPostureModel.EffectivePriorityFor(
                context.Posture,
                record.Spec.ColumnId,
                stored,
                profile.IsPlayerSet(column));
            return ApplyPriorityBias(effective, record.Spec.PriorityBias);
        }

        private bool HandlerCanStart(JobRecord record, IJobWorker worker)
        {
            if (!TryGetHandler(record.Spec.TypeId, out var handler))
            {
                return false;
            }

            var view = record.View();
            return handler.CanStart(worker, in view);
        }

        private void ReopenIfBlocked(JobRecord record)
        {
            if (record.State != JobState.Blocked)
            {
                return;
            }

            record.HoursWithoutProgress = 0f;
            SetState(record, JobState.Posted);
        }

        private bool PassesNightRule(in JobPolicyContext context, JobRecord record, long workerId) =>
            PassesNightRuleAt(context, record.Spec.ColumnId, record.Spec.Outdoor, record.Spec.Position, workerId);

        private bool PassesNightRuleAt(
            in JobPolicyContext context,
            string columnId,
            bool outdoor,
            JobVec2 point,
            long workerId)
        {
            if (!context.IsNight || !outdoor || JobColumns.IsGuardOrPatrol(columnId))
            {
                return true;
            }

            if (HasBuddy(point, workerId))
            {
                return true;
            }

            return LightQuery != null && LightQuery.IsLit(point);
        }

        private bool HasBuddy(JobVec2 point, long excludeWorkerId)
        {
            var limitSq = JobPolicy.NightBuddyRadius * JobPolicy.NightBuddyRadius;
            foreach (var pair in _workerToJob)
            {
                if (pair.Key == excludeWorkerId)
                {
                    continue;
                }

                if (_lastPositions.TryGetValue(pair.Key, out var position) &&
                    position.DistanceSq(point) <= limitSq)
                {
                    return true;
                }
            }

            return false;
        }

        private int ChooseCandidate(IJobWorker worker, int count)
        {
            var bestSlot = -1;
            var bestMeters = float.MaxValue;
            var bestLevel = int.MinValue;
            var bestId = long.MaxValue;

            for (var i = 0; i < count; i++)
            {
                var slot = _bestSlots[i];
                var record = _slots[slot];
                if (record == null)
                {
                    continue;
                }

                var estimate = EstimateTravel(worker, record.Spec.Position);
                if (!estimate.Reachable)
                {
                    _unreachableUntil[new WorkerJobKey(worker.WorkerId, record.Id.Value)] = _schedulerTicks + 20;
                    continue;
                }

                var skillKey = SkillKeyOf(in record.Spec);
                var level = string.IsNullOrEmpty(skillKey) ? 0 : worker.LevelOf(skillKey);
                if (!IsBetterChoice(estimate.Meters, level, record.Id.Value, bestMeters, bestLevel, bestId))
                {
                    continue;
                }

                bestSlot = slot;
                bestMeters = estimate.Meters;
                bestLevel = level;
                bestId = record.Id.Value;
            }

            return bestSlot;
        }

        private TravelEstimate EstimateTravel(IJobWorker worker, JobVec2 target)
        {
            if (TravelCost != null)
            {
                return TravelCost.Estimate(worker.WorkerId, worker.Position, target);
            }

            var meters = worker.Position.Distance(target);
            return new TravelEstimate(meters, meters / 1.4f, true);
        }

        private static bool IsBetterChoice(
            float meters,
            int level,
            long id,
            float bestMeters,
            int bestLevel,
            long bestId)
        {
            if (meters < bestMeters)
            {
                return true;
            }

            if (meters > bestMeters)
            {
                return false;
            }

            if (level != bestLevel)
            {
                return level > bestLevel;
            }

            return id < bestId;
        }

        private int InsertCandidate(int count, int slot, long jobId, float distanceSq)
        {
            var full = count >= PrefilterCount;
            if (full &&
                (distanceSq > _bestDistances[count - 1] ||
                 (distanceSq == _bestDistances[count - 1] && jobId > _bestIds[count - 1])))
            {
                return count;
            }

            var position = full ? count - 1 : count;
            if (!full)
            {
                count++;
            }

            while (position > 0 &&
                   (distanceSq < _bestDistances[position - 1] ||
                    (distanceSq == _bestDistances[position - 1] && jobId < _bestIds[position - 1])))
            {
                _bestDistances[position] = _bestDistances[position - 1];
                _bestSlots[position] = _bestSlots[position - 1];
                _bestIds[position] = _bestIds[position - 1];
                position--;
            }

            _bestDistances[position] = distanceSq;
            _bestSlots[position] = slot;
            _bestIds[position] = jobId;
            return count;
        }
    }
}
