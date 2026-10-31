// Helper-model, query, capacity and reset tests that the scenario tests do not cover.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class LimitsAndQueriesTests
    {
        [Test]
        public void CooldownModel_StepByStarAndMemoryFloor()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();
            Assert.AreEqual(45f, CooldownModel.StepSeconds(1, tuning), 0.001f);
            Assert.AreEqual(60f, CooldownModel.StepSeconds(2, tuning), 0.001f);
            Assert.AreEqual(90f, CooldownModel.StepSeconds(3, tuning), 0.001f);
            Assert.AreEqual(120f, CooldownModel.StepSeconds(4, tuning), 0.001f);
            Assert.AreEqual(180f, CooldownModel.StepSeconds(5, tuning), 0.001f);
            Assert.AreEqual(4, CooldownModel.MemoryRaiseStars(5));
            Assert.AreEqual(1, CooldownModel.MemoryRaiseStars(2));
            Assert.AreEqual(1, CooldownModel.MemoryRaiseStars(1));
            Assert.AreEqual(1, CooldownModel.MemoryRaiseStars(0));
        }

        [Test]
        public void SearchModel_RadiusGrowsAndCaps()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();
            Assert.AreEqual(15f, SearchModel.Radius(0f, tuning), 0.001f);
            Assert.AreEqual(35f, SearchModel.Radius(10f, tuning), 0.001f);
            Assert.AreEqual(75f, SearchModel.Radius(30f, tuning), 0.001f);
            Assert.AreEqual(80f, SearchModel.Radius(1000f, tuning), 0.001f);
            Assert.AreEqual(30f, SearchModel.SearchSeconds(1, tuning), 0.001f);
            Assert.AreEqual(120f, SearchModel.SearchSeconds(5, tuning), 0.001f);
            Assert.IsFalse(SearchModel.HousesAllowed(2, tuning));
            Assert.IsTrue(SearchModel.HousesAllowed(3, tuning));
        }

        [Test]
        public void SearchModel_PointsAreDeterministicAndInsideRadius()
        {
            float previousX = 0f;
            float previousZ = 0f;
            bool differs = false;
            for (int i = 0; i < 100; i++)
            {
                SearchModel.PointAt(10f, 20f, i, 80f, out float x, out float z);
                SearchModel.PointAt(10f, 20f, i, 80f, out float x2, out float z2);
                Assert.AreEqual(x, x2);
                Assert.AreEqual(z, z2);

                float dx = x - 10f;
                float dz = z - 20f;
                Assert.LessOrEqual(dx * dx + dz * dz, 80f * 80f + 0.01f);
                if (i > 0 && (x != previousX || z != previousZ)) differs = true;
                previousX = x;
                previousZ = z;
            }
            Assert.IsTrue(differs);
        }

        [Test]
        public void Queries_ReportSquadAndReset()
        {
            var h = new WantedHarness();
            h.World.SetObserver(1);
            h.World.SetObserver(2);
            h.World.SetPerpetrator(100, x: 0f, z: 0f);
            h.World.SetPerpetrator(200, x: 0f, z: 0f);
            h.World.SetCity();
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Murder, 0f, actId: 1u, police: true, sequence: 1u);
            h.Witness(2, 200, CrimeKind.Murder, 0f, actId: 1u, seed: 2, sequence: 2u);
            h.System.Tick(0f);

            Assert.AreEqual(3, h.System.GetStars(100));
            Assert.AreEqual(3, h.System.SquadMaxStars(new long[] { 100L, 200L }, 2));
            Assert.AreEqual(0, h.System.SquadMaxStars(null, 0));

            var views = new ReportView[4];
            Assert.AreEqual(1, h.System.PendingReportsFor(200, views));
            Assert.AreEqual(ReportPath.Phone, views[0].Path);
            Assert.AreEqual(8f, views[0].Remaining, 0.001f);
            Assert.AreEqual(CrimeKind.Murder, views[0].Crime);

            h.System.ResetAll();
            Assert.AreEqual(0, h.System.GetStars(100));
            Assert.AreEqual(0, h.System.PendingReportCount);
            Assert.AreEqual(0, h.System.LedgerGapRecords);
        }

        [Test]
        public void Searching_ClockKeepsRunningInsideClosedHouse()
        {
            var h = new WantedHarness();
            h.World.SetObserver(1);
            h.World.SetPerpetrator(100, x: 0f, z: 0f, houseId: 5, insideClosedHouse: true);
            h.World.SetCity();
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 1u, police: true, sequence: 1u);
            h.System.Tick(0f);
            h.System.Tick(90f);
            Assert.AreEqual(WantedPhase.Searching, h.System.GetPhase(100));

            h.System.Tick(100f);
            h.System.TryGetStatus(100, out WantedStatus first);
            h.System.Tick(110f);
            h.System.TryGetStatus(100, out WantedStatus second);

            Assert.IsFalse(first.HousesAllowed);
            Assert.Greater(second.SearchRemaining, 0f);
            Assert.Less(second.SearchRemaining, first.SearchRemaining);
            Assert.AreEqual(WantedPhase.Searching, h.System.GetPhase(100));
        }

        [Test]
        public void Capacity_PerpetratorsAreRejectedWithoutThrowing()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();
            tuning.MaxPerpetrators = 1;
            var h = new WantedHarness(tuning);
            h.World.SetObserver(1);
            h.World.SetPerpetrator(100);
            h.World.SetPerpetrator(200);
            h.World.SetCity();
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Murder, 0f, actId: 1u, police: true, sequence: 1u);
            h.Witness(1, 200, CrimeKind.Murder, 0f, actId: 1u, police: true, sequence: 2u);

            h.System.Tick(0f);

            Assert.AreEqual(1, h.System.RejectedItems);
            Assert.AreEqual(3, h.System.GetStars(100));
            Assert.AreEqual(0, h.System.GetStars(200));
        }

        [Test]
        public void Capacity_GroupsAreRejectedWithoutThrowing()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();
            tuning.MaxGroups = 1;
            var h = new WantedHarness(tuning);
            h.World.SetObserver(1);
            h.World.SetPerpetrator(100);
            h.World.SetCity();
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Murder, 0f, actId: 1u, police: true, sequence: 1u);
            h.Witness(1, 100, CrimeKind.Knockout, 0f, actId: 1u, police: true, sequence: 2u);

            h.System.Tick(0f);

            Assert.AreEqual(1, h.System.RejectedItems);
            Assert.AreEqual(3, h.System.GetStars(100));
        }

        [Test]
        public void Capacity_ReportsAreRejectedWithoutThrowing()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();
            tuning.MaxPendingReports = 1;
            var h = new WantedHarness(tuning);
            h.World.SetObserver(1);
            h.World.SetObserver(2);
            h.World.SetPerpetrator(100);
            h.World.SetCity();
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Murder, 0f, actId: 1u, seed: 2, sequence: 1u);
            h.Witness(2, 100, CrimeKind.Murder, 0f, actId: 1u, seed: 3, sequence: 2u);

            h.System.Tick(0f);
            Assert.AreEqual(1, h.System.RejectedItems);

            h.System.Tick(8f);
            Assert.AreEqual(3, h.System.GetStars(100));
        }

        [Test]
        public void Events_OverflowDropsOldestAndCounts()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();
            tuning.EventCapacity = 2;
            var h = new WantedHarness(tuning);
            h.World.SetObserver(1);
            h.World.SetPerpetrator(100);
            h.World.SetCity();
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.Murder, 0f, actId: 1u, police: true, sequence: 1u);

            h.System.Tick(0f);

            Assert.Greater(h.System.DroppedEvents, 0);
            var buffer = new WantedEvent[8];
            int count = h.System.DrainEvents(buffer);
            Assert.AreEqual(2, count);
            Assert.AreEqual(0, h.System.DrainEvents(buffer));
        }
    }
}
