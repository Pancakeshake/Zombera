// R10 deny list. Two sections: [global] for every line, [seduce] only for option=seduce.
// Words are matched case-insensitively on whole words (the file is the single source of truth).
using System;
using System.Collections.Generic;
using System.IO;

namespace NpcDialogue.Validator
{
    public sealed class DenyList
    {
        private readonly HashSet<string> _global = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _seduce = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static DenyList Load(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("deny list not found: " + path);
            }

            var list = new DenyList();
            bool inSeduce = false;
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                if (line[0] == '[')
                {
                    inSeduce = ParseSection(line, path, i + 1);
                    continue;
                }

                if (inSeduce)
                {
                    list._seduce.Add(line);
                }
                else
                {
                    list._global.Add(line);
                }
            }

            return list;
        }

        private static bool ParseSection(string header, string path, int lineNumber)
        {
            if (string.Equals(header, "[seduce]", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(header, "[global]", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            throw new FormatException(path + ":" + lineNumber + ": unknown deny-list section '" + header + "'");
        }

        /// <summary>Denied words used by the text, in first-seen order and without duplicates.</summary>
        public List<string> Hits(string text, bool seduceOnly)
        {
            var hits = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return hits;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int index = 0;
            while (index < text.Length)
            {
                while (index < text.Length && !char.IsLetterOrDigit(text[index]))
                {
                    index++;
                }

                int start = index;
                while (index < text.Length && char.IsLetterOrDigit(text[index]))
                {
                    index++;
                }

                if (start == index)
                {
                    continue;
                }

                string word = text.Substring(start, index - start);
                bool denied = _global.Contains(word) || (seduceOnly && _seduce.Contains(word));
                if (denied && seen.Add(word))
                {
                    hits.Add(word.ToLowerInvariant());
                }
            }

            return hits;
        }
    }
}
