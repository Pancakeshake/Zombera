using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Tests.Inventory
{
    internal static partial class SaveJson
    {
        private sealed class JsonParser
        {
            private readonly string _text;
            private int _index;

            public JsonParser(string text)
            {
                _text = text ?? throw new ArgumentNullException(nameof(text));
            }

            public object ParseDocument()
            {
                var value = ParseValue();
                SkipWhitespace();
                if (_index != _text.Length)
                {
                    throw new FormatException("Trailing JSON content at " + _index);
                }

                return value;
            }

            private object ParseValue()
            {
                SkipWhitespace();
                if (_index >= _text.Length)
                {
                    throw new FormatException("Unexpected end of JSON");
                }

                var c = _text[_index];
                switch (c)
                {
                    case '{':
                        return ParseObject();
                    case '[':
                        return ParseArray();
                    case '"':
                        return ParseString();
                    case 't':
                        Expect("true");
                        return true;
                    case 'f':
                        Expect("false");
                        return false;
                    case 'n':
                        Expect("null");
                        return null;
                    default:
                        return ParseNumber();
                }
            }

            private Dictionary<string, object> ParseObject()
            {
                Expect('{');
                var result = new Dictionary<string, object>(StringComparer.Ordinal);
                SkipWhitespace();
                if (Peek('}'))
                {
                    _index++;
                    return result;
                }

                while (true)
                {
                    SkipWhitespace();
                    var key = ParseString();
                    SkipWhitespace();
                    Expect(':');
                    result[key] = ParseValue();
                    SkipWhitespace();
                    if (Peek('}'))
                    {
                        _index++;
                        return result;
                    }

                    Expect(',');
                }
            }

            private List<object> ParseArray()
            {
                Expect('[');
                var result = new List<object>();
                SkipWhitespace();
                if (Peek(']'))
                {
                    _index++;
                    return result;
                }

                while (true)
                {
                    result.Add(ParseValue());
                    SkipWhitespace();
                    if (Peek(']'))
                    {
                        _index++;
                        return result;
                    }

                    Expect(',');
                }
            }

            private string ParseString()
            {
                Expect('"');
                var builder = new StringBuilder();
                while (_index < _text.Length)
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

                    AppendEscape(builder);
                }

                throw new FormatException("Unterminated JSON string");
            }

            private void AppendEscape(StringBuilder builder)
            {
                var escape = _text[_index++];
                switch (escape)
                {
                    case 'n':
                        builder.Append('\n');
                        return;
                    case 'r':
                        builder.Append('\r');
                        return;
                    case 't':
                        builder.Append('\t');
                        return;
                    case 'u':
                        var hex = _text.Substring(_index, 4);
                        builder.Append((char)int.Parse(
                            hex,
                            NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture));
                        _index += 4;
                        return;
                    default:
                        builder.Append(escape);
                        return;
                }
            }

            private double ParseNumber()
            {
                var start = _index;
                while (_index < _text.Length && IsNumberChar(_text[_index]))
                {
                    _index++;
                }

                var token = _text.Substring(start, _index - start);
                if (!double.TryParse(
                        token,
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var value))
                {
                    throw new FormatException("Bad JSON number: " + token);
                }

                return value;
            }

            private static bool IsNumberChar(char c)
            {
                return (c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E';
            }

            private void Expect(char expected)
            {
                SkipWhitespace();
                if (_index >= _text.Length || _text[_index] != expected)
                {
                    throw new FormatException("Expected '" + expected + "' at " + _index);
                }

                _index++;
            }

            private void Expect(string literal)
            {
                if (string.CompareOrdinal(_text, _index, literal, 0, literal.Length) != 0)
                {
                    throw new FormatException("Expected '" + literal + "' at " + _index);
                }

                _index += literal.Length;
            }

            private bool Peek(char value)
            {
                return _index < _text.Length && _text[_index] == value;
            }

            private void SkipWhitespace()
            {
                while (_index < _text.Length && char.IsWhiteSpace(_text[_index]))
                {
                    _index++;
                }
            }
        }
    }
}
