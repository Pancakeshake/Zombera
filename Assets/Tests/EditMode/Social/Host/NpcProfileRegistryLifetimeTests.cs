// Scope: P2m - a Seed()ed recruit profile is pinned against the LRU-256 cache, while ordinary entries still
// evict oldest-first, Clear/ClearForLoad drop the pin with the entry, and the world seed is read when a
// profile is GENERATED rather than once when the registry is built. Unity-free: runs in the offline host.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social.Host
{
    public sealed class NpcProfileRegistryLifetimeTests
    {
        private const int Capacity = 256;

        private static NamePoolSet Names()
        {
            // Distinct from every seeded name below, so a regenerated profile cannot accidentally match a seed.
            return new NamePoolSet(
                new[] { "Abel", "Bram", "Caleb" },
                new[] { "Ada", "Bess", "Cora" },
                new[] { "Ash", "Birch", "Cedar" },
                new[] { "Ace", "Briar" });
        }

        private static NpcProfileRegistry NewRegistry(int worldSeed)
        {
            return new NpcProfileRegistry(Names(), worldSeed, null);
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

        private static string KeyText(string prefix, int index)
        {
            return "s:" + prefix + "-" + index;
        }

        [Test]
        public void SeededRecruit_IsNeverEvicted_ButOrdinaryEntriesStayBounded()
        {
            var registry = NewRegistry(4242);
            var recruit = Key("s:recruit-1");
            registry.Seed(recruit, SeededProfile("s:recruit-1", "Dale"));

            for (var i = 0; i < 300; i++) Assert.IsNotNull(registry.Get(Key(KeyText("flood", i)), null));

            var again = registry.Get(recruit, null);
            Assert.IsNotNull(again);
            Assert.AreEqual("Dale", again.FirstName,
                "a Seed()ed recruit must survive any number of Get()s: a regenerated identity is a different NPC");
            Assert.LessOrEqual(registry.Count, Capacity,
                "only the seeded entries may grow past the bound; ordinary entries must still be capped");
        }

        [Test]
        public void MoreSeededRecruitsThanCapacity_AllKeepTheirIdentity()
        {
            var registry = NewRegistry(4242);
            const int seeded = 300;

            for (var i = 0; i < seeded; i++)
            {
                var keyText = KeyText("pin", i);
                registry.Seed(Key(keyText), SeededProfile(keyText, "Pinned" + i));
            }

            for (var i = 0; i < seeded; i++)
            {
                var profile = registry.Get(Key(KeyText("pin", i)), null);
                Assert.IsNotNull(profile);
                Assert.AreEqual("Pinned" + i, profile.FirstName,
                    "a recruit is worth more than the cache bound: inserting past capacity must not evict a pinned entry");
            }

            Assert.AreEqual(seeded, registry.Count, "when every entry is pinned the registry grows instead of evicting");
        }

        [Test]
        public void ClearForLoad_DropsThePin_AndTheKeyEvictsNormallyAfterwards()
        {
            var registry = NewRegistry(4242);
            var recruit = Key("s:recruit-1");
            registry.Seed(recruit, SeededProfile("s:recruit-1", "Dale"));

            registry.ClearForLoad();

            var afterClear = registry.Get(recruit, null);
            Assert.IsNotNull(afterClear);
            Assert.AreNotEqual("Dale", afterClear.FirstName,
                "a pin must not survive ClearForLoad: loading a slot drops the previous slot's seeded identity");

            for (var i = 0; i < 300; i++) registry.Get(Key(KeyText("flood", i)), null);

            var afterFlood = registry.Get(recruit, null);
            Assert.IsNotNull(afterFlood);
            Assert.AreNotSame(afterClear, afterFlood,
                "once the clear has dropped its pin, that key must be evicted by a flood like any other entry");
        }

        [Test]
        public void FuncSeed_IsReadWhenGenerating_NotWhenTheRegistryIsBuilt()
        {
            var worldSeed = 4242;
            var registry = new NpcProfileRegistry(Names(), () => worldSeed, null);
            var keys = new string[8];
            var before = new string[keys.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = KeyText("gen", i);
                before[i] = NpcProfileJson.Write(registry.Get(Key(keys[i]), null));
            }

            worldSeed = 777;
            registry.Clear();

            var fresh = new NpcProfileRegistry(Names(), 777, null);
            var changed = false;
            for (var i = 0; i < keys.Length; i++)
            {
                var afterClear = NpcProfileJson.Write(registry.Get(Key(keys[i]), null));
                var freshProfile = NpcProfileJson.Write(fresh.Get(Key(keys[i]), null));

                Assert.AreEqual(freshProfile, afterClear,
                    "after Clear the registry must generate with the CURRENT world seed, exactly like a registry built with it");
                if (!string.Equals(before[i], afterClear)) changed = true;
            }

            Assert.IsTrue(changed,
                "a different world seed must change at least one generated profile, or a New Game keeps the previous slot's seed");
        }

        [Test]
        public void NonSeededEntries_StillEvictOldestFirst()
        {
            // GREEN AT RED: this is the LRU regression guard, so today's code already satisfies it.
            var registry = NewRegistry(77);

            var oldest = registry.Get(Key(KeyText("lru", 0)), null);
            Assert.IsNotNull(oldest);
            for (var i = 1; i < Capacity; i++) registry.Get(Key(KeyText("lru", i)), null);

            // Touch entry 1 so it is no longer the oldest; entry 0 (stamp 1) must still be the one evicted.
            var second = registry.Get(Key(KeyText("lru", 1)), null);
            var evicting = registry.Get(Key(KeyText("lru", Capacity)), null);
            Assert.IsNotNull(evicting);
            Assert.AreSame(second, registry.Get(Key(KeyText("lru", 1)), null),
                "inserting one profile must evict the oldest entry, not the one just read");

            var rebuilt = registry.Get(Key(KeyText("lru", 0)), null);
            Assert.IsNotNull(rebuilt);
            Assert.AreNotSame(oldest, rebuilt, "the oldest non-seeded entry must be the one evicted");
        }
    }
}
