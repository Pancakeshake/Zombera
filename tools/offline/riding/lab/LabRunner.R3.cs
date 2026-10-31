// R3 lab scenarios: heading-relative slope and the 50,000-point tree grid timing.
using System;
using System.Diagnostics;
using Zombera.Riding;

namespace Zombera.RidingLab
{
    internal sealed partial class LabRunner
    {
        private const int TreeCount = 50000;
        private const int TreeQueryCount = 200000;
        private const int TreeCheckCount = 2000;
        private const float TreeCellSize = 4f;
        private const float TreeRadius = 0.6f;

        private ScenarioResult HeadingSlopeScenario()
        {
            var result = New("headingslope", 0);
            const float slope = 30f;
            var radians = slope * (float)Math.PI / 180f;
            var normalX = (float)Math.Sin(radians);
            var normalY = (float)Math.Cos(radians);

            var flat = HeadingSlope.Degrees(0f, 1f, 0f, 0f);
            var uphill = HeadingSlope.Degrees(normalX, normalY, 0f, 270f);
            var downhill = HeadingSlope.Degrees(normalX, normalY, 0f, 90f);
            var sidehill = HeadingSlope.Degrees(normalX, normalY, 0f, 0f);
            var degenerate = HeadingSlope.Degrees(0f, 0f, 0f, 42f);

            result.Values["flat"] = flat;
            result.Values["uphill30"] = uphill;
            result.Values["downhill30"] = downhill;
            result.Values["sidehill30"] = sidehill;
            result.Values["degenerate"] = degenerate;

            Add(result, "headingslope.flat_is_zero", Math.Abs(flat) <= 1e-4, "flat=" + LabMath.Fmt(flat));
            Add(result, "headingslope.uphill_is_30", Math.Abs(uphill - 30.0) <= 1e-3,
                "uphill=" + LabMath.Fmt(uphill));
            Add(result, "headingslope.downhill_is_30", Math.Abs(downhill - 30.0) <= 1e-3,
                "downhill=" + LabMath.Fmt(downhill));
            Add(result, "headingslope.sidehill_is_zero", Math.Abs(sidehill) <= 1e-3,
                "sidehill=" + LabMath.Fmt(sidehill));
            Add(result, "headingslope.degenerate_is_zero", Math.Abs(degenerate) <= 1e-9,
                "degenerate=" + LabMath.Fmt(degenerate));
            return result;
        }

        private ScenarioResult TreeGridScenario()
        {
            var result = New("treegrid", 0);
            var xs = new float[TreeCount];
            var zs = new float[TreeCount];
            var seeded = new Random(47321);
            for (var i = 0; i < TreeCount; i++)
            {
                xs[i] = ((float)seeded.NextDouble() * 2000f) - 1000f;
                zs[i] = ((float)seeded.NextDouble() * 2000f) - 1000f;
            }

            var grid = new TreeGrid();
            var buildWatch = Stopwatch.StartNew();
            grid.Build(xs, zs, TreeCount, TreeCellSize);
            buildWatch.Stop();

            var queries = new Random(9821);
            for (var i = 0; i < 1000; i++)
            {
                grid.AnyWithin(((float)queries.NextDouble() * 2000f) - 1000f,
                    ((float)queries.NextDouble() * 2000f) - 1000f, TreeRadius);
            }

            var queryWatch = Stopwatch.StartNew();
            var hits = 0;
            for (var i = 0; i < TreeQueryCount; i++)
            {
                if (grid.AnyWithin(((float)queries.NextDouble() * 2000f) - 1000f,
                        ((float)queries.NextDouble() * 2000f) - 1000f, TreeRadius))
                {
                    hits++;
                }
            }

            queryWatch.Stop();

            var mismatches = 0;
            for (var i = 0; i < TreeCheckCount; i++)
            {
                var x = ((float)queries.NextDouble() * 2000f) - 1000f;
                var z = ((float)queries.NextDouble() * 2000f) - 1000f;
                if (grid.AnyWithin(x, z, TreeRadius) != BruteForceAny(xs, zs, x, z, TreeRadius)) mismatches++;
            }

            var buildMs = buildWatch.Elapsed.TotalMilliseconds;
            var queryNs = queryWatch.Elapsed.TotalMilliseconds * 1_000_000.0 / TreeQueryCount;
            result.Values["points"] = TreeCount;
            result.Values["gridCount"] = grid.Count;
            result.Values["buildMs"] = buildMs;
            result.Values["queryNs"] = queryNs;
            result.Values["queries"] = TreeQueryCount;
            result.Values["hits"] = hits;
            result.Values["checkMismatches"] = mismatches;

            Add(result, "treegrid.count_matches_input", grid.Count == TreeCount, "count=" + grid.Count);
            Add(result, "treegrid.queries_match_brute_force", mismatches == 0,
                "checked " + TreeCheckCount + ", mismatches=" + mismatches);
            Add(result, "treegrid.build_time_reported", buildMs > 0.0,
                "build " + LabMath.Fmt(buildMs) + " ms for " + TreeCount + " points");
            Add(result, "treegrid.query_time_reported", queryNs > 0.0,
                LabMath.Fmt(queryNs) + " ns/query over " + TreeQueryCount + " queries");
            return result;
        }

        private static bool BruteForceAny(float[] xs, float[] zs, float x, float z, float radius)
        {
            var radiusSquared = radius * radius;
            for (var i = 0; i < xs.Length; i++)
            {
                var deltaX = xs[i] - x;
                var deltaZ = zs[i] - z;
                if ((deltaX * deltaX) + (deltaZ * deltaZ) <= radiusSquared) return true;
            }

            return false;
        }
    }
}
