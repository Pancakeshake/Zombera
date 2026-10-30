// Zombie observers must never reach the wanted core. A filtered zombie is modelled here the way the host
// produces it: a record whose crime the adapter already mapped to None, with an observer key the world does
// not know. The core must still consume it (cursor) but open no group and spend no report slot.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class ZombieObserverTests
    {
        private const long HumanObserver = 1L;
        private const long ZombieObserver = 900L;
        private const long Target = 100L;

        [TestCase(CrimeKind.Assault)]
        [TestCase(CrimeKind.Murder)]
        [TestCase(CrimeKind.Trespass)]
        public void ForObserver_ZombieGivesNone(CrimeKind crime)
        {
            Assert.AreEqual(CrimeKind.None, WitnessMapping.ForObserver(crime, true));
        }

        [TestCase(CrimeKind.Assault)]
        [TestCase(CrimeKind.Murder)]
        [TestCase(CrimeKind.Trespass)]
        public void ForObserver_NonZombieIsUnchanged(CrimeKind crime)
        {
            Assert.AreEqual(crime, WitnessMapping.ForObserver(crime, false));
        }

        [Test]
        public void HeatInflation_FourZombieActsDoNotDoubleTheHumanAssault()
        {
            WantedHarness h = NewHarness();
            for (int i = 0; i < 4; i++)
            {
                h.Witness(ZombieObserver + i, Target, CrimeKind.None, i, actId: (uint)(i + 1));
                h.System.Tick(i);
            }

            h.Witness(HumanObserver, Target, CrimeKind.Assault, 4f, actId: 50u, police: true);
            h.System.Tick(4f);
            Assert.AreEqual(20, h.System.GetHeat(Target));

            h.System.Tick(124f);
            Assert.AreEqual(20, h.System.GetHeat(Target));
        }

        [Test]
        public void SlotFlood_HundredZombieRecordsLeaveTheHumanReportAdmitted()
        {
            WantedHarness h = NewHarness();
            for (int i = 0; i < 100; i++)
            {
                h.Witness(ZombieObserver, Target, CrimeKind.None, 0f, actId: (uint)(i + 1));
            }
            h.Witness(HumanObserver, Target, CrimeKind.Pickpocket, 0f, actId: 999u, police: true);

            h.System.Tick(0f);

            Assert.AreEqual(10, h.System.GetHeat(Target));
            Assert.AreEqual(0, h.System.RejectedItems);
        }

        [Test]
        public void Cursor_ZombieRecordsStillAdvanceTheLedgerCursor()
        {
            WantedHarness h = NewHarness();
            h.Witness(ZombieObserver, Target, CrimeKind.None, 0f, actId: 1u);
            h.Witness(ZombieObserver + 1, Target, CrimeKind.None, 0f, actId: 2u);
            h.System.Tick(0f);

            h.Witness(HumanObserver, Target, CrimeKind.Pickpocket, 1f, actId: 3u, police: true);
            h.System.Tick(1f);

            Assert.AreEqual(10, h.System.GetHeat(Target));
            Assert.AreEqual(0, h.System.LedgerGapRecords);
        }

        [Test]
        public void NoneRecord_RaisesNoTrespassWarning()
        {
            WantedHarness h = NewHarness();
            h.Witness(ZombieObserver, Target, CrimeKind.None, 0f, actId: 1u);

            h.System.Tick(0f);

            Assert.IsFalse(h.HasEvent(WantedEventKind.TrespassWarning));
            Assert.AreEqual(0, h.System.PendingReportCount);
        }

        private static WantedHarness NewHarness()
        {
            var harness = new WantedHarness();
            harness.World.SetObserver(HumanObserver, alive: true);
            harness.World.SetPerpetrator(Target, x: 0f, z: 0f);
            return harness;
        }
    }
}
