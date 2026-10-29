// Scope: offline tests for the pure reference-keyed, insertion-ordered owner stack.

#region

using System;
using NUnit.Framework;
using Zombera.Characters.DirectControl;

#endregion

namespace Zombera.Tests.DirectControl
{
    public sealed class OwnerKeyedStackTests
    {
        private static OwnerKeyedStack<string> NewStack()
        {
            return new OwnerKeyedStack<string>();
        }

        [Test]
        public void TryPeekTop_Empty_ReturnsFalseAndDefault()
        {
            var stack = NewStack();

            Assert.That(stack.TryPeekTop(out var value), Is.False);
            Assert.That(value, Is.Null);
        }

        [Test]
        public void Set_NewOwner_AppendsToTop()
        {
            var stack = NewStack();
            stack.Set(new object(), "first");

            stack.Set(new object(), "second");

            Assert.That(stack.Count, Is.EqualTo(2));
            Assert.That(stack.TryPeekTop(out var value), Is.True);
            Assert.That(value, Is.EqualTo("second"));
        }

        [Test]
        public void Set_ExistingOwner_KeepsPositionAndReplacesValue()
        {
            var stack = NewStack();
            var first = new object();
            var second = new object();
            stack.Set(first, "first");
            stack.Set(second, "second");

            stack.Set(first, "updated");

            Assert.That(stack.Count, Is.EqualTo(2));
            Assert.That(stack.GetFromTop(0), Is.EqualTo("second"));
            Assert.That(stack.GetFromTop(1), Is.EqualTo("updated"));
        }

        [Test]
        public void Remove_UnknownOwner_ReturnsFalse()
        {
            var stack = NewStack();
            stack.Set(new object(), "value");

            Assert.That(stack.Remove(new object()), Is.False);
            Assert.That(stack.Count, Is.EqualTo(1));
        }

        [Test]
        public void Remove_NullOwner_ReturnsFalse()
        {
            var stack = NewStack();

            Assert.That(stack.Remove(null), Is.False);
        }

        [Test]
        public void Remove_KnownOwner_ReturnsTrue()
        {
            var stack = NewStack();
            var owner = new object();
            stack.Set(owner, "value");

            Assert.That(stack.Remove(owner), Is.True);
            Assert.That(stack.Count, Is.Zero);
        }

        [Test]
        public void Remove_Top_ExposesPrevious()
        {
            var stack = NewStack();
            var first = new object();
            var second = new object();
            stack.Set(first, "first");
            stack.Set(second, "second");

            stack.Remove(second);

            Assert.That(stack.TryPeekTop(out var value), Is.True);
            Assert.That(value, Is.EqualTo("first"));
        }

        [Test]
        public void GetFromTop_ReturnsNewestFirst()
        {
            var stack = NewStack();
            stack.Set(new object(), "oldest");
            stack.Set(new object(), "middle");
            stack.Set(new object(), "newest");

            Assert.That(stack.GetFromTop(0), Is.EqualTo("newest"));
            Assert.That(stack.GetFromTop(1), Is.EqualTo("middle"));
            Assert.That(stack.GetFromTop(2), Is.EqualTo("oldest"));
        }

        [Test]
        public void GetFromTop_OutOfRange_Throws()
        {
            var stack = NewStack();
            stack.Set(new object(), "only");

            Assert.Throws<ArgumentOutOfRangeException>(() => stack.GetFromTop(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => stack.GetFromTop(1));
        }

        [Test]
        public void Set_NullOwner_IsIgnored()
        {
            var stack = NewStack();

            stack.Set(null, "ignored");

            Assert.That(stack.Count, Is.Zero);
            Assert.That(stack.TryPeekTop(out _), Is.False);
        }

        [Test]
        public void Set_EqualButDistinctOwners_AreSeparateEntries()
        {
            var stack = NewStack();
            object first = 7;
            object second = 7;

            Assert.That(first, Is.EqualTo(second), "precondition: the boxed values are equal");
            Assert.That(ReferenceEquals(first, second), Is.False, "precondition: the boxed owners are distinct");

            stack.Set(first, "first");
            stack.Set(second, "second");

            Assert.That(stack.Count, Is.EqualTo(2));
            Assert.That(stack.GetFromTop(0), Is.EqualTo("second"));
            Assert.That(stack.GetFromTop(1), Is.EqualTo("first"));
        }

        [Test]
        public void Clear_RemovesAllEntries()
        {
            var stack = NewStack();
            stack.Set(new object(), "first");
            stack.Set(new object(), "second");

            stack.Clear();

            Assert.That(stack.Count, Is.Zero);
            Assert.That(stack.TryPeekTop(out _), Is.False);
        }
    }
}
