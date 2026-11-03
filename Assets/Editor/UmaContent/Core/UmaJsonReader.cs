#if UNITY_EDITOR
// UmaJsonReader.cs
// The minimal JSON reader for the mask schema. Unity JsonUtility cannot read <slots> (a map keyed by
// slot name), the project ships no Newtonsoft, and ApplyGarmentHide parses every number as double.
// This one keeps a number raw text, so a triangle index is converted with int.Parse exactly.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Editor
{
    // ------------------------------------------------------------------ minimal JSON reader
    // Unity's JsonUtility cannot read this schema (slots is a map keyed by slot name), the project ships
    // no Newtonsoft, and ApplyGarmentHide's reader parses every number as double. This one keeps the
    // number's raw text so triangle indices are converted with int.Parse, exactly.

    internal enum JsonKind
    {
        Object,
        Array,
        String,
        Number,
        Bool,
        Null
    }

    internal sealed class JsonValue
    {
        public JsonKind Kind;
        public string Text;
        public Dictionary<string, JsonValue> Object;
        public List<JsonValue> Array;
    }

    internal sealed class JsonReader
    {
        private readonly string _text;
        private int _at;

        public JsonReader(string text)
        {
            _text = text ?? string.Empty;
        }

        public JsonValue Parse()
        {
            var value = ReadValue();
            SkipSpace();
            if (_at != _text.Length)
                throw new FormatException("trailing content at offset " + _at);
            return value;
        }

        private JsonValue ReadValue()
        {
            SkipSpace();
            if (_at >= _text.Length)
                throw new FormatException("unexpected end of JSON");

            var c = _text[_at];
            switch (c)
            {
                case '{':
                    return ReadObject();
                case '[':
                    return ReadArray();
                case '"':
                    return new JsonValue { Kind = JsonKind.String, Text = ReadString() };
                case 't':
                    Expect("true");
                    return new JsonValue { Kind = JsonKind.Bool, Text = "true" };
                case 'f':
                    Expect("false");
                    return new JsonValue { Kind = JsonKind.Bool, Text = "false" };
                case 'n':
                    Expect("null");
                    return new JsonValue { Kind = JsonKind.Null };
                default:
                    return ReadNumber();
            }
        }

        private JsonValue ReadObject()
        {
            _at++; // {
            var map = new Dictionary<string, JsonValue>(StringComparer.Ordinal);
            SkipSpace();
            if (Peek() == '}')
            {
                _at++;
                return new JsonValue { Kind = JsonKind.Object, Object = map };
            }

            while (true)
            {
                SkipSpace();
                if (Peek() != '"')
                    throw new FormatException("expected an object key at offset " + _at);
                var key = ReadString();
                SkipSpace();
                Require(':');
                if (map.ContainsKey(key))
                    throw new FormatException("duplicate key '" + key + "'");

                map[key] = ReadValue();
                SkipSpace();
                var separator = Next();
                if (separator == ',')
                    continue;
                if (separator == '}')
                    return new JsonValue { Kind = JsonKind.Object, Object = map };
                throw new FormatException("expected ',' or '}' at offset " + (_at - 1));
            }
        }

        private JsonValue ReadArray()
        {
            _at++; // [
            var list = new List<JsonValue>();
            SkipSpace();
            if (Peek() == ']')
            {
                _at++;
                return new JsonValue { Kind = JsonKind.Array, Array = list };
            }

            while (true)
            {
                list.Add(ReadValue());
                SkipSpace();
                var separator = Next();
                if (separator == ',')
                    continue;
                if (separator == ']')
                    return new JsonValue { Kind = JsonKind.Array, Array = list };
                throw new FormatException("expected ',' or ']' at offset " + (_at - 1));
            }
        }

        private string ReadString()
        {
            _at++; // opening quote
            var builder = new StringBuilder();
            while (_at < _text.Length)
            {
                var c = _text[_at++];
                if (c == '"')
                    return builder.ToString();
                if (c != '\\')
                {
                    builder.Append(c);
                    continue;
                }

                if (_at >= _text.Length)
                    break;
                var escape = _text[_at++];
                switch (escape)
                {
                    case '"':
                    case '\\':
                    case '/':
                        builder.Append(escape);
                        break;
                    case 'b':
                        builder.Append('\b');
                        break;
                    case 'f':
                        builder.Append('\f');
                        break;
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
                        builder.Append(ReadUnicodeEscape());
                        break;
                    default:
                        throw new FormatException("bad escape \\" + escape + " at offset " + (_at - 1));
                }
            }

            throw new FormatException("unterminated string");
        }

        private char ReadUnicodeEscape()
        {
            if (_at + 4 > _text.Length)
                throw new FormatException("truncated \\u escape at offset " + _at);
            var hex = _text.Substring(_at, 4);
            if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                throw new FormatException("bad \\u escape '" + hex + "' at offset " + _at);
            _at += 4;
            return (char)code;
        }

        private JsonValue ReadNumber()
        {
            var start = _at;
            if (Peek() == '-')
                _at++;
            if (_at >= _text.Length || !char.IsDigit(_text[_at]))
                throw new FormatException("expected a JSON value at offset " + start);

            while (_at < _text.Length && "0123456789.eE+-".IndexOf(_text[_at]) >= 0)
                _at++;

            var raw = _text.Substring(start, _at - start);
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                throw new FormatException("bad number '" + raw + "' at offset " + start);

            return new JsonValue { Kind = JsonKind.Number, Text = raw };
        }

        private void Expect(string literal)
        {
            if (_at + literal.Length > _text.Length ||
                string.CompareOrdinal(_text, _at, literal, 0, literal.Length) != 0)
                throw new FormatException("expected '" + literal + "' at offset " + _at);
            _at += literal.Length;
        }

        private void Require(char expected)
        {
            if (Next() != expected)
                throw new FormatException("expected '" + expected + "' at offset " + (_at - 1));
        }

        private char Peek() => _at < _text.Length ? _text[_at] : '\0';

        private char Next()
        {
            if (_at >= _text.Length)
                throw new FormatException("unexpected end of JSON");
            return _text[_at++];
        }

        private void SkipSpace()
        {
            while (_at < _text.Length && char.IsWhiteSpace(_text[_at]))
                _at++;
        }
    }
}
#endif
