// Pure guard/patrol observer policy: on-shift guards and patrollers become High (cap 4), everyone
// else Low, with range = 18 m + 12 m * Eased(Vigilance). Decisions land in a reused list and the
// Changed event fires only when the decision set actually changes.
using System;
using System.Collections.Generic;
using Zombera.Perception;

namespace Zombera.Jobs
{
    public enum GuardObserverPriority
    {
        Low = 0,
        High = 1
    }

    // What one perception push may do to squad posture. Only High (an on-shift guard/patroller)
    // may reach Alert; a Low observer's Alerted is a noise report and stops at Wary.
    public enum GuardAwarenessReaction
    {
        None = 0,
        Wary = 1,
        Suspicious = 2,
        Alerted = 3
    }

    public readonly struct GuardObserverDecision
    {
        public GuardObserverDecision(long workerId, GuardObserverPriority priority, float rangeMeters)
        {
            WorkerId = workerId;
            Priority = priority;
            RangeMeters = rangeMeters;
        }

        public long WorkerId { get; }

        public GuardObserverPriority Priority { get; }

        public float RangeMeters { get; }
    }

    public sealed class GuardObserverPolicy
    {
        public const int HighCap = 4;
        public const float BaseRangeMeters = 18f;
        public const float VigilanceRangeMeters = 12f;

        private readonly List<GuardObserverDecision> _decisions = new();
        private readonly List<GuardObserverDecision> _previous = new();

        public event Action Changed;

        public IReadOnlyList<GuardObserverDecision> Decisions => _decisions;

        public int DecisionCount => _decisions.Count;

        public GuardObserverDecision DecisionAt(int index) =>
            (uint)index < (uint)_decisions.Count ? _decisions[index] : default;

        public int HighCount
        {
            get
            {
                var count = 0;
                for (var i = 0; i < _decisions.Count; i++)
                {
                    if (_decisions[i].Priority == GuardObserverPriority.High)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        // Returns true only when the decision set changed; a stable roster raises no event.
        public bool Update(JobBoard board, IReadOnlyList<IJobWorker> roster, float gameHourNow)
        {
            _decisions.Clear();
            if (board == null || roster == null)
            {
                return PublishIfChanged();
            }

            var hour = JobPolicy.HourIndex(gameHourNow);
            var high = 0;
            for (var i = 0; i < roster.Count; i++)
            {
                var worker = roster[i];

                // The player leader is not a squad observer: the player's own senses own that view and
                // a manually set guard cell must not make the leader a High watch observer.
                if (worker == null || worker.IsPlayerLeader)
                {
                    continue;
                }

                var priority = ResolvePriority(board, worker, hour, ref high);
                var range = RangeFor(board, worker.LevelOf(JobColumns.SkillKeyAt(JobColumns.GuardIndex)));
                _decisions.Add(new GuardObserverDecision(worker.WorkerId, priority, range));
            }

            return PublishIfChanged();
        }

        public static float RangeFor(ISkillCurve curve, int vigilanceLevel)
        {
            var eased = curve != null ? curve.Eased(vigilanceLevel) : 0f;
            return BaseRangeMeters + (VigilanceRangeMeters * eased);
        }

        // The one place a perception state becomes a posture action. High + Alerted is the only path
        // to Alert; a Low observer's Alerted is a noise report (Wary), never a squad-wide pause.
        public static GuardAwarenessReaction MapAwareness(bool highPriority, AwarenessState state)
        {
            if (state == AwarenessState.Unaware)
            {
                return GuardAwarenessReaction.None;
            }

            if (highPriority)
            {
                return state == AwarenessState.Alerted
                    ? GuardAwarenessReaction.Alerted
                    : GuardAwarenessReaction.Suspicious;
            }

            return state == AwarenessState.Alerted
                ? GuardAwarenessReaction.Wary
                : GuardAwarenessReaction.None;
        }

        // Applies a mapped reaction through the board's existing seam. Kept here so the host and the
        // tests exercise the same switch; Wary deliberately goes through ReportNoise, which never
        // touches a claim or reaches Alert.
        public static void Apply(
            JobBoard board,
            GuardAwarenessReaction reaction,
            long workerId,
            JobVec2 point,
            float gameHourNow,
            string reason)
        {
            if (board == null)
            {
                return;
            }

            switch (reaction)
            {
                case GuardAwarenessReaction.Alerted:
                    board.ReportSpotted(AwarenessKind.Alerted, workerId, point, gameHourNow, reason);
                    break;
                case GuardAwarenessReaction.Suspicious:
                    board.ReportSpotted(AwarenessKind.Suspicious, workerId, point, gameHourNow, reason);
                    break;
                case GuardAwarenessReaction.Wary:
                    board.ReportNoise(gameHourNow, reason);
                    break;
            }
        }

        private static GuardObserverPriority ResolvePriority(
            JobBoard board,
            IJobWorker worker,
            int hour,
            ref int high)
        {
            if (high >= HighCap || !board.Profiles.TryGet(worker.WorkerId, out var profile))
            {
                return GuardObserverPriority.Low;
            }

            if (!DaySchedule.CanClaim(DaySchedule.SlotAt(profile.Schedule, hour)))
            {
                return GuardObserverPriority.Low;
            }

            var watches =
                profile.Effective(JobColumns.GuardIndex) > 0 ||
                profile.Effective(JobColumns.PatrolIndex) > 0;
            if (!watches)
            {
                return GuardObserverPriority.Low;
            }

            high++;
            return GuardObserverPriority.High;
        }

        private static float RangeFor(JobBoard board, int vigilanceLevel) =>
            RangeFor(board.SkillCurve, vigilanceLevel);

        private bool PublishIfChanged()
        {
            if (SameAsPrevious())
            {
                return false;
            }

            _previous.Clear();
            for (var i = 0; i < _decisions.Count; i++)
            {
                _previous.Add(_decisions[i]);
            }

            Changed?.Invoke();
            return true;
        }

        private bool SameAsPrevious()
        {
            if (_previous.Count != _decisions.Count)
            {
                return false;
            }

            for (var i = 0; i < _decisions.Count; i++)
            {
                var next = _decisions[i];
                var previous = _previous[i];
                if (next.WorkerId != previous.WorkerId ||
                    next.Priority != previous.Priority ||
                    next.RangeMeters != previous.RangeMeters)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
