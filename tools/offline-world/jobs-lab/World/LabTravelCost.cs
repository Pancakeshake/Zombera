// LabTravelCost.cs — straight-line travel with optional wall rectangles: one kind blocks, one detours.
using System;
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.JobsLab.World
{
    internal sealed class WallRect
    {
        public float X0 { get; set; }
        public float Z0 { get; set; }
        public float X1 { get; set; }
        public float Z1 { get; set; }
        public bool Blocks { get; set; }

        public WallRect(float x0, float z0, float x1, float z1, bool blocks)
        {
            X0 = MathF.Min(x0, x1);
            Z0 = MathF.Min(z0, z1);
            X1 = MathF.Max(x0, x1);
            Z1 = MathF.Max(z0, z1);
            Blocks = blocks;
        }

        // Liang-Barsky segment/rectangle clip.
        public bool Crosses(JobVec2 a, JobVec2 b)
        {
            var t0 = 0f;
            var t1 = 1f;
            var dx = b.X - a.X;
            var dz = b.Z - a.Z;
            return Clip(-dx, a.X - X0, ref t0, ref t1) &&
                   Clip(dx, X1 - a.X, ref t0, ref t1) &&
                   Clip(-dz, a.Z - Z0, ref t0, ref t1) &&
                   Clip(dz, Z1 - a.Z, ref t0, ref t1) &&
                   t0 <= t1;
        }

        // Shortest two-leg path around one of the rectangle's four corners.
        public float CornerPathMeters(JobVec2 from, JobVec2 to)
        {
            var best = float.MaxValue;
            best = MathF.Min(best, Leg(from, X0, Z0) + Leg(to, X0, Z0));
            best = MathF.Min(best, Leg(from, X1, Z0) + Leg(to, X1, Z0));
            best = MathF.Min(best, Leg(from, X0, Z1) + Leg(to, X0, Z1));
            best = MathF.Min(best, Leg(from, X1, Z1) + Leg(to, X1, Z1));
            return best;
        }

        private static float Leg(JobVec2 point, float x, float z)
        {
            var dx = point.X - x;
            var dz = point.Z - z;
            return MathF.Sqrt((dx * dx) + (dz * dz));
        }

        private static bool Clip(float p, float q, ref float t0, ref float t1)
        {
            if (MathF.Abs(p) < 1e-6f)
            {
                return q >= 0f;
            }

            var r = q / p;
            if (p < 0f)
            {
                if (r > t1)
                {
                    return false;
                }

                if (r > t0)
                {
                    t0 = r;
                }

                return true;
            }

            if (r < t0)
            {
                return false;
            }

            if (r < t1)
            {
                t1 = r;
            }

            return true;
        }
    }

    internal sealed class LabTravelCost : IJobTravelCost
    {
        public const float WalkSpeed = 3.5f;

        public readonly List<WallRect> Walls = new();

        public TravelEstimate Estimate(long workerId, JobVec2 from, JobVec2 to)
        {
            var meters = from.Distance(to);
            for (var i = 0; i < Walls.Count; i++)
            {
                var wall = Walls[i];
                if (!wall.Crosses(from, to))
                {
                    continue;
                }

                if (wall.Blocks)
                {
                    return TravelEstimate.Unreachable;
                }

                meters = MathF.Max(meters, wall.CornerPathMeters(from, to));
            }

            return new TravelEstimate(meters, meters / WalkSpeed, true);
        }
    }
}
