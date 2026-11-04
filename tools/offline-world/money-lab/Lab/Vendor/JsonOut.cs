// Deterministic pretty JSON writer: fixed key order, invariant culture, '\n' line endings only.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.NpcDialogueLab.Lab
{
    public sealed class JsonOut
    {
        private readonly StringBuilder _builder = new StringBuilder(4096);
        private readonly Stack<bool> _first = new Stack<bool>();
        private bool _afterName;

        public JsonOut BeginObject()
        {
            WriteValuePrefix();
            _builder.Append('{');
            PushScope();
            return this;
        }

        public JsonOut EndObject()
        {
            PopScope('}');
            return this;
        }

        public JsonOut BeginArray()
        {
            WriteValuePrefix();
            _builder.Append('[');
            PushScope();
            return this;
        }

        public JsonOut EndArray()
        {
            PopScope(']');
            return this;
        }

        public JsonOut Name(string name)
        {
            WriteValuePrefix();
            WriteEscaped(name);
            _builder.Append(':');
            _afterName = true;
            return this;
        }

        public JsonOut Str(string value)
        {
            WriteValuePrefix();
            if (value == null)
            {
                _builder.Append("null");
            }
            else
            {
                WriteEscaped(value);
            }

            return this;
        }

        public JsonOut Int(int value)
        {
            WriteValuePrefix();
            _builder.Append(value.ToString(CultureInfo.InvariantCulture));
            return this;
        }

        /// <summary>Fixed-format double so the same numbers always produce the same bytes.</summary>
        public JsonOut Double(double value, string format)
        {
            WriteValuePrefix();
            _builder.Append(value.ToString(format, CultureInfo.InvariantCulture));
            return this;
        }

        public JsonOut Bool(bool value)
        {
            WriteValuePrefix();
            _builder.Append(value ? "true" : "false");
            return this;
        }

        public string Finish()
        {
            return _builder.ToString() + "\n";
        }

        private void PushScope()
        {
            _first.Push(true);
        }

        private void PopScope(char close)
        {
            bool empty = _first.Pop();
            if (!empty)
            {
                NewLine();
            }

            _builder.Append(close);
        }

        private void WriteValuePrefix()
        {
            if (_afterName)
            {
                _afterName = false;
                return;
            }

            if (_first.Count == 0)
            {
                return;
            }

            if (_first.Peek())
            {
                _first.Pop();
                _first.Push(false);
                NewLine();
                return;
            }

            _builder.Append(',');
            NewLine();
        }

        private void NewLine()
        {
            _builder.Append('\n');
            int depth = _first.Count;
            for (int i = 0; i < depth; i++)
            {
                _builder.Append("  ");
            }
        }

        private void WriteEscaped(string text)
        {
            _builder.Append('"');
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '"':
                        _builder.Append("\\\"");
                        break;
                    case '\\':
                        _builder.Append("\\\\");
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
                        if (c < 0x20)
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
