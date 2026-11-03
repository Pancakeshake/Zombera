using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     Distance band policy with 10 % hysteresis and a 0.6 distance scale on the lowest quality tier.
    ///     Pure maths: time and frame are not consulted here.
    /// </summary>
    public sealed class VfxLodPolicy
    {
        public const float DefaultNearDistance = 25f;
        public const float DefaultMidDistance = 60f;
        public const float DefaultFarDistance = 150f;
        private const float Hysteresis = 0.1f;
        private const float LowQualityScale = 0.6f;

        public VfxLodPolicy(
            float nearDistance = DefaultNearDistance,
            float midDistance = DefaultMidDistance,
            float farDistance = DefaultFarDistance,
            int qualityTier = 1)
        {
            NearDistance = nearDistance;
            MidDistance = midDistance;
            FarDistance = farDistance;
            QualityTier = qualityTier;
        }

        public float NearDistance { get; set; }

        public float MidDistance { get; set; }

        public float FarDistance { get; set; }

        public int QualityTier { get; set; }

        public VfxLodBand RawBand(float distance)
        {
            var near = NearDistance * Scale;
            var mid = MidDistance * Scale;
            var far = FarDistance * Scale;
            if (distance < near) return VfxLodBand.Near;
            if (distance < mid) return VfxLodBand.Mid;
            if (distance < far) return VfxLodBand.Far;
            return VfxLodBand.Cull;
        }

        /// <summary>Band for a live handle: a band change must clear the 10 % hysteresis margin.</summary>
        public VfxLodBand Band(float distance, VfxLodBand current)
        {
            var raw = RawBand(distance);
            if (current == VfxLodBand.Cull)
            {
                return distance < FarDistance * Scale * (1f - Hysteresis) ? raw : VfxLodBand.Cull;
            }

            if (raw == current) return current;

            if (raw > current)
            {
                var boundary = current == VfxLodBand.Near ? NearDistance * Scale
                    : current == VfxLodBand.Mid ? MidDistance * Scale
                    : FarDistance * Scale;
                return distance > boundary * (1f + Hysteresis) ? raw : current;
            }

            var promoteBoundary = raw == VfxLodBand.Near ? NearDistance * Scale
                : raw == VfxLodBand.Mid ? MidDistance * Scale
                : FarDistance * Scale;
            return distance < promoteBoundary * (1f - Hysteresis) ? raw : current;
        }

        public float Scale => QualityTier == 0 ? LowQualityScale : 1f;

        public static int ClampTier(int tier) => tier < 0 ? 0 : tier > 2 ? 2 : tier;

        /// <summary>
        ///     Downgrades only when the wanted prefab is missing. A missing Far prefab is an off-screen cull,
        ///     never an upgrade to Near.
        /// </summary>
        public static VfxLodBand ResolveAvailableBand(
            VfxLodBand wanted,
            bool hasNear,
            bool hasMid,
            bool hasFar)
        {
            switch (wanted)
            {
                case VfxLodBand.Near:
                    if (hasNear) return VfxLodBand.Near;
                    return hasMid ? VfxLodBand.Mid : VfxLodBand.Cull;
                case VfxLodBand.Mid:
                    if (hasMid) return VfxLodBand.Mid;
                    return hasNear ? VfxLodBand.Near : VfxLodBand.Cull;
                case VfxLodBand.Far:
                    return hasFar ? VfxLodBand.Far : VfxLodBand.Cull;
                default:
                    return VfxLodBand.Cull;
            }
        }

        public static float ScreenDistance(Vector3 cameraPosition, Vector3 effectPosition)
        {
            var dx = cameraPosition.x - effectPosition.x;
            var dy = cameraPosition.y - effectPosition.y;
            var dz = cameraPosition.z - effectPosition.z;
            return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }
}
