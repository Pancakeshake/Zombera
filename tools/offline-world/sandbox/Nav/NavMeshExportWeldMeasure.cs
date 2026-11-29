// NavMeshExportWeldMeasure.cs — the MEASURE-ONLY view of the weld (brief 67).
//
// The 0.1% near-merge guard can only be sized from the DISTANCE distribution of the near merges, and a
// merge count alone cannot supply it. This records, for every near merge, the max-axis distance to the
// cell's FIRST vertex (the vertex the weld actually keeps), buckets it, splits Y-only from XZ, and counts
// per tile. It is a pure observer: WeldMeasured() welds exactly as Weld() does, so the measure can never
// change the welded bytes, and nothing here throws or touches the budget.
//
// The renderer is deterministic on purpose: '\n' endings, invariant F6 distances and ordinal ordering, so
// the probe report and the sandbox selftest compare the same text on any culture.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Sandbox.Nav
{
    /// <summary>Counts and distances of the weld's NEAR merges. One instance per measured weld.</summary>
    internal sealed class NavWeldMeasure
    {
        /// <summary>The max-axis buckets, in order. DIST is inclusive on the upper bound.</summary>
        public static readonly string[] BucketLabels =
        {
            "(1e-4,1e-3]", "(1e-3,2e-3]", "(2e-3,5e-3]", "(5e-3,1e-2]"
        };

        public int InputVertices;
        public int ExactMerges;
        public int NearMerges;

        public readonly long[] Buckets = new long[4];
        public readonly long[] YOnlyBuckets = new long[4];
        public readonly long[] XzBuckets = new long[4];

        /// <summary>Distances above 1e-2 m. A same-cell pair should never land here; reported, not hidden.</summary>
        public long AboveBucket;

        public long YOnlyAbove;
        public long XzAbove;
        public int YOnlyNear;
        public int XzNear;
        public double MaxDistanceMeters;
        public double YOnlyMaxDistanceMeters;
        public double XzMaxDistanceMeters;

        private readonly Dictionary<(short X, short Z), int> _tileNear = new();

        /// <summary>Records one near merge against the cell's first vertex and the source tile that emitted it.</summary>
        public void AddNearMerge(NavVertex vertex, NavVertex first, short tileX, short tileZ)
        {
            var dx = Math.Abs((double)vertex.X - first.X);
            var dy = Math.Abs((double)vertex.Y - first.Y);
            var dz = Math.Abs((double)vertex.Z - first.Z);
            var distance = Math.Max(dx, Math.Max(dy, dz));
            var bucket = BucketOf(distance);
            if (distance > MaxDistanceMeters) MaxDistanceMeters = distance;

            var yOnly = dx <= NavMeshExportFormat.WeldExactToleranceMeters
                        && dz <= NavMeshExportFormat.WeldExactToleranceMeters;
            if (yOnly)
            {
                YOnlyNear++;
                if (distance > YOnlyMaxDistanceMeters) YOnlyMaxDistanceMeters = distance;
                if (bucket < Buckets.Length) YOnlyBuckets[bucket]++;
                else YOnlyAbove++;
            }
            else
            {
                XzNear++;
                if (distance > XzMaxDistanceMeters) XzMaxDistanceMeters = distance;
                if (bucket < Buckets.Length) XzBuckets[bucket]++;
                else XzAbove++;
            }

            if (bucket < Buckets.Length) Buckets[bucket]++;
            else AboveBucket++;

            _tileNear.TryGetValue((tileX, tileZ), out var count);
            _tileNear[(tileX, tileZ)] = count + 1;
        }

        /// <summary>0..3 for the four documented buckets, 4 for anything above 1e-2 m.</summary>
        private static int BucketOf(double distance)
        {
            if (distance <= 1e-3) return 0;
            if (distance <= 2e-3) return 1;
            if (distance <= 5e-3) return 2;
            if (distance <= 1e-2) return 3;
            return 4;
        }

        /// <summary>The report text. Deterministic and culture-free; every line ends with '\n'.</summary>
        public string Render()
        {
            var builder = new StringBuilder(640);
            builder.Append("weld inputVertices=").Append(InputVertices)
                .Append(" exactMerges=").Append(ExactMerges)
                .Append(" nearMerges=").Append(NearMerges).Append('\n');

            builder.Append("weld histogram maxAxisMeters");
            AppendBuckets(builder, Buckets, AboveBucket);
            builder.Append(" max=").Append(Meters(MaxDistanceMeters)).Append('\n');

            AppendAxis(builder, "Y-only", YOnlyNear, YOnlyBuckets, YOnlyAbove, YOnlyMaxDistanceMeters);
            AppendAxis(builder, "XZ", XzNear, XzBuckets, XzAbove, XzMaxDistanceMeters);

            var top = new List<KeyValuePair<(short X, short Z), int>>(_tileNear.Count);
            foreach (var pair in _tileNear)
                if (pair.Value > 0) top.Add(pair);
            top.Sort((a, b) =>
            {
                var count = b.Value.CompareTo(a.Value);
                if (count != 0) return count;
                var x = a.Key.X.CompareTo(b.Key.X);
                return x != 0 ? x : a.Key.Z.CompareTo(b.Key.Z);
            });

            if (top.Count == 0)
            {
                builder.Append("weld top tiles: none\n");
                return builder.ToString();
            }

            builder.Append("weld top tiles nearMerges:\n");
            var shown = Math.Min(10, top.Count);
            for (var index = 0; index < shown; index++)
            {
                builder.Append("  tile (").Append(top[index].Key.X).Append(',')
                    .Append(top[index].Key.Z).Append(") near=").Append(top[index].Value).Append('\n');
            }

            return builder.ToString();
        }

        private static void AppendAxis(StringBuilder builder, string name, int near, long[] buckets,
            long above, double maxDistance)
        {
            builder.Append("weld axis ").Append(name).Append(" near=").Append(near);
            AppendBuckets(builder, buckets, above);
            builder.Append(" max=").Append(Meters(maxDistance)).Append('\n');
        }

        private static void AppendBuckets(StringBuilder builder, long[] buckets, long above)
        {
            for (var index = 0; index < BucketLabels.Length; index++)
            {
                builder.Append(' ').Append(BucketLabels[index]).Append('=')
                    .Append(index < buckets.Length ? buckets[index] : 0L);
            }

            builder.Append(" above=").Append(above);
        }

        private static string Meters(double value)
        {
            return value.ToString("0.000000", CultureInfo.InvariantCulture);
        }
    }
}
