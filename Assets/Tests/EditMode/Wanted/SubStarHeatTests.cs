// Sub-star heat: never dispatches, survives in Clean, decays after a quiet window and can escalate later.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class SubStarHeatTests
    {
        private static WantedHarness NewHarness(WantedTuning tuning = null)
        {
            var harness = new WantedHarness(tuning);
            harness.World.SetObserver(1, alive: true);
            harness.World.SetPerpetrator(100, x: 0f, z: 0f, houseId: 5);
            harness.World.SetCity(0f, 10, true, 0f, 0f);
            harness.World.RouteMeters = 0f;
            return harness;
        }

        [Test]
        public void SubStarReport_StaysCleanKeepsHeatAndDispatchesNothing()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Trespass, 0f, actId: 1u, police: true, sequence: 1u);

            h.System.Tick(0f);
            h.System.Tick(10f);

            Assert.AreEqual(8, h.System.GetHeat(100));
            Assert.AreEqual(0, h.System.GetStars(100));
            Assert.AreEqual(WantedPhase.Clean, h.System.GetPhase(100));

            List<WantedEvent> events = h.DrainEvents();
            Assert.AreEqual(0, Count(events, WantedEventKind.PoliceDispatched));
            Assert.AreEqual(0, Count(events, WantedEventKind.NoResponse));
            Assert.AreEqual(1, Count(events, WantedEventKind.ReportCompleted));
        }

        [Test]
        public void SubStarHeat_DecaysToZeroAfterQuietWindow()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Trespass, 0f, actId: 1u, police: true, sequence: 1u);
            h.System.Tick(0f);
            h.System.Tick(10f);
            Assert.AreEqual(8, h.System.GetHeat(100));

            h.System.Tick(129.9f);
            Assert.AreEqual(8, h.System.GetHeat(100));
            h.System.Tick(130f);
            Assert.AreEqual(0, h.System.GetHeat(100));
            Assert.AreEqual(WantedPhase.Clean, h.System.GetPhase(100));
        }

        [Test]
        public void SecondSubStarReport_RestartsDecayClock()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();
            tuning.TrespassHeat = 4;
            tuning.RebuildBaseHeat();
            WantedHarness h = NewHarness(tuning);
            h.Witness(1, 100, CrimeKind.Trespass, 0f, actId: 1u, police: true, sequence: 1u);
            h.Witness(1, 100, CrimeKind.Trespass, 6f, actId: 2u, police: true, sequence: 2u);

            h.System.Tick(0f);
            h.System.Tick(10f);
            Assert.AreEqual(4, h.System.GetHeat(100));
            h.System.Tick(16f);
            Assert.AreEqual(8, h.System.GetHeat(100));
            Assert.AreEqual(0, h.System.GetStars(100));

            h.System.Tick(129.9f);
            Assert.AreEqual(8, h.System.GetHeat(100));
            h.System.Tick(130f);
            Assert.AreEqual(8, h.System.GetHeat(100));
            h.System.Tick(136f);
            Assert.AreEqual(0, h.System.GetHeat(100));
        }

        [Test]
        public void TwoTrespasses_WithinWindowReachOneStarAndDispatch()
        {
            WantedHarness h = NewHarness();
            h.Witness(1, 100, CrimeKind.Trespass, 0f, actId: 1u, police: true, sequence: 1u);
            h.Witness(1, 100, CrimeKind.Trespass, 6f, actId: 2u, police: true, sequence: 2u);

            h.System.Tick(0f);
            h.System.Tick(10f);
            Assert.AreEqual(8, h.System.GetHeat(100));
            Assert.AreEqual(0, h.System.GetStars(100));

            h.System.Tick(16f);

            Assert.AreEqual(16, h.System.GetHeat(100));
            Assert.AreEqual(1, h.System.GetStars(100));
            Assert.AreEqual(WantedPhase.Responding, h.System.GetPhase(100));
            Assert.AreEqual(1, Count(h.DrainEvents(), WantedEventKind.PoliceDispatched));
        }

        [Test]
        public void Plan_WithZeroStarsReturnsNoStarsAndNoDispatch()
        {
            var city = new CityContext
            {
                Collapse01 = 0f,
                LivingOfficers = 10,
                HasStation = true,
                StationX = 0f,
                StationZ = 0f
            };

            ResponsePlan plan = ResponseModel.Plan(0, 0f, in city, WantedTuning.CreateDefault());

            Assert.IsFalse(plan.Dispatched);
            Assert.AreEqual(NoResponseReason.NoStars, plan.Reason);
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
