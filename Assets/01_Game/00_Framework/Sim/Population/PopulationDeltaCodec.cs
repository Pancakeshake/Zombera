// PopulationDeltaCodec.cs
// Scope: save only the records that differ from the freshly generated city, and apply them again on load.
// Floats travel as raw bits so the round-trip is bit-for-bit rather than merely close.
//
// WHY HAND-WRITTEN JSON: Unity's scripting profile does not ship System.Text.Json, and this file must
// compile inside Zombera.World. The writer below emits the same compact camelCase document the offline
// tool produced before the move (same property order, same integer encoding); the reader accepts it. The
// version-2 additions are additive: `genOwned` keeps a late ownership change from moving person indices, and
// a person's `home` / a household's `house` carry an eviction across save -> load. No Unity types are used.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Delta save for a seeded city: regenerate from the seed and the house list, then apply this document.
    ///     Unity-free on purpose.
    /// </summary>
    public static class PopulationDeltaCodec
    {
        public static string Save(PopulationStore current, PopulationStore baseline, long seed, string settlementId,
            IReadOnlyList<int> generationOwned = null)
        {
            var builder = new StringBuilder(4096);
            builder.Append("{\"version\":2,\"seed\":");
            AppendInt(builder, seed);
            builder.Append(",\"settlementId\":");
            AppendJsonString(builder, settlementId);
            builder.Append(",\"genOwned\":[");
            AppendIndices(builder, generationOwned);
            builder.Append("],\"persons\":[");
            AppendPersons(builder, current, baseline);
            builder.Append("],\"households\":[");
            AppendHouseholds(builder, current, baseline);
            builder.Append("]}");
            return builder.ToString();
        }

        /// <summary>
        ///     House indices the saving session generated the city with. A late ownership change must not move the
        ///     person indices a delta is keyed by, so the reloader regenerates with the SAME mask before applying
        ///     the document; empty for a document written before ownership existed.
        /// </summary>
        public static int[] ReadGenerationOwned(string json)
        {
            if (string.IsNullOrEmpty(json)) return Array.Empty<int>();
            var cursor = FindArrayStart(json, "genOwned");
            if (cursor < 0) return Array.Empty<int>();
            var indices = new List<int>();
            while (cursor < json.Length)
            {
                cursor = SkipWhitespace(json, cursor);
                if (cursor >= json.Length || json[cursor] == ']') break;
                if (json[cursor] == ',')
                {
                    cursor++;
                    continue;
                }

                if (json[cursor] < '0' || json[cursor] > '9')
                {
                    cursor++;
                    continue;
                }

                indices.Add(ReadInt(json, ref cursor));
            }

            return indices.ToArray();
        }

        /// <summary>Applies a delta to a freshly generated store. Returns the number of records applied.</summary>
        public static int Load(string json, PopulationStore target)
        {
            if (string.IsNullOrEmpty(json) || target == null) return 0;
            var applied = ApplyPersons(json, target);
            applied += ApplyHouseholds(json, target);
            return applied;
        }

        /// <summary>Bit-for-bit comparison of every record. Returns the number of differing values.</summary>
        public static int Compare(PopulationStore expected, PopulationStore actual, out string firstDifference)
        {
            firstDifference = null;
            var mismatches = 0;
            if (expected.PersonCount != actual.PersonCount)
            {
                firstDifference = "personCount " + expected.PersonCount + " != " + actual.PersonCount;
                return 1;
            }

            for (var i = 0; i < expected.PersonCount; i++)
            {
                if (expected.State[i] != actual.State[i]
                    || expected.CellId[i] != actual.CellId[i]
                    || expected.HouseholdId[i] != actual.HouseholdId[i]
                    || expected.HomeHouseId[i] != actual.HomeHouseId[i]
                    || expected.BodyId[i] != actual.BodyId[i]
                    || expected.WorkHouse[i] != actual.WorkHouse[i]
                    || expected.Flags[i] != actual.Flags[i]
                    || BitConverter.SingleToInt32Bits(expected.RiseAt[i]) !=
                    BitConverter.SingleToInt32Bits(actual.RiseAt[i])
                    || BitConverter.SingleToInt32Bits(expected.X[i]) !=
                    BitConverter.SingleToInt32Bits(actual.X[i])
                    || BitConverter.SingleToInt32Bits(expected.Z[i]) !=
                    BitConverter.SingleToInt32Bits(actual.Z[i]))
                {
                    mismatches++;
                    if (firstDifference == null)
                        firstDifference = "person " + i + " state " + expected.State[i] + "/" + actual.State[i];
                }
            }

            if (expected.HouseholdCount != actual.HouseholdCount)
            {
                if (firstDifference == null)
                    firstDifference = "householdCount " + expected.HouseholdCount + " != " + actual.HouseholdCount;
                return mismatches + 1;
            }

            for (var i = 0; i < expected.HouseholdCount; i++)
            {
                if (expected.SummaryState[i] == actual.SummaryState[i]
                    && expected.HouseholdHouseId[i] == actual.HouseholdHouseId[i]) continue;
                mismatches++;
                if (firstDifference == null) firstDifference = "household " + i + " home differs";
            }

            return mismatches;
        }

        private static bool PersonDiffers(PopulationStore current, PopulationStore baseline, int index)
        {
            return current.State[index] != baseline.State[index]
                   || current.CellId[index] != baseline.CellId[index]
                   || current.HomeHouseId[index] != baseline.HomeHouseId[index]
                   || BitConverter.SingleToInt32Bits(current.RiseAt[index]) !=
                   BitConverter.SingleToInt32Bits(baseline.RiseAt[index])
                   || BitConverter.SingleToInt32Bits(current.X[index]) !=
                   BitConverter.SingleToInt32Bits(baseline.X[index])
                   || BitConverter.SingleToInt32Bits(current.Z[index]) !=
                   BitConverter.SingleToInt32Bits(baseline.Z[index]);
        }

        private static void AppendPersons(StringBuilder builder, PopulationStore current, PopulationStore baseline)
        {
            var limit = Math.Min(current.PersonCount, baseline.PersonCount);
            var first = true;
            for (var i = 0; i < limit; i++)
            {
                if (!PersonDiffers(current, baseline, i)) continue;
                if (!first) builder.Append(',');
                first = false;
                builder.Append("{\"id\":");
                AppendInt(builder, i);
                builder.Append(",\"state\":");
                AppendInt(builder, current.State[i]);
                builder.Append(",\"cell\":");
                AppendInt(builder, current.CellId[i]);
                builder.Append(",\"home\":");
                AppendInt(builder, current.HomeHouseId[i]);
                builder.Append(",\"riseBits\":");
                AppendInt(builder, BitConverter.SingleToInt32Bits(current.RiseAt[i]));
                builder.Append(",\"xBits\":");
                AppendInt(builder, BitConverter.SingleToInt32Bits(current.X[i]));
                builder.Append(",\"zBits\":");
                AppendInt(builder, BitConverter.SingleToInt32Bits(current.Z[i]));
                builder.Append('}');
            }
        }

        private static void AppendHouseholds(StringBuilder builder, PopulationStore current,
            PopulationStore baseline)
        {
            var limit = Math.Min(current.HouseholdCount, baseline.HouseholdCount);
            var first = true;
            for (var i = 0; i < limit; i++)
            {
                if (current.SummaryState[i] == baseline.SummaryState[i]
                    && current.HouseholdHouseId[i] == baseline.HouseholdHouseId[i]) continue;
                if (!first) builder.Append(',');
                first = false;
                builder.Append("{\"id\":");
                AppendInt(builder, i);
                builder.Append(",\"summary\":");
                AppendInt(builder, current.SummaryState[i]);
                builder.Append(",\"house\":");
                AppendInt(builder, current.HouseholdHouseId[i]);
                builder.Append('}');
            }
        }

        private static void AppendIndices(StringBuilder builder, IReadOnlyList<int> values)
        {
            if (values == null) return;
            for (var i = 0; i < values.Count; i++)
            {
                if (i > 0) builder.Append(',');
                AppendInt(builder, values[i]);
            }
        }

        private static void AppendInt(StringBuilder builder, int value)
        {
            builder.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendInt(StringBuilder builder, long value)
        {
            builder.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendJsonString(StringBuilder builder, string value)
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
                        if (character < 0x20 || character > 0x7E || character == '<' || character == '>'
                            || character == '&' || character == '\'')
                            AppendEscaped(builder, character);
                        else
                            builder.Append(character);
                        break;
                }
            }

            builder.Append('"');
        }

        private static void AppendEscaped(StringBuilder builder, char character)
        {
            builder.Append("\\u");
            builder.Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
        }

        private static int ApplyPersons(string json, PopulationStore target)
        {
            var cursor = FindArrayStart(json, "persons");
            if (cursor < 0) return 0;
            var applied = 0;
            while (cursor < json.Length)
            {
                cursor = SkipWhitespace(json, cursor);
                if (cursor >= json.Length || json[cursor] == ']') break;
                if (json[cursor] != '{')
                {
                    cursor++;
                    continue;
                }

                cursor = ReadPersonObject(json, cursor + 1, target, ref applied);
            }

            return applied;
        }

        private static int ReadPersonObject(string json, int cursor, PopulationStore target, ref int applied)
        {
            var id = -1;
            var state = 0;
            var cell = 0;
            var home = 0;
            var riseBits = 0;
            var xBits = 0;
            var zBits = 0;
            var hasId = false;
            var hasHome = false;
            while (cursor < json.Length)
            {
                cursor = SkipWhitespace(json, cursor);
                if (cursor >= json.Length) break;
                if (json[cursor] == '}') break;
                if (json[cursor] == ',')
                {
                    cursor++;
                    continue;
                }

                if (json[cursor] != '"')
                {
                    cursor++;
                    continue;
                }

                var name = ReadName(json, ref cursor);
                cursor = SkipWhitespace(json, cursor);
                if (cursor < json.Length && json[cursor] == ':') cursor++;
                cursor = SkipWhitespace(json, cursor);
                var value = ReadInt(json, ref cursor);
                if (name == "id")
                {
                    id = value;
                    hasId = true;
                }
                else if (name == "state") state = value;
                else if (name == "cell") cell = value;
                else if (name == "home")
                {
                    home = value;
                    hasHome = true;
                }
                else if (name == "riseBits") riseBits = value;
                else if (name == "xBits") xBits = value;
                else if (name == "zBits") zBits = value;
            }

            if (cursor < json.Length && json[cursor] == '}') cursor++;
            if (!hasId || id < 0 || id >= target.PersonCount) return cursor;
            // A corrupt record (undefined state, NaN/Inf bits) keeps the regenerated person instead.
            if (!IsLoadablePerson(state, riseBits, xBits, zBits)) return cursor;
            target.State[id] = state;
            target.CellId[id] = cell;
            if (hasHome) target.HomeHouseId[id] = home;
            target.RiseAt[id] = BitConverter.Int32BitsToSingle(riseBits);
            target.X[id] = BitConverter.Int32BitsToSingle(xBits);
            target.Z[id] = BitConverter.Int32BitsToSingle(zBits);
            applied++;
            return cursor;
        }

        private static bool IsLoadablePerson(int state, int riseBits, int xBits, int zBits) =>
            state >= 0 && state < PopulationStates.Count && IsFiniteBits(riseBits) && IsFiniteBits(xBits) && IsFiniteBits(zBits);

        private static bool IsFiniteBits(int bits) => (bits & 0x7F800000) != 0x7F800000;

        private static int ApplyHouseholds(string json, PopulationStore target)
        {
            var cursor = FindArrayStart(json, "households");
            if (cursor < 0) return 0;
            var applied = 0;
            while (cursor < json.Length)
            {
                cursor = SkipWhitespace(json, cursor);
                if (cursor >= json.Length || json[cursor] == ']') break;
                if (json[cursor] != '{')
                {
                    cursor++;
                    continue;
                }

                cursor = ReadHouseholdObject(json, cursor + 1, target, ref applied);
            }

            return applied;
        }

        private static int ReadHouseholdObject(string json, int cursor, PopulationStore target, ref int applied)
        {
            var id = -1;
            var summary = 0;
            var house = 0;
            var hasId = false;
            var hasHouse = false;
            while (cursor < json.Length)
            {
                cursor = SkipWhitespace(json, cursor);
                if (cursor >= json.Length) break;
                if (json[cursor] == '}') break;
                if (json[cursor] == ',')
                {
                    cursor++;
                    continue;
                }

                if (json[cursor] != '"')
                {
                    cursor++;
                    continue;
                }

                var name = ReadName(json, ref cursor);
                cursor = SkipWhitespace(json, cursor);
                if (cursor < json.Length && json[cursor] == ':') cursor++;
                cursor = SkipWhitespace(json, cursor);
                var value = ReadInt(json, ref cursor);
                if (name == "id")
                {
                    id = value;
                    hasId = true;
                }
                else if (name == "summary") summary = value;
                else if (name == "house")
                {
                    house = value;
                    hasHouse = true;
                }
            }

            if (cursor < json.Length && json[cursor] == '}') cursor++;
            if (!hasId || id < 0 || id >= target.HouseholdCount) return cursor;
            target.SummaryState[id] = summary;
            if (hasHouse)
            {
                target.HouseholdHouseId[id] = house;
                // HouseholdCell is not in the delta; a dissolved household must not regain its old physical cell.
                if (house == HouseOwnership.NoHouse) target.HouseholdCell[id] = HouseOwnership.NoHouse;
            }

            applied++;
            return cursor;
        }

        /// <summary>Returns the index just past the key's '[' or -1 when the array is absent.</summary>
        private static int FindArrayStart(string json, string key)
        {
            var marker = "\"" + key + "\"";
            var at = json.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return -1;
            at = SkipWhitespace(json, at + marker.Length);
            if (at >= json.Length || json[at] != ':') return -1;
            at = SkipWhitespace(json, at + 1);
            return at < json.Length && json[at] == '[' ? at + 1 : -1;
        }

        private static string ReadName(string json, ref int cursor)
        {
            if (cursor >= json.Length || json[cursor] != '"') return string.Empty;
            var start = ++cursor;
            while (cursor < json.Length && json[cursor] != '"') cursor++;
            var name = json.Substring(start, cursor - start);
            if (cursor < json.Length) cursor++;
            return name;
        }

        private static int ReadInt(string json, ref int cursor)
        {
            var negative = false;
            if (cursor < json.Length && json[cursor] == '-')
            {
                negative = true;
                cursor++;
            }

            var value = 0L;
            var digits = 0;
            while (cursor < json.Length && json[cursor] >= '0' && json[cursor] <= '9')
            {
                value = value * 10 + (json[cursor] - '0');
                cursor++;
                digits++;
            }

            if (digits == 0) return 0;
            if (negative) value = -value;
            if (value > int.MaxValue) return int.MaxValue;
            if (value < int.MinValue) return int.MinValue;
            return (int)value;
        }

        private static int SkipWhitespace(string json, int cursor)
        {
            while (cursor < json.Length)
            {
                var character = json[cursor];
                if (character != ' ' && character != '\t' && character != '\r' && character != '\n') break;
                cursor++;
            }

            return cursor;
        }
    }
}
