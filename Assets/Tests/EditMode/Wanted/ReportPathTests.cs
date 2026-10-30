// Report path, absorption, assault combo, trespass, hash and ledger-gap tests.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class ReportPathTests
    {
        private WantedTuning _tuning;

        [SetUp]
        public void SetUp()
        {
            _tuning = WantedTuning.CreateDefault();
        }

        private static WantedHarness NewHarness()
        {
            var harness = new WantedHarness();
            harness.World.SetObserver(1, alive: true);
            harness.World.SetObserver(2, alive: true);
            harness.World.SetPerpetrator(100, x: 0f, z: 0f);
            return harness;
        }

        [Test]
        public void PoliceReport_CompletesImmediately()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 1u, police: true, sequence: 1u);

            h.System.Tick(0f);

            Assert.AreEqual(10, h.System.GetHeat(100));
            Assert.AreEqual(1, h.System.GetStars(100));
        }

        [Test]
        public void PhoneReport_CompletesAtEightSecondsNotBefore()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 1u, seed: 2, sequence: 1u);

            h.System.Tick(0f);
            Assert.AreEqual(0, h.System.GetHeat(100));
            h.System.Tick(7.9f);
            Assert.AreEqual(0, h.System.GetHeat(100));
            h.System.Tick(8f);
            Assert.AreEqual(10, h.System.GetHeat(100));
        }

        [Test]
        public void FleeReport_CompletesAtTwentyFiveSeconds()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 1u, seed: 1, sequence: 1u);

            h.System.Tick(0f);
            h.System.Tick(24.9f);
            Assert.AreEqual(0, h.System.GetHeat(100));
            h.System.Tick(25f);
            Assert.AreEqual(10, h.System.GetHeat(100));
        }

        [Test]
        public void FleeReport_CompletesEarlyBeyondSixtyMetres()
        {
            WantedHarness h = NewHarness();
            h.World.SetObserver(1, alive: true, x: 100f, z: 0f);
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 1u, seed: 1, sequence: 1u);

            h.System.Tick(1f);

            Assert.AreEqual(10, h.System.GetHeat(100));
        }

        [Test]
        public void KillingWitnessDuringPhoneDial_CancelsWithNoHeat()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 1u, seed: 2, sequence: 1u);
            h.System.Tick(0f);
            h.World.SetObserver(1, alive: false);

            h.System.Tick(1f);
            Assert.IsTrue(h.HasEvent(WantedEventKind.ReportCancelled));
            h.System.Tick(8f);
            Assert.AreEqual(0, h.System.GetHeat(100));
        }

        [Test]
        public void KnockoutWitnessDuringFlee_CancelsWithNoHeat()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 1u, seed: 1, sequence: 1u);
            h.System.Tick(0f);
            h.World.SetObserver(1, alive: true, incapacitated: true);

            h.System.Tick(2f);
            Assert.IsTrue(h.HasEvent(WantedEventKind.ReportCancelled));
            h.System.Tick(25f);
            Assert.AreEqual(0, h.System.GetHeat(100));
        }

        [Test]
        public void TwoWitnessesOfOneAct_AddHeatOnce()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 42u, police: true, sequence: 1u);
            h.Witness(2, 100, CrimeKind.Pickpocket, 0f, actId: 42u, police: true, sequence: 2u);

            h.System.Tick(0f);

            Assert.AreEqual(10, h.System.GetHeat(100));
            List<WantedEvent> events = h.DrainEvents();
            Assert.AreEqual(1, Count(events, WantedEventKind.ReportCompleted));
            Assert.AreEqual(1, Count(events, WantedEventKind.ReportAbsorbed));
        }

        [Test]
        public void FirstCancelledReport_LeavesSecondToWin()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 42u, seed: 2, sequence: 1u);
            h.Witness(2, 100, CrimeKind.Pickpocket, 0f, actId: 42u, seed: 2, sequence: 2u);

            h.System.Tick(0f);
            h.World.SetObserver(1, alive: false);
            h.System.Tick(1f);
            h.System.Tick(8f);

            Assert.AreEqual(10, h.System.GetHeat(100));
        }

        [Test]
        public void AllReportsCancelled_AddsNoHeat()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 42u, seed: 2, sequence: 1u);
            h.Witness(2, 100, CrimeKind.Pickpocket, 0f, actId: 42u, seed: 2, sequence: 2u);

            h.System.Tick(0f);
            h.World.SetObserver(1, alive: false);
            h.World.SetObserver(2, alive: false);
            h.System.Tick(1f);
            h.System.Tick(8f);

            Assert.AreEqual(0, h.System.GetHeat(100));
        }

        [Test]
        public void AssaultCombo_ThreeDistinctHitsAddThirty()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Assault, 0f, actId: 1u, police: true, sequence: 1u);
            h.Witness(1, 100, CrimeKind.Assault, 1f, actId: 2u, police: true, sequence: 2u);
            h.Witness(1, 100, CrimeKind.Assault, 2f, actId: 3u, police: true, sequence: 3u);

            h.System.Tick(2f);

            Assert.AreEqual(30, h.System.GetHeat(100));
        }

        [Test]
        public void AssaultCombo_SixHitsCapAtForty()
        {
            WantedHarness h = NewHarness();
            for (int i = 0; i < 6; i++)
            {
                h.Witness(1, 100, CrimeKind.Assault, i, actId: (uint)(i + 1), police: true, sequence: (uint)(i + 1));
            }

            h.System.Tick(5f);

            Assert.AreEqual(40, h.System.GetHeat(100));
        }

        [Test]
        public void AssaultCombo_TwoWitnessesOfSameHitCountAsOneAct()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Assault, 0f, actId: 7u, police: true, sequence: 1u);
            h.Witness(2, 100, CrimeKind.Assault, 0f, actId: 7u, police: true, sequence: 2u);

            h.System.Tick(0f);

            Assert.AreEqual(20, h.System.GetHeat(100));
        }

        [Test]
        public void Trespass_EmitsWarningAndLeavingDuringGraceAddsNoHeat()
        {
            WantedHarness h = NewHarness();
            h.World.SetPerpetrator(100, x: 0f, z: 0f, houseId: 5);
            h.Witness(1, 100, CrimeKind.Trespass, 0f, actId: 1u, seed: 2, sequence: 1u);

            h.System.Tick(0f);
            Assert.IsTrue(h.HasEvent(WantedEventKind.TrespassWarning));

            h.World.SetPerpetrator(100, x: 0f, z: 0f, houseId: -1);
            h.System.Tick(10f);

            Assert.AreEqual(0, h.System.GetHeat(100));
            Assert.AreEqual(0, h.System.PendingReportCount);
        }

        [Test]
        public void Trespass_StayingThroughGraceCompletesForEightHeat()
        {
            WantedHarness h = NewHarness();
            h.World.SetPerpetrator(100, x: 0f, z: 0f, houseId: 5);
            h.Witness(1, 100, CrimeKind.Trespass, 0f, actId: 1u, seed: 2, sequence: 1u);

            h.System.Tick(0f);
            h.System.Tick(9.9f);
            Assert.AreEqual(0, h.System.GetHeat(100));
            h.System.Tick(10f);
            Assert.AreEqual(1, h.System.PendingReportCount);
            h.System.Tick(17.9f);
            Assert.AreEqual(0, h.System.GetHeat(100));
            h.System.Tick(18f);
            Assert.AreEqual(8, h.System.GetHeat(100));
        }

        [Test]
        public void Hash01_IsStableForKnownSeeds()
        {
            Assert.AreEqual(0.62231958f, WitnessReportPolicy.Hash01(1), 0.000001f);
            Assert.AreEqual(0.02977455f, WitnessReportPolicy.Hash01(2), 0.000001f);
            Assert.AreEqual(0.06072301f, WitnessReportPolicy.Hash01(3), 0.000001f);
            Assert.AreEqual(0.91119081f, WitnessReportPolicy.Hash01(13), 0.000001f);
            Assert.AreEqual(0.93076319f, WitnessReportPolicy.Hash01(42), 0.000001f);

            Assert.AreEqual(ReportPath.Flee, WitnessReportPolicy.Choose(false, 1, 0f, _tuning));
            Assert.AreEqual(ReportPath.Phone, WitnessReportPolicy.Choose(false, 2, 0f, _tuning));
            Assert.AreEqual(ReportPath.Phone, WitnessReportPolicy.Choose(false, 3, 0f, _tuning));
            Assert.AreEqual(ReportPath.Flee, WitnessReportPolicy.Choose(false, 13, 0f, _tuning));
            Assert.AreEqual(ReportPath.Flee, WitnessReportPolicy.Choose(false, 42, 0f, _tuning));
            Assert.AreEqual(ReportPath.Police, WitnessReportPolicy.Choose(true, 2, 0f, _tuning));
        }

        [Test]
        public void Hash01_PhoneShareIsAboutSixtyPercentAndDropsWhenCollapsed()
        {
            int calm = 0;
            int collapsed = 0;
            for (int seed = 1; seed <= 10000; seed++)
            {
                if (WitnessReportPolicy.Choose(false, seed, 0f, _tuning) == ReportPath.Phone) calm++;
                if (WitnessReportPolicy.Choose(false, seed, 0.5f, _tuning) == ReportPath.Phone) collapsed++;
            }

            Assert.AreEqual(0.6f, calm / 10000f, 0.02f);
            Assert.AreEqual(0.3f, collapsed / 10000f, 0.02f);
        }

        [Test]
        public void LedgerGap_CountsRecordsAndEmitsOnlyOnce()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.None, 0f, sequence: 1u);
            h.System.Tick(0f);

            h.Witness(1, 100, CrimeKind.None, 0f, sequence: 5u);
            h.System.Tick(1f);
            Assert.AreEqual(3, h.System.LedgerGapRecords);
            List<WantedEvent> first = h.DrainEvents();
            Assert.AreEqual(1, Count(first, WantedEventKind.LedgerGap));

            h.Witness(1, 100, CrimeKind.None, 0f, sequence: 9u);
            h.System.Tick(2f);
            Assert.AreEqual(6, h.System.LedgerGapRecords);
            List<WantedEvent> second = h.DrainEvents();
            Assert.AreEqual(0, Count(second, WantedEventKind.LedgerGap));
        }

        private static int Count(List<WantedEvent> events, WantedEventKind kind)
        {
            int count = 0;
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Kind == kind) count++;
            }
            return count;
        }
    }
}
