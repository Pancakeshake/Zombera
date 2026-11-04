// Minimal JSON reader for the placement pin file. Split from HousePlacementPinTable so each
// changed file stays below the 500-line rule; the schema is ours, so this covers only objects,
// arrays, strings, numbers, bools and null. No UnityEngine dependency.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Interiors
{
    /// <summary>
    ///     Minimal JSON reader for the pin file: objects, arrays, strings, numbers, bools and null.
    ///     Deliberately small because the schema is ours and Unity's JsonUtility cannot express
    ///     "hex plus decimal" per field without a second wrapper type.
    /// </summary>
    internal static class MiniJson
    {
        public static object Parse(string text)
        {
            var index = 0;
            var value = ReadValue(text, ref index);
            SkipWhitespace(text, ref index);
            if (index != text.Length)
                throw new FormatException("trailing characters at " + index);
            return value;
        }

        private static object ReadValue(string text, ref int index)
        {
            SkipWhitespace(text, ref index);
            if (index >= text.Length)
                throw new FormatException("unexpected end of JSON");

            var c = text[index];
            if (c == '{') return ReadObject(text, ref index);
            if (c == '[') return ReadArray(text, ref index);
            if (c == '"') return ReadString(text, ref index);
            if (c == 't') return ReadLiteral(text, ref index, "true", true);
            if (c == 'f') return ReadLiteral(text, ref index, "false", false);
            if (c == 'n') return ReadLiteral(text, ref index, "null", null);
            return ReadNumber(text, ref index);
        }

        private static Dictionary<string, object> ReadObject(string text, ref int index)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            index++;
            SkipWhitespace(text, ref index);
            if (index < text.Length && text[index] == '}')
            {
                index++;
                return result;
            }

            while (index < text.Length)
            {
                SkipWhitespace(text, ref index);
                var key = ReadString(text, ref index);
                SkipWhitespace(text, ref index);
                Expect(text, ref index, ':');
                result[key] = ReadValue(text, ref index);
                SkipWhitespace(text, ref index);
                if (index < text.Length && text[index] == ',')
                {
                    index++;
                    continue;
                }

                Expect(text, ref index, '}');
                return result;
            }

            throw new FormatException("unterminated object");
        }

        private static List<object> ReadArray(string text, ref int index)
        {
            var result = new List<object>();
            index++;
            SkipWhitespace(text, ref index);
            if (index < text.Length && text[index] == ']')
            {
                index++;
                return result;
            }

            while (index < text.Length)
            {
                result.Add(ReadValue(text, ref index));
                SkipWhitespace(text, ref index);
                if (index < text.Length && text[index] == ',')
                {
                    index++;
                    continue;
                }

                Expect(text, ref index, ']');
                return result;
            }

            throw new FormatException("unterminated array");
        }

        private static string ReadString(string text, ref int index)
        {
            Expect(text, ref index, '"');
            var sb = new StringBuilder();
            while (index < text.Length)
            {
                var c = text[index++];
                if (c == '"')
                    return sb.ToString();
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }

                if (index >= text.Length)
                    break;
                var escaped = text[index++];
                sb.Append(escaped switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    'b' => '\b',
                    'f' => '\f',
                    'u' => ReadUnicode(text, ref index),
                    _ => escaped
                });
            }

            throw new FormatException("unterminated string");
        }

        private static char ReadUnicode(string text, ref int index)
        {
            if (index + 4 > text.Length)
                throw new FormatException("truncated \\u escape");
            var digits = text.Substring(index, 4);
            index += 4;
            return (char)int.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        private static object ReadLiteral(string text, ref int index, string literal, object value)
        {
            if (index + literal.Length > text.Length ||
                string.CompareOrdinal(text, index, literal, 0, literal.Length) != 0)
                throw new FormatException("invalid literal at " + index);
            index += literal.Length;
            return value;
        }

        private static double ReadNumber(string text, ref int index)
        {
            var start = index;
            while (index < text.Length &&
                   (char.IsDigit(text[index]) || text[index] is '-' or '+' or '.' or 'e' or 'E'))
                index++;
            if (index == start)
                throw new FormatException("expected number at " + start);
            return double.Parse(text.Substring(start, index - start),
                NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static void SkipWhitespace(string text, ref int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
                index++;
        }

        private static void Expect(string text, ref int index, char expected)
        {
            if (index >= text.Length || text[index] != expected)
                throw new FormatException("expected '" + expected + "' at " + index);
            index++;
        }
    }
}
