// Scope: P2l - a recruit's saved profile must survive a load, and a profile seeded by the previous slot
// must not. Ordering is the fix: NpcSocialSaveProvider clears the registry at LoadPriority 110, BEFORE
// PlayerSaveProvider (100) seeds the saved recruit profiles through NpcMemberSaveBridge.Apply.
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Zombera.Core;
using Zombera.Social;
using Zombera.Systems;

namespace Zombera.Tests.Social.Host
{
    public sealed class NpcRecruitProfileLoadTests
    {
        private const int PlayerLoadPriority = 100;

        private static NamePoolSet Names()
        {
            // Distinct from "Dale" in every pool, so a regenerated profile cannot accidentally match the seed.
            return new NamePoolSet(
                new[] { "Abel", "Bram", "Caleb" },
                new[] { "Ada", "Bess", "Cora" },
                new[] { "Ash", "Birch", "Cedar" },
                new[] { "Ace", "Briar" });
        }

        private static NpcProfileRegistry NewRegistry(ISocialCashService cash)
        {
            var registry = new NpcProfileRegistry(Names(), 4242, null) { CashService = cash };
            return registry;
        }

        private static NpcKey Key(string text)
        {
            NpcKey.TryParse(text, out var key);
            return key;
        }

        private static NpcProfile SeededProfile(string keyText, string firstName)
        {
            return new NpcProfile { Key = Key(keyText), FirstName = firstName, LastName = "Fenwick" };
        }

        /// <summary>Stand-in for a real provider: the save manager only sees its Priority and OnLoad.</summary>
        private sealed class StubProvider : ISaveProvider
        {
            public int Priority { get; set; }
            public Action<GameSaveData> Load { get; set; }

            public void OnSave(GameSaveData saveData)
            {
            }

            public void OnLoad(GameSaveData saveData)
            {
                Load?.Invoke(saveData);
            }
        }

        [Test]
        public void LoadOrder_LetsTheSeededRecruitProfileSurviveTheClear()
        {
            var registry = NewRegistry(null);
            var states = new NpcSocialStateStore();
            var recruit = Key("s:recruit-1");
            var seeded = SeededProfile("s:recruit-1", "Dale");

            // The REAL rule SaveManager.RestoreRuntimeState uses (SaveManager.cs:476).
            var providers = new List<ISaveProvider>
            {
                new StubProvider
                {
                    Priority = PlayerLoadPriority,
                    Load = _ => registry.Seed(recruit, seeded)
                },
                new StubProvider
                {
                    Priority = NpcSocialSaveProvider.LoadPriority,
                    Load = data => NpcSocialSaveProvider.RestoreState(data, states, registry)
                }
            };

            var loadOrder = providers.OrderByDescending(p => p.Priority).ToList();
            for (var i = 0; i < loadOrder.Count; i++) loadOrder[i].OnLoad(new GameSaveData());

            var loaded = registry.Get(recruit, null);
            Assert.IsNotNull(loaded);
            Assert.AreEqual("Dale", loaded.FirstName,
                "PlayerSaveProvider seeds at 100 and the social step must have cleared at 110; a later clear wipes the recruit");
            Assert.AreEqual(1, registry.Count);
        }

        [Test]
        public void LoadPriority_IsAbovePlayerSaveProvider()
        {
            Assert.Greater(NpcSocialSaveProvider.LoadPriority, PlayerLoadPriority,
                "the social step must clear the profile registry BEFORE PlayerSaveProvider seeds recruits");
        }

        [Test]
        public void LoadingSlotBDropsAProfileSeededBySlotA()
        {
            var registry = NewRegistry(null);
            var recruit = Key("s:recruit-1");
            registry.Seed(recruit, SeededProfile("s:recruit-1", "Dale"));

            // Slot B has no squad entry for this recruit, so nothing re-seeds it.
            NpcSocialSaveProvider.RestoreState(new GameSaveData(), new NpcSocialStateStore(), registry);

            var reloaded = registry.Get(recruit, null);
            Assert.IsNotNull(reloaded, "a cleared profile must regenerate on demand");
            Assert.AreNotEqual("Dale", reloaded.FirstName,
                "slot A's seeded identity must not survive a load of slot B");
            Assert.AreEqual(1, registry.Count);
        }

        [Test]
        public void ClearThenGet_RegeneratesAProfile()
        {
            var registry = NewRegistry(null);
            var recruit = Key("s:recruit-1");

            var first = registry.Get(recruit, null);
            Assert.IsNotNull(first);

            registry.Clear();
            var second = registry.Get(recruit, null);

            Assert.IsNotNull(second, "Get must regenerate a profile after Clear");
            Assert.AreNotSame(first, second, "Clear must drop the cached instance, not return it again");
        }

        [Test]
        public void ClearReseedsCash_ButALoadKeepsTheWallet()
        {
            var cash = new CountingCashService();
            var registry = NewRegistry(cash);
            var recruit = Key("s:recruit-1");

            Assert.IsNotNull(registry.Get(recruit, null));
            Assert.AreEqual(1, cash.SeedCount, "the first Get seeds the NPC wallet once");

            // A load must keep _cashSeeded: money-trade may have restored this wallet from the slot.
            NpcSocialSaveProvider.RestoreState(new GameSaveData(), new NpcSocialStateStore(), registry);
            Assert.IsNotNull(registry.Get(recruit, null));
            Assert.AreEqual(1, cash.SeedCount, "a load must not re-seed a wallet that may have been restored");

            // A New Game must seed a fresh wallet, because the previous session's cash is gone.
            registry.Clear();
            Assert.IsNotNull(registry.Get(recruit, null));
            Assert.AreEqual(2, cash.SeedCount, "Clear (New Game) must forget the cash-seeded marker");
        }

        private sealed class CountingCashService : ISocialCashService
        {
            public int SeedCount;

            public bool HasCurrency(Zombera.Characters.Unit unit)
            {
                return false;
            }

            public int CashOf(Zombera.Characters.Unit unit)
            {
                return 0;
            }

            public int NpcCashOf(string npcKey)
            {
                return -1;
            }

            public void SeedNpc(string npcKey, in NpcSeedInputs inputs)
            {
                SeedCount++;
            }

            public bool TryGiveFromNpc(string npcKey, int amount, Zombera.Characters.Unit receiver, out int given)
            {
                given = 0;
                return false;
            }

            public bool TryPayToNpc(Zombera.Characters.Unit payer, string npcKey, int amount, out int paid)
            {
                paid = 0;
                return false;
            }
        }

#if UNITY_EDITOR
        // Unity-only: AddComponent is an engine call, and NpcAuthoredProfile is a ScriptableObject.
        // The offline host compiles this block out (it has no UNITY_EDITOR define), the same reason the
        // host's Debug.Log test is documented as a known Unity-only failure.
        [Test]
        public void RealComponents_CompareTheSameAsTheConstants()
        {
            var social = new UnityEngine.GameObject("p2l-social").AddComponent<NpcSocialSaveProvider>();
            var player = new UnityEngine.GameObject("p2l-player").AddComponent<PlayerSaveProvider>();
            try
            {
                Assert.Greater(social.Priority, player.Priority,
                    "the real NpcSocialSaveProvider component must outrank the real PlayerSaveProvider component");
                Assert.AreEqual(NpcSocialSaveProvider.LoadPriority, social.Priority);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(social.gameObject);
                UnityEngine.Object.DestroyImmediate(player.gameObject);
            }
        }

        [Test]
        public void AuthoredProfile_StillResolvesAfterClear()
        {
            var registry = NewRegistry(null);
            var authored = UnityEngine.ScriptableObject.CreateInstance<NpcAuthoredProfile>();
            try
            {
                authored.PopulateFrom(SeedProfile("a:marisol", "Marisol"));
                var key = Key("a:marisol");

                Assert.IsNotNull(registry.Get(key, authored));
                registry.Clear();
                var again = registry.Get(key, authored);

                Assert.IsNotNull(again, "an authored profile must resolve again after a registry clear");
                Assert.AreEqual("Marisol", again.FirstName);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(authored);
            }
        }

        private static NpcProfile SeedProfile(string keyText, string firstName)
        {
            var profile = new NpcProfile { FirstName = firstName, LastName = "Vance" };
            profile.Key = Key(keyText);
            return profile;
        }
#endif
    }
}
