using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class ItemContainerMutationTests
    {
        private const string Wood = InventoryFixtures.Wood;
        private const string Food = InventoryFixtures.Food;

        private static ItemContainer Bag(Func<float> limit = null, ItemCatalog catalog = null)
        {
            return InventoryFixtures.NewWeightBag(null, ItemOwner.Player, limit ?? (() => 1000f),
                new ItemInstanceIdAllocator(), catalog ?? InventoryFixtures.BuildCatalog());
        }

        private static ItemInstance Item(string id, int quantity)
        {
            var factory = new ItemFactory(InventoryFixtures.BuildCatalog(), new ItemInstanceIdAllocator(80));
            return factory.Create(id, quantity);
        }

        private static ItemDef Definition(bool stackable, int maxStack)
        {
            return new ItemDef("custom", "Custom", ItemCategory.Generic, Array.Empty<string>(),
                0f, 0f, stackable, maxStack, 0, 0, 1, "", "", 0f, EquipSlotHint.None);
        }

        [Test]
        public void AddByKey_FillsAvailableSpaceBeforeOpeningAnotherStack()
        {
            var bag = Bag();
            Assert.That(bag.TryAdd(Wood, 19), Is.True);
            Assert.That(bag.TryAdd(Wood, 3), Is.True);
            Assert.That(bag.Contents.Count, Is.EqualTo(2));
            Assert.That(bag.Contents[0].Quantity, Is.EqualTo(20));
            Assert.That(bag.Contents[1].Quantity, Is.EqualTo(2));
        }

        [Test]
        public void AddInstance_ReturnsFirstMergedStackAndPreservesTheRemainder()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 19);
            var original = bag.Contents[0];
            var incoming = Item(Wood, 3);
            Assert.That(bag.TryAdd(incoming, out var stored), Is.True);
            Assert.That(stored, Is.SameAs(original));
            Assert.That(original.Quantity, Is.EqualTo(20));
            Assert.That(bag.Contents[1], Is.SameAs(incoming));
            Assert.That(incoming.Quantity, Is.EqualTo(2));

            var tail = Item(Wood, 18);
            Assert.That(bag.TryAdd(tail, out stored), Is.True);
            Assert.That(stored, Is.SameAs(incoming));
            Assert.That(tail.Quantity, Is.Zero);
            Assert.That(incoming.Quantity, Is.EqualTo(20));
            Assert.That(bag.Contents.Count, Is.EqualTo(2));
        }

        [Test]
        public void AddInstance_SplitsAtStackLimitAndPreservesProvenanceOnOverflow()
        {
            const int limit = 1 << 30;
            var bag = Bag(catalog: new ItemCatalog(new[] { Definition(true, limit) }));
            var source = new ItemFactory(new ItemCatalog(new[] { Definition(true, int.MaxValue) }),
                new ItemInstanceIdAllocator(80));
            var incoming = source.CreateStack("custom", int.MaxValue, ItemQuality.Common, 42);
            incoming.LoadedRounds = 7;
            Assert.That(bag.TryAdd(incoming, out var stored), Is.True);
            Assert.That(stored, Is.SameAs(incoming));
            Assert.That(incoming.Quantity, Is.EqualTo(limit));
            Assert.That(bag.Contents.Count, Is.EqualTo(2));
            var extra = bag.Contents[1];
            Assert.That(extra.Quantity, Is.EqualTo(limit - 1));
            Assert.That(extra.LoadedRounds, Is.EqualTo(7));
            Assert.That(extra.StolenFromOwnerKey, Is.EqualTo(42));
            Assert.That(extra.InstanceId, Is.Not.EqualTo(incoming.InstanceId));
        }

        [Test]
        public void NonStackableInstancesRemainDistinctRegardlessOfStackLimit()
        {
            var bag = Bag(catalog: new ItemCatalog(new[] { Definition(false, 5) }));
            var factory = new ItemFactory(new ItemCatalog(new[] { Definition(false, 5) }),
                new ItemInstanceIdAllocator(80));
            var first = factory.Create("custom");
            var second = factory.Create("custom");
            Assert.That(bag.TryAdd(first, out _), Is.True);
            Assert.That(bag.TryAdd(second, out var stored), Is.True);
            Assert.That(stored, Is.SameAs(second));
            Assert.That(bag.Contents, Is.EqualTo(new[] { first, second }));
        }

        [Test]
        public void InvalidAddsDoNotStoreAnInstanceOrAdvanceVersion()
        {
            var bag = Bag(() => 0f);
            Assert.That(bag.CanAdd((ItemInstance)null, 1), Is.False);
            Assert.That(bag.TryAdd(null, out var stored), Is.False);
            Assert.That(stored, Is.Null);
            var empty = Item(Wood, 1);
            var source = Bag();
            source.TryAdd(Wood, 1);
            source.TryAdd(empty, out _);
            Assert.That(empty.Quantity, Is.Zero);
            Assert.That(bag.TryAdd(empty, out _), Is.False);
            var unknown = Bag(catalog: new ItemCatalog(null));
            Assert.That(unknown.TryAdd(Item(Food, 1), out _), Is.False);
            var nonStackable = Bag(catalog: new ItemCatalog(new[] { Definition(false, 1) }));
            var factory = new ItemFactory(new ItemCatalog(new[] { Definition(true, 2) }),
                new ItemInstanceIdAllocator());
            Assert.That(nonStackable.TryAdd(factory.Create("custom", 2), out _), Is.False);
            Assert.That(bag.TryAdd(Item(Wood, 1), out _), Is.False);
            Assert.That(bag.CanAdd(InventoryFixtures.Sword, 2), Is.False);
            Assert.That(bag.CanAdd("unknown", 1), Is.False);
            Assert.That(bag.CanAdd(Wood, 0), Is.False);
            Assert.That(bag.Version, Is.Zero);
            Assert.That(bag.Contents, Is.Empty);
            var invalid = Bag(catalog: new ItemCatalog(new[] { Definition(true, 0) }));
            Assert.That(invalid.CanAdd("custom", 1), Is.False);
        }

        [Test]
        public void RestoredStackSplitsPreserveSavedMetadataAndRecaptureTheRemainingQuantity()
        {
            var rig = SaveFixtures.NewRig();
            var document = SaveFixtures.DocumentWithEveryField();
            var saved = document.units[0].bag[0];
            saved.loadedRounds = 7;
            document.units[0].bag[1].qty = 0;
            InventorySaveRestore.Apply(document, rig.Context());
            var taken = new List<ItemInstance>();
            Assert.That(rig.Bag.TryRemoveInstance(saved.id, 1, taken), Is.True);
            Assert.That(taken.Count, Is.EqualTo(1));
            var split = taken[0];
            Assert.That(split.InstanceId, Is.Not.EqualTo(saved.id));
            Assert.That(split.Condition, Is.EqualTo(saved.condition));
            Assert.That(split.MaxCondition, Is.EqualTo(saved.maxCondition));
            Assert.That(split.Flags, Is.EqualTo((ItemFlags)saved.flags));
            Assert.That(split.LoadedRounds, Is.EqualTo(saved.loadedRounds));
            Assert.That(split.StolenFromOwnerKey, Is.EqualTo(saved.stolenFrom));
            var recaptured = InventorySaveRestore.CaptureUnit(
                new InventorySaveSource(SaveFixtures.UnitId, rig.Bag, rig.Equipment));
            Assert.That(recaptured.bag[0].id, Is.EqualTo(saved.id));
            Assert.That(recaptured.bag[0].qty, Is.EqualTo(1));
            Assert.That(recaptured.bag[1].qty, Is.EqualTo(1));
        }

        private sealed class UnlimitedCapacity : IStoreCapacity
        {
            public float UsedWeightKg => 0f;
            public float UsedVolumeL => 0f;

            public bool CanAccept(ItemDef def, int quantity, int currentQuantity, out string reason)
            {
                reason = null;
                return true;
            }
        }

        [Test]
        public void ZeroQuantityIsRejectedEvenWhenCapacityIsUnlimited()
        {
            var bag = new ItemContainer("bag", ItemOwner.Player, new UnlimitedCapacity(),
                new ItemInstanceIdAllocator(), InventoryFixtures.BuildCatalog());
            Assert.That(bag.CanAdd(Wood, 0), Is.False);
        }

        [Test]
        public void CapacityRatioHandlesAWeightLimitThatDropsToZero()
        {
            float limit = 2f;
            var bag = Bag(() => limit);
            Assert.That(bag.StoreId, Is.Empty);
            bag.TryAdd(Wood, 1);
            Assert.That(bag.CapacityRatio, Is.EqualTo(0.5f));
            limit = 0f;
            Assert.That(bag.CapacityRatio, Is.EqualTo(float.PositiveInfinity));
            bag.RemoveAll(null);
            Assert.That(bag.CapacityRatio, Is.Zero);
        }

        [Test]
        public void CopyInstances_WritesOnlyTheSuffixThatFits()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 1);
            bag.TryAdd(Food, 1);
            var buffer = new ItemInstance[2];
            bag.CopyInstances(null);
            Assert.That(bag.CopyInstances(null, 0), Is.Zero);
            Assert.That(bag.CopyInstances(buffer, -1), Is.Zero);
            Assert.That(bag.CopyInstances(buffer, buffer.Length), Is.Zero);
            Assert.That(bag.CopyInstances(buffer, 1), Is.EqualTo(1));
            Assert.That(buffer[0], Is.Null);
            Assert.That(buffer[1], Is.SameAs(bag.Contents[0]));
        }

#if NET10_0_OR_GREATER
        [Test]
        public void SnapshotRollbackRestoresIdentityUsageVisibilityAndReservationSequence()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 4);
            var item = bag.Contents[0];
            bag.TryReserve(Wood, 1, 8, out var id);
            bag.ReservationViewOwnerKey = 9;
            var version = bag.Version;
            var snapshot = bag.CaptureState();
            bag.RemoveAll(null);
            bag.ReservationViewOwnerKey = 0;
            bag.RestoreState(snapshot);
            bag.CaptureState(null);
            bag.RestoreState(null);
            Assert.That(bag.Contents[0], Is.SameAs(item));
            Assert.That(bag.ReservationViewOwnerKey, Is.EqualTo(9));
            Assert.That(bag.Count(Wood), Is.EqualTo(3));
            Assert.That(bag.Version, Is.EqualTo(version));
            Assert.That(bag.UsedWeightKg, Is.EqualTo(4f));
            Assert.That(bag.UsedVolumeL, Is.EqualTo(8f));
            Assert.That(bag.TryReserve(Wood, 1, 9, out var next), Is.True);
            Assert.That(next, Is.EqualTo(id + 1));
            snapshot.ClearReferences();
            Assert.That(snapshot.OriginalItems[0], Is.Null);
            Assert.That(snapshot.ItemCount, Is.Zero);
            Assert.That(snapshot.ReservationCount, Is.Zero);
        }
#endif

#if NET10_0_OR_GREATER
        [Test]
        public void RestoringAnItemMissingFromTheCatalogSkipsItsTagAndWeight()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var source = Bag(catalog: new ItemCatalog(new[] { Definition(true, 2) }));
            source.TryAdd("custom", 1);
            var bag = Bag(catalog: catalog);
            bag.TryAdd(Wood, 1);
            bag.RestoreState(source.CaptureState());
            bag.TryAdd(Food, 1);
            Assert.That(bag.CountTag("food"), Is.EqualTo(1));
            Assert.That(bag.CountTag("material"), Is.Zero);
            Assert.That(bag.UsedWeightKg, Is.EqualTo(0.4f));
        }
#endif

        [Test]
        public void InvalidRemovalsPreserveAllStacksAndVersion()
        {
            var bag = Bag();
            var key = InventoryFixtures.Key(Wood);
            bag.TryAdd(key, 2);
            var version = bag.Version;
            var instanceId = bag.Contents[0].InstanceId;
            Assert.That(bag.TryRemove(key, 0, null), Is.False);
            Assert.That(bag.TryRemove(key, 3, null), Is.False);
            Assert.That(bag.TryRemove(Wood, 0, null), Is.False);
            Assert.That(bag.TryRemoveTag("material", 0, null), Is.False);
            Assert.That(bag.TryRemoveTag("material", 3, null), Is.False);
            Assert.That(bag.TryRemoveInstance(instanceId, 0, null), Is.False);
            Assert.That(bag.TryRemoveInstance(instanceId, 3, null), Is.False);
            Assert.That(bag.TryRemoveInstance(999, 1, null), Is.False);
            Assert.That(bag.Count(key), Is.EqualTo(2));
            Assert.That(bag.Version, Is.EqualTo(version));
        }

        [Test]
        public void RemovingByTagSkipsOtherItemsAndKeepsSplitMetadata()
        {
            var bag = Bag();
            bag.TryAdd(Food, 1);
            var factory = new ItemFactory(InventoryFixtures.BuildCatalog(), new ItemInstanceIdAllocator(80));
            var plank = factory.CreateStack(Wood, 2, ItemQuality.Common, 14);
            plank.LoadedRounds = 8;
            Assert.That(bag.TryAdd(plank, out _), Is.True);
            var version = bag.Version;
            var taken = new List<ItemInstance>();
            Assert.That(bag.CountTag("material"), Is.EqualTo(2));
            Assert.That(bag.TryRemoveTag("material", 1, taken), Is.True);
            Assert.That(bag.Version, Is.EqualTo(version + 1));
            Assert.That(bag.Count(Food), Is.EqualTo(1));
            Assert.That(taken.Count, Is.EqualTo(1));
            Assert.That(taken[0].DefId, Is.EqualTo(Wood));
            Assert.That(taken[0].Quantity, Is.EqualTo(1));
            Assert.That(taken[0].Condition, Is.EqualTo(plank.Condition));
            Assert.That(taken[0].MaxCondition, Is.EqualTo(plank.MaxCondition));
            Assert.That(taken[0].Flags, Is.EqualTo(plank.Flags));
            Assert.That(taken[0].StolenFromOwnerKey, Is.EqualTo(plank.StolenFromOwnerKey));
            Assert.That(taken[0].LoadedRounds, Is.EqualTo(plank.LoadedRounds));
        }

        [Test]
        public void ExactKeyAndDefRemovalsUpdateVersionAndStopAfterRequestedAmount()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 2);
            bag.TryAdd(Wood, 1, ItemQuality.Good);
            bag.TryAdd(Wood, 1, ItemQuality.Common, 3);
            var taken = new List<ItemInstance>();
            var version = bag.Version;
            Assert.That(bag.TryRemove(InventoryFixtures.Key(Wood), 2, taken), Is.True);
            Assert.That(bag.Version, Is.EqualTo(version + 1));
            Assert.That(bag.TryRemove(Wood, 1, taken), Is.True);
            Assert.That(bag.Version, Is.EqualTo(version + 2));
            Assert.That(taken.Count, Is.EqualTo(2));
            Assert.That(bag.UsedWeightKg, Is.EqualTo(1f));
        }

        [Test]
        public void RemoveAllClearsReservationsAndOnlyBumpsVersionOnChange()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 2);
            bag.TryReserve(Wood, 2, 4, out var id);
            var version = bag.Version;
            Assert.That(bag.RemoveAll(null), Is.EqualTo(1));
            Assert.That(bag.UsedWeightKg, Is.Zero);
            Assert.That(bag.Version, Is.EqualTo(version + 1));
            bag.Release(id);
            Assert.That(bag.RemoveAll(null), Is.Zero);
            Assert.That(bag.Version, Is.EqualTo(version + 1));
        }

        [Test]
        public void ReserveByInstance_ValidatesWildcardKeyAndFreeQuantity()
        {
            var bag = Bag();
            bag.TryAdd(Food, 1);
            bag.TryAdd(Wood, 4);
            var plank = bag.Contents[1];
            var key = InventoryFixtures.Key(Wood);
            var wrong = InventoryFixtures.Key(Food);
            var version = bag.Version;
            Assert.That(bag.TryReserve(key, 0, 0, 7, out _), Is.False);
            Assert.That(bag.TryReserve(key, 99, 1, 7, out _), Is.False);
            Assert.That(bag.TryReserve(wrong, plank.InstanceId, 1, 7, out _), Is.False);
            Assert.That(bag.TryReserve(InventoryFixtures.Key("missing"), 0, 1, 7, out _), Is.False);
            Assert.That(bag.TryReserve(key, 0, 1, 7, out var first), Is.True);
            Assert.That(bag.TryReserve(default, plank.InstanceId, 1, 7, out var second), Is.True);
            Assert.That(bag.TryReserve(InventoryFixtures.Key(""), plank.InstanceId, 1, 7, out _), Is.True);
            Assert.That(bag.TryReserve(key, plank.InstanceId, 2, 7, out _), Is.False);
            Assert.That(second, Is.EqualTo(first + 1));
            Assert.That(bag.Version, Is.EqualTo(version + 3));
            bag.Release(second);
            Assert.That(bag.Version, Is.EqualTo(version + 4));
            bag.Release(second);
            Assert.That(bag.Version, Is.EqualTo(version + 4));
        }

        [Test]
        public void ReserveByDefPrefersCleanThenInsertionOrderAndSkipsReservedStacks()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 40, ItemQuality.Good);
            bag.TryAdd(Wood, 10, ItemQuality.Common, 2);
            var first = bag.Contents[0];
            var second = bag.Contents[1];
            bag.ReservationViewOwnerKey = 3;
            var version = bag.Version;
            Assert.That(bag.TryReserve(Wood, 20, 2, out _), Is.True);
            Assert.That(bag.TryRemoveInstance(first.InstanceId, 1, null), Is.False);
            Assert.That(bag.TryRemoveInstance(second.InstanceId, 21, null), Is.False);
            Assert.That(bag.TryReserve(Wood, 31, 2, out _), Is.False);
            Assert.That(bag.TryReserve(Wood, 1, 2, out _), Is.True);
            Assert.That(bag.TryRemoveInstance(second.InstanceId, 20, null), Is.False);
            Assert.That(bag.CountStolen(Wood), Is.EqualTo(10));
            Assert.That(bag.Version, Is.EqualTo(version + 2));
#if NET10_0_OR_GREATER
            Assert.That(bag.CaptureState().ReservationCount, Is.EqualTo(2));
#endif
        }

        [Test]
        public void RemoveAcrossStacksSkipsFullyHiddenQuantityAndPreservesOtherOwnersClaims()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 45);
            var first = bag.Contents[0];
            var second = bag.Contents[1];
            bag.TryReserve(default, first.InstanceId, 18, 3, out _);
            bag.TryReserve(default, second.InstanceId, 20, 3, out _);
            bag.ReservationViewOwnerKey = 8;
            var taken = new List<ItemInstance>();
            Assert.That(bag.TryRemove(Wood, 4, taken), Is.True);
            Assert.That(taken.Count, Is.EqualTo(2));
            Assert.That(taken[0].Quantity, Is.EqualTo(2));
            Assert.That(taken[1].Quantity, Is.EqualTo(2));
            Assert.That(first.Quantity, Is.EqualTo(18));
            Assert.That(second.Quantity, Is.EqualTo(20));
            Assert.That(bag.Count(Wood), Is.EqualTo(3));
        }

        [Test]
        public void PartialConsumptionPreservesOlderAndUnrelatedReservations()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 10);
            bag.TryAdd(Food, 2);
            var plank = bag.Contents[0];
            bag.TryReserve(default, plank.InstanceId, 4, 3, out var older);
            bag.TryReserve(default, plank.InstanceId, 3, 3, out var newer);
            bag.TryReserve(Food, 2, 3, out _);
            bag.ReservationViewOwnerKey = 3;
            Assert.That(bag.TryRemoveInstance(plank.InstanceId, 2, null), Is.True);
            bag.ReservationViewOwnerKey = 8;
            Assert.That(bag.Count(Wood), Is.EqualTo(3));
            Assert.That(bag.Count(Food), Is.Zero);
            bag.Release(newer);
            Assert.That(bag.Count(Wood), Is.EqualTo(4));
            bag.Release(older);
            Assert.That(bag.Count(Wood), Is.EqualTo(8));
        }

        [Test]
        public void ConsumingAnExactReservationRetiresItsReleaseHandle()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 10);
            bag.TryReserve(Wood, 2, 4, out var id);
            bag.ReservationViewOwnerKey = 4;
            Assert.That(bag.TryRemove(Wood, 2, null), Is.True);
            var version = bag.Version;
            bag.Release(id);
            Assert.That(bag.Version, Is.EqualTo(version));

        }

#if NET10_0_OR_GREATER
        [Test]
        public void ReservationVisibilityClampsWhenTheReferencedStackShrinks()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 4);
            bag.TryReserve(Wood, 4, 3, out _);
            var item = bag.Contents[0];
            bag.ReservationViewOwnerKey = 8;
            Assert.That(bag.VisibleQuantity(null), Is.Zero);
            item.Quantity = 1;
            Assert.That(bag.VisibleQuantity(item), Is.Zero);
            bag.ReservationViewOwnerKey = 0;
            Assert.That(bag.VisibleQuantity(item), Is.EqualTo(1));
        }
#endif

#if NET10_0_OR_GREATER
        [Test]
        public void ReservationSequenceAtMaximumNeverWrapsNegative()
        {
            var bag = Bag();
            bag.TryAdd(Wood, 3);
            var state = bag.CaptureState();
            state.NextReservationId = long.MaxValue;
            bag.RestoreState(state);
            Assert.That(bag.TryReserve(Wood, 1, 3, out var id), Is.True);
            Assert.That(id, Is.EqualTo(long.MaxValue));
            Assert.That(bag.CaptureState().NextReservationId, Is.EqualTo(long.MaxValue));
        }
#endif
    }
}
