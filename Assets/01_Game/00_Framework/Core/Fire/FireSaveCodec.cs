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
        public const byte Version = 1;

        private const int NullStringLength = -1;

        public static string Encode(IReadOnlyList<FireSaveRecord> records)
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

            writer.Flush();
            return Convert.ToBase64String(memory.ToArray());
        }

        /// <summary>Null or empty input yields an empty list. Unknown versions throw FormatException.</summary>
        public static List<FireSaveRecord> Decode(string encoded)
        {
            if (string.IsNullOrEmpty(encoded)) return new List<FireSaveRecord>();

            var payload = Convert.FromBase64String(encoded);
            using var memory = new MemoryStream(payload, false);
            using var reader = new BinaryReader(memory, Encoding.UTF8);

            try
            {
                return ReadAll(reader);
            }
            catch (EndOfStreamException error)
            {
                throw new FormatException("Fire save payload ended unexpectedly.", error);
            }
        }

        private static List<FireSaveRecord> ReadAll(BinaryReader reader)
        {
            var version = reader.ReadByte();
            if (version != Version)
            {
                throw new FormatException("Unsupported fire save version " + version + ".");
            }

            var count = reader.ReadInt32();
            if (count < 0) throw new FormatException("Fire save record count is negative.");

            var records = new List<FireSaveRecord>(count);
            for (var i = 0; i < count; i++)
            {
                records.Add(ReadRecord(reader));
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
            return new FireSaveRecord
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

            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();

            return Encoding.UTF8.GetString(bytes);
        }
    }
}
