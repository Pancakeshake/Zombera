// StructureTileStore persistence tests (PLAN §8.1-§8.3): byte-identical round-trip and version rejection.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class StructureTileStoreTests
    {
        [Test]
        public void AddTryGetRemove()
        {
            var store = new StructureTileStore();
            var tile = CreateTile(2, -3, 777);
            store.Add(tile);

            Assert.That(store.Count, Is.EqualTo(1));
            Assert.That(store.Contains(2, -3), Is.True);
            Assert.That(store.TryGet(2, -3, out var found), Is.True);
            Assert.That(found.WorldSeed, Is.EqualTo(777));

            Assert.That(store.Remove(2, -3), Is.True);
            Assert.That(store.Count, Is.EqualTo(0));
            Assert.That(store.TryGet(2, -3, out _), Is.False);
        }

        [Test]
        public void DuplicateTileAddThrows()
        {
            var store = new StructureTileStore();
            store.Add(CreateTile(0, 0, 11));
            Assert.Throws<InvalidOperationException>(() => store.Add(CreateTile(0, 0, 11)));
        }

        [Test]
        public void GetOrAddReusesExistingTileAndRejectsSeedMismatch()
        {
            var store = new StructureTileStore();
            var first = store.GetOrAdd(1, 2, 99);
            var again = store.GetOrAdd(1, 2, 99);

            Assert.That(again, Is.SameAs(first));
            Assert.Throws<InvalidOperationException>(() => store.GetOrAdd(1, 2, 100));
        }

        [TestCase(1337)]
        [TestCase(42)]
        [TestCase(-9)]
        public void RoundTripIsByteIdentical(int seed)
        {
            var store = CreateMultiTileStore(seed);
            var firstBytes = store.Serialize();
            var restored = StructureTileStore.Deserialize(firstBytes);
            var secondBytes = restored.Serialize();

            CollectionAssert.AreEqual(firstBytes, secondBytes);
            Assert.That(restored.Count, Is.EqualTo(store.Count));
        }

        [Test]
        public void EmptyStoreRoundTripsByteIdentical()
        {
            var store = new StructureTileStore();
            var bytes = store.Serialize();
            var restored = StructureTileStore.Deserialize(bytes);

            Assert.That(restored.Count, Is.EqualTo(0));
            CollectionAssert.AreEqual(bytes, restored.Serialize());
        }

        [Test]
        public void RoundTripPreservesEveryRecordField()
        {
            var store = new StructureTileStore();
            var tile = CreateTile(4, 5, 2024);
            store.Add(tile);

            var restored = StructureTileStore.Deserialize(store.Serialize());
            Assert.That(restored.TryGet(4, 5, out var copy), Is.True);

            Assert.That(copy.TileX, Is.EqualTo(4));
            Assert.That(copy.TileZ, Is.EqualTo(5));
            Assert.That(copy.WorldSeed, Is.EqualTo(2024));
            Assert.That(copy.FormatVersion, Is.EqualTo(StructureTileRecord.CurrentFormatVersion));
            Assert.That(copy.Structures.Count, Is.EqualTo(2));
            Assert.That(copy.Fortifications.Count, Is.EqualTo(1));

            var built = copy.Structures[0];
            Assert.That(built.StructureId.Value, Is.EqualTo(1L));
            Assert.That(built.DefId, Is.EqualTo("wall"));
            Assert.That(built.Tier, Is.EqualTo((byte)2));
            Assert.That(built.LocalPos, Is.EqualTo(new Vec3(1.5f, 2.25f, -3.75f)));
            Assert.That(built.YawDeg, Is.EqualTo(90f));
            Assert.That(built.Hp, Is.EqualTo(275.5f));
            Assert.That(built.State, Is.EqualTo(StructureState.Building));
            Assert.That(built.Progress, Is.EqualTo(0.375f).Within(1e-6f));
            Assert.That(built.Consumed, Is.True);
            Assert.That(built.ReservedMaterials.Length, Is.EqualTo(0));
            Assert.That(built.ContainerId, Is.EqualTo("bld:7"));
            Assert.That(built.StationId, Is.Null);
            Assert.That(built.BaseId.HasValue, Is.True);
            Assert.That(built.BaseId.Value.Value, Is.EqualTo(3L));
            Assert.That(built.Opened, Is.True);

            var site = copy.Structures[1];
            Assert.That(site.State, Is.EqualTo(StructureState.Site));
            Assert.That(site.Consumed, Is.False);
            Assert.That(site.ContainerId, Is.Null);
            Assert.That(site.StationId, Is.EqualTo("workbench"));
            Assert.That(site.BaseId.HasValue, Is.False);
            DataTestAssert.Costs(
                new[]
                {
                    new ItemCost(BuildItemIds.WoodPlank, 2),
                    new ItemCost(BuildItemIds.Nails, 3)
                },
                site.ReservedMaterials);

            var fortification = copy.Fortifications[0];
            Assert.That(fortification.HouseKey, Is.EqualTo("house:12:stable"));
            Assert.That(fortification.OpeningKind, Is.EqualTo(OpeningKind.Door));
            Assert.That(fortification.Index, Is.EqualTo(2));
            Assert.That(fortification.StructureId.Value, Is.EqualTo(1L));
            Assert.That(fortification.Tier, Is.EqualTo((byte)2));
            Assert.That(fortification.Hp, Is.EqualTo(250f));
        }

        [Test]
        public void SerializationIsIndependentOfInsertionOrder()
        {
            var first = new StructureTileStore();
            first.Add(CreateTile(0, 0, 5));
            first.Add(CreateTile(-2, 3, 5));

            var second = new StructureTileStore();
            second.Add(CreateTile(-2, 3, 5));
            second.Add(CreateTile(0, 0, 5));

            CollectionAssert.AreEqual(first.Serialize(), second.Serialize());
        }

        [Test]
        public void DeserializeRejectsUnknownStoreVersion()
        {
            var bytes = CreateMultiTileStore(1).Serialize();
            var bad = (byte[])bytes.Clone();
            Array.Copy(BitConverter.GetBytes(StructureTileRecord.CurrentFormatVersion + 1), 0, bad, 4, 4);

            var error = Assert.Throws<InvalidDataException>(() => StructureTileStore.Deserialize(bad));
            StringAssert.Contains("version", error.Message);
        }

        [Test]
        public void DeserializeRejectsUnknownTileVersion()
        {
            var store = new StructureTileStore();
            store.Add(CreateTile(0, 0, 1));
            var bad = store.Serialize();

            // magic(4) + storeVersion(4) + count(4) + x(4) + z(4) + seed(4) = tile version offset 24.
            Array.Copy(BitConverter.GetBytes(StructureTileRecord.CurrentFormatVersion + 1), 0, bad, 24, 4);

            var error = Assert.Throws<InvalidDataException>(() => StructureTileStore.Deserialize(bad));
            StringAssert.Contains("version", error.Message);
        }

        [Test]
        public void DeserializeRejectsBadMagic()
        {
            var bad = CreateMultiTileStore(1).Serialize();
            bad[0] = 0;

            var error = Assert.Throws<InvalidDataException>(() => StructureTileStore.Deserialize(bad));
            StringAssert.Contains("magic", error.Message);
        }

        [Test]
        public void WorldSeedMismatchIsRejected()
        {
            var bytes = CreateMultiTileStore(1234).Serialize();
            var error = Assert.Throws<InvalidDataException>(() => StructureTileStore.Deserialize(bytes, 999));
            StringAssert.Contains("seed", error.Message);

            Assert.That(StructureTileStore.Deserialize(bytes, 1234).Count, Is.EqualTo(2));
        }

        [Test]
        public void TrailingBytesAreRejected()
        {
            var bytes = CreateMultiTileStore(1).Serialize();
            var extended = new byte[bytes.Length + 1];
            Array.Copy(bytes, extended, bytes.Length);
            Assert.Throws<InvalidDataException>(() => StructureTileStore.Deserialize(extended));
        }

        [Test]
        public void TruncatedStoreIsRejectedAsInvalidData()
        {
            var bytes = CreateMultiTileStore(1).Serialize();
            var truncated = new byte[bytes.Length - 3];
            Array.Copy(bytes, truncated, truncated.Length);

            Assert.Throws<InvalidDataException>(() => StructureTileStore.Deserialize(truncated));
        }

        [Test]
        public void NullDataThrows()
        {
            Assert.Throws<ArgumentNullException>(() => StructureTileStore.Deserialize(null));
        }

        private static StructureTileStore CreateMultiTileStore(int seed)
        {
            var store = new StructureTileStore();
            store.Add(CreateTile(0, 0, seed));
            store.Add(CreateTile(-2, 3, seed));
            return store;
        }

        private static StructureTileRecord CreateTile(int tileX, int tileZ, int worldSeed)
        {
            var tile = new StructureTileRecord(tileX, tileZ, worldSeed);
            tile.Structures.Add(new StructureRecord(
                new StructureId(1L),
                "wall",
                2,
                new Vec3(1.5f, 2.25f, -3.75f),
                90f,
                275.5f,
                StructureState.Building,
                0.375f,
                true,
                Array.Empty<ItemCost>(),
                "bld:7",
                null,
                new BaseId(3L),
                true));

            tile.Structures.Add(new StructureRecord(
                new StructureId(2L),
                "door_barricade",
                1,
                new Vec3(-1f, 0f, 4f),
                15f,
                100f,
                StructureState.Site,
                0.1f,
                false,
                new[]
                {
                    new ItemCost(BuildItemIds.WoodPlank, 2),
                    new ItemCost(BuildItemIds.Nails, 3)
                },
                null,
                "workbench",
                null,
                false));

            tile.Fortifications.Add(new FortificationRecord(
                "house:12:stable",
                OpeningKind.Door,
                2,
                new StructureId(1L),
                2,
                250f));

            return tile;
        }
    }
}
