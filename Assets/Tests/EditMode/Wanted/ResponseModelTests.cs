// Response arrival table, no-response reasons and police-stop resolution tests.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class ResponseModelTests
    {
        private WantedTuning _tuning;

        [SetUp]
        public void SetUp()
        {
            _tuning = WantedTuning.CreateDefault();
        }

        private static CityContext City(float collapse, int officers, bool hasStation)
        {
            var city = new CityContext();
            city.Collapse01 = collapse;
            city.LivingOfficers = officers;
            city.HasStation = hasStation;
            city.StationX = 0f;
            city.StationZ = 0f;
            return city;
        }

        [Test]
        public void Arrival_TwoStarsCalmThirteenHundredMetresIs160()
        {
            CityContext city = City(0f, 10, true);
            ResponsePlan plan = ResponseModel.Plan(2, 1300f, in city, _tuning);

            Assert.IsTrue(plan.Dispatched);
            Assert.AreEqual(160f, plan.ArrivalSeconds, 0.001f);
            Assert.AreEqual(2, plan.PackageStars);
        }

        [Test]
        public void Arrival_FourStarsStrainedThirteenHundredMetresIs195()
        {
            CityContext city = City(0.4f, 10, true);
            ResponsePlan plan = ResponseModel.Plan(4, 1300f, in city, _tuning);

            Assert.IsTrue(plan.Dispatched);
            Assert.AreEqual(195f, plan.ArrivalSeconds, 0.001f);
            Assert.AreEqual(4, plan.PackageStars);
            Assert.IsTrue(plan.ArmedResponse);
        }

        [Test]
        public void Arrival_FiveStarsThreeThousandMetresIs290()
        {
            CityContext city = City(0f, 10, true);
            ResponsePlan plan = ResponseModel.Plan(5, 3000f, in city, _tuning);

            Assert.IsTrue(plan.Dispatched);
            Assert.AreEqual(290f, plan.ArrivalSeconds, 0.001f);
            Assert.AreEqual(4, plan.Cars);
            Assert.AreEqual(8, plan.Officers);
        }

        [Test]
        public void Arrival_FourStarsFourThousandMetresIsTooFar()
        {
            CityContext city = City(0f, 10, true);
            ResponsePlan plan = ResponseModel.Plan(4, 4000f, in city, _tuning);

            Assert.IsFalse(plan.Dispatched);
            Assert.AreEqual(NoResponseReason.TooFar, plan.Reason);
        }

        [Test]
        public void NoResponse_GoneCityUsesLawGoneBeforeOtherChecks()
        {
            CityContext city = City(0.8f, 0, false);
            ResponsePlan plan = ResponseModel.Plan(5, 0f, in city, _tuning);

            Assert.IsFalse(plan.Dispatched);
            Assert.AreEqual(NoResponseReason.LawGone, plan.Reason);
            Assert.AreEqual(0, plan.PackageStars);
        }

        [Test]
        public void NoResponse_NoStation()
        {
            CityContext city = City(0f, 10, false);
            ResponsePlan plan = ResponseModel.Plan(2, 0f, in city, _tuning);
            Assert.AreEqual(NoResponseReason.NoStation, plan.Reason);
        }

        [Test]
        public void NoResponse_NoOfficers()
        {
            CityContext city = City(0f, 0, true);
            ResponsePlan plan = ResponseModel.Plan(2, 0f, in city, _tuning);
            Assert.AreEqual(NoResponseReason.NoOfficers, plan.Reason);
        }

        [Test]
        public void Presence_CollapsingCapsFiveStarsAtTwoAndDisarms()
        {
            CityContext city = City(0.6f, 10, true);
            ResponsePlan plan = ResponseModel.Plan(5, 0f, in city, _tuning);

            Assert.IsTrue(plan.Dispatched);
            Assert.AreEqual(2, plan.PackageStars);
            Assert.AreEqual(2, plan.Cars);
            Assert.AreEqual(4, plan.Officers);
            Assert.IsFalse(plan.ArmedResponse);
            Assert.AreEqual(50f, plan.ArrivalSeconds, 0.001f);
        }

        [Test]
        public void NegativeRoute_FallsBackToStraightLineTimesOnePointFour()
        {
            var h = new WantedHarness();
            h.World.SetObserver(1);
            h.World.SetPerpetrator(100, x: 1000f, z: 0f);
            h.World.SetCity(0f, 10, true, 0f, 0f);
            h.World.RouteMeters = -1f;
            h.Witness(1, 100, CrimeKind.Pickpocket, 0f, actId: 1u, police: true, x: 1000f, z: 0f, sequence: 1u);
            h.Witness(1, 100, CrimeKind.Knockout, 0f, actId: 1u, police: true, x: 1000f, z: 0f, sequence: 2u);

            h.System.Tick(0f);

            Assert.AreEqual(2, h.System.GetStars(100));
            Assert.IsTrue(h.System.TryGetStatus(100, out WantedStatus status));
            Assert.AreEqual(170f, status.ArrivalRemaining, 0.001f);
        }

        [Test]
        public void StopAvailability_Matrix()
        {
            for (int stars = 0; stars <= 5; stars++)
            {
                bool low = stars >= 1 && stars <= 2;
                Assert.AreEqual(stars >= 1 && stars <= 3, PoliceStopModel.IsAvailable(PoliceStopOption.Surrender, stars));
                Assert.AreEqual(low, PoliceStopModel.IsAvailable(PoliceStopOption.Bribe, stars));
                Assert.AreEqual(low, PoliceStopModel.IsAvailable(PoliceStopOption.TalkDown, stars));
                Assert.AreEqual(stars == 1, PoliceStopModel.IsAvailable(PoliceStopOption.Intimidate, stars));
                Assert.AreEqual(low, PoliceStopModel.IsAvailable(PoliceStopOption.Flee, stars));
            }
        }

        [Test]
        public void Surrender_WithCurrencyPaysFineAndRaisesLaw()
        {
            StopResult result = PoliceStopModel.Resolve(PoliceStopOption.Surrender, true, 2, true, 1000, _tuning);

            Assert.AreEqual(0, result.NewStars);
            Assert.AreEqual(1000, result.FineCash);
            Assert.AreEqual(5, result.LawDelta);
            Assert.IsTrue(result.Confiscate);
            Assert.AreEqual(0f, result.JailHours, 0.0001f);
        }

        [Test]
        public void Surrender_WithCurrencyCannotPayGoesToJail()
        {
            StopResult result = PoliceStopModel.Resolve(PoliceStopOption.Surrender, true, 2, true, 50, _tuning);

            Assert.AreEqual(0, result.NewStars);
            Assert.AreEqual(0, result.FineCash);
            Assert.AreEqual(8f, result.JailHours, 0.0001f);
            Assert.IsTrue(result.Confiscate);
        }

        [Test]
        public void Surrender_WithoutCurrencyConfiscatesAndDetains()
        {
            StopResult result = PoliceStopModel.Resolve(PoliceStopOption.Surrender, true, 3, false, 0, _tuning);

            Assert.AreEqual(0, result.NewStars);
            Assert.AreEqual(1f, result.DetentionHours, 0.0001f);
            Assert.AreEqual(0f, result.JailHours, 0.0001f);
            Assert.AreEqual(0, result.FineCash);
            Assert.IsTrue(result.Confiscate);
        }

        [Test]
        public void Bribe_WithoutCurrencyIsUnavailableAndLeavesStars()
        {
            StopResult result = PoliceStopModel.Resolve(PoliceStopOption.Bribe, true, 2, false, 0, _tuning);

            Assert.AreEqual(2, result.NewStars);
            Assert.AreEqual(0, result.BribeCash);
        }

        [Test]
        public void Bribe_SuccessClearsAndFailureRaisesStar()
        {
            StopResult success = PoliceStopModel.Resolve(PoliceStopOption.Bribe, true, 2, true, 500, _tuning);
            Assert.AreEqual(0, success.NewStars);
            Assert.AreEqual(2000, success.BribeCash);

            StopResult failure = PoliceStopModel.Resolve(PoliceStopOption.Bribe, false, 2, true, 500, _tuning);
            Assert.AreEqual(3, failure.NewStars);
        }

        [Test]
        public void TalkDown_SuccessDropsOneStarAndFailureInsists()
        {
            StopResult success = PoliceStopModel.Resolve(PoliceStopOption.TalkDown, true, 2, true, 0, _tuning);
            Assert.AreEqual(1, success.NewStars);

            StopResult minimum = PoliceStopModel.Resolve(PoliceStopOption.TalkDown, true, 1, true, 0, _tuning);
            Assert.AreEqual(0, minimum.NewStars);

            StopResult failure = PoliceStopModel.Resolve(PoliceStopOption.TalkDown, false, 2, true, 0, _tuning);
            Assert.AreEqual(2, failure.NewStars);
            Assert.IsTrue(failure.OfficerInsists);
        }

        [Test]
        public void Intimidate_SuccessClearsWithLawCostAndFailureAttacks()
        {
            StopResult success = PoliceStopModel.Resolve(PoliceStopOption.Intimidate, true, 1, true, 0, _tuning);
            Assert.AreEqual(0, success.NewStars);
            Assert.AreEqual(-5, success.LawDelta);

            StopResult failure = PoliceStopModel.Resolve(PoliceStopOption.Intimidate, false, 1, true, 0, _tuning);
            Assert.AreEqual(2, failure.NewStars);
            Assert.IsTrue(failure.OfficerAttacks);
        }

        [Test]
        public void Flee_StartsPursuit()
        {
            StopResult result = PoliceStopModel.Resolve(PoliceStopOption.Flee, false, 2, true, 0, _tuning);
            Assert.IsTrue(result.StartPursuit);
            Assert.AreEqual(2, result.NewStars);
        }
    }
}
