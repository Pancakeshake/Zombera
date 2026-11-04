// Offline-only (.NET) steady-state allocation proof: 12 workers, 500 jobs, zero managed bytes per loop.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.Tests.Jobs
{
    public sealed class AllocationTests
    {
        private const int WorkerCount = 12;
        private const int JobCount = 500;
        private const int WarmUpIterations = 300;
        private const int MeasuredIterations = 200;

        [Test]
        public void SteadyStateSchedulerWorkAndClaimsAllocateNothing()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            board.TravelCost = new FakeTravelCost();
            var roster = BuildRoster(board);
            PostJobs(board);
            var context = JobsTestKit.Context();

            for (var i = 0; i < WarmUpIterations; i++)
            {
                Step(board, roster, in context);
            }

            for (var i = 0; i < roster.Count; i++)
            {
                Assert.IsTrue(board.TryGetClaim(roster[i].WorkerId, out _), "worker " + i + " has no claim");
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                Step(board, roster, in context);
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0L, allocated,
                "a steady-state RunScheduler + AdvanceWork + TryClaimNext loop allocated " + allocated + " bytes");
        }

        private static void Step(JobBoard board, List<IJobWorker> roster, in JobPolicyContext context)
        {
            board.RunScheduler(roster, in context, WorkerCount);
            board.AdvanceWork(0.5f, roster);
            for (var i = 0; i < roster.Count; i++)
            {
                board.TryClaimNext(roster[i], in context, out _);
            }
        }

        private static List<IJobWorker> BuildRoster(JobBoard board)
        {
            var roster = new List<IJobWorker>(WorkerCount);
            for (var i = 0; i < WorkerCount; i++)
            {
                var worker = new FakeWorker(i + 1, "worker-" + (i + 1))
                    .WithLevel("strength", 10);
                worker.Position = new JobVec2(i * 12f, 0f);
                worker.IsAtWorkPoint = true;
                board.Profiles.GetOrCreate(worker.WorkerId, worker.SaveKey)
                    .SetByPlayer(JobColumns.HaulIndex, 2);
                roster.Add(worker);
            }

            return roster;
        }

        private static void PostJobs(JobBoard board)
        {
            for (var i = 0; i < JobCount; i++)
            {
                var x = (i % 25) * 9f;
                var z = (i / 25) * 9f;
                board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, x, z));
            }
        }

        [Test]
        public void SteadyStateGuardAndPatrolTicksAllocateNothing()
        {
            var board = new JobBoard();
            var guards = new GuardJobHandler();
            var patrols = new PatrolJobHandler();
            board.RegisterHandler(JobColumns.Guard, guards);
            board.RegisterHandler(JobColumns.Patrol, patrols);

            GuardPost.TryCreate(1L, 10f, 0f, 3f, 0f, 1, out var post);
            board.AddGuardPost(post);
            var waypoints = new List<PatrolWaypoint>
            {
                new(0f, 0f, 1000f),
                new(10f, 0f, 1000f),
                new(20f, 0f, 1000f)
            };
            PatrolRoute.TryCreate(2L, waypoints, true, 1, out var route);
            board.AddPatrolRoute(route);

            var guard = new FakeWorker(1L, "guard");
            var patrol = new FakeWorker(2L, "patrol");
            JobsTestKit.PlayerPriority(board, guard, JobColumns.GuardIndex, 2);
            JobsTestKit.PlayerPriority(board, patrol, JobColumns.PatrolIndex, 2);
            Assert.IsTrue(board.TryClaimNext(guard, JobsTestKit.Context(), out _));
            Assert.IsTrue(board.TryClaimNext(patrol, JobsTestKit.Context(), out _));
            guard.IsAtWorkPoint = true;
            patrol.IsAtWorkPoint = true;
            var roster = JobsTestKit.Roster(guard, patrol);

            for (var i = 0; i < WarmUpIterations; i++)
            {
                board.AdvanceWork(0.1f, roster);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                board.AdvanceWork(0.1f, roster);
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0L, allocated,
                "steady-state guard + patrol ticks allocated " + allocated + " bytes");
        }
    }
}
