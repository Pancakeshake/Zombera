using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class ClockJumpFilterTests
    {
        [Test]
        public void SameDayJumpIsTheHourDifference()
        {
            var hours = ClockJumpFilter.ComputeJumpHours(12f, 3, 20f, 3);

            Assert.AreEqual(8f, hours, 0.0001f);
        }

        [Test]
        public void JumpAcrossMidnightUsesTheDayNumber()
        {
            var hours = ClockJumpFilter.ComputeJumpHours(22f, 3, 6f, 4);

            Assert.AreEqual(8f, hours, 0.0001f);
        }

        [Test]
        public void MultiDayJumpCountsWholeDays()
        {
            var hours = ClockJumpFilter.ComputeJumpHours(23f, 1, 1f, 3);

            Assert.AreEqual(26f, hours, 0.0001f);
        }

        [Test]
        public void BackwardsJumpCreditsNothing()
        {
            Assert.AreEqual(0f, ClockJumpFilter.ComputeJumpHours(20f, 3, 12f, 3), 0.0001f);
            Assert.AreEqual(0f, ClockJumpFilter.ComputeJumpHours(2f, 3, 22f, 2), 0.0001f);
        }

        [Test]
        public void ZeroJumpCreditsNothing()
        {
            Assert.AreEqual(0f, ClockJumpFilter.ComputeJumpHours(7.5f, 2, 7.5f, 2), 0.0001f);
        }

        [Test]
        public void OnlyOurOwnJumpIsCredited()
        {
            Assert.IsTrue(ClockJumpFilter.ShouldCredit(true));
            Assert.IsFalse(ClockJumpFilter.ShouldCredit(false));
        }
    }
}
