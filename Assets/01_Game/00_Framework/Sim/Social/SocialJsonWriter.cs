// Deterministic JSON writer: fixed member order (caller order), invariant culture, '\n' line endings.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Social
{
    public sealed class SocialJsonWriter
    {
        private const string Indent = "  ";

        private readonly StringBuilder _builder = new StringBuilder(1024);
        private readonly List<bool> _hasItems = new List<bool>(8);
        private int _depth;
        private bool _afterName;

        public void BeginObject()
        {
            BeforeValue();
            _builder.Append('{');
            _hasItems.Add(false);
            _depth++;
        }

        public void EndObject()
        {
            CloseContainer('}');
        }

        public void BeginArray()
        {
            BeforeValue();
            _builder.Append('[');
            _hasItems.Add(false);
            _depth++;
        }

        public void EndArray()
        {
            CloseContainer(']');
        }

        public void WriteName(string name)
        {
            BeforeValue();
            WriteQuoted(name);
            _builder.Append(": ");
            _afterName = true;
        }

        public void WriteValue(string value)
        {
            BeforeValue();
            WriteQuoted(value);
        }

        public void WriteValue(int value)
        {
            BeforeValue();
            _builder.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        public void WriteValue(bool value)
        {
            BeforeValue();
            _builder.Append(value ? "true" : "false");
        }

        public void WriteNull()
        {
            BeforeValue();
            _builder.Append("null");
        }

        public void WriteValue(float value)
        {
            BeforeValue();
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                _builder.Append('0');
                return;
            }

            _builder.Append(value.ToString("R", CultureInfo.InvariantCulture));
        }

        public void WriteNumberLiteral(int value)
        {
            BeforeValue();
            _builder.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        public string ToJson()
        {
            return _builder.ToString();
        }

        public void Clear()
        {
            _builder.Length = 0;
            _hasItems.Clear();
            _depth = 0;
            _afterName = false;
        }

        private void CloseContainer(char close)
        {
            if (_hasItems.Count == 0)
            {
                throw new InvalidOperationException("No open container to close.");
            }

            int last = _hasItems.Count - 1;
            bool hadItems = _hasItems[last];
            _hasItems.RemoveAt(last);
            _depth--;
            if (hadItems)
            {
                NewLine();
            }

            _builder.Append(close);
            _afterName = false;
        }

        private void BeforeValue()
        {
            if (_afterName)
            {
                _afterName = false;
                return;
            }

            if (_hasItems.Count > 0)
            {
                int last = _hasItems.Count - 1;
                if (_hasItems[last])
                {
                    _builder.Append(',');
                }

                _hasItems[last] = true;
                NewLine();
            }
        }

        private void NewLine()
        {
            _builder.Append('\n');
            for (int i = 0; i < _depth; i++)
            {
                _builder.Append(Indent);
            }
        }

        private void WriteQuoted(string value)
        {
            if (value == null)
            {
                _builder.Append("null");
                return;
            }

            _builder.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"':
                        _builder.Append("\\\"");
                        break;
                    case '\\':
                        _builder.Append("\\\\");
                        break;
                    case '\b':
                        _builder.Append("\\b");
                        break;
                    case '\f':
                        _builder.Append("\\f");
                        break;
                    case '\n':
                        _builder.Append("\\n");
                        break;
                    case '\r':
                        _builder.Append("\\r");
                        break;
                    case '\t':
                        _builder.Append("\\t");
                        break;
                    default:
                        if (c < ' ')
                        {
                            _builder.Append("\\u");
                            _builder.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            _builder.Append(c);
                        }

                        break;
                }
            }

            _builder.Append('"');
        }
    }
}
