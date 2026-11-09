// Grid state surface: ordinal ordering of loads and dead poles, lookups and HasPower.
namespace Zombera.Tests.Power
{
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerGridStateTests
    {
        [Test]
        public void LoadsAndDeadPoles_AreOrdinalSorted()
        {
            var sources = new[]
            {
                PowerTestSupport.Source("s", 0f, 0f, 1000f, 100f),
                PowerTestSupport.Source("t", 500f, 0f, 1000f, 12f)
            };
            var poles = new[]
            {
                PowerTestSupport.Pole("z", 300f, 0f),
                PowerTestSupport.Pole("q", 400f, 0f)
            };
            var loads = new[]
            {
                PowerTestSupport.Load("c", 1f, 0f, 60f, 0),
                PowerTestSupport.Load("a", 2f, 0f, 60f, 0),
                PowerTestSupport.Load("b", 3f, 0f, 60f, 0)
            };

            PowerGridState state = PowerTestSupport.Build(sources, poles, loads);

            CollectionAssert.AreEqual(new[] { "a", "b", "c" }, LoadIds(state));
            CollectionAssert.AreEqual(new[] { "q", "z" }, state.DeadPoleIds);
        }

        [Test]
        public void TryGetLoadAndHasPower()
        {
            var loads = new[]
            {
                PowerTestSupport.Load("on", 1f, 0f, 60f, 0),
                PowerTestSupport.OffLoad("off", 2f, 0f, 60f, 0)
            };
            var state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 12f) },
                null,
                loads);

            PowerLoadResult on;
            PowerLoadResult off;
            PowerLoadResult missing;

            Assert.IsTrue(state.TryGetLoad("on", out on));
            Assert.AreEqual(PowerLoadState.Powered, on.State);
            Assert.AreEqual("s", on.NetworkId);
            Assert.IsTrue(state.TryGetLoad("off", out off));
            Assert.AreEqual(PowerLoadState.SwitchedOff, off.State);
            Assert.IsFalse(state.TryGetLoad("missing", out missing));
            Assert.IsNull(missing);
            Assert.IsFalse(state.TryGetLoad(null, out missing));

            Assert.IsTrue(state.HasPower("on"));
            Assert.IsFalse(state.HasPower("off"));
            Assert.IsFalse(state.HasPower("missing"));
            Assert.IsFalse(state.HasPower(null));
        }

        [Test]
        public void UnlinkedLoad_HasEmptyNetworkId()
        {
            var loads = new[] { PowerTestSupport.Load("l", 500f, 0f, 60f, 0) };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 12f) },
                null,
                loads);

            Assert.AreEqual(PowerLoadState.Unlinked, state.Loads[0].State);
            Assert.AreEqual(string.Empty, state.Loads[0].NetworkId);
            Assert.AreEqual(0, state.Networks[0].LoadIds.Count);
        }

        private static string[] LoadIds(PowerGridState state)
        {
            var ids = new string[state.Loads.Count];
            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = state.Loads[i].Id;
            }

            return ids;
        }
    }
}
