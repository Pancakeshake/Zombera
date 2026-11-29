using System;
using System.IO;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class StructureRecordCodecMutationTests
    {
        private const string StructureContext = "Structure tile (-3, 8) structure #0";
        private const string FortificationContext = "Structure tile (-3, 8) fortification #0";

        [Test]
        public void Load_UnsupportedTileVersion_IdentifiesTileAndExpectedVersion()
        {
            var tile = NewTile();
            tile.FormatVersion = 37;
            AssertRejected(Save(tile), "Unsupported structure tile format version 37 at tile (-3, 8); expected " +
                StructureTileRecord.CurrentFormatVersion + ".");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Save_NullRecord_IdentifiesWhichListContainsIt(bool structure)
        {
            var tile = NewTile();
            if (structure)
                tile.Structures.Add(null);
            else
                tile.Fortifications.Add(null);

            var kind = structure ? "structure" : "fortification";
            Assert.That(() => Save(tile), Throws.TypeOf<InvalidDataException>()
                .With.Message.EqualTo("Structure tile contains a null " + kind + " record."));
        }

        [Test]
        public void RoundTrip_OmitsGhostAndKeepsUnstartedTierFourSite()
        {
            var tile = NewTile();
            tile.Structures.Add(new StructureRecord { State = StructureState.Ghost });
            tile.Structures.Add(new StructureRecord
            {
                DefId = "watchtower", Tier = 4, State = StructureState.Site,
                StructureId = StructureId.None, Progress = 0f, ReservedMaterials = null
            });

            var records = Load(tile).Structures;
            Assert.That(records.Count, Is.EqualTo(1));
            Assert.That(records[0].DefId, Is.EqualTo("watchtower"));
            Assert.That(records[0].StructureId, Is.EqualTo(StructureId.None));
            Assert.That(records[0].Tier, Is.EqualTo(4));
            Assert.That(records[0].State, Is.EqualTo(StructureState.Site));
            Assert.That(records[0].Progress, Is.Zero);
            Assert.That(records[0].ReservedMaterials, Is.SameAs(Array.Empty<ItemCost>()));
        }

        [TestCase(OpeningKind.Door, 1)]
        [TestCase(OpeningKind.WallSegment, 4)]
        public void RoundTrip_FortificationPreservesBoundaryValuesAndNormalizesHouseKey(OpeningKind kind, int tier)
        {
            var tile = NewTile();
            tile.Fortifications.Add(new FortificationRecord
            {
                HouseKey = null, OpeningKind = kind, Tier = (byte)tier, StructureId = StructureId.None
            });

            var link = Load(tile).Fortifications[0];
            Assert.That(link.HouseKey, Is.EqualTo(string.Empty));
            Assert.That(link.OpeningKind, Is.EqualTo(kind));
            Assert.That(link.Tier, Is.EqualTo(tier));
            Assert.That(link.StructureId, Is.EqualTo(StructureId.None));
        }

        [Test]
        public void Load_NullDefIdWasSavedAsEmptyAndIsRejected()
        {
            var tile = NewTile();
            tile.Structures.Add(new StructureRecord { DefId = null, Tier = 1 });
            AssertRejected(Save(tile), StructureContext + " is missing its defId.");
        }

        [TestCase(0)]
        [TestCase(5)]
        public void Load_StructureTierOutsideBounds_ReportsTier(int tier)
        {
            var tile = NewTile();
            tile.Structures.Add(new StructureRecord { DefId = "gate", Tier = (byte)tier });
            AssertRejected(Save(tile), StructureContext + " has tier " + tier + "; expected 1..4.");
        }

        [TestCase(0)]
        [TestCase(5)]
        public void Load_FortificationTierOutsideBounds_ReportsTier(int tier)
        {
            var tile = NewTile();
            tile.Fortifications.Add(new FortificationRecord { Tier = (byte)tier });
            AssertRejected(Save(tile), FortificationContext + " has tier " + tier + "; expected 1..4.");
        }

        [Test]
        public void Load_UnknownStructureState_ReportsInvalidPersistedState()
        {
            var tile = NewTile();
            tile.Structures.Add(new StructureRecord { DefId = "gate", Tier = 1, State = (StructureState)255 });
            AssertRejected(Save(tile), StructureContext + " has an invalid persisted state.");
        }

        [TestCase(-1f)]
        [TestCase(2f)]
        public void Load_ProgressOutsideBounds_ReportsProgress(float progress)
        {
            var tile = NewTile();
            tile.Structures.Add(new StructureRecord { DefId = "gate", Tier = 1, Progress = progress });
            AssertRejected(Save(tile), StructureContext + " has progress " + progress + "; expected 0..1.");
        }

        [Test]
        public void Load_UnknownOpeningKind_ReportsInvalidOpening()
        {
            var tile = NewTile();
            tile.Fortifications.Add(new FortificationRecord { Tier = 1, OpeningKind = (OpeningKind)255 });
            AssertRejected(Save(tile), FortificationContext + " has an invalid opening kind.");
        }

        [Test]
        public void Load_PresentBaseIdOfZero_ReportsInvalidClaim()
        {
            var tile = NewTile();
            tile.Structures.Add(new StructureRecord { DefId = "gate", Tier = 1, BaseId = BaseId.None });
            AssertRejected(Save(tile), StructureContext + " has an invalid base id.");
        }

        [Test]
        public void RoundTrip_MaximumMaterialCount_PreservesEntriesAndNormalizesNullItemId()
        {
            var costs = new ItemCost[StructureTuning.MaxRecordsPerTile];
            costs[0] = new ItemCost(null, 2);
            costs[costs.Length - 1] = new ItemCost("nail", 9);
            var tile = NewTile();
            tile.Structures.Add(new StructureRecord { DefId = "gate", Tier = 1, ReservedMaterials = costs });

            var loaded = Load(tile).Structures[0].ReservedMaterials;
            Assert.That(loaded.Length, Is.EqualTo(costs.Length));
            Assert.That(loaded[0], Is.EqualTo(new ItemCost(string.Empty, 2)));
            Assert.That(loaded[loaded.Length - 1], Is.EqualTo(new ItemCost("nail", 9)));
        }

        [Test]
        public void Load_ExcessMaterialCount_IdentifiesStructureAndLimit()
        {
            int count = StructureTuning.MaxRecordsPerTile + 1;
            var tile = NewTile();
            tile.Structures.Add(new StructureRecord { DefId = "gate", Tier = 1, ReservedMaterials = new ItemCost[count] });
            AssertRejected(Save(tile), CountError(StructureContext + " material", count));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Load_NegativeRecordCount_IdentifiesWhichListIsCorrupt(bool structure)
        {
            var bytes = TilePayload(writer =>
            {
                if (!structure) writer.Write(0); // No structures before the fortification list.
                writer.Write(-1);
            });
            AssertRejected(bytes, CountError(structure ? "structure" : "fortification", -1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Load_NegativeStructureId_IdentifiesTheCorruptRecord(bool structure)
        {
            var bytes = TilePayload(writer =>
            {
                if (structure)
                {
                    writer.Write(1); // One structure, starting with its id.
                }
                else
                {
                    writer.Write(0); // No structures.
                    writer.Write(1); // One fortification.
                    writer.Write("house");
                    writer.Write((byte)OpeningKind.Window);
                    writer.Write(3); // Opening index.
                }
                writer.Write(-1L);
            });
            AssertRejected(bytes, (structure ? StructureContext : FortificationContext) + " has a negative structure id.");
        }

        private static string CountError(string kind, int count) =>
            kind + " count " + count + " is outside 0.." + StructureTuning.MaxRecordsPerTile + ".";

        private static StructureTileRecord NewTile() => new StructureTileRecord(-3, 8, 42);

        private static byte[] Save(StructureTileRecord tile)
        {
            var store = new StructureTileStore();
            store.Add(tile);
            return store.Serialize();
        }

        private static StructureTileRecord Load(StructureTileRecord tile) =>
            StructureTileStore.Deserialize(Save(tile)).GetTiles()[0];

        private static void AssertRejected(byte[] bytes, string expectedMessage) =>
            Assert.That(() => StructureTileStore.Deserialize(bytes),
                Throws.TypeOf<InvalidDataException>().With.Message.EqualTo(expectedMessage));

        private static byte[] TilePayload(Action<BinaryWriter> writeRecords)
        {
            var tile = NewTile();
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            writer.Write(StructureTileStore.StoreMagic);
            writer.Write(StructureTileRecord.CurrentFormatVersion);
            writer.Write(1);
            writer.Write(tile.TileX);
            writer.Write(tile.TileZ);
            writer.Write(tile.WorldSeed);
            writer.Write(tile.FormatVersion);
            writeRecords(writer);
            writer.Flush();
            return bytes.ToArray();
        }

        [Test]
        public void Load_NaNProgress_ThrowsInvalidDataException()
        {
            var tile = NewTile();
            tile.Structures.Add(new StructureRecord { DefId = "gate", Tier = 1, Progress = float.NaN });
            var bytes = Save(tile);
            Assert.That(() => StructureTileStore.Deserialize(bytes), Throws.TypeOf<InvalidDataException>());
        }
    }
}
