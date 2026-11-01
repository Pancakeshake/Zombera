// End-to-end recovery on the default Any schedule: a worker reaches the 1.0 stop, holds the 0.7 hysteresis,
// rests at the ground rate and claims again. Also proves orders and movement keep it out of rest.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class FatigueRecoveryTests
    {
        [Test]
        public void AnyScheduleWorkerStopsAtOneRestsBelowPointSevenAndClaimsAgain()
        {
            var board = new JobBoard();
            var handler = new FakeHandler();
            board.RegisterHandler("haul", handler);
            var worker = new RestingTestWorker(board);
            var profile = JobsTestKit.Profile(board, worker);
            profile.Schedule = DaySchedule.AnyTime();
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));

            var roster = JobsTestKit.Roster(worker);
            var context = JobsTestKit.Context(12f);
            Assert.IsTrue(board.TryClaimNext(worker, in context, out _), "the worker claims before it is tired");

            // Awake for 16 h: fatigue reaches 1.0 and the held claim is released as today.
            board.AdvanceWork(16f * 60f, roster);
            Assert.AreEqual(1f, profile.Fatigue01, 0.0001f);
            Assert.IsTrue(profile.FatigueStopped);
            Assert.IsFalse(board.TryGetClaim(worker.WorkerId, out _), "the claim is released at the stop");
            Assert.AreEqual(1, handler.Interrupted);
            Assert.AreEqual(InterruptReason.ShiftEnd, handler.LastReason);
            Assert.IsTrue(worker.IsSleeping, "a stopped Any-schedule worker now rests");
            Assert.IsFalse(worker.EligibleNow);

            // The scheduler runs every tick and consumes the dirty flag even when it cannot claim.
            board.RunScheduler(roster, in context, 2);
            Assert.IsFalse(board.TryGetClaim(worker.WorkerId, out _));

            // Two ground hours take it to 0.8; 0.8 is still above the resume threshold.
            board.AdvanceWork(60f, roster);
            board.RunScheduler(roster, in context, 2);
            board.AdvanceWork(60f, roster);
            board.RunScheduler(roster, in context, 2);
            Assert.AreEqual(0.8f, profile.Fatigue01, 0.0001f);
            Assert.IsTrue(profile.FatigueStopped, "0.8 is still at or above 0.7");
            Assert.IsTrue(worker.IsSleeping);
            Assert.IsFalse(worker.EligibleNow);

            // A third ground hour lands just under 0.7: the stop clears, the board re-wakes the worker and it
            // claims again despite the earlier failed scheduler passes.
            board.AdvanceWork(60f, roster);
            Assert.Less(profile.Fatigue01, FatigueModel.ResumeThreshold);
            Assert.IsFalse(profile.FatigueStopped);
            Assert.IsFalse(worker.IsSleeping);
            Assert.IsTrue(worker.EligibleNow);

            board.RunScheduler(roster, in context, 2);
            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out _), "the recovered worker claims again");
        }

        [Test]
        public void OrderedOrMovingFatigueStoppedWorkerDoesNotRest()
        {
            var board = new JobBoard();
            var worker = new RestingTestWorker(board);
            var profile = JobsTestKit.Profile(board, worker);
            profile.Schedule = DaySchedule.AnyTime();
            profile.Fatigue01 = 1f;
            profile.FatigueStopped = true;

            Assert.IsTrue(worker.IsSleeping);

            worker.HasManualOrder = true;
            Assert.IsFalse(worker.IsSleeping, "a manual order keeps the member working");

            worker.HasManualOrder = false;
            worker.IsMoving = true;
            Assert.IsFalse(worker.IsSleeping, "a moving member is not resting");

            worker.IsMoving = false;
            Assert.IsTrue(worker.IsSleeping);
        }

        private sealed class RestingTestWorker : IJobWorker
        {
            private readonly JobBoard _board;

            public RestingTestWorker(JobBoard board)
            {
                _board = board;
            }

            public bool HasManualOrder { get; set; }

            public bool IsMoving { get; set; }

            public bool IsFightingNow { get; set; }

            public long WorkerId => 1L;

            public string SaveKey => "any";

            public JobVec2 Position => JobVec2.Zero;

            public bool IsPlayerLeader => false;

            public bool EligibleNow =>
                !HasManualOrder &&
                !IsMoving &&
                !IsHeldForCombat &&
                !IsFightingNow &&
                !IsDirectlyControlled &&
                !IsSleeping;

            public bool IsHeldForCombat { get; set; }

            public bool IsDirectlyControlled { get; set; }

            public bool IsAtWorkPoint => true;

            public bool IsSleeping
            {
                get
                {
                    if (!_board.Profiles.TryGet(WorkerId, out var profile))
                    {
                        return false;
                    }

                    // The fixture is on an Any schedule, so no hour is a Sleep slot.
                    return FatigueRestRules.IsResting(
                        inSleepSlot: false,
                        fatigueStopped: profile.FatigueStopped,
                        hasManualOrder: HasManualOrder,
                        isMoving: IsMoving,
                        isFighting: IsFightingNow,
                        isHeldForCombat: IsHeldForCombat,
                        isDirectlyControlled: IsDirectlyControlled);
                }
            }

            public bool IsInBed => false;

            public float BodyWorkMultiplier => 1f;

            public int LevelOf(string skillKey) => 0;

            public bool CanUseColumn(string columnId) => true;
        }
    }
}
