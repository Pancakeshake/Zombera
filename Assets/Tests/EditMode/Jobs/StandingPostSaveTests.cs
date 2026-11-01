// Save extension: guard posts, patrol routes and the patrol cursor round-trip; a pre-v2 save migrates
// to empty post lists; a restored job re-attaches to its post and a post whose job is gone re-posts it;
// a combat-held guard keeps its claim.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.Tests.Jobs
{
    public sealed class StandingPostSaveTests
    {
        [Test]
        public void PostsRoutesAndPatrolCursorSurviveARoundTrip()
        {
            var guards = new GuardJobHandler();
            var patrols = new PatrolJobHandler();
            var board = BoardWith(guards, patrols, out var post, out var route, out var guardWorker, out var patrolWorker);
            Assert.IsTrue(board.TryClaimNext(guardWorker, JobsTestKit.Context(), out _));
            Assert.IsTrue(board.TryClaimNext(patrolWorker, JobsTestKit.Context(), out _));
            patrolWorker.IsAtWorkPoint = true;
            board.AdvanceWork(1f, JobsTestKit.Roster(patrolWorker));
            Assert.IsTrue(patrols.TryGetCursor(PatrolJobOf(board, route.Id), out var cursorBefore, out _));
            Assert.AreEqual(1, cursorBefore);

            var data = board.Capture();
            var restoredGuards = new GuardJobHandler();
            var restoredPatrols = new PatrolJobHandler();
            var restored = RestoreInto(data, restoredGuards, restoredPatrols);
            var patrolJob = PatrolJobOf(restored, route.Id);

            Assert.AreEqual(1, restored.Posts.PostCount);
            Assert.AreEqual(1, restored.Posts.RouteCount);
            Assert.AreEqual(2, restored.ActiveJobCount);
            Assert.IsTrue(restoredPatrols.TryGetCursor(patrolJob, out var cursorAfter, out _));
            Assert.AreEqual(1, cursorAfter);

            var replacement = new FakeWorker(9L, "g");
            JobsTestKit.PlayerPriority(restored, replacement, JobColumns.GuardIndex, 2);
            Assert.IsTrue(restored.TryClaimNext(replacement, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(post.Point.X, claim.WorkPoint.X, 0.001f);
            Assert.AreEqual(post.Point.Z, claim.WorkPoint.Z, 0.001f);
            Assert.IsTrue(restoredGuards.TryGetFacing(replacement.WorkerId, out var facing));
            Assert.AreEqual(post.Facing, facing, 0.001f);
        }

        [Test]
        public void RestoreBeforeHandlersBindsWhenTheHandlerRegistersLater()
        {
            var board = BoardWith(new GuardJobHandler(), new PatrolJobHandler(), out var post, out _,
                out _, out _);
            var data = board.Capture();

            var restored = new JobBoard();
            restored.Restore(data);
            Assert.AreEqual(1, restored.Posts.PostCount);

            var lateGuard = new GuardJobHandler();
            restored.RegisterHandler(JobColumns.Guard, lateGuard);

            var replacement = new FakeWorker(9L, "late");
            JobsTestKit.PlayerPriority(restored, replacement, JobColumns.GuardIndex, 2);
            Assert.IsTrue(restored.TryClaimNext(replacement, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(post.Point.X, claim.WorkPoint.X, 0.001f);
            Assert.IsTrue(lateGuard.TryGetFacing(replacement.WorkerId, out var facing));
            Assert.AreEqual(post.Facing, facing, 0.001f);
        }

        [Test]
        public void OldSaveMigratesToEmptyPostLists()
        {
            var data = new JobBoardSaveData
            {
                version = 1,
                guardPosts = null,
                patrolRoutes = null,
                patrolCursors = null
            };

            var board = new JobBoard();
            board.Restore(data);

            Assert.AreEqual(JobBoardSaveData.CurrentVersion, data.version);
            Assert.AreEqual(0, board.Posts.PostCount);
            Assert.AreEqual(0, board.Posts.RouteCount);
            Assert.IsNotNull(data.guardPosts);
            Assert.IsNotNull(data.patrolRoutes);
        }

        [Test]
        public void PostWhoseJobIsGoneRepostsItsStandingJob()
        {
            var guards = new GuardJobHandler();
            var board = BoardWith(guards, new PatrolJobHandler(), out var post, out _, out _, out _);
            var data = board.Capture();
            RemoveJobsOfType(data, JobColumns.Guard);

            var restored = RestoreInto(data, new GuardJobHandler(), new PatrolJobHandler());

            Assert.AreEqual(1, restored.Posts.PostCount);
            Assert.AreEqual(2, restored.ActiveJobCount);
            Assert.IsTrue(restored.Posts.TryGetPostJob(post.Id, out var reposted));
            Assert.IsTrue(restored.TryGetJob(reposted, out _));
        }

        [Test]
        public void HeldWorkerOnAGuardJobKeepsItsClaim()
        {
            var guards = new GuardJobHandler();
            var board = BoardWith(guards, new PatrolJobHandler(), out _, out _, out var guardWorker, out _);
            Assert.IsTrue(board.TryClaimNext(guardWorker, JobsTestKit.Context(), out var claim));
            guardWorker.IsHeldForCombat = true;
            guardWorker.IsAtWorkPoint = true;

            board.AdvanceWork(60f, JobsTestKit.Roster(guardWorker));

            Assert.IsTrue(board.TryGetClaim(guardWorker.WorkerId, out var held));
            Assert.AreEqual(claim.Id, held.Id);
            Assert.AreEqual(claim.WorkPoint.X, held.WorkPoint.X, 0.001f);
        }

        private static JobBoard BoardWith(
            GuardJobHandler guards,
            PatrolJobHandler patrols,
            out GuardPost post,
            out PatrolRoute route,
            out FakeWorker guardWorker,
            out FakeWorker patrolWorker)
        {
            var board = new JobBoard();
            board.RegisterHandler(JobColumns.Guard, guards);
            board.RegisterHandler(JobColumns.Patrol, patrols);
            GuardPost.TryCreate(41L, 10f, 0f, 3f, 90f, 2, out post);
            board.AddGuardPost(post);
            var waypoints = new List<PatrolWaypoint>
            {
                new(0f, 0f, 0.25f),
                new(10f, 0f, 0.25f),
                new(20f, 0f, 0.25f)
            };
            PatrolRoute.TryCreate(42L, waypoints, true, 1, out route);
            board.AddPatrolRoute(route);
            guardWorker = new FakeWorker(1L, "g");
            patrolWorker = new FakeWorker(2L, "p");
            JobsTestKit.PlayerPriority(board, guardWorker, JobColumns.GuardIndex, 2);
            JobsTestKit.PlayerPriority(board, patrolWorker, JobColumns.PatrolIndex, 2);
            return board;
        }

        private static JobBoard RestoreInto(
            JobBoardSaveData data,
            GuardJobHandler guards,
            PatrolJobHandler patrols)
        {
            var board = new JobBoard();
            board.RegisterHandler(JobColumns.Guard, guards);
            board.RegisterHandler(JobColumns.Patrol, patrols);
            board.Restore(data);
            return board;
        }

        private static JobId PatrolJobOf(JobBoard board, long routeId) =>
            board.Posts.TryGetRouteJob(routeId, out var jobId) ? jobId : JobId.None;

        private static void RemoveJobsOfType(JobBoardSaveData data, string columnId)
        {
            for (var i = data.jobs.Count - 1; i >= 0; i--)
            {
                if (data.jobs[i] != null && data.jobs[i].columnId == columnId)
                {
                    data.jobs.RemoveAt(i);
                }
            }
        }
    }
}
