// ScenarioLoaderTests.cs — the loader is strict at every depth; bad kinds and mixed comparators die.
using System.IO;
using NUnit.Framework;
using Zombera.BuildingLab.Sim;

namespace Zombera.BuildingLab.Tests
{
    public sealed class ScenarioLoaderTests
    {
        [Test]
        public void UnknownRootField_IsRejected()
        {
            Assert.Throws<InvalidDataException>(() =>
                ScenarioLoader.Parse("{\"name\":\"x\",\"kind\":\"pad-bands\",\"bogus\":1}"));
        }

        [Test]
        public void UnknownNestedField_IsRejected()
        {
            Assert.Throws<InvalidDataException>(() =>
                ScenarioLoader.Parse("{\"name\":\"x\",\"kind\":\"raid-curves\",\"raid\":{\"wat\":1}}"));
        }

        [Test]
        public void UnknownAssertionField_IsRejected()
        {
            Assert.Throws<InvalidDataException>(() =>
                ScenarioLoader.Parse("{\"name\":\"x\",\"kind\":\"pad-bands\",\"assertions\":[{\"metric\":\"m\",\"equals\":1,\"wat\":2}]}"));
        }

        [Test]
        public void UnknownKind_IsRejected()
        {
            Assert.Throws<InvalidDataException>(() =>
                ScenarioLoader.Parse("{\"name\":\"x\",\"kind\":\"not-a-kind\"}"));
        }

        [Test]
        public void TextAndScalarComparator_IsRejected()
        {
            Assert.Throws<InvalidDataException>(() =>
                ScenarioLoader.Parse("{\"name\":\"x\",\"kind\":\"pad-bands\",\"assertions\":[{\"metric\":\"m\",\"text\":\"A\",\"equals\":1}]}"));
        }

        [Test]
        public void ValidScenario_LoadsTypedValues()
        {
            LabScenario scenario = ScenarioLoader.Parse(
                "{\"name\":\"x\",\"kind\":\"pad-bands\",\"assertions\":[{\"metric\":\"pad.0_10.decision\",\"text\":\"FlattenImmediate\"}]}");
            Assert.AreEqual("pad-bands", scenario.Kind);
            Assert.AreEqual(1, scenario.Assertions.Count);
            Assert.AreEqual("pad.0_10.decision", scenario.Assertions[0].Metric);
            Assert.AreEqual("FlattenImmediate", scenario.Assertions[0].Text);
        }
    }
}
