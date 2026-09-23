#if UNITY_EDITOR
// BlendTransitionScan.cs
// Turns one alphamap row into transition statistics. Separated from the probe so the arithmetic can be
// read and changed without touching report formatting, and so WorldProbeCatalog.PaintBlend.cs stays
// inside the 500-line rule.
//
// The three numbers this exists to produce, none of which a render can give you:
//   * 10-90% crossfade width of the pair that swaps dominance - the actual ramp width, in texels;
//   * intermediate texels per transition - 0 means a binary mask, N means a real gradient;
//   * HOW MANY layers hold simultaneous partial weight at one texel, and how many of those are the
//     same family. That last one is the sparkle exposure: a mush of five grass layers at 0.1-0.33
//     cannot be blended linearly without their pale speckle mixing, which is why linear blending was
//     tried and reverted, and it is also the field height blending collapses into a per-texel winner.

using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    /// <summary>Accumulated transition statistics for one probe run.</summary>
    internal sealed class BlendTransitionScan
    {
        /// <summary>Weight band that counts as "held at partial weight" rather than owned or absent.</summary>
        private const float PartialLow = 0.05f;

        private const float PartialHigh = 0.95f;

        /// <summary>Bucket ceiling; anything wider lands in the last bucket rather than being dropped.</summary>
        private const int WidthBucketCap = 256;

        private readonly Dictionary<int, int> _crossfade = new();
        private readonly Dictionary<int, int> _width1090 = new();
        private readonly Dictionary<int, int> _partialLayers = new();
        private readonly Dictionary<int, int> _sameFamily = new();
        private readonly Dictionary<int, int> _distinctFamilies = new();
        private readonly Dictionary<int, int> _step = new();
        private readonly Dictionary<long, int> _pairs = new();
        private readonly int[] _incoming;
        private readonly float[] _weightSum;
        private readonly int[] _weightPresent;
        private readonly string[] _names;

        /// <summary>One counter per <see cref="LayerFamily"/> member; reused per texel, never allocated.</summary>
        private readonly int[] _familyCounts = new int[FamilySlots];

        private const int FamilySlots = 7;

        public BlendTransitionScan(int layers, string[] names)
        {
            _incoming = new int[Mathf.Max(1, layers)];
            _weightSum = new float[_incoming.Length];
            _weightPresent = new int[_incoming.Length];
            _names = names;
        }

        public int Events { get; private set; }
        public int HardCuts { get; private set; }
        public int Unresolved { get; private set; }
        public float MaxStep { get; private set; }
        public long Texels { get; private set; }

        /// <summary>Largest number of same-family layers seen at partial weight in one texel.</summary>
        public int MaxSameFamily { get; private set; }

        public void AddRow(float[,,] band, int width, int layers, float metresPerTexel, int[] dominant)
        {
            var usable = Mathf.Min(layers, _incoming.Length);
            for (var x = 0; x < width; x++)
            {
                AccumulateTexel(band, x, usable, dominant);
            }

            Texels += width;
            for (var x = 1; x < width; x++)
            {
                if (dominant[x] != dominant[x - 1])
                    AddEvent(band, width, x, dominant[x - 1], dominant[x], metresPerTexel);
            }
        }

        /// <summary>
        ///     Per-texel layer census. <c>partial</c> is the many-layer-mush measure; <c>sameFamily</c> is the
        ///     sparkle exposure - how many members of ONE family are blended together, which is what turns
        ///     pale speckled grass albedo into white sparkle under a linear blend. Both are properties of the
        ///     PAINT and are independent of how it renders.
        /// </summary>
        private void AccumulateTexel(float[,,] band, int x, int layers, int[] dominant)
        {
            var best = 0;
            var bestWeight = -1f;
            var partial = 0;
            for (var f = 0; f < FamilySlots; f++)
                _familyCounts[f] = 0;

            for (var layer = 0; layer < layers; layer++)
            {
                var weight = band[0, x, layer];
                if (weight > bestWeight)
                {
                    bestWeight = weight;
                    best = layer;
                }

                _weightSum[layer] += weight;
                if (weight <= PartialLow)
                    continue;
                _weightPresent[layer]++;
                if (weight >= PartialHigh)
                    continue;
                partial++;
                var slot = (int)LayerFamilyOf(layer);
                if (slot >= 0 && slot < FamilySlots)
                    _familyCounts[slot]++;
            }

            dominant[x] = best;
            Count(_partialLayers, Mathf.Min(WidthBucketCap, partial));

            var worstFamily = 0;
            var distinctFamilies = 0;
            for (var f = 0; f < FamilySlots; f++)
            {
                var count = _familyCounts[f];
                if (count == 0)
                    continue;
                distinctFamilies++;
                if (count > worstFamily)
                    worstFamily = count;
            }

            Count(_sameFamily, worstFamily);
            Count(_distinctFamilies, distinctFamilies);
            if (worstFamily > MaxSameFamily)
                MaxSameFamily = worstFamily;
        }

        /// <summary>
        ///     Measures the transition between texels <paramref name="x"/>-1 and <paramref name="x"/>.
        ///     Two independent readings are taken because they fail differently: the intermediate-texel
        ///     count catches a BINARY mask (it scores 0), and the 10-90% width catches a ramp that is
        ///     too narrow or too wide for the distance it is seen from.
        /// </summary>
        private void AddEvent(float[,,] band, int width, int x, int prev, int next, float metresPerTexel)
        {
            var left = x - 1;
            var right = x;
            while (left - 1 >= 0 && IsIntermediate(band, left - 1, prev, next))
                left--;
            while (right + 1 < width && IsIntermediate(band, right + 1, prev, next))
                right++;

            var intermediates = 0;
            for (var t = left; t <= right; t++)
            {
                if (IsIntermediate(band, t, prev, next))
                    intermediates++;
            }

            var step = MaxStepAcross(band, width, left, right, prev, next);
            Events++;
            if (intermediates <= 1)
                HardCuts++;
            if (step > MaxStep)
                MaxStep = step;

            Count(_crossfade, Mathf.Min(WidthBucketCap, intermediates));
            Count(_step, Mathf.Clamp(Mathf.RoundToInt(step * 100f / 5f), 0, 20));
            Count(_pairs, ((long)prev << 8) | (uint)next);
            _incoming[next]++;

            var width1090 = Measure1090Width(band, width, x, prev, next, out var resolved);
            if (resolved)
                Count(_width1090, Mathf.Min(WidthBucketCap, width1090));
            else
                Unresolved++;
        }

        /// <summary>
        ///     Ramp width of the PAIR, using the normalised mix <c>t = wNext / (wPrev + wNext)</c>. Immune
        ///     to unrelated layers, which the intermediate-texel count is not: a third layer sitting at
        ///     0.2 across the whole neighbourhood inflates that count without any pair blending.
        /// </summary>
        private static int Measure1090Width(
            float[,,] band, int width, int x, int prev, int next, out bool resolved)
        {
            resolved = false;
            var lo = x - 1;
            var hi = x;
            while (lo - 1 >= 0 && PairSum(band, lo - 1, prev, next) > 1e-4f)
                lo--;
            while (hi + 1 < width && PairSum(band, hi + 1, prev, next) > 1e-4f)
                hi++;

            var firstTen = -1;
            var lastNinety = -1;
            for (var t = lo; t <= hi; t++)
            {
                var sum = PairSum(band, t, prev, next);
                if (sum <= 1e-4f)
                    continue;
                var mix = band[0, t, next] / sum;
                if (firstTen < 0 && mix >= 0.1f)
                    firstTen = t;
                if (mix >= 0.9f)
                    lastNinety = t;
            }

            if (firstTen < 0 || lastNinety < 0 || lastNinety < firstTen)
                return 0;
            resolved = true;
            return lastNinety - firstTen + 1;
        }

        private static float PairSum(float[,,] band, int x, int prev, int next) =>
            band[0, x, prev] + band[0, x, next];

        private static bool IsIntermediate(float[,,] band, int x, int prev, int next)
        {
            var a = band[0, x, prev];
            var b = band[0, x, next];
            return (a > PartialLow && a < PartialHigh) || (b > PartialLow && b < PartialHigh);
        }

        private static float MaxStepAcross(float[,,] band, int width, int left, int right, int prev, int next)
        {
            var max = 0f;
            var from = Mathf.Max(1, left);
            var to = Mathf.Min(right, width - 1);
            for (var t = from; t <= to; t++)
            {
                var deltaPrev = Mathf.Abs(band[0, t, prev] - band[0, t - 1, prev]);
                var deltaNext = Mathf.Abs(band[0, t, next] - band[0, t - 1, next]);
                var delta = Mathf.Max(deltaPrev, deltaNext);
                if (delta > max)
                    max = delta;
            }

            return max;
        }

        // ---------------------------------------------------------------- accessors

        public float WeightShare(int layer)
        {
            if (layer < 0 || layer >= _weightSum.Length || Texels == 0)
                return 0f;
            return _weightSum[layer] / Texels;
        }

        public float PresenceShare(int layer)
        {
            if (layer < 0 || layer >= _weightPresent.Length || Texels == 0)
                return 0f;
            return _weightPresent[layer] / (float)Texels;
        }

        public float InfraPresenceShare()
        {
            var sum = 0f;
            for (var layer = WorldSurfacePalette.InfrastructureMinIndex;
                 layer <= WorldSurfacePalette.InfrastructureMaxIndex;
                 layer++)
            {
                sum += PresenceShare(layer);
            }

            return sum;
        }

        public string LayerLabel(int layer)
        {
            if (_names != null && layer >= 0 && layer < _names.Length && !string.IsNullOrEmpty(_names[layer]))
                return layer + ":" + _names[layer];
            return layer.ToString();
        }

        public string DescribeCrossfade() => DescribeWidthBuckets(
            "intermediate texels per transition (0-1 = binary mask)",
            _crossfade);

        public string DescribeWidth1090() => DescribeWidthBuckets(
            "pair 10-90% crossfade width ('no resolved crossfade' = the pair never separates)", _width1090);

        /// <summary>
        ///     Width histograms are bucketed, not printed per integer. A mush of four partial-weight layers
        ///     produces a near-continuous spread of apparent widths, and 240 rows of it reads as noise while
        ///     hiding the only thing that matters: whether the mass sits at "no gradient" or at "no boundary".
        /// </summary>
        private static string DescribeWidthBuckets(string heading, Dictionary<int, int> source)
        {
            var bounds = new[] { 1, 2, 5, 10, 20, 40, 80, 160, 255 };
            var totals = new int[bounds.Length + 1];
            var sum = 0;
            foreach (var pair in source)
            {
                totals[BucketOf(pair.Key, bounds)] += pair.Value;
                sum += pair.Value;
            }

            var builder = new System.Text.StringBuilder();
            builder.AppendLine(heading + ":");
            var running = 0;
            for (var i = 0; i < totals.Length; i++)
            {
                if (totals[i] == 0)
                    continue;
                running += totals[i];
                builder.AppendLine("  " + BucketLabel(i, bounds) + " -> " + totals[i] +
                                   "  (" + (100f * running / Mathf.Max(1, sum)).ToString("F1") + "% cumulative)");
            }

            return builder.ToString();
        }

        private static int BucketOf(int value, int[] bounds)
        {
            for (var i = 0; i < bounds.Length; i++)
            {
                if (value <= bounds[i])
                    return i;
            }

            return bounds.Length;
        }

        private static string BucketLabel(int index, int[] bounds)
        {
            if (index == 0)
                return "1 texel     ";
            if (index >= bounds.Length)
                return "> " + bounds[bounds.Length - 1] + " texels  ";
            var low = bounds[index - 1] + 1;
            var high = bounds[index];
            return (low + "-" + high + " texels").PadRight(12);
        }

        public string DescribePartialLayers() =>
            DescribeHistogram("layers at partial weight (0.05-0.95) in one texel", _partialLayers, 0f);

        public string DescribeSameFamily() =>
            DescribeHistogram("MOST layers of one single family at partial weight in one texel", _sameFamily, 0f);

        public string DescribeDistinctFamilies() =>
            DescribeHistogram("distinct families at partial weight in one texel", _distinctFamilies, 0f);

        public string DescribeSteps()
        {
            var builder = new System.Text.StringBuilder();
            builder.AppendLine("largest single-texel weight step per transition (5% bands):");
            var keys = SortedKeys(_step);
            for (var i = 0; i < keys.Count; i++)
                builder.AppendLine("  " + (keys[i] * 5) + "%+ -> " + _step[keys[i]]);
            return builder.ToString();
        }

        public string TopIncoming()
        {
            var ranked = new List<KeyValuePair<int, int>>();
            for (var layer = 0; layer < _incoming.Length; layer++)
            {
                if (_incoming[layer] > 0)
                    ranked.Add(new KeyValuePair<int, int>(layer, _incoming[layer]));
            }

            ranked.Sort(static (a, b) => b.Value.CompareTo(a.Value));
            var builder = new System.Text.StringBuilder();
            for (var i = 0; i < ranked.Count && i < 10; i++)
                builder.AppendLine("  " + LayerLabel(ranked[i].Key) + " took over " + ranked[i].Value + "x");
            return builder.ToString();
        }

        public string TopPairs()
        {
            var ranked = new List<KeyValuePair<long, int>>(_pairs);
            ranked.Sort(static (a, b) => b.Value.CompareTo(a.Value));
            var builder = new System.Text.StringBuilder();
            for (var i = 0; i < ranked.Count && i < 10; i++)
            {
                var prev = (int)(ranked[i].Key >> 8);
                var next = (int)(ranked[i].Key & 0xFF);
                builder.AppendLine("  " + LayerLabel(prev) + " -> " + LayerLabel(next) +
                                   "  x" + ranked[i].Value);
            }

            return builder.ToString();
        }

        public string DescribePresence(int layers)
        {
            var ranked = new List<KeyValuePair<int, float>>();
            for (var layer = 0; layer < layers; layer++)
            {
                var presence = PresenceShare(layer);
                if (presence > 0.0005f)
                    ranked.Add(new KeyValuePair<int, float>(layer, presence));
            }

            ranked.Sort(static (a, b) => b.Value.CompareTo(a.Value));
            var builder = new System.Text.StringBuilder();
            for (var i = 0; i < ranked.Count && i < 16; i++)
            {
                builder.AppendLine("  " + LayerLabel(ranked[i].Key) + " present=" +
                                   (100f * ranked[i].Value).ToString("F2") +
                                   "% meanWeight=" + WeightShare(ranked[i].Key).ToString("F4"));
            }

            return builder.ToString();
        }

        private static string DescribeHistogram(
            string heading, Dictionary<int, int> source, float metresPerTexel)
        {
            var builder = new System.Text.StringBuilder();
            builder.AppendLine(heading + ":");
            var keys = SortedKeys(source);
            for (var i = 0; i < keys.Count; i++)
            {
                var metres = metresPerTexel > 0f
                    ? " (" + (keys[i] * metresPerTexel).ToString("F1") + "m)"
                    : string.Empty;
                builder.AppendLine("  " + keys[i] + metres + " -> " + source[keys[i]]);
            }

            return builder.ToString();
        }

        private static List<int> SortedKeys(Dictionary<int, int> source)
        {
            var keys = new List<int>(source.Keys);
            keys.Sort();
            return keys;
        }

        private static void Count(Dictionary<int, int> counts, int key)
        {
            counts.TryGetValue(key, out var existing);
            counts[key] = existing + 1;
        }

        private static void Count(Dictionary<long, int> counts, long key)
        {
            counts.TryGetValue(key, out var existing);
            counts[key] = existing + 1;
        }

        /// <summary>
        ///     Coarse family of a layer from its PALETTE semantic name. Used only to count how many
        ///     DIFFERENT families hold simultaneous partial weight at one texel - the measure of whether a
        ///     linear blend would mix visually incompatible textures (the documented 1.848% sparkle) or only
        ///     adjacent members of one family.
        ///     <para>
        ///     Names come from the shared palette helper, never from the terrain layer's texture name, so a
        ///     texture swap cannot silently reclassify a layer.
        ///     </para>
        /// </summary>
        private LayerFamily LayerFamilyOf(int layer)
        {
            if (layer >= WorldSurfacePalette.InfrastructureMinIndex &&
                layer <= WorldSurfacePalette.InfrastructureMaxIndex)
                return LayerFamily.Intersurface;
            var name = _names != null && layer >= 0 && layer < _names.Length ? _names[layer] : null;
            if (string.IsNullOrEmpty(name))
                return LayerFamily.Unknown;
            if (Contains(name, "Grass") || Contains(name, "Forest") || Contains(name, "Jungle") ||
                Contains(name, "Meadow"))
                return LayerFamily.Grass;
            if (Contains(name, "Sand"))
                return LayerFamily.Sand;
            if (Contains(name, "Cliff") || Contains(name, "Rock") || Contains(name, "Lava"))
                return LayerFamily.Rock;
            if (Contains(name, "Dirt") || Contains(name, "Mud"))
                return LayerFamily.Soil;
            if (Contains(name, "Snow") || Contains(name, "Ice") || Contains(name, "Frozen"))
                return LayerFamily.SnowIce;
            return LayerFamily.Unknown;
        }

        private static bool Contains(string value, string token) =>
            value.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0;

        private enum LayerFamily
        {
            Unknown = 0,
            Grass = 1,
            Sand = 2,
            Rock = 3,
            Soil = 4,
            SnowIce = 5,
            Intersurface = 6
        }
    }
}
#endif
