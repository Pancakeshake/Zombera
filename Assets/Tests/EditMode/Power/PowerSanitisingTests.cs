// Sanitising rules: null lists and entries, empty ids, duplicates, bad positions and bad magnitudes.
namespace Zombera.Tests.Power
{
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerSanitisingTests
    {
        [Test]
        public void NullLists_AreEmpty()
        {
            PowerGridState state = PowerNetworkBuilder.Build(null, null, null, null);

            Assert.AreEqual(0, state.Networks.Count);
            Assert.AreEqual(0, state.Loads.Count);
            Assert.AreEqual(0, state.DeadPoleIds.Count);
            Assert.AreEqual(0, state.RejectedIds.Count);
            Assert.IsFalse(state.AnyOverload);
            Assert.IsFalse(state.HasPower("x"));

            PowerLoadResult result;
            Assert.IsFalse(state.TryGetLoad(null, out result));
        }

        [Test]
        public void NullEntriesAndEmptyIds_AreIgnored()
        {
            var sources = new PowerSourceInput[]
            {
                null,
                new PowerSourceInput(string.Empty, 0f, 0f, 1000f, 12f, true),
                PowerTestSupport.Source("s", 0f, 0f, 1000f, 12f)
            };
            var loads = new PowerLoadInput[]
            {
                null,
                new PowerLoadInput(string.Empty, 1f, 0f, 60f, 0, true)
            };

            PowerGridState state = PowerTestSupport.Build(sources, null, loads);

            Assert.AreEqual(1, state.Networks.Count);
            Assert.AreEqual(0, state.Loads.Count);
            Assert.AreEqual(0, state.RejectedIds.Count);
        }

        [Test]
        public void DuplicatesAcrossAndWithinKinds_AreRejectedOnce()
        {
            var sources = new[] { PowerTestSupport.Source("x", 0f, 0f, 1000f, 12f) };
            var poles = new[]
            {
                PowerTestSupport.Pole("x", 1f, 0f),
                PowerTestSupport.Pole("x", 2f, 0f)
            };
            var loads = new[]
            {
                PowerTestSupport.Load("x", 1f, 0f, 60f, 0),
                PowerTestSupport.Load("y", 1f, 0f, 60f, 0),
                PowerTestSupport.Load("y", 2f, 0f, 60f, 0)
            };

            PowerGridState state = PowerTestSupport.Build(sources, poles, loads);

            CollectionAssert.AreEqual(new[] { "x", "y" }, state.RejectedIds);
            Assert.AreEqual(0, state.DeadPoleIds.Count);
            Assert.AreEqual(1, state.Loads.Count);
            Assert.AreEqual("y", state.Loads[0].Id);
        }

        [Test]
        public void BadPositions_NeverLink()
        {
            var sources = new[]
            {
                PowerTestSupport.Source("s", 0f, 0f, 1000f, 100f),
                PowerTestSupport.Source("inf", float.PositiveInfinity, 0f, 500f, 50f)
            };
            var poles = new[] { PowerTestSupport.Pole("p", float.NaN, 0f) };
            var loads = new[]
            {
                PowerTestSupport.Load("bad", float.NaN, 0f, 60f, 0),
                PowerTestSupport.Load("ok", 50f, 0f, 60f, 0)
            };

            PowerGridState state = PowerTestSupport.Build(sources, poles, loads);

            CollectionAssert.Contains(state.DeadPoleIds, "p");
            Assert.AreEqual(PowerLoadState.Unlinked, FindLoad(state, "bad").State);
            Assert.AreEqual(PowerLoadState.Powered, FindLoad(state, "ok").State);
            Assert.AreEqual(2, state.Networks.Count);
            Assert.AreEqual("inf", state.Networks[0].Id);
            Assert.AreEqual(500.0, state.Networks[0].AvailableWatts);
            Assert.AreEqual(0, state.Networks[0].LoadIds.Count);
        }

        [Test]
        public void NaNOrNegativeRatedWatts_BecomeZero()
        {
            var loads = new[] { PowerTestSupport.Load("l", 1f, 0f, 60f, 0) };

            PowerGridState nan = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, float.NaN, 12f) }, null, loads);
            PowerGridState negative = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, -500f, 12f) }, null, loads);

            Assert.AreEqual(0.0, nan.Networks[0].AvailableWatts);
            Assert.AreEqual(PowerLoadState.NoSource, nan.Loads[0].State);
            Assert.AreEqual(0.0, negative.Networks[0].AvailableWatts);
            Assert.AreEqual(PowerLoadState.NoSource, negative.Loads[0].State);
        }

        [Test]
        public void NaNOrNegativeRange_BecomesZero()
        {
            var loads = new[] { PowerTestSupport.Load("l", 0f, 0f, 60f, 0) };

            PowerGridState nan = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, float.NaN) }, null, loads);
            PowerGridState negative = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, -5f) }, null, loads);

            Assert.AreEqual(PowerLoadState.Unlinked, nan.Loads[0].State);
            Assert.AreEqual(PowerLoadState.Unlinked, negative.Loads[0].State);
        }

        [Test]
        public void NaNOrNegativeLoadWatts_BecomeZero()
        {
            var loads = new[]
            {
                PowerTestSupport.Load("nan", 1f, 0f, float.NaN, 0),
                PowerTestSupport.Load("negative", 2f, 0f, -60f, 0)
            };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 12f) }, null, loads);

            Assert.AreEqual(0.0, FindLoad(state, "nan").Watts);
            Assert.AreEqual(0.0, FindLoad(state, "negative").Watts);
            Assert.AreEqual(0.0, state.Networks[0].DemandWatts);
            Assert.AreEqual(PowerLoadState.Powered, FindLoad(state, "nan").State);
            Assert.AreEqual(PowerLoadState.Powered, FindLoad(state, "negative").State);
        }

        [Test]
        public void InfiniteLoadWatts_BecomeZeroAndAllNumbersStayFinite()
        {
            var loads = new[]
            {
                PowerTestSupport.Load("inf", 1f, 0f, float.PositiveInfinity, 0),
                PowerTestSupport.Load("normal", 2f, 0f, 60f, 1)
            };

            PowerGridState state = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 12f) }, null, loads);

            Assert.AreEqual(0.0, FindLoad(state, "inf").Watts);
            Assert.IsTrue(IsFinite(state.Networks[0].AvailableWatts));
            Assert.IsTrue(IsFinite(state.Networks[0].DemandWatts));
            Assert.IsTrue(IsFinite(state.Networks[0].UsedWatts));
            Assert.AreEqual(1000.0, state.Networks[0].AvailableWatts);
            Assert.AreEqual(60.0, state.Networks[0].DemandWatts);
            Assert.AreEqual(60.0, state.Networks[0].UsedWatts);
            Assert.IsFalse(state.Networks[0].Overloaded);
            Assert.AreEqual(PowerLoadState.Powered, FindLoad(state, "inf").State);
            Assert.AreEqual(PowerLoadState.Powered, FindLoad(state, "normal").State);
        }

        [Test]
        public void InfiniteSourceRatedWattsOrRange_BecomeZero()
        {
            var loads = new[] { PowerTestSupport.Load("l", 1f, 0f, 60f, 0) };

            PowerGridState rated = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, float.PositiveInfinity, 12f) }, null, loads);
            PowerGridState range = PowerTestSupport.Build(
                new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, float.PositiveInfinity) }, null, loads);

            Assert.AreEqual(0.0, rated.Networks[0].AvailableWatts);
            Assert.AreEqual(PowerLoadState.NoSource, rated.Loads[0].State);
            Assert.AreEqual(PowerLoadState.Unlinked, range.Loads[0].State);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        [Test]
        public void DuplicateWithinAKind_PicksTheSameEntryRegardlessOfOrder()
        {
            var forward = new[]
            {
                PowerTestSupport.Pole("p", 5f, 0f),
                PowerTestSupport.Pole("p", 100f, 0f)
            };
            var reversed = new[]
            {
                PowerTestSupport.Pole("p", 100f, 0f),
                PowerTestSupport.Pole("p", 5f, 0f)
            };
            var sources = new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 12f) };
            var loads = new[] { PowerTestSupport.Load("l", 6f, 0f, 60f, 0) };

            PowerGridState first = PowerTestSupport.Build(sources, forward, loads);
            PowerGridState second = PowerTestSupport.Build(sources, reversed, loads);

            Assert.AreEqual(PowerTestSupport.Dump(first), PowerTestSupport.Dump(second));
            CollectionAssert.AreEqual(new[] { "p" }, first.RejectedIds);
            Assert.AreEqual(0, first.DeadPoleIds.Count);
            Assert.AreEqual(PowerLoadState.Powered, first.Loads[0].State);
        }

        [Test]
        public void NullTuning_UsesTheDefault()
        {
            var sources = new[] { PowerTestSupport.Source("s", 0f, 0f, 1000f, 12f) };
            var poles = new[] { PowerTestSupport.Pole("p", 12f, 0f) };
            var loads = new[] { PowerTestSupport.Load("l", 20f, 0f, 60f, 0) };

            PowerGridState withNull = PowerNetworkBuilder.Build(sources, poles, loads, null);
            PowerGridState withDefault = PowerNetworkBuilder.Build(sources, poles, loads, PowerTuning.Default);

            Assert.AreEqual(PowerTestSupport.Dump(withDefault), PowerTestSupport.Dump(withNull));
            Assert.AreEqual(0, withNull.DeadPoleIds.Count);
            Assert.AreEqual(PowerLoadState.Powered, withNull.Loads[0].State);
        }

        private static PowerLoadResult FindLoad(PowerGridState state, string id)
        {
            PowerLoadResult load;
            Assert.IsTrue(state.TryGetLoad(id, out load), "missing load " + id);
            return load;
        }
    }
}
