// HorseWaterQuery tests: the Core seam returns zero until a bridge registers, then the bridge's depth.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HorseWaterQueryTests
    {
        private sealed class FakeWaterQuery : IHorseWaterQuery
        {
            public float WaterDepthAt(float x, float z) => x + z;
        }

        [TearDown]
        public void ClearQuery()
        {
            HorseWaterQuery.SetQuery(null);
        }

        [Test]
        public void NoBridge_ReturnsZero()
        {
            HorseWaterQuery.SetQuery(null);

            Assert.That(HorseWaterQuery.HasQuery, Is.False);
            Assert.That(HorseWaterQuery.WaterDepthAt(3f, 4f), Is.Zero);
        }

        [Test]
        public void RegisteredBridge_AnswersTheDepth()
        {
            HorseWaterQuery.SetQuery(new FakeWaterQuery());

            Assert.That(HorseWaterQuery.HasQuery, Is.True);
            Assert.That(HorseWaterQuery.WaterDepthAt(3f, 4f), Is.EqualTo(7f));
        }
    }
}
