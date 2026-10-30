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
    }
}
