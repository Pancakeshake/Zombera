// Nearest drivable car to an actor, measured against each car's oriented rectangle; allocation-free.
using System;

namespace Zombera.Driving
{
    /// <summary>Allocation-free nearest-vehicle pick over parallel arrays, for proximity interaction.</summary>
    public static class VehicleCandidatePicker
    {
        /// <summary>
        ///     Returns the index of the car whose oriented rectangle is nearest to the actor and within
        ///     <paramref name="reach" />, else -1 (with <paramref name="distance" /> left at positive infinity).
        ///     Distance is 0 inside the rectangle. Equal distances keep the lower index. <paramref name="count" />
        ///     is clamped to the shortest span.
        /// </summary>
        public static int PickNearest(
            float actorX,
            float actorZ,
            ReadOnlySpan<float> carX,
            ReadOnlySpan<float> carZ,
            ReadOnlySpan<float> carYaw,
            ReadOnlySpan<float> halfWidth,
            ReadOnlySpan<float> halfLength,
            int count,
            float reach,
            out float distance)
        {
            distance = float.PositiveInfinity;

            var available = ClampCount(count, carX.Length, carZ.Length, carYaw.Length, halfWidth.Length, halfLength.Length);
            if (available <= 0)
            {
                return -1;
            }

            var best = -1;
            var bestDistance = float.PositiveInfinity;
            for (var i = 0; i < available; i++)
            {
                var candidate = DistanceToRectangle(
                    actorX,
                    actorZ,
                    carX[i],
                    carZ[i],
                    carYaw[i],
                    halfWidth[i],
                    halfLength[i]);

                if (candidate < bestDistance)
                {
                    bestDistance = candidate;
                    best = i;
                }
            }

            if (best < 0 || bestDistance > reach)
            {
                return -1;
            }

            distance = bestDistance;
            return best;
        }

        private static float DistanceToRectangle(
            float actorX,
            float actorZ,
            float carX,
            float carZ,
            float yaw,
            float halfWidth,
            float halfLength)
        {
            var deltaX = actorX - carX;
            var deltaZ = actorZ - carZ;
            var sin = MathF.Sin(yaw);
            var cos = MathF.Cos(yaw);
            var alongForward = (deltaX * sin) + (deltaZ * cos);
            var alongRight = (deltaX * cos) - (deltaZ * sin);
            var overRight = MathF.Abs(alongRight) - halfWidth;
            var overForward = MathF.Abs(alongForward) - halfLength;

            if (overRight <= 0f && overForward <= 0f)
            {
                return 0f;
            }

            if (overRight < 0f)
            {
                overRight = 0f;
            }

            if (overForward < 0f)
            {
                overForward = 0f;
            }

            return MathF.Sqrt((overRight * overRight) + (overForward * overForward));
        }

        private static int ClampCount(int count, int carXLength, int carZLength, int yawLength, int widthLength, int lengthLength)
        {
            if (count <= 0)
            {
                return 0;
            }

            var available = count;
            if (available > carXLength) available = carXLength;
            if (available > carZLength) available = carZLength;
            if (available > yawLength) available = yawLength;
            if (available > widthLength) available = widthLength;
            if (available > lengthLength) available = lengthLength;
            return available;
        }
    }
}
