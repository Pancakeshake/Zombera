// CityLotProfilePlanner partial: a site judged on the plane that best fits its ground, for a lot that is graded to a pad.
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.City
{
    public static partial class CityLotProfilePlanner
    {
        // P15 R14: a hill town's oval is cut and filled to a level pad, so a hummock on gentle ground no longer
        // rules the site out; only the overall grade and the earthwork depth do.
        private const float PlaneFitMaxDeviationMeters = 6f;

        private static bool PlaneFits(LandformField ground, FrontageSite site, float seaLevel, bool[] blocked,
            Vector2 half, float slopeLimit)
        {
            var fit = FitPlane(ground, site, seaLevel, blocked, half);
            return fit.Grade < slopeLimit && fit.MaxDeviation <= PlaneFitMaxDeviationMeters;
        }

        // Least-squares plane h = a + b*x + c*z over the FrontageFits sample grid, in the site's own axes.
        private static (float Grade, float MaxDeviation, float CentreHeight) FitPlane(LandformField ground,
            FrontageSite site, float seaLevel, bool[] blocked, Vector2 half)
        {
            var firstZ = -half.y + ground.CellSize;
            var columns = Mathf.Max(FrontageSamples, Mathf.CeilToInt(2f * half.x / ground.CellSize) + 1);
            var rows = Mathf.Max(FrontageSamples, Mathf.CeilToInt((half.y - firstZ) / ground.CellSize) + 1);
            var samples = new Vector3[columns * rows];
            double n = 0, sx = 0, sz = 0, sxx = 0, sxz = 0, szz = 0, sh = 0, sxh = 0, szh = 0;
            for (var j = 0; j < rows; j++)
            for (var i = 0; i < columns; i++)
            {
                var x = Mathf.Lerp(-half.x, half.x, i / (columns - 1f));
                var z = Mathf.Lerp(firstZ, half.y, j / (rows - 1f));
                var point = site.Centre + site.Axis * x + site.Across * z;
                if (CellSlopePercent(ground, point, seaLevel, blocked) == float.MaxValue)
                    return (float.MaxValue, float.MaxValue, 0f);
                var h = ground.WorldHeights[GridZ(ground, point.y) * ground.Width + GridX(ground, point.x)];
                samples[j * columns + i] = new Vector3(x, h, z);
                n++; sx += x; sz += z; sxx += x * x; sxz += x * z; szz += z * z; sh += h; sxh += x * h; szh += z * h;
            }

            var det = Det(n, sx, sz, sx, sxx, sxz, sz, sxz, szz);
            if (System.Math.Abs(det) < 1e-9)
                return (float.MaxValue, float.MaxValue, 0f);
            var a = (float)(Det(sh, sx, sz, sxh, sxx, sxz, szh, sxz, szz) / det);
            var b = (float)(Det(n, sh, sz, sx, sxh, sxz, sz, szh, szz) / det);
            var c = (float)(Det(n, sx, sh, sx, sxx, sxh, sz, sxz, szh) / det);
            var deviation = 0f;
            foreach (var s in samples)
                deviation = Mathf.Max(deviation, Mathf.Abs(a + b * s.x + c * s.z - s.y));
            return (Mathf.Sqrt(b * b + c * c) * 100f, deviation, a);
        }

        private static double Det(double a, double b, double c, double d, double e, double f, double g, double h,
            double i) => a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
    }
}
