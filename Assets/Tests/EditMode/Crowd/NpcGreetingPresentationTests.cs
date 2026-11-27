using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Core;
using Zombera.World.Crowd;
using Zombera.World.Population;

namespace Zombera.Tests.Crowd
{
    [TestFixture]
    public sealed class NpcGreetingPresentationTests
    {
        [Test]
        public void SameFloor_IsFiniteInclusiveAndGatesTheTick()
        {
            Assert.That(NpcGreetingPresentation.SameFloor(0f, 1f, 1f), Is.True);
            Assert.That(NpcGreetingPresentation.SameFloor(0f, 1.01f, 1f), Is.False);
            Assert.That(NpcGreetingPresentation.SameFloor(float.NaN, 0f, 1f), Is.False);
            Assert.That(NpcGreetingPresentation.SameFloor(0f, float.PositiveInfinity, 1f), Is.False);
            Assert.That(NpcGreetingPresentation.SameFloor(0f, 0f, float.NaN), Is.False);
            Assert.That(NpcGreetingPresentation.SameFloor(0f, 0f, -1f), Is.False);

            var state = new NpcGreetingState();
            var events = new List<NpcGreetingEvent>(1);
            var policy = Policy();

            Assert.That(NpcGreetingTick.Run(Pair(1f), state, policy, 0.0, events), Is.EqualTo(1),
                "1 m is inclusive");
            state.Reset();
            Assert.That(NpcGreetingTick.Run(Pair(1.01f), state, policy, 2.0, events), Is.EqualTo(0));
            Assert.That(state.LastDifferentFloorPairs, Is.EqualTo(1));
            state.Reset();
            Assert.That(NpcGreetingTick.Run(Pair(float.NaN), state, policy, 4.0, events), Is.EqualTo(0));
            Assert.That(state.LastDifferentFloorPairs, Is.EqualTo(1), "NaN is not a floor");
        }

        [Test]
        public void DuplicateLiveHouseName_DoesNotMergeDifferentStoreIndexes()
        {
            var state = new NpcGreetingState();
            var events = new List<NpcGreetingEvent>(1);
            var policy = Policy();
            var pair = new List<NpcGreetingPerson>
            {
                WorkPerson(0, 1206, 0f),
                WorkPerson(238, 1196, 1f)
            };

            Assert.That(NpcGreetingTick.Run(pair, state, policy, 0.0, events), Is.EqualTo(0),
                "seed-42 house-0-859 is two different work houses");
            Assert.That(state.LastSamePlacePairs, Is.EqualTo(0));

            pair[1] = WorkPerson(238, 1206, 1f);
            Assert.That(NpcGreetingTick.Run(pair, state, policy, 0.0, events), Is.EqualTo(1),
                "the exact same store index is the same workplace");
            Assert.That(events[0].HouseId, Is.EqualTo("house-0-859"));
        }

        [Test]
        public void CallerWithoutStoreHouseKey_StillMatchesByHouseId()
        {
            var events = new List<NpcGreetingEvent>(1);
            var pair = Pair(0f);

            Assert.That(NpcGreetingTick.Run(pair, new NpcGreetingState(), Policy(), 0.0, events), Is.EqualTo(1));
            Assert.That(events[0].HouseId, Is.EqualTo("h"), "event payload stays the display id");

            var other = Person(2, 1f, 0f);
            other.HomeId = "other";
            pair[1] = other;
            Assert.That(NpcGreetingTick.Run(pair, new NpcGreetingState(), Policy(), 0.0, events), Is.EqualTo(0));
        }

        [Test]
        public void MissingBody_IsRejected()
        {
            Assert.That(NpcGreetingPresentation.IsBodyEligible(false, false, false), Is.False);
            Assert.That(NpcGreetingPresentation.IsBodyEligible(true, false, false), Is.True);
        }

        [Test]
        public void OrdinaryIdleBody_IsEligibleButHeldAndFleeingAreRejected()
        {
            Assert.That(NpcGreetingPresentation.IsBodyEligible(true, false, false), Is.True, "ordinary idle");
            Assert.That(NpcGreetingPresentation.IsBodyEligible(true, true, false), Is.False, "held");
            Assert.That(NpcGreetingPresentation.IsBodyEligible(true, false, true), Is.False, "fleeing");
        }

        [Test]
        public void Snapshot_CarriesTheHoldFlagAndKeepsTheOriginalConstructorCompatible()
        {
            var held = new CivilianSnapshot(1, 2, null, 0f, CivilianGait.Idle, false, true);
            Assert.That(held.IsHeld, Is.True);
            Assert.That(held.Gait, Is.EqualTo(CivilianGait.Idle), "idle and held are separate facts");

            var ordinaryPause = new CivilianSnapshot(1, 2, null, 0f, CivilianGait.Idle, false);
            Assert.That(ordinaryPause.IsHeld, Is.False, "the original constructor reports not held");
        }

        [Test]
        public void PresentationPriority_OnlyPlayingOrPausedWithConversationClosed()
        {
            Assert.That(NpcGreetingPresentation.AllowsPresentation(GameState.Playing, false), Is.True);
            Assert.That(NpcGreetingPresentation.AllowsPresentation(GameState.Paused, false), Is.True);
            Assert.That(NpcGreetingPresentation.AllowsPresentation(GameState.Playing, true), Is.False,
                "open conversation suppresses only the bark");
            Assert.That(NpcGreetingPresentation.AllowsPresentation(GameState.Booting, false), Is.False);
            Assert.That(NpcGreetingPresentation.AllowsPresentation(GameState.MainMenu, false), Is.False);
            Assert.That(NpcGreetingPresentation.AllowsPresentation(GameState.LoadingWorld, false), Is.False);
        }

        private static NpcGreetingPolicy Policy()
        {
            return new NpcGreetingPolicy
            {
                RadiusMeters = 4f,
                FloorToleranceMeters = 1f,
                PairCooldownSeconds = 0.0,
                MaxGreetingsPerTick = 2,
                MaxPairsConsidered = 16,
                MaxTrackedPairs = 16
            };
        }

        private static List<NpcGreetingPerson> Pair(float secondY)
        {
            return new List<NpcGreetingPerson>
            {
                Person(1, 0f, 0f),
                Person(2, 1f, secondY)
            };
        }

        private static NpcGreetingPerson Person(int personId, float x, float y)
        {
            return new NpcGreetingPerson
            {
                PersonId = personId,
                HomeId = "h",
                Place = NpcAgendaPlace.Home,
                PositionX = x,
                PositionY = y,
                PositionZ = 0f,
                HasObservedPosition = true,
                IsActive = true
            };
        }

        private static NpcGreetingPerson WorkPerson(int personId, int workHouseIndex, float x)
        {
            return new NpcGreetingPerson
            {
                PersonId = personId,
                WorkId = "house-0-859",
                StoreHouseKey = workHouseIndex + 1,
                Place = NpcAgendaPlace.Work,
                PositionX = x,
                PositionY = 0f,
                PositionZ = 0f,
                HasObservedPosition = true,
                IsActive = true
            };
        }
    }
}
