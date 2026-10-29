// Annoyance idle decay (1/day, user decision A): lazy by day, floored at 0, contact resets the clock,
// and the save entry round-trips with a legacy blob that predates lastContactDay.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class NpcSocialStateDecayTests
    {
        [Test]
        public void DecayDropsOnePerIdleDay()
        {
            var state = new NpcSocialState { Annoyance = 8, LastContactDay = 1 };

            state.ApplyIdleDecay(4);

            Assert.AreEqual(5, state.Annoyance, "three idle days at decay 1/day");
            Assert.AreEqual(4, state.LastContactDay);
        }

        [Test]
        public void DecayFloorsAtZero()
        {
            var state = new NpcSocialState { Annoyance = 2, LastContactDay = 1 };

            state.ApplyIdleDecay(30);

            Assert.AreEqual(0, state.Annoyance);
            Assert.AreEqual(30, state.LastContactDay);
        }

        [Test]
        public void SameDayContactDoesNotDecay()
        {
            var state = new NpcSocialState { Annoyance = 5, LastContactDay = 3 };

            state.ApplyIdleDecay(3);

            Assert.AreEqual(5, state.Annoyance);
            Assert.AreEqual(3, state.LastContactDay);
        }

        [Test]
        public void ContactResetsTheDecayClock()
        {
            var state = new NpcSocialState { Annoyance = 6, LastContactDay = 1 };

            state.MarkContact(3);
            state.ApplyIdleDecay(5);

            Assert.AreEqual(4, state.Annoyance, "only the two days after the day-3 contact count");
            Assert.AreEqual(5, state.LastContactDay);
        }

        [Test]
        public void NeverContactedStateDoesNotDecay()
        {
            var state = new NpcSocialState { Annoyance = 7 };

            Assert.AreEqual(-1, state.LastContactDay, "a fresh state starts never-contacted");
            state.ApplyIdleDecay(99);

            Assert.AreEqual(7, state.Annoyance, "-1 means never, so there is no idle span to charge");
            Assert.AreEqual(99, state.LastContactDay, "this call is the first contact");
        }

        [Test]
        public void ContextCreationAppliesDecayAndStampsTheContactDay()
        {
            var state = new NpcSocialState { Annoyance = 5, LastContactDay = 1 };

            SocialCheckContext context = SocialCheckContext.Create(null, state, 4);

            Assert.AreEqual(2, state.Annoyance, "the context build is the single lazy-decay point");
            Assert.AreEqual(4, context.DaysSinceOutbreak);
        }

        [Test]
        public void JsonRoundTripKeepsLastContactDay()
        {
            var key = NpcKey.Person(42);
            var state = new NpcSocialState
            {
                Key = key,
                Trust = 12,
                Fear = 3,
                Mood = -4,
                Attraction = 5,
                Stage = RelationshipStage.Friendly,
                FollowerUntilGameHour = 12.5f,
                LastBegDay = 2,
                LastRecruitAskDay = 3,
                LastSeduceDay = 4,
                RefusedRecruitUntilDay = 7,
                Annoyance = 6,
                TimesTalked = 9,
                SeduceSuccesses = 1,
                KnownName = true,
                LastContactDay = 8
            };

            string json = NpcSocialStateJson.Write(state);
            NpcSocialState reread = NpcSocialStateJson.Read(json, key);

            Assert.AreEqual("p:42", reread.Key.Format());
            Assert.AreEqual(12, reread.Trust);
            Assert.AreEqual(3, reread.Fear);
            Assert.AreEqual(-4, reread.Mood);
            Assert.AreEqual(5, reread.Attraction);
            Assert.AreEqual(RelationshipStage.Friendly, reread.Stage);
            Assert.AreEqual(12.5f, reread.FollowerUntilGameHour);
            Assert.AreEqual(2, reread.LastBegDay);
            Assert.AreEqual(3, reread.LastRecruitAskDay);
            Assert.AreEqual(4, reread.LastSeduceDay);
            Assert.AreEqual(7, reread.RefusedRecruitUntilDay);
            Assert.AreEqual(6, reread.Annoyance);
            Assert.AreEqual(9, reread.TimesTalked);
            Assert.AreEqual(1, reread.SeduceSuccesses);
            Assert.IsTrue(reread.KnownName);
            Assert.AreEqual(8, reread.LastContactDay);
            StringAssert.Contains("\"lastContactDay\": 8", json);
        }

        [Test]
        public void LegacyJsonWithoutLastContactDayLoadsWithMinusOne()
        {
            const string legacy = "{\"npcKey\": \"p:9\", \"trust\": 20, \"annoyance\": 4, \"knownName\": true}";

            NpcSocialState state = NpcSocialStateJson.Read(legacy, NpcKey.Person(9));

            Assert.AreEqual(-1, state.LastContactDay, "an old save has no clock, so nothing decays until contact");
            Assert.AreEqual(20, state.Trust);
            Assert.AreEqual(4, state.Annoyance);
            Assert.IsTrue(state.KnownName);
            Assert.AreEqual("p:9", state.Key.Format());
        }
    }
}
