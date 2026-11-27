// StageLedger.Json.cs
// Hand-built ledger JSON and its line reader; JsonUtility drops the nested methods map.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.World.CityPipeline.WorldBuilder.StageLedger
{
    public static partial class StageLedger
    {
        private static string WriteJson(LedgerSnapshot ledger)
        {
            var builder = new StringBuilder(64 * 1024);
            builder.Append("{\n");
            builder.Append("  \"utc\": \"").Append(Escape(ledger.Utc)).Append("\",\n");
            builder.Append("  \"seed\": ").Append(Int(ledger.Seed)).Append(",\n");
            builder.Append("  \"profileHash\": \"").Append(UInt(ledger.ProfileHash)).Append("\",\n");
            builder.Append("  \"stages\": [\n");
            for (var i = 0; i < ledger.Stages.Count; i++)
            {
                var stage = ledger.Stages[i];
                builder.Append("    {\"id\": \"").Append(stage.Id)
                    .Append("\", \"fingerprint\": \"").Append(UInt(stage.Fingerprint))
                    .Append("\", \"codeHash\": \"")
                    .Append(stage.Unmapped ? string.Empty : UInt(stage.CodeHash))
                    .Append("\", \"closureMethods\": ").Append(Int(stage.ClosureMethods))
                    .Append(", \"profileHash\": \"").Append(UInt(stage.ProfileHash))
                    .Append("\", \"assetHash\": \"").Append(UInt(stage.AssetHash))
                    .Append("\", \"assetCount\": ").Append(Int(stage.Assets.Count))
                    .Append(", \"profileFields\": ").Append(WriteStringArray(stage.ProfileFields))
                    .Append(", \"profileFieldHashes\": ").Append(WriteStringMap(stage.ProfileFieldHashes))
                    .Append(", \"assets\": ").Append(WriteStringMap(stage.Assets))
                    .Append('}');
                builder.Append(i + 1 < ledger.Stages.Count ? ",\n" : "\n");
            }

            builder.Append("  ],\n  \"methods\": {\n");
            var names = new List<string>(ledger.Methods.Keys);
            names.Sort(StringComparer.Ordinal);
            for (var i = 0; i < names.Count; i++)
            {
                builder.Append("    \"").Append(Escape(names[i])).Append("\": \"")
                    .Append(UInt(ledger.Methods[names[i]])).Append('"');
                builder.Append(i + 1 < names.Count ? ",\n" : "\n");
            }

            builder.Append("  }\n}\n");
            return builder.ToString();
        }

        private static LedgerSnapshot ReadJson(string[] lines)
        {
            var ledger = new LedgerSnapshot();
            for (var i = 0; i < lines.Length; i++)
                ReadLine(lines[i], ledger);
            return ledger;
        }

        private static void ReadLine(string raw, LedgerSnapshot ledger)
        {
            var line = raw.Trim();
            if (line.StartsWith("\"utc\"", StringComparison.Ordinal))
            {
                ledger.Utc = ReadStringField(line, "utc");
                return;
            }

            if (line.StartsWith("\"seed\"", StringComparison.Ordinal))
            {
                ledger.Seed = (int)ReadNumberField(line, "seed");
                return;
            }

            if (line.StartsWith("\"profileHash\"", StringComparison.Ordinal))
            {
                ledger.ProfileHash = ParseUInt(ReadStringField(line, "profileHash"));
                return;
            }

            if (line.StartsWith("{\"id\"", StringComparison.Ordinal))
            {
                ReadStage(line, ledger);
                return;
            }

            if (line.StartsWith("\"", StringComparison.Ordinal) &&
                line.IndexOf("\": \"", StringComparison.Ordinal) >= 0)
                ReadMethod(line, ledger);
        }

        private static void ReadStage(string line, LedgerSnapshot ledger)
        {
            var stage = new StageSnapshot
            {
                Id = ParseStageId(ReadStringField(line, "id")),
                Fingerprint = ParseUInt(ReadStringField(line, "fingerprint")),
                CodeHash = ParseUInt(ReadStringField(line, "codeHash")),
                ClosureMethods = (int)ReadNumberField(line, "closureMethods"),
                ProfileHash = ParseUInt(ReadStringField(line, "profileHash")),
                AssetHash = ParseUInt(ReadStringField(line, "assetHash")),
                ProfileFields = ReadStringArray(line, "profileFields"),
                ProfileFieldHashes = ReadStringMap(line, "profileFieldHashes"),
                Assets = ReadStringMap(line, "assets"),
                Methods = new Dictionary<string, ulong>(StringComparer.Ordinal)
            };
            stage.ProfileFields.Sort(StringComparer.Ordinal);
            ledger.Stages.Add(stage);
            ledger.StageById[stage.Id] = stage;
        }

        private static void ReadMethod(string line, LedgerSnapshot ledger)
        {
            var separator = line.IndexOf("\": \"", StringComparison.Ordinal);
            if (separator < 1)
                return;

            var key = Unescape(line.Substring(1, separator - 1));
            var valueStart = separator + 4;
            var valueEnd = line.IndexOf('"', valueStart);
            if (valueEnd < 0)
                return;
            ledger.Methods[key] = ParseUInt(line.Substring(valueStart, valueEnd - valueStart));
        }

        private static string WriteStringArray(List<string> values)
        {
            var builder = new StringBuilder("[");
            for (var i = 0; i < values.Count; i++)
            {
                if (i > 0)
                    builder.Append(", ");
                builder.Append('"').Append(Escape(values[i])).Append('"');
            }

            return builder.Append(']').ToString();
        }

        private static string WriteStringMap(Dictionary<string, ulong> map)
        {
            var names = new List<string>(map.Keys);
            names.Sort(StringComparer.Ordinal);
            var builder = new StringBuilder("{");
            for (var i = 0; i < names.Count; i++)
            {
                if (i > 0)
                    builder.Append(", ");
                builder.Append('"').Append(Escape(names[i])).Append("\": \"")
                    .Append(UInt(map[names[i]])).Append('"');
            }

            return builder.Append('}').ToString();
        }

        private static List<string> ReadStringArray(string line, string key)
        {
            var values = new List<string>();
            var marker = "\"" + key + "\": [";
            var index = line.IndexOf(marker, StringComparison.Ordinal);
            if (index < 0)
                return values;
            index += marker.Length;
            while (index < line.Length && line[index] != ']')
            {
                if (line[index] != '"')
                {
                    index++;
                    continue;
                }

                var end = FindClosingQuote(line, index + 1);
                if (end < 0)
                    break;
                values.Add(Unescape(line.Substring(index + 1, end - index - 1)));
                index = end + 1;
            }

            return values;
        }

        private static Dictionary<string, ulong> ReadStringMap(string line, string key)
        {
            var map = new Dictionary<string, ulong>(StringComparer.Ordinal);
            var marker = "\"" + key + "\": {";
            var index = line.IndexOf(marker, StringComparison.Ordinal);
            if (index < 0)
                return map;
            index += marker.Length;
            while (index < line.Length && line[index] != '}')
            {
                if (line[index] != '"')
                {
                    index++;
                    continue;
                }

                var keyEnd = FindClosingQuote(line, index + 1);
                if (keyEnd < 0)
                    break;
                var valueStart = line.IndexOf('"', keyEnd + 1);
                if (valueStart < 0)
                    break;
                var valueEnd = FindClosingQuote(line, valueStart + 1);
                if (valueEnd < 0)
                    break;
                var name = Unescape(line.Substring(index + 1, keyEnd - index - 1));
                map[name] = ParseUInt(Unescape(line.Substring(valueStart + 1, valueEnd - valueStart - 1)));
                index = valueEnd + 1;
            }

            return map;
        }

        private static string ReadStringField(string line, string key)
        {
            var marker = "\"" + key + "\": \"";
            var start = line.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
                return null;
            start += marker.Length;
            var end = FindClosingQuote(line, start);
            return end > start ? Unescape(line.Substring(start, end - start)) : string.Empty;
        }

        private static long ReadNumberField(string line, string key)
        {
            var marker = "\"" + key + "\":";
            var start = line.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
                return 0;
            start += marker.Length;
            while (start < line.Length && char.IsWhiteSpace(line[start]))
                start++;
            var end = start;
            while (end < line.Length && (char.IsDigit(line[end]) || line[end] == '-'))
                end++;
            return long.Parse(line.Substring(start, end - start), CultureInfo.InvariantCulture);
        }

        private static int FindClosingQuote(string line, int start)
        {
            for (var i = start; i < line.Length; i++)
            {
                if (line[i] == '\\')
                {
                    i++;
                    continue;
                }

                if (line[i] == '"')
                    return i;
            }

            return -1;
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            var builder = new StringBuilder(value.Length + 8);
            for (var i = 0; i < value.Length; i++)
                AppendEscaped(builder, value[i]);
            return builder.ToString();
        }

        private static void AppendEscaped(StringBuilder builder, char value)
        {
            switch (value)
            {
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '"':
                    builder.Append("\\\"");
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
                    if (value < ' ')
                        builder.Append("\\u").Append(((int)value).ToString("x4", CultureInfo.InvariantCulture));
                    else
                        builder.Append(value);
                    break;
            }
        }

        private static string Unescape(string value)
        {
            if (value.IndexOf('\\') < 0)
                return value;

            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] != '\\' || i + 1 >= value.Length)
                {
                    builder.Append(value[i]);
                    continue;
                }

                i++;
                switch (value[i])
                {
                    case 'n':
                        builder.Append('\n');
                        break;
                    case 'r':
                        builder.Append('\r');
                        break;
                    case 't':
                        builder.Append('\t');
                        break;
                    case 'u':
                        i = AppendUnicode(builder, value, i);
                        break;
                    default:
                        builder.Append(value[i]);
                        break;
                }
            }

            return builder.ToString();
        }

        private static int AppendUnicode(StringBuilder builder, string value, int index)
        {
            if (index + 4 >= value.Length)
                return index;
            builder.Append((char)int.Parse(
                value.Substring(index + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            return index + 4;
        }

        private static WorldBuildStageId ParseStageId(string value)
        {
            if (string.IsNullOrEmpty(value))
                return default;
            return Enum.TryParse<WorldBuildStageId>(value, out var id) ? id : default;
        }

        private static ulong ParseUInt(string value) =>
            string.IsNullOrEmpty(value)
                ? 0UL
                : ulong.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);

        private static string UInt(ulong value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
