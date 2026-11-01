// Patrol routes: dwell timing, closed wrap, open ping-pong, interrupt cursor retention, nearest-waypoint
// resume and waypoint-count validation.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.Tests.Jobs
{
    public sealed class PatrolJobTests
    {
        [Test]
        public void DwellCompletesBeforeTheLegRetargets()
        {
            var fixture = PatrolSetup(closed: false, dwell: 5f);
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.Worker, JobsTestKit.Context(), out var start));
            Assert.AreEqual(0f, start.WorkPoint.X, 0.001f);
            fixture.Worker.IsAtWorkPoint = true;

            fixture.Board.AdvanceWork(4f, JobsTestKit.Roster(fixture.Worker));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.Worker.WorkerId, out var dwelling));
            Assert.AreEqual(0f, dwelling.WorkPoint.X, 0.001f, "the leg must not retarget before its dwell");

            fixture.Board.AdvanceWork(1f, JobsTestKit.Roster(fixture.Worker));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.Worker.WorkerId, out var moved));
            Assert.AreEqual(10f, moved.WorkPoint.X, 0.001f, "the leg retargets when the dwell is spent");
        }

        [Test]
        public void ClosedRouteWrapsFromTheLastWaypointToTheFirst()
        {
            var fixture = PatrolSetup(closed: true, dwell: 0.25f);
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.Worker, JobsTestKit.Context(), out _));
            fixture.Worker.IsAtWorkPoint = true;

            AssertNextX(fixture, 10f);
            AssertNextX(fixture, 20f);
            AssertNextX(fixture, 0f);
            AssertNextX(fixture, 10f);
        }

        [Test]
        public void OpenRoutePingPongsInsteadOfWrapping()
        {
            var fixture = PatrolSetup(closed: false, dwell: 0.25f);
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.Worker, JobsTestKit.Context(), out _));
            fixture.Worker.IsAtWorkPoint = true;

            AssertNextX(fixture, 10f);
            AssertNextX(fixture, 20f);
            AssertNextX(fixture, 10f);
            AssertNextX(fixture, 0f);
            AssertNextX(fixture, 10f);
        }

        [Test]
        public void InterruptKeepsTheJobCursor()
        {
            var fixture = PatrolSetup(closed: false, dwell: 0.25f);
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.Worker, JobsTestKit.Context(), out _));
            fixture.Worker.IsAtWorkPoint = true;
            AssertNextX(fixture, 10f);

            Assert.IsTrue(fixture.Board.Release(fixture.Worker.WorkerId, InterruptReason.Encounter));

            Assert.IsTrue(fixture.Handler.TryGetCursor(fixture.Job, out var cursor, out var direction));
            Assert.AreEqual(1, cursor);
            Assert.AreEqual(1, direction);
        }

        [Test]
        public void ReClaimResumesAtTheNearestWaypointToTheWorker()
        {
            var fixture = PatrolSetup(closed: false, dwell: 0.25f);
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.Worker, JobsTestKit.Context(), out _));
            fixture.Worker.IsAtWorkPoint = true;
            AssertNextX(fixture, 10f);
            Assert.IsTrue(fixture.Board.Release(fixture.Worker.WorkerId, InterruptReason.Encounter));

            fixture.Worker.Position = new JobVec2(19f, 0f);
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.Worker, JobsTestKit.Context(), out var resumed));

            Assert.AreEqual(20f, resumed.WorkPoint.X, 0.001f, "a re-claim starts from the nearest waypoint");
            Assert.IsTrue(fixture.Handler.TryGetCursor(fixture.Job, out var cursor, out _));
            Assert.AreEqual(2, cursor);
        }

        [Test]
        public void ZeroOrThirteenWaypointsAreRefused()
        {
            Assert.IsFalse(PatrolRoute.TryCreate(
                1L, new List<PatrolWaypoint>(), false, 1, out _));

            var thirteen = new List<PatrolWaypoint>();
            for (var i = 0; i < 13; i++)
            {
                thirteen.Add(new PatrolWaypoint(i, 0f, 1f));
            }

            Assert.IsFalse(PatrolRoute.TryCreate(1L, thirteen, true, 1, out _));

            var twelve = new List<PatrolWaypoint>();
            for (var i = 0; i < 12; i++)
            {
                twelve.Add(new PatrolWaypoint(i, 0f, 0f));
            }

            Assert.IsTrue(PatrolRoute.TryCreate(1L, twelve, true, 1, out var route));
            Assert.AreEqual(12, route.WaypointCount);
            Assert.AreEqual(PatrolWaypoint.MinDwellMinutes, route.WaypointAt(0).DwellMinutes, 0.0001f);
        }

        private static void AssertNextX(PatrolScenario fixture, float expectedX)
        {
            fixture.Board.AdvanceWork(1f, JobsTestKit.Roster(fixture.Worker));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.Worker.WorkerId, out var claim));
            Assert.AreEqual(expectedX, claim.WorkPoint.X, 0.001f);
        }

        private static PatrolScenario PatrolSetup(bool closed, float dwell)
        {
            var waypoints = new List<PatrolWaypoint>
            {
                new(0f, 0f, dwell),
                new(10f, 0f, dwell),
                new(20f, 0f, dwell)
            };
            Assert.IsTrue(PatrolRoute.TryCreate(21L, waypoints, closed, 1, out var route));

            var board = new JobBoard();
            var handler = new PatrolJobHandler();
            board.RegisterHandler(JobColumns.Patrol, handler);
            var job = board.AddPatrolRoute(route);
            var worker = new FakeWorker(1L, "patrol");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.PatrolIndex, 2);
            return new PatrolScenario(board, handler, job, worker);
        }

        private sealed class PatrolScenario
        {
            public PatrolScenario(
                JobBoard board,
                PatrolJobHandler handler,
                JobId job,
                FakeWorker worker)
            {
                Board = board;
                Handler = handler;
                Job = job;
                Worker = worker;
            }

            public JobBoard Board { get; }

            public PatrolJobHandler Handler { get; }

            public JobId Job { get; }

            public FakeWorker Worker { get; }
        }
    }
}
