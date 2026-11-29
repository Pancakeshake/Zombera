// D6 "Keep hidden, show note": a regenerated terrain keeps the saved dig records, applies NOTHING, and the
// save UI gets one read-only count. Also proves a matching fingerprint still applies normally.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Landscaping;
using Zombera.Tests.Landscaping.Fakes;

namespace Zombera.Tests.Landscaping
{
    public sealed class TerrainResetTests
    {
        [Test]
        public void Mismatch_KeepsTheRecord_AppliesNothing_AndCountsTheTile()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(1, 2, 10f);
            var registry = new LandscapeTileRegistry(world, 7);
            registry.LoadRecord(Record(1, 2, "other", -1f));

            registry.OnTileApplied(1, 2, "fp", surface);

            Assert.AreEqual(0, surface.WriteCount, "a mismatched record must not touch the regenerated terrain");
            Assert.AreEqual(1, registry.TerrainResetTileCount);
            Assert.IsTrue(registry.IsFingerprintMismatch(1, 2));
            Assert.IsTrue(registry.IsTileContentFinal(1, 2));
            Assert.IsFalse(registry.NeedsReapply(1, 2));
            Assert.IsNotNull(registry.GetStore(1, 2), "the record must stay in memory");
            Assert.Greater(registry.GetStore(1, 2).DirtyChunkCount, 0, "the saved deltas must stay in the record");

            var records = new List<LandscapeTileRecord>();
            registry.CopyRecords(records);
            Assert.AreEqual(1, records.Count, "the record must still be written back to the save");
            Assert.AreEqual("other", records[0].fingerprint);
            Assert.AreEqual(1, records[0].tileX);
            Assert.AreEqual(2, records[0].tileZ);
        }

        [Test]
        public void ReloadedRecord_StillMismatches_AndAppliesNothing()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface firstSurface = world.Add(1, 2, 10f);
            var first = new LandscapeTileRegistry(world, 7);
            first.LoadRecord(Record(1, 2, "other", -1f));
            first.OnTileApplied(1, 2, "fp", firstSurface);
            var saved = new List<LandscapeTileRecord>();
            first.CopyRecords(saved);

            var reloaded = new LandscapeTileRegistry(world, 7);
            reloaded.LoadRecord(saved[0]);
            Assert.AreEqual(0, reloaded.TerrainResetTileCount, "the note appears only once the terrain is compared");
            Assert.IsTrue(reloaded.NeedsReapply(1, 2));

            var freshSurface = new FakeTerrainSurface(1, 2);
            freshSurface.Fill(12f);
            reloaded.OnTileApplied(1, 2, "fp", freshSurface);
            Assert.AreEqual(0, freshSurface.WriteCount);
            Assert.AreEqual(1, reloaded.TerrainResetTileCount);
            Assert.IsFalse(reloaded.NeedsReapply(1, 2), "a hidden record must not be offered to the reapply plan");
            Assert.IsTrue(reloaded.IsFingerprintMismatch(1, 2));
        }

        [Test]
        public void MatchingFingerprint_AppliesNormally_AndCountsNothing()
        {
            var world = new FakeTerrainWorld();
            FakeTerrainSurface surface = world.Add(1, 2, 10f);
            var registry = new LandscapeTileRegistry(world, 7);
            registry.LoadRecord(Record(1, 2, "fp", -1f));

            registry.OnTileApplied(1, 2, "fp", surface);

            Assert.AreEqual(1, surface.WriteCount);
            Assert.AreEqual(9f, surface.Get(0, 0), 0.0005f);
            Assert.AreEqual(0, registry.TerrainResetTileCount);
        }

        [Test]
        public void CorruptRecord_IsRefused_WithoutAnEntry_AndLaterRecordsStillLoad()
        {
            var world = new FakeTerrainWorld();
            var registry = new LandscapeTileRegistry(world, 7);
            LandscapeTileRecord truncated = Record(1, 2, "fp", -1f);
            truncated.payload = "AQ==";
            LandscapeTileRecord notBase64 = Record(5, 6, "fp", -1f);
            notBase64.payload = "!!not base64!!";

            Assert.IsFalse(registry.TryLoadRecord(truncated, out string error));
            StringAssert.Contains("truncated", error);
            Assert.IsFalse(registry.TryLoadRecord(notBase64, out error));
            Assert.IsNotNull(error);
            Assert.IsNull(registry.GetStore(1, 2), "a corrupt record must not leave an entry behind");
            Assert.IsNull(registry.GetStore(5, 6));

            Assert.IsTrue(registry.TryLoadRecord(Record(3, 4, "fp", -1f), out error));
            Assert.IsNull(error);
            Assert.Greater(registry.GetStore(3, 4).DirtyChunkCount, 0);
        }

        private static LandscapeTileRecord Record(int tileX, int tileZ, string fingerprint, float deltaMetres)
        {
            var store = new TileDeltaStore(tileX, tileZ, 7, fingerprint);
            store.AddDelta(0, 0, 1, 1, new[] { deltaMetres });
            return new LandscapeTileRecord
            {
                tileX = tileX,
                tileZ = tileZ,
                seed = store.WorldSeed,
                format = store.FormatVersion,
                fingerprint = fingerprint,
                payload = store.Encode(),
            };
        }
    }
}
