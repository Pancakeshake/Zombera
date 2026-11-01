// Decision 6: every row of the crowd-body presence rule, including a reused pooled body and a turned person.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class CrowdTalkPresenceTests
    {
        private static CrowdTalkPresence Present(bool talkable = true, bool enabled = true, bool bound = true,
            bool hasPerson = true, bool researched = true, bool known = true, bool stateOk = true,
            bool npcDamaged = false, bool talkerDamaged = false, float distance = 1f, float drift = 0f,
            bool hostile = false)
        {
            return new CrowdTalkPresence(talkable, enabled, bound, hasPerson, researched, known, stateOk,
                npcDamaged, talkerDamaged, distance * distance, 16f, drift * drift, 2.25f, hostile);
        }

        private static void Ends(CrowdTalkPresence presence, CrowdTalkEndReason expected, string line)
        {
            Assert.IsTrue(CrowdTalkPresenceRule.TryEnd(in presence, out var reason, out var text), "expected an end");
            Assert.AreEqual(expected, reason);
            Assert.AreEqual(line, text);
        }

        [Test]
        public void MissingTalkableEnds()
        {
            Ends(Present(talkable: false), CrowdTalkEndReason.Gone, "They are gone.");
        }

        [Test]
        public void DisabledOrInactiveTalkableEnds()
        {
            Ends(Present(enabled: false), CrowdTalkEndReason.Gone, "They are gone.");
        }

        [Test]
        public void AReusedPooledBodyEnds()
        {
            // The crowd no longer binds this civilian id to this GameObject: the body now serves another civilian.
            Ends(Present(bound: false), CrowdTalkEndReason.Gone, "They are gone.");
        }

        [Test]
        public void MissingPersonEnds()
        {
            Ends(Present(known: false), CrowdTalkEndReason.Gone, "They are gone.");
        }

        [Test]
        public void TurnedPersonEnds()
        {
            Ends(Present(stateOk: false), CrowdTalkEndReason.Gone, "They are gone.");
        }

        [Test]
        public void AliveInfectedAndShelteringPeopleStay()
        {
            Assert.IsTrue(CrowdTalkPresenceRule.AllowsTalkState(0), "Alive");
            Assert.IsTrue(CrowdTalkPresenceRule.AllowsTalkState(1), "Infected");
            Assert.IsTrue(CrowdTalkPresenceRule.AllowsTalkState(6), "Sheltering");
            Assert.IsFalse(CrowdTalkPresenceRule.AllowsTalkState(2), "Collapsed");
            Assert.IsFalse(CrowdTalkPresenceRule.AllowsTalkState(3), "Turned");
            Assert.IsFalse(CrowdTalkPresenceRule.AllowsTalkState(4), "Dead");
            Assert.IsFalse(CrowdTalkPresenceRule.AllowsTalkState(5), "Fled");

            var healthy = Present();
            Assert.IsFalse(CrowdTalkPresenceRule.TryEnd(in healthy, out _, out var line), line);
        }

        [Test]
        public void PopulationAbsentSkipsThePersonRow()
        {
            // No population service: PersonChecked is false, so a p: key does not end for an unknown record.
            var presence = Present(hasPerson: true, researched: false, known: false, stateOk: false);
            Assert.IsFalse(CrowdTalkPresenceRule.TryEnd(in presence, out _, out var line), line);
        }

        [Test]
        public void CrowdKeySkipsThePersonRow()
        {
            var presence = Present(hasPerson: false, researched: false, known: false, stateOk: false);
            Assert.IsFalse(CrowdTalkPresenceRule.TryEnd(in presence, out _, out var line), line);
        }

        [Test]
        public void DamageDistanceDriftAndHostilesEndWithTheirLines()
        {
            Ends(Present(talkerDamaged: true), CrowdTalkEndReason.Enough, "That is enough.");
            Ends(Present(npcDamaged: true), CrowdTalkEndReason.Enough, "That is enough.");
            Ends(Present(distance: 5f), CrowdTalkEndReason.WalkedAway, "You walk away.");
            Ends(Present(drift: 2f), CrowdTalkEndReason.SteppedAway, "You step away.");
            Ends(Present(hostile: true), CrowdTalkEndReason.Danger, "Something is coming.");
        }
    }
}
