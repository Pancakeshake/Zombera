// Pure offline test for an old save's player-home key: the key is queued before its house streams in, then the
// owner is applied when that house registers. HouseOwnershipStore has no Unity calls, so this runs directly.
// No existing pure test for this store was found under tools/offline or Assets/Tests.

using NUnit.Framework;
using Zombera.Interiors;

namespace Zombera.HouseTests
{
    [TestFixture]
    public sealed class HouseHomeRestoreByKeyTests
    {
        [Test]
        public void PendingOldKey_ResolvesToItsHouseWhenItRegisters()
        {
            const string oldKey = "1234:0:5678|house_small_a";
            var store = new HouseOwnershipStore();

            store.SetPendingPlayerHome(oldKey);

            Assert.That(store.TryGetPlayerHome(out _), Is.False,
                "before its house registers the home is pending, not resolved");
            Assert.That(store.TryGetPlayerHomeKey(out var pendingKey), Is.True);
            Assert.That(pendingKey, Is.EqualTo(oldKey));

            store.OnHouseRegistered(42, oldKey);

            Assert.That(store.TryGetPlayerHome(out var houseId), Is.True);
            Assert.That(houseId, Is.EqualTo(42));
            Assert.That(store.GetOwner(42), Is.EqualTo(HouseOwner.Player));
        }

        [Test]
        public void PendingOldKey_DoesNotBindADifferentHouse()
        {
            var store = new HouseOwnershipStore();
            store.SetPendingPlayerHome("1:2:3|a");

            store.OnHouseRegistered(7, "4:5:6|b");

            Assert.That(store.TryGetPlayerHome(out _), Is.False);
            Assert.That(store.GetOwner(7), Is.EqualTo(HouseOwner.None));
        }

        [Test]
        public void EmptyOldSaveKey_IsANoOp()
        {
            var store = new HouseOwnershipStore();
            store.SetPendingPlayerHome(string.Empty);

            Assert.That(store.TryGetPlayerHomeKey(out _), Is.False);

            store.OnHouseRegistered(7, "1:2:3|a");
            Assert.That(store.TryGetPlayerHome(out _), Is.False);
        }

        [Test]
        public void LoadedSave_SkipsTheHousePickAndStillResolvesItsOldKey()
        {
            const string oldKey = "1234:0:5678|house_small_a";
            var store = new HouseOwnershipStore();
            store.SetPendingPlayerHome(oldKey);

            Assert.That(HouseSpawnNavMeshGate.Decide(true, true, true, true, true),
                Is.EqualTo(HouseSpawnPickDecision.Skip),
                "a loaded save restores by key instead of picking a new house");

            store.OnHouseRegistered(42, oldKey);

            Assert.That(store.TryGetPlayerHome(out var houseId), Is.True);
            Assert.That(houseId, Is.EqualTo(42));
        }
    }
}
