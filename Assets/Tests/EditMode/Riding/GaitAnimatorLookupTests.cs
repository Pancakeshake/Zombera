// GaitAnimatorLookup tests: retry-gated lookup, live-cache reuse and the one-shot missing warning.
using System;
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class GaitAnimatorLookupTests
    {
        private sealed class Target
        {
            public bool Alive = true;
        }

        private sealed class Harness
        {
            public Target Next;
            public readonly GaitAnimatorLookup<Target> Lookup;

            public Harness(float retryInterval = 1f)
            {
                Lookup = new GaitAnimatorLookup<Target>(Find, IsAlive, retryInterval);
            }

            private Target Find()
            {
                return Next;
            }

            private static bool IsAlive(Target target)
            {
                return target != null && target.Alive;
            }
        }

        [Test]
        public void TryResolve_FoundOnFirstCall_IsReusedWhileAlive()
        {
            var target = new Target();
            var harness = new Harness { Next = target };

            Assert.That(harness.Lookup.TryResolve(0f, out var first), Is.True);
            Assert.That(first, Is.SameAs(target));
            Assert.That(harness.Lookup.TryResolve(10f, out var second), Is.True);
            Assert.That(second, Is.SameAs(target));
            Assert.That(harness.Lookup.FindCalls, Is.EqualTo(1));
        }

        [Test]
        public void TryResolve_MissedFirstCall_FindsAfterRetryInterval()
        {
            var harness = new Harness();
            var target = new Target();

            Assert.That(harness.Lookup.TryResolve(0f, out _), Is.False);
            harness.Next = target;

            Assert.That(harness.Lookup.TryResolve(0.99f, out _), Is.False);
            Assert.That(harness.Lookup.TryResolve(1f, out var found), Is.True);
            Assert.That(found, Is.SameAs(target));
            Assert.That(harness.Lookup.FindCalls, Is.EqualTo(2));
        }

        [Test]
        public void TryResolve_WithinRetryInterval_DoesNotFindAgain()
        {
            var harness = new Harness();

            Assert.That(harness.Lookup.TryResolve(0f, out _), Is.False);
            Assert.That(harness.Lookup.TryResolve(0.5f, out _), Is.False);
            Assert.That(harness.Lookup.TryResolve(0.999f, out _), Is.False);
            Assert.That(harness.Lookup.FindCalls, Is.EqualTo(1));
        }

        [Test]
        public void TryResolve_DeadCachedTarget_IsRefoundAfterRetryInterval()
        {
            var first = new Target();
            var second = new Target();
            var harness = new Harness { Next = first };
            Assert.That(harness.Lookup.TryResolve(0f, out _), Is.True);

            first.Alive = false;
            harness.Next = second;

            Assert.That(harness.Lookup.TryResolve(0.5f, out _), Is.False);
            Assert.That(harness.Lookup.TryResolve(1f, out var found), Is.True);
            Assert.That(found, Is.SameAs(second));
            Assert.That(harness.Lookup.FindCalls, Is.EqualTo(2));
        }

        [Test]
        public void ConsumeMissingWarning_IsTrueOnceAcrossSeveralFailedAttempts()
        {
            var harness = new Harness();

            Assert.That(harness.Lookup.ConsumeMissingWarning(), Is.False);
            Assert.That(harness.Lookup.TryResolve(0f, out _), Is.False);
            Assert.That(harness.Lookup.TryResolve(1f, out _), Is.False);
            Assert.That(harness.Lookup.TryResolve(2f, out _), Is.False);

            Assert.That(harness.Lookup.ConsumeMissingWarning(), Is.True);
            Assert.That(harness.Lookup.ConsumeMissingWarning(), Is.False);
        }

        [Test]
        public void ConsumeMissingWarning_StaysFalseAfterALaterMiss()
        {
            var first = new Target();
            var later = new Target();
            var harness = new Harness { Next = first };
            Assert.That(harness.Lookup.TryResolve(0f, out _), Is.True);
            Assert.That(harness.Lookup.ConsumeMissingWarning(), Is.False);

            first.Alive = false;
            harness.Next = null;
            Assert.That(harness.Lookup.TryResolve(1f, out _), Is.False);
            Assert.That(harness.Lookup.ConsumeMissingWarning(), Is.True);

            harness.Next = later;
            Assert.That(harness.Lookup.TryResolve(2f, out _), Is.True);

            later.Alive = false;
            harness.Next = null;
            Assert.That(harness.Lookup.TryResolve(3f, out _), Is.False);
            Assert.That(harness.Lookup.ConsumeMissingWarning(), Is.False);
        }

        [Test]
        public void Constructor_NullDelegates_Throw()
        {
            Assert.Throws<ArgumentNullException>(
                () => new GaitAnimatorLookup<Target>(null, _ => true, 1f));
            Assert.Throws<ArgumentNullException>(
                () => new GaitAnimatorLookup<Target>(() => null, null, 1f));
        }
    }
}
