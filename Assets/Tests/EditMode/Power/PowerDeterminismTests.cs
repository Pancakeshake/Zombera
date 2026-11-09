// Determinism: the whole state dump is identical for 25 seeded shuffles of a multi-network layout.
namespace Zombera.Tests.Power
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerDeterminismTests
    {
        [Test]
        public void Build_IsIndependentOfInputOrder()
        {
            List<PowerSourceInput> sources = Sources();
            List<PowerPoleInput> poles = Poles();
            List<PowerLoadInput> loads = Loads();

            string expected = PowerTestSupport.Dump(PowerTestSupport.Build(sources, poles, loads));
            var random = new Random(20260101);

            for (int i = 0; i < 25; i++)
            {
                List<PowerSourceInput> shuffledSources = PowerTestSupport.Shuffle(sources, random);
                List<PowerPoleInput> shuffledPoles = PowerTestSupport.Shuffle(poles, random);
                List<PowerLoadInput> shuffledLoads = PowerTestSupport.Shuffle(loads, random);

                string actual = PowerTestSupport.Dump(
                    PowerTestSupport.Build(shuffledSources, shuffledPoles, shuffledLoads));
                Assert.AreEqual(expected, actual, "input order changed the result on shuffle " + i);
            }
        }

        [Test]
        public void MultiNetworkLayout_HasTheExpectedShape()
        {
            PowerGridState state = PowerTestSupport.Build(Sources(), Poles(), Loads());

            Assert.AreEqual(3, state.Networks.Count);
            Assert.AreEqual("a", state.Networks[0].Id);
            Assert.AreEqual("c", state.Networks[1].Id);
            Assert.AreEqual("f", state.Networks[2].Id);
            CollectionAssert.AreEqual(new[] { "q2", "q3" }, state.DeadPoleIds);
            Assert.AreEqual("f", FindLoad(state, "cross").NetworkId);
            Assert.IsTrue(state.AnyOverload);
        }

        private static List<PowerSourceInput> Sources()
        {
            return new List<PowerSourceInput>
            {
                PowerTestSupport.Source("a", 0f, 0f, 2000f, 12f),
                PowerTestSupport.Source("b", 40f, 0f, 1000f, 10f),
                PowerTestSupport.Source("c", 100f, 0f, 600f, 12f),
                PowerTestSupport.Source("d", 100f, 5f, 600f, 6f),
                PowerTestSupport.Source("f", 80f, 10f, 800f, 12f),
                PowerTestSupport.StoppedSource("e", 48f, 12f, 500f, 12f)
            };
        }

        private static List<PowerPoleInput> Poles()
        {
            return new List<PowerPoleInput>
            {
                PowerTestSupport.Pole("p12", 12f, 0f),
                PowerTestSupport.Pole("p24", 24f, 0f),
                PowerTestSupport.Pole("p36", 36f, 0f),
                PowerTestSupport.Pole("p48", 48f, 0f),
                PowerTestSupport.Pole("p60", 60f, 0f),
                PowerTestSupport.Pole("q1", 112f, 0f),
                PowerTestSupport.Pole("q2", 200f, 0f),
                PowerTestSupport.Pole("q3", 250f, 0f)
            };
        }

        private static List<PowerLoadInput> Loads()
        {
            return new List<PowerLoadInput>
            {
                PowerTestSupport.Load("pump", 5f, 0f, 800f, 0),
                PowerTestSupport.Load("heater", 1f, 1f, 2500f, 1),
                PowerTestSupport.Load("tie_a", 20f, 5f, 100f, 0),
                PowerTestSupport.Load("tied", 30f, 0f, 10f, 0),
                PowerTestSupport.OffLoad("idle", 10f, 10f, 400f, 1),
                PowerTestSupport.Load("floodlight", 45f, 0f, 500f, 1),
                PowerTestSupport.Load("lamp", 66f, 0f, 60f, 2),
                PowerTestSupport.Load("cross", 70f, 5f, 60f, 0)
            };
        }

        private static PowerLoadResult FindLoad(PowerGridState state, string id)
        {
            PowerLoadResult load;
            Assert.IsTrue(state.TryGetLoad(id, out load), "missing load " + id);
            return load;
        }
    }
}
