// Dependency-free JSON reader (PLAN.md §4): object -> Dictionary<string,object>, array -> List<object>,
// number -> double, string/bool/null as themselves. Errors carry the offending character offset.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Crafting
{
    public sealed class MiniJsonException : Exception
    {
        public int Offset { get; private set; }

        public MiniJsonException(string message, int offset)
            : base(message + " at character " + offset.ToString(CultureInfo.InvariantCulture))
        {
            Offset = offset;
        }
    }

    public static class MiniJson
    {
        public static object Parse(string text)
        {
            if (text == null)
            {
                throw new MiniJsonException("JSON text is null", 0);
            }

            var reader = new Reader(text);
            reader.SkipWhitespace();
            var value = reader.ReadValue();
            reader.SkipWhitespace();
            if (!reader.AtEnd)
            {
                throw new MiniJsonException("unexpected trailing content", reader.Index);
            }

            return value;
        }

        /// <summary>Minimal JSON string escaping used by the export writer.</summary>
        public static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "";
            }

            var builder = new StringBuilder(value.Length + 8);
            for (var i = 0; i < value.Length; i++)
            {
                AppendEscaped(builder, value[i]);
            }

            return builder.ToString();
        }

        private static void AppendEscaped(StringBuilder builder, char c)
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); return;
                case '\\': builder.Append("\\\\"); return;
                case '\b': builder.Append("\\b"); return;
                case '\f': builder.Append("\\f"); return;
                case '\n': builder.Append("\\n"); return;
                case '\r': builder.Append("\\r"); return;
                case '\t': builder.Append("\\t"); return;
                default:
                    if (c < ' ')
                    {
                        builder.Append("\\u");
                        builder.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        return;
                    }

                    builder.Append(c);
                    return;
            }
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

            public int Index
            {
                get { return _index; }
            }

            public bool AtEnd
            {
                get { return _index >= _text.Length; }
            }

            public void SkipWhitespace()
            {
                while (_index < _text.Length)
                {
                    var c = _text[_index];
                    if (c != ' ' && c != '\t' && c != '\n' && c != '\r')
                    {
                        return;
                    }

                    _index++;
                }
            }

            public object ReadValue()
            {
                if (AtEnd)
                {
                    throw new MiniJsonException("unexpected end of input", _index);
                }

                var c = _text[_index];
                switch (c)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': return ReadLiteral("true", true);
                    case 'f': return ReadLiteral("false", false);
                    case 'n': return ReadNull();
                    default: return ReadNumber();
                }
            }

            private Dictionary<string, object> ReadObject()
            {
                var result = new Dictionary<string, object>(StringComparer.Ordinal);
                _index++;
                SkipWhitespace();
                if (Peek() == '}')
                {
                    _index++;
                    return result;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (Peek() != '"')
                    {
                        throw new MiniJsonException("expected object key string", _index);
                    }

                    var key = ReadString();
                    SkipWhitespace();
                    Expect(':');
                    SkipWhitespace();
                    result[key] = ReadValue();
                    SkipWhitespace();
                    var next = Peek();
                    if (next == ',')
                    {
                        _index++;
                        SkipWhitespace();
                        if (Peek() == '}')
                        {
                            throw new MiniJsonException("trailing comma before '}'", _index);
                        }

                        continue;
                    }

                    if (next == '}')
                    {
                        _index++;
                        return result;
                    }

                    throw new MiniJsonException("expected ',' or '}'", _index);
                }
            }

            private List<object> ReadArray()
            {
                var result = new List<object>();
                _index++;
                SkipWhitespace();
                if (Peek() == ']')
                {
                    _index++;
                    return result;
                }

                while (true)
                {
                    SkipWhitespace();
                    result.Add(ReadValue());
                    SkipWhitespace();
                    var next = Peek();
                    if (next == ',')
                    {
                        _index++;
                        SkipWhitespace();
                        if (Peek() == ']')
                        {
                            throw new MiniJsonException("trailing comma before ']'", _index);
                        }

                        continue;
                    }

                    if (next == ']')
                    {
                        _index++;
                        return result;
                    }

                    throw new MiniJsonException("expected ',' or ']'", _index);
                }
            }

            private string ReadString()
            {
                _index++;
                var builder = new StringBuilder();
                while (_index < _text.Length)
                {
                    var c = _text[_index++];
                    if (c == '"')
                    {
                        return builder.ToString();
                    }

                    if (c == '\\')
                    {
                        builder.Append(ReadEscape());
                        continue;
                    }

                    if (c < ' ')
                    {
                        throw new MiniJsonException("control character in string", _index - 1);
                    }

                    builder.Append(c);
                }

                throw new MiniJsonException("unterminated string", _index);
            }

            private char ReadEscape()
            {
                if (_index >= _text.Length)
                {
                    throw new MiniJsonException("unterminated escape", _index);
                }

                var c = _text[_index++];
                switch (c)
                {
                    case '"': return '"';
                    case '\\': return '\\';
                    case '/': return '/';
                    case 'b': return '\b';
                    case 'f': return '\f';
                    case 'n': return '\n';
                    case 'r': return '\r';
                    case 't': return '\t';
                    case 'u': return ReadUnicode();
                    default: throw new MiniJsonException("invalid escape '\\" + c + "'", _index - 1);
                }
            }

            private char ReadUnicode()
            {
                if (_index + 4 > _text.Length)
                {
                    throw new MiniJsonException("truncated \\u escape", _index);
                }

                var hex = _text.Substring(_index, 4);
                int code;
                if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                {
                    throw new MiniJsonException("invalid \\u escape '" + hex + "'", _index);
                }

                _index += 4;
                return (char)code;
            }

            private object ReadLiteral(string literal, bool value)
            {
                if (string.CompareOrdinal(_text, _index, literal, 0, literal.Length) != 0)
                {
                    throw new MiniJsonException("invalid literal", _index);
                }

                _index += literal.Length;
                return value;
            }

            private object ReadNull()
            {
                if (string.CompareOrdinal(_text, _index, "null", 0, 4) != 0)
                {
                    throw new MiniJsonException("invalid literal", _index);
                }

                _index += 4;
                return null;
            }

            private double ReadNumber()
            {
                var start = _index;
                if (Peek() == '-')
                {
                    _index++;
                }

                ConsumeDigits();
                if (Peek() == '.')
                {
                    _index++;
                    ConsumeDigits();
                }

                if (Peek() == 'e' || Peek() == 'E')
                {
                    _index++;
                    if (Peek() == '+' || Peek() == '-')
                    {
                        _index++;
                    }

                    ConsumeDigits();
                }

                if (_index == start)
                {
                    throw new MiniJsonException("unexpected character '" + _text[_index] + "'", _index);
                }

                var token = _text.Substring(start, _index - start);
                double value;
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                {
                    throw new MiniJsonException("invalid number '" + token + "'", start);
                }

                return value;
            }

            private void ConsumeDigits()
            {
                while (_index < _text.Length && _text[_index] >= '0' && _text[_index] <= '9')
                {
                    _index++;
                }
            }

            private char Peek()
            {
                return _index < _text.Length ? _text[_index] : '\0';
            }

            private void Expect(char expected)
            {
                if (Peek() != expected)
                {
                    throw new MiniJsonException("expected '" + expected + "'", _index);
                }

                _index++;
            }
        }
    }
}
