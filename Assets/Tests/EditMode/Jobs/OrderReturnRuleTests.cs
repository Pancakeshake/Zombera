using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class OrderReturnRuleTests
    {
        [Test]
        public void MoveIsTheOnlyOrderThatReturnsAutomatically()
        {
            Assert.IsTrue(OrderReturnRule.AutoReturns(OrderKind.Move));
            Assert.IsFalse(OrderReturnRule.AutoReturns(OrderKind.Attack));
            Assert.IsFalse(OrderReturnRule.AutoReturns(OrderKind.Hold));
            Assert.IsFalse(OrderReturnRule.AutoReturns(OrderKind.Defend));
            Assert.IsFalse(OrderReturnRule.AutoReturns(OrderKind.Follow));
        }

        [Test]
        public void MoveIsNotDueBeforeThirtyGameSeconds()
        {
            const float arrived = 100f;
            var justBefore = arrived + (OrderReturnRule.AutoReturnGameHours * 0.99f);

            Assert.IsFalse(OrderReturnRule.IsDue(OrderKind.Move, arrived, justBefore));
        }

        [Test]
        public void MoveIsDueAtThirtyGameSeconds()
        {
            const float arrived = 100f;
            var due = arrived + OrderReturnRule.AutoReturnGameHours;

            Assert.IsTrue(OrderReturnRule.IsDue(OrderKind.Move, arrived, due));
        }

        [Test]
        public void NonMoveOrdersNeverBecomeDueEvenAfterAnHour()
        {
            const float arrived = 100f;
            const float later = 101f;

            Assert.IsFalse(OrderReturnRule.IsDue(OrderKind.Attack, arrived, later));
            Assert.IsFalse(OrderReturnRule.IsDue(OrderKind.Hold, arrived, later));
            Assert.IsFalse(OrderReturnRule.IsDue(OrderKind.Defend, arrived, later));
            Assert.IsFalse(OrderReturnRule.IsDue(OrderKind.Follow, arrived, later));
        }

        [Test]
        public void BackwardsClockIsNeverDue()
        {
            Assert.IsFalse(OrderReturnRule.IsDue(OrderKind.Move, 100f, 99f));
        }

        [Test]
        public void NotArrivedSentinelIsNeverDue()
        {
            Assert.IsFalse(OrderReturnRule.IsDue(OrderKind.Move, -1f, 500f));
        }
    }
}
