// R09 duplicates: exact text, normalised text, same first four normalised words, and character
// trigram Jaccard >= 0.8. Each line is compared only against earlier lines, so a group of N yields
// N-1 findings rather than N*(N-1) pairs.
using System;
using System.Collections.Generic;

namespace NpcDialogue.Validator
{
    public static class DuplicateFinder
    {
        private const double TrigramThreshold = 0.8;

        /// <summary>Reasons indexed by line position; null when the line is not a duplicate.</summary>
        public static string[] Find(List<CorpusLine> lines)
        {
            var reasons = new string[lines.Count];
            var exact = new Dictionary<string, CorpusLine>(StringComparer.Ordinal);
            var normalised = new Dictionary<string, CorpusLine>(StringComparer.Ordinal);
            var firstFour = new Dictionary<string, CorpusLine>(StringComparer.Ordinal);
            var trigrams = new int[lines.Count][];

            for (int i = 0; i < lines.Count; i++)
            {
                CorpusLine line = lines[i];
                if (string.IsNullOrEmpty(line.Text))
                {
                    continue;
                }

                string normalized = TextNormalizer.Normalize(line.Text);
                AddReason(reasons, i, Match(exact, line.Text, line, "exact text"));
                AddReason(reasons, i, Match(normalised, normalized, line, "normalised text"));

                string prefix = TextNormalizer.FirstFourWords(normalized);
                if (prefix != null)
                {
                    AddReason(reasons, i, Match(firstFour, prefix, line, "same first 4 normalised words"));
                }

                trigrams[i] = TextNormalizer.Trigrams(normalized);
                string best = FindTrigramMatch(lines, trigrams, i);
                if (best != null)
                {
                    AddReason(reasons, i, best);
                }
            }

            return reasons;
        }

        private static string Match(Dictionary<string, CorpusLine> map, string key, CorpusLine line, string label)
        {
            CorpusLine first;
            if (map.TryGetValue(key, out first))
            {
                return label + " as " + first.Id + " (" + first.File + ")";
            }

            map[key] = line;
            return null;
        }

        private static string FindTrigramMatch(List<CorpusLine> lines, int[][] trigrams, int index)
        {
            int[] current = trigrams[index];
            if (current == null || current.Length == 0)
            {
                return null;
            }

            for (int j = 0; j < index; j++)
            {
                int[] candidate = trigrams[j];
                if (!SimilarSize(candidate, current))
                {
                    continue;
                }

                double score = TextNormalizer.Jaccard(candidate, current);
                if (score >= TrigramThreshold)
                {
                    return "trigram Jaccard " + score.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) +
                           " with " + lines[j].Id + " (" + lines[j].File + ")";
                }
            }

            return null;
        }

        private static bool SimilarSize(int[] candidate, int[] current)
        {
            if (candidate == null || candidate.Length == 0)
            {
                return false;
            }

            double ratio = (double)candidate.Length / current.Length;
            return ratio >= 0.75 && ratio <= 1.34;
        }

        private static void AddReason(string[] reasons, int index, string reason)
        {
            if (reason == null)
            {
                return;
            }

            reasons[index] = reasons[index] == null ? reason : reasons[index] + "; " + reason;
        }
    }
}
