// Pure point-in-padded-footprint test shared by the unit and civilian run-over scans.
using System;

namespace Zombera.Driving
{
    /// <summary>
    ///     Allocation-free containment test against a vehicle's oriented footprint. +Z is forward and +X is
    ///     right, matching <see cref="VehicleFootprint" /> and <see cref="VehicleState" />; the padding is
    ///     added to both half extents so a body is caught just outside the bodywork.
    /// </summary>
    public static class VehicleFootprintQuery
    {
        /// <summary>
        ///     True when the planar point lies inside the rectangle centred at
        ///     (<paramref name="centreX" />, <paramref name="centreZ" />) with the car's yaw. Padding is
        ///     clamped at zero, so a negative value cannot shrink the footprint.
        /// </summary>
        public static bool Contains(
            float pointX,
            float pointZ,
            float centreX,
            float centreZ,
            float yaw,
            float halfWidth,
            float halfLength,
            float padding)
        {
            var deltaX = pointX - centreX;
            var deltaZ = pointZ - centreZ;
            var sin = MathF.Sin(yaw);
            var cos = MathF.Cos(yaw);
            var alongForward = (deltaX * sin) + (deltaZ * cos);
            var alongRight = (deltaX * cos) - (deltaZ * sin);
            var limitRight = MathF.Max(0f, halfWidth) + MathF.Max(0f, padding);
            var limitForward = MathF.Max(0f, halfLength) + MathF.Max(0f, padding);
            return MathF.Abs(alongRight) <= limitRight && MathF.Abs(alongForward) <= limitForward;
        }

        /// <summary>
        /// True when the footprint, slid at a fixed <paramref name="yaw"/> from (fromX, fromZ) to (toX, toZ),
        /// covers the point at any moment of the move. Exact slab test, so no speed or frame time can carry
        /// the car over a body that lay between its two poses. A zero move is the same as <see cref="Contains"/>.
        /// </summary>
        public static bool SweptContains(
            float pointX,
            float pointZ,
            float fromX,
            float fromZ,
            float toX,
            float toZ,
            float yaw,
            float halfWidth,
            float halfLength,
            float padding)
        {
            var sin = MathF.Sin(yaw);
            var cos = MathF.Cos(yaw);
            var deltaX = pointX - fromX;
            var deltaZ = pointZ - fromZ;
            var moveX = toX - fromX;
            var moveZ = toZ - fromZ;
            var limitRight = MathF.Max(0f, halfWidth) + MathF.Max(0f, padding);
            var limitForward = MathF.Max(0f, halfLength) + MathF.Max(0f, padding);
            var enter = 0f;
            var exit = 1f;
            var right = ClipSlab((deltaX * cos) - (deltaZ * sin), (moveX * cos) - (moveZ * sin), limitRight, ref enter, ref exit);
            return right && ClipSlab((deltaX * sin) + (deltaZ * cos), (moveX * sin) + (moveZ * cos), limitForward, ref enter, ref exit);
        }

        // Narrows [enter, exit] to the move fractions t where |offset - t * move| <= limit.
        private static bool ClipSlab(float offset, float move, float limit, ref float enter, ref float exit)
        {
            if (MathF.Abs(move) < 1e-6f)
            {
                return MathF.Abs(offset) <= limit;
            }

            var first = (offset - limit) / move;
            var second = (offset + limit) / move;
            enter = MathF.Max(enter, MathF.Min(first, second));
            exit = MathF.Min(exit, MathF.Max(first, second));
            return enter <= exit;
        }
    }
}
