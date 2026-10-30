// Pure tests for DispatchPlanner: opening package, per-car seating, and the 5-star pursuit wave.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class DispatchPlannerTests
    {
        private WantedTuning _tuning;

        [SetUp]
        public void SetUp()
        {
            _tuning = WantedTuning.CreateDefault();
        }

        private static WantedEvent Dispatch(int stars, int cars, int officers, float seconds)
        {
            return new WantedEvent
            {
                Kind = WantedEventKind.PoliceDispatched,
                Stars = stars,
                Cars = cars,
                Officers = officers,
                Seconds = seconds
            };
        }

        [Test]
        public void OneStarPackage_IsOneCarTwoOfficers()
        {
            Assert.IsTrue(DispatchPlanner.TryPlan(Dispatch(1, 1, 2, 90f), _tuning, out DispatchPlan plan));

            Assert.IsTrue(plan.Dispatch);
            Assert.AreEqual(1, plan.Cars);
            Assert.AreEqual(2, plan.Officers);
            Assert.AreEqual(2, plan.OfficersPerCar);
            Assert.AreEqual(90f, plan.ArrivalSeconds, 0.001f);
            Assert.IsFalse(plan.ArmedResponse);
            Assert.AreEqual(0, plan.WaveIndex);
        }

        [Test]
        public void FourStarPackage_IsArmedAtThirtySeconds()
        {
            Assert.IsTrue(DispatchPlanner.TryPlan(Dispatch(4, 4, 8, 30f), _tuning, out DispatchPlan plan));

            Assert.AreEqual(4, plan.Cars);
            Assert.AreEqual(8, plan.Officers);
            Assert.AreEqual(2, plan.OfficersPerCar);
            Assert.IsTrue(plan.ArmedResponse);
        }

        [Test]
        public void SpawnRequests_AreSeatedTwoPerCar()
        {
            DispatchPlanner.TryPlan(Dispatch(3, 3, 6, 45f), _tuning, out DispatchPlan plan);
            var requests = new SpawnRequest[8];

            int written = DispatchPlanner.WriteSpawnRequests(in plan, requests, 0.35f);

            Assert.AreEqual(6, written);
            Assert.AreEqual(0, requests[0].CarIndex);
            Assert.AreEqual(0, requests[0].SeatIndex);
            Assert.AreEqual(0, requests[1].CarIndex);
            Assert.AreEqual(1, requests[1].SeatIndex);
            Assert.AreEqual(1, requests[2].CarIndex);
            Assert.AreEqual(2, requests[5].CarIndex);
            Assert.AreEqual(1, requests[5].SeatIndex);
            Assert.AreEqual(0.35f, requests[1].DelaySeconds, 0.0001f);
            Assert.AreEqual(0f, requests[2].DelaySeconds, 0.0001f);
        }

        [Test]
        public void WaveAtFiveStars_IsFourCarsEightOfficersWithNoDelay()
        {
            Assert.IsTrue(DispatchPlanner.TryWave(5, _tuning, out DispatchPlan plan));

            Assert.IsTrue(plan.Dispatch);
            Assert.AreEqual(4, plan.Cars);
            Assert.AreEqual(8, plan.Officers);
            Assert.AreEqual(1, plan.WaveIndex);
            Assert.AreEqual(0f, plan.ArrivalSeconds, 0.001f);
            Assert.IsTrue(plan.ArmedResponse);
        }

        [Test]
        public void WaveBelowFiveStars_DoesNotExist()
        {
            Assert.IsFalse(DispatchPlanner.TryWave(4, _tuning, out DispatchPlan plan));
            Assert.IsFalse(plan.Dispatch);
        }

        [Test]
        public void NoOfficers_DoesNotDispatch()
        {
            Assert.IsFalse(DispatchPlanner.TryPlan(Dispatch(2, 2, 0, 60f), _tuning, out DispatchPlan plan));
            Assert.IsFalse(plan.Dispatch);
        }

        [Test]
        public void WrongEventKind_DoesNotDispatch()
        {
            WantedEvent cleared = Dispatch(2, 2, 4, 60f);
            cleared.Kind = WantedEventKind.Cleared;

            Assert.IsFalse(DispatchPlanner.TryPlan(in cleared, _tuning, out DispatchPlan plan));
            Assert.IsFalse(plan.Dispatch);
        }

        [Test]
        public void SpawnRequests_AreBoundedByTheDestinationBuffer()
        {
            DispatchPlanner.TryPlan(Dispatch(4, 4, 8, 30f), _tuning, out DispatchPlan plan);
            var requests = new SpawnRequest[3];

            int written = DispatchPlanner.WriteSpawnRequests(in plan, requests, 0.35f);

            Assert.AreEqual(3, written);
        }
    }
}
