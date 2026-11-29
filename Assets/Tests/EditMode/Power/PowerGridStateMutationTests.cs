namespace Zombera.Tests.Power
{
    using System;
    using System.Reflection;
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerGridStateMutationTests
    {
        [Test]
        public void MissingCollections_ProduceAnEmptyGrid()
        {
            PowerGridState grid = CreateGrid(null, null);

            Assert.That(grid.Networks, Is.Empty);
            Assert.That(grid.Loads, Is.Empty);
            Assert.That(grid.DeadPoleIds, Is.Empty);
            Assert.That(grid.RejectedIds, Is.Empty);
        }

        [Test]
        public void IdLists_PreservePositionsAndNormaliseMissingIdsInTheSnapshot()
        {
            var deadPoles = new[] { "pole", null };
            var rejected = new[] { null, "duplicate" };

            PowerGridState grid = CreateGrid(deadPoles, rejected);
            deadPoles[0] = "changed";
            rejected[1] = "changed";

            Assert.That(grid.DeadPoleIds, Is.EqualTo(new[] { "pole", string.Empty }));
            Assert.That(grid.RejectedIds, Is.EqualTo(new[] { string.Empty, "duplicate" }));
        }

        private static PowerGridState CreateGrid(string[] deadPoles, string[] rejected)
        {
            // The offline assembly exposes this internal constructor to tests, while Unity's assembly does not.
            return (PowerGridState)Activator.CreateInstance(typeof(PowerGridState),
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { null, null, deadPoles, rejected, false }, null);
        }
    }
}
