// Small statistics helpers shared by the runs (all deterministic, no culture-sensitive formatting).
using System;
using System.Collections.Generic;

namespace Zombera.NpcDialogueLab.Lab
{
    public static class Stats
    {
        public static int[] Sorted(IReadOnlyList<int> values)
        {
            var copy = new int[values.Count];
            for (int i = 0; i < values.Count; i++)
            {
                copy[i] = values[i];
            }

            Array.Sort(copy);
            return copy;
        }

        /// <summary>Nearest-rank percentile, matching the definition written in report.md.</summary>
        public static int Percentile(int[] sorted, int percent)
        {
            if (sorted.Length == 0)
            {
                return 0;
            }

            int rank = (int)Math.Ceiling(percent / 100.0 * sorted.Length);
            int index = Math.Max(0, Math.Min(sorted.Length - 1, rank - 1));
            return sorted[index];
        }

        public static double Mean(IReadOnlyList<int> values)
        {
            if (values.Count == 0)
            {
                return 0.0;
            }

            long sum = 0;
            for (int i = 0; i < values.Count; i++)
            {
                sum += values[i];
            }

            return (double)sum / values.Count;
        }

        public static double Share(int count, int total)
        {
            return total <= 0 ? 0.0 : (double)count / total;
        }
    }
}
