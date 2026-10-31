// Mount exit points around a horse: left side first, then right side, then behind the tail.
using System;

namespace Zombera.Riding
{
    /// <summary>
    ///     Builds up to three world-space exit points in priority order. Heading is (sin yaw, cos yaw) and
    ///     right is (cos yaw, -sin yaw); yaw is in degrees, matching <see cref="HorseState" />.
    /// </summary>
    public static class MountExitPlanner
    {
        public const int CandidateCount = 3;
        public const float DefaultClearance = 0.9f;

        /// <summary>
        ///     Writes x,z pairs for the left side, right side and behind the horse, in that order, and returns
        ///     how many pairs were written. A span shorter than six floats receives only whole pairs.
        /// </summary>
        public static int Plan(
            float horseX,
            float horseZ,
            float yawDegrees,
            float halfWidth,
            float halfLength,
            float clearance,
            Span<float> xzOut)
        {
            var count = xzOut.Length / 2;
            if (count > CandidateCount)
            {
                count = CandidateCount;
            }

            if (count <= 0)
            {
                return 0;
            }

            const float degreesToRadians = 0.017453292f;
            var radians = yawDegrees * degreesToRadians;
            var forwardX = MathF.Sin(radians);
            var forwardZ = MathF.Cos(radians);
            var rightX = MathF.Cos(radians);
            var rightZ = -MathF.Sin(radians);
            var side = MathF.Max(0f, halfWidth) + MathF.Max(0f, clearance);
            var rear = MathF.Max(0f, halfLength) + MathF.Max(0f, clearance);

            Write(xzOut, 0, horseX - (rightX * side), horseZ - (rightZ * side));
            if (count > 1)
            {
                Write(xzOut, 1, horseX + (rightX * side), horseZ + (rightZ * side));
            }

            if (count > 2)
            {
                Write(xzOut, 2, horseX - (forwardX * rear), horseZ - (forwardZ * rear));
            }

            return count;
        }

        private static void Write(Span<float> xzOut, int index, float x, float z)
        {
            xzOut[index * 2] = x;
            xzOut[(index * 2) + 1] = z;
        }
    }
}
