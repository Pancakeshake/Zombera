using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class ItemTransactionMutationTests
    {
        private ItemContainer _from;
        private ItemContainer _to;
        private const string Food = InventoryFixtures.Food;

        [SetUp]
        public void SetUp()
        {
            var ids = new ItemInstanceIdAllocator();
            var catalog = InventoryFixtures.BuildCatalog();
            _from = InventoryFixtures.NewWeightBag("from", ItemOwner.Player, () => 100f, ids, catalog);
            _to = InventoryFixtures.NewWeightBag("to", ItemOwner.Player, () => 100f, ids, catalog);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void EmptyOrNullTransactionHasNoFailedLine(bool useNull)
        {
            var tx = useNull ? null : new ItemTransaction();
            Assert.That(ItemTransactions.TryApply(tx, out var failed), Is.EqualTo(ItemTransactionResult.Ok));
            Assert.That(failed, Is.EqualTo(-1));
        }

        [TestCase("nullSource")]
        [TestCase("nullTarget")]
        [TestCase("sameStore")]
        [TestCase("zeroQuantity")]
        public void MalformedLineRejectsWholeTransaction(string fault)
        {
            InventoryFixtures.Add(_from, Food, 2);
            var tx = new ItemTransaction().Add(_from, _to, Food, 1);
            var source = fault == "nullSource" ? null : _from;
            var target = fault == "nullTarget" ? null : _to;
            if (fault == "sameStore")
                target = _from;
            tx.Add(source, target, Food, fault == "zeroQuantity" ? 0 : 1);

            Assert.That(ItemTransactions.TryApply(tx, out var failed), Is.EqualTo(ItemTransactionResult.InvalidLine));
            Assert.That(failed, Is.EqualTo(1));
            Assert.That(_from.Count(Food), Is.EqualTo(2));
            Assert.That(_to.Contents, Is.Empty);
        }

        [Test]
        public void InstanceLineCapturesKeyForRequestedInstanceAndPreservesItsProvenance()
        {
            InventoryFixtures.Add(_from, Food, 1);
            InventoryFixtures.Add(_from, Food, 2, ItemQuality.Good, 17);
            var requested = _from.Contents[1];
            var tx = new ItemTransaction().AddInstance(_from, _to, requested.InstanceId, 1);
            Assert.That(tx.Lines[0].Key, Is.EqualTo(InventoryFixtures.Key(Food, ItemQuality.Good, 17)));
            Assert.That(ItemTransactions.TryApply(tx), Is.EqualTo(ItemTransactionResult.Ok));
            Assert.That(_to.Contents[0].StolenFromOwnerKey, Is.EqualTo(17));
#if NET10_0_OR_GREATER
            Assert.That(tx.Lines[0].MatchAnyKey, Is.False);
#endif
        }

        [Test]
        public void UnknownInstanceKeepsDefaultKeyAndFailsValidation()
        {
            InventoryFixtures.Add(_from, Food, 2);
            var tx = new ItemTransaction().AddInstance(_from, _to, long.MaxValue, 1);
            Assert.That(tx.Lines[0].Key, Is.EqualTo(default(ItemStackKey)));
            Assert.That(ItemTransactions.TryApply(tx), Is.EqualTo(ItemTransactionResult.InvalidLine));
            Assert.That(_from.Count(Food), Is.EqualTo(2));
        }

        [TestCase(2, ItemTransactionResult.Reserved)]
        [TestCase(3, ItemTransactionResult.InsufficientSource)]
        public void InstanceShortageDistinguishesReservationFromMissingUnits(int requested, ItemTransactionResult result)
        {
            InventoryFixtures.Add(_from, Food, 2);
            _from.ReservationViewOwnerKey = 5;
            Assert.That(_from.TryReserve(Food, 1, 6, out _), Is.True);
            var tx = new ItemTransaction().AddInstance(_from, _to, _from.Contents[0].InstanceId, requested);
            Assert.That(ItemTransactions.TryApply(tx), Is.EqualTo(result));
            Assert.That(_to.Contents, Is.Empty);
        }

        [Test]
        public void ExactKeySkipsWrongDefinitionQualityAndOwner()
        {
            InventoryFixtures.Add(_from, InventoryFixtures.Bandage, 1, ItemQuality.Good, 3);
            InventoryFixtures.Add(_from, Food, 1, ItemQuality.Good, 4);
            InventoryFixtures.Add(_from, Food, 1, ItemQuality.Common, 3);
            InventoryFixtures.Add(_from, Food, 1, ItemQuality.Good, 3);
            var key = InventoryFixtures.Key(Food, ItemQuality.Good, 3);
            var tx = new ItemTransaction().Add(_from, _to, key, 1);
            Assert.That(ItemTransactions.TryApply(tx), Is.EqualTo(ItemTransactionResult.Ok));
            Assert.That(_to.Count(key), Is.EqualTo(1));
            Assert.That(_from.Count(key), Is.Zero);
        }

        [Test]
        public void AnyKeySkipsFullyReservedStackAndStopsAtLastNeededUnit()
        {
            InventoryFixtures.Add(_from, Food, 1);
            InventoryFixtures.Add(_from, Food, 1, ItemQuality.Good);
            InventoryFixtures.Add(_from, Food, 1, ItemQuality.Excellent);
            _from.ReservationViewOwnerKey = 1;
            Assert.That(_from.TryReserve(Food, 1, 2, out _), Is.True);
            var tx = new ItemTransaction().Add(_from, _to, Food, 1);
            Assert.That(ItemTransactions.TryApply(tx), Is.EqualTo(ItemTransactionResult.Ok));
            Assert.That(_to.Contents[0].Quality, Is.EqualTo(ItemQuality.Good));
            Assert.That(_from.Count(InventoryFixtures.Key(Food, ItemQuality.Excellent)), Is.EqualTo(1));
        }

        [Test]
        public void ExactlyEnoughPhysicalStockButTooLittleVisibleStockIsReserved()
        {
            InventoryFixtures.Add(_from, Food, 2);
            _from.ReservationViewOwnerKey = 1;
            Assert.That(_from.TryReserve(Food, 1, 2, out _), Is.True);
            Assert.That(ItemTransactions.TryApply(new ItemTransaction().Add(_from, _to, Food, 2)),
                Is.EqualTo(ItemTransactionResult.Reserved));
        }

        private sealed class MissingContentsStore : DelegatingStore, IItemStore
        {
            public MissingContentsStore(ItemContainer inner) : base(inner) { }
            IReadOnlyList<ItemInstance> IItemStore.Contents => null;
        }

        [Test]
        public void StoreWithoutContentsReportsMissingStockAndInvalidInstance()
        {
            var source = new MissingContentsStore(_from);
            Assert.That(ItemTransactions.TryApply(new ItemTransaction().Add(source, _to, Food, 1)),
                Is.EqualTo(ItemTransactionResult.InsufficientSource));
            Assert.That(ItemTransactions.TryApply(new ItemTransaction().AddInstance(source, _to, 10, 1)),
                Is.EqualTo(ItemTransactionResult.InvalidLine));
        }

        private sealed class CleanCashTarget : DelegatingStore
        {
            public CleanCashTarget(ItemContainer inner) : base(inner) { }

            public override bool CanAdd(in ItemStackKey key, int qty)
            {
                return key.StolenFromOwnerKey == 0 && base.CanAdd(key, qty);
            }
        }

        private sealed class RejectPlannedKeyStore : DelegatingStore
        {
            public RejectPlannedKeyStore(ItemContainer inner) : base(inner) { }
            public override bool CanAdd(in ItemStackKey key, int qty) => false;
        }

        [Test]
        public void TargetRejectingPlannedKeyStopsBeforeSourceRemoval()
        {
            InventoryFixtures.Add(_from, Food, 1);
            var version = _from.Version;
            var tx = new ItemTransaction().Add(_from, new RejectPlannedKeyStore(_to), Food, 1);
            Assert.That(ItemTransactions.TryApply(tx, out var failed), Is.EqualTo(ItemTransactionResult.TargetFull));
            Assert.That(failed, Is.Zero);
            Assert.That(_from.Version, Is.EqualTo(version));
            Assert.That(_to.Contents, Is.Empty);
        }

        [Test]
        public void CashNeverPresentsTheftProvenanceToTarget()
        {
            InventoryFixtures.Add(_from, InventoryFixtures.Cash, 1);
            var tx = new ItemTransaction().Add(_from, new CleanCashTarget(_to), InventoryFixtures.Cash, 1, 31);
            Assert.That(ItemTransactions.TryApply(tx), Is.EqualTo(ItemTransactionResult.Ok));
            Assert.That(_to.Count(InventoryFixtures.Cash), Is.EqualTo(1));
        }

        private sealed class RejectInstanceStore : DelegatingStore
        {
            public RejectInstanceStore(ItemContainer inner) : base(inner) { }
            public override bool CanAdd(ItemInstance instance, int quantity) => false;
        }

        [Test]
        public void TargetRejectingInstanceAfterPlanRestoresGenericSourceAndTarget()
        {
            InventoryFixtures.Add(_from, Food, 4);
            InventoryFixtures.Add(_to, Food, 2, ItemQuality.Common, 31);
            var sourceItem = _from.Contents[0];
            var targetItem = _to.Contents[0];
            var source = new DelegatingStore(_from);
            var tx = new ItemTransaction().Add(source, new DelegatingStore(_to), Food, 2, 31)
                .Add(source, new RejectInstanceStore(_to), Food, 1);
            Assert.That(ItemTransactions.TryApply(tx, out var failed), Is.EqualTo(ItemTransactionResult.TargetFull));
            Assert.That(failed, Is.EqualTo(1));
            Assert.That(_from.Contents, Is.EqualTo(new[] { sourceItem }));
            Assert.That(_to.Contents, Is.EqualTo(new[] { targetItem }));
            Assert.That(sourceItem.Quantity, Is.EqualTo(4));
            Assert.That(sourceItem.StolenFromOwnerKey, Is.Zero);
            Assert.That(targetItem.Quantity, Is.EqualTo(2));
        }

        private sealed class AmbiguousRemovalStore : DelegatingStore, IItemStore
        {
            public AmbiguousRemovalStore(ItemContainer inner) : base(inner) { }
            bool IItemStore.TryRemoveInstance(long instanceId, int quantity, List<ItemInstance> taken)
            {
                return true;
            }
        }

        [Test]
        public void RemovalReportingSuccessWithoutAnItemIsInvalid()
        {
            InventoryFixtures.Add(_from, Food, 1);
            var tx = new ItemTransaction().Add(new AmbiguousRemovalStore(_from), _to, Food, 1);
            Assert.That(ItemTransactions.TryApply(tx, out var failed), Is.EqualTo(ItemTransactionResult.InvalidLine));
            Assert.That(failed, Is.Zero);
            Assert.That(_from.Count(Food), Is.EqualTo(1));
            Assert.That(_to.Contents, Is.Empty);
        }

#if NET10_0_OR_GREATER
        // The offline mutation project's friend assembly can check the pooled state directly.
        [Test]
        public void PlanningRecordsUsedLinesAndResetsStoreAndItemReferences()
        {
            InventoryFixtures.Add(_from, Food, 2);
            var tx = new ItemTransaction().Add(_from, _to, Food, 1).Add(_from, _to, Food, 1);
            var scratch = new ItemTransactionsScratch();
            Assert.That(ItemTransactionsPlan.PlanAll(tx, scratch, out var plans, out var count,
                out var result, out var failed), Is.True);
            Assert.That(failed, Is.EqualTo(-1));
            Assert.That(result, Is.EqualTo(ItemTransactionResult.Ok));
            Assert.That(count, Is.EqualTo(2));
            Assert.That(scratch.UsedLines, Is.EqualTo(2));
            scratch.Taken.Add(_from.Contents[0]);
            scratch.Journal.Snapshot(_from);
            scratch.Reset();
            InventoryFixtures.Add(_from, Food, 1);
            scratch.Journal.Rewind();
            Assert.That(_from.Count(Food), Is.EqualTo(3));
            Assert.That(scratch.Taken, Is.Empty);
            Assert.That(scratch.UsedLines, Is.Zero);
            Assert.That(plans[1].Chunks, Is.Empty);
            Assert.That(plans[1].Line.From, Is.Null);
        }

        [Test]
        public void ReusingPlannedLineStartsWithNoChunksOrStores()
        {
            var scratch = new ItemTransactionsScratch();
            scratch.EnsurePlanCapacity(1);
            var line = scratch.LineAt(0);
            line.Line = new ItemTransaction().Add(_from, _to, Food, 1).Lines[0];
            line.Chunks.Add(default);
            var reused = scratch.LineAt(0);
            Assert.That(reused.Line.From, Is.Null);
            Assert.That(reused.Chunks, Is.Empty);
        }

        [Test]
        public void DeeplyNestedRentalsKeepIndependentStateAndReturnClean()
        {
            var rented = new List<ItemTransactionsScratch>();
            var depths = new List<int>();
            try
            {
                for (var i = 0; i < 6; i++)
                {
                    var scratch = ItemTransactionsBuffers.Rent(out var depth);
                    depths.Add(depth);
                    Assert.That(depth, Is.EqualTo(i));
                    Assert.That(rented, Does.Not.Contain(scratch));
                    rented.Add(scratch);
                    scratch.Taken.Add(null);
                }
            }
            finally
            {
                for (var i = rented.Count - 1; i >= 0; i--)
                    ItemTransactionsBuffers.Return(rented[i], depths[i]);
            }

            foreach (var scratch in rented)
                Assert.That(scratch.Taken, Is.Empty);
        }

        [Test]
        public void JournalCapturesEachStoreOnceAndHandlesReusedGenericSlotForContainer()
        {
            InventoryFixtures.Add(_from, Food, 2);
            var journal = new ItemTransactionJournal();
            journal.Snapshot(null);
            var generic = new CountingCopiesStore(_from);
            journal.Snapshot(generic);
            InventoryFixtures.Add(_from, Food, 1);
            journal.Snapshot(generic);
            Assert.That(generic.Copies, Is.EqualTo(1));
            journal.Rewind();
            Assert.That(_from.Count(Food), Is.EqualTo(2));
            journal.Reset();

            InventoryFixtures.Add(_to, Food, 4);
            journal.Snapshot(_to);
            InventoryFixtures.Add(_to, Food, 1);
            journal.Rewind();
            Assert.That(_to.Count(Food), Is.EqualTo(4));
        }

        private sealed class CountingCopiesStore : DelegatingStore, IItemStore
        {
            public int Copies { get; private set; }
            public List<ItemInstance> CopyBuffer { get; private set; }
            public List<ItemInstance> RemovalBuffer { get; private set; }
            public CountingCopiesStore(ItemContainer inner) : base(inner) { }
            void IItemStore.CopyInstances(List<ItemInstance> buffer)
            {
                Copies++;
                CopyBuffer = buffer;
                Inner.CopyInstances(buffer);
            }

            int IItemStore.RemoveAll(List<ItemInstance> taken)
            {
                RemovalBuffer = taken;
                return Inner.RemoveAll(taken);
            }
        }

        [Test]
        public void GenericSnapshotReusesEqualCapacityAndClearsHighWaterReferences()
        {
            InventoryFixtures.Add(_from, Food, 2);
            InventoryFixtures.Add(_from, InventoryFixtures.Bandage, 1);
            var state = new GenericStoreState();
            var store = new CountingCopiesStore(_from);
            state.Capture(store);
            Assert.That(store.CopyBuffer, Is.Empty);
            state.Restore(store);
            Assert.That(store.RemovalBuffer, Is.Empty);
            var items = state.Items;
            state.Capture(_from);
            Assert.That(state.Items, Is.SameAs(items));
            InventoryFixtures.Add(_to, Food, 1);
            state.Capture(_to);
            Assert.That(state.Count, Is.EqualTo(1));
            state.ClearReferences();
            Assert.That(state.Count, Is.Zero);
            Assert.That(items, Is.EqualTo(new ItemInstance[2]));
        }
#endif
    }
}

namespace Zombera.Tests.Inventory
{

    public sealed class ConfiscationMutationTests
    {
        private ItemContainer _source;
        private ItemContainer _locker;

        [SetUp]
        public void SetUp()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            _source = InventoryFixtures.NewWeightBag("source", ItemOwner.Player, () => 100f, ids, catalog);
            _locker = InventoryFixtures.NewWeightBag("locker", ItemOwner.None, () => 1f, ids, catalog);
        }

        [Test]
        public void MissingStoreLeavesStolenGoodsAtSource()
        {
            InventoryFixtures.Add(_source, InventoryFixtures.Knife, 1, stolen: 8);
            Assert.That(ItemStoreOps.ConfiscateStolen(null, _locker), Is.Zero);
            Assert.That(ItemStoreOps.ConfiscateStolen(_source, null), Is.Zero);
            Assert.That(_source.CountStolen(InventoryFixtures.Knife), Is.EqualTo(1));
        }

        private sealed class UnloadedStore : DelegatingStore, IItemStore
        {
            public UnloadedStore(ItemContainer inner) : base(inner) { }

            IReadOnlyList<ItemInstance> IItemStore.Contents => null;
            void IItemStore.CopyInstances(List<ItemInstance> buffer)
            {
                Assert.Fail("An unloaded store must be skipped before taking a rollback snapshot.");
            }
        }

        [Test]
        public void UnloadedSourceHasNothingToConfiscate()
        {
            Assert.That(ItemStoreOps.ConfiscateStolen(new UnloadedStore(_source), _locker), Is.Zero);
            Assert.That(_locker.Touched, Is.False);
        }

        [Test]
        public void FullyReservedStackIsSkippedWhileVisibleGoodsMove()
        {
            InventoryFixtures.Add(_source, InventoryFixtures.Knife, 1, stolen: 8);
            InventoryFixtures.Add(_source, InventoryFixtures.Food, 2, stolen: 9);
            Assert.That(_source.TryReserve(InventoryFixtures.Knife, 1, 42, out var reservation), Is.True);
            _source.ReservationViewOwnerKey = 99;
            Assert.That(ItemStoreOps.ConfiscateStolen(_source, _locker), Is.EqualTo(1));
            _source.Release(reservation);
            Assert.That(_source.CountStolen(InventoryFixtures.Knife), Is.EqualTo(1));
            Assert.That(_locker.CountStolen(InventoryFixtures.Food), Is.EqualTo(2));
        }

        [Test]
        public void ConfiscatingMultipleStacksPreservesFlagsOnMergedAndAlreadySeizedGoods()
        {
            const ItemFlags both = ItemFlags.QuestLocked | ItemFlags.Confiscated;
            _source = LoadBag(
                SaveFixtures.Item(1, InventoryFixtures.Knife, 1, ItemQuality.Common, 1, 1, 0, 8, (int)both),
                SaveFixtures.Item(2, InventoryFixtures.Bandage, 2, ItemQuality.Common, 1, 1, 0, 9, (int)both));
            _locker = LoadBag(SaveFixtures.Item(3, InventoryFixtures.Bandage, 1, ItemQuality.Common,
                1, 1, 0, 9, (int)ItemFlags.QuestLocked));
            var existing = _locker.Contents[0];
            var knife = _source.Contents[0];
            var incoming = _source.Contents[1];
            Assert.That(ItemStoreOps.ConfiscateStolen(_source, _locker), Is.EqualTo(2));
            Assert.That(knife.Flags, Is.EqualTo(both));
            Assert.That(incoming.Flags, Is.EqualTo(both));
            Assert.That(existing.Flags, Is.EqualTo(both));
            Assert.That(existing.Quantity, Is.EqualTo(3));
        }

        private static ItemContainer LoadBag(params ItemInstanceSaveDataV2[] items)
        {
            var rig = SaveFixtures.NewRig();
            var unit = new UnitInventorySaveData { unitSaveId = SaveFixtures.UnitId, bag = items };
            var data = new InventorySaveDataV2 { units = new[] { unit } };
            Assert.That(InventorySaveRestore.Apply(data, rig.Context()), Is.EqualTo(items.Length));
            return rig.Bag;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void FailureOnSecondStackRewindsBothStores(bool refuseRemoval)
        {
            InventoryFixtures.Add(_source, InventoryFixtures.Knife, 1, stolen: 8);
            InventoryFixtures.Add(_source, InventoryFixtures.Sword, 1, stolen: 9);
            var knife = _source.Contents[0];
            var sword = _source.Contents[1];
            IItemStore source = _source;
            if (refuseRemoval)
                source = new RefusingSource(_source, sword.InstanceId);

            Assert.That(ItemStoreOps.ConfiscateStolen(source, _locker), Is.Zero);
            Assert.That(_source.Contents, Is.EqualTo(new[] { knife, sword }));
            Assert.That(knife.Flags, Is.EqualTo(ItemFlags.None));
            Assert.That(sword.Flags, Is.EqualTo(ItemFlags.None));
            Assert.That(_locker.Contents, Is.Empty);
            Assert.That(_locker.Touched, Is.False);
        }

        private sealed class RefusingSource : DelegatingStore, IItemStore
        {
            private readonly long _unavailableId;
            public RefusingSource(ItemContainer inner, long unavailableId) : base(inner)
            {
                _unavailableId = unavailableId;
            }

            bool IItemStore.TryRemoveInstance(long id, int quantity, List<ItemInstance> taken)
            {
                return id != _unavailableId && Inner.TryRemoveInstance(id, quantity, taken);
            }
        }
    }
}

