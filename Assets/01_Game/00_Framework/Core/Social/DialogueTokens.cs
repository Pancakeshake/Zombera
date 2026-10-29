// The five PLAN 8 tokens: {name} {npc} {place} {item} {amount}. Scanner is allocation-free; a missing value skips the line.
using System;

namespace Zombera.Social
{
    public struct DialogueTokenValues
    {
        public string Name;
        public string Npc;
        public string Place;
        public string Item;
        public bool HasAmount;
        public int Amount;

        public bool Has(DialogueToken token)
        {
            switch (token)
            {
                case DialogueToken.Name:
                    return !string.IsNullOrEmpty(Name);
                case DialogueToken.Npc:
                    return !string.IsNullOrEmpty(Npc);
                case DialogueToken.Place:
                    return !string.IsNullOrEmpty(Place);
                case DialogueToken.Item:
                    return !string.IsNullOrEmpty(Item);
                case DialogueToken.Amount:
                    return HasAmount;
                default:
                    return false;
            }
        }
    }

    public static class DialogueTokens
    {
        public const char OpenBrace = '{';
        public const char CloseBrace = '}';

        public static bool IsSatisfied(string text, in DialogueTokenValues values)
        {
            if (string.IsNullOrEmpty(text))
            {
                return true;
            }

            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != OpenBrace)
                {
                    continue;
                }

                DialogueToken token;
                int closeIndex;
                if (!TryFindToken(text, i, out token, out closeIndex) || !values.Has(token))
                {
                    return false;
                }

                i = closeIndex;
            }

            return true;
        }

        /// <summary>Reads `{token}` starting at the open brace; false when malformed or the token is unknown.</summary>
        public static bool TryFindToken(string text, int openIndex, out DialogueToken token, out int closeIndex)
        {
            token = DialogueToken.None;
            closeIndex = openIndex;
            if (string.IsNullOrEmpty(text) || openIndex < 0 || openIndex >= text.Length || text[openIndex] != OpenBrace)
            {
                return false;
            }

            int end = text.IndexOf(CloseBrace, openIndex + 1);
            if (end < 0 || end - openIndex - 1 <= 0 || end - openIndex - 1 > 16)
            {
                return false;
            }

            token = MatchToken(text, openIndex + 1, end - openIndex - 1);
            if (token == DialogueToken.None)
            {
                return false;
            }

            closeIndex = end;
            return true;
        }

        private static DialogueToken MatchToken(string text, int start, int length)
        {
            switch (length)
            {
                case 3:
                    return Matches(text, start, "npc") ? DialogueToken.Npc : DialogueToken.None;
                case 4:
                    if (Matches(text, start, "name"))
                    {
                        return DialogueToken.Name;
                    }

                    return Matches(text, start, "item") ? DialogueToken.Item : DialogueToken.None;
                case 5:
                    return Matches(text, start, "place") ? DialogueToken.Place : DialogueToken.None;
                case 6:
                    return Matches(text, start, "amount") ? DialogueToken.Amount : DialogueToken.None;
                default:
                    return DialogueToken.None;
            }
        }

        private static bool Matches(string text, int start, string literal)
        {
            if (start + literal.Length > text.Length)
            {
                return false;
            }

            for (int i = 0; i < literal.Length; i++)
            {
                if (text[start + i] != literal[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
