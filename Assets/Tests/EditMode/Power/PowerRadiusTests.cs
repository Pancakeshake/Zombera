// Radius rules: inclusive at the range, XZ horizontal only, and a zero range reaching nothing.
namespace Zombera.Tests.Power
{
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerRadiusTests
    {
        [Test]
        public void Load_InsideExactlyAndBeyondRange()
        {
            PowerGridState inside = BuildLoadAt(9.0f);
            PowerGridState exactly = BuildLoadAt(10.0f);
            PowerGridState beyond = BuildLoadAt(10.01f);

            Assert.AreEqual(PowerLoadState.Powered, inside.Loads[0].State);
            Assert.AreEqual(PowerLoadState.Powered, exactly.Loads[0].State);
            Assert.AreEqual("s", exactly.Loads[0].NetworkId);
            Assert.AreEqual(PowerLoadState.Unlinked, beyond.Loads[0].State);
            Assert.AreEqual(string.Empty, beyond.Loads[0].NetworkId);
        }

        [Test]
        public void Distance_IsHorizontalXzOnly()
        {
            var sources = new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 10f) };
            var loads = new[] { PowerTestSupport.Load("l", 6f, 8f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            Assert.AreEqual(PowerLoadState.Powered, state.Loads[0].State);
            Assert.AreEqual("s", state.Loads[0].NetworkId);
        }

        [Test]
        public void Distance_ZOnlyBeyondRange_DoesNotLink()
        {
            var sources = new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 10f) };
            var loads = new[] { PowerTestSupport.Load("l", 0f, 11f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            // dx = 0, dz = 11: 121 > 100, so the load is out of range.
            Assert.AreEqual(PowerLoadState.Unlinked, state.Loads[0].State);
            Assert.AreEqual(string.Empty, state.Loads[0].NetworkId);
        }

        [Test]
        public void RangeZero_ReachesNothingEvenAtZeroDistance()
        {
            var sources = new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 0f) };
            var loads = new[] { PowerTestSupport.Load("l", 0f, 0f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            Assert.AreEqual(PowerLoadState.Unlinked, state.Loads[0].State);
            Assert.AreEqual(1, state.Networks.Count);
            Assert.AreEqual(1000.0, state.Networks[0].AvailableWatts);
        }

        [Test]
        public void RangeZero_SourceToSourceDoesNotLink()
        {
            var sources = new[]
            {
                PowerTestSupport.Source("a", 0f, 0f, 1000f, 0f),
                PowerTestSupport.Source("b", 0f, 0f, 1000f, 0f)
            };

            PowerGridState state = PowerTestSupport.Build(sources, null, null);

            Assert.AreEqual(2, state.Networks.Count);
            Assert.AreEqual("a", state.Networks[0].Id);
            Assert.AreEqual("b", state.Networks[1].Id);
        }

        private static PowerGridState BuildLoadAt(float x)
        {
            var sources = new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 10f) };
            var loads = new[] { PowerTestSupport.Load("l", x, 0f, 60f, 0) };
            return PowerTestSupport.Build(sources, null, loads);
        }
    }
}
