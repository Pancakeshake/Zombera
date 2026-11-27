using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Zombera.World.Roads
{
    public static partial class PartialCityRoadProfiles
    {
        // R130: the fixed 96 sweeps left junction heights unsettled. The stamp path repeats the
        // constraint sweeps until one whole pass moves no node by more than 5 cm.
        private const int SettleSweepCap = 1024;
        private const double SettleMeters = 0.05d;

        internal readonly struct SweepReport
        {
            public readonly int Sweeps;
            public readonly double ThirdMeters;
            public readonly double LastMeters;
            public readonly double ThirdSeconds;
            public readonly double Seconds;

            public SweepReport(int sweeps, double thirdMeters, double lastMeters, double thirdSeconds,
                double seconds)
            {
                Sweeps = sweeps;
                ThirdMeters = thirdMeters;
                LastMeters = lastMeters;
                ThirdSeconds = thirdSeconds;
                Seconds = seconds;
            }
        }

        private static SweepReport SweepToSettle(List<Constraint> constraints, double[] heights)
        {
            var before = new double[heights.Length];
            var watch = Stopwatch.StartNew();
            var third = 0d;
            var thirdSeconds = 0d;
            var last = double.MaxValue;
            var sweeps = 0;
            for (var step = 0; step < SettleSweepCap; step++)
            {
                Array.Copy(heights, before, heights.Length);
                var reverse = (step & 1) != 0;
                for (var i = 0; i < constraints.Count; i++)
                    constraints[reverse ? constraints.Count - i - 1 : i].Project(heights);
                last = MaxChange(heights, before);
                sweeps = step + 1;
                if (step == SmoothingSweeps - 1)
                {
                    third = last;
                    thirdSeconds = watch.Elapsed.TotalSeconds;
                }

                if (last < SettleMeters)
                    break;
            }

            watch.Stop();
            if (last >= SettleMeters)
                UnityEngine.Debug.LogWarning("[PartialCityRoadProfiles] junction heights did not settle in " +
                    SettleSweepCap + " sweeps; last sweep moved " + last.ToString("0.###") + " m.");
            return new SweepReport(sweeps, third, last, thirdSeconds, watch.Elapsed.TotalSeconds);
        }

        private static double MaxChange(double[] heights, double[] before)
        {
            var max = 0d;
            for (var i = 0; i < heights.Length; i++)
            {
                var delta = Math.Abs(heights[i] - before[i]);
                if (delta > max)
                    max = delta;
            }

            return max;
        }
    }
}
