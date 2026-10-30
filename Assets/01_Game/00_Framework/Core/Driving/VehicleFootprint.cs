// Vehicle footprint derived from the LOD0 renderer AABB: half extents plus the driver seat offset.
namespace Zombera.Driving
{
    /// <summary>
    ///     Car-local footprint from the LOD0 renderer bounds. +Z is forward and +X is right, so the seat
    ///     offset is slightly forward of centre and on the left (left-hand drive).
    /// </summary>
    public readonly struct VehicleFootprint
    {
        public const float MinimumSize = 0.5f;
        public const float SeatForwardFactor = 0.05f;
        public const float SeatRightFactor = -0.22f;
        public const float SeatHeightFactor = 0.35f;

        public readonly float HalfWidth;
        public readonly float HalfLength;
        public readonly float Height;
        public readonly float SeatForward;
        public readonly float SeatRight;
        public readonly float SeatHeight;

        private VehicleFootprint(
            float halfWidth,
            float halfLength,
            float height,
            float seatForward,
            float seatRight,
            float seatHeight)
        {
            HalfWidth = halfWidth;
            HalfLength = halfLength;
            Height = height;
            SeatForward = seatForward;
            SeatRight = seatRight;
            SeatHeight = seatHeight;
        }

        /// <summary>
        ///     Builds a footprint from the car-local AABB size. Every dimension is clamped to
        ///     <see cref="MinimumSize" /> first so a missing or degenerate renderer cannot yield a zero-size car.
        /// </summary>
        public static VehicleFootprint FromBounds(float sizeX, float sizeY, float sizeZ)
        {
            var width = ClampMinimum(sizeX);
            var height = ClampMinimum(sizeY);
            var length = ClampMinimum(sizeZ);
            return new VehicleFootprint(
                width * 0.5f,
                length * 0.5f,
                height,
                length * SeatForwardFactor,
                width * SeatRightFactor,
                height * SeatHeightFactor);
        }

        private static float ClampMinimum(float size)
        {
            return size < MinimumSize ? MinimumSize : size;
        }
    }
}
