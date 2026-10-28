using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>
    ///     Pure speed-to-pitch/volume rules for engine loops, shared by
    ///     <see cref="SfxVehicleEngineTracker" /> and the EditMode tests. A speed at or above the top
    ///     speed maps to the top pitch and full volume; a stationary engine keeps the idle pitch and the
    ///     configured floor volume.
    /// </summary>
    public static class SfxEngineTuning
    {
        /// <summary>0 at rest, 1 at the top speed; a non-positive top speed counts as already topped.</summary>
        public static float NormalizedSpeed(float speedMetersPerSecond, float topSpeedMetersPerSecond)
        {
            if (topSpeedMetersPerSecond <= 0.0001f) return 1f;
            return Mathf.Clamp01(speedMetersPerSecond / topSpeedMetersPerSecond);
        }

        /// <summary>Pitch lerp from the idle pitch to the top pitch, driven by the normalized speed.</summary>
        public static float Pitch(float speedMetersPerSecond, float topSpeedMetersPerSecond, float idlePitch,
            float topPitch)
        {
            var t = NormalizedSpeed(speedMetersPerSecond, topSpeedMetersPerSecond);
            return idlePitch + (topPitch - idlePitch) * t;
        }

        /// <summary>Volume lerp from the floor volume to 1, driven by the normalized speed.</summary>
        public static float Volume(float speedMetersPerSecond, float topSpeedMetersPerSecond, float minVolume)
        {
            var t = NormalizedSpeed(speedMetersPerSecond, topSpeedMetersPerSecond);
            return minVolume + (1f - minVolume) * t;
        }
    }
}
