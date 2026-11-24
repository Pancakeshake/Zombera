#if UNITY_EDITOR
// Self-computed overlap gate: same pair order, SAT depth and banker's rounding as gate_from_parts.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private sealed class GateRow
        {
            public string Class;
            public double Depth;
        }

        private static (string, string) SortedPair(string first, string second)
        {
            return string.CompareOrdinal(first, second) <= 0 ? (first, second) : (second, first);
        }

        private static Dictionary<(string, string), GateRow> GateFromParts(List<RoofPart> parts)
        {
            var rows = new List<(double[] Lo, double[] Hi, RoofPart Part)>(parts.Count);
            foreach (var part in parts)
            {
                var (lo, hi) = WorldBox(part);
                rows.Add((lo, hi, part));
            }
            var ordered = rows.OrderBy(row => row.Lo[0]).ToList();
            var gate = new Dictionary<(string, string), GateRow>();
            for (var i = 0; i < ordered.Count; i++)
            {
                var (lo, hi, part) = ordered[i];
                for (var j = i + 1; j < ordered.Count; j++)
                {
                    var (olo, ohi, other) = ordered[j];
                    if (olo[0] > hi[0] + 1e-4) break;
                    if (olo[1] > hi[1] + 1e-4 || lo[1] > ohi[1] + 1e-4
                        || olo[2] > hi[2] + 1e-4 || lo[2] > ohi[2] + 1e-4) continue;
                    var depth = SatDepth(part, other);
                    if (depth < -1e-4) continue;
                    var key = SortedPair(part.Id ?? "", other.Id ?? "");
                    gate[key] = new GateRow
                    {
                        Class = depth > 0.002 ? "by-design" : "contact",
                        Depth = Math.Round(Math.Max(depth, 0.0), 6, MidpointRounding.ToEven),
                    };
                }
            }
            return gate;
        }
    }
}
#endif
