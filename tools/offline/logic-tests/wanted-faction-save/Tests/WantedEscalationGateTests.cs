// F4 Wanted escalation gate: stars 1-5 map to a proportional police -> Army QRF -> Special Ops response,
// with no skipped tier, a step-wise cooldown decay and capture/restore parity mid-case.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Tests.Wanted;
using Zombera.Wanted;
using Zombera.Wanted.Host;

namespace Zombera.Logic.WantedFactionSave.Tests
{
    public sealed class WantedEscalationGateTests
    {
        [Test]
        public void ResponseGrowsWithStars_ArmedFromFour_WavesOnlyAtFive()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();
            var city = new CityContext { Collapse01 = 0f, LivingOfficers = 10, HasStation = true };
            int lastOfficers = 0;
            for (int stars = 1; stars <= 5; stars++)
            {
                ResponsePlan plan = ResponseModel.Plan(stars, 1300f, in city, tuning);
                Assert.IsTrue(plan.Dispatched, "stars " + stars);
                Assert.GreaterOrEqual(plan.Officers, lastOfficers, "officers fell at stars " + stars);
                Assert.AreEqual(stars >= 4, plan.ArmedResponse, "armed at stars " + stars);
                Assert.AreEqual(stars == 5, DispatchPlanner.TryWave(stars, tuning, out _), "wave at stars " + stars);
                lastOfficers = plan.Officers;
            }
        }

        [Test]
        public void TierFor_MapsStarsAndTriggers()
        {
            Assert.AreEqual(GovernmentTier.None, Tier(0, 0f, false, 0));
            for (int stars = 1; stars <= 3; stars++)
            {
                Assert.AreEqual(GovernmentTier.Police, Tier(stars, 600f, false, 0), "stars " + stars);
            }

            Assert.AreEqual(GovernmentTier.Police, Tier(4, 89f, false, 0));
            Assert.AreEqual(GovernmentTier.ArmyQrf, Tier(4, 90f, false, 0));
            Assert.AreEqual(GovernmentTier.ArmyQrf, Tier(5, 600f, false, 0), "stars alone stop at the QRF");
            Assert.AreEqual(GovernmentTier.ArmyQrf, Tier(2, 0f, true, 0), "an officer kill calls the QRF");
            Assert.AreEqual(GovernmentTier.Police, Tier(1, 0f, false, GovernmentEscalationRule.QrfBounty, 4001f));
            Assert.AreEqual(GovernmentTier.ArmyQrf, Tier(1, 0f, false, GovernmentEscalationRule.QrfBounty, 4000f));
            Assert.AreEqual(GovernmentTier.SpecOps, Tier(1, 0f, false, GovernmentEscalationRule.SpecOpsBounty, 99999f));
            var senior = new EscalationInput { Stars = 1, SeniorGovernmentKilled = true };
            Assert.AreEqual(GovernmentTier.SpecOps, GovernmentEscalationRule.TierFor(in senior));
        }

        [Test]
        public void FiveStarEscapeCareer_ClimbsEveryTierInOrder()
        {
            long bounty = 0;
            var tiers = new List<GovernmentTier> { Tier(1, 0f, false, bounty, 3000f) };
            int escapes = 0;
            while (tiers[tiers.Count - 1] != GovernmentTier.SpecOps && escapes < 100)
            {
                bounty = GovernmentEscalationRule.AddBounty(bounty, GovernmentEscalationRule.EscapeBounty(5));
                escapes++;
                tiers.Add(Tier(1, 0f, false, bounty, 3000f));
            }

            AssertNoSkippedTier(tiers);
            Assert.AreEqual(GovernmentTier.Police, tiers[0]);
            Assert.AreEqual(GovernmentTier.SpecOps, tiers[tiers.Count - 1]);
            Assert.AreEqual(14, escapes, "200,000 / 15,000 per five-star escape");
            Assert.AreEqual(1000000, GovernmentEscalationRule.AddBounty(990000, 15000), "bounty caps at Most Wanted");
        }

        [Test]
        public void CooldownDecay_StepsStarsAndTierDownOneAtATime()
        {
            WantedHarness h = NewHarness();
            var times = new[] { 0f, 30f, 120f, 239.9f, 240f, 330f, 390f, 435f };
            var stars = new List<int>();
            var tiers = new List<GovernmentTier>();
            for (int i = 0; i < times.Length; i++)
            {
                h.System.Tick(times[i]);
                int now = h.System.GetStars(100);
                stars.Add(now);
                tiers.Add(Tier(now, now >= GovernmentEscalationRule.QrfStars ? times[i] : 0f, false, 0));
            }

            CollectionAssert.AreEqual(new[] { 4, 4, 4, 4, 3, 2, 1, 0 }, stars);
            CollectionAssert.AreEqual(new[] { GovernmentTier.Police, GovernmentTier.Police, GovernmentTier.ArmyQrf }, tiers.GetRange(0, 3), "QRF after the 90 s hold");
            for (int i = 3; i < stars.Count; i++)
            {
                Assert.LessOrEqual(stars[i - 1] - stars[i], 1, "stars dropped more than one step at " + times[i]);
                Assert.LessOrEqual((int)tiers[i], (int)tiers[i - 1], "tier rose during cooldown at " + times[i]);
                Assert.LessOrEqual((int)tiers[i - 1] - (int)tiers[i], 1, "tier skipped a step at " + times[i]);
            }

            Assert.AreEqual(GovernmentTier.ArmyQrf, tiers[2]);
            Assert.AreEqual(GovernmentTier.None, tiers[tiers.Count - 1]);
        }

        [Test]
        public void CaptureRestoreMidCooldown_KeepsStarsHeatAndTier()
        {
            WantedHarness h = NewHarness();
            h.System.Tick(0f);
            h.System.Tick(30f);
            h.System.Tick(120f);
            h.System.Tick(240f);
            var snapshot = new WantedSnapshot(h.Tuning);
            h.System.Capture(snapshot);
            var restored = new WantedSystem(h.Tuning, h.Source, h.World);
            restored.Restore(snapshot);

            foreach (float time in new[] { 240f, 330f, 390f, 435f })
            {
                h.System.Tick(time);
                restored.Tick(time);
                Assert.AreEqual(h.System.GetStars(100), restored.GetStars(100), "stars at " + time);
                Assert.AreEqual(h.System.GetHeat(100), restored.GetHeat(100), "heat at " + time);
                Assert.AreEqual(h.System.GetPhase(100), restored.GetPhase(100), "phase at " + time);
                Assert.AreEqual(Tier(h.System.GetStars(100), 0f, false, 0), Tier(restored.GetStars(100), 0f, false, 0));
            }

            Assert.AreEqual(0, restored.GetStars(100));
        }

        private static WantedHarness NewHarness()
        {
            var h = new WantedHarness();
            h.World.SetObserver(1);
            h.World.SetPerpetrator(100, x: 0f, z: 0f);
            h.World.SetCity(0f, 10, true, 0f, 0f);
            h.World.RouteMeters = 0f;
            h.Witness(1, 100, CrimeKind.KillPolice, 0f, actId: 1u, police: true, sequence: 1u);
            return h;
        }

        private static GovernmentTier Tier(int stars, float secondsAtQrf, bool officerKilled, long bounty, float armyMeters = 99999f)
        {
            var input = new EscalationInput
            {
                Stars = stars,
                SecondsAtQrfStars = secondsAtQrf,
                OfficerKilledInCase = officerKilled,
                Bounty = bounty,
                ArmySiteMeters = armyMeters
            };
            return GovernmentEscalationRule.TierFor(in input);
        }

        private static void AssertNoSkippedTier(List<GovernmentTier> tiers)
        {
            for (int i = 1; i < tiers.Count; i++)
            {
                int step = (int)tiers[i] - (int)tiers[i - 1];
                Assert.IsTrue(step == 0 || step == 1, "tier jumped " + tiers[i - 1] + " -> " + tiers[i]);
            }
        }
    }
}
