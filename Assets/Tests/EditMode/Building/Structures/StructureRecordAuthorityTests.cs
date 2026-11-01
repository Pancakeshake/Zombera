// A save/load replaces PlayerStructureSaveCache's record instances. ConstructionWorkHost keeps its own
// table, so without reconciliation it keeps ticking the pre-reload instance: the cache (what a save
// serialises and what the probe reads) stays at the old progress, and a site the orphan drives to Complete
// disappears from TryFindNearestSite's buildable-state filter  no site in reach, gate NoSite.
// Runs 20261101-081009-b3b showed exactly that: cache Building@0.385 forever while the hold was Active.
// The read and write rules are different and are tested separately: Resolve must not fold a stale live
// instance into a loaded cache record, while Absorb must fold a tick that still holds one.
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class StructureRecordAuthorityTests
    {
        private static StructureRecord Record(StructureState state, float progress, bool consumed) =>
            new(
                new StructureId(4L),
                "barricade_planks",
                1,
                new Vec3(0f, 30f, 0f),
                0f,
                100f,
                state,
                progress,
                consumed,
                Array.Empty<ItemCost>(),
                null,
                null,
                null,
                false);

        [Test]
        public void LoadedCacheRecord_IsNotOverwrittenByAStaleLiveInstance()
        {
            // The cache has just been replaced by a load: cached is the loaded save and live is the
            // pre-load host instance. A read must return the loaded record and must NOT fold the stale
            // live state into it, or loading an older save in a surviving host changes the site.
            var live = Record(StructureState.Complete, 1f, true);
            var cached = Record(StructureState.Building, 0.6f, true);

            var kept = StructureRecordAuthority.Resolve(live, cached);

            Assert.That(kept, Is.SameAs(cached), "the tile-cache record is what a save serialises");
            Assert.That(cached.State, Is.EqualTo(StructureState.Building),
                "the loaded save must win over a stale pre-load live instance");
            Assert.That(cached.Progress, Is.EqualTo(0.6f).Within(1e-5f));
        }

        [Test]
        public void CacheRecord_ReceivesTheLiveTick_AndIsTheOneKept()
        {
            // The cache's post-load instance is the save surface; the host's pre-load instance has just
            // completed the build. The write path must fold that tick into the cache and keep it, or the
            // save writes 0.385/Building after the piece is finished in the world.
            var live = Record(StructureState.Complete, 1f, true);
            var cached = Record(StructureState.Building, 0.385f, true);

            var kept = StructureRecordAuthority.Absorb(live, cached);

            Assert.That(kept, Is.SameAs(cached), "the tile-cache record is what a save serialises");
            Assert.That(cached.State, Is.EqualTo(StructureState.Complete));
            Assert.That(cached.Progress, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(cached.Consumed, Is.True);
        }

        [Test]
        public void CacheRecord_KeepsTheLiveReservedMaterials()
        {
            var live = Record(StructureState.Building, 0.5f, false);
            live.ReservedMaterials = new[] { new ItemCost("mat_plank", 4) };
            var cached = Record(StructureState.Building, 0.1f, false);

            var kept = StructureRecordAuthority.Absorb(live, cached);

            Assert.That(kept, Is.SameAs(cached));
            Assert.That(cached.Progress, Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(cached.ReservedMaterials.Length, Is.EqualTo(1));
            Assert.That(cached.ReservedMaterials[0].ItemId, Is.EqualTo("mat_plank"));
        }

        [Test]
        public void NoCacheEntry_KeepsTheLiveInstance()
        {
            var live = Record(StructureState.Site, 0f, false);

            Assert.That(StructureRecordAuthority.Resolve(live, null), Is.SameAs(live));
            Assert.That(StructureRecordAuthority.Absorb(live, null), Is.SameAs(live));
        }

        [Test]
        public void NoLiveEntry_ReturnsTheCacheInstance()
        {
            var cached = Record(StructureState.Building, 0.2f, false);

            Assert.That(StructureRecordAuthority.Resolve(null, cached), Is.SameAs(cached));
            Assert.That(StructureRecordAuthority.Absorb(null, cached), Is.SameAs(cached));
        }

        [Test]
        public void SameInstance_IsReturnedOnce()
        {
            var only = Record(StructureState.Building, 0.2f, false);

            Assert.That(StructureRecordAuthority.Resolve(only, only), Is.SameAs(only));
            Assert.That(StructureRecordAuthority.Absorb(only, only), Is.SameAs(only));
        }
    }
}
