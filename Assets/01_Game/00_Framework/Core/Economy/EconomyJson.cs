// Minimal JSON reader for the flat item-values schema. System.Text.Json is not available in Unity.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.Economy
{
    internal enum EconomyJsonKind
    {
        Object,
        Array,
        String,
        Number,
        Bool,
        Null
    }

    internal sealed class EconomyJsonValue
    {
        public EconomyJsonKind Kind;
        public string StringValue;
        public double NumberValue;
        public bool BoolValue;
        public List<EconomyJsonValue> Array;
        public Dictionary<string, EconomyJsonValue> Members;

        public bool TryGetMember(string name, out EconomyJsonValue value)
        {
            value = null;
            return Members != null && Members.TryGetValue(name, out value);
        }
    }

    internal static class EconomyJson
    {
        public static EconomyJsonValue Parse(string text)
        {
            if (text == null)
            {
                throw new FormatException("JSON text is null.");
            }

            var reader = new Reader(text);
            reader.SkipWhitespace();
            var value = reader.ReadValue();
            reader.SkipWhitespace();
            if (!reader.AtEnd)
            {
                throw reader.Error("trailing characters");
            }

            return value;
        }

        private sealed class Reader
        {
            private readonly string _text;
            private int _index;

            public Reader(string text)
            {
                _text = text;
                _index = 0;
            }

            public bool AtEnd
            {
                get { return _index >= _text.Length; }
            }

            public FormatException Error(string message)
            {
                return new FormatException("JSON: " + message + " at " + _index.ToString(CultureInfo.InvariantCulture));
            }

            public void SkipWhitespace()
            {
                while (!AtEnd)
                {
                    var c = _text[_index];
                    if (c != ' ' && c != '\t' && c != '\r' && c != '\n')
                    {
                        return;
                    }

                    _index++;
                }
            }

            public EconomyJsonValue ReadValue()
            {
                SkipWhitespace();
                if (AtEnd)
                {
                    throw Error("unexpected end");
                }

                var c = _text[_index];
                switch (c)
                {
                    case '{':
                        return ReadObject();
                    case '[':
                        return ReadArray();
                    case '"':
                        return StringValue(ReadString());
                    case 't':
                        Expect("true");
                        return BoolValue(true);
                    case 'f':
                        Expect("false");
                        return BoolValue(false);
                    case 'n':
                        Expect("null");
                        return new EconomyJsonValue { Kind = EconomyJsonKind.Null };
                    default:
                        return ReadNumber();
                }
            }

            private EconomyJsonValue ReadObject()
            {
                var result = new EconomyJsonValue
                {
                    Kind = EconomyJsonKind.Object,
                    Members = new Dictionary<string, EconomyJsonValue>(StringComparer.Ordinal)
                };
                _index++;
                SkipWhitespace();
                if (Peek('}'))
                {
                    _index++;
                    return result;
                }

                while (true)
                {
                    SkipWhitespace();
                    var key = ReadString();
                    SkipWhitespace();
                    if (!Peek(':'))
                    {
                        throw Error("expected ':'");
                    }

                    _index++;
                    var value = ReadValue();
                    result.Members[key] = value;
                    SkipWhitespace();
                    if (Peek(','))
                    {
                        _index++;
                        continue;
                    }

                    if (!Peek('}'))
                    {
                        throw Error("expected '}'");
                    }

                    _index++;
                    return result;
                }
            }

            private EconomyJsonValue ReadArray()
            {
                var result = new EconomyJsonValue
                {
                    Kind = EconomyJsonKind.Array,
                    Array = new List<EconomyJsonValue>()
                };
                _index++;
                SkipWhitespace();
                if (Peek(']'))
                {
                    _index++;
                    return result;
                }

                while (true)
                {
                    result.Array.Add(ReadValue());
                    SkipWhitespace();
                    if (Peek(','))
                    {
                        _index++;
                        continue;
                    }

                    if (!Peek(']'))
                    {
                        throw Error("expected ']'");
                    }

                    _index++;
                    return result;
                }
            }

            private string ReadString()
            {
                if (!Peek('"'))
                {
                    throw Error("expected string");
                }

                _index++;
                var builder = new System.Text.StringBuilder();
                while (!AtEnd)
                {
                    var c = _text[_index++];
                    if (c == '"')
                    {
                        return builder.ToString();
                    }

                    if (c != '\\')
                    {
                        builder.Append(c);
                        continue;
                    }

                    if (AtEnd)
                    {
                        throw Error("unterminated escape");
                    }

                    builder.Append(ReadEscape());
                }

                throw Error("unterminated string");
            }

            private char ReadEscape()
            {
                var c = _text[_index++];
                switch (c)
                {
                    case '"':
                        return '"';
                    case '\\':
                        return '\\';
                    case '/':
                        return '/';
                    case 'b':
                        return '\b';
                    case 'f':
                        return '\f';
                    case 'n':
                        return '\n';
                    case 'r':
                        return '\r';
                    case 't':
                        return '\t';
                    case 'u':
                        return ReadHexChar();
                    default:
                        throw Error("bad escape");
                }
            }

            private char ReadHexChar()
            {
                if (_index + 4 > _text.Length)
                {
                    throw Error("short unicode escape");
                }

                var value = 0;
                for (var i = 0; i < 4; i++)
                {
                    value = (value << 4) + HexDigit(_text[_index++]);
                }

                return (char)value;
            }

            private int HexDigit(char c)
            {
                if (c >= '0' && c <= '9')
                {
                    return c - '0';
                }

                if (c >= 'a' && c <= 'f')
                {
                    return c - 'a' + 10;
                }

                if (c >= 'A' && c <= 'F')
                {
                    return c - 'A' + 10;
                }

                throw Error("bad hex digit");
            }

            private EconomyJsonValue ReadNumber()
            {
                var start = _index;
                while (!AtEnd)
                {
                    var c = _text[_index];
                    var isNumber = (c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.'
                        || c == 'e' || c == 'E';
                    if (!isNumber)
                    {
                        break;
                    }

                    _index++;
                }

                if (start == _index)
                {
                    throw Error("expected value");
                }

                var text = _text.Substring(start, _index - start);
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    throw Error("bad number");
                }

                return new EconomyJsonValue { Kind = EconomyJsonKind.Number, NumberValue = value };
            }

            private void Expect(string text)
            {
                if (_index + text.Length > _text.Length
                    || string.CompareOrdinal(_text, _index, text, 0, text.Length) != 0)
                {
                    throw Error("expected " + text);
                }

                _index += text.Length;
            }

            private bool Peek(char c)
            {
                return _index < _text.Length && _text[_index] == c;
            }

            private static EconomyJsonValue StringValue(string value)
            {
                return new EconomyJsonValue { Kind = EconomyJsonKind.String, StringValue = value };
            }

            private static EconomyJsonValue BoolValue(bool value)
            {
                return new EconomyJsonValue { Kind = EconomyJsonKind.Bool, BoolValue = value };
            }
        }
    }
}
