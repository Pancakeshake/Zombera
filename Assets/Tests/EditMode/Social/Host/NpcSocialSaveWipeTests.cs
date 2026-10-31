// Scope: P2k - a save snapshot always starts from a fresh GameSaveData, so npcSocialState must be written
// on every save, and loading a slot must replace (not merge with) the live NpcSocialStateStore.
using NUnit.Framework;
using Zombera.Core;
using Zombera.Social;

namespace Zombera.Tests.Social.Host
{
    public sealed class NpcSocialSaveWipeTests
    {
        private static NpcSocialStateStore StoreWith(string npcKey, int trust, int fear, int mood, int cooldownDay)
        {
            var store = new NpcSocialStateStore();
            NpcKey.TryParse(npcKey, out var key);
            var state = store.GetOrCreate(key, null);
            state.Trust = trust;
            state.Fear = fear;
            state.Mood = mood;
            state.LastBegDay = cooldownDay;
            return store;
        }

        private static void AssertAlpha(NpcSocialStateStore store)
        {
            NpcKey.TryParse("a:alpha", out var key);
            Assert.IsTrue(store.TryGet(key, out var state), "expected a:alpha in the restored store");
            Assert.AreEqual(42, state.Trust);
            Assert.AreEqual(7, state.Fear);
            Assert.AreEqual(19, state.Mood);
            Assert.AreEqual(5, state.LastBegDay);
        }

        [Test]
        public void TwoCapturesInARowKeepTheState()
        {
            var store = StoreWith("a:alpha", 42, 7, 19, 5);

            var first = new GameSaveData();
            NpcSocialSaveProvider.CaptureState(first, store);

            // SaveManager.BuildSaveSnapshot starts from `new GameSaveData()` every time.
            var second = new GameSaveData();
            NpcSocialSaveProvider.CaptureState(second, store);

            var loaded = new NpcSocialStateStore();
            NpcSocialSaveProvider.RestoreState(second, loaded, null);

            AssertAlpha(loaded);
            Assert.AreEqual(1, loaded.Count);
        }

        [Test]
        public void SaveLoadSaveLoadKeepsTheState()
        {
            var store = StoreWith("a:alpha", 42, 7, 19, 5);

            var first = new GameSaveData();
            NpcSocialSaveProvider.CaptureState(first, store);

            var serviceStore = new NpcSocialStateStore();
            NpcSocialSaveProvider.RestoreState(first, serviceStore, null);

            var second = new GameSaveData();
            NpcSocialSaveProvider.CaptureState(second, serviceStore);

            var loaded = new NpcSocialStateStore();
            NpcSocialSaveProvider.RestoreState(second, loaded, null);

            AssertAlpha(loaded);
        }

        [Test]
        public void LoadingASlotReplacesTheLiveStore()
        {
            var live = StoreWith("a:alpha", 42, 7, 19, 5);

            var payloadStore = StoreWith("a:beta", 1, 2, 3, 4);
            var save = new GameSaveData();
            NpcSocialSaveProvider.CaptureState(save, payloadStore);

            NpcSocialSaveProvider.RestoreState(save, live, null);

            NpcKey.TryParse("a:alpha", out var alpha);
            Assert.IsFalse(live.TryGet(alpha, out _), "loading a slot must drop NPCs the payload does not list");
            NpcKey.TryParse("a:beta", out var beta);
            Assert.IsTrue(live.TryGet(beta, out var betaState), "expected the payload's a:beta");
            Assert.AreEqual(2, betaState.Fear);
            Assert.AreEqual(1, live.Count);
        }

        [Test]
        public void LoadingABlankSaveEmptiesTheStore()
        {
            var live = StoreWith("a:alpha", 42, 7, 19, 5);

            var oldSave = new GameSaveData();
            Assert.IsTrue(string.IsNullOrEmpty(oldSave.npcSocialState));
            NpcSocialSaveProvider.RestoreState(oldSave, live, null);

            Assert.AreEqual(0, live.Count);
        }
    }
}
