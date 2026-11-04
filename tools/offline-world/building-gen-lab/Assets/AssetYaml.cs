using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.BuildingGenLab
{
    /// <summary>A tiny tree for the Unity YAML subset used by the building ScriptableObjects.</summary>
    public sealed class YamlNode
    {
        public Dictionary<string, YamlNode> Map { get; } = new(StringComparer.Ordinal);
        public List<YamlNode> Sequence { get; } = new();
        public string Scalar { get; set; }

        public bool IsMap => Map.Count > 0;
        public bool IsSequence { get; set; }

        public static YamlNode EmptyMap() => new();

        public static YamlNode FromScalar(string value) => new() { Scalar = value };

        public static YamlNode FromSequence() => new() { IsSequence = true };
    }

    /// <summary>
    /// Hand-rolled parser for Unity's serialized YAML. It deliberately ignores the document tags and
    /// only understands maps, sequences, scalars and inline maps such as {fileID: 0}.
    /// </summary>
    public static class AssetYaml
    {
        public static YamlNode Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return YamlNode.EmptyMap();

            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var start = FindMonoBehaviourLine(lines);
            if (start < 0)
                return YamlNode.EmptyMap();

            var index = start + 1;
            var map = YamlNode.EmptyMap();
            ParseMapInto(lines, ref index, 2, map);
            return map;
        }

        private static int FindMonoBehaviourLine(string[] lines)
        {
            for (var i = 0; i < lines.Length; i++)
                if (lines[i].TrimEnd() == "MonoBehaviour:")
                    return i;
            return -1;
        }

        private static void ParseMapInto(string[] lines, ref int index, int indent, YamlNode map)
        {
            while (index < lines.Length)
            {
                var line = lines[index];
                if (IsBlankOrComment(line))
                {
                    index++;
                    continue;
                }

                var lineIndent = IndentOf(line);
                if (lineIndent < indent)
                    return;
                if (lineIndent > indent)
                {
                    index++;
                    continue;
                }

                var content = line.Trim();
                if (content.StartsWith("- ", StringComparison.Ordinal) || content == "-")
                    return;

                if (!TrySplitKeyValue(content, out var key, out var value))
                {
                    index++;
                    continue;
                }

                index++;
                map.Map[key] = ReadValue(lines, ref index, indent, value);
            }
        }

        private static YamlNode ReadValue(string[] lines, ref int index, int parentIndent, string value)
        {
            if (!string.IsNullOrEmpty(value))
                return ParseInline(value);

            var next = NextContentLine(lines, index);
            if (next < 0)
                return YamlNode.EmptyMap();

            var childIndent = IndentOf(lines[next]);
            var childContent = lines[next].Trim();
            var isSequence = childContent.StartsWith("- ", StringComparison.Ordinal) || childContent == "-";

            // Unity writes a key and its sequence at the SAME indentation, e.g.
            // "  ResidentialTemplates:" then "  - {fileID: ...}".
            if (childIndent == parentIndent)
                return isSequence ? ParseSequence(lines, ref index, childIndent) : YamlNode.EmptyMap();

            if (childIndent < parentIndent)
                return YamlNode.EmptyMap();

            if (isSequence)
                return ParseSequence(lines, ref index, childIndent);

            var child = YamlNode.EmptyMap();
            ParseMapInto(lines, ref index, childIndent, child);
            return child;
        }

        private static YamlNode ParseSequence(string[] lines, ref int index, int indent)
        {
            var sequence = YamlNode.FromSequence();
            while (index < lines.Length)
            {
                var line = lines[index];
                if (IsBlankOrComment(line))
                {
                    index++;
                    continue;
                }

                if (IndentOf(line) != indent)
                    break;

                var content = line.Trim();
                if (!content.StartsWith("- ", StringComparison.Ordinal) && content != "-")
                    break;

                var itemText = content.Length > 2 ? content.Substring(2).Trim() : string.Empty;
                index++;

                if (string.IsNullOrEmpty(itemText))
                {
                    sequence.Sequence.Add(ReadValue(lines, ref index, indent, string.Empty));
                    continue;
                }

                if (itemText.StartsWith("{", StringComparison.Ordinal))
                {
                    sequence.Sequence.Add(ParseInline(itemText));
                    continue;
                }

                if (TrySplitKeyValue(itemText, out var key, out var value))
                {
                    var item = YamlNode.EmptyMap();
                    item.Map[key] = ReadValue(lines, ref index, indent, value);

                    var child = NextContentLine(lines, index);
                    if (child >= 0 && IndentOf(lines[child]) > indent)
                    {
                        ParseMapInto(lines, ref index, IndentOf(lines[child]), item);
                    }

                    sequence.Sequence.Add(item);
                    continue;
                }

                sequence.Sequence.Add(ParseInline(itemText));
            }

            return sequence;
        }

        private static YamlNode ParseInline(string text)
        {
            var value = text.Trim();
            if (value.Length == 0)
                return YamlNode.EmptyMap();
            if (value == "[]")
                return YamlNode.FromSequence();
            if (value == "{}")
                return YamlNode.EmptyMap();

            if (value.StartsWith("{", StringComparison.Ordinal) && value.EndsWith("}", StringComparison.Ordinal))
            {
                var map = YamlNode.EmptyMap();
                var body = value.Substring(1, value.Length - 2);
                foreach (var part in SplitTopLevel(body, ','))
                {
                    if (!TrySplitKeyValue(part, out var key, out var entryValue))
                        continue;
                    map.Map[key] = ParseInline(entryValue);
                }

                return map;
            }

            return YamlNode.FromScalar(Unquote(value));
        }

        private static IEnumerable<string> SplitTopLevel(string text, char separator)
        {
            var start = 0;
            var depth = 0;
            var quote = '\0';
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quote != '\0')
                {
                    if (c == quote && (i == 0 || text[i - 1] != '\\'))
                        quote = '\0';
                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    quote = c;
                    continue;
                }

                if (c == '{' || c == '[')
                {
                    depth++;
                    continue;
                }

                if (c == '}' || c == ']')
                {
                    depth--;
                    continue;
                }

                if (c != separator || depth != 0)
                    continue;

                yield return text.Substring(start, i - start).Trim();
                start = i + 1;
            }

            yield return text.Substring(start).Trim();
        }

        private static bool TrySplitKeyValue(string text, out string key, out string value)
        {
            key = null;
            value = null;

            var depth = 0;
            var quote = '\0';
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (quote != '\0')
                {
                    if (c == quote && (i == 0 || text[i - 1] != '\\'))
                        quote = '\0';
                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    quote = c;
                    continue;
                }

                if (c == '{' || c == '[')
                {
                    depth++;
                    continue;
                }

                if (c == '}' || c == ']')
                {
                    depth--;
                    continue;
                }

                if (c != ':' || depth != 0)
                    continue;
                if (i + 1 < text.Length && text[i + 1] != ' ')
                    continue;

                key = text.Substring(0, i).Trim();
                value = text.Substring(i + 1).Trim();
                return key.Length > 0;
            }

            return false;
        }

        private static string Unquote(string value)
        {
            if (value.Length < 2)
                return value;

            var first = value[0];
            var last = value[value.Length - 1];
            if (first != last || first != '"' && first != '\'')
                return value;

            var body = value.Substring(1, value.Length - 2);
            if (first == '\'')
                return body.Replace("''", "'");

            var sb = new StringBuilder(body.Length);
            for (var i = 0; i < body.Length; i++)
            {
                var c = body[i];
                if (c != '\\' || i + 1 >= body.Length)
                {
                    sb.Append(c);
                    continue;
                }

                i++;
                sb.Append(body[i] switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    '\\' => '\\',
                    '"' => '"',
                    _ => body[i]
                });
            }

            return sb.ToString();
        }

        private static int NextContentLine(string[] lines, int index)
        {
            for (var i = index; i < lines.Length; i++)
                if (!IsBlankOrComment(lines[i]))
                    return i;
            return -1;
        }

        private static bool IsBlankOrComment(string line)
        {
            var trimmed = line.Trim();
            return trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal);
        }

        private static int IndentOf(string line)
        {
            var count = 0;
            while (count < line.Length && line[count] == ' ')
                count++;
            return count;
        }

        public static int AsInt(YamlNode node, int fallback = 0)
        {
            if (node == null || node.IsMap || node.IsSequence)
                return fallback;
            return int.TryParse(node.Scalar, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : fallback;
        }

        public static float AsFloat(YamlNode node, float fallback = 0f)
        {
            if (node == null || node.IsMap || node.IsSequence)
                return fallback;
            return float.TryParse(node.Scalar, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? value
                : fallback;
        }

        public static bool AsBool(YamlNode node)
        {
            if (node == null || node.IsMap || node.IsSequence)
                return false;
            var value = node.Scalar;
            return value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
        }
    }
}
