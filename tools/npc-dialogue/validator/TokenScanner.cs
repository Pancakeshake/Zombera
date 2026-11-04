// R05/R06/R07 token scanner. Walks the text once, reports malformed braces and unknown tokens,
// and records which of the five PLAN 8 tokens the line actually uses.
using System;
using System.Collections.Generic;
using Zombera.Social;

namespace NpcDialogue.Validator
{
    public sealed class TokenScanResult
    {
        public readonly List<string> Unknown = new List<string>();
        public readonly HashSet<DialogueToken> Used = new HashSet<DialogueToken>();
        public bool Unbalanced;

        public bool Uses(DialogueToken token)
        {
            return Used.Contains(token);
        }

        public bool UsesAny
        {
            get { return Used.Count > 0; }
        }
    }

    public static class TokenScanner
    {
        public static TokenScanResult Scan(string text)
        {
            var result = new TokenScanResult();
            if (string.IsNullOrEmpty(text))
            {
                return result;
            }

            if (Count(text, '{') != Count(text, '}'))
            {
                result.Unbalanced = true;
            }

            int index = 0;
            while (index < text.Length)
            {
                char c = text[index];
                if (c == '}')
                {
                    result.Unbalanced = true;
                    index++;
                    continue;
                }

                if (c != '{')
                {
                    index++;
                    continue;
                }

                int close = text.IndexOf('}', index + 1);
                int openAgain = text.IndexOf('{', index + 1);
                if (close < 0 || (openAgain >= 0 && openAgain < close))
                {
                    result.Unbalanced = true;
                    break;
                }

                string content = text.Substring(index + 1, close - index - 1);
                DialogueToken token;
                if (TryMap(content, out token))
                {
                    result.Used.Add(token);
                }
                else
                {
                    result.Unknown.Add(content);
                }

                index = close + 1;
            }

            return result;
        }

        public static bool TryMap(string content, out DialogueToken token)
        {
            token = DialogueToken.None;
            switch (content)
            {
                case "name": token = DialogueToken.Name; return true;
                case "npc": token = DialogueToken.Npc; return true;
                case "place": token = DialogueToken.Place; return true;
                case "item": token = DialogueToken.Item; return true;
                case "amount": token = DialogueToken.Amount; return true;
                default: return false;
            }
        }

        private static int Count(string text, char value)
        {
            int count = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == value)
                {
                    count++;
                }
            }

            return count;
        }
    }
}
