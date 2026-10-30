using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class SearchTheftTests
    {
        [Test]
        public void SearchTiming_IsScavengingScaledAndFrameRateIndependent()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var container = SearchContainer(catalog, ids);
            var registry = new ContainerRegistry();
            registry.Register(container);
            var sink = new TestNoiseSink();
            var search = NewSearch(catalog, ids, registry, sink);
            Assert.IsTrue(search.Begin(1, "search:timing", 1));
            var durationOne = search.DurationSeconds(1);
            var durationHundred = search.DurationSeconds(100);
            Assert.AreEqual(2.4545f, durationOne / durationHundred, 0.01f);
            var early = search.Complete();
            Assert.IsFalse(early.Completed);
            Assert.AreEqual(0, early.ItemCount);

            var elapsed = Tick(search, 0.1f);
            Assert.AreEqual(durationOne, elapsed, 0.25f);
            Assert.IsTrue(search.Complete().Completed);
            Assert.GreaterOrEqual(sink.Count, 4);
            Assert.LessOrEqual(sink.Count, 6);

            Assert.IsTrue(search.Begin(1, "search:timing", 100));
            var fastElapsed = Tick(search, 0.25f);
            Assert.AreEqual(search.DurationSeconds(100), fastElapsed, 0.3f);
            Assert.IsTrue(search.Complete().Completed);
        }

        [Test]
        public void SearchCancel_LeavesContainerUntouched()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var container = SearchContainer(catalog, ids);
            ContainerFixtures.Add((ItemContainer)container.Store, ContainerFixtures.Wood, 2);
            var registry = new ContainerRegistry();
            registry.Register(container);
            var search = NewSearch(catalog, ids, registry, new TestNoiseSink());
            Assert.IsTrue(search.Begin(1, container.ContainerId, 1));
            var result = search.Cancel();
            Assert.IsTrue(result.Cancelled);
            Assert.IsFalse(result.Completed);
            Assert.AreEqual(2, container.Store.Count(ContainerFixtures.Wood));
            Assert.AreEqual(0f, search.Progress01, 0.001f);
        }

        [Test]
        public void SearchNoiseCadence_IsAtMostOncePerSecond_WithKindRadius()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var container = SearchContainer(catalog, ids);
            var registry = new ContainerRegistry();
            registry.Register(container);
            var sink = new TestNoiseSink();
            var search = NewSearch(catalog, ids, registry, sink);
            Assert.IsTrue(search.Begin(1, container.ContainerId, 1));
            Tick(search, 1f);
            Assert.GreaterOrEqual(sink.Count, 4);
            Assert.LessOrEqual(sink.Count, 6);
            Assert.AreEqual(4f, sink.LastRadiusM, 0.001f);
        }

        [Test]
        public void TheftDecision_OwnAndUnownedAreSafe_AndD4LapsesHousehold()
        {
            Assert.IsFalse(TheftRules.Decide(ItemOwner.None, false).IsTheft);
            Assert.IsFalse(TheftRules.Decide(ItemOwner.Player, false).IsTheft);
            Assert.IsFalse(TheftRules.Decide(ItemOwner.Household("h"), true).IsTheft);

            var household = TheftRules.Decide(ItemOwner.Household("h"), false);
            var person = TheftRules.Decide(ItemOwner.Person(7), false);
            var faction = TheftRules.Decide(ItemOwner.Faction("law.police"), false);
            Assert.IsTrue(household.IsTheft);
            Assert.IsTrue(person.IsTheft);
            Assert.IsTrue(faction.IsTheft);
            Assert.AreEqual(ItemOwner.Household("h").StolenKey, household.OwnerKey);
            Assert.AreEqual(OwnerKind.Person, person.Kind);
            Assert.AreEqual(OwnerKind.Faction, faction.Kind);
            Assert.AreEqual(ItemOwner.None, TheftRules.LapseIfUninhabited(ItemOwner.Household("h"), true));
        }

        [Test]
        public void ConfiscateStolen_MovesOnlyStolenStacks_AndCountsInstances()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var source = ContainerFixtures.Bag(catalog, ids);
            var locker = ContainerFixtures.Bag(catalog, ids);
            ContainerFixtures.Add(source, ContainerFixtures.Medical, 2, 42L);
            ContainerFixtures.Add(source, ContainerFixtures.Food, 1);
            ContainerFixtures.Add(source, ContainerFixtures.Cash, 3);

            var moved = ItemStoreOps.ConfiscateStolen(source, locker);
            Assert.AreEqual(1, moved);
            Assert.AreEqual(0, source.Count(ContainerFixtures.Medical));
            Assert.AreEqual(1, source.Count(ContainerFixtures.Food));
            Assert.AreEqual(3, source.Count(ContainerFixtures.Cash));
            Assert.AreEqual(2, locker.Count(ContainerFixtures.Medical));
            var seized = ContainerFixtures.Find(locker, ContainerFixtures.Medical);
            Assert.IsNotNull(seized);
            Assert.AreEqual(ItemFlags.Confiscated, seized.Flags & ItemFlags.Confiscated);
            Assert.AreEqual(0, ItemStoreOps.ConfiscateStolen(source, locker));
        }

        [Test]
        public void TakingFromEvidenceLocker_IsTheft_AndMarksNonCash()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var evidence = ContainerFixtures.Record(
                "evidence:station",
                ContainerKind.Evidence,
                ItemOwner.Faction("law.police"),
                200f,
                Array.Empty<string>(),
                catalog,
                ids,
                0f,
                0f);
            var source = (ItemContainer)evidence.Store;
            ContainerFixtures.Add(source, ContainerFixtures.Medical, 2, 42L);
            ContainerFixtures.Add(source, ContainerFixtures.Cash, 5);
            var bag = ContainerFixtures.Bag(catalog, ids);
            var reporter = new TestTheftReporter();
            var result = ContainerTheft.Take(
                source,
                bag,
                ContainerFixtures.Medical,
                2,
                evidence.Owner,
                false,
                reporter,
                "actor",
                evidence.Position,
                out var taken);
            Assert.AreEqual(ItemTransactionResult.Ok, result);
            Assert.AreEqual(2, taken);
            Assert.AreEqual(1, reporter.Count);
            Assert.AreEqual(evidence.Owner.StolenKey, reporter.LastOwnerKey);
            var item = ContainerFixtures.Find(bag, ContainerFixtures.Medical);
            Assert.IsNotNull(item);
            Assert.AreEqual(evidence.Owner.StolenKey, item.StolenFromOwnerKey);
        }

        private static ContainerSearch NewSearch(
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            IContainerRegistry registry,
            ISearchNoiseSink sink)
        {
            return new ContainerSearch(
                registry,
                ContainerFixtures.Kinds(),
                new LootTableSet(Array.Empty<LootTableDef>()),
                new ItemFactory(catalog, ids),
                null,
                null,
                sink);
        }

        private static ContainerRecord SearchContainer(ItemCatalog catalog, ItemInstanceIdAllocator ids)
        {
            return ContainerFixtures.Record(
                "search:timing",
                ContainerKind.Crate,
                ItemOwner.None,
                300f,
                Array.Empty<string>(),
                catalog,
                ids,
                0f,
                0f);
        }

        private static float Tick(ContainerSearch search, float dt)
        {
            var elapsed = 0f;
            var guard = 0;
            while (search.Tick(dt, out _) && guard++ < 100000)
            {
                elapsed += dt;
            }

            return elapsed;
        }
    }

    internal sealed class TestTheftReporter : ITheftReporter
    {
        public int Count { get; private set; }
        public long LastOwnerKey { get; private set; }

        public int ReportTheft(object actor, WorldPoint p, long ownerStolenKey)
        {
            Count++;
            LastOwnerKey = ownerStolenKey;
            return 1;
        }
    }
}
