using NUnit.Framework;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class SmokeTests
    {
        [Test]
        public void Harness_Runs()
        {
            Assert.That(true, Is.True);
        }
    }
}
