// Gun discharge: witness kind 11, one shot counted once, absorbed by a nearby assault/murder.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class GunDischargeTests
    {
        private static WantedHarness NewHarness()
        {
            var h = new WantedHarness();
            h.World.SetObserver(1, alive: true);
            h.World.SetObserver(2, alive: true);
            h.World.SetPerpetrator(100, x: 0f, z: 0f);
            h.World.SetPerpetrator(200, x: 0f, z: 0f);
            h.World.SetCity(0f, 10, true, 0f, 0f);
            h.World.RouteMeters = 0f;
            return h;
        }

        [Test]
        public void WitnessMapping_KindElevenIsGunDischargeAndAZombieDropsIt()
        {
            Assert.AreEqual(11, WitnessMapping.GunDischarge);
            Assert.AreEqual(CrimeKind.GunDischarge, WitnessMapping.Map(11));
            Assert.AreEqual(CrimeKind.GunDischarge, WitnessMapping.ForObserver(CrimeKind.GunDischarge, false));
            Assert.AreEqual(CrimeKind.None, WitnessMapping.ForObserver(CrimeKind.GunDischarge, true));
        }

        [Test]
        public void CrimeCatalog_GunDischargeUsesItsOwnStackAndAbsorptionTable()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();

            Assert.AreEqual(6, CrimeCatalog.BaseHeat(CrimeKind.GunDischarge, tuning));
            Assert.AreEqual(1, CrimeCatalog.PerExtraAct(CrimeKind.GunDischarge, tuning));
            Assert.AreEqual(6, CrimeCatalog.ExtraCap(CrimeKind.GunDischarge, tuning));
            Assert.AreEqual(10f, CrimeCatalog.GroupWindowSeconds(CrimeKind.GunDischarge, tuning));

            Assert.IsTrue(CrimeCatalog.AbsorbsGunDischarge(CrimeKind.Assault));
            Assert.IsTrue(CrimeCatalog.AbsorbsGunDischarge(CrimeKind.Murder));
            Assert.IsTrue(CrimeCatalog.AbsorbsGunDischarge(CrimeKind.AssaultPolice));
            Assert.IsTrue(CrimeCatalog.AbsorbsGunDischarge(CrimeKind.KillPolice));
            Assert.IsFalse(CrimeCatalog.AbsorbsGunDischarge(CrimeKind.GunDischarge));
            Assert.IsFalse(CrimeCatalog.AbsorbsGunDischarge(CrimeKind.Vandalism));
        }

        [Test]
        public void OnePoliceReportedDischarge_AddsSixHeatAndNoStar()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.GunDischarge, 0f, actId: 1u, police: true, sequence: 1u);

            h.System.Tick(0f);

            Assert.AreEqual(6, h.System.GetHeat(100));
            Assert.AreEqual(0, h.System.GetStars(100));
        }

        [Test]
        public void SustainedFire_StacksToTwelveAndNeverReachesTwoStars()
        {
            WantedHarness h = NewHarness();
            for (int i = 0; i < 60; i++)
            {
                h.Witness(1, 100, CrimeKind.GunDischarge, i, actId: (uint)(i + 1), police: true, sequence: (uint)(i + 1));
                h.System.Tick(i);
                if (i == 4)
                {
                    Assert.AreEqual(10, h.System.GetHeat(100));
                    Assert.AreEqual(1, h.System.GetStars(100));
                }
                if (i == 6) Assert.AreEqual(12, h.System.GetHeat(100));
            }

            Assert.AreEqual(12, h.System.GetHeat(100));
            Assert.AreEqual(1, h.System.GetStars(100));
        }

        [Test]
        public void TwoWitnessesOfTheSameDischargeCountOneAct()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.GunDischarge, 0f, actId: 42u, police: true, sequence: 1u);
            h.Witness(2, 100, CrimeKind.GunDischarge, 0f, actId: 42u, police: true, sequence: 2u);

            h.System.Tick(0f);

            Assert.AreEqual(6, h.System.GetHeat(100));
            Assert.AreEqual(0, h.System.GetStars(100));
        }

        [Test]
        public void GapLongerThanTheWindow_StartsANewGroup()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.GunDischarge, 0f, actId: 1u, police: true, sequence: 1u);
            h.System.Tick(0f);
            Assert.AreEqual(6, h.System.GetHeat(100));

            h.Witness(1, 100, CrimeKind.GunDischarge, 11f, actId: 2u, police: true, sequence: 2u);
            h.System.Tick(11f);

            Assert.AreEqual(12, h.System.GetHeat(100));
        }

        [Test]
        public void NonPoliceReport_IncludesEarlierActsOnceAtCompletion()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.GunDischarge, 0f, actId: 1u, seed: 2, sequence: 1u);
            h.Witness(1, 100, CrimeKind.GunDischarge, 1f, actId: 2u, seed: 2, sequence: 2u);
            h.Witness(1, 100, CrimeKind.GunDischarge, 2f, actId: 3u, seed: 2, sequence: 3u);

            h.System.Tick(2f);
            Assert.AreEqual(0, h.System.GetHeat(100));
            h.System.Tick(7.9f);
            Assert.AreEqual(0, h.System.GetHeat(100));
            h.System.Tick(8f);

            Assert.AreEqual(8, h.System.GetHeat(100));
        }

        [Test]
        public void DischargeThenAssault_CountsOnlyTheAssault()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.GunDischarge, 0f, actId: 1u, seed: 2, sequence: 1u);
            h.Witness(1, 100, CrimeKind.Assault, 1f, actId: 2u, seed: 2, sequence: 2u);

            h.System.Tick(1f);
            Assert.AreEqual(0, h.System.GetHeat(100));
            h.System.Tick(9f);

            Assert.AreEqual(20, h.System.GetHeat(100));
        }

        [Test]
        public void AssaultThenDischarge_CountsOnlyTheAssault()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Assault, 0f, actId: 1u, seed: 2, sequence: 1u);
            h.Witness(1, 100, CrimeKind.GunDischarge, 1f, actId: 2u, seed: 2, sequence: 2u);

            h.System.Tick(1f);
            h.System.Tick(8f);

            Assert.AreEqual(20, h.System.GetHeat(100));
        }

        [TestCase(CrimeKind.Assault, 20)]
        [TestCase(CrimeKind.Murder, 60)]
        [TestCase(CrimeKind.AssaultPolice, 40)]
        [TestCase(CrimeKind.KillPolice, 100)]
        public void DischargeThenAbsorbingCrime_DischargeAddsNothing(CrimeKind crime, int expectedHeat)
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.GunDischarge, 0f, actId: 1u, seed: 2, sequence: 1u);
            h.Witness(1, 100, crime, 1f, actId: 2u, police: true, sequence: 2u);

            h.System.Tick(2f);

            Assert.AreEqual(expectedHeat, h.System.GetHeat(100));
        }

        [Test]
        public void ReportedDischargeThenAssault_KeepsBothHeatContributions()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.GunDischarge, 0f, actId: 1u, police: true, sequence: 1u);
            h.System.Tick(0f);
            Assert.AreEqual(6, h.System.GetHeat(100));

            h.Witness(1, 100, CrimeKind.Assault, 1f, actId: 2u, police: true, sequence: 2u);
            h.System.Tick(1f);

            Assert.AreEqual(26, h.System.GetHeat(100));
        }

        [Test]
        public void DifferentTargetsAssault_DoesNotAbsorbTheDischarge()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.GunDischarge, 0f, actId: 1u, seed: 2, sequence: 1u);
            h.Witness(1, 200, CrimeKind.Assault, 1f, actId: 2u, police: true, sequence: 2u);

            h.System.Tick(1f);
            h.System.Tick(8f);

            Assert.AreEqual(6, h.System.GetHeat(100));
            Assert.AreEqual(20, h.System.GetHeat(200));
        }

        [Test]
        public void DischargeAfterTheAssaultWindow_CountsAgain()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Assault, 0f, actId: 1u, police: true, sequence: 1u);
            h.System.Tick(0f);
            Assert.AreEqual(20, h.System.GetHeat(100));

            h.Witness(1, 100, CrimeKind.GunDischarge, 11f, actId: 2u, police: true, sequence: 2u);
            h.System.Tick(11f);

            Assert.AreEqual(26, h.System.GetHeat(100));
        }

        [Test]
        public void AssaultPerActBehaviour_IsUnchanged()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Assault, 0f, actId: 1u, police: true, sequence: 1u);
            h.Witness(1, 100, CrimeKind.Assault, 1f, actId: 2u, police: true, sequence: 2u);
            h.Witness(1, 100, CrimeKind.Assault, 2f, actId: 3u, police: true, sequence: 3u);
            h.System.Tick(2f);
            Assert.AreEqual(30, h.System.GetHeat(100));

            for (int i = 3; i < 6; i++)
            {
                h.Witness(1, 100, CrimeKind.Assault, i, actId: (uint)(i + 1), police: true, sequence: (uint)(i + 1));
            }
            h.System.Tick(5f);

            Assert.AreEqual(40, h.System.GetHeat(100));
        }
    }
}
