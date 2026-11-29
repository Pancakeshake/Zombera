using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    [TestFixture]
    public sealed class MaterializationBudgetTests
    {
        private int _savedCap;

        [SetUp]
        public void SetUp()
        {
            _savedCap = ZombieCap.HardCap;
            ZombieCap.Configure(260);
        }

        [TearDown]
        public void TearDown() => ZombieCap.Configure(_savedCap);

        [TestCase(16, 65536, 16384, 500)]
        [TestCase(8, 16384, 8192, 380)]
        [TestCase(6, 16384, 6144, 260)]
        [TestCase(4, 8192, 2048, 150)]
        [TestCase(32, 131072, 2048, 150)]
        [TestCase(6, 65536, 24576, 260)]
        public void WeakestComponentDeterminesTier(int cores, int ram, int vram, int expected)
        {
            Assert.That(MaterializationBudget.ForHardware(cores, ram, vram), Is.EqualTo(expected));
        }

        [TestCase(0, 16384, 8192)]
        [TestCase(8, -1, 8192)]
        [TestCase(8, 16384, 0)]
        public void UnknownHardwareUsesFallback(int cores, int ram, int vram)
        {
            Assert.That(MaterializationBudget.ForHardware(cores, ram, vram), Is.EqualTo(260));
        }

        [TestCase(380, 0, 380)]
        [TestCase(380, -5, 380)]
        [TestCase(380, 10, 50)]
        [TestCase(380, 900, 500)]
        [TestCase(150, 420, 420)]
        public void ResolveAppliesPositiveOverrideWithinLimits(int hardwareCap, int overrideCap, int expected)
        {
            Assert.That(MaterializationBudget.Resolve(hardwareCap, overrideCap), Is.EqualTo(expected));
        }

        [TestCase(10, 50)]
        [TestCase(9000, 500)]
        public void ConfigureClampsToLimits(int cap, int expected)
        {
            ZombieCap.Configure(cap);
            Assert.That(ZombieCap.HardCap, Is.EqualTo(expected));
        }

        [TestCase(150)]
        [TestCase(260)]
        [TestCase(380)]
        [TestCase(500)]
        public void AmbientRampFollowsTheCap(int tier)
        {
            ZombieCap.Configure(tier);
            Assert.That(ZombieCap.ClampBudget(ZombieCap.RampCeiling(160, 500)), Is.EqualTo(tier));
        }

        [Test]
        public void SerializedRampCeilingBelowTheCapWins()
        {
            ZombieCap.Configure(500);
            Assert.That(ZombieCap.RampCeiling(160, 300), Is.EqualTo(300));
            Assert.That(ZombieCap.RampCeiling(400, 300), Is.EqualTo(400), "the base budget is never cut");
        }

        [Test]
        public void LedgerAndBudgetFollowConfiguredCap()
        {
            ZombieCap.Configure(380);
            var ledger = new ZombieMaterializationLedger<object>();
            Assert.That(ledger.CanMaterialize(7, 379), Is.True);
            Assert.That(ledger.CanMaterialize(7, 380), Is.False);
            Assert.That(ZombieCap.ClampBudget(1000), Is.EqualTo(380));
        }
    }
}
