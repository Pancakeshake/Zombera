// Claim-time policy: leash edges, the night buddy/light rule and quiet hours.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class PolicyTests
    {
        [Test]
        public void BaseLeashEdgeIs59InAnd61Out()
        {
            var context = JobsTestKit.Context();
            context.HasBase = true;
            context.BaseAnchor = JobVec2.Zero;

            Assert.IsTrue(JobPolicy.PassesLeash(context, RangeLeash.Base, new JobVec2(59f, 0f)));
            Assert.IsFalse(JobPolicy.PassesLeash(context, RangeLeash.Base, new JobVec2(61f, 0f)));
        }

        [Test]
        public void NearbyLeashEdgeIs59InAnd61Out()
        {
            var context = JobsTestKit.Context();
            context.HasLeader = true;
            context.LeaderPosition = JobVec2.Zero;

            Assert.IsTrue(JobPolicy.PassesLeash(context, RangeLeash.Nearby, new JobVec2(59f, 0f)));
            Assert.IsFalse(JobPolicy.PassesLeash(context, RangeLeash.Nearby, new JobVec2(61f, 0f)));
        }

        [Test]
        public void NearbyLeashUsesWhicheverAnchorIsCloser()
        {
            var context = JobsTestKit.Context();
            context.HasBase = true;
            context.BaseAnchor = JobVec2.Zero;
            context.HasLeader = true;
            context.LeaderPosition = new JobVec2(1000f, 0f);

            Assert.IsTrue(JobPolicy.PassesLeash(context, RangeLeash.Nearby, new JobVec2(1050f, 0f)));
        }

        [Test]
        public void BaseLeashUsesTheClaimRadius()
        {
            var context = JobsTestKit.Context();
            context.SetBase(true, 0f, 0f, 25f);

            Assert.IsTrue(JobPolicy.PassesLeash(context, RangeLeash.Base, new JobVec2(24f, 0f)));
            Assert.IsFalse(JobPolicy.PassesLeash(context, RangeLeash.Base, new JobVec2(26f, 0f)));
        }

        [Test]
        public void NearbyLeashKeeps60mWhenTheClaimRadiusIs25()
        {
            var context = JobsTestKit.Context();
            context.SetBase(true, 0f, 0f, 25f);
            context.HasLeader = true;
            context.LeaderPosition = new JobVec2(1000f, 0f);

            Assert.IsTrue(JobPolicy.PassesLeash(context, RangeLeash.Nearby, new JobVec2(59f, 0f)));
        }

        [Test]
        public void SetBaseFalseLeavesNoBase()
        {
            var context = JobsTestKit.Context();
            context.SetBase(false, 5f, 6f, 25f);

            Assert.IsFalse(context.HasBase);
            Assert.AreEqual(0f, context.BaseRadius);
            Assert.IsTrue(JobPolicy.PassesLeash(context, RangeLeash.Base, new JobVec2(5000f, 0f)));
        }

        [Test]
        public void SetBaseFalseAfterTrueClearsTheAnchor()
        {
            var context = JobsTestKit.Context();
            context.SetBase(true, 5f, 6f, 25f);
            context.SetBase(false, 5f, 6f, 25f);

            Assert.IsFalse(context.HasBase);
            Assert.AreEqual(0f, context.BaseAnchor.X);
            Assert.AreEqual(0f, context.BaseAnchor.Z);
            Assert.AreEqual(0f, context.BaseRadius);
        }

        [Test]
        public void AnywhereIgnoresDistance()
        {
            var context = JobsTestKit.Context();
            Assert.IsTrue(JobPolicy.PassesLeash(context, RangeLeash.Anywhere, new JobVec2(5000f, 0f)));
        }

        [Test]
        public void NightBuddyAt14AllowsAnd16Defers()
        {
            Assert.IsTrue(TryNightClaim(14f));
            Assert.IsFalse(TryNightClaim(16f));
        }

        [Test]
        public void NightLitSpotAllowsAnOutdoorJob()
        {
            var board = NightBoard(out var worker, out _);
            board.LightQuery = new FakeLight { Lit = true };
            board.Post(JobsTestKit.Spec("build", JobColumns.Construct));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(isNight: true), out _));
        }

        [Test]
        public void GuardAndPatrolAreExemptFromTheNightBuddyRule()
        {
            var board = new JobBoard();
            board.RegisterHandler("guard", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.GuardIndex, 2);
            var spec = JobsTestKit.Spec("guard", JobColumns.Guard);
            spec.Outdoor = true;
            board.Post(spec);

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(isNight: true), out _));
        }

        [Test]
        public void IndoorJobsAreExemptFromTheNightBuddyRule()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            board.Post(JobsTestKit.Spec("build", JobColumns.Construct));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(isNight: true), out _));
        }

        [Test]
        public void QuietHoursDeferLoudAtNightAndWhileWaryButNotNormal()
        {
            var night = JobsTestKit.Context(isNight: true, quietHours: true);
            Assert.IsFalse(JobPolicy.PassesQuietHours(night, NoiseClass.Loud));
            Assert.IsTrue(JobPolicy.PassesQuietHours(night, NoiseClass.Normal));

            var wary = JobsTestKit.Context(posture: ThreatPosture.Wary, quietHours: true);
            Assert.IsFalse(JobPolicy.PassesQuietHours(wary, NoiseClass.Loud));
            Assert.IsTrue(JobPolicy.PassesQuietHours(wary, NoiseClass.Normal));

            var day = JobsTestKit.Context(quietHours: true);
            Assert.IsTrue(JobPolicy.PassesQuietHours(day, NoiseClass.Loud));

            var off = JobsTestKit.Context(isNight: true, posture: ThreatPosture.Wary);
            Assert.IsTrue(JobPolicy.PassesQuietHours(off, NoiseClass.Loud));
        }

        [Test]
        public void QuietHoursSkipTheLoudJobAndTakeTheNormalOne()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            var loud = JobsTestKit.Spec("haul", JobColumns.Haul, 1f, 0f);
            loud.Noise = NoiseClass.Loud;
            var loudId = board.Post(loud);
            var normal = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 20f, 0f));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(isNight: true, quietHours: true), out var claim));
            Assert.AreEqual(normal, claim.Id);
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, loudId));
        }

        private static bool TryNightClaim(float buddyDistance)
        {
            var board = NightBoard(out var worker, out var buddy);
            buddy.Position = new JobVec2(buddyDistance, 0f);
            var haul = JobsTestKit.Spec("haul", JobColumns.Haul, buddyDistance, 0f);
            board.Post(haul);
            JobsTestKit.PlayerPriority(board, buddy, JobColumns.HaulIndex, 2);
            Assert.IsTrue(board.TryClaimNext(buddy, JobsTestKit.Context(isNight: true), out _));

            var outdoor = JobsTestKit.Spec("build", JobColumns.Construct);
            outdoor.Outdoor = true;
            board.Post(outdoor);
            return board.TryClaimNext(worker, JobsTestKit.Context(isNight: true), out _);
        }

        private static JobBoard NightBoard(out FakeWorker worker, out FakeWorker buddy)
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("haul", new FakeHandler());
            worker = new FakeWorker(1L, "a");
            buddy = new FakeWorker(2L, "b");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            return board;
        }
    }
}
