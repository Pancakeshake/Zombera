// Lowercase-and-strip-punctuation normalisation used by R09 (identical to the schema note:
// "lowercase, strip punctuation"). Punctuation characters are REMOVED, not replaced by a space,
// so "don't" normalises to "dont" and matches the corpus duplicate groups the plan predicts.
using System;
using System.Text;

namespace NpcDialogue.Validator
{
    public static class TextNormalizer
    {
        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(text.Length);
            bool pendingSpace = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsLetterOrDigit(c))
                {
                    if (pendingSpace && builder.Length > 0)
                    {
                        builder.Append(' ');
                    }

                    pendingSpace = false;
                    builder.Append(char.ToLowerInvariant(c));
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = true;
                }
            }

            return builder.ToString();
        }

        /// <summary>Whitespace-separated word count of the ORIGINAL text (tokens count as one word).</summary>
        public static int WordCount(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            int count = 0;
            bool inWord = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (char.IsWhiteSpace(text[i]))
                {
                    inWord = false;
                    continue;
                }

                if (!inWord)
                {
                    inWord = true;
                    count++;
                }
            }

            return count;
        }

        /// <summary>First four normalised words, or null when the line has fewer than four.</summary>
        public static string FirstFourWords(string normalized)
        {
            if (string.IsNullOrEmpty(normalized))
            {
                return null;
            }

            int index = 0;
            for (int word = 0; word < 4; word++)
            {
                while (index < normalized.Length && normalized[index] == ' ')
                {
                    index++;
                }

                if (index >= normalized.Length)
                {
                    return null;
                }

                while (index < normalized.Length && normalized[index] != ' ')
                {
                    index++;
                }
            }

            return normalized.Substring(0, index);
        }

        /// <summary>Sorted, de-duplicated character trigrams of a normalised string.</summary>
        public static int[] Trigrams(string normalized)
        {
            if (string.IsNullOrEmpty(normalized) || normalized.Length < 3)
            {
                return Array.Empty<int>();
            }

            var values = new int[normalized.Length - 2];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = (normalized[i] << 16) | (normalized[i + 1] << 8) | normalized[i + 2];
            }

            Array.Sort(values);
            int unique = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (i == 0 || values[i] != values[i - 1])
                {
                    values[unique] = values[i];
                    unique++;
                }
            }

            if (unique == values.Length)
            {
                return values;
            }

            var trimmed = new int[unique];
            Array.Copy(values, trimmed, unique);
            return trimmed;
        }

        public static double Jaccard(int[] left, int[] right)
        {
            if (left.Length == 0 || right.Length == 0)
            {
                return 0.0;
            }

            int i = 0;
            int j = 0;
            int intersection = 0;
            while (i < left.Length && j < right.Length)
            {
                if (left[i] == right[j])
                {
                    intersection++;
                    i++;
                    j++;
                }
                else if (left[i] < right[j])
                {
                    i++;
                }
                else
                {
                    j++;
                }
            }

            int union = left.Length + right.Length - intersection;
            return union <= 0 ? 0.0 : (double)intersection / union;
        }
    }
}
