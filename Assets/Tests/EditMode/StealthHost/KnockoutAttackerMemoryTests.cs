// KnockoutAttackerMemory — the bounded victim -> attacker store behind the knockout wake rule. It must
// remember the latest successful knockout, expire an entry after the 300 s knockout lifetime, and never
// grow past its capacity (a session full of knockouts must not leak).
using NUnit.Framework;
using Zombera.AI.Perception.Actions;

namespace Zombera.Tests.StealthHost
{
    [TestFixture]
    public sealed class KnockoutAttackerMemoryTests
    {
        [Test]
        public void AnUnknownVictimHasNoAttacker()
        {
            var memory = new KnockoutAttackerMemory<string>();

            Assert.That(memory.TryGet(123, 0f, out _, out var attacker), Is.False);
            Assert.That(attacker, Is.Null);
        }

        [Test]
        public void TheLatestKnockoutWinsForTheSameVictim()
        {
            var memory = new KnockoutAttackerMemory<string>();
            memory.Record(7, 11, "first", 10f);
            memory.Record(7, 22, "second", 20f);

            Assert.That(memory.TryGet(7, 21f, out var attackerId, out var attacker), Is.True);
            Assert.That(attackerId, Is.EqualTo(22));
            Assert.That(attacker, Is.EqualTo("second"));
        }

        [Test]
        public void AnEntryExpiresAtItsLifetime()
        {
            var memory = new KnockoutAttackerMemory<string>(8, 10f);
            memory.Record(7, 11, "attacker", 100f);

            Assert.That(memory.TryGet(7, 109.9f, out _, out _), Is.True);
            Assert.That(memory.TryGet(7, 110f, out _, out _), Is.False);
            Assert.That(memory.TryGet(7, 111f, out _, out _), Is.False);
        }

        [Test]
        public void TheDefaultLifetimeMatchesTheKnockoutWindow()
        {
            Assert.That(KnockoutAttackerMemory<string>.DefaultLifetimeSeconds, Is.EqualTo(300f));

            var memory = new KnockoutAttackerMemory<string>();
            memory.Record(7, 11, "attacker", 0f);

            Assert.That(memory.TryGet(7, 299f, out _, out _), Is.True);
            Assert.That(memory.TryGet(7, 300f, out _, out _), Is.False);
        }

        [Test]
        public void CapacityIsBoundedAndEvictsTheOldestEntry()
        {
            var memory = new KnockoutAttackerMemory<string>(2, 300f);
            memory.Record(1, 11, "a", 0f);
            memory.Record(2, 22, "b", 1f);
            memory.Record(3, 33, "c", 2f);

            Assert.That(memory.TryGet(1, 3f, out _, out _), Is.False);
            Assert.That(memory.TryGet(2, 3f, out _, out _), Is.True);
            Assert.That(memory.TryGet(3, 3f, out _, out _), Is.True);
        }

        [Test]
        public void ClearForgetsEverything()
        {
            var memory = new KnockoutAttackerMemory<string>();
            memory.Record(7, 11, "attacker", 0f);
            memory.Clear();

            Assert.That(memory.TryGet(7, 1f, out _, out _), Is.False);
        }
    }
}
