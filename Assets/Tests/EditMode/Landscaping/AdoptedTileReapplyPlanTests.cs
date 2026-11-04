// The adopted-session reapply contract: only record-bearing tiles that are present, once per session,
// re-armed by a reset, and never double-applied by a late TileAppliedForGameplay.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;

namespace Zombera.Tests.Landscaping
{
    public sealed class AdoptedTileReapplyPlanTests
    {
        private static LandscapeTileRecord Record(int tileX, int tileZ, float deltaMetres)
        {
            var store = new TileDeltaStore(tileX, tileZ, 7, "fp");
            store.AddDelta(0, 0, 1, 1, new[] { deltaMetres });
            return new LandscapeTileRecord
            {
                tileX = tileX,
                tileZ = tileZ,
                seed = store.WorldSeed,
                format = store.FormatVersion,
                fingerprint = "fp",
                payload = store.Encode()
            };
        }

        private static LandscapeTileRegistry RegistryWith(FakeTerrainWorld world)
        {
            return new LandscapeTileRegistry(world, 7);
        }

        [Test]
        public void Build_PlansOnlyRecordTilesThatArePresent()
        {
            var world = new FakeTerrainWorld();
            world.Add(1, 2, 10f);
            LandscapeTileRegistry registry = RegistryWith(world);
            registry.LoadRecord(Record(1, 2, -1f));
            registry.LoadRecord(Record(3, 4, -1f));

            var plan = new AdoptedTileReapplyPlan();
            var present = new List<LandscapeTileKey> { new(1, 2) };
            var output = new List<LandscapeTileKey>();

            Assert.AreEqual(1, plan.Build(registry, present, output));
            Assert.AreEqual(new LandscapeTileKey(1, 2), output[0]);
        }

        [Test]
        public void Build_DuplicatePresentCoords_PlanOneTile()
        {
            var world = new FakeTerrainWorld();
            world.Add(1, 2, 10f);
            LandscapeTileRegistry registry = RegistryWith(world);
            registry.LoadRecord(Record(1, 2, -1f));

            var plan = new AdoptedTileReapplyPlan();
            var present = new List<LandscapeTileKey> { new(1, 2), new(1, 2) };
            var output = new List<LandscapeTileKey>();

            Assert.AreEqual(1, plan.Build(registry, present, output));
        }

        [Test]
        public void Build_NeverPlansTheSameTileTwiceInOneSession()
        {
            var world = new FakeTerrainWorld();
            world.Add(1, 2, 10f);
            LandscapeTileRegistry registry = RegistryWith(world);
            registry.LoadRecord(Record(1, 2, -1f));

            var plan = new AdoptedTileReapplyPlan();
            var present = new List<LandscapeTileKey> { new(1, 2) };
            var output = new List<LandscapeTileKey>();

            Assert.AreEqual(1, plan.Build(registry, present, output));
            plan.MarkApplied(1, 2);
            Assert.AreEqual(0, plan.Build(registry, present, output));
            Assert.IsTrue(plan.WasAppliedInSession(1, 2));
        }

        [Test]
        public void BeforeTileReset_RearmsTheTileForTheAdoptedPath()
        {
            var world = new FakeTerrainWorld();
            world.Add(1, 2, 10f);
            LandscapeTileRegistry registry = RegistryWith(world);
            registry.LoadRecord(Record(1, 2, -1f));

            var plan = new AdoptedTileReapplyPlan();
            var present = new List<LandscapeTileKey> { new(1, 2) };
            var output = new List<LandscapeTileKey>();
            plan.Build(registry, present, output);
            plan.MarkApplied(1, 2);

            registry.OnBeforeTileReset(1, 2);
            plan.Rearm(1, 2);

            Assert.IsFalse(plan.WasAppliedInSession(1, 2));
            Assert.AreEqual(1, plan.Build(registry, present, output));
        }

        [Test]
        public void AdoptedApply_ThenLateCatalogEvent_DoesNotWriteTwice()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(1, 2, 10f);
            LandscapeTileRegistry registry = RegistryWith(world);
            registry.LoadRecord(Record(1, 2, -1f));

            var plan = new AdoptedTileReapplyPlan();
            var present = new List<LandscapeTileKey> { new(1, 2) };
            var output = new List<LandscapeTileKey>();
            Assert.AreEqual(1, plan.Build(registry, present, output));

            // The adopted trigger applies the record.
            plan.MarkApplied(1, 2);
            registry.OnTileApplied(1, 2, "fp", surface);
            Assert.AreEqual(1, surface.WriteCount);
            Assert.AreEqual(9f, surface.Get(0, 0), 1e-4f);

            // A later TileAppliedForGameplay for the same tile finds it Applied: no second write.
            registry.OnTileApplied(1, 2, "fp", surface);
            Assert.AreEqual(1, surface.WriteCount);
            Assert.AreEqual(0, plan.Build(registry, present, output));
        }

        [Test]
        public void CatalogEventFirst_ThenAdoptedPass_DoesNotWriteTwice()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(1, 2, 10f);
            LandscapeTileRegistry registry = RegistryWith(world);
            registry.LoadRecord(Record(1, 2, -1f));

            // Catalog path applies, and the runtime tells the plan.
            registry.OnTileApplied(1, 2, "fp", surface);
            var plan = new AdoptedTileReapplyPlan();
            plan.MarkApplied(1, 2);

            var present = new List<LandscapeTileKey> { new(1, 2) };
            var output = new List<LandscapeTileKey>();
            Assert.AreEqual(0, plan.Build(registry, present, output));
            Assert.AreEqual(1, surface.WriteCount);
        }

        [Test]
        public void RecordTile_IsNotFinalUntilItsDeltasAreReapplied()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(1, 2, 10f);
            LandscapeTileRegistry registry = RegistryWith(world);
            registry.LoadRecord(Record(1, 2, -1f));

            Assert.IsTrue(registry.NeedsReapply(1, 2));
            Assert.IsFalse(registry.IsTileContentFinal(1, 2));

            registry.OnTileApplied(1, 2, "fp", surface);
            Assert.IsFalse(registry.NeedsReapply(1, 2));
            Assert.IsTrue(registry.IsTileContentFinal(1, 2));
        }

        [Test]
        public void FingerprintMismatch_IsFinalAndWritesNothing()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(1, 2, 10f);
            LandscapeTileRegistry registry = RegistryWith(world);

            var record = Record(1, 2, -1f);
            record.fingerprint = "other";
            var store = new TileDeltaStore(1, 2, 7, "other");
            store.AddDelta(0, 0, 1, 1, new[] { -1f });
            record.payload = store.Encode();
            registry.LoadRecord(record);

            registry.OnTileApplied(1, 2, "fp", surface);
            Assert.AreEqual(0, surface.WriteCount);
            Assert.IsTrue(registry.IsFingerprintMismatch(1, 2));
            Assert.IsTrue(registry.IsTileContentFinal(1, 2));
            Assert.IsFalse(registry.NeedsReapply(1, 2));
        }

        [Test]
        public void FromTerrainOrigin_RoundsToTheSessionGrid()
        {
            LandscapeTileMapping.FromTerrainOrigin(-500f, -500f, -500f, -500f, 1000f,
                                                  out int tileX, out int tileZ);
            Assert.AreEqual(0, tileX);
            Assert.AreEqual(0, tileZ);

            // 999.9999 m from the origin is tile 1; floor() would call it tile 0.
            LandscapeTileMapping.FromTerrainOrigin(499.9999f, 1500f, -500f, -500f, 1000f,
                                                  out tileX, out tileZ);
            Assert.AreEqual(1, tileX);
            Assert.AreEqual(2, tileZ);
        }

        [Test]
        public void FromTerrainOrigin_NonFiniteInput_ReturnsZero()
        {
            LandscapeTileMapping.FromTerrainOrigin(float.NaN, 0f, 0f, 0f, 1000f,
                                                  out int tileX, out int tileZ);
            Assert.AreEqual(0, tileX);
            Assert.AreEqual(0, tileZ);
        }

        [Test]
        public void Build_NullPresent_ReturnsZero()
        {
            var world = new FakeTerrainWorld();
            var registry = RegistryWith(world);
            var plan = new AdoptedTileReapplyPlan();
            Assert.AreEqual(0, plan.Build(registry, null, new List<LandscapeTileKey>()));
        }
    }
}
