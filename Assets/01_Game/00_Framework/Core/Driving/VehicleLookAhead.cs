// Camera look-ahead anchor: velocity-scaled lead point with a hard distance cap, plus a smoothing factor.
using System;

namespace Zombera.Driving
{
    /// <summary>Unity-free helpers for the vehicle camera anchor and its smoothing.</summary>
    public static class VehicleLookAhead
    {
        /// <summary>
        ///     Anchor = car + clamp(velocity * seconds) to <paramref name="maxDistance" />. A non-positive cap
        ///     collapses the anchor onto the car so a parked vehicle has no lead.
        /// </summary>
        public static void Anchor(
            float carX,
            float carZ,
            float velX,
            float velZ,
            float seconds,
            float maxDistance,
            out float anchorX,
            out float anchorZ)
        {
            var offsetX = velX * seconds;
            var offsetZ = velZ * seconds;
            var cap = maxDistance > 0f ? maxDistance : 0f;

            if (cap <= 0f)
            {
                anchorX = carX;
                anchorZ = carZ;
                return;
            }

            var lengthSquared = (offsetX * offsetX) + (offsetZ * offsetZ);
            if (lengthSquared > cap * cap)
            {
                var scale = cap / MathF.Sqrt(lengthSquared);
                offsetX *= scale;
                offsetZ *= scale;
            }

            anchorX = carX + offsetX;
            anchorZ = carZ + offsetZ;
        }

        /// <summary>
        ///     Frame-rate independent smoothing factor 1 - exp(-dt / timeConstant). A non-positive time constant
        ///     snaps (<c>1</c>); a non-positive dt does not move (<c>0</c>).
        /// </summary>
        public static float SmoothFactor(float dt, float timeConstant)
        {
            if (timeConstant <= 0f)
            {
                return 1f;
            }

            if (dt <= 0f)
            {
                return 0f;
            }

            return 1f - MathF.Exp(-dt / timeConstant);
        }
    }
}
