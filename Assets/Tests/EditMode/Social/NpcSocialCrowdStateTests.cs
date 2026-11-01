// Decision 4: c: state is session-only; a save keeps p: and an old save with c: entries never throws.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class NpcSocialCrowdStateTests
    {
        [Test]
        public void CaptureSkipsCrowdStatesAndKeepsPersonStates()
        {
            var store = new NpcSocialStateStore();
            var person = NpcKey.Person(12);
            var crowd = NpcKey.Crowd(3);
            store.GetOrCreate(person, null).Trust = 7;
            store.GetOrCreate(crowd, null).Trust = 99;

            var json = store.Capture();
            StringAssert.Contains("p:12", json);
            StringAssert.DoesNotContain("c:", json);
            Assert.AreEqual(2, store.Count, "capture filters the payload, it does not drop live session state");
        }

        [Test]
        public void RestoreOfPersonStateStillWorks()
        {
            var source = new NpcSocialStateStore();
            source.GetOrCreate(NpcKey.Person(12), null).Trust = 7;

            var restored = new NpcSocialStateStore();
            Assert.IsTrue(restored.Restore(source.Capture(), out var error), error);
            Assert.IsTrue(restored.TryGet(NpcKey.Person(12), out var state));
            Assert.AreEqual(7, state.Trust);
        }

        // Guard: baseline Restore already tolerated unknown prefixes; this keeps it that way after the filter.
        [Test]
        public void LoadingAnOldBlobWithACrowdEntryDoesNotThrow()
        {
            var store = new NpcSocialStateStore();
            var payload = "{\"schemaVersion\":1,\"touched\":[" +
                          "{\"npcKey\":\"c:0000000000000003\",\"trust\":5}," +
                          "{\"npcKey\":\"p:12\",\"trust\":2}]}";

            Assert.DoesNotThrow(() => store.Restore(payload, out var error), "an old c: entry must not throw");
        }

        [Test]
        public void LoadingAnOldBlobDropsTheCrowdEntryButKeepsThePerson()
        {
            var store = new NpcSocialStateStore();
            var payload = "{\"schemaVersion\":1,\"touched\":[" +
                          "{\"npcKey\":\"c:0000000000000003\",\"trust\":5}," +
                          "{\"npcKey\":\"p:12\",\"trust\":2}]}";

            Assert.IsTrue(store.Restore(payload, out var error), error);
            Assert.IsFalse(store.TryGet(NpcKey.Crowd(3), out _), "c: entries are session-only");
            Assert.IsTrue(store.TryGet(NpcKey.Person(12), out var person));
            Assert.AreEqual(2, person.Trust);
        }
    }
}
