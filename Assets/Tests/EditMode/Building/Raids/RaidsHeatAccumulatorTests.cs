// HeatAccumulator: radius-weighted noise and exact six-hour half-life decay (PLAN §7A.1).
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    [TestFixture]
    public sealed class RaidsHeatAccumulatorTests
    {
        private readonly RaidTuning _tuning = RaidTuning.CreateDefault();

        [Test]
        public void AddNoise_AddsRadiusAsTheWeight_25()
        {
            var heat = new HeatAccumulator(0f);
            heat.AddNoise(25f);
            Assert.That(heat.Value, Is.EqualTo(25f));
        }

        [Test]
        public void AddNoise_MultipleEventsAccumulate_60Plus25Plus10Is95()
        {
            var heat = new HeatAccumulator(0f);
            heat.AddNoise(60f);
            heat.AddNoise(25f);
            heat.AddNoise(10f);
            Assert.That(heat.Value, Is.EqualTo(95f));
        }

        [Test]
        public void AddNoise_ZeroAndNegativeRadii_AreIgnored()
        {
            var heat = new HeatAccumulator(0f);
            heat.AddNoise(0f);
            heat.AddNoise(-20f);
            Assert.That(heat.Value, Is.EqualTo(0f));
        }

        [Test]
        public void Decay_SixHours_HalvesExactly_100To50()
        {
            var heat = new HeatAccumulator(100f);
            heat.Decay(6f, _tuning);
            Assert.That(heat.Value, Is.EqualTo(50f).Within(RaidsTestSupport.Epsilon));
        }

        [Test]
        public void Decay_TwelveHours_Quarters_100To25()
        {
            var heat = new HeatAccumulator(100f);
            heat.Decay(12f, _tuning);
            Assert.That(heat.Value, Is.EqualTo(25f).Within(RaidsTestSupport.Epsilon));
        }

        [Test]
        public void Decay_ThreeHours_Is100TimesSqrtHalf_70p710678()
        {
            // 0.5^(3/6) = sqrt(0.5) = 0.70710678, so 100 -> 70.710678.
            var heat = new HeatAccumulator(100f);
            heat.Decay(3f, _tuning);
            Assert.That(heat.Value, Is.EqualTo(70.710678f).Within(1e-4f));
        }

        [Test]
        public void Decay_NegativeElapsed_IsANoOp()
        {
            var heat = new HeatAccumulator(100f);
            heat.Decay(-6f, _tuning);
            Assert.That(heat.Value, Is.EqualTo(100f));
        }

        [Test]
        public void Decay_ZeroHalfLife_IsANoOp()
        {
            var heat = new HeatAccumulator(100f);
            heat.Decay(6f, 0f);
            Assert.That(heat.Value, Is.EqualTo(100f));
        }

        [Test]
        public void Decay_NeverGoesNegative_AfterAThousandHours()
        {
            var heat = new HeatAccumulator(100f);
            heat.Decay(1000f, _tuning);
            Assert.That(heat.Value, Is.GreaterThanOrEqualTo(0f));
            Assert.That(heat.Value, Is.LessThan(0.001f));
        }

        [Test]
        public void Constructor_ClampsNegativeInitialHeatToZero()
        {
            var heat = new HeatAccumulator(-40f);
            Assert.That(heat.Value, Is.EqualTo(0f));
        }

        [Test]
        public void DecayThenAddNoise_Compounds_50Plus60Is110()
        {
            var heat = new HeatAccumulator(100f);
            heat.Decay(6f, _tuning);
            heat.AddNoise(60f);
            Assert.That(heat.Value, Is.EqualTo(110f).Within(RaidsTestSupport.Epsilon));
        }
    }
}
