// Post / cancel / complete lifecycle: idempotence, one event per transition, monotonic ids and owner keys.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class PostAndLifecycleTests
    {
        [Test]
        public void PostRaisesPostedExactlyOnce()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var states = new List<JobState>();
            board.JobStateChanged += (id, state) => states.Add(state);

            var id = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));

            Assert.AreEqual(1, states.Count);
            Assert.AreEqual(JobState.Posted, states[0]);
            Assert.IsTrue(board.TryGetJob(id, out var view));
            Assert.AreEqual(JobState.Posted, view.State);
        }

        [Test]
        public void CancelIsIdempotentAndRaisesCancelledOnce()
        {
            var handler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("build", handler);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var id = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));

            var cancelled = 0;
            board.JobStateChanged += (changed, state) =>
            {
                if (state == JobState.Cancelled)
                {
                    cancelled++;
                }
            };

            Assert.IsTrue(board.Cancel(id, "test"));
            Assert.IsFalse(board.Cancel(id, "test"));

            Assert.AreEqual(1, cancelled);
            Assert.AreEqual(1, handler.Interrupted);
            Assert.AreEqual(InterruptReason.Cancelled, handler.LastReason);
            Assert.IsFalse(board.TryGetJob(id, out _));
        }

        [Test]
        public void CompleteIsIdempotentAndRaisesDoneOnce()
        {
            var handler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("build", handler);
            var id = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));

            var done = 0;
            board.JobStateChanged += (changed, state) =>
            {
                if (state == JobState.Done)
                {
                    done++;
                }
            };

            Assert.IsTrue(board.Complete(id));
            Assert.IsFalse(board.Complete(id));

            Assert.AreEqual(1, done);
            Assert.AreEqual(1, handler.Completed);
            Assert.AreEqual(0, board.ActiveJobCount);
        }

        [Test]
        public void JobIdsAreMonotonicAndNeverReused()
        {
            var board = new JobBoard();
            var first = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            var second = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            Assert.Greater(second.Value, first.Value);

            Assert.IsTrue(board.Cancel(first, "test"));
            Assert.IsTrue(board.Complete(second));

            var third = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            var fourth = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            Assert.Greater(third.Value, second.Value);
            Assert.Greater(fourth.Value, third.Value);
            Assert.AreNotEqual(first.Value, third.Value);
            Assert.AreNotEqual(second.Value, fourth.Value);
        }

        [Test]
        public void RestoreRaisesNextJobIdAboveTheSavedMaximum()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var first = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            var second = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            var third = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            var data = board.Capture();
            data.nextJobId = 1L;

            var restored = new JobBoard();
            restored.RegisterHandler("haul", new FakeHandler());
            restored.Restore(data);

            var next = restored.Post(JobsTestKit.Spec("haul", JobColumns.Haul));
            Assert.GreaterOrEqual(next.Value, third.Value + 1L);
            Assert.Greater(next.Value, second.Value);
            Assert.Greater(next.Value, first.Value);
        }

        [Test]
        public void OwnerKeyRoundTripsAndKindsNeverCollide()
        {
            var kinds = new[]
            {
                OwnerKind.None, OwnerKind.Structure, OwnerKind.BrushOp, OwnerKind.Bill,
                OwnerKind.Board, OwnerKind.Container, OwnerKind.Hashed
            };
            var ids = new[] { 0L, 1L, 42L, 123456789L, OwnerKey.IdMask };
            var keys = new HashSet<long>();

            for (var k = 0; k < kinds.Length; k++)
            {
                for (var i = 0; i < ids.Length; i++)
                {
                    var key = OwnerKey.Pack(kinds[k], ids[i]);
                    Assert.AreEqual(kinds[k], OwnerKey.KindOf(key));
                    Assert.AreEqual(ids[i], OwnerKey.IdOf(key));
                    Assert.IsFalse(keys.Contains(key), "owner key collision at " + kinds[k] + "/" + ids[i]);
                    keys.Add(key);
                }
            }

            Assert.AreNotEqual(
                OwnerKey.Pack(OwnerKind.Structure, 42L),
                OwnerKey.Pack(OwnerKind.BrushOp, 42L));
        }
    }
}
