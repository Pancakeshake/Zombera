// Binary reader/writer for one structure tile (PLAN §8.1-§8.3). No System.Text.Json.
using System;
using System.Collections.Generic;
using System.IO;

namespace Zombera.Building
{
    /// <summary>
    /// Deterministic binary codec for a tile's record lists. Every primitive is written with
    /// <see cref="BinaryWriter"/> so serialize -> deserialize -> serialize is byte-identical.
    /// </summary>
    internal static class StructureRecordCodec
    {
        internal static void WriteTile(BinaryWriter writer, StructureTileRecord tile)
        {
            writer.Write(tile.TileX);
            writer.Write(tile.TileZ);
            writer.Write(tile.WorldSeed);
            writer.Write(tile.FormatVersion);

            // Ghosts are unbuilt placements (nothing reserved) and are never persisted;
            // ReadStructure rejects their state byte, so one would make the whole store unreadable.
            writer.Write(CountPersisted(tile.Structures));
            for (var i = 0; i < tile.Structures.Count; i++)
            {
                if (!IsGhost(tile.Structures[i])) WriteStructure(writer, tile.Structures[i]);
            }

            writer.Write(tile.Fortifications.Count);
            for (var i = 0; i < tile.Fortifications.Count; i++)
            {
                WriteFortification(writer, tile.Fortifications[i]);
            }
        }

        internal static StructureTileRecord ReadTile(BinaryReader reader)
        {
            var tileX = reader.ReadInt32();
            var tileZ = reader.ReadInt32();
            var worldSeed = reader.ReadInt32();
            var formatVersion = reader.ReadInt32();
            if (formatVersion != StructureTileRecord.CurrentFormatVersion)
            {
                throw new InvalidDataException(
                    "Unsupported structure tile format version " + formatVersion + " at tile (" + tileX + ", " + tileZ +
                    "); expected " + StructureTileRecord.CurrentFormatVersion + ".");
            }

            var structures = ReadStructures(reader, tileX, tileZ);
            var fortifications = ReadFortifications(reader, tileX, tileZ);
            return new StructureTileRecord(tileX, tileZ, worldSeed, formatVersion, structures, fortifications);
        }

        private static List<StructureRecord> ReadStructures(BinaryReader reader, int tileX, int tileZ)
        {
            var count = ReadCount(reader, "structure");
            var list = new List<StructureRecord>(count);
            for (var i = 0; i < count; i++)
            {
                list.Add(ReadStructure(reader, tileX, tileZ, i));
            }

            return list;
        }

        private static List<FortificationRecord> ReadFortifications(BinaryReader reader, int tileX, int tileZ)
        {
            var count = ReadCount(reader, "fortification");
            var list = new List<FortificationRecord>(count);
            for (var i = 0; i < count; i++)
            {
                list.Add(ReadFortification(reader, tileX, tileZ, i));
            }

            return list;
        }

        private static bool IsGhost(StructureRecord record) => record != null && record.State == StructureState.Ghost;

        private static int CountPersisted(List<StructureRecord> structures)
        {
            var count = 0;
            for (var i = 0; i < structures.Count; i++)
            {
                if (!IsGhost(structures[i])) count++;
            }

            return count;
        }

        private static void WriteStructure(BinaryWriter writer, StructureRecord record)
        {
            if (record == null)
            {
                throw new InvalidDataException("Structure tile contains a null structure record.");
            }

            writer.Write(record.StructureId.Value);
            writer.Write(record.DefId ?? string.Empty);
            writer.Write(record.Tier);
            writer.Write(record.LocalPos.X);
            writer.Write(record.LocalPos.Y);
            writer.Write(record.LocalPos.Z);
            writer.Write(record.YawDeg);
            writer.Write(record.Hp);
            writer.Write((byte)record.State);
            writer.Write(record.Progress);
            writer.Write(record.Consumed);
            WriteCosts(writer, record.ReservedMaterials);
            WriteNullableString(writer, record.ContainerId);
            WriteNullableString(writer, record.StationId);
            WriteNullableBaseId(writer, record.BaseId);
            writer.Write(record.Opened);
        }

        private static StructureRecord ReadStructure(BinaryReader reader, int tileX, int tileZ, int index)
        {
            var context = Context("structure", tileX, tileZ, index);
            var structureId = reader.ReadInt64();
            if (structureId < 0L)
            {
                throw new InvalidDataException(context + " has a negative structure id.");
            }

            var defId = reader.ReadString();
            if (string.IsNullOrEmpty(defId))
            {
                throw new InvalidDataException(context + " is missing its defId.");
            }

            var tier = reader.ReadByte();
            if (tier < 1 || tier > 4)
            {
                throw new InvalidDataException(context + " has tier " + tier + "; expected 1..4.");
            }

            var posX = reader.ReadSingle();
            var posY = reader.ReadSingle();
            var posZ = reader.ReadSingle();
            var yawDeg = reader.ReadSingle();
            var hp = reader.ReadSingle();
            var state = (StructureState)reader.ReadByte();
            if (state < StructureState.Site || state > StructureState.Broken)
            {
                throw new InvalidDataException(context + " has an invalid persisted state.");
            }

            var progress = reader.ReadSingle();
            if (!(progress >= 0f && progress <= 1f)) // also rejects NaN
            {
                throw new InvalidDataException(context + " has progress " + progress + "; expected 0..1.");
            }

            var consumed = reader.ReadBoolean();
            var reservedMaterials = ReadCosts(reader, context);
            var containerId = ReadNullableString(reader);
            var stationId = ReadNullableString(reader);
            var baseId = ReadNullableBaseId(reader, context);
            var opened = reader.ReadBoolean();

            return new StructureRecord(
                new StructureId(structureId),
                defId,
                tier,
                new Vec3(posX, posY, posZ),
                yawDeg,
                hp,
                state,
                progress,
                consumed,
                reservedMaterials,
                containerId,
                stationId,
                baseId,
                opened);
        }

        private static void WriteFortification(BinaryWriter writer, FortificationRecord record)
        {
            if (record == null)
            {
                throw new InvalidDataException("Structure tile contains a null fortification record.");
            }

            writer.Write(record.HouseKey ?? string.Empty);
            writer.Write((byte)record.OpeningKind);
            writer.Write(record.Index);
            writer.Write(record.StructureId.Value);
            writer.Write(record.Tier);
            writer.Write(record.Hp);
        }

        private static FortificationRecord ReadFortification(BinaryReader reader, int tileX, int tileZ, int index)
        {
            var context = Context("fortification", tileX, tileZ, index);
            var houseKey = reader.ReadString();
            var openingKind = (OpeningKind)reader.ReadByte();
            if (openingKind < OpeningKind.Door || openingKind > OpeningKind.WallSegment)
            {
                throw new InvalidDataException(context + " has an invalid opening kind.");
            }

            var linkIndex = reader.ReadInt32();
            var structureId = reader.ReadInt64();
            if (structureId < 0L)
            {
                throw new InvalidDataException(context + " has a negative structure id.");
            }

            var tier = reader.ReadByte();
            if (tier < 1 || tier > 4)
            {
                throw new InvalidDataException(context + " has tier " + tier + "; expected 1..4.");
            }

            var hp = reader.ReadSingle();
            return new FortificationRecord(
                houseKey,
                openingKind,
                linkIndex,
                new StructureId(structureId),
                tier,
                hp);
        }

        private static void WriteCosts(BinaryWriter writer, ItemCost[] costs)
        {
            var count = costs == null ? 0 : costs.Length;
            writer.Write(count);
            for (var i = 0; i < count; i++)
            {
                writer.Write(costs[i].ItemId ?? string.Empty);
                writer.Write(costs[i].Count);
            }
        }

        private static ItemCost[] ReadCosts(BinaryReader reader, string context)
        {
            var count = ReadCount(reader, context + " material");
            if (count == 0)
            {
                return Array.Empty<ItemCost>();
            }

            var costs = new ItemCost[count];
            for (var i = 0; i < count; i++)
            {
                var itemId = reader.ReadString();
                var itemCount = reader.ReadInt32();
                costs[i] = new ItemCost(itemId, itemCount);
            }

            return costs;
        }

        private static void WriteNullableString(BinaryWriter writer, string value)
        {
            writer.Write(value != null);
            if (value != null)
            {
                writer.Write(value);
            }
        }

        private static string ReadNullableString(BinaryReader reader) =>
            reader.ReadBoolean() ? reader.ReadString() : null;

        private static void WriteNullableBaseId(BinaryWriter writer, BaseId? baseId)
        {
            writer.Write(baseId.HasValue);
            if (baseId.HasValue)
            {
                writer.Write(baseId.Value.Value);
            }
        }

        private static BaseId? ReadNullableBaseId(BinaryReader reader, string context)
        {
            if (!reader.ReadBoolean())
            {
                return null;
            }

            var value = reader.ReadInt64();
            if (value <= 0L)
            {
                throw new InvalidDataException(context + " has an invalid base id.");
            }

            return new BaseId(value);
        }

        private static int ReadCount(BinaryReader reader, string context)
        {
            var count = reader.ReadInt32();
            if (count < 0 || count > StructureTuning.MaxRecordsPerTile)
            {
                throw new InvalidDataException(context + " count " + count + " is outside 0.." + StructureTuning.MaxRecordsPerTile + ".");
            }

            return count;
        }

        private static string Context(string kind, int tileX, int tileZ, int index) =>
            "Structure tile (" + tileX + ", " + tileZ + ") " + kind + " #" + index;
    }
}
