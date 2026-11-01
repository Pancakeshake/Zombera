// Save merge: a live marker must not rewrite a half-built site as a finished piece.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class StructureRecordMergeTests
    {
        private static StructureRecord Record(
            StructureState state,
            float progress,
            bool consumed,
            string defId = "wall",
            byte tier = 1,
            long structureId = 3L)
        {
            return new StructureRecord(
                new StructureId(structureId),
                defId,
                tier,
                new Vec3(1f, 2f, 3f),
                90f,
                state == StructureState.Complete ? 300f : 120f,
                state,
                progress,
                consumed,
                consumed ? new ItemCost[0] : new[] { new ItemCost(BuildItemIds.WoodPlank, 2) },
                "bld:3",
                "workbench",
                new BaseId(9L),
                true);
        }

        [Test]
        public void CachedSiteState_IsCarriedOntoTheLiveSnapshot()
        {
            var cached = Record(StructureState.Building, 0.4f, true);
            var live = Record(StructureState.Complete, 1f, true);

            StructureRecordMerge.CarryJobState(cached, live);

            Assert.That(live.State, Is.EqualTo(StructureState.Building));
            Assert.That(live.Progress, Is.EqualTo(0.4f));
            Assert.That(live.Consumed, Is.True);
            Assert.That(live.ContainerId, Is.EqualTo("bld:3"));
            Assert.That(live.StationId, Is.EqualTo("workbench"));
            Assert.That(live.Opened, Is.True);
            Assert.That(live.DefId, Is.EqualTo("wall"), "identity comes from the live marker");
            Assert.That(live.Hp, Is.EqualTo(300f), "health comes from the live marker, not the cache");
        }

        [Test]
        public void CachedUnconsumedSite_KeepsItsReservedCost()
        {
            var cached = Record(StructureState.Site, 0f, false);
            var live = Record(StructureState.Complete, 1f, true);

            StructureRecordMerge.CarryJobState(cached, live);

            Assert.That(live.State, Is.EqualTo(StructureState.Site));
            Assert.That(live.Progress, Is.EqualTo(0f));
            Assert.That(live.Consumed, Is.False);
            Assert.That(live.ReservedMaterials.Length, Is.EqualTo(1));
            Assert.That(live.ReservedMaterials[0].ItemId, Is.EqualTo(BuildItemIds.WoodPlank));
        }

        [Test]
        public void NoCachedRecord_LeavesTheLiveCompleteSnapshotAlone()
        {
            var live = Record(StructureState.Complete, 1f, true);

            StructureRecordMerge.CarryJobState(null, live);

            Assert.That(live.State, Is.EqualTo(StructureState.Complete));
            Assert.That(live.Progress, Is.EqualTo(1f));
        }

        [Test]
        public void LiveSiteSnapshot_IsMergedFromTheCache_NotWrittenComplete()
        {
            var snapshot = new StructureTileStore();
            snapshot.GetOrAdd(2, 5, 7).Structures.Add(Record(StructureState.Site, 0.4f, true));

            var liveStore = new StructureTileStore();
            var live = Record(StructureState.Complete, 1f, true);

            // The provider must look the cached record up in the SNAPSHOT, not in the live store.
            StructureTileStoreMerge.AddLiveRecord(snapshot, liveStore, 2, 5, 7, live);

            Assert.That(live.State, Is.EqualTo(StructureState.Site));
            Assert.That(live.Progress, Is.EqualTo(0.4f));
            Assert.That(live.Consumed, Is.True);
        }

        [Test]
        public void CachedBrokenRecord_IsNotRevivedByTheLiveCompleteSnapshot()
        {
            var snapshot = new StructureTileStore();
            snapshot.GetOrAdd(2, 5, 7).Structures.Add(Record(StructureState.Broken, 1f, true));

            var liveStore = new StructureTileStore();
            var live = Record(StructureState.Complete, 1f, true);

            StructureTileStoreMerge.AddLiveRecord(snapshot, liveStore, 2, 5, 7, live);

            Assert.That(live.State, Is.EqualTo(StructureState.Broken),
                "a save must never turn a broken cached piece into a finished one");
        }

        [Test]
        public void MergeLiveStructures_KeepsACachedRecordWithNoLiveMarker()
        {
            var snapshot = new StructureTileStore();
            var cachedTile = snapshot.GetOrAdd(2, 5, 7);
            cachedTile.Structures.Add(Record(StructureState.Complete, 1f, true, structureId: 3L));
            cachedTile.Structures.Add(Record(StructureState.Complete, 1f, true, structureId: 99L));

            var liveStore = new StructureTileStore();
            liveStore.GetOrAdd(2, 5, 7).Structures.Add(Record(StructureState.Complete, 1f, true));

            StructureTileStoreMerge.MergeLiveStructures(snapshot, liveStore);

            Assert.That(snapshot.TryGet(2, 5, out var merged), Is.True);
            Assert.That(merged.Structures.Count, Is.EqualTo(2),
                "record 99 had no live marker (e.g. a missing prefab) and must survive");
            Assert.That(StructureTileStoreMerge.FindRecord(snapshot, 2, 5, 99L), Is.Not.Null);
        }
    }
}
