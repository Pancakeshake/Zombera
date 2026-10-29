// Pure scheduling rules of the perception host: the linecast budget and the round-robin cursor.
using NUnit.Framework;
using Zombera.AI.Perception;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class PerceptionTurnSchedulerTests
    {
        [Test]
        public void BudgetGrantsExactlyItsCapacity()
        {
            var budget = new PerceptionLinecastBudget(3);

            Assert.That(budget.TryConsume(), Is.True);
            Assert.That(budget.TryConsume(), Is.True);
            Assert.That(budget.TryConsume(), Is.True);
            Assert.That(budget.TryConsume(), Is.False);
            Assert.That(budget.Remaining, Is.EqualTo(0));
            Assert.That(budget.IsExhausted, Is.True);
        }

        [Test]
        public void ZeroOrNegativeBudgetGrantsNothing()
        {
            var zero = new PerceptionLinecastBudget(0);
            var negative = new PerceptionLinecastBudget(-5);

            Assert.That(zero.TryConsume(), Is.False);
            Assert.That(zero.Capacity, Is.EqualTo(0));
            Assert.That(negative.TryConsume(), Is.False);
            Assert.That(negative.Capacity, Is.EqualTo(0));
        }

        [Test]
        public void RoundRobinWrapsAndCoversEveryIndex()
        {
            var roundRobin = new PerceptionRoundRobin();
            var expected = new[] { 0, 1, 2, 0, 1, 2, 0 };

            for (var i = 0; i < expected.Length; i++)
            {
                Assert.That(roundRobin.Next(3), Is.EqualTo(expected[i]), $"turn {i}");
            }
        }

        [Test]
        public void RoundRobinAdaptsWhenTheListShrinks()
        {
            var roundRobin = new PerceptionRoundRobin();

            Assert.That(roundRobin.Next(4), Is.EqualTo(0));
            Assert.That(roundRobin.Next(4), Is.EqualTo(1));
            Assert.That(roundRobin.Next(4), Is.EqualTo(2));
            Assert.That(roundRobin.Next(2), Is.EqualTo(0));
            Assert.That(roundRobin.Next(2), Is.EqualTo(1));
        }

        [Test]
        public void RoundRobinRejectsEmptyLists()
        {
            var roundRobin = new PerceptionRoundRobin();

            Assert.That(roundRobin.Next(0), Is.EqualTo(-1));
            Assert.That(roundRobin.Next(-3), Is.EqualTo(-1));
            Assert.That(roundRobin.Cursor, Is.EqualTo(0));
            Assert.That(roundRobin.Next(1), Is.EqualTo(0));
        }
    }
}
