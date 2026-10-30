// Scope: EditMode coverage for the fixed-capacity player-vehicle engine source registry.

using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Zombera.Audio.Tests
{
    public sealed class SfxEngineSourcesTests
    {
        private sealed class FakeSource : ISfxEngineSource
        {
            public FakeSource(int id, bool isBike = false, float speed = 0f)
            {
                Id = id;
                IsBike = isBike;
                SpeedMetersPerSecond = speed;
            }

            public int Id { get; }
            public Transform Transform => null;
            public float SpeedMetersPerSecond { get; }
            public bool IsBike { get; }
        }

        [SetUp]
        public void SetUp()
        {
            ResetRegistry();
        }

        [TearDown]
        public void TearDown()
        {
            ResetRegistry();
        }

        [Test]
        public void Register_Null_IsRejected()
        {
            Assert.That(SfxEngineSources.Register(null), Is.False);
            Assert.That(SfxEngineSources.Count, Is.Zero);
        }

        [Test]
        public void Register_NegativeId_IsAccepted()
        {
            Assert.That(SfxEngineSources.Register(new FakeSource(-1)), Is.True);
            Assert.That(SfxEngineSources.Count, Is.EqualTo(1));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(int.MaxValue)]
        public void Register_NonNegativeId_IsRejected(int id)
        {
            Assert.That(SfxEngineSources.Register(new FakeSource(id)), Is.False, "traffic ids are >= 0");
            Assert.That(SfxEngineSources.Count, Is.Zero);
        }

        [Test]
        public void Register_DuplicateId_IsRejected()
        {
            Assert.That(SfxEngineSources.Register(new FakeSource(-4)), Is.True);
            Assert.That(SfxEngineSources.Register(new FakeSource(-4)), Is.False);
            Assert.That(SfxEngineSources.Count, Is.EqualTo(1));
        }

        [Test]
        public void Register_SameInstanceTwice_IsIdempotent()
        {
            var source = new FakeSource(-2);

            Assert.That(SfxEngineSources.Register(source), Is.True);
            Assert.That(SfxEngineSources.Register(source), Is.True);
            Assert.That(SfxEngineSources.Count, Is.EqualTo(1));
            Assert.That(SfxEngineSources.Get(0), Is.SameAs(source));
        }

        [Test]
        public void Register_NinthSource_IsRejected()
        {
            for (var i = 0; i < SfxEngineSources.Capacity; i++)
                Assert.That(SfxEngineSources.Register(new FakeSource(-1 - i)), Is.True, "slot " + i);

            Assert.That(SfxEngineSources.Count, Is.EqualTo(8));
            Assert.That(SfxEngineSources.Register(new FakeSource(-99)), Is.False);
            Assert.That(SfxEngineSources.Count, Is.EqualTo(8));
        }

        [Test]
        public void Unregister_CompactsAndKeepsEveryRemainingSource()
        {
            var first = new FakeSource(-1);
            var middle = new FakeSource(-2);
            var last = new FakeSource(-3);
            SfxEngineSources.Register(first);
            SfxEngineSources.Register(middle);
            SfxEngineSources.Register(last);

            SfxEngineSources.Unregister(middle);

            Assert.That(SfxEngineSources.Count, Is.EqualTo(2));
            Assert.That(SfxEngineSources.Get(0), Is.SameAs(first));
            Assert.That(SfxEngineSources.Get(1), Is.SameAs(last));
            Assert.That(SfxEngineSources.Get(2), Is.Null);
        }

        [Test]
        public void Unregister_AbsentOrNull_IsNoOp()
        {
            var kept = new FakeSource(-1);
            SfxEngineSources.Register(kept);

            SfxEngineSources.Unregister(null);
            SfxEngineSources.Unregister(new FakeSource(-1));

            Assert.That(SfxEngineSources.Count, Is.EqualTo(1));
            Assert.That(SfxEngineSources.Get(0), Is.SameAs(kept));
        }

        [Test]
        public void Get_OutsideTheTable_IsNull()
        {
            Assert.That(SfxEngineSources.Get(0), Is.Null);
            Assert.That(SfxEngineSources.Get(-1), Is.Null);
            Assert.That(SfxEngineSources.Get(SfxEngineSources.Capacity), Is.Null);
        }

        [Test]
        public void Reset_ClearsEverySlot()
        {
            for (var i = 0; i < SfxEngineSources.Capacity; i++) SfxEngineSources.Register(new FakeSource(-1 - i));

            ResetRegistry();

            Assert.That(SfxEngineSources.Count, Is.Zero);
            Assert.That(SfxEngineSources.Get(0), Is.Null);
        }

        private static void ResetRegistry()
        {
            var method = typeof(SfxEngineSources).GetMethod("Reset",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "SfxEngineSources.Reset");
            method.Invoke(null, null);
        }
    }
}
