// Finding 4: a profile restored under the saved UnitId must land on that member even when the roster
// facts were created before the id was assigned. A claim survives, a member joining later still adopts
// its row, a member with no row gets defaults, and one saved row has one owner.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class ProfileRebindTests
    {
        [Test]
        public void RebindAfterRestoreAdoptsTheSavedRow()
        {
            var book = new JobProfileBook();
            book.GetOrCreate(7L, "fresh-guid");
            var saved = new MemberJobProfile();
            saved.Priorities[JobColumns.ConstructIndex] = 2;
            book.AddPending("saved-id", saved);

            Assert.IsTrue(book.RebindWorker(7L, "saved-id"), "the worker's key changed");

            Assert.IsTrue(book.TryGet(7L, out var profile));
            Assert.AreSame(saved, profile, "the restored row did not reach the member");
            Assert.IsFalse(book.TryGetPending("saved-id", out _), "the restored row stayed pending");
            Assert.IsTrue(book.TryGetSaveKey(7L, out var key));
            Assert.AreEqual("saved-id", key);
        }

        [Test]
        public void MemberJoiningAfterRestoreGetsItsSavedRow()
        {
            var book = new JobProfileBook();
            var saved = new MemberJobProfile();
            book.AddPending("late-id", saved);

            Assert.AreSame(saved, book.GetOrCreate(9L, "late-id"));
            Assert.IsFalse(book.TryGetPending("late-id", out _));
        }

        [Test]
        public void MemberWithNoSavedRowGetsDefaults()
        {
            var book = new JobProfileBook();
            var other = new MemberJobProfile();
            book.AddPending("someone-else", other);

            var worker = new FakeWorker(3L, "no-row");
            var profile = book.GetOrCreate(worker.WorkerId, worker.SaveKey);
            PriorityDefaults.Generate(worker, JobsTestKit.Roster(worker), profile);

            Assert.AreNotSame(other, profile);
            Assert.IsTrue(book.TryGetPending("someone-else", out _), "another member's row stays pending");
            Assert.AreEqual(
                PriorityDefaults.DefaultForUnskilled(JobColumns.ConstructIndex),
                profile.Priorities[JobColumns.ConstructIndex]);
        }

        [Test]
        public void RebindKeepsTheClaimOnTheBoard()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            var worker = new FakeWorker(1L, "fresh-guid");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));

            var saved = new MemberJobProfile();
            board.Profiles.AddPending("saved-id", saved);
            board.Profiles.RebindWorker(worker.WorkerId, "saved-id");

            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var after), "rebinding dropped the claim");
            Assert.AreEqual(claim.Id, after.Id);
            Assert.AreSame(saved, board.Profiles.GetOrCreate(worker.WorkerId, "saved-id"));
        }

        [Test]
        public void OneSavedRowIsNeverSharedByTwoMembers()
        {
            var book = new JobProfileBook();
            var saved = new MemberJobProfile();
            book.AddPending("saved-id", saved);
            Assert.AreSame(saved, book.GetOrCreate(1L, "saved-id"));

            book.GetOrCreate(2L, "saved-id");

            Assert.IsTrue(book.TryGet(2L, out var second));
            Assert.AreSame(saved, second, "the row moved to the member with that id");
            Assert.IsFalse(book.TryGet(1L, out _), "the row is not shared with the old member");
        }
    }
}
