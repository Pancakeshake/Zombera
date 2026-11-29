// Seeded fuzz of the player-structure store codec (StructureTileStore + StructureRecordCodec):
// lossless round trip, and corrupt payloads that must throw InvalidDataException or load valid tiles.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.SaveFuzz
{
    [TestFixture]
    public sealed class StructureSaveFuzzTests
    {
        [Test]
        public void RandomStores_RoundTripFieldForField()
        {
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var store = RandomStore(new Random(seed));
                var bytes = store.Serialize();
                var loaded = StructureTileStore.Deserialize(bytes);

                Assert.AreEqual(Describe(store), Describe(loaded), "seed " + seed);
                Assert.AreEqual(bytes, loaded.Serialize(), "re-encode differs, seed " + seed);
            }
        }

        [Test]
        public void GhostStructure_IsSkippedOnSave_AndBuiltStructuresStillLoad()
        {
            var rng = new Random(11);
            var ghost = RandomStructure(rng);
            ghost.State = StructureState.Ghost;
            var built = RandomStructure(rng);
            built.State = StructureState.Complete;
            var tile = new StructureTileRecord(2, -3, 99);
            tile.Structures.Add(ghost);
            tile.Structures.Add(built);
            var store = new StructureTileStore();
            store.Add(tile);

            var loaded = StructureTileStore.Deserialize(store.Serialize());

            Assert.IsTrue(loaded.TryGet(2, -3, out var loadedTile));
            Assert.AreEqual(1, loadedTile.Structures.Count);
            Assert.AreEqual(built.StructureId.Value, loadedTile.Structures[0].StructureId.Value);
            Assert.AreEqual(StructureState.Complete, loadedTile.Structures[0].State);
        }

        [Test]
        public void CorruptPayloads_FailCleanlyOrLoadValidTiles()
        {
            var failures = new List<string>();
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var rng = new Random(seed);
                var bytes = RandomStore(rng).Serialize();
                Check(failures, seed, "truncate", FuzzMutations.Truncate(bytes, rng));
                Check(failures, seed, "flip", FuzzMutations.FlipByte(bytes, rng));
                Check(failures, seed, "garbage", FuzzMutations.Garbage(rng));
                Check(failures, seed, "old-version", WithVersion(bytes, StructureTileRecord.CurrentFormatVersion - 1));
            }

            Assert.IsEmpty(failures, string.Join("\n", failures.GetRange(0, Math.Min(10, failures.Count))));
        }

        private static void Check(List<string> failures, int seed, string mutation, byte[] bytes)
        {
            var label = mutation + " seed " + seed;
            try
            {
                var problem = FirstInvalid(StructureTileStore.Deserialize(bytes));
                if (problem != null) failures.Add(label + ": loaded an unusable record, " + problem);
            }
            catch (InvalidDataException)
            {
                // Clean rejection: PlayerStructureSaveProvider logs it and keeps the old cache.
            }
            catch (Exception exception)
            {
                failures.Add(label + ": " + exception.GetType().Name + " " + exception.Message);
            }
        }

        private static string FirstInvalid(StructureTileStore store)
        {
            foreach (var tile in store.GetTiles())
            {
                foreach (var s in tile.Structures)
                {
                    if (!FuzzMutations.IsFinite(s.LocalPos.X) || !FuzzMutations.IsFinite(s.LocalPos.Y) || !FuzzMutations.IsFinite(s.LocalPos.Z))
                        return "non-finite structure position";
                    if (!FuzzMutations.IsFinite(s.YawDeg) || !FuzzMutations.IsFinite(s.Hp)) return "non-finite structure yaw/hp";
                }

                foreach (var f in tile.Fortifications)
                    if (!FuzzMutations.IsFinite(f.Hp)) return "non-finite fortification hp";
            }

            return null;
        }

        // Header is magic (int32) then version (int32); the tiles repeat the version, so this is the store-level one.
        private static byte[] WithVersion(byte[] bytes, int version)
        {
            var copy = (byte[])bytes.Clone();
            BitConverter.GetBytes(version).CopyTo(copy, 4);
            return copy;
        }

        private static StructureTileStore RandomStore(Random rng)
        {
            var store = new StructureTileStore();
            var worldSeed = rng.Next();
            var tileCount = rng.Next(0, 6);
            for (var i = 0; i < tileCount; i++)
            {
                var tile = new StructureTileRecord(i * 3 - 7, rng.Next(-50, 50), worldSeed);
                var structures = rng.Next(0, 6);
                for (var s = 0; s < structures; s++) tile.Structures.Add(RandomStructure(rng));
                var fortifications = rng.Next(0, 5);
                for (var f = 0; f < fortifications; f++) tile.Fortifications.Add(RandomFortification(rng, f));
                store.Add(tile);
            }

            return store;
        }

        private static StructureRecord RandomStructure(Random rng)
        {
            var costs = new ItemCost[rng.Next(0, 4)];
            for (var i = 0; i < costs.Length; i++) costs[i] = new ItemCost("item_" + rng.Next(50), rng.Next(1, 40));
            var defId = FuzzMutations.Text(rng, allowNull: false);
            return new StructureRecord(
                new StructureId(rng.Next(0, 1 << 30) * 3L),
                defId.Length == 0 ? "wall" : defId,
                (byte)rng.Next(1, 5),
                new Vec3(FuzzMutations.Float(rng, 64f), FuzzMutations.Float(rng, 20f), FuzzMutations.Float(rng, 64f)),
                FuzzMutations.Float(rng, 180f),
                (float)(rng.NextDouble() * 500.0),
                (StructureState)rng.Next(-1, 4),
                (float)rng.NextDouble(),
                rng.Next(2) == 0,
                costs,
                FuzzMutations.Text(rng, allowNull: true),
                FuzzMutations.Text(rng, allowNull: true),
                rng.Next(2) == 0 ? (BaseId?)null : new BaseId(rng.Next(1, int.MaxValue)),
                rng.Next(2) == 0);
        }

        private static FortificationRecord RandomFortification(Random rng, int index) =>
            new FortificationRecord(
                FuzzMutations.Text(rng, allowNull: false),
                (OpeningKind)rng.Next(0, 3),
                index,
                new StructureId(rng.Next(0, 100000)),
                (byte)rng.Next(1, 5),
                (float)(rng.NextDouble() * 300.0));

        private static string Describe(StructureTileStore store)
        {
            var b = new StringBuilder();
            foreach (var tile in store.GetTiles())
            {
                b.Append("tile ").Append(tile.TileX).Append(',').Append(tile.TileZ).Append(' ').Append(tile.WorldSeed).Append(' ').Append(tile.FormatVersion).Append('\n');
                foreach (var s in tile.Structures)
                {
                    // Ghosts are unbuilt placements and are never persisted.
                    if (s.State != StructureState.Ghost) AppendStructure(b, s);
                }
                foreach (var f in tile.Fortifications)
                    b.Append(" f ").Append(f.HouseKey).Append('|').Append(f.OpeningKind).Append('|').Append(f.Index).Append('|')
                        .Append(f.StructureId.Value).Append('|').Append(f.Tier).Append('|').Append(R(f.Hp)).Append('\n');
            }

            return b.ToString();
        }

        private static void AppendStructure(StringBuilder b, StructureRecord s)
        {
            b.Append(" s ").Append(s.StructureId.Value).Append('|').Append(s.DefId).Append('|').Append(s.Tier).Append('|')
                .Append(R(s.LocalPos.X)).Append(',').Append(R(s.LocalPos.Y)).Append(',').Append(R(s.LocalPos.Z)).Append('|')
                .Append(R(s.YawDeg)).Append('|').Append(R(s.Hp)).Append('|').Append(s.State).Append('|').Append(R(s.Progress)).Append('|')
                .Append(s.Consumed).Append('|').Append(s.ContainerId ?? "<null>").Append('|').Append(s.StationId ?? "<null>").Append('|')
                .Append(s.BaseId.HasValue ? s.BaseId.Value.Value.ToString(CultureInfo.InvariantCulture) : "<null>").Append('|').Append(s.Opened);
            foreach (var cost in s.ReservedMaterials) b.Append('|').Append(cost.ItemId).Append('x').Append(cost.Count);
            b.Append('\n');
        }

        private static string R(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}
