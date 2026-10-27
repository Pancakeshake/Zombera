// OutbreakGateTests.cs
// EditMode matrix for the day-gated outbreak. No scene: the gate's day -> phase/multiplier maths is pure.

using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Outbreak
{
    public sealed class OutbreakGateTests
    {
        private int _savedStartDay;
        private float _savedRampDays;

        [SetUp]
        public void SetUp()
        {
            _savedStartDay = OutbreakGate.OutbreakStartDay;
            _savedRampDays = OutbreakGate.RampDays;

            OutbreakGate.OutbreakStartDay = OutbreakGate.DefaultOutbreakStartDay;
            OutbreakGate.RampDays = OutbreakGate.DefaultRampDays;
        }

        [TearDown]
        public void TearDown()
        {
            OutbreakGate.OutbreakStartDay = _savedStartDay;
            OutbreakGate.RampDays = _savedRampDays;
        }

        [TestCase(1, OutbreakPhase.Dormant, 0f)]
        [TestCase(2, OutbreakPhase.Incipient, 0.25f)]
        [TestCase(3, OutbreakPhase.Escalating, 0.5f)]
        [TestCase(4, OutbreakPhase.Escalating, 0.75f)]
        [TestCase(5, OutbreakPhase.Saturated, 1f)]
        [TestCase(100, OutbreakPhase.Saturated, 1f)]
        public void DefaultSettings_ResolvePhaseAndRateForDay(
            int day,
            OutbreakPhase expectedPhase,
            float expectedMultiplier)
        {
            Assert.AreEqual(expectedPhase, OutbreakGate.PhaseForDay(day));
            Assert.AreEqual(expectedMultiplier, OutbreakGate.SpawnRateMultiplierForDay(day), 0.0001f);
        }

        [Test]
        public void AllowsSpawningOnDay_IsFalseOnDayOne_AndTrueOnDayTwoWithDefaults()
        {
            Assert.IsFalse(OutbreakGate.AllowsSpawningOnDay(1));
            Assert.IsTrue(OutbreakGate.AllowsSpawningOnDay(2));
        }

        [Test]
        public void StartDay_IsTheBoundary_BeforeItIsDormantAndFromItIsOpen()
        {
            OutbreakGate.OutbreakStartDay = 5;

            Assert.IsFalse(OutbreakGate.AllowsSpawningOnDay(4));
            Assert.AreEqual(OutbreakPhase.Dormant, OutbreakGate.PhaseForDay(4));
            Assert.AreEqual(0f, OutbreakGate.SpawnRateMultiplierForDay(4), 0.0001f);

            Assert.IsTrue(OutbreakGate.AllowsSpawningOnDay(5));
            Assert.AreEqual(OutbreakPhase.Incipient, OutbreakGate.PhaseForDay(5));
            Assert.AreEqual(0.25f, OutbreakGate.SpawnRateMultiplierForDay(5), 0.0001f);
        }

        [Test]
        public void MidRamp_IsProportionalToElapsedDays()
        {
            OutbreakGate.OutbreakStartDay = 2;
            OutbreakGate.RampDays = 4f;

            Assert.AreEqual(0.5f, OutbreakGate.SpawnRateMultiplierForDay(3), 0.0001f);
            Assert.AreEqual(OutbreakPhase.Escalating, OutbreakGate.PhaseForDay(3));
        }

        [Test]
        public void CustomRampDays_ReachesSaturationSooner()
        {
            OutbreakGate.OutbreakStartDay = 2;
            OutbreakGate.RampDays = 2f;

            Assert.AreEqual(0.5f, OutbreakGate.SpawnRateMultiplierForDay(2), 0.0001f);
            Assert.AreEqual(1f, OutbreakGate.SpawnRateMultiplierForDay(3), 0.0001f);
            Assert.AreEqual(OutbreakPhase.Saturated, OutbreakGate.PhaseForDay(3));
        }

        [Test]
        public void Settings_ClampToSaneMinimums()
        {
            OutbreakGate.OutbreakStartDay = -3;
            OutbreakGate.RampDays = 0f;

            Assert.AreEqual(1, OutbreakGate.OutbreakStartDay);
            Assert.AreEqual(1f, OutbreakGate.RampDays, 0.0001f);
            Assert.IsTrue(OutbreakGate.AllowsSpawningOnDay(1));
        }
    }
}
