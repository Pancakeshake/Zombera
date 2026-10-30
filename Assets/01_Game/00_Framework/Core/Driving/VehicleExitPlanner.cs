// Exit candidate points around a car: driver door first, then passenger door, then behind the boot.
using System;

namespace Zombera.Driving
{
    /// <summary>
    ///     Builds up to three world-space exit points in priority order. Heading is (sin yaw, cos yaw) and
    ///     right is (cos yaw, -sin yaw), matching <see cref="VehicleState" />; the driver side is the left.
    /// </summary>
    public static class VehicleExitPlanner
    {
        public const int CandidateCount = 3;
        public const float DefaultClearance = 0.9f;

        /// <summary>
        ///     Writes x,z pairs for the driver door, passenger door and rear, in that order, and returns how many
        ///     pairs were written. A span shorter than six floats receives only whole pairs.
        /// </summary>
        public static int Plan(
            float carX,
            float carZ,
            float yaw,
            in VehicleFootprint f,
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

            var forwardX = MathF.Sin(yaw);
            var forwardZ = MathF.Cos(yaw);
            var rightX = MathF.Cos(yaw);
            var rightZ = -MathF.Sin(yaw);
            var side = f.HalfWidth + clearance;
            var rear = f.HalfLength + clearance;
            var seatX = carX + (forwardX * f.SeatForward);
            var seatZ = carZ + (forwardZ * f.SeatForward);

            Write(xzOut, 0, seatX - (rightX * side), seatZ - (rightZ * side));
            if (count > 1)
            {
                Write(xzOut, 1, seatX + (rightX * side), seatZ + (rightZ * side));
            }

            if (count > 2)
            {
                Write(xzOut, 2, carX - (forwardX * rear), carZ - (forwardZ * rear));
            }

            return count;
        }

        /// <summary>Writes only the driver-side door point, the first candidate <see cref="Plan" /> produces.</summary>
        public static void DriverDoor(
            float carX,
            float carZ,
            float yaw,
            in VehicleFootprint f,
            float clearance,
            out float x,
            out float z)
        {
            Span<float> point = stackalloc float[2];
            Plan(carX, carZ, yaw, in f, clearance, point);
            x = point[0];
            z = point[1];
        }

        private static void Write(Span<float> xzOut, int index, float x, float z)
        {
            xzOut[index * 2] = x;
            xzOut[(index * 2) + 1] = z;
        }
    }
}
