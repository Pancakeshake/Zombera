using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     The session cache that keeps a house container's contents across a stream-out/in. A store is
    ///     reused only for the same id AND owner; a re-owned id keeps its contents in a fresh store.
    /// </summary>
    [TestFixture]
    public sealed class ContainerSessionCacheTests
    {
        private ItemDef _wood;

        [SetUp]
        public void SetUp()
        {
            _wood = Support.CoreDef("wood", weightKg: 1f, volumeL: 3f);
            InventoryRuntime.Catalog = Support.Catalog(_wood);
            InventoryRuntime.Ids = new ItemInstanceIdAllocator();
            ContainerSessionCache.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            ContainerSessionCache.Clear();
            InventoryRuntime.Catalog = new ItemCatalog(new ItemDef[0]);
            InventoryRuntime.Ids = new ItemInstanceIdAllocator();
        }

        [Test]
        public void Rent_SameIdAndOwner_ReturnsTheSameStore()
        {
            var first = ContainerSessionCache.Rent("house:1:0", ItemOwner.Household("house:1"), 500f);
            var second = ContainerSessionCache.Rent("house:1:0", ItemOwner.Household("house:1"), 500f);

            Assert.That(second, Is.SameAs(first), "a stream-out/in of one house keeps its store, contents and all");
        }

        [Test]
        public void Rent_DifferentId_GetsItsOwnStore()
        {
            var first = ContainerSessionCache.Rent("house:1:0", ItemOwner.Household("house:1"), 500f);
            var second = ContainerSessionCache.Rent("house:2:0", ItemOwner.Household("house:2"), 500f);

            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(second.StoreId, Is.EqualTo("house:2:0"));
        }

        [Test]
        public void Rent_SameIdWithANewOwner_CarriesTheContentsIntoAFreshStore()
        {
            var previous = ContainerSessionCache.Rent("house:1:0", ItemOwner.Household("house:1"), 500f);
            previous.TryAdd(_wood.Id, 3);

            var next = ContainerSessionCache.Rent("house:1:0", ItemOwner.Household("house:2"), 500f);

            Assert.That(next, Is.Not.SameAs(previous), "a changed owner must not inherit the old store identity");
            Assert.That(next.Owner, Is.EqualTo(ItemOwner.Household("house:2")));
            Assert.That(next.Count(_wood.Id), Is.EqualTo(3), "the contents survive the re-owning");
            Assert.That(previous.Count(_wood.Id), Is.EqualTo(3), "the old store is not drained to fill the new one");
        }

        [Test]
        public void Rent_GivesTheStoreTheRequestedVolume()
        {
            var store = ContainerSessionCache.Rent("house:1:0", ItemOwner.None, 5f);

            Assert.That(store.TryAdd(_wood.Id, 1), Is.True, "3 L fits in a 5 L cabinet");
            Assert.That(store.TryAdd(_wood.Id, 1), Is.False, "a second 3 L stack does not fit");
        }

        [Test]
        public void Clear_ForgetsEveryCachedStore()
        {
            var previous = ContainerSessionCache.Rent("house:1:0", ItemOwner.None, 500f);
            previous.TryAdd(_wood.Id, 2);

            ContainerSessionCache.Clear();
            var fresh = ContainerSessionCache.Rent("house:1:0", ItemOwner.None, 500f);

            Assert.That(fresh, Is.Not.SameAs(previous), "a world-session end starts from an empty cache");
            Assert.That(fresh.Contents, Is.Empty);
        }
    }
}
