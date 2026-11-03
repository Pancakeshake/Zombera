// Scope: offline tests for the fixed-capacity burn table.
using NUnit.Framework;

namespace Zombera.Fire.Tests
{
    [TestFixture]
    public sealed class BurnTableTests
    {
        private const float Epsilon = 1e-4f;

        [Test]
        public void Apply_AddsUnit()
        {
            var table = new BurnTable();

            var added = table.Apply(7, 5f, 10f, 3);

            Assert.That(added, Is.True);
            Assert.That(table.Count, Is.EqualTo(1));
            Assert.That(table.IsBurning(7), Is.True);
        }

        [Test]
        public void Apply_RefreshExtendsRemaining()
        {
            var table = new BurnTable();
            table.Apply(7, 2f, 10f, 3);

            table.Apply(7, 5f, 10f, 3);

            var output = new BurnDamage[4];
            var count = table.Tick(1f, output);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(output[0].Amount, Is.EqualTo(10f).Within(Epsilon));
            Assert.That(table.Count, Is.EqualTo(1));
        }

        [Test]
        public void Apply_RefreshDoesNotShortenRemaining()
        {
            var table = new BurnTable();
            table.Apply(7, 5f, 10f, 3);

            table.Apply(7, 1f, 10f, 3);

            var output = new BurnDamage[4];
            table.Tick(4f, output);

            Assert.That(table.Count, Is.EqualTo(1));
            Assert.That(table.IsBurning(7), Is.True);
        }

        [Test]
        public void Apply_KeepsHigherDpsAndSource()
        {
            var table = new BurnTable();
            table.Apply(7, 5f, 4f, 3);

            table.Apply(7, 5f, 9f, 8);

            var output = new BurnDamage[4];
            table.Tick(1f, output);

            Assert.That(output[0].Amount, Is.EqualTo(9f).Within(Epsilon));
            Assert.That(output[0].SourceId, Is.EqualTo(8));
        }

        [Test]
        public void Apply_LowerDpsKeepsExisting()
        {
            var table = new BurnTable();
            table.Apply(7, 5f, 9f, 8);

            table.Apply(7, 5f, 4f, 3);

            var output = new BurnDamage[4];
            table.Tick(1f, output);

            Assert.That(output[0].Amount, Is.EqualTo(9f).Within(Epsilon));
            Assert.That(output[0].SourceId, Is.EqualTo(8));
        }

        [Test]
        public void Apply_CapacityRefusesNewUnit()
        {
            var table = new BurnTable(2);
            table.Apply(1, 5f, 1f, 0);
            table.Apply(2, 5f, 1f, 0);

            var added = table.Apply(3, 5f, 1f, 0);

            Assert.That(added, Is.False);
            Assert.That(table.Count, Is.EqualTo(2));
            Assert.That(table.IsBurning(3), Is.False);
        }

        [Test]
        public void Apply_CapacityStillRefreshesExisting()
        {
            var table = new BurnTable(2);
            table.Apply(1, 5f, 1f, 0);
            table.Apply(2, 5f, 1f, 0);

            var refreshed = table.Apply(2, 9f, 3f, 5);

            Assert.That(refreshed, Is.True);
            Assert.That(table.Count, Is.EqualTo(2));
        }

        [Test]
        public void Tick_WritesOneRowPerUnit()
        {
            var table = new BurnTable();
            table.Apply(1, 5f, 2f, 10);
            table.Apply(2, 5f, 3f, 11);

            var output = new BurnDamage[4];
            var count = table.Tick(0.5f, output);

            Assert.That(count, Is.EqualTo(2));
            Assert.That(output[0].UnitId, Is.EqualTo(1));
            Assert.That(output[0].Amount, Is.EqualTo(1f).Within(Epsilon));
            Assert.That(output[1].UnitId, Is.EqualTo(2));
            Assert.That(output[1].Amount, Is.EqualTo(1.5f).Within(Epsilon));
        }

        [Test]
        public void Tick_CapsAmountByRemaining()
        {
            var table = new BurnTable();
            table.Apply(1, 0.5f, 10f, 3);

            var output = new BurnDamage[1];
            var count = table.Tick(1f, output);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(output[0].Amount, Is.EqualTo(5f).Within(Epsilon));
            Assert.That(table.Count, Is.EqualTo(0));
        }

        [Test]
        public void Tick_RemovesExpired()
        {
            var table = new BurnTable();
            table.Apply(1, 0.5f, 10f, 3);

            var output = new BurnDamage[1];
            table.Tick(1f, output);

            Assert.That(table.IsBurning(1), Is.False);
            Assert.That(table.Count, Is.EqualTo(0));
        }

        [Test]
        public void Tick_KeepsPartiallyBurned()
        {
            var table = new BurnTable();
            table.Apply(1, 2f, 10f, 3);

            var output = new BurnDamage[1];
            table.Tick(0.5f, output);

            Assert.That(table.Count, Is.EqualTo(1));
            Assert.That(table.IsBurning(1), Is.True);
        }

        [Test]
        public void Tick_EmptyTable_ReturnsZero()
        {
            var table = new BurnTable();

            var output = new BurnDamage[1];
            var count = table.Tick(1f, output);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void Tick_ZeroDelta_ReportsZeroAmount()
        {
            var table = new BurnTable();
            table.Apply(1, 2f, 10f, 3);

            var output = new BurnDamage[1];
            table.Tick(0f, output);

            Assert.That(output[0].Amount, Is.EqualTo(0f).Within(Epsilon));
            Assert.That(table.Count, Is.EqualTo(1));
        }

        [Test]
        public void Remove_StopsBurning()
        {
            var table = new BurnTable();
            table.Apply(1, 5f, 2f, 10);

            var removed = table.Remove(1);

            Assert.That(removed, Is.True);
            Assert.That(table.IsBurning(1), Is.False);
            Assert.That(table.Count, Is.EqualTo(0));
        }

        [Test]
        public void Remove_UnknownUnit_ReturnsFalse()
        {
            var table = new BurnTable();

            var removed = table.Remove(42);

            Assert.That(removed, Is.False);
        }

        [Test]
        public void Clear_EmptiesTable()
        {
            var table = new BurnTable();
            table.Apply(1, 5f, 2f, 10);
            table.Apply(2, 5f, 2f, 10);

            table.Clear();

            Assert.That(table.Count, Is.EqualTo(0));
            Assert.That(table.IsBurning(1), Is.False);
        }
    }
}
