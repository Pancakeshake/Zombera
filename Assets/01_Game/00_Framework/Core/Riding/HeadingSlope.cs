// Slope along the horse's heading, not the steepest slope of the surface.
using System;

namespace Zombera.Riding
{
    /// <summary>Pure heading-relative slope; no allocation and no UnityEngine.</summary>
    public static class HeadingSlope
    {
        private const float MinimumNormalLengthSquared = 1e-12f;
        private const float RadiansToDegrees = 57.2957795f;

        /// <summary>
        ///     Absolute slope in degrees of the surface along the heading, from a surface normal. A sidehill
        ///     walked along its contour reads about 0 degrees; a degenerate normal reads 0. Yaw uses the horse
        ///     convention: 0 faces +Z and 90 faces +X.
        /// </summary>
        public static float Degrees(float normalX, float normalY, float normalZ, float yawDegrees)
        {
            var lengthSquared = (normalX * normalX) + (normalY * normalY) + (normalZ * normalZ);
            if (lengthSquared < MinimumNormalLengthSquared) return 0f;

            var inverseLength = 1f / MathF.Sqrt(lengthSquared);
            var nx = normalX * inverseLength;
            var ny = normalY * inverseLength;
            var nz = normalZ * inverseLength;

            var radians = yawDegrees / RadiansToDegrees;
            var headingX = MathF.Sin(radians);
            var headingZ = MathF.Cos(radians);
            var alongNormal = (headingX * nx) + (headingZ * nz);

            return MathF.Atan2(MathF.Abs(alongNormal), MathF.Abs(ny)) * RadiansToDegrees;
        }
    }
}
