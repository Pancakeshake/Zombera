using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Minimal JSON reader for the lot-layout templates. The house has no JSON package in this
    ///     assembly, and the template files are a fixed, tiny shape, so a tokenizer is smaller than a
    ///     reference and keeps the loader identical in the editor and the offline map run.
    /// </summary>
    internal sealed class TownTemplateJson
    {
        private readonly string _text;
        private int _at;

        private TownTemplateJson(string text)
        {
            _text = text;
        }

        public static object Parse(string text)
        {
            var reader = new TownTemplateJson(text);
            reader.SkipSpace();
            var value = reader.Value();
            reader.SkipSpace();
            if (reader._at != text.Length)
                throw new FormatException("trailing json at " + reader._at);
            return value;
        }

        private object Value()
        {
            if (_at >= _text.Length)
                throw new FormatException("json ended");
            var c = _text[_at];
            if (c == '{')
                return Object();
            if (c == '[')
                return Array();
            if (c == '"')
                return String();
            if (c == 't' && Take("true"))
                return true;
            if (c == 'f' && Take("false"))
                return false;
            if (c == 'n' && Take("null"))
                return null;
            return Number();
        }

        private Dictionary<string, object> Object()
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            _at++;
            SkipSpace();
            if (Peek('}'))
            {
                _at++;
                return result;
            }

            while (true)
            {
                SkipSpace();
                var key = String();
                SkipSpace();
                Expect(':');
                SkipSpace();
                result[key] = Value();
                SkipSpace();
                if (Peek(','))
                {
                    _at++;
                    continue;
                }

                Expect('}');
                return result;
            }
        }

        private List<object> Array()
        {
            var result = new List<object>();
            _at++;
            SkipSpace();
            if (Peek(']'))
            {
                _at++;
                return result;
            }

            while (true)
            {
                SkipSpace();
                result.Add(Value());
                SkipSpace();
                if (Peek(','))
                {
                    _at++;
                    continue;
                }

                Expect(']');
                return result;
            }
        }

        private string String()
        {
            Expect('"');
            var start = _at;
            var escaped = false;
            while (_at < _text.Length)
            {
                var c = _text[_at];
                if (c == '\\')
                {
                    escaped = true;
                    _at += 2;
                    continue;
                }

                if (c == '"')
                    break;
                _at++;
            }

            var raw = _text.Substring(start, _at - start);
            Expect('"');
            if (!escaped)
                return raw;
            var builder = new System.Text.StringBuilder(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] != '\\')
                {
                    builder.Append(raw[i]);
                    continue;
                }

                i++;
                builder.Append(raw[i] switch
                {
                    'n' => '\n', 't' => '\t', 'r' => '\r', 'b' => '\b', 'f' => '\f',
                    'u' => (char)int.Parse(raw.Substring(i + 1, 4), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture),
                    _ => raw[i]
                });
                if (raw[i] == 'u')
                    i += 4;
            }

            return builder.ToString();
        }

        private double Number()
        {
            var start = _at;
            while (_at < _text.Length)
            {
                var c = _text[_at];
                if (char.IsDigit(c) || c is '-' or '+' or '.' or 'e' or 'E')
                {
                    _at++;
                    continue;
                }

                break;
            }

            if (start == _at)
                throw new FormatException("json number expected at " + start);
            return double.Parse(_text.Substring(start, _at - start), NumberStyles.Float,
                CultureInfo.InvariantCulture);
        }

        private bool Take(string word)
        {
            if (_at + word.Length > _text.Length ||
                string.CompareOrdinal(_text, _at, word, 0, word.Length) != 0)
                return false;
            _at += word.Length;
            return true;
        }

        private bool Peek(char c) => _at < _text.Length && _text[_at] == c;

        private void Expect(char c)
        {
            if (!Peek(c))
                throw new FormatException("json expected '" + c + "' at " + _at);
            _at++;
        }

        private void SkipSpace()
        {
            while (_at < _text.Length && char.IsWhiteSpace(_text[_at]))
                _at++;
        }
    }
}
