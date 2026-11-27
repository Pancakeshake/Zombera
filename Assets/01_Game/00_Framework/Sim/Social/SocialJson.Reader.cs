// Partial of SocialJson: the recursive-descent scanner. Split out of SocialJson.cs to keep every file under 500 lines.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Social
{
    public static partial class SocialJson
    {
        private sealed class Reader
        {
            private readonly string _text;
            private int _index;

            public Reader(string text)
            {
                _text = text;
            }

            public bool AtEnd
            {
                get { return _index >= _text.Length; }
            }

            public string Error(string message)
            {
                return message + " (at offset " + _index.ToString(CultureInfo.InvariantCulture) + ")";
            }

            public void SkipWhitespace()
            {
                while (_index < _text.Length)
                {
                    char c = _text[_index];
                    if (c != ' ' && c != '\t' && c != '\n' && c != '\r')
                    {
                        return;
                    }

                    _index++;
                }
            }

            public SocialJsonValue ReadValue()
            {
                if (AtEnd)
                {
                    throw new FormatException(Error("Unexpected end of JSON."));
                }

                char c = _text[_index];
                switch (c)
                {
                    case '{':
                        return ReadObject();
                    case '[':
                        return ReadArray();
                    case '"':
                        return new SocialJsonValue { Kind = SocialJsonKind.String, StringValue = ReadString() };
                    case 't':
                        Expect("true");
                        return new SocialJsonValue { Kind = SocialJsonKind.Bool, BoolValue = true };
                    case 'f':
                        Expect("false");
                        return new SocialJsonValue { Kind = SocialJsonKind.Bool, BoolValue = false };
                    case 'n':
                        Expect("null");
                        return new SocialJsonValue { Kind = SocialJsonKind.Null };
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                        {
                            return ReadNumber();
                        }

                        throw new FormatException(Error("Unexpected character '" + c + "'."));
                }
            }

            private SocialJsonValue ReadObject()
            {
                var value = new SocialJsonValue
                {
                    Kind = SocialJsonKind.Object,
                    Members = new List<SocialJsonMember>(8)
                };

                _index++;
                SkipWhitespace();
                if (!AtEnd && _text[_index] == '}')
                {
                    _index++;
                    return value;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (AtEnd || _text[_index] != '"')
                    {
                        throw new FormatException(Error("Expected an object member name."));
                    }

                    string name = ReadString();
                    SkipWhitespace();
                    if (AtEnd || _text[_index] != ':')
                    {
                        throw new FormatException(Error("Expected ':' after an object member name."));
                    }

                    _index++;
                    SkipWhitespace();
                    value.Members.Add(new SocialJsonMember { Name = name, Value = ReadValue() });
                    SkipWhitespace();
                    if (AtEnd)
                    {
                        throw new FormatException(Error("Unterminated object."));
                    }

                    char next = _text[_index];
                    _index++;
                    if (next == '}')
                    {
                        return value;
                    }

                    if (next != ',')
                    {
                        throw new FormatException(Error("Expected ',' or '}' in an object."));
                    }
                }
            }

            private SocialJsonValue ReadArray()
            {
                var value = new SocialJsonValue
                {
                    Kind = SocialJsonKind.Array,
                    Items = new List<SocialJsonValue>(8)
                };

                _index++;
                SkipWhitespace();
                if (!AtEnd && _text[_index] == ']')
                {
                    _index++;
                    return value;
                }

                while (true)
                {
                    SkipWhitespace();
                    value.Items.Add(ReadValue());
                    SkipWhitespace();
                    if (AtEnd)
                    {
                        throw new FormatException(Error("Unterminated array."));
                    }

                    char next = _text[_index];
                    _index++;
                    if (next == ']')
                    {
                        return value;
                    }

                    if (next != ',')
                    {
                        throw new FormatException(Error("Expected ',' or ']' in an array."));
                    }
                }
            }

            private string ReadString()
            {
                _index++;
                var buffer = new StringBuilder(32);
                while (true)
                {
                    if (AtEnd)
                    {
                        throw new FormatException(Error("Unterminated string."));
                    }

                    char c = _text[_index];
                    _index++;
                    if (c == '"')
                    {
                        return buffer.ToString();
                    }

                    if (c != '\\')
                    {
                        buffer.Append(c);
                        continue;
                    }

                    if (AtEnd)
                    {
                        throw new FormatException(Error("Unterminated escape sequence."));
                    }

                    char escape = _text[_index];
                    _index++;
                    AppendEscape(buffer, escape);
                }
            }

            private void AppendEscape(StringBuilder buffer, char escape)
            {
                switch (escape)
                {
                    case '"': buffer.Append('"'); return;
                    case '\\': buffer.Append('\\'); return;
                    case '/': buffer.Append('/'); return;
                    case 'b': buffer.Append('\b'); return;
                    case 'f': buffer.Append('\f'); return;
                    case 'n': buffer.Append('\n'); return;
                    case 'r': buffer.Append('\r'); return;
                    case 't': buffer.Append('\t'); return;
                    case 'u':
                        buffer.Append(ReadUnicodeEscape());
                        return;
                    default:
                        throw new FormatException(Error("Unknown escape '\\" + escape + "'."));
                }
            }

            private char ReadUnicodeEscape()
            {
                if (_index + 4 > _text.Length)
                {
                    throw new FormatException(Error("Truncated \\u escape."));
                }

                int code = 0;
                for (int i = 0; i < 4; i++)
                {
                    int digit = HexDigit(_text[_index + i]);
                    if (digit < 0)
                    {
                        throw new FormatException(Error("Invalid \\u escape."));
                    }

                    code = (code << 4) | digit;
                }

                _index += 4;
                return (char)code;
            }

            private static int HexDigit(char c)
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

                return -1;
            }

            private SocialJsonValue ReadNumber()
            {
                int start = _index;
                if (_text[_index] == '-')
                {
                    _index++;
                }

                while (_index < _text.Length && char.IsDigit(_text[_index]))
                {
                    _index++;
                }

                if (_index < _text.Length && _text[_index] == '.')
                {
                    _index++;
                    while (_index < _text.Length && char.IsDigit(_text[_index]))
                    {
                        _index++;
                    }
                }

                if (_index < _text.Length && (_text[_index] == 'e' || _text[_index] == 'E'))
                {
                    _index++;
                    if (_index < _text.Length && (_text[_index] == '+' || _text[_index] == '-'))
                    {
                        _index++;
                    }

                    while (_index < _text.Length && char.IsDigit(_text[_index]))
                    {
                        _index++;
                    }
                }

                string literal = _text.Substring(start, _index - start);
                double parsed;
                if (!double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                {
                    throw new FormatException(Error("Invalid number '" + literal + "'."));
                }

                return new SocialJsonValue { Kind = SocialJsonKind.Number, NumberValue = parsed };
            }

            private void Expect(string literal)
            {
                if (_index + literal.Length > _text.Length ||
                    string.CompareOrdinal(_text, _index, literal, 0, literal.Length) != 0)
                {
                    throw new FormatException(Error("Expected '" + literal + "'."));
                }

                _index += literal.Length;
            }
        }
    }
}
