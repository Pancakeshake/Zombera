// Scope: F0 fire core - versioned binary/base64 save codec for fire records.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Zombera.Fire
{
    /// <summary>
    /// Binary payload, version byte first, then a record count. Strings are UTF-8 with a signed
    /// length prefix so -1 can carry null. The whole payload is base64 for the save file.
    /// </summary>
    public static class FireSaveCodec
    {
        // v2 appends the spread state (seed int + last step long) after the records; v1 still loads.
        public const byte Version = 2;

        private const int NullStringLength = -1;

        // Kind + two null string lengths + XYZ + end hour + remaining seconds + phase.
        private const int MinRecordBytes = 1 + 4 + 4 + 12 + 8 + 4 + 1;

        public static string Encode(IReadOnlyList<FireSaveRecord> records)
        {
            return Encode(records, default);
        }

        public static string Encode(IReadOnlyList<FireSaveRecord> records, in FireSpreadState spread)
        {
            using var memory = new MemoryStream();
            using var writer = new BinaryWriter(memory, Encoding.UTF8);

            writer.Write(Version);
            var count = records?.Count ?? 0;
            writer.Write(count);
            for (var i = 0; i < count; i++)
            {
                WriteRecord(writer, records[i]);
            }

            writer.Write(spread.Seed);
            writer.Write(spread.LastStep);
            writer.Flush();
            return Convert.ToBase64String(memory.ToArray());
        }

        /// <summary>Null or empty input yields an empty list. Unknown versions throw FormatException.</summary>
        public static List<FireSaveRecord> Decode(string encoded)
        {
            return Decode(encoded, out _);
        }

        /// <summary>Also returns the spread state; v1 payloads and empty input give the default state.</summary>
        public static List<FireSaveRecord> Decode(string encoded, out FireSpreadState spread)
        {
            spread = default;
            if (string.IsNullOrEmpty(encoded)) return new List<FireSaveRecord>();

            var payload = Convert.FromBase64String(encoded);
            using var memory = new MemoryStream(payload, false);
            using var reader = new BinaryReader(memory, Encoding.UTF8);

            try
            {
                return ReadAll(reader, out spread);
            }
            catch (EndOfStreamException error)
            {
                throw new FormatException("Fire save payload ended unexpectedly.", error);
            }
        }

        private static List<FireSaveRecord> ReadAll(BinaryReader reader, out FireSpreadState spread)
        {
            spread = default;
            var version = reader.ReadByte();
            if (version != 1 && version != Version)
            {
                throw new FormatException("Unsupported fire save version " + version + ".");
            }

            var count = reader.ReadInt32();
            if (count < 0) throw new FormatException("Fire save record count is negative.");
            // A corrupt count must not size the list, or one bad int asks for gigabytes.
            if (count > RemainingBytes(reader) / MinRecordBytes) throw new FormatException("Fire save record count exceeds the payload.");

            var records = new List<FireSaveRecord>(count);
            for (var i = 0; i < count; i++)
            {
                records.Add(ReadRecord(reader));
            }

            if (version >= 2)
            {
                spread.Seed = reader.ReadInt32();
                spread.LastStep = reader.ReadInt64();
            }

            return records;
        }

        private static void WriteRecord(BinaryWriter writer, in FireSaveRecord record)
        {
            writer.Write((byte)record.Kind);
            WriteNullableString(writer, record.StructureId);
            WriteNullableString(writer, record.DefKey);
            writer.Write(record.X);
            writer.Write(record.Y);
            writer.Write(record.Z);
            writer.Write(record.BurnEndGameHour);
            writer.Write(record.RemainingSeconds);
            writer.Write((byte)record.Phase);
        }

        private static FireSaveRecord ReadRecord(BinaryReader reader)
        {
            var record = new FireSaveRecord
            {
                Kind = (FireSaveKind)reader.ReadByte(),
                StructureId = ReadNullableString(reader),
                DefKey = ReadNullableString(reader),
                X = reader.ReadSingle(),
                Y = reader.ReadSingle(),
                Z = reader.ReadSingle(),
                BurnEndGameHour = reader.ReadDouble(),
                RemainingSeconds = reader.ReadSingle(),
                Phase = (FirePhase)reader.ReadByte(),
            };

            // A flipped kind or phase byte would otherwise load a fire no system can tick or save again.
            if (!Enum.IsDefined(typeof(FireSaveKind), record.Kind) || !Enum.IsDefined(typeof(FirePhase), record.Phase))
                throw new FormatException("Fire save record has an unknown kind or phase.");
            return record;
        }

        private static void WriteNullableString(BinaryWriter writer, string value)
        {
            if (value == null)
            {
                writer.Write(NullStringLength);
                return;
            }

            var bytes = Encoding.UTF8.GetBytes(value);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadNullableString(BinaryReader reader)
        {
            var length = reader.ReadInt32();
            if (length < 0) return null;
            if (length > RemainingBytes(reader)) throw new EndOfStreamException();

            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();

            return Encoding.UTF8.GetString(bytes);
        }

        private static long RemainingBytes(BinaryReader reader) => reader.BaseStream.Length - reader.BaseStream.Position;
    }
}
