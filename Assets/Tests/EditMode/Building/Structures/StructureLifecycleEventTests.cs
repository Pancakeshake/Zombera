// The generic placed/removed lifecycle event (B3): payload and both directions.
// Subscribers own their own subscription, so each test unsubscribes its own listener in TearDown.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class StructureLifecycleEventTests
    {
        private readonly List<StructureLifecycleEvent> _received = new();

        [SetUp]
        public void SetUp()
        {
            _received.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            StructureLifecycle.Changed -= _received.Add;
        }

        [Test]
        public void RaisePlaced_CarriesIdDefIdAndChange()
        {
            StructureLifecycle.Changed += _received.Add;
            StructureLifecycle.RaisePlaced(new StructureId(42), "wall");

            Assert.That(_received.Count, Is.EqualTo(1));
            Assert.That(_received[0].StructureIdValue, Is.EqualTo(42L));
            Assert.That(_received[0].StructureId, Is.EqualTo(new StructureId(42)));
            Assert.That(_received[0].DefId, Is.EqualTo("wall"));
            Assert.That(_received[0].Change, Is.EqualTo(StructureLifecycleChange.Placed));
            Assert.That(_received[0].IsPlaced, Is.True);
            Assert.That(_received[0].IsRemoved, Is.False);
        }

        [Test]
        public void RaiseRemoved_CarriesRemovedChange()
        {
            StructureLifecycle.Changed += _received.Add;
            StructureLifecycle.RaiseRemoved(new StructureId(7), "storage_crate");

            Assert.That(_received.Count, Is.EqualTo(1));
            Assert.That(_received[0].Change, Is.EqualTo(StructureLifecycleChange.Removed));
            Assert.That(_received[0].IsRemoved, Is.True);
            Assert.That(_received[0].DefId, Is.EqualTo("storage_crate"));
        }

        [Test]
        public void Raise_WithNoSubscriber_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => StructureLifecycle.RaisePlaced(new StructureId(1), "wall"));
        }

        [Test]
        public void Constructor_RejectsAnEmptyDefId()
        {
            Assert.Throws<ArgumentException>(() =>
                _ = new StructureLifecycleEvent(new StructureId(1), string.Empty, StructureLifecycleChange.Placed));
        }

        [Test]
        public void ToString_NamesChangeDefAndId()
        {
            var lifecycleEvent = new StructureLifecycleEvent(
                new StructureId(3), "gate_small", StructureLifecycleChange.Placed);

            Assert.That(lifecycleEvent.ToString(), Does.Contain("Placed"));
            Assert.That(lifecycleEvent.ToString(), Does.Contain("gate_small"));
            Assert.That(lifecycleEvent.ToString(), Does.Contain("3"));
        }
    }
}
