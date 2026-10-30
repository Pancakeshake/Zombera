// Vandalism: Stealth's WitnessKind 6, 10 heat, no grace/combo/law effect, one star on report.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class VandalismTests
    {
        [Test]
        public void ReportedVandalism_AddsTenHeatAndReachesOneStar()
        {
            var h = new WantedHarness();
            h.World.SetObserver(1, alive: true);
            h.World.SetPerpetrator(100, x: 0f, z: 0f);
            h.World.SetCity(0f, 10, true, 0f, 0f);
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Vandalism, 0f, actId: 1u, police: true, sequence: 1u);

            h.System.Tick(0f);
            h.System.Tick(10f);

            Assert.AreEqual(10, h.System.GetHeat(100));
            Assert.AreEqual(1, h.System.GetStars(100));
            Assert.AreEqual(WantedPhase.Responding, h.System.GetPhase(100));
            Assert.AreEqual(1, h.CountEvents(WantedEventKind.PoliceDispatched));
        }

        [Test]
        public void Vandalism_HasNoGraceNoComboAndNoLawDelta()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();

            Assert.IsFalse(CrimeCatalog.HasGrace(CrimeKind.Vandalism));
            Assert.AreEqual(0, CrimeCatalog.PerExtraAct(CrimeKind.Vandalism, tuning));
            Assert.AreEqual(0, CrimeCatalog.ExtraCap(CrimeKind.Vandalism, tuning));
            Assert.AreEqual(0, CrimeCatalog.LawStandingDelta(CrimeKind.Vandalism, tuning));
        }
    }
}
