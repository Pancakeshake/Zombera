// PopulationSavePayload.cs
// Scope: the one string the save system stores for the population layer. It packs the world clock, the seed
// and one PopulationDeltaCodec document per city, so load can regenerate every city from seed and apply the
// deltas. Floats travel as raw bits, like the per-city codec, so the round-trip is bit-for-bit.
//
// Unity-free on purpose: the EditMode tests and popsim2d link this file unchanged.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.World.Population
{
    /// <summary>One city's delta document, keyed by the settlement id used at generation time.</summary>
    public struct PopulationCityDelta
    {
        public string CityId;
        public string DeltaJson;
    }

    /// <summary>Decoded contents of a saved population payload.</summary>
    public sealed class PopulationSavePayloadData
    {
        public long Seed;
        public float WorldTime;
        public List<PopulationCityDelta> Cities = new();
    }

    public static class PopulationSavePayload
    {
        public const int Version = 1;

        public static string Save(long seed, float worldTime, IReadOnlyList<PopulationCityDelta> cities)
        {
            var builder = new StringBuilder(8192);
            builder.Append("{\"version\":").Append(Version.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"seed\":").Append(seed.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"worldTimeBits\":")
                .Append(BitConverter.SingleToInt32Bits(worldTime).ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"cities\":[");
            if (cities != null)
            {
                for (var i = 0; i < cities.Count; i++)
                {
                    if (i > 0) builder.Append(',');
                    builder.Append("{\"id\":");
                    AppendString(builder, cities[i].CityId);
                    builder.Append(",\"delta\":");
                    AppendString(builder, cities[i].DeltaJson);
                    builder.Append('}');
                }
            }

            builder.Append("]}");
            return builder.ToString();
        }

        public static bool TryLoad(string payload, out PopulationSavePayloadData data)
        {
            data = null;
            if (string.IsNullOrEmpty(payload)) return false;
            try
            {
                // Other versions are refused, never guessed (same contract as the structure and fire codecs).
                if (ReadRootNumber(payload, "version") != Version) return false;
                var seed = ReadRootNumber(payload, "seed");
                if (seed < 0) return false;
                var timeBits = (int)ReadRootNumber(payload, "worldTimeBits");
                var result = new PopulationSavePayloadData
                {
                    Seed = seed,
                    WorldTime = BitConverter.Int32BitsToSingle(timeBits)
                };
                ReadCities(payload, result.Cities);
                data = result;
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static void ReadCities(string payload, List<PopulationCityDelta> cities)
        {
            var cursor = payload.IndexOf("\"cities\":[", StringComparison.Ordinal);
            if (cursor < 0) return;
            cursor += "\"cities\":[".Length;
            while (cursor < payload.Length)
            {
                cursor = SkipWhitespace(payload, cursor);
                if (cursor >= payload.Length || payload[cursor] == ']') return;
                if (payload[cursor] != '{')
                {
                    cursor++;
                    continue;
                }

                cursor = ReadCity(payload, cursor + 1, cities);
            }
        }

        private static int ReadCity(string payload, int cursor, List<PopulationCityDelta> cities)
        {
            string id = null;
            string delta = null;
            while (cursor < payload.Length)
            {
                cursor = SkipWhitespace(payload, cursor);
                if (cursor >= payload.Length || payload[cursor] == '}') break;
                if (payload[cursor] == ',')
                {
                    cursor++;
                    continue;
                }

                // ReadString does not advance on a non-quote, so a corrupt key (or a non-string value) would spin forever.
                if (payload[cursor] != '"')
                {
                    cursor++;
                    continue;
                }

                var name = ReadString(payload, ref cursor);
                cursor = SkipWhitespace(payload, cursor);
                if (cursor < payload.Length && payload[cursor] == ':') cursor++;
                cursor = SkipWhitespace(payload, cursor);
                var value = ReadString(payload, ref cursor);
                if (name == "id") id = value;
                else if (name == "delta") delta = value;
            }

            if (cursor < payload.Length && payload[cursor] == '}') cursor++;
            if (id != null && delta != null)
                cities.Add(new PopulationCityDelta { CityId = id, DeltaJson = delta });
            return cursor;
        }

        /// <summary>Reads a root-level integer by key; returns -1 when absent or malformed.</summary>
        private static long ReadRootNumber(string payload, string key)
        {
            var marker = "\"" + key + "\":";
            var at = payload.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return -1;
            at += marker.Length;
            var negative = false;
            if (at < payload.Length && payload[at] == '-')
            {
                negative = true;
                at++;
            }

            long value = 0;
            var digits = 0;
            while (at < payload.Length && payload[at] >= '0' && payload[at] <= '9')
            {
                value = value * 10 + (payload[at] - '0');
                at++;
                digits++;
            }

            if (digits == 0) return -1;
            return negative ? -value : value;
        }

        private static void AppendString(StringBuilder builder, string value)
        {
            if (value == null)
            {
                builder.Append("null");
                return;
            }

            builder.Append('"');
            for (var i = 0; i < value.Length; i++)
            {
                var character = value[i];
                switch (character)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\b':
                        builder.Append("\\b");
                        break;
                    case '\f':
                        builder.Append("\\f");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (character < 0x20 || character > 0x7E) AppendEscaped(builder, character);
                        else builder.Append(character);
                        break;
                }
            }

            builder.Append('"');
        }

        private static void AppendEscaped(StringBuilder builder, char character)
        {
            builder.Append("\\u").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
        }

        private static string ReadString(string payload, ref int cursor)
        {
            if (cursor >= payload.Length || payload[cursor] != '"') return string.Empty;
            cursor++;
            var builder = new StringBuilder(64);
            while (cursor < payload.Length)
            {
                var character = payload[cursor++];
                if (character == '"') break;
                if (character != '\\')
                {
                    builder.Append(character);
                    continue;
                }

                if (cursor >= payload.Length) break;
                var escaped = payload[cursor++];
                switch (escaped)
                {
                    case '"': builder.Append('"'); break;
                    case '\\': builder.Append('\\'); break;
                    case '/': builder.Append('/'); break;
                    case 'b': builder.Append('\b'); break;
                    case 'f': builder.Append('\f'); break;
                    case 'n': builder.Append('\n'); break;
                    case 'r': builder.Append('\r'); break;
                    case 't': builder.Append('\t'); break;
                    case 'u':
                        builder.Append(ReadUnicode(payload, ref cursor));
                        break;
                    default:
                        builder.Append(escaped);
                        break;
                }
            }

            return builder.ToString();
        }

        private static char ReadUnicode(string payload, ref int cursor)
        {
            if (cursor + 4 > payload.Length) throw new FormatException("truncated unicode escape");
            var value = 0;
            for (var i = 0; i < 4; i++)
            {
                var digit = HexValue(payload[cursor + i]);
                if (digit < 0) throw new FormatException("bad unicode escape");
                value = value * 16 + digit;
            }

            cursor += 4;
            return (char)value;
        }

        private static int HexValue(char character)
        {
            if (character >= '0' && character <= '9') return character - '0';
            if (character >= 'a' && character <= 'f') return character - 'a' + 10;
            if (character >= 'A' && character <= 'F') return character - 'A' + 10;
            return -1;
        }

        private static int SkipWhitespace(string payload, int cursor)
        {
            while (cursor < payload.Length)
            {
                var character = payload[cursor];
                if (character != ' ' && character != '\t' && character != '\r' && character != '\n') break;
                cursor++;
            }

            return cursor;
        }
    }
}
