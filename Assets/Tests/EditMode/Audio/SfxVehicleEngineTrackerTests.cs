// Scope: EditMode coverage for merging player-vehicle sources into the nearest-N traffic candidate slots.

using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Zombera.Audio.Tests
{
    public sealed class SfxVehicleEngineTrackerTests
    {
        private sealed class FakeSource : ISfxEngineSource
        {
            public FakeSource(int id, bool isBike)
            {
                Id = id;
                IsBike = isBike;
            }

            public int Id { get; }
            public Transform Transform => null;
            public float SpeedMetersPerSecond => 0f;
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
        public void RegisteredSourceNearerThanTrafficCar_WinsTheNearestSlot()
        {
            var source = new FakeSource(-7, false);
            Assert.That(SfxEngineSources.Register(source), Is.True);
            try
            {
                var cars = new SfxCandidate[4];
                cars[0] = new SfxCandidate(6, new Vector3(10f, 0f, 0f), 0, 0);
                var registered = SfxEngineSources.Get(0);

                SfxVehicleEngineTracker.AppendSourceCandidate(registered.Id, new Vector3(1f, 0f, 0f), 0,
                    registered.IsBike, Vector3.zero, 70f * 70f, cars, 1, null, 0, out var carCount, out _);

                var picked = new int[1];
                var count = SfxNearestSelector.Select(Vector3.zero, cars, carCount, 1, picked);

                Assert.That(carCount, Is.EqualTo(2));
                Assert.That(count, Is.EqualTo(1));
                Assert.That(picked[0], Is.EqualTo(1), "the nearer source must win the only slot");
                Assert.That(cars[picked[0]].Id, Is.EqualTo(-7));
                Assert.That(cars[picked[0]].Kind, Is.EqualTo(SfxVehicleEngineTracker.CandidateSourceKind));
            }
            finally
            {
                SfxEngineSources.Unregister(source);
            }
        }

        [Test]
        public void BikeSource_GoesToTheBikeSlots()
        {
            var cars = new SfxCandidate[2];
            var bikes = new SfxCandidate[2];

            SfxVehicleEngineTracker.AppendSourceCandidate(-3, new Vector3(2f, 0f, 0f), 2, true, Vector3.zero,
                100f, cars, 0, bikes, 0, out var carCount, out var bikeCount);

            Assert.That(carCount, Is.Zero);
            Assert.That(bikeCount, Is.EqualTo(1));
            Assert.That(bikes[0].Kind, Is.EqualTo(SfxVehicleEngineTracker.CandidateSourceKind));
            Assert.That(bikes[0].Id, Is.EqualTo(-3));
        }

        [TestCase(0)]
        [TestCase(3)]
        [TestCase(SfxEngineSources.Capacity - 1)]
        public void SourcePayload_IsNegativeAndEncodesTheSourceSlot(int slot)
        {
            var cars = new SfxCandidate[4];

            SfxVehicleEngineTracker.AppendSourceCandidate(-1, Vector3.zero, slot, false, Vector3.zero, 1f,
                cars, 0, null, 0, out var carCount, out _);

            Assert.That(carCount, Is.EqualTo(1));
            Assert.That(cars[0].Payload, Is.EqualTo(-(slot + 1)), "negative payload cannot alias a traffic index");
            Assert.That(cars[0].Payload, Is.LessThan(0));
        }

        [Test]
        public void SourceOutsideTheRadius_IsSkipped()
        {
            var cars = new SfxCandidate[2];

            SfxVehicleEngineTracker.AppendSourceCandidate(-1, new Vector3(50f, 0f, 0f), 0, false, Vector3.zero,
                10f * 10f, cars, 0, null, 0, out var carCount, out _);

            Assert.That(carCount, Is.Zero);
        }

        [Test]
        public void FullCandidateArray_IsNotOverrun()
        {
            var cars = new SfxCandidate[1];
            cars[0] = new SfxCandidate(1, Vector3.zero, 0, 0);

            SfxVehicleEngineTracker.AppendSourceCandidate(-1, Vector3.zero, 0, false, Vector3.zero, 1f,
                cars, 1, null, 0, out var carCount, out _);

            Assert.That(carCount, Is.EqualTo(1));
            Assert.That(cars[0].Id, Is.EqualTo(1), "the traffic candidate is untouched");
        }

        [Test]
        public void AppendSourceCandidates_SkipsARegistryEntryWithNoTransform()
        {
            var source = new FakeSource(-2, false);
            Assert.That(SfxEngineSources.Register(source), Is.True);
            try
            {
                var sources = new ISfxEngineSource[SfxEngineSources.Capacity];
                sources[0] = SfxEngineSources.Get(0);
                var cars = new SfxCandidate[4];

                SfxVehicleEngineTracker.AppendSourceCandidates(sources, 1, Vector3.zero, 100f, cars, 0,
                    null, 0, out var carCount, out var bikeCount);

                Assert.That(carCount, Is.Zero, "a destroyed/null Transform must not become a candidate");
                Assert.That(bikeCount, Is.Zero);
            }
            finally
            {
                SfxEngineSources.Unregister(source);
            }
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
