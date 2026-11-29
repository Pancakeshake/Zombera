namespace Zombera.Tests.Power
{
    using NUnit.Framework;
    using Zombera.Power;

    public sealed class PowerEdgeBugRegressionTests
    {
        [Test]
        public void SheddingEveryLoadReportsZeroWattsUsed()
        {
            var source = PowerTestSupport.Source("source", 0f, 0f, 0.5f, 20f);
            var loads = new[]
            {
                PowerTestSupport.Load("large", 1f, 0f, 1L << 53, 0),
                PowerTestSupport.Load("small", 2f, 0f, 3f, 1)
            };

            PowerNetwork network = PowerTestSupport.Build(new[] { source }, null, loads).Networks[0];

            CollectionAssert.AreEqual(new[] { "large", "small" }, network.ShedLoadIds);
            Assert.That(network.UsedWatts, Is.Zero);
        }
    }
}
