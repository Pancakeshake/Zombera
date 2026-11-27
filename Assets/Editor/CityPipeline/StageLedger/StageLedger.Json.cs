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
                    .Append("\", \"closureMethods\": ").Append(Int(stage.ClosureMethods)).Append('}');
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
                Methods = new Dictionary<string, ulong>(StringComparer.Ordinal)
            };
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
