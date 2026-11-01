// Legacy manualPrioritiesEnabled migration: off means Simple for every imported profile, on keeps Numbers;
// a v2 board save restores each member's own saved mode instead.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class LegacyModeTests
    {
        [Test]
        public void LegacyFlagOffGivesSimpleModeToEveryProfile()
        {
            var profiles = ThreeNumbersProfiles();

            JobSaveMigration.ApplyLegacyMode(profiles, false);

            for (var i = 0; i < profiles.Count; i++)
            {
                Assert.AreEqual(PriorityMode.Simple, profiles[i].Mode, "profile " + i);
            }

            profiles[0].Priorities[JobColumns.HaulIndex] = 1;
            profiles[0].Priorities[JobColumns.GuardIndex] = 4;
            Assert.AreEqual(3, profiles[0].Effective(JobColumns.HaulIndex), "every ticked cell counts as 3");
            Assert.AreEqual(3, profiles[0].Effective(JobColumns.GuardIndex), "every ticked cell counts as 3");
        }

        [Test]
        public void LegacyFlagOnKeepsNumbersMode()
        {
            var profiles = ThreeNumbersProfiles();

            JobSaveMigration.ApplyLegacyMode(profiles, true);

            for (var i = 0; i < profiles.Count; i++)
            {
                Assert.AreEqual(PriorityMode.Numbers, profiles[i].Mode, "profile " + i);
            }

            profiles[0].Priorities[JobColumns.HaulIndex] = 1;
            profiles[0].Priorities[JobColumns.GuardIndex] = 4;
            Assert.AreEqual(1, profiles[0].Effective(JobColumns.HaulIndex));
            Assert.AreEqual(4, profiles[0].Effective(JobColumns.GuardIndex));
        }

        [Test]
        public void V2BoardRestoreKeepsEachMembersSavedMode()
        {
            var board = new JobBoard();
            JobsTestKit.Profile(board, new FakeWorker(1L, "numbers")).Mode = PriorityMode.Numbers;
            JobsTestKit.Profile(board, new FakeWorker(2L, "simple")).Mode = PriorityMode.Simple;

            var restored = new JobBoard();
            restored.Restore(board.Capture());

            Assert.IsTrue(restored.Profiles.TryGetPending("numbers", out var numbers));
            Assert.IsTrue(restored.Profiles.TryGetPending("simple", out var simple));
            Assert.AreEqual(PriorityMode.Numbers, numbers.Mode);
            Assert.AreEqual(PriorityMode.Simple, simple.Mode);
        }

        private static List<MemberJobProfile> ThreeNumbersProfiles() =>
            new()
            {
                new MemberJobProfile { Mode = PriorityMode.Numbers },
                new MemberJobProfile { Mode = PriorityMode.Numbers },
                new MemberJobProfile { Mode = PriorityMode.Numbers }
            };
    }
}
