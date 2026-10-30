// State-machine timing, pursuit, cooldown tail, memory and wave tests.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class StateMachineTests
    {
        private static WantedHarness NewHarness()
        {
            var h = new WantedHarness();
            h.World.SetObserver(1);
            h.World.SetPerpetrator(100, x: 0f, z: 0f);
            h.World.SetCity(0f, 10, true, 0f, 0f);
            h.World.RouteMeters = 0f;
            return h;
        }

        private static void AddPoliceCrime(WantedHarness h, CrimeKind crime, float time, uint sequence)
        {
            h.Witness(1, 100, crime, time, actId: sequence, police: true, sequence: sequence);
        }

        [Test]
        public void FullCycle_HasExactTimings()
        {
            WantedHarness h = NewHarness();
            AddPoliceCrime(h, CrimeKind.Pickpocket, 0f, 1u);

            h.System.Tick(0f);
            Assert.AreEqual(WantedPhase.Responding, h.System.GetPhase(100));
            Assert.IsTrue(h.System.TryGetStatus(100, out WantedStatus status));
            Assert.AreEqual(90f, status.ArrivalRemaining, 0.001f);

            h.System.Tick(89.9f);
            h.System.TryGetStatus(100, out status);
            Assert.AreEqual(0.1f, status.ArrivalRemaining, 0.001f);

            h.System.Tick(90f);
            Assert.AreEqual(WantedPhase.Searching, h.System.GetPhase(100));
            h.System.TryGetStatus(100, out status);
            Assert.AreEqual(30f, status.SearchRemaining, 0.001f);
            Assert.AreEqual(15f, status.SearchRadius, 0.001f);
            Assert.IsFalse(status.HousesAllowed);

            h.System.Tick(119.9f);
            h.System.TryGetStatus(100, out status);
            Assert.AreEqual(0.1f, status.SearchRemaining, 0.001f);
            Assert.AreEqual(74.8f, status.SearchRadius, 0.01f);

            h.System.Tick(120f);
            Assert.AreEqual(WantedPhase.Cooldown, h.System.GetPhase(100));
            h.System.TryGetStatus(100, out status);
            Assert.AreEqual(45f, status.CooldownRemaining, 0.001f);

            h.System.Tick(164.9f);
            Assert.AreEqual(1, h.System.GetStars(100));

            h.System.Tick(165f);
            Assert.AreEqual(WantedPhase.Clean, h.System.GetPhase(100));
            Assert.AreEqual(0, h.System.GetHeat(100));
            Assert.AreEqual(0, h.System.GetStars(100));
            h.System.TryGetStatus(100, out status);
            Assert.AreEqual(1, status.MemoryStars);
            Assert.AreEqual(300f, status.MemoryRemaining, 0.001f);

            List<WantedEvent> events = h.DrainEvents();
            Assert.IsTrue(Has(events, WantedEventKind.PoliceDispatched));
            Assert.IsTrue(Has(events, WantedEventKind.PoliceArrived));
            Assert.IsTrue(Has(events, WantedEventKind.SearchStarted));
            Assert.IsTrue(Has(events, WantedEventKind.CooldownStep));
            Assert.IsTrue(Has(events, WantedEventKind.Cleared));
        }

        [Test]
        public void Responding_WithAlertedOfficerGoesToPursuit()
        {
            WantedHarness h = NewHarness();
            h.World.SetAwareness(100, alerted: true);
            AddPoliceCrime(h, CrimeKind.Pickpocket, 0f, 1u);

            h.System.Tick(0f);

            Assert.AreEqual(WantedPhase.Pursuit, h.System.GetPhase(100));
            Assert.IsTrue(h.HasEvent(WantedEventKind.PursuitStarted));
        }

        [Test]
        public void Cooldown_ReSightGoesToPursuitAtCurrentStars()
        {
            WantedHarness h = NewHarness();
            AddPoliceCrime(h, CrimeKind.KillPolice, 0f, 1u);
            h.System.Tick(0f);
            h.System.Tick(30f);
            h.System.Tick(120f);
            Assert.AreEqual(WantedPhase.Cooldown, h.System.GetPhase(100));
            Assert.AreEqual(4, h.System.GetStars(100));

            h.World.SetAwareness(100, alerted: true, hasLastKnown: true, lastKnownX: 5f, lastKnownZ: 6f);
            h.System.Tick(121f);

            Assert.AreEqual(WantedPhase.Pursuit, h.System.GetPhase(100));
            Assert.AreEqual(4, h.System.GetStars(100));
        }

        [Test]
        public void FourStarCooldown_Uses120Then90Then60Then45()
        {
            WantedHarness h = NewHarness();
            AddPoliceCrime(h, CrimeKind.KillPolice, 0f, 1u);
            h.System.Tick(0f);
            h.System.Tick(30f);
            h.System.Tick(120f);

            h.System.Tick(239.9f);
            Assert.AreEqual(4, h.System.GetStars(100));
            h.System.Tick(240f);
            Assert.AreEqual(3, h.System.GetStars(100));
            Assert.AreEqual(60, h.System.GetHeat(100));
            h.System.TryGetStatus(100, out WantedStatus status);
            Assert.AreEqual(90f, status.CooldownRemaining, 0.001f);

            h.System.Tick(329.9f);
            Assert.AreEqual(3, h.System.GetStars(100));
            h.System.Tick(330f);
            Assert.AreEqual(2, h.System.GetStars(100));
            Assert.AreEqual(30, h.System.GetHeat(100));
            h.System.TryGetStatus(100, out status);
            Assert.AreEqual(60f, status.CooldownRemaining, 0.001f);

            h.System.Tick(390f);
            Assert.AreEqual(1, h.System.GetStars(100));
            Assert.AreEqual(10, h.System.GetHeat(100));
            h.System.TryGetStatus(100, out status);
            Assert.AreEqual(45f, status.CooldownRemaining, 0.001f);

            h.System.Tick(435f);
            Assert.AreEqual(0, h.System.GetStars(100));
            Assert.AreEqual(0, h.System.GetHeat(100));
            h.System.TryGetStatus(100, out status);
            Assert.AreEqual(4, status.MemoryStars);
            Assert.AreEqual(WantedPhase.Clean, h.System.GetPhase(100));
        }

        [Test]
        public void Memory_ReRaisesToPreviousMinusOneInsideFiveMinutes()
        {
            WantedHarness h = ReachCleanAtFourStars();
            h.World.SetAwareness(100, alerted: true);

            h.System.Tick(734f);

            Assert.AreEqual(WantedPhase.Pursuit, h.System.GetPhase(100));
            Assert.AreEqual(3, h.System.GetStars(100));
            Assert.AreEqual(60, h.System.GetHeat(100));
        }

        [Test]
        public void Memory_DoesNotRaiseAfterExpiry()
        {
            WantedHarness h = ReachCleanAtFourStars();
            h.World.SetAwareness(100, alerted: true);

            h.System.Tick(735f);

            Assert.AreEqual(WantedPhase.Clean, h.System.GetPhase(100));
            Assert.AreEqual(0, h.System.GetStars(100));
        }

        [Test]
        public void Memory_ReRaiseNeverDropsBelowOneStar()
        {
            WantedHarness h = NewHarness();
            AddPoliceCrime(h, CrimeKind.Pickpocket, 0f, 1u);
            h.System.Tick(0f);
            h.System.Tick(90f);
            h.System.Tick(120f);
            h.System.Tick(165f);
            Assert.AreEqual(WantedPhase.Clean, h.System.GetPhase(100));
            h.World.SetAwareness(100, alerted: true);

            h.System.Tick(200f);

            Assert.AreEqual(WantedPhase.Pursuit, h.System.GetPhase(100));
            Assert.AreEqual(1, h.System.GetStars(100));
        }

        [Test]
        public void NoResponse_GoneCityAgesCaseThroughCooldown()
        {
            WantedHarness h = NewHarness();
            h.World.SetCity(0.8f, 10, true, 0f, 0f);
            AddPoliceCrime(h, CrimeKind.Murder, 0f, 1u);

            h.System.Tick(0f);

            Assert.AreEqual(WantedPhase.Cooldown, h.System.GetPhase(100));
            Assert.AreEqual(3, h.System.GetStars(100));
            h.System.TryGetStatus(100, out WantedStatus status);
            Assert.AreEqual(90f, status.CooldownRemaining, 0.001f);
            List<WantedEvent> events = h.DrainEvents();
            bool found = false;
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Kind != WantedEventKind.NoResponse) continue;
                found = true;
                Assert.AreEqual(NoResponseReason.LawGone, events[i].Reason);
            }
            Assert.IsTrue(found);
        }

        [Test]
        public void FiveStars_EmitsWaveEverySixtySecondsInPursuit()
        {
            WantedHarness h = NewHarness();
            h.World.SetAwareness(100, alerted: true);
            AddPoliceCrime(h, CrimeKind.KillPolice, 0f, 1u);
            AddPoliceCrime(h, CrimeKind.Murder, 0f, 2u);

            h.System.Tick(0f);
            Assert.AreEqual(WantedPhase.Pursuit, h.System.GetPhase(100));
            Assert.AreEqual(1, Count(h.DrainEvents(), WantedEventKind.PoliceDispatched));

            h.System.Tick(59.9f);
            Assert.AreEqual(0, Count(h.DrainEvents(), WantedEventKind.PoliceDispatched));
            h.System.Tick(60f);
            Assert.AreEqual(1, Count(h.DrainEvents(), WantedEventKind.PoliceDispatched));
            h.System.Tick(120f);
            Assert.AreEqual(1, Count(h.DrainEvents(), WantedEventKind.PoliceDispatched));
        }

        [Test]
        public void Escalation_DispatchesExtraUnitsWithoutResettingArrival()
        {
            WantedHarness h = NewHarness();
            AddPoliceCrime(h, CrimeKind.Pickpocket, 0f, 1u);
            h.System.Tick(0f);
            h.DrainEvents();

            AddPoliceCrime(h, CrimeKind.Knockout, 5f, 2u);
            h.System.Tick(5f);

            Assert.AreEqual(WantedPhase.Responding, h.System.GetPhase(100));
            Assert.AreEqual(2, h.System.GetStars(100));
            h.System.TryGetStatus(100, out WantedStatus status);
            Assert.AreEqual(85f, status.ArrivalRemaining, 0.001f);
            List<WantedEvent> events = h.DrainEvents();
            Assert.AreEqual(1, Count(events, WantedEventKind.PoliceDispatched));
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].Kind != WantedEventKind.PoliceDispatched) continue;
                Assert.AreEqual(1, events[i].Cars);
                Assert.AreEqual(2, events[i].Officers);
            }
        }

        private static WantedHarness ReachCleanAtFourStars()
        {
            WantedHarness h = NewHarness();
            AddPoliceCrime(h, CrimeKind.KillPolice, 0f, 1u);
            h.System.Tick(0f);
            h.System.Tick(30f);
            h.System.Tick(120f);
            h.System.Tick(240f);
            h.System.Tick(330f);
            h.System.Tick(390f);
            h.System.Tick(435f);
            h.DrainEvents();
            return h;
        }

        private static bool Has(List<WantedEvent> events, WantedEventKind kind)
        {
            return Count(events, kind) > 0;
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
