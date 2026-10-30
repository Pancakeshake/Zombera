// Threshold, catalog, staffing and presence table tests.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class StarThresholdTests
    {
        private WantedTuning _tuning;

        [SetUp]
        public void SetUp()
        {
            _tuning = WantedTuning.CreateDefault();
        }

        [TestCase(0, 0)]
        [TestCase(9, 0)]
        [TestCase(10, 1)]
        [TestCase(29, 1)]
        [TestCase(30, 2)]
        [TestCase(59, 2)]
        [TestCase(60, 3)]
        [TestCase(99, 3)]
        [TestCase(100, 4)]
        [TestCase(159, 4)]
        [TestCase(160, 5)]
        [TestCase(200, 5)]
        [TestCase(250, 5)]
        public void StarsFor_UsesThresholdsAndClampsAtCap(int heat, int expected)
        {
            Assert.AreEqual(expected, StarThresholds.StarsFor(heat, _tuning));
        }

        [Test]
        public void ClampHeat_CapsAtTwoHundred()
        {
            Assert.AreEqual(200, StarThresholds.ClampHeat(250, _tuning));
            Assert.AreEqual(0, StarThresholds.ClampHeat(-5, _tuning));
        }

        [TestCase(0, 0)]
        [TestCase(1, 10)]
        [TestCase(2, 30)]
        [TestCase(3, 60)]
        [TestCase(4, 100)]
        [TestCase(5, 160)]
        public void ThresholdFor_ReturnsStarFloor(int stars, int expected)
        {
            Assert.AreEqual(expected, StarThresholds.ThresholdFor(stars, _tuning));
        }

        [Test]
        public void CrimeCatalog_HeatAndFlags()
        {
            Assert.AreEqual(8, CrimeCatalog.BaseHeat(CrimeKind.Trespass, _tuning));
            Assert.AreEqual(15, CrimeCatalog.BaseHeat(CrimeKind.RestrictedTrespass, _tuning));
            Assert.AreEqual(15, CrimeCatalog.BaseHeat(CrimeKind.ForcedEntry, _tuning));
            Assert.AreEqual(10, CrimeCatalog.BaseHeat(CrimeKind.Pickpocket, _tuning));
            Assert.AreEqual(12, CrimeCatalog.BaseHeat(CrimeKind.FailedPickpocket, _tuning));
            Assert.AreEqual(10, CrimeCatalog.BaseHeat(CrimeKind.ContainerTheft, _tuning));
            Assert.AreEqual(25, CrimeCatalog.BaseHeat(CrimeKind.VehicleTheft, _tuning));
            Assert.AreEqual(20, CrimeCatalog.BaseHeat(CrimeKind.Assault, _tuning));
            Assert.AreEqual(30, CrimeCatalog.BaseHeat(CrimeKind.Knockout, _tuning));
            Assert.AreEqual(60, CrimeCatalog.BaseHeat(CrimeKind.Murder, _tuning));
            Assert.AreEqual(40, CrimeCatalog.BaseHeat(CrimeKind.AssaultPolice, _tuning));
            Assert.AreEqual(100, CrimeCatalog.BaseHeat(CrimeKind.KillPolice, _tuning));
            Assert.AreEqual(10, CrimeCatalog.BaseHeat(CrimeKind.Vandalism, _tuning));
            Assert.AreEqual(40, CrimeCatalog.BaseHeat(CrimeKind.PoliceVehicleTheft, _tuning));
            Assert.AreEqual(0, CrimeCatalog.BaseHeat(CrimeKind.None, _tuning));
        }

        [Test]
        public void CrimeKind_ExistingValuesAreUnchangedAndVandalismIsAppended()
        {
            Assert.AreEqual(1, (int)CrimeKind.Trespass);
            Assert.AreEqual(4, (int)CrimeKind.Pickpocket);
            Assert.AreEqual(12, (int)CrimeKind.KillPolice);
            Assert.AreEqual(13, (int)CrimeKind.Vandalism);
            Assert.AreEqual(14, (int)CrimeKind.PoliceVehicleTheft);
        }

        [Test]
        public void CrimeCatalog_ComboRules()
        {
            Assert.AreEqual(5, CrimeCatalog.PerExtraAct(CrimeKind.Assault, _tuning));
            Assert.AreEqual(0, CrimeCatalog.PerExtraAct(CrimeKind.Murder, _tuning));
            Assert.AreEqual(20, CrimeCatalog.ExtraCap(CrimeKind.Assault, _tuning));
            Assert.AreEqual(0, CrimeCatalog.ExtraCap(CrimeKind.Knockout, _tuning));
            Assert.AreEqual(10f, CrimeCatalog.GroupWindowSeconds(CrimeKind.Assault, _tuning), 0.0001f);
            Assert.AreEqual(5f, CrimeCatalog.GroupWindowSeconds(CrimeKind.Trespass, _tuning), 0.0001f);
        }

        [Test]
        public void CrimeCatalog_GraceAndLaw()
        {
            Assert.IsTrue(CrimeCatalog.HasGrace(CrimeKind.Trespass));
            Assert.IsFalse(CrimeCatalog.HasGrace(CrimeKind.RestrictedTrespass));
            Assert.AreEqual(-10, CrimeCatalog.LawStandingDelta(CrimeKind.AssaultPolice, _tuning));
            Assert.AreEqual(-25, CrimeCatalog.LawStandingDelta(CrimeKind.KillPolice, _tuning));
            Assert.AreEqual(0, CrimeCatalog.LawStandingDelta(CrimeKind.Murder, _tuning));
            Assert.IsTrue(CrimeCatalog.IsCrime(CrimeKind.Murder));
            Assert.IsFalse(CrimeCatalog.IsCrime(CrimeKind.None));
        }

        // City total = max(2 x (1 + floor(residents/1500)), floor(residents/150)); 0 residents -> 0.
        [TestCase(0, 0, 0)]
        [TestCase(149, 1, 2)]
        [TestCase(150, 1, 2)]
        [TestCase(1499, 1, 9)]
        [TestCase(1500, 2, 10)]
        [TestCase(2023, 2, 13)]
        [TestCase(5000, 4, 33)]
        public void PoliceStaffing_CityTotalAndStations(int residents, int stations, int officers)
        {
            Assert.AreEqual(stations, PoliceStaffing.StationCount(residents));
            Assert.AreEqual(officers, PoliceStaffing.OfficersForCity(residents));
        }

        [Test]
        public void Presence_ClassifiesBands()
        {
            Assert.AreEqual(PolicePresence.Normal, PolicePresenceModel.Classify(0f, _tuning));
            Assert.AreEqual(PolicePresence.Normal, PolicePresenceModel.Classify(0.249f, _tuning));
            Assert.AreEqual(PolicePresence.Strained, PolicePresenceModel.Classify(0.25f, _tuning));
            Assert.AreEqual(PolicePresence.Collapsing, PolicePresenceModel.Classify(0.5f, _tuning));
            Assert.AreEqual(PolicePresence.Gone, PolicePresenceModel.Classify(0.75f, _tuning));
            Assert.AreEqual(1f, PolicePresenceModel.Multiplier(PolicePresence.Normal, _tuning), 0.0001f);
            Assert.AreEqual(1.5f, PolicePresenceModel.Multiplier(PolicePresence.Strained, _tuning), 0.0001f);
            Assert.AreEqual(2.5f, PolicePresenceModel.Multiplier(PolicePresence.Collapsing, _tuning), 0.0001f);
            Assert.AreEqual(5, PolicePresenceModel.MaxPackageStars(PolicePresence.Normal, _tuning));
            Assert.AreEqual(4, PolicePresenceModel.MaxPackageStars(PolicePresence.Strained, _tuning));
            Assert.AreEqual(2, PolicePresenceModel.MaxPackageStars(PolicePresence.Collapsing, _tuning));
            Assert.AreEqual(0, PolicePresenceModel.MaxPackageStars(PolicePresence.Gone, _tuning));
        }
    }
}
