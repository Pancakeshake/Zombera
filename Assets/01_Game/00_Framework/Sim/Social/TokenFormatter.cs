// Formats a selected line's five tokens into one reused char buffer: formatted once per open, never per frame.
using System;

namespace Zombera.Social
{
    public sealed class TokenFormatter
    {
        private const int GrowthMargin = 128;

        private char[] _buffer;
        private int _length;

        public TokenFormatter(int capacity)
        {
            _buffer = new char[capacity < 64 ? 64 : capacity];
        }

        public TokenFormatter()
            : this(512)
        {
        }

        public int Length
        {
            get { return _length; }
        }

        public char[] Buffer
        {
            get { return _buffer; }
        }

        public bool TryFormat(string text, in DialogueTokenValues values)
        {
            _length = 0;
            if (string.IsNullOrEmpty(text))
            {
                return true;
            }

            EnsureCapacity(text.Length + GrowthMargin);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c != DialogueTokens.OpenBrace)
                {
                    Append(c);
                    continue;
                }

                DialogueToken token;
                int closeIndex;
                if (!DialogueTokens.TryFindToken(text, i, out token, out closeIndex) || !AppendToken(token, in values))
                {
                    _length = 0;
                    return false;
                }

                i = closeIndex;
            }

            return true;
        }

        public string ToFormattedText()
        {
            return new string(_buffer, 0, _length);
        }

        public override string ToString()
        {
            return ToFormattedText();
        }

        private bool AppendToken(DialogueToken token, in DialogueTokenValues values)
        {
            switch (token)
            {
                case DialogueToken.Name:
                    return AppendText(values.Name);
                case DialogueToken.Npc:
                    return AppendText(values.Npc);
                case DialogueToken.Place:
                    return AppendText(values.Place);
                case DialogueToken.Item:
                    return AppendText(values.Item);
                case DialogueToken.Amount:
                    return values.HasAmount && AppendInt(values.Amount);
                default:
                    return false;
            }
        }

        private bool AppendText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            EnsureCapacity(_length + value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                _buffer[_length++] = value[i];
            }

            return true;
        }

        private bool AppendInt(int value)
        {
            if (value < 0)
            {
                return false;
            }

            if (value == 0)
            {
                Append('0');
                return true;
            }

            int digits = 0;
            int remaining = value;
            while (remaining > 0)
            {
                digits++;
                remaining /= 10;
            }

            EnsureCapacity(_length + digits);
            int writeIndex = _length + digits - 1;
            remaining = value;
            while (remaining > 0)
            {
                _buffer[writeIndex--] = (char)('0' + remaining % 10);
                remaining /= 10;
            }

            _length += digits;
            return true;
        }

        private void Append(char c)
        {
            EnsureCapacity(_length + 1);
            _buffer[_length++] = c;
        }

        private void EnsureCapacity(int required)
        {
            if (_buffer.Length >= required)
            {
                return;
            }

            int size = _buffer.Length;
            while (size < required)
            {
                size *= 2;
            }

            var grown = new char[size];
            Array.Copy(_buffer, grown, _length);
            _buffer = grown;
        }
    }
}
